import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdir } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
const hostDirectory = join(root, 'tests', 'TabsBrowserHost');
const shots = join(root, 'tests', 'tabs-screenshots');

test('Blazor tabs support linked panels and automatic keyboard selection', async () => {
  await mkdir(shots, { recursive: true });
  const dll = join(root, 'artifacts-tabs', 'bin', 'TabsBrowserHost', 'debug', 'TabsBrowserHost.dll');
  const host = spawn('dotnet', [dll, '--urls', 'http://127.0.0.1:0'], { cwd: hostDirectory, stdio: ['ignore', 'pipe', 'pipe'] });
  let browser;
  try {
    const origin = await new Promise((resolveOrigin, reject) => {
      let output = '';
      const timeout = setTimeout(() => reject(new Error(`Host did not start: ${output}`)), 30000);
      host.on('exit', code => { clearTimeout(timeout); reject(new Error(`Host exited ${code}: ${output}`)); });
      host.on('error', reject);
      const collect = data => {
        output += data.toString();
        const match = output.match(/Now listening on:\s*(http:\/\/127\.0\.0\.1:\d+)/);
        if (match) { clearTimeout(timeout); resolveOrigin(match[1]); }
      };
      host.stdout.on('data', collect); host.stderr.on('data', collect);
    });
    browser = await chromium.launch({ headless: true, executablePath: process.env.BROWSER_PATH || undefined });
    for (const width of [390, 1280]) {
      for (const theme of ['light', 'dark']) {
        const page = await browser.newPage({ viewport: { width, height: 844 }, colorScheme: theme });
        const errors = [];
        page.on('pageerror', e => errors.push(e.message));
        await page.goto(origin);
        await page.addStyleTag({ content: '*,*::before,*::after{transition-duration:0s!important;animation-duration:0s!important}' });
        try { await page.locator('#interactive-ready').waitFor({ timeout: 10000 }); }
        catch (error) { throw new Error(`Not interactive: ${errors.join('; ')}; ${(await page.locator('body').innerText()).slice(0, 1000)}`, { cause: error }); }
        const group = page.getByRole('tablist', { name: 'Schedule', exact: true });
        await group.locator('xpath=self::*[@data-tw-tabs-ready="true"]').waitFor();
        const day = group.getByRole('tab', { name: /Day/ });
        const week = group.getByRole('tab', { name: /Week/ });
        const panelId = await day.getAttribute('aria-controls');
        assert.ok(panelId);
        assert.equal(await page.locator(`[id="${panelId}"]`).getAttribute('aria-labelledby'), await day.getAttribute('id'));
        await week.click();
        await page.waitForFunction(() => document.querySelector('[role=tabpanel]')?.textContent.includes('week content'));
        assert.equal(await week.getAttribute('aria-selected'), 'true');
        await page.keyboard.press('ArrowRight');
        await page.waitForFunction(() => document.querySelector('[role=tabpanel]')?.textContent.includes('day content'));
        assert.equal(await day.evaluate(el => document.activeElement === el), true);
        assert.equal(await day.evaluate(el => {
          const event = new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true, cancelable: true });
          el.dispatchEvent(event);
          return event.defaultPrevented;
        }), true, 'arrow navigation must not scroll the page');
        const pills = page.getByRole('tablist', { name: 'Schedule pills' });
        const pillDay = pills.getByRole('tab', { name: /Day/ });
        const pillWeek = pills.getByRole('tab', { name: /Week/ });
        assert.notEqual(await pillDay.getAttribute('aria-controls'), panelId);
        await pillWeek.click();
        await page.waitForFunction(() => [...document.querySelectorAll('[role=tabpanel]')].some(panel => panel.textContent.includes('week pill content')));
        assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true);
        const issues = await page.locator('[role=tab]').evaluateAll(tabs => tabs.flatMap(tab =>
          [...tab.querySelectorAll('span')].filter(el => el.childNodes.length && [...el.childNodes].some(n => n.nodeType === 3 && n.textContent.trim()))
            .map(el => {
              const style = getComputedStyle(el);
              let parent = el;
              while (parent && getComputedStyle(parent).backgroundColor === 'rgba(0, 0, 0, 0)') parent = parent.parentElement;
              const rgb = color => color.match(/[\d.]+/g).slice(0, 3).map(Number);
              const lum = values => values.map(v => { const s = v / 255; return s <= .04045 ? s / 12.92 : ((s + .055) / 1.055) ** 2.4; })
                .reduce((sum, v, i) => sum + v * [.2126, .7152, .0722][i], 0);
              const levels = [lum(rgb(style.color)), lum(rgb(getComputedStyle(parent).backgroundColor))].sort((a, b) => b - a);
              return { text: el.textContent, color: style.color, background: getComputedStyle(parent).backgroundColor, size: parseFloat(style.fontSize), contrast: (levels[0] + .05) / (levels[1] + .05) };
            }).filter(item => item.size < 12 || item.contrast < 4.5)));
        assert.deepEqual(issues, [], `${theme} text legibility`);
        assert.deepEqual(errors, []);
        const path = join(shots, `tabs-${width}-${theme}.png`);
        await page.screenshot({ path, fullPage: true }); console.log(path);
        await page.close();
      }
    }
  } finally { await browser?.close(); host.kill(); }
});
