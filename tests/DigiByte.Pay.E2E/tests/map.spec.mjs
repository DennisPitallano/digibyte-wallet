// Journeys (specs/048 US1): anyone finds a place that takes DGB on the merchant map, by town, by zooming and by keyboard.
import { test, expect } from '@playwright/test';
import { operator, testIdentity } from '../scripts/digi-id.mjs';
import { apiContext, bearer, digiIdSignin, seedMerchant, expectNoSeriousA11yViolations } from './helpers.mjs';

// The first journey opens the map for the others.
test.describe.configure({ mode: 'serial' });

const DATA = '**/map/data/listings';
const shots = process.env.E2E_SHOTS;
const PLACES = [
    { name: 'Corner Cafe', category: 'food', address: 'Teststrasse 12, Berlin', country: 'DE', lat: 52.52437, lon: 13.41053, description: 'Coffee and cake.', website: 'https://example.org/cafe' },
    { name: 'Upstairs Books', category: 'shopping', address: 'Teststrasse 12, Berlin', country: 'DE', lat: 52.52437, lon: 13.41053 },
    { name: 'Manila Repairs', category: 'services', address: 'Test Street 5, Manila', country: 'PH', lat: 14.5995, lon: 120.9842 },
    { name: 'Home Bakery', category: 'food', country: 'PH', lat: 14.612345, lon: 121.023456, approximate: true },
];

const merchantOfAll = testIdentity('map-merchant');
let reviewer, homeId;
const setOpen = async (api, open) => expect((await api.put('/v1/pay/operator/map/open', { headers: bearer(reviewer.token), data: { open } })).ok()).toBe(true);

/** Collects what must not happen: requests to other machines, and script errors. */
function watch(page) {
    const seen = { outside: [], errors: [], bodies: [] };
    page.on('request', (r) => {
        if (/^(https?|wss?):/.test(r.url()) && new URL(r.url()).hostname !== 'localhost') seen.outside.push(r.url());
        seen.bodies.push(`${r.url()} ${r.postData() ?? ''}`);
    });
    page.on('websocket', (ws) => ws.on('framesent', (f) => seen.bodies.push(String(f.payload))));
    page.on('pageerror', (e) => seen.errors.push(String(e)));
    return seen;
}
const ready = (page) => expect(page.locator('[data-map-state="ready"]')).toBeVisible();
const drawn = (page) => expect(page.locator('[data-map-canvas] canvas')).toBeVisible();
const rows = (page) => page.locator('[data-map-rows] .map-row strong');

/** Hand-made list data, for views that don't need the API. */
const list = (items) => ({
    builtAt: '2026-12-01T00:00:00Z', stores: items.length, countries: new Set(items.map((i) => i.cc)).size,
    items: items.map((i, n) => ({ id: `lst_${n}`, kind: 'store', cat: 'food', cc: 'DE', approx: false, dgb: true, dd: false, paid: false, new: false, hours: null, tz: null, ...i })),
});

test.beforeAll(async () => {
    test.setTimeout(150_000);
    const api = await apiContext();
    // One merchant with a store for each place; sign-ins are limited to a few a minute. After a failed test this runs again.
    reviewer = await patiently(() => digiIdSignin(api, operator));
    const owner = await patiently(() => digiIdSignin(api, merchantOfAll));
    const headers = bearer(owner.token);
    const stores = (await (await api.get('/v1/pay/me/', { headers })).json()).stores.map((s) => s.id);
    for (const [i, place] of PLACES.entries()) {
        if (!stores[i]) stores[i] = (await (await api.post('/v1/pay/stores', { headers, data: { name: place.name } })).json()).id;
        await api.patch(`/v1/pay/stores/${stores[i]}`, { headers, data: { addressOrXpub: merchantOfAll.address } });
        const put = await api.put(`/v1/pay/stores/${stores[i]}/map-listing`, { headers, data: { ...place, publish: true } });
        expect(put.ok(), await put.text()).toBe(true);
        if (place.approximate) homeId = (await put.json()).listing.id;
    }
});

