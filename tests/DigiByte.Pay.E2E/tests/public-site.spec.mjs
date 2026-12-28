// The public website renders with its sticky header and never scrolls sideways, at phone and desktop widths,
// in both themes.
import { test, expect } from '@playwright/test';

const pages = ['/', '/use-cases', '/docs', '/docs/api', '/features', '/privacy', '/add-your-business'];
const widths = [375, 820, 1280];
const themes = ['light', 'dark'];

for (const theme of themes) {
    for (const width of widths) {
        test(`public site: ${theme} at ${width}px`, async ({ page }) => {
            await page.setViewportSize({ width, height: 900 });
            await page.addInitScript((t) => localStorage.setItem('dp-theme', t), theme);

            for (const path of pages) {
                await test.step(path, async () => {
                    await page.goto(path);
                    const nav = page.locator('nav.dp-sitenav');
                    await expect(nav, `${path}: site header`).toBeVisible();
                    await expect(page.locator('h1').first(), `${path}: page heading`).toBeVisible();

                    const isDark = await page.evaluate(() => document.documentElement.classList.contains('dark'));
                    expect(isDark, `${path}: theme`).toBe(theme === 'dark');

                    // Polled: the prerendered header can be swapped for the interactive one while we look.
                    await expect
                        .poll(() => nav.evaluate((el) => getComputedStyle(el).position), { message: `${path}: header is sticky` })
                        .toBe('sticky');

                    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
                    expect(overflow, `${path}: horizontal overflow (px)`).toBeLessThanOrEqual(0);

                    // Still pinned to the top after scrolling down.
                    await page.evaluate(() => window.scrollTo(0, Math.min(1200, document.body.scrollHeight)));
                    await expect
                        .poll(async () => Math.abs((await nav.boundingBox())?.y ?? 999), { message: `${path}: header stays at the top` })
                        .toBeLessThanOrEqual(1);
                });
            }
        });
    }
}

// A click before the live connection is up makes Blazor copy the next page's tags onto this one.
for (const [from, to] of [['/', '/features'], ['/', '/map'], ['/merchant', '/map'], ['/map', '/features']]) {
    test(`styles stay on after an early click from ${from} to ${to}`, async ({ page }) => {
        await page.route('**/_blazor/**', (route) => route.abort());
        await page.goto(from, { waitUntil: 'load' });
        let documents = 0;
        page.on('request', (r) => { if (r.resourceType() === 'document') documents++; });
        await page.evaluate((href) => {
            const link = document.createElement('a');
            link.href = href;
            document.body.append(link);
            link.click();
        }, to);
        await expect(page).toHaveURL(to);
        await expect(page.locator('h1:visible').first()).toBeVisible();
        expect(documents, 'the page was swapped in, not loaded anew').toBe(0);
        const off = () => page.evaluate(() => ['dashboard', 'pos', 'map'].filter((name) =>
            ![...document.styleSheets].some((s) => s.href?.includes(`digipay-${name}`) && s.media.mediaText !== 'print')));
        await expect.poll(off).toEqual([]);
        expect(await page.locator('link[data-late-style][media="print"]').count()).toBe(0);
    });
}
