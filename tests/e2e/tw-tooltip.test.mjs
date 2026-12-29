import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdir } from 'node:fs/promises';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
const hostDir = join(root, 'tests', 'TooltipBrowserHost');
const shots = resolve(process.env.TOOLTIP_SCREENSHOTS || join(root, 'tests', 'tooltip-screenshots'));

test('real Blazor tooltip associates triggers and supports keyboard, hover and touch', async () => {
    await mkdir(shots, { recursive: true });
    const host = spawn('dotnet', [join(hostDir, 'bin', 'Debug', 'net11.0', 'TooltipBrowserHost.dll'), '--urls', 'http://127.0.0.1:0'],
        { cwd: hostDir, stdio: ['ignore', 'pipe', 'pipe'] });
    let browser;
    try {
        const origin = await new Promise((ok, fail) => {
            let output = '';
            const timeout = setTimeout(() => fail(new Error(`Host did not start: ${output}`)), 30000);
            host.on('error', fail);
            host.on('exit', code => { clearTimeout(timeout); fail(new Error(`Host exited ${code}: ${output}`)); });
            const collect = data => {
                output += data.toString();
                const match = output.match(/Now listening on:\s*(http:\/\/127\.0\.0\.1:\d+)/);
                if (match) { clearTimeout(timeout); ok(match[1]); }
            };
            host.stdout.on('data', collect); host.stderr.on('data', collect);
        });
        browser = await chromium.launch({ executablePath: process.env.BROWSER_PATH || undefined });
        for (const width of [390, 1280]) {
            const page = await browser.newPage({ viewport: { width, height: 900 } });
            const errors = [];
            page.on('pageerror', error => errors.push(error.message));
            page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
            await page.goto(origin);
            await page.locator('#interactive-ready').waitFor({ state: 'attached' });
            const trigger = page.getByRole('button', { name: 'Help top', exact: true });
            await page.waitForFunction(() => document.querySelector('button[aria-describedby]')?.getAttribute('aria-describedby')?.split(/\s+/).length === 2, null, { timeout: 5000 });
            const ids = (await trigger.getAttribute('aria-describedby')).split(/\s+/);
            assert.equal(ids[0], 'existing');
            const tooltip = page.locator(`[id="${ids[1]}"]`);
            assert.equal(await tooltip.getAttribute('role'), 'tooltip');
            assert.equal(await tooltip.innerText(), 'Top helpful tip');
            for (const [index, placement] of ['top', 'bottom', 'left', 'right'].entries()) {
                const button = page.getByRole('button', { name: `Help ${placement}`, exact: true });
                const box = await button.boundingBox();
                const tip = await page.locator('[role=tooltip]').nth(index).boundingBox();
                assert.ok(tip.x >= 0 && tip.x + tip.width <= width);
                if (placement === 'top') assert.ok(tip.y + tip.height <= box.y);
                if (placement === 'bottom') assert.ok(tip.y >= box.y + box.height);
                if (placement === 'left') assert.ok(tip.x + tip.width <= box.x);
                if (placement === 'right') assert.ok(tip.x >= box.x + box.width);
            }
            await page.keyboard.press('Tab');
            assert.equal(await trigger.evaluate(el => el === document.activeElement), true);
            await page.waitForFunction(id => getComputedStyle(document.getElementById(id)).opacity === '1', ids[1]);
            if (width === 390) {
                await page.evaluate(() => {
                    const probe = document.createElement('span');
                    probe.id = 'legibility-probe'; probe.style.fontSize = '10px'; probe.textContent = 'Probe';
                    document.querySelector('main').appendChild(probe);
                });
                assert.ok((await textIssues(page)).some(issue => issue.text === 'Probe'));
                await page.locator('#legibility-probe').evaluate(element => element.remove());
            }
            assert.deepEqual(await textIssues(page), []);
            const file = join(shots, `tooltip-keyboard-${width}.png`);
            await page.screenshot({ path: file, fullPage: true }); console.log(file);
            await page.keyboard.press('Escape');
            await page.waitForFunction(id => getComputedStyle(document.getElementById(id)).opacity === '0', ids[1]);
            await page.keyboard.press('Tab');
            await trigger.hover();
            await page.waitForFunction(id => getComputedStyle(document.getElementById(id)).opacity === '1', ids[1]);
            await page.getByRole('button', { name: 'Toggle added' }).click();
            const added = page.getByRole('button', { name: 'Added help' });
            await added.waitFor();
            await page.waitForFunction(() => !![...document.querySelectorAll('button')].find(x => x.textContent === 'Added help')?.getAttribute('aria-describedby'));
            assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
            assert.deepEqual(errors, []);
            await page.close();
        }
        const page = await browser.newPage({ viewport: { width: 390, height: 900 }, isMobile: true, hasTouch: true });
        await page.goto(origin); await page.locator('#interactive-ready').waitFor({ state: 'attached' });
        const trigger = page.getByRole('button', { name: 'Help top', exact: true });
        await trigger.tap();
        const tip = page.getByRole('tooltip').first();
        await page.waitForFunction(() => getComputedStyle(document.querySelector('[role=tooltip]')).opacity === '1');
        await page.waitForFunction(() => document.querySelector('#clicks').textContent.trim() === '1');
        await page.waitForFunction(() => {
            const ids = document.querySelector('button').getAttribute('aria-describedby').split(/\s+/);
            return ids.includes('updated') && ids.some(id => document.getElementById(id)?.getAttribute('role') === 'tooltip');
        });
        const file = join(shots, 'tooltip-touch-390.png'); await page.screenshot({ path: file, fullPage: true }); console.log(file);
        await page.waitForFunction(() => getComputedStyle(document.querySelector('[role=tooltip]')).opacity === '0', null, { timeout: 5000 });
        assert.ok(await tip.count());
        await page.close();
    } finally { await browser?.close(); host.kill(); }
});

async function textIssues(page) {
    return page.evaluate(() => {
        const rgb = color => color.match(/[\d.]+/g).slice(0, 3).map(Number);
        const luminance = values => values.map(value => {
            const s = value / 255;
            return s <= 0.04045 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4;
        }).reduce((sum, value, index) => sum + value * [0.2126, 0.7152, 0.0722][index], 0);
        return [...document.querySelectorAll('main *')].filter(element => {
            const box = element.getBoundingClientRect();
            if (!box.width || !box.height || getComputedStyle(element).opacity === '0') return false;
            return [...element.childNodes].some(node => node.nodeType === Node.TEXT_NODE && node.textContent.trim());
        }).map(element => {
            const style = getComputedStyle(element);
            let parent = element;
            while (parent && getComputedStyle(parent).backgroundColor === 'rgba(0, 0, 0, 0)') parent = parent.parentElement;
            const levels = [luminance(rgb(style.color)), luminance(rgb(parent ? getComputedStyle(parent).backgroundColor : 'rgb(255,255,255)'))].sort((a, b) => b - a);
            return { text: element.textContent.trim(), size: parseFloat(style.fontSize), contrast: (levels[0] + 0.05) / (levels[1] + 0.05) };
        }).filter(issue => issue.size < 12 || issue.contrast < 4.5);
    });
}