test.afterAll(async () => setOpen(await apiContext(), false));

/** Tries again after a minute when the sign-in limit is used up. */
async function patiently(signin) {
    try { return await signin(); } catch (e) {
        if (!String(e).includes('429')) throw e;
        await new Promise((done) => setTimeout(done, 61_000));
        return signin();
    }
}

test('while closed only an operator sees the map; then it opens', async ({ page, browser }) => {
    test.setTimeout(150_000);
    const api = await apiContext();
    await setOpen(api, false);
    await page.goto('/map');
    await expect(page.getByRole('heading', { name: "The merchant map isn't available." })).toBeVisible();
    await expect(page.locator('a[href="/map"]')).toHaveCount(0);
    expect((await page.request.get('/map/data/listings')).status()).toBe(404);
    await expectNoSeriousA11yViolations(page);

    const context = await browser.newContext({ reducedMotion: 'reduce' });
    const op = await context.newPage();
    await seedMerchant(op, reviewer);
    await op.goto('/operator/map');
    await op.locator('[data-view-map]').click();
    await ready(op);
    await expect(op.getByText('Only operators can see this.')).toBeVisible();
    await expect(rows(op)).toHaveCount(4);
    await op.getByRole('button', { name: /Corner Cafe/ }).click();
    await expect(op.locator('[data-map-card]')).toContainText('Teststrasse 12, Berlin');
    await context.close();

    // Pay.Web reads whether the map is open once a minute.
    await setOpen(api, true);
    await expect.poll(async () => (await (await page.request.get('/')).text()).includes('href="/map"'), { timeout: 75_000, intervals: [3000] }).toBe(true);
    await expect.poll(async () => (await page.request.get('/map/data/listings')).status(), { timeout: 10_000 }).toBe(200);
});

test('find a place by town, by zooming and at a shared address', async ({ page }) => {
    test.setTimeout(150_000);
    page.setDefaultTimeout(15_000);
    const seen = watch(page);
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await page.goto('/');
    await page.locator('nav.dp-sitenav a[href="/map"]').click();
    await ready(page);
    await drawn(page);
    await expect(page.locator('[data-map-counts]')).toHaveText('4 places in 2 countries');
    await expect(rows(page)).toHaveText(['Corner Cafe', 'Home Bakery', 'Manila Repairs', 'Upstairs Books']);
    if (shots) { await page.waitForTimeout(5000); await page.screenshot({ path: `${shots}/map-world.png` }); }
    await expectNoSeriousA11yViolations(page);

    // By town.
    await page.getByRole('combobox').fill('Berlin');
    await page.getByRole('option', { name: /^Berlin.*Germany/ }).first().click();
    await expect(rows(page)).toHaveText(['Corner Cafe', 'Upstairs Books']);
    await expect(page.locator('.map-row-far').first()).toContainText('km');
    if (shots) { await page.waitForTimeout(3000); await page.screenshot({ path: `${shots}/map-town.png` }); }

    // The two at one address share a group; clicking it lists both, and each can be opened.
    const canvas = page.locator('[data-map-canvas] canvas');
    await page.getByRole('button', { name: /Corner Cafe/ }).click();
    const card = page.locator('[data-map-card]');
    await expect(card).toContainText('Teststrasse 12, Berlin');
    await expect(card.getByRole('link', { name: 'example.org' })).toHaveAttribute('rel', /noopener/);
    if (shots) { await page.waitForTimeout(1000); await page.screenshot({ path: `${shots}/map-card.png` }); }
    await expectNoSeriousA11yViolations(page);
    await page.getByRole('button', { name: 'Back to the list' }).click();
    const middle = async () => { const b = await canvas.boundingBox(); return { x: b.x + b.width / 2, y: b.y + b.height / 2 }; };
    await expect(async () => {
        const m = await middle();
        await page.mouse.click(m.x, m.y);
        await expect(page.locator('[data-map-title]')).toContainText('2 places here', { timeout: 1500 });
    }).toPass();
    await page.getByRole('button', { name: /Upstairs Books/ }).click();
    await expect(card.locator('.map-card-name')).toHaveText('Upstairs Books');
    const maps = card.locator('.map-card-go a');
    await expect(maps).toHaveCount(3);
    await expect(maps.first()).toHaveAttribute('href', /52\.52437,13\.41053/);
    await page.keyboard.press('Escape');
    await expect(card).toBeHidden();

    // An area: no exact address, and directions to its middle.
    await page.goto(`/map#id=${homeId}`);
    await expect(card.locator('.map-card-name')).toHaveText('Home Bakery');
    await expect(card).toContainText('Goes to the area, not the exact address.');
    const shown = await card.innerHTML();
    for (const exact of ['14.6123', '121.0234']) expect(shown).not.toContain(exact);
    if (shots) { await page.waitForTimeout(1000); await page.screenshot({ path: `${shots}/map-area.png` }); }

    // By moving the map: the list follows.
    await page.goto('/map');
    await page.reload();
    await ready(page);
    await drawn(page);
    await expect(rows(page)).toHaveCount(4);
    await canvas.focus();
    for (let i = 0; i < 4; i++) { await page.keyboard.press('='); await page.waitForTimeout(150); }
    await expect(page.locator('[data-map-title]')).toContainText('in this part of the map');

    expect(seen.outside).toEqual([]);
    expect(seen.errors).toEqual([]);
});

