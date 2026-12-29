import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdir } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
const hostDirectory = join(root, 'tests', 'SelectBrowserHost');
const screenshots = resolve(process.env.SELECT_SCREENSHOTS || join(root, 'tests', 'select-screenshots'));

test('isolated Blazor select supports accessible labels, helper text, required and value changes', async () => {
    await mkdir(screenshots, { recursive: true });
    const host = spawn('dotnet', [join(hostDirectory, 'bin', 'Debug', 'net11.0', 'SelectBrowserHost.dll'),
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
        browser = await chromium.launch({ headless: true, executablePath: process.env.SELECT_CHROMIUM_PATH || undefined });
        for (const width of [390, 1280]) {
            for (const theme of ['light', 'dark']) {
                const page = await browser.newPage({ viewport: { width, height: 900 }, colorScheme: theme });
                const errors = [];
                page.on('pageerror', error => errors.push(error.message));
                page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
                const response = await page.goto(origin);
                assert.equal(response.status(), 200);
                try {
                    await page.locator('#interactive-ready').waitFor({ state: 'attached', timeout: 10000 });
                } catch (error) {
                    throw new Error(`Interactive host not ready: ${errors.join('; ')}; body: ${(await page.locator('body').innerText()).slice(0, 1000)}`, { cause: error });
                }
                const select = page.getByRole('combobox', { name: 'Region', exact: true });
                const named = page.getByRole('combobox', { name: 'Delivery area', exact: true });
                assert.equal(await select.getAttribute('required'), '');
                assert.equal(await select.evaluate(element => element.checkValidity()), false);
                const helper = await select.getAttribute('aria-describedby');
                assert.ok(helper);
                assert.equal(await page.locator(`[id="${helper}"]`).innerText(), 'Used for delivery.');
                assert.equal(await named.count(), 1);
                assert.equal(await named.getAttribute('aria-label'), 'Delivery area');
                assert.equal(await named.getAttribute('aria-labelledby'), null);
                assert.equal(await page.getByRole('combobox', { name: 'Visible label', exact: true }).count(), 0);
                assert.equal(await page.getByRole('combobox', { name: 'Locked region', exact: true }).isDisabled(), true);
                assert.equal(await select.locator('option[value="south"]').isDisabled(), true);
                await select.selectOption('north');
                await page.waitForFunction(() => document.getElementById('region-result')?.textContent?.trim() === 'north');
                assert.equal(await select.evaluate(element => element.checkValidity()), true);
                await select.focus();
                await page.keyboard.press('ArrowDown');
                await page.waitForFunction(() => document.getElementById('region-result')?.textContent?.trim() === 'west');
                assert.equal(await select.inputValue(), 'west');
                const dimensions = await page.evaluate(() => ({ document: document.documentElement.scrollWidth, viewport: innerWidth }));
                assert.ok(dimensions.document <= dimensions.viewport, `horizontal overflow: ${JSON.stringify(dimensions)}`);
                if (width === 390 && theme === 'light') {
                    await page.evaluate(() => {
                        const probe = document.createElement('span');
                        probe.id = 'legibility-probe'; probe.style.fontSize = '10px'; probe.textContent = 'Probe';
                        document.querySelector('main').appendChild(probe);
                    });
                    assert.ok((await textIssues(page)).some(issue => issue.text === 'Probe'));
                    await page.locator('#legibility-probe').evaluate(element => element.remove());
                }
                assert.deepEqual(await textIssues(page), []);
                const file = join(screenshots, `blazor-select-${width}-${theme}.png`);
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

async function textIssues(page) {
    return page.evaluate(() => {
        const rgb = color => color.match(/[\d.]+/g)?.slice(0, 3).map(Number);
        const luminance = values => values.map(value => {
            const s = value / 255;
            return s <= 0.04045 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
        }).reduce((sum, value, index) => sum + value * [0.2126, 0.7152, 0.0722][index], 0);
        return [...document.querySelectorAll('main *')].filter(element => {
            const box = element.getBoundingClientRect();
            if (!box.width || !box.height || element.closest('[aria-disabled="true"],:disabled,[aria-hidden="true"]')) return false;
            return [...element.childNodes].some(node => node.nodeType === Node.TEXT_NODE && node.textContent.trim());
        }).map(element => {
            const style = getComputedStyle(element);
            let parent = element;
            while (parent && getComputedStyle(parent).backgroundColor === 'rgba(0, 0, 0, 0)') parent = parent.parentElement;
            const levels = [luminance(rgb(style.color)), luminance(rgb(parent ? getComputedStyle(parent).backgroundColor : 'rgb(255,255,255)'))].sort((a, b) => b - a);
            return { text: [...element.childNodes].filter(node => node.nodeType === Node.TEXT_NODE).map(node => node.textContent.trim()).join(' '),
                size: parseFloat(style.fontSize), contrast: (levels[0] + 0.05) / (levels[1] + 0.05) };
        }).filter(issue => issue.size < 12 || issue.contrast < 4.5);
    });
}