import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdir } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
const shots = join(root, 'tests', 'date-range-screenshots');

test('date range presets apply accessible, bounded ranges at phone and desktop sizes', async () => {
  await mkdir(shots, { recursive: true });
  const dll = join(root, 'artifacts-date-range', 'bin', 'TabsBrowserHost', 'debug', 'TabsBrowserHost.dll');
  const host = spawn('dotnet', [dll, '--urls', 'http://127.0.0.1:0'], {
    cwd: join(root, 'tests', 'TabsBrowserHost'), stdio: ['ignore', 'pipe', 'pipe']
  });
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
        page.on('pageerror', error => errors.push(error.message));
        const interactiveCircuit = page.waitForEvent('websocket', {
          predicate: socket => socket.url().includes('/_blazor'),
          timeout: 15000
        });
        await page.goto(`${origin}/date-range`);
        await interactiveCircuit;
        await page.getByText('Ready', { exact: true }).waitFor();
        const trigger = page.getByRole('button', { name: /Reporting period/ });
        await assertLegibleAndFitted(page);
        await trigger.click();
        await page.waitForFunction(() => document.querySelector('button[aria-haspopup="dialog"]')?.getAttribute('aria-expanded') === 'true');
        const dialog = page.locator('[role="dialog"]');
        await dialog.waitFor();
        assert.equal(await dialog.getAttribute('aria-label'), 'Reporting period date range');
        await assertLegibleAndFitted(page);
        const viewportFit = await page.evaluate(() => ({
          viewport: innerWidth,
          document: document.documentElement.scrollWidth,
          dialog: document.querySelector('[role=dialog]')?.getBoundingClientRect().toJSON(),
          overflow: [...document.querySelectorAll('body *')]
            .map(el => ({ tag: el.tagName, text: el.textContent.trim().slice(0, 30), right: el.getBoundingClientRect().right }))
            .filter(el => el.right > innerWidth + 1)
            .slice(0, 8)
        }));
        assert.ok(viewportFit.document <= viewportFit.viewport, `open calendar must fit the viewport: ${JSON.stringify(viewportFit)}`);
        const openPath = join(shots, `date-range-open-${width}-${theme}.png`);
        await page.screenshot({ path: openPath, fullPage: true });
        console.log(openPath);
        await page.getByRole('button', { name: 'Last 7 Days' }).click();
        await page.waitForFunction(() => document.querySelector('#selected-range')?.textContent?.includes('(7 days)'));
        assert.match(await page.locator('#selected-range').innerText(), /\(\s*7 days\)/);
        assert.equal(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), true, 'page must not scroll sideways');
        assert.deepEqual(errors, []);
        const path = join(shots, `date-range-${width}-${theme}.png`);
        await page.screenshot({ path, fullPage: true });
        console.log(path);
        await page.close();
      }
    }
  } finally {
    await browser?.close();
    host.kill();
  }
});

async function assertLegibleAndFitted(page) {
  const issues = await page.evaluate(() => {
    const colorChannels = color => {
      const values = color.match(/[\d.]+/g);
      if (!values || values.length < 3) return null;
      return [...values.slice(0, 3).map(Number), values[3] === undefined ? 1 : Number(values[3])];
    };
    const over = (front, back) => front.slice(0, 3).map((value, index) => value * front[3] + back[index] * (1 - front[3]));
    const luminance = color => {
      const channels = color.slice(0, 3).map(value => {
        const channel = value / 255;
        return channel <= .04045 ? channel / 12.92 : ((channel + .055) / 1.055) ** 2.4;
      });
      return channels[0] * .2126 + channels[1] * .7152 + channels[2] * .0722;
    };
    return [...document.querySelectorAll('body *')].filter(el => {
      if (!el.textContent?.trim() || el.getClientRects().length === 0) return false;
      const style = getComputedStyle(el);
      if (parseFloat(style.fontSize) < 12) return true;
      const layers = [];
      for (let node = el; node; node = node.parentElement) {
        const layer = colorChannels(getComputedStyle(node).backgroundColor);
        if (layer) layers.push(layer);
      }
      let background = [255, 255, 255];
      for (const layer of layers.reverse()) background = over(layer, background);
      const foreground = over(colorChannels(style.color) ?? [0, 0, 0, 1], background);
      const fgLum = luminance(foreground);
      const bgLum = luminance(background);
      const contrast = (Math.max(fgLum, bgLum) + .05) / (Math.min(fgLum, bgLum) + .05);
      return contrast < 4.5;
    }).map(el => {
      const style = getComputedStyle(el);
      return `${el.tagName}:${el.textContent.trim().slice(0, 40)} (${style.fontSize})`;
    });
  });
  assert.deepEqual(issues, [], 'visible text must be at least 12px and meet WCAG AA contrast');
}