test('groups open wherever they are on the globe', async ({ page }) => {
    test.setTimeout(120_000);
    await page.emulateMedia({ reducedMotion: 'reduce' });
    // Pairs 200 km apart, from the middle of the opening view to near its edge.
    const spots = [[25, 10], [25, -45], [25, 65], [70, 10], [-25, 10]];
    await page.route(DATA, (r) => r.fulfill({ json: list(spots.flatMap(([lat, lon], i) => [{ name: `West ${i}`, lat, lon }, { name: `East ${i}`, lat, lon: lon + 2 }])) }));
    for (const [i, [lat, lon]] of spots.entries()) {
        await page.goto('/map');
        if (i) await page.reload();
        await ready(page);
        await drawn(page);
        await expect(rows(page)).toHaveCount(10);
        // The page keeps its map to itself, so work out where the group is from the globe's size and middle.
        const box = await page.locator('[data-map-canvas] canvas').boundingBox();
        const at = onGlobe(box, lat, lon + 1);
        await expect(async () => {
            await page.mouse.click(at.x, at.y);
            await expect(rows(page)).toHaveText([`East ${i}`, `West ${i}`], { timeout: 2000 });
        }, `group ${i}`).toPass({ timeout: 15_000 });
    }
});

/** Where a point is on the screen while the page shows its opening view: 25 north, 10 east, zoom 1.4. */
function onGlobe(box, lat, lon) {
    const rad = Math.PI / 180, [cLat, cLon] = [25 * rad, 10 * rad], [a, o] = [lat * rad, lon * rad];
    const radius = (512 * 2 ** 1.4) / (2 * Math.PI) / Math.cos(cLat);
    // MapLibre looks from 1.5 screen heights away.
    const away = 1.5 * box.height;
    const x = Math.cos(a) * Math.sin(o - cLon);
    const y = Math.cos(cLat) * Math.sin(a) - Math.sin(cLat) * Math.cos(a) * Math.cos(o - cLon);
    const z = Math.sin(cLat) * Math.sin(a) + Math.cos(cLat) * Math.cos(a) * Math.cos(o - cLon);
    const scale = away / (away + radius * (1 - z));
    return { x: box.x + box.width / 2 + x * radius * scale, y: box.y + box.height / 2 - y * radius * scale };
}

