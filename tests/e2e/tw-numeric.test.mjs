import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdir } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
const hostDirectory = join(root, 'tests', 'NumericBrowserHost');
const screenshots = join(root, 'tests', 'numeric-screenshots');

test('numeric supports accessible labels, clamped stepping and direct input', {
  skip: !process.env.NUMERIC_CHROMIUM_PATH ? 'Set NUMERIC_CHROMIUM_PATH and build NumericBrowserHost' : false
}, async () => {
  await mkdir(screenshots, { recursive: true });
  const host = spawn('dotnet', [join(hostDirectory, 'bin', 'Debug', 'net11.0', 'NumericBrowserHost.dll'),
    '--urls', 'http://127.0.0.1:0'], { cwd: hostDirectory, stdio: ['ignore', 'pipe', 'pipe'] });
  let browser;
  try {
    const origin = await new Promise((resolveOrigin, reject) => {
      let output = '';
      const timeout = setTimeout(() => reject(new Error(`Host did not start: ${output}`)), 30000);
      host.on('error', error => { clearTimeout(timeout); reject(error); });
      host.on('exit', code => { clearTimeout(timeout); reject(new Error(`Host exited ${code}: ${output}`)); });
      const collect = data => {
        output += data.toString();
        const match = output.match(/Now listening on:\s*(http:\/\/127\.0\.0\.1:\d+)/);
        if (match) { clearTimeout(timeout); resolveOrigin(match[1]); }
      };
      host.stdout.on('data', collect);
      host.stderr.on('data', collect);
    });
    browser = await chromium.launch({ headless: true, executablePath: process.env.NUMERIC_CHROMIUM_PATH });
    for (const width of [390, 1280]) {
      for (const theme of ['light', 'dark']) {
      const page = await browser.newPage({ viewport: { width, height: 900 }, colorScheme: theme });
      const errors = [];
      page.on('pageerror', error => errors.push(error.message));
      await page.goto(origin);
      try { await page.locator('#interactive-ready').waitFor({ state: 'attached', timeout: 5000 }); }
      catch { throw new Error(`Not interactive: ${errors.join('; ')} ${(await page.locator('body').innerText()).slice(0, 1000)}`); }
      const input = page.getByRole('spinbutton', { name: 'Quantity' });
      const helper = await input.getAttribute('aria-describedby');
      assert.equal(await page.locator(`[id="${helper}"]`).innerText(), 'Units to order');
      assert.equal(await input.getAttribute('required'), '');
      await page.getByRole('button', { name: 'Increase value' }).click();
      await page.waitForFunction(() => document.getElementById('result')?.textContent === '10');
      assert.equal(await page.getByRole('button', { name: 'Increase value' }).isDisabled(), true);
      await input.fill('3');
      await input.blur();
      await page.waitForFunction(() => document.getElementById('result')?.textContent === '3');
      const validity = await input.evaluate(element => {
        const form = document.createElement('form');
        form.id = `validity-${Math.random().toString(36).slice(2)}`;
        document.body.append(form);
        element.setAttribute('form', form.id);
        const result = { type: element.type, min: element.getAttribute('min'), max: element.getAttribute('max'),
          step: element.getAttribute('step'), required: element.required,
          ariaRequired: element.getAttribute('aria-required'), value: element.value,
          stepMismatch: element.validity.stepMismatch, inputValid: element.checkValidity(),
          formValid: form.checkValidity() };
        element.removeAttribute('form');
        form.remove();
        return result;
      });
      if (width === 390 && theme === 'light') console.log(`Blazor off-step: ${JSON.stringify(validity)}`);
      assert.equal(validity.stepMismatch, true);
      assert.equal(validity.formValid, false);
      await input.fill('');
      assert.deepEqual(await input.evaluate(element => {
        const form = document.createElement('form');
        form.id = `empty-${Math.random().toString(36).slice(2)}`;
        document.body.append(form);
        element.setAttribute('form', form.id);
        let submitted = false;
        form.addEventListener('submit', event => { event.preventDefault(); submitted = true; });
        form.requestSubmit();
        const result = { valueMissing: element.validity.valueMissing, valid: form.checkValidity(), submitted };
        element.removeAttribute('form');
        form.remove();
        return result;
      }), { valueMissing: true, valid: false, submitted: false });
      await input.blur();
      await page.waitForFunction(() => document.querySelector('input')?.value === '3', null, { timeout: 5000 });
      await input.fill('4');
      await input.blur();
      await page.waitForFunction(() => document.getElementById('result')?.textContent === '4');
      assert.equal(await input.evaluate(element => element.checkValidity()), true);
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
      const file = join(screenshots, `numeric-${width}-${theme}.png`);
      await page.screenshot({ path: file, fullPage: true });
      console.log(file);
      assert.deepEqual(errors, []);
      await page.close();
      }
    }
  } finally {
    await browser?.close();
    host.kill();
  }
});
