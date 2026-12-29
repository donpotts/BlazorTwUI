import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { chromium } from 'playwright';

test('activity log follows its own tail without affecting other logs or detached elements', async () => {
    const source = await readFile(new URL('../../wwwroot/js/tw-activity-log.mjs', import.meta.url), 'utf8');
    const browser = await chromium.launch({ headless: true, channel: 'chrome' });
    try {
        const page = await browser.newPage();
        await page.route('https://activity.test/**', route => {
            if (route.request().url().endsWith('.mjs')) {
                return route.fulfill({ contentType: 'text/javascript', body: process.env.A2A_ACTIVITY_PLANT ? 'export function followTail() {}' : source });
            }
            return route.fulfill({ contentType: 'text/html', body: '<div id="a"></div><div id="b"></div>' });
        });

        await page.goto('https://activity.test/');
        const result = await page.evaluate(async () => {
            const { followTail } = await import('/tw-activity-log.mjs');
            const a = document.querySelector('#a'), b = document.querySelector('#b');
            for (const element of [a, b]) {
                element.style.cssText = 'height:80px;overflow:auto';
                element.innerHTML = Array.from({ length: 20 }, (_, i) => `<div style="height:20px">Entry ${i}</div>`).join('');
            }
            const initialOverflow = a.scrollHeight > a.clientHeight;
            followTail(a);
            const first = a.scrollTop;
            const untouched = b.scrollTop;
            a.insertAdjacentHTML('beforeend', '<div style="height:40px">New</div>');
            a.scrollTop = 0;
            followTail(a);
            const atEnd = Math.abs(a.scrollHeight - a.clientHeight - a.scrollTop) <= 1;
            a.remove();
            a.scrollTop = 0;
            followTail(a);
            followTail(null);
            return { initialOverflow, first, untouched, atEnd, detached: a.scrollTop };
        });
        assert.equal(result.initialOverflow, true);
        assert.ok(result.first > 0);
        assert.equal(result.untouched, 0);
        assert.equal(result.atEnd, true);
        assert.equal(result.detached, 0);
    } finally {
        await browser.close();
    }
});