test('near me stays in the browser, and refusing it leads to the search', async ({ browser }) => {
    test.setTimeout(90_000);
    // With the usual motion here, unlike the other journeys.
    const context = await browser.newContext({ geolocation: { latitude: 14.55432, longitude: 121.04567 }, permissions: ['geolocation'] });
    const page = await context.newPage();
    const seen = watch(page);
    await page.goto('/map');
    await ready(page);
    await drawn(page);
    await page.getByRole('button', { name: 'Near me' }).click();
    await expect(rows(page).first()).toHaveText('Home Bakery');
    await expect(page.locator('.map-row-far').first()).toContainText('about');
    await expect(page.locator('[data-map-title]')).toContainText('closest to you first');
    // Back from a card while the map is still flying: the row keeps the focus when it lands.
    await rows(page).first().click();
    await page.keyboard.press('Enter');
    const first = page.locator('.map-row').first();
    await expect(first).toBeFocused();
    await page.waitForTimeout(3500);
    await expect(first).toBeFocused();
    const before = seen.bodies.length;
    const box = await page.locator('[data-map-canvas] canvas').boundingBox();
    await page.mouse.move(box.x + 300, box.y + 300);
    await page.mouse.down();
    await page.mouse.move(box.x + 120, box.y + 200, { steps: 5 });
    await page.mouse.up();
    await page.waitForTimeout(500);
    // Blazor's connection keeps itself alive; nothing else may be sent, and never the position.
    expect(seen.bodies.slice(before).filter((b) => /^http/.test(b))).toEqual([]);
    for (const part of ['14.55', '121.04']) expect(seen.bodies.filter((b) => b.includes(part))).toEqual([]);
    expect(page.url()).not.toContain('14.');
    expect(seen.outside).toEqual([]);
    await context.close();

    const refusing = await browser.newContext({ permissions: [] });
    const other = await refusing.newPage();
    await other.addInitScript(() => { navigator.geolocation.getCurrentPosition = (_, no) => no({ code: 1 }); });
    await other.goto('/map');
    await ready(other);
    await other.getByRole('button', { name: 'Near me' }).click();
    await expect(other.getByText('Search for a town instead.')).toBeVisible();
    await expect(other.getByRole('combobox')).toBeFocused();
    await refusing.close();
});

test('what fails is said, and the rest keeps working', async ({ page, browser }) => {
    test.setTimeout(120_000);
    await page.emulateMedia({ reducedMotion: 'reduce' });
    // The list.
    await page.route(DATA, (r) => r.fulfill({ status: 502, json: { error: 'unavailable' } }));
    await page.goto('/map');
    await expect(page.getByText("The places couldn't be loaded")).toBeVisible();
    await expect(page.locator('[data-map-canvas]')).toBeHidden();
    await page.unroute(DATA);
    // The borders, and town search.
    await page.route('**/data/map/borders.json', (r) => r.abort());
    await page.route('**/map/data/places', (r) => r.abort());
    await page.getByRole('button', { name: 'Try again' }).click();
    await ready(page);
    await page.reload();
    await ready(page);
    await expect(page.getByText("Some of the map couldn't load.")).toBeVisible();
    await expect(rows(page)).toHaveCount(4);
    await page.unroute('**/data/map/borders.json');
    await page.getByRole('button', { name: 'Retry' }).click();
    await expect(page.locator('[data-map-partial]')).toBeHidden();
    await page.getByRole('combobox').fill('corner');
    await expect(page.getByText("Searching for towns isn't possible right now.")).toBeVisible();
    await page.keyboard.press('Enter');
    await expect(page.locator('.map-card-name')).toHaveText('Corner Cafe');
    // A link to a place that has gone.
    await page.goto('/map#id=lst_gone');
    await page.reload();
    await expect(page.getByText('This place is no longer on the map.')).toBeVisible();
    await expect(rows(page)).toHaveCount(4);
    // Nothing at all yet.
    await page.route(DATA, (r) => r.fulfill({ json: list([]) }));
    await page.reload();
    await expect(page.getByText('Be the first.')).toBeVisible();
    await expectNoSeriousA11yViolations(page);

    // A browser that can't draw the map.
    const context = await browser.newContext();
    const plain = await context.newPage();
    await plain.addInitScript(() => {
        const real = HTMLCanvasElement.prototype.getContext;
        HTMLCanvasElement.prototype.getContext = function (kind, ...rest) { return /webgl/.test(kind) ? null : real.call(this, kind, ...rest); };
    });
    await plain.goto('/map');
    await ready(plain);
    await expect(plain.getByText("This browser can't show the map.")).toBeVisible();
    await plain.getByRole('combobox').fill('Manila');
    await plain.getByRole('option', { name: /^Manila.*Philippines/ }).filter({ hasNotText: 'Store' }).first().click();
    await expect(rows(plain).first()).toHaveText(/Manila Repairs|Home Bakery/);
    await expect(rows(plain)).toHaveCount(4);
    await context.close();
});

