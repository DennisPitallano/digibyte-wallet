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

// Before the live connection is up, a click loads the next page in full, so that it has its styles and stays (App.razor, <body>).
for (const [from, to] of [['/', '/features'], ['/', '/map'], ['/merchant', '/map'], ['/map', '/features']]) {
    test(`styles stay on after an early click from ${from} to ${to}`, async ({ page }) => {
        await page.route('**/_blazor/**', (route) => route.abort());
        await page.goto(from, { waitUntil: 'load' });
        await page.evaluate((href) => {
            const link = document.createElement('a');
            link.href = href;
            document.body.append(link);
            link.click();
        }, to);
        await expect(page).toHaveURL(to);
        await expect(page.locator('h1:visible').first()).toBeVisible();
        const off = () => page.evaluate(() => ['dashboard', 'pos', 'map'].filter((name) =>
            ![...document.styleSheets].some((s) => s.href?.includes(`digipay-${name}`) && s.media.mediaText !== 'print')));
        await expect.poll(off).toEqual([]);
    });
}

test('a click while the page is still connecting is not undone', async ({ page }) => {
    // The live page was asked for at the old address; hold back the server's answer until after the click.
    let release, started, asked = false;
    const clicked = new Promise((done) => { release = done; }), connecting = new Promise((done) => { started = done; });
    await page.routeWebSocket(/_blazor/, (ws) => {
        const server = ws.connectToServer();
        ws.onMessage((message) => {
            server.send(message);
            if (message.includes('StartCircuit')) { asked = true; started(); }
        });
        server.onMessage(async (message) => { if (asked) await clicked; ws.send(message); });
    });
    await page.goto('/');
    await connecting;
    await page.getByRole('link', { name: 'Privacy' }).click();
    await expect(page.getByRole('heading', { level: 1, name: 'Privacy' })).toBeVisible();
    release();
    // Long enough for the live page to take over.
    await page.waitForTimeout(3000);
    await expect(page.getByRole('heading', { level: 1, name: 'Privacy' })).toBeVisible();
    await expect(page).toHaveURL('/privacy');
});