test('the whole story by keyboard, on a phone, in the dark', async ({ browser }) => {
    test.setTimeout(120_000);
    const context = await browser.newContext({ viewport: { width: 390, height: 844 }, reducedMotion: 'reduce', colorScheme: 'dark', hasTouch: true });
    const page = await context.newPage();
    const seen = watch(page);
    await page.addInitScript(() => localStorage.setItem('dp-theme', 'dark'));
    await page.goto('/map');
    await ready(page);
    await drawn(page);
    if (shots) { await page.waitForTimeout(5000); await page.screenshot({ path: `${shots}/map-phone.png` }); }
    await expectNoSeriousA11yViolations(page);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth && document.documentElement.scrollHeight <= innerHeight)).toBe(true);

    // The three heights.
    const panel = page.locator('[data-map-panel]');
    const handle = page.locator('[data-map-handle]');
    await handle.focus();
    await page.keyboard.press('Enter');
    await expect(panel).toHaveAttribute('data-size', 'full');
    await page.keyboard.press('Enter');
    await expect(panel).toHaveAttribute('data-size', 'peek');
    await expect(page.locator('[data-map-canvas] canvas')).toBeVisible();
    if (shots) { await page.waitForTimeout(500); await page.screenshot({ path: `${shots}/map-phone-peek.png` }); }

    // Search, choose with the arrows, open, go back.
    const search = page.getByRole('combobox');
    await page.keyboard.press('Tab');
    await expect(search).toBeFocused();
    await page.keyboard.type('Berl');
    await expect(page.getByRole('option', { name: /^Berlin.*Germany/ }).first()).toBeVisible();
    await page.keyboard.press('ArrowDown');
    await expect(search).toHaveAttribute('aria-activedescendant', 'map-option-0');
    await page.keyboard.press('Escape');
    await expect(search).toHaveValue('');
    await page.keyboard.type('Berlin');
    await page.keyboard.press('Enter');
    await expect(rows(page)).toHaveText(['Corner Cafe', 'Upstairs Books']);
    await page.keyboard.press('Tab');
    await page.keyboard.press('Tab');
    await expect(page.locator('.map-row').first()).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(page.getByRole('button', { name: 'Back to the list' })).toBeFocused();
    await expect(page.locator('[data-map-card]')).toContainText('Teststrasse 12, Berlin');
    if (shots) { await page.waitForTimeout(1000); await page.screenshot({ path: `${shots}/map-phone-card.png` }); }
    await expectNoSeriousA11yViolations(page);
    await page.keyboard.press('Enter');
    await expect(page.locator('.map-row').first()).toBeFocused();
    expect(seen.outside).toEqual([]);
    expect(seen.errors).toEqual([]);
    await context.close();
});
