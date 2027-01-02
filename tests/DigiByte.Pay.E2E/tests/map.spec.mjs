// Journeys (specs/048 US1): anyone finds a place that takes DGB on the merchant map, by town, by zooming and by keyboard.
import { DatabaseSync } from 'node:sqlite';
import { expect } from '@playwright/test';
import { operator, testIdentity } from '../scripts/digi-id.mjs';
import { webUrl } from '../servers.mjs';
import { fakeStreets, isStreets, test } from './streets.mjs';
import { apiContext, bearer, digiIdSignin, seedMerchant, settleAnimations, expectNoSeriousA11yViolations } from './helpers.mjs';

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
let reviewer, owner, homeId;
const setOpen = async (api, open) => expect((await api.put('/v1/pay/operator/map/open', { headers: bearer(reviewer.token), data: { open } })).ok()).toBe(true);

/** Collects what must not happen: requests to other machines, and script errors. Streets are kept apart: they may be loaded, but only close up. */
function watch(page) {
    const seen = { outside: [], streets: [], errors: [], bodies: [] };
    page.on('request', (r) => {
        if (/^(https?|wss?):/.test(r.url()) && new URL(r.url()).hostname !== 'localhost') (isStreets(r.url()) ? seen.streets : seen.outside).push(r.url());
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
    owner = await patiently(() => digiIdSignin(api, merchantOfAll));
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

const linked = async (api) => (await (await api.get(`${webUrl}/`)).text()).includes('href="/map"');
/** Pay.Web reads whether the map is open once a minute, so after a failed run (a retry) it may still think so. */
async function close(api) {
    await setOpen(api, false);
    await expect.poll(() => linked(api), { timeout: 75_000, intervals: [1000, 3000] }).toBe(false);
}

test('an owner adds a business while the map is closed', async ({ browser }) => {
    test.setTimeout(225_000);
    const api = await apiContext();
    await close(api);
    const context = await browser.newContext({ viewport: { width: 390, height: 844 }, reducedMotion: 'reduce', colorScheme: 'dark' });
    await context.addInitScript(() => localStorage.setItem('dp-theme', 'dark'));
    const page = await context.newPage();
    const seen = watch(page);
    await page.goto('/');
    await page.getByRole('link', { name: 'Add your business to the map' }).click();
    const name = page.getByLabel('Name of your business');
    const add = page.getByRole('button', { name: 'Add my business' });
    await expect(add).toBeEnabled();
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.screenshot({ path: `${shots}/add-business-phone.png`, fullPage: true });
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);

    // Listed already, but on a closed map nobody is told.
    await name.fill('Corner Cafe');
    await page.getByRole('button', { name: 'Add my business' }).click();
    await expect(page.getByRole('alert')).toContainText('Choose a category');
    await expect(page.getByRole('radio', { name: 'Food and drink' })).toBeFocused();
    await expectNoSeriousA11yViolations(page);
    await page.getByRole('radio', { name: 'Food and drink' }).check();
    await page.getByLabel('Address').fill('Teststrasse 12');
    await page.getByRole('combobox', { name: 'Town', exact: true }).fill('Berlin');
    await expect(page.getByRole('option', { name: /^Berlin.*Germany/ }).first()).toBeVisible();
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('Enter');
    await page.getByLabel('DigiByte (DGB)').check();
    await page.getByLabel('Where can we see that you take DigiByte?').fill('example.org/we-take-dgb');
    // Their card, as it will look. A file that is no picture is refused on the spot; what was typed stays.
    const card = page.locator('[data-add-preview] .map-card');
    await expect(card.locator('.map-card-name')).toHaveText('Corner Cafe');
    await expect(card).toContainText('Teststrasse 12, Berlin, Germany');
    await expect(card).toContainText('Takes DGB');
    const photo = page.locator('[data-add-picture=photo]');
    await photo.locator('input').setInputFiles({ name: 'a.jpg', mimeType: 'image/jpeg', buffer: Buffer.from('not a picture') });
    await expect(photo.getByRole('alert')).toContainText("can't be read as a picture");
    const drawing = Buffer.from('<svg xmlns="http://www.w3.org/2000/svg" width="900" height="600"><rect width="900" height="600" fill="#0a6"/></svg>');
    for (const kind of ['logo', 'photo']) await page.locator(`[data-add-picture=${kind}] input`).setInputFiles({ name: 'a.svg', mimeType: 'image/svg+xml', buffer: drawing });
    await expect(card.locator('.map-card-photo')).toBeVisible();
    await expect(card.locator('.map-card-logo')).toBeVisible();
    await page.getByRole('button', { name: 'Remove the logo' }).click();
    await expect(page.getByRole('button', { name: 'Add a logo' })).toBeFocused();
    await expect(card.locator('.map-card-logo')).toHaveCount(0);
    // Where they are now: too far from the town first, then right, then moved on the map.
    const note = page.locator('[data-suggest-pin-note]');
    await context.grantPermissions(['geolocation']);
    await context.setGeolocation({ latitude: 48.85, longitude: 2.35, accuracy: 10 });
    await page.getByRole('button', { name: 'Use my location' }).click();
    await expect(note).toHaveText('Pin placed where you are. Move it if needed.');
    await page.getByRole('button', { name: 'Add my business' }).click();
    await expect(page.getByRole('alert')).toContainText('far from the town');
    await page.getByRole('button', { name: 'Remove the pin' }).click();
    await expect(page.locator('[data-suggest-pin-map]')).toBeHidden();
    await context.setGeolocation({ latitude: 52.531, longitude: 13.402, accuracy: 400 });
    await page.getByRole('button', { name: 'Use my location' }).click();
    await expect(note).toContainText('off by about 400 m');
    await expect(page.locator('[data-suggest-pin-map] canvas')).toBeVisible();
    await page.locator('button.map-pin').focus();
    await page.keyboard.press('Shift+ArrowUp');
    await expect(note).toHaveText('Pin placed.');
    await expect(page.getByRole('link', { name: /Street View/ })).toHaveAttribute('href', /viewpoint=52\.53/);
    await expectNoSeriousA11yViolations(page);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
    if (shots) { await page.waitForTimeout(800); await page.screenshot({ path: `${shots}/add-business-pin.png`, fullPage: true }); }
    await page.route('**/map/data/suggestions', (r) => r.fulfill({ status: 502, json: { error: 'x' } }), { times: 1 });
    await page.getByRole('button', { name: 'Add my business' }).click();
    await expect(page.getByRole('alert')).toContainText('What you typed is still here');
    await expect(name).toHaveValue('Corner Cafe');
    await page.getByRole('button', { name: 'Add my business' }).click();
    await expect(page.getByRole('heading', { name: 'Thank you. We have your details.' })).toBeFocused();
    await expect(page.getByText('once it opens')).toBeVisible();
    await expect(page.locator('[data-add-sent-card] .map-card-photo')).toBeVisible();
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.screenshot({ path: `${shots}/add-business-sent.png` });
    await page.getByRole('button', { name: 'Add another business' }).click();
    await expect(name).toBeFocused();
    await expect(name).toHaveValue('');
    await expect(page.getByRole('button', { name: 'Add a photo' })).toBeVisible();
    // The menu is live although the page isn't.
    await page.getByRole('button', { name: 'Open menu' }).click();
    await expect(page.getByRole('dialog', { name: 'Menu' })).toBeVisible();
    expect([seen.outside, seen.errors]).toEqual([[], []]);
    await context.close();

    // The operator has it, next to the store it may be. Turned down, so that the other journeys start without it.
    const headers = bearer(reviewer.token);
    const { suggestions } = await (await api.get('/v1/pay/operator/map', { headers })).json();
    const added = suggestions.find((s) => s.name === 'Corner Cafe');
    expect(added.similar.length).toBeGreaterThan(0);
    expect(added.lat).toBeGreaterThan(52.531);
    expect(added.lon).toBeCloseTo(13.402, 4);
    expect(added.proofUrl).toBe('https://example.org/we-take-dgb');
    expect(added.pictures.map((p) => p.kind)).toEqual(['photo']);
    const desk = await browser.newContext({ reducedMotion: 'reduce' });
    const op = await desk.newPage();
    await seedMerchant(op, reviewer);
    await op.goto('/operator/map');
    await op.locator('[data-tab=suggestions]').click();
    const item = op.locator(`[data-map-item="${added.id}"]`);
    await expect(item.locator('.map-card-photo')).toBeVisible();
    await expect(item).toContainText('Approving the place shows it to everyone');
    if (shots) await op.screenshot({ path: `${shots}/add-business-review.png` });
    await desk.close();
    const rejected = await api.post(`/v1/pay/operator/map/places/${added.id}/reject`, { headers, data: { version: added.version, reason: 'Test' } });
    expect(rejected.ok(), await rejected.text()).toBe(true);
});

test('while closed only an operator sees the map; then it opens', async ({ page, browser }) => {
    test.setTimeout(300_000);
    const api = await apiContext();
    await close(api);
    await page.goto('/map');
    await expect(page.getByRole('heading', { name: "The merchant map isn't available." })).toBeVisible();
    await expect(page.locator('a[href="/map"]')).toHaveCount(0);
    await expect.poll(async () => (await page.request.get('/map/data/listings')).status(), { timeout: 75_000, intervals: [1000, 3000] }).toBe(404);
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

    await setOpen(api, true);
    await expect.poll(() => linked(api), { timeout: 75_000, intervals: [3000] }).toBe(true);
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

    // The menu fits with "Map" in it: as links where there is room, otherwise behind the button.
    for (const [width, links] of [[820, false], [1139, false], [1140, true]]) {
        await page.setViewportSize({ width, height: 720 });
        await expect(page.locator('nav.dp-sitenav a[href="/map"]')).toBeVisible({ visible: links });
        expect(await page.locator('nav.dp-sitenav').evaluate((nav) => nav.scrollWidth <= nav.clientWidth && nav.offsetHeight < 76), `${width}`).toBe(true);
    }
    await page.setViewportSize({ width: 1280, height: 720 });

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
    // The way there comes first, in the maps this device has; the others are further down.
    const way = card.locator('.map-card-main').getByRole('link', { name: /^Directions/ });
    await expect(way).toHaveAttribute('href', /(google|apple)\.com.*52\.52437(,|%2C)13\.41053/);
    const maps = card.locator('.map-card-go a');
    await expect(maps).toHaveCount(3);
    await expect(maps.last()).toHaveAttribute('href', /map_action=pano&viewpoint=52\.52437%2C13\.41053/);
    await expect(maps.first()).toHaveAttribute('href', /52\.52437,13\.41053/);
    await page.keyboard.press('Escape');
    await expect(card).toBeHidden();

    // An area: no exact address, and directions to its middle.
    await page.goto(`/map#id=${homeId}`);
    await expect(card.locator('.map-card-name')).toHaveText('Home Bakery');
    await expect(card).toContainText('Goes to the area, not the exact address.');
    await expect(card).not.toContainText('Street View');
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
        // Opening the same address again is a reload, which goes back to where the map was.
        await page.goto('about:blank');
        await page.goto('/map');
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

/** Where a point is on the screen while the page shows its opening view: 25 north, 10 east, the globe 74% of the smaller side. */
function onGlobe(box, lat, lon) {
    const rad = Math.PI / 180, [cLat, cLon] = [25 * rad, 10 * rad], [a, o] = [lat * rad, lon * rad];
    // MapLibre looks from 1.5 screen heights away.
    const away = 1.5 * box.height, seen = 0.37 * Math.min(box.width, box.height);
    const radius = (seen ** 2 + seen * Math.hypot(seen, away)) / away;
    const x = Math.cos(a) * Math.sin(o - cLon);
    const y = Math.cos(cLat) * Math.sin(a) - Math.sin(cLat) * Math.cos(a) * Math.cos(o - cLon);
    const z = Math.sin(cLat) * Math.sin(a) + Math.cos(cLat) * Math.cos(a) * Math.cos(o - cLon);
    const scale = away / (away + radius * (1 - z));
    return { x: box.x + box.width / 2 + x * radius * scale, y: box.y + box.height / 2 - y * radius * scale };
}

for (const theme of ['light', 'dark']) test(`pointing at a pin says what is there, without asking DigiPay (${theme})`, async ({ page }) => {
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await page.addInitScript((t) => localStorage.setItem('dp-theme', t), theme);
    const errors = [], cards = [];
    page.on('pageerror', (e) => errors.push(String(e)));
    page.on('request', (r) => { if (/listings\/./.test(r.url())) cards.push(r.url()); });
    // One of each kind around a town, from the middle outwards; two at one address; an area.
    const allDay = Object.fromEntries(['mon', 'tue', 'wed', 'thu', 'fri', 'sat', 'sun'].map((d) => [d, ['00:00-00:00']]));
    const at = (x, y) => ({ lat: 52.52 + y * 0.006, lon: 13.4 + x * 0.018 });
    await page.route(DATA, (r) => r.fulfill({ json: list([
        { name: 'Corner Cafe', ...at(0, 0), hours: allDay, tz: 'Europe/Berlin', new: true, paid: true, dd: true },
        { name: 'Blue Note Records', ...at(1, 1), cat: 'shopping', kind: 'place' },
        ...['shopping', 'services', 'travel', 'health', 'entertainment', 'other'].map((cat, i) => ({ name: `Shop ${cat}`, cat, ...at(i % 3 - 1, i < 3 ? -1 : -2) })),
        ...['food', 'services', 'travel'].map((cat, i) => ({ name: `Community ${cat}`, cat, kind: 'place', ...at(i - 1, 2) })),
        { name: 'Home Bakery', ...at(-1, 1), approx: true },
    ]) }));
    // The API doesn't know these places and would say that they are gone.
    await page.route(`${DATA}/*`, (r) => r.fulfill({ json: { ...list([{ name: 'Corner Cafe', ...at(0, 0) }]).items[0], address: 'Teststrasse 12, Berlin' } }));
    await page.goto('/map#at=52.52,13.4,13');
    await ready(page);
    await drawn(page);
    await expect(rows(page).first()).toBeVisible();
    const box = await page.locator('[data-map-canvas] canvas').boundingBox();
    const centre = { x: box.x + box.width / 2, y: box.y + box.height / 2 };
    const preview = page.locator('.map-preview');
    // The pin stands on its place.
    await expect(async () => {
        await page.mouse.move(centre.x + 200, centre.y + 40);
        await page.mouse.move(centre.x, centre.y - 18);
        await expect(preview).toBeVisible({ timeout: 1000 });
    }).toPass({ timeout: 15_000 });
    for (const text of ['DigiPay store · Food and drink', 'Corner Cafe', 'New', 'Takes DGB', 'Takes DigiDollar', 'Open now', 'Recently paid with DGB']) await expect(preview).toContainText(text);
    await expectNoSeriousA11yViolations(page);
    if (shots) { await page.waitForTimeout(500); await page.screenshot({ path: `${shots}/map-preview-${theme}.png` }); }
    expect(cards).toEqual([]);
    // Escape and moving away hide it; a click opens the card instead.
    await page.keyboard.press('Escape');
    await expect(preview).toHaveCount(0);
    await page.mouse.move(centre.x + 200, centre.y + 40);
    await page.mouse.move(centre.x, centre.y - 18);
    await expect(preview).toBeVisible();
    await page.mouse.move(centre.x + 200, centre.y + 40);
    await expect(preview).toHaveCount(0);
    await page.mouse.click(centre.x, centre.y - 18);
    await expect(page.locator('[data-map-card] .map-card-name')).toHaveText('Corner Cafe');
    await expect(page.locator('[data-map-card]')).toContainText('Teststrasse 12, Berlin');
    await expect(preview).toHaveCount(0);
    expect(errors).toEqual([]);
});

test("the card keeps the focus when a place's details arrive", async ({ page }) => {
    test.setTimeout(90_000);
    const one = list([{ name: 'Corner Cafe', lat: 52.52, lon: 13.4 }]);
    let arrive;
    const held = new Promise((done) => { arrive = done; });
    await page.route(DATA, (r) => r.fulfill({ json: one }));
    await page.route(`${DATA}/*`, async (r) => { await held; await r.fulfill({ json: { ...one.items[0], address: 'Teststrasse 12, Berlin' } }); });
    await page.goto('/map#at=52.52,13.4,13');
    await ready(page);
    await rows(page).first().click();
    const card = page.locator('[data-map-card]');
    const report = card.getByRole('button', { name: /^Report/ });
    await report.focus();
    arrive();
    await expect(card).toContainText('Teststrasse 12, Berlin');
    await expect(report).toBeFocused();
});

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
    // Blazor's connection keeps itself alive; nothing else may be sent but for the streets around the opened place, and never the position.
    expect(seen.bodies.slice(before).filter((b) => /^http/.test(b) && !isStreets(b.split(' ')[0]))).toEqual([]);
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

/** The colour of the map a little above and left of its middle. */
async function colour(page) {
    const box = await page.locator('[data-map-canvas] canvas').boundingBox();
    const png = await page.screenshot({ clip: { x: box.x + box.width / 2 - 150, y: box.y + box.height / 2 - 100, width: 1, height: 1 } });
    return page.evaluate(async (data) => {
        const c = new OffscreenCanvas(1, 1).getContext('2d');
        c.drawImage(await createImageBitmap(await (await fetch(`data:image/png;base64,${data}`)).blob()), 0, 0);
        return [...c.getImageData(0, 0, 1, 1).data].slice(0, 3).join();
    }, png.toString('base64'));
}
const WATER = '197,217,236', PLAIN = '255,255,255';

test('streets show close up, are asked for only then, and the map goes on without them', async ({ page, context }) => {
    test.setTimeout(90_000);
    await page.emulateMedia({ reducedMotion: 'reduce', colorScheme: 'light' });
    const seen = watch(page);
    await page.goto('/map');
    await ready(page);
    await drawn(page);
    await page.waitForTimeout(1500);
    const credit = page.locator('.maplibregl-ctrl-attrib');
    await expect(credit).toBeHidden();
    expect(seen.streets).toEqual([]);
    // The made-up streets are all water.
    await page.getByRole('combobox').fill('Berlin');
    await page.getByRole('option', { name: /^Berlin.*Germany/ }).first().click();
    await expect.poll(() => colour(page)).toBe(WATER);
    for (const name of ['OpenFreeMap', '© OpenMapTiles', '© OpenStreetMap']) await expect(credit.getByRole('link', { name })).toBeVisible();
    // Not the credit in the answer, which would be put on the page as HTML.
    await expect(credit).not.toContainText('Evil');
    await expect(rows(page)).toHaveCount(2);
    await expectNoSeriousA11yViolations(page);
    // The other theme.
    await page.getByRole('button', { name: /dark/i }).first().click();
    await expect.poll(() => colour(page)).toBe('0,21,41');
    expect([seen.outside, seen.errors]).toEqual([[], []]);

    // Without streets the simple map stays, says so, and tries again.
    await context.route(isStreets, (r) => r.abort());
    await page.evaluate(() => localStorage.setItem('dp-theme', 'light'));
    await page.goto('about:blank');
    await page.goto('/map#at=52.52437,13.41053,14');
    await ready(page);
    await expect(page.locator('[data-map-partial]')).toBeVisible();
    await expect(rows(page)).toHaveCount(2);
    expect(await colour(page)).toBe(PLAIN);
    await context.unroute(isStreets);
    await fakeStreets(context);
    await page.getByRole('button', { name: 'Retry' }).click();
    await expect.poll(() => colour(page)).toBe(WATER);
    await expect(page.locator('[data-map-partial]')).toBeHidden();
});

test('"Near me" shows streets only once the map is moved', async ({ browser }) => {
    const context = await browser.newContext({ reducedMotion: 'reduce', geolocation: { latitude: 52.52, longitude: 13.405 }, permissions: ['geolocation'] });
    const page = await context.newPage();
    const seen = watch(page);
    await page.route(DATA, (r) => r.fulfill({ json: list([1, 2, 3].map((n) => ({ name: `Shop ${n}`, lat: 52.52 + n * 0.004, lon: 13.4 + n * 0.004 }))) }));
    // Also when the map was close up, with streets, before.
    await page.goto('/map#at=48.85,2.35,14');
    await ready(page);
    await drawn(page);
    await expect.poll(() => seen.streets.length).toBeGreaterThan(1);
    await page.waitForTimeout(1000);
    const before = seen.streets.length;
    const why = page.getByText('Move the map to see streets.');
    await page.getByRole('button', { name: 'Near me' }).click();
    await expect(why).toBeVisible();
    await expect(rows(page)).toHaveCount(3);
    const canvas = page.locator('[data-map-canvas] canvas');
    await canvas.focus();
    for (let i = 0; i < 2; i++) { await page.keyboard.press('='); await page.waitForTimeout(400); }
    await page.waitForTimeout(800);
    expect(seen.streets.slice(before)).toEqual([]);
    await page.keyboard.press('ArrowRight');
    await expect.poll(() => seen.streets.length).toBeGreaterThan(before);
    await expect(why).toBeHidden();
    expect([seen.outside, seen.errors]).toEqual([[], []]);
    await context.close();
});

const title = (page) => page.locator('[data-map-title]');
const chip = (page, name) => page.getByRole('group', { name: 'Filters' }).getByRole('button', { name, exact: true });
const VARIED = [
    { name: 'Always Cafe', lat: 48.8566, lon: 2.3522, cc: 'FR', dd: true, tz: 'Europe/Paris', hours: Object.fromEntries(['mon', 'tue', 'wed', 'thu', 'fri', 'sat', 'sun'].map((d) => [d, ['00:00-00:00']])) },
    { name: 'Lyon Lunch', lat: 45.764, lon: 4.8357, cc: 'FR', dd: true },
    { name: 'Paris Books', lat: 48.86, lon: 2.35, cc: 'FR', cat: 'shopping', dd: true },
    { name: 'Sydney Shop', lat: -33.8688, lon: 151.2093, cc: 'AU', cat: 'shopping' },
];

test('filters narrow map and list down, and a link opens the same view without telling DigiPay where', async ({ browser }) => {
    test.setTimeout(120_000);
    const context = await browser.newContext({ reducedMotion: 'reduce', permissions: ['clipboard-read', 'clipboard-write'] });
    const page = await context.newPage();
    await page.route(DATA, (r) => r.fulfill({ json: list(VARIED) }));
    await page.goto('/map');
    await ready(page);
    await drawn(page);
    // By keyboard: each acts at once, the count is announced, and the focus stays on the filter.
    await chip(page, 'Food and drink').focus();
    await page.keyboard.press('Space');
    await expect(chip(page, 'Food and drink')).toHaveAttribute('aria-pressed', 'true');
    await expect(chip(page, 'Food and drink')).toBeFocused();
    await expect(rows(page)).toHaveText(['Always Cafe', 'Lyon Lunch']);
    await expect(title(page)).toHaveText('All 2 matching places');
    await expect(title(page)).toHaveAttribute('aria-live', 'polite');
    await chip(page, 'Open now').click();
    await expect(rows(page)).toHaveText(['Always Cafe']);
    await expect(title(page)).toHaveText('1 matching place');
    if (shots) { await page.waitForTimeout(2500); await page.screenshot({ path: `${shots}/map-filters.png` }); }
    await expectNoSeriousA11yViolations(page);
    await chip(page, 'Open now').click();
    await chip(page, 'Shopping').click();
    await chip(page, 'Takes DigiDollar').click();
    await expect(rows(page)).toHaveText(['Always Cafe', 'Lyon Lunch', 'Paris Books']);

    // Nothing fits here: the closest that does, or no filters.
    await page.getByRole('combobox').fill('Sydney');
    await page.getByRole('option', { name: /^Sydney.*Australia/ }).filter({ hasNotText: 'Store' }).first().click();
    await expect(title(page)).toHaveText('No matching places in this part of the map');
    await expect(page.getByRole('button', { name: /^Go to the closest: / })).toBeVisible();
    await page.getByRole('button', { name: 'Clear the filters' }).click();
    await expect(rows(page)).toHaveText(['Sydney Shop']);
    await expect(title(page)).toBeFocused();
    await expect(page.getByRole('button', { name: 'Clear all' })).toBeHidden();

    // A view of Paris, as a link.
    await chip(page, 'Food and drink').click();
    await chip(page, 'Shopping').click();
    await page.getByRole('combobox').fill('Paris');
    await page.getByRole('option', { name: /^Paris.*France/ }).filter({ hasNotText: 'Store' }).first().click();
    await expect(rows(page)).toHaveCount(2);
    await page.waitForTimeout(500);
    await page.getByRole('button', { name: 'Share this view of the map' }).click();
    await expect(page.getByText('Link copied.')).toBeVisible();
    const link = await page.evaluate(() => navigator.clipboard.readText());
    expect(new URL(link).search).toBe('');
    expect(link).toMatch(/\/map#q=Paris&cat=food,shopping&at=48\.\d+,2\.\d+,\d+(\.\d)?$/);
    // The address keeps the view, but never the position.
    expect(page.url()).toContain('cat=food,shopping');
    expect(page.url()).not.toContain('&at=');
    await context.close();

    const other = await browser.newContext({ reducedMotion: 'reduce' });
    const friend = await other.newPage();
    const seen = watch(friend);
    await friend.route(DATA, (r) => r.fulfill({ json: list(VARIED) }));
    await friend.route('**/map/data/listings/lst_3', (r) => r.fulfill({ json: list(VARIED).items[3] }));
    const same = async () => {
        await ready(friend);
        await drawn(friend);
        await expect(rows(friend)).toHaveText(['Always Cafe', 'Paris Books']);
        await expect(title(friend)).toHaveText('2 matching places in this part of the map');
        await expect(chip(friend, 'Shopping')).toHaveAttribute('aria-pressed', 'true');
        await expect(friend.getByRole('combobox')).toHaveValue('Paris');
    };
    await friend.goto(link);
    await same();
    await friend.reload();
    await same();
    // Away inside the site and Back again.
    await friend.locator('nav.dp-sitenav a[href="/about"]').click();
    await expect(friend).toHaveURL(/\/about$/);
    await friend.goBack();
    await same();
    // Another link in the same tab, with a place open.
    await friend.evaluate(() => { location.hash = '#cat=shopping&at=-33.8688,151.2093,11&id=lst_3'; });
    await expect(friend.locator('.map-card-name')).toHaveText('Sydney Shop');
    await friend.getByRole('button', { name: 'Back to the list' }).click();
    await expect(rows(friend)).toHaveText(['Sydney Shop']);
    // Blazor did connect, and had something to say about this page.
    expect(seen.bodies.some((b) => !/^http/.test(b) && b.includes('/map'))).toBe(true);
    for (const part of ['&at=', '%26at', link.match(/at=(48\.\d+)/)[1], '-33.8688']) expect(seen.bodies.filter((b) => b.includes(part)), part).toEqual([]);
    expect(seen.errors).toEqual([]);
    await other.close();
});

test('Back brings the map back, also before the next page has arrived', async ({ page }) => {
    // The live connection, with the server's answers kept back while `held` is a list.
    let held = null, release = () => {};
    await page.routeWebSocket(/\/_blazor/, (ws) => {
        ws.connectToServer().onMessage((m) => (held ? held.push(m) : ws.send(m)));
        release = () => { const late = held; held = null; for (const m of late) ws.send(m); };
    });
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await page.route(DATA, (r) => r.fulfill({ json: list(VARIED) }));
    for (const [backs, on, names] of [[1, 'Shopping', ['Paris Books', 'Sydney Shop']], [2, 'Food and drink', ['Always Cafe', 'Lyon Lunch']]]) {
        await page.goto('/');
        await page.goto('/map#cat=food');
        await ready(page);
        await page.evaluate(() => { location.hash = '#cat=shopping'; });
        await expect(rows(page)).toHaveText(['Paris Books', 'Sydney Shop']);
        held = [];
        await page.locator('nav.dp-sitenav a[href="/about"]').click();
        await expect(page).toHaveURL(/\/about$/);
        await expect(page.locator('[data-map-state]')).toBeVisible();
        for (let i = 0; i < backs; i++) await page.goBack();
        release();
        // Drawn anew: the old one goes when the next page arrives.
        await expect(chip(page, on)).toHaveAttribute('aria-pressed', 'true');
        await page.waitForTimeout(500);
        await ready(page);
        await expect(chip(page, on)).toHaveAttribute('aria-pressed', 'true');
        await expect(rows(page)).toHaveText(names);
        expect(new URL(page.url()).pathname).toBe('/map');
    }
});

test('a link after "Near me" does not say where you are, until you move the map', async ({ browser }) => {
    test.setTimeout(60_000);
    const context = await browser.newContext({ reducedMotion: 'reduce', geolocation: { latitude: 48.85432, longitude: 2.34567 }, permissions: ['geolocation', 'clipboard-read', 'clipboard-write'] });
    const page = await context.newPage();
    await page.route(DATA, (r) => r.fulfill({ json: list(VARIED) }));
    await page.goto('/map');
    await ready(page);
    await drawn(page);
    const share = async () => {
        await page.evaluate(() => navigator.clipboard.writeText(''));
        await page.getByRole('button', { name: 'Share this view of the map' }).click();
        await expect.poll(() => page.evaluate(() => navigator.clipboard.readText())).toContain('/map');
        return page.evaluate(async () => `${await navigator.clipboard.readText()} ${JSON.stringify(history.state)}`);
    };
    await page.getByRole('button', { name: 'Near me' }).click();
    await expect(title(page)).toContainText('closest to you first');
    // Zooming in keeps the middle where it is.
    await page.getByRole('button', { name: 'Zoom in' }).click();
    await page.waitForTimeout(600);
    expect(await share()).not.toMatch(/[#&]at=|48\.8|2\.3/);
    await expect(page.getByText("It doesn't say where you are.")).toBeVisible();
    // Nor after opening a link that only has filters.
    await page.evaluate(() => { location.hash = '#cat=food'; });
    await expect(chip(page, 'Food and drink')).toHaveAttribute('aria-pressed', 'true');
    await page.getByRole('button', { name: 'Zoom in' }).click();
    await page.waitForTimeout(600);
    expect(await share()).not.toMatch(/[#&]at=|48\.8|2\.3/);
    await page.locator('[data-map-canvas] canvas').focus();
    await page.keyboard.press('ArrowRight');
    await page.waitForTimeout(600);
    expect(await share()).toMatch(/at=4\d\./);
    await context.close();
});

test('a long list starts with a few places and the countries, and list and map point at each other', async ({ page, browser }) => {
    test.setTimeout(120_000);
    page.setDefaultTimeout(15_000);
    const many = list([
        ...Array.from({ length: 12 }, (_, i) => ({ name: `Berlin ${i}`, lat: 52.5 + i / 50, lon: 13.4, cc: 'DE', new: i === 0, paid: i === 1 })),
        { name: 'Lima Lunch', lat: -12.05, lon: -77.04, cc: 'PE' },
        { name: 'Miami Mart', lat: 25.8, lon: -80.2, cc: 'US' }, { name: 'Anchorage Arts', lat: 61.2, lon: -149.9, cc: 'US' },
    ]);
    const open = async (on) => {
        await on.route(DATA, (r) => r.fulfill({ json: many }));
        await on.goto('/map');
        await ready(on);
        await drawn(on);
    };
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await open(page);
    const starters = page.locator('[data-map-starters]'), countries = page.locator('[data-map-countries]');
    await expect(title(page)).toHaveText('All 15 places');
    await expect(starters.locator('h3')).toHaveText(['New', 'Recently paid with DGB']);
    await expect(starters.locator('.map-row strong')).toHaveText(['Berlin 0', 'Berlin 1']);
    // The heading says it already.
    await expect(starters.locator('.map-row').first()).not.toContainText('New');
    await expect(countries).toHaveAttribute('open', '');
    await expect(rows(page)).toHaveCount(0);
    await expectNoSeriousA11yViolations(page);

    // Pointing at a row, or going there by keyboard, shows its pin, and leaving takes it away.
    await expect(async () => expect(await still(page)).toBe(true)).toPass();
    const before = await picture(page), row = starters.locator('.map-row').first();
    const shows = async (pin) => expect(async () => {
        const pixels = await changed(page, before, await picture(page));
        expect(pin ? pixels > 300 : pixels < 100, `${pixels} pixels changed`).toBe(true);
    }).toPass({ timeout: 10_000 });
    await row.hover();
    await shows(true);
    await page.mouse.move(700, 20);
    await shows(false);
    await page.keyboard.press('Tab');
    await row.focus();
    await shows(true);

    await page.getByRole('button', { name: 'Show all 15 places' }).click();
    await expect(rows(page)).toHaveCount(15);
    await expect(page.locator('[data-map-rows] .map-row').first()).toBeFocused();
    await expect(starters).toBeEmpty();
    await expect(countries).not.toHaveAttribute('open', '');

    // Close up the list is that of the map, and a pin points at its row.
    await countries.locator('summary').click();
    await page.getByRole('button', { name: /^Peru/ }).click();
    await expect(rows(page)).toHaveText(['Lima Lunch']);
    await drawn(page);
    const map = await page.locator('[data-map-canvas]').boundingBox();
    const lima = page.locator('[data-map-rows] .map-row');
    await expect(async () => {
        await page.mouse.move(map.x + map.width / 2 + 40, map.y + map.height / 2 + 60);
        await page.mouse.move(map.x + map.width / 2, map.y + map.height / 2 - 8);
        await expect(lima).toHaveClass(/is-pointed/, { timeout: 1000 });
    }).toPass();
    if (shots) await page.screenshot({ path: `${shots}/map-pointed.png` });
    await page.mouse.move(700, 20);
    await expect(lima).not.toHaveClass(/is-pointed/);

    const context = await browser.newContext({ viewport: { width: 390, height: 844 }, reducedMotion: 'reduce', hasTouch: true, isMobile: true });
    const phone = await context.newPage();
    phone.setDefaultTimeout(15_000);
    await open(phone);
    // Without touching anything.
    for (const name of ['Berlin 0', 'Berlin 1']) await expect(phone.locator('[data-map-starters] .map-row', { hasText: name })).toBeInViewport({ ratio: 1 });
    if (shots) await phone.screenshot({ path: `${shots}/map-starters-phone.png` });
    // This country is so wide that a phone shows it from as far away as the world.
    await phone.getByRole('button', { name: /^United States/ }).tap();
    await expect(title(phone)).toHaveText('United States: 2 places');
    await expect(rows(phone)).toHaveText(['Anchorage Arts', 'Miami Mart']);
    await phone.getByRole('button', { name: 'Show the other places too' }).tap();
    await expect(title(phone)).toHaveText('All 15 places');
    await context.close();
});

test('10,000 places filter and move at once', async ({ page }) => {
    test.setTimeout(90_000);
    const hours = VARIED[0].hours, zones = ['Europe/Berlin', 'Asia/Manila', 'America/New_York', 'Africa/Lagos'];
    await page.route(DATA, (r) => r.fulfill({ json: list(Array.from({ length: 10_000 }, (_, i) => ({
        name: `Shop ${i}`, lat: ((i * 37) % 1100) / 10 - 50, lon: ((i * 91) % 3500) / 10 - 175, cat: ['food', 'shopping', 'services'][i % 3], dd: i % 2 === 0, hours: i % 4 ? hours : null, tz: zones[i % 4],
    }))) }));
    await page.goto('/map');
    await ready(page);
    await drawn(page);
    await page.waitForTimeout(3000);
    if (shots) await page.screenshot({ path: `${shots}/map-many.png` });
    // From the press until the new list has been painted.
    const timed = (selector) => page.evaluate(async (wanted) => {
        const heading = document.querySelector('[data-map-title]'), before = heading.textContent, start = performance.now();
        document.querySelector(wanted).click();
        while (heading.textContent === before && performance.now() - start < 5000) await new Promise(requestAnimationFrame);
        await new Promise((done) => requestAnimationFrame(() => setTimeout(done)));
        return Math.round(performance.now() - start);
    }, selector);
    for (const [what, selector] of [['category', '[data-filter="cat=food"]'], ['open now', '[data-filter="open=1"]'], ['clear', '.map-chip-clear']]) {
        const took = await timed(selector);
        console.log(`10,000 places, ${what}: ${took} ms`);
        expect(took, what).toBeLessThan(500);
    }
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
    await page.goto('about:blank');
    await page.goto('/map#id=lst_gone');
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
    // Past "Near me", the filters and Share.
    for (let i = 0; i < 12 && !(await page.locator('.map-row').first().evaluate((e) => e === document.activeElement)); i++) await page.keyboard.press('Tab');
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

test('report a place: by keyboard, with what goes wrong said, and an operator closes it', async ({ browser }) => {
    test.setTimeout(120_000);
    const context = await browser.newContext({ viewport: { width: 390, height: 844 }, reducedMotion: 'reduce', colorScheme: 'dark' });
    await context.addInitScript(() => localStorage.setItem('dp-theme', 'dark'));
    const page = await context.newPage();
    page.setDefaultTimeout(15_000);
    const seen = watch(page);
    await page.goto('/map');
    await ready(page);
    await page.getByRole('button', { name: /Upstairs Books/ }).click();
    const open = page.getByRole('button', { name: 'Report a problem with Upstairs Books' });
    const dialog = page.getByRole('dialog', { name: 'Report Upstairs Books' });

    // Escape closes it, and the focus is back where it was.
    await open.focus();
    await page.keyboard.press('Enter');
    await expect(dialog).toBeVisible();
    await expect(dialog.getByRole('radio').first()).toBeFocused();
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.screenshot({ path: `${shots}/map-report-phone.png` });
    expect(await dialog.evaluate((d) => d.scrollWidth <= d.clientWidth && d.getBoundingClientRect().right <= innerWidth)).toBe(true);
    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();
    await expect(open).toBeFocused();

    // Without a reason nothing is sent; a refusal keeps what was typed.
    await page.keyboard.press('Enter');
    await dialog.getByRole('button', { name: 'Send report' }).click();
    await expect(dialog.getByRole('alert')).toHaveText('Choose a reason.');
    await expect(dialog.getByRole('radio').first()).toBeFocused();
    await dialog.getByRole('radio', { name: 'This is my business, please remove it' }).check();
    await expect(dialog.getByRole('link', { name: 'Merchant map' })).toBeVisible();
    await dialog.getByRole('radio', { name: 'It has closed for good' }).check();
    await expect(dialog.getByRole('link', { name: 'Merchant map' })).toBeHidden();
    await dialog.getByLabel('Anything to add?').fill('<b>Shut</b> since May');
    for (const [status, text] of [[429, 'Try again in an hour'], [502, "couldn't be sent"]]) {
        await page.route('**/map/data/reports', (r) => r.fulfill({ status, json: { error: 'x' } }), { times: 1 });
        await dialog.getByRole('button', { name: 'Send report' }).click();
        await expect(dialog.getByRole('alert')).toContainText(text);
    }
    await expect(dialog.getByLabel('Anything to add?')).toHaveValue('<b>Shut</b> since May');
    await expectNoSeriousA11yViolations(page);
    await dialog.getByRole('button', { name: 'Send report' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.locator('[data-map-message]')).toHaveText('Thanks for your report. DigiPay will look at it.');
    await expect(open).toBeFocused();
    if (shots) await page.screenshot({ path: `${shots}/map-report-sent.png` });
    // Still on the map: a report hides nothing.
    await page.getByRole('button', { name: 'Back to the list' }).click();
    await expect(page.getByRole('button', { name: /Upstairs Books/ })).toBeVisible();
    expect(seen.outside).toEqual([]);
    expect(seen.errors).toEqual([]);
    await context.close();

    // The operator.
    const desk = await browser.newContext({ reducedMotion: 'reduce' });
    const op = await desk.newPage();
    op.setDefaultTimeout(15_000);
    await seedMerchant(op, reviewer);
    await op.goto('/operator/map');
    await op.locator('[data-tab="reports"]').click();
    const item = op.locator('[data-map-item]');
    await expect(item).toHaveCount(1);
    await expect(item).toContainText('Closed for good');
    await expect(item.locator('.map-report-notes li')).toHaveText('<b>Shut</b> since May');
    await expect(item.locator('.map-card-name')).toHaveText('Upstairs Books');
    await expectNoSeriousA11yViolations(op);
    if (shots) await op.screenshot({ path: `${shots}/map-operator-reports.png`, fullPage: true });
    await item.locator('[data-resolve]').click();
    await expect(op.locator('[data-tab="reports"]')).toContainText('(0)');
    await expect(op.getByText('No open reports.')).toBeVisible();
    await desk.close();
});

test('a merchant adds a logo and a photo, and visitors see them once an operator has', async ({ browser }) => {
    test.setTimeout(150_000);
    const api = await apiContext();
    const context = await browser.newContext({ reducedMotion: 'reduce' });
    const page = await context.newPage();
    page.setDefaultTimeout(15_000);
    await seedMerchant(page, owner);
    const { listing: { id } } = await (await api.get(`/v1/pay/stores/${owner.storeId}/map-listing`, { headers: bearer(owner.token) })).json();
    const IMAGES = '../../src/DigiByte.Pay.Web/wwwroot/images/';

    await page.goto('/merchant/map');
    await expect(page.locator('[data-pin-middle]')).toBeEnabled();
    const box = (kind) => page.locator(`[data-picture="${kind}"]`);
    // A file that only says that it is a picture.
    await page.locator('#map-logo').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: Buffer.from('<script>1</script>') });
    await expect(box('logo').getByRole('alert')).toContainText("can't be read as a picture");
    const picking = page.waitForEvent('filechooser');
    await box('logo').getByRole('button', { name: 'Add a logo' }).click();
    await (await picking).setFiles(`${IMAGES}digidollar-logo-256.png`);
    await expect(box('logo').locator('[data-picture-state]')).toHaveText('Waiting for DigiPay to look at it.');
    await page.locator('#map-photo').setInputFiles(`${IMAGES}share-map.jpg`);
    await expect(box('photo').locator('[data-picture-state]')).toHaveText('Waiting for DigiPay to look at it.');
    const sizes = (at) => at.locator('.map-card-logo, .map-card-photo').evaluateAll((all) => all.map((i) => `${i.naturalWidth}x${i.naturalHeight}`).sort());
    await expect.poll(() => sizes(page.locator('[data-map-preview]'))).toEqual(['256x256', '800x450']);
    await expectNoSeriousA11yViolations(page);
    if (shots) {
        await page.locator('[data-pictures]').screenshot({ path: `${shots}/map-pictures-form.png` });
        await page.locator('[data-map-preview]').screenshot({ path: `${shots}/map-pictures-card.png` });
    }
    const card = async () => (await api.get(`/v1/pay/public/map/listings/${id}`)).json();
    expect(await card()).toMatchObject({ logo: null, photo: null });

    const desk = await browser.newContext({ reducedMotion: 'reduce' });
    const op = await desk.newPage();
    op.setDefaultTimeout(15_000);
    await seedMerchant(op, reviewer);
    await op.goto('/operator/map');
    await op.locator('[data-tab="look"]').click();
    const item = op.locator(`[data-map-item="${id}"]`);
    await expect(item.locator('[data-item-pictures]')).toContainText('New:');
    await expect.poll(() => sizes(item)).toEqual(['256x256', '800x450']);
    await expectNoSeriousA11yViolations(op);
    if (shots) await item.screenshot({ path: `${shots}/map-pictures-operator.png` });
    await item.locator('[data-reviewed]').click();
    await expect(item).toHaveCount(0);
    await desk.close();

    const now = await card();
    expect(now.logo).toMatch(/^pic_/);
    await page.goto(`/map#id=${id}`);
    await expect.poll(() => sizes(page.locator('[data-map-card]'))).toEqual(['256x256', '800x450']);
    await expect(page.locator('[data-map-card] .has-coin img').first()).toHaveAttribute('src', '/digibyte-logo.svg');
    await settleAnimations(page);
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.screenshot({ path: `${shots}/map-pictures-map.png` });
    const answer = await page.request.get(`/map/data/pictures/${now.photo}`);
    expect(answer.headers()).toMatchObject({ 'content-type': 'image/jpeg', 'x-content-type-options': 'nosniff', 'cache-control': 'public, max-age=240' });
    expect((await page.request.get('/map/data/pictures/pic_none')).status()).toBe(404);
    await context.close();
});

test('a pin\'s preview shows the photo, the logo and the coins, and a missing picture leaves no gap', async ({ page }) => {
    const item = { name: 'Biome', lat: 14.58, lon: 120.98, cc: 'PH', dd: true, new: true };
    await page.route(DATA, (r) => r.fulfill({ json: list([{ ...item, logo: 'pic_logo', photo: 'pic_photo' }]) }));
    await page.route('**/map/data/pictures/pic_logo', (r) => r.fulfill({ path: '../../src/DigiByte.Pay.Web/wwwroot/images/digidollar-logo-256.png', contentType: 'image/png' }));
    let there = true;
    await page.route('**/map/data/pictures/pic_photo', (r) => there ? r.fulfill({ path: '../../src/DigiByte.Pay.Web/wwwroot/images/share-map.jpg', contentType: 'image/jpeg' }) : r.fulfill({ status: 404 }));
    await fakeStreets(page);
    const preview = page.locator('.map-preview');
    const point = async () => {
        await page.goto('/map#at=14.58,120.98,13');
        await ready(page);
        await drawn(page);
        await expect(async () => {
            const box = await page.locator('[data-map-canvas] canvas').boundingBox();
            await page.mouse.move(box.x + box.width / 2 + 40, box.y + box.height / 2 - 80);
            await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2 - 14);
            await expect(preview).toBeVisible({ timeout: 1000 });
        }).toPass({ timeout: 20_000 });
    };
    await point();
    await expect(preview.locator('.map-card-photo')).toBeVisible();
    await expect(preview.locator('.map-card-logo')).toBeVisible();
    await expect(preview.locator('.has-coin')).toHaveText(['Takes DGB', 'Takes DigiDollar']);
    await expect.poll(() => preview.locator('img').evaluateAll((all) => all.every((i) => i.naturalWidth > 0))).toBe(true);
    await expect(page.locator('.map-row .map-row-logo')).toBeVisible();
    await expect(page.getByRole('button', { name: /^Biome New · Food and drink · Philippines Takes DGB and DigiDollar$/ })).toBeVisible();
    await page.getByText('Map data and credits').click();
    await expect(page.getByRole('link', { name: 'NASA Earth Observatory' })).toBeVisible();
    if (shots) await page.screenshot({ path: `${shots}/map-pictures-preview.png` });
    there = false;
    await page.reload();
    await point();
    await expect(preview.locator('.map-card-photo')).toHaveCount(0);
    await expect(preview).toContainText('Biome');
    // On a phone the photo leaves room for what people come for.
    there = true;
    await page.route('**/map/data/listings/lst_0', (r) => r.fulfill({ json: { ...list([{ ...item, logo: 'pic_logo', photo: 'pic_photo' }]).items[0], address: 'Manila', payUrl: '/pay/store/x' } }));
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto('/map');
    await page.reload();
    await ready(page);
    await page.locator('.map-row').click();
    const card = page.locator('[data-map-card]');
    await expect(card.locator('.map-card-photo')).toBeVisible();
    await settleAnimations(page);
    for (const name of ['Pay this store', /^Directions/]) await expect(card.getByRole('link', { name })).toBeInViewport({ ratio: 1 });
    if (shots) await page.screenshot({ path: `${shots}/map-pictures-phone.png` });
});

test('a merchant shows "Recently paid", confirms an old listing and puts a lapsed one back', async ({ browser }) => {
    test.setTimeout(120_000);
    const api = await apiContext();
    const context = await browser.newContext({ reducedMotion: 'reduce' });
    const page = await context.newPage();
    page.setDefaultTimeout(15_000);
    await seedMerchant(page, owner);
    const listing = async () => (await api.get(`/v1/pay/stores/${owner.storeId}/map-listing`, { headers: bearer(owner.token) })).json();
    const { listing: { id } } = await listing();
    // Time passing, and what the daily job does then.
    const change = (set, ...values) => {
        const db = new DatabaseSync(process.env.E2E_DB_PATH, { timeout: 5000 });
        try { expect(db.prepare(`UPDATE MapListings SET ${set} WHERE Id = ?`).run(...values, id).changes).toBe(1); } finally { db.close(); }
    };
    const ago = (months) => { const d = new Date(); d.setMonth(d.getMonth() - months); return d.toISOString().replace('T', ' ').replace('Z', ''); };

    await page.goto('/merchant/map');
    await page.getByLabel('Show when customers have recently paid with DGB').check();
    await page.locator('[data-save]').click();
    await expect.poll(async () => (await listing()).listing.showRecentlyPaid).toBe(true);
    change('RecentlyPaid = 1, PublishedAt = ?, ConfirmedAt = ?', ago(8), ago(6.5));

    await page.goto('/merchant');
    await page.locator('[data-map-notice="confirm"] a').click();
    await expect(page.locator('[data-map-confirm]')).toBeVisible();
    await expect(page.locator('[data-map-preview]')).toContainText('Recently paid with DGB');
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.screenshot({ path: `${shots}/map-confirm.png`, fullPage: true });
    await page.locator('[data-confirm-listing]').click();
    await expect(page.locator('[data-map-confirm]')).toHaveCount(0);
    expect((await listing()).confirmDue).toBe(false);

    // Visitors see the mark, and nothing about when or how much.
    const card = await (await page.request.get(`/map/data/listings/${id}`)).json();
    expect(card.paid).toBe(true);
    await page.goto(`/map#id=${id}`);
    await expect(page.locator('[data-map-card] .is-paid')).toHaveText('Recently paid with DGB');
    if (shots) await page.screenshot({ path: `${shots}/map-paid.png` });

    change('LapsedAt = ?', ago(0));
    await page.goto('/merchant');
    await page.locator('[data-map-notice="lapsed"] a').click();
    await expect(page.locator('[data-map-lapsed]')).toContainText('This listing left the map');
    // Grey until the small map is there; halfway to its own colour it has too little contrast.
    await expect(page.locator('[data-pin-middle]')).toBeEnabled();
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.screenshot({ path: `${shots}/map-lapsed.png` });
    await page.locator('[data-put-back]').click();
    await expect(page.locator('[data-map-live]')).toBeVisible();
    expect((await listing()).state).toBe('published');
    // The sign for the window prints alone.
    await page.locator('[data-sign-open]').click();
    await expect(page.locator('.storefront-print [data-qr]')).toHaveAttribute('data-url', new RegExp(`/map#id=${id}$`));
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.locator('[data-map-tell]').screenshot({ path: `${shots}/map-window-sign.png` });
    await page.emulateMedia({ media: 'print' });
    await expect(page.locator('.storefront-print')).toBeVisible();
    await expect(page.locator('#map-tell')).toBeHidden();
    await expect(page.locator('#map-name')).toBeHidden();
    await page.emulateMedia({ media: 'screen' });
    await context.close();
});

test('suggest a place, approve it, see its own pin, report it and take it off again', async ({ browser }) => {
    test.setTimeout(150_000);
    const context = await browser.newContext({ viewport: { width: 390, height: 844 }, reducedMotion: 'reduce', colorScheme: 'dark' });
    await context.addInitScript(() => localStorage.setItem('dp-theme', 'dark'));
    const page = await context.newPage();
    page.setDefaultTimeout(15_000);
    const seen = watch(page);
    await page.goto('/map');
    await ready(page);
    const open = page.getByRole('button', { name: 'Suggest it' });
    const dialog = page.getByRole('dialog', { name: 'Suggest a place that takes DigiByte' });
    const send = dialog.getByRole('button', { name: 'Send suggestion' });
    await open.focus();
    await page.keyboard.press('Enter');
    await expect(dialog.getByLabel('Name of the business')).toBeFocused();
    await expect(dialog).toContainText('never a private home');
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.screenshot({ path: `${shots}/map-suggest-phone.png` });
    expect(await dialog.evaluate((d) => d.scrollWidth <= d.clientWidth && d.getBoundingClientRect().right <= innerWidth)).toBe(true);

    await dialog.getByLabel('Name of the business').fill('Corner Café');
    await dialog.getByRole('radio', { name: 'Shopping' }).check();
    await dialog.getByLabel('Address').fill('Example Street 5');
    await dialog.getByRole('combobox', { name: 'Town', exact: true }).fill('Berlin');
    await expect(dialog.getByRole('option', { name: /^Berlin.*Germany/ }).first()).toBeVisible();
    if (shots) await page.screenshot({ path: `${shots}/map-suggest-town.png` });
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('Enter');
    await expect(dialog.locator('[data-suggest-town-note]')).toContainText('Germany');
    await dialog.getByLabel('DigiByte (DGB)').check();
    // Escape closes it, and what was typed is still there. Without proof it isn't sent.
    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();
    await expect(open).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(dialog.getByLabel('Name of the business')).toHaveValue('Corner Café');
    await send.click();
    await expect(dialog.getByRole('alert')).toContainText('Without one DigiPay can\'t check it');
    await expect(dialog.getByLabel('Where can we see that it takes DigiByte?')).toBeFocused();
    await dialog.getByLabel('Where can we see that it takes DigiByte?').fill('https://example.org/we-take-dgb');

    // It is on the map already.
    await send.click();
    await expect(dialog.getByRole('group', { name: /Is it this one/ })).toContainText('Corner Cafe, Teststrasse 12, Berlin, Germany');
    await expect(dialog.getByRole('button', { name: 'No, send my suggestion' })).toBeInViewport({ ratio: 1 });
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.screenshot({ path: `${shots}/map-suggest-same.png` });
    await dialog.getByRole('button', { name: 'Yes, show it' }).click();
    await expect(dialog).toBeHidden();
    await expect(page.locator('[data-map-card] .map-card-name')).toHaveText('Corner Cafe');
    await page.getByRole('button', { name: 'Back to the list' }).click();

    // Another one; a failure keeps what was typed.
    await open.click();
    await dialog.getByLabel('Name of the business').fill('Blue Note Records');
    // With a pin this time, on a map that starts at the town. Clicking it doesn't send or close anything.
    await dialog.getByRole('button', { name: 'Place a pin' }).click();
    const spot = dialog.locator('[data-suggest-pin-map] canvas');
    await expect(spot).toBeVisible();
    await expect(dialog.locator('[data-suggest-pin-note]')).toHaveText('Zoom in and click the spot.');
    await spot.click();
    await expect(dialog.locator('[data-suggest-pin-note]')).toHaveText('Pin placed.');
    await expectNoSeriousA11yViolations(page);
    if (shots) { await page.waitForTimeout(800); await page.screenshot({ path: `${shots}/map-suggest-pin.png` }); }
    await page.route('**/map/data/suggestions', (r) => r.fulfill({ status: 502, json: { error: 'x' } }), { times: 1 });
    await send.click();
    await expect(dialog.getByRole('alert')).toContainText("couldn't be sent right now");
    await send.click();
    await expect(dialog).toBeHidden();
    await expect(page.locator('[data-map-message]')).toHaveText('Thanks for your suggestion. DigiPay checks it before it appears on the map.');
    await expect(page.getByRole('button', { name: 'Share the map' })).toBeVisible();
    expect((await (await page.request.get('/map/data/listings')).text()).includes('Blue Note')).toBe(false);
    expect(seen.outside).toEqual([]);

    // The operator places its pin and approves it.
    const desk = await browser.newContext({ reducedMotion: 'reduce' });
    const op = await desk.newPage();
    op.setDefaultTimeout(15_000);
    await seedMerchant(op, reviewer);
    // The dashboard menu says that something waits, also with the menu folded to icons.
    await op.goto('/merchant');
    const waiting = op.locator('.dp-rail [data-map-waiting]');
    await expect(waiting).toHaveText(/^[1-9]\d* waiting$/);
    await expectNoSeriousA11yViolations(op);
    await op.getByRole('button', { name: 'Collapse menu' }).click();
    await expect(waiting).toBeInViewport({ ratio: 1 });
    if (shots) { await settleAnimations(op); await op.screenshot({ path: `${shots}/map-waiting-folded.png` }); }
    await op.getByRole('button', { name: 'Expand menu' }).click();
    if (shots) { await settleAnimations(op); await op.screenshot({ path: `${shots}/map-waiting.png` }); }
    await expect(waiting).toBeInViewport({ ratio: 1 });
    // On a phone a dot on More leads there.
    await op.setViewportSize({ width: 390, height: 844 });
    await expect(op.getByRole('button', { name: /More.*waiting on the map/ })).toBeVisible();
    if (shots) await op.screenshot({ path: `${shots}/map-waiting-phone.png` });
    await op.setViewportSize({ width: 1280, height: 720 });
    await op.locator('.dp-rail [data-map-operator]').click();
    await op.waitForURL('**/operator/map');
    await op.locator('[data-tab="suggestions"]').click();
    const item = op.locator('[data-map-item]');
    await expect(item).toHaveCount(1);
    await expect(item.locator('.map-card-kind')).toHaveText('Community place · Shopping');
    await expect(item.locator('[data-proof]')).toHaveAttribute('referrerpolicy', 'no-referrer');
    const id = await item.getAttribute('data-map-item');
    await item.locator('[data-review]').click();
    await expect(item.locator('canvas')).toBeVisible();
    await expect(item).toContainText('Whoever sent this placed the pin.');
    await expect(item.locator('[data-approve]')).toBeEnabled();
    await expectNoSeriousA11yViolations(op);
    if (shots) { await op.waitForTimeout(1000); await op.screenshot({ path: `${shots}/map-operator-suggestion.png`, fullPage: true }); }
    await item.locator('[data-approve]').click();
    await expect(op.locator('[data-tab="suggestions"]')).toContainText('(0)');

    // On the map, with its own pin and card. The list is kept for a minute or two, so a new one is given here.
    const place = await (await page.request.get(`/map/data/listings/${id}`)).json();
    expect(place).toMatchObject({ kind: 'place', name: 'Blue Note Records', paid: false });
    expect(place.proofUrl).toBeUndefined();
    await page.route(DATA, (r) => r.fulfill({ json: list([{ ...place }, { name: 'Next Door', lat: place.lat, lon: place.lon + 0.01 }]) }));
    await page.reload();
    await ready(page);
    await expect(page.getByRole('button', { name: /Blue Note Records/ })).toContainText('Community place');
    await page.getByRole('button', { name: /Blue Note Records/ }).click();
    const card = page.locator('[data-map-card]');
    await expect(card).toContainText("Suggested by the community. DigiPay hasn't verified payments here. Last checked");
    await expect(card).toContainText('Example Street 5, Berlin');
    await expect(card.getByRole('link', { name: 'Pay this store' })).toHaveCount(0);
    await expectNoSeriousA11yViolations(page);
    if (shots) { await page.waitForTimeout(1500); await page.screenshot({ path: `${shots}/map-community-card.png` }); }

    // Its owner doesn't want it there.
    await page.getByRole('button', { name: 'Report a problem with Blue Note Records' }).click();
    const report = page.getByRole('dialog', { name: 'Report Blue Note Records' });
    await report.getByRole('radio', { name: 'This is my business, please remove it' }).check();
    await expect(report.getByRole('link', { name: 'Merchant map' })).toBeHidden();
    await report.getByRole('button', { name: 'Send report' }).click();
    await expect(report).toBeHidden();
    await op.reload();
    await op.locator('[data-tab="reports"]').click();
    // The items of the tab before are there until the page has switched.
    await expect(item).toHaveCount(1);
    await expect(item).toContainText('Someone says it is their business');
    await item.locator('[data-remove-place]').click();
    await op.getByLabel('Reason').fill('The owner asked for it');
    await op.getByRole('dialog').getByRole('button', { name: 'Remove' }).click();
    await expect(item).toContainText("isn't on the map now");
    await item.locator('[data-resolve]').click();
    await expect(op.locator('[data-tab="reports"]')).toContainText('(0)');
    // Cards may be kept for a minute by the browser, not by this request.
    expect((await (await apiContext()).get(`/v1/pay/public/map/listings/${id}`)).status()).toBe(404);
    expect(seen.errors).toEqual([]);
    await context.close();
    await desk.close();
});

test("an owner's own listing takes the place of a suggested one", async ({ browser }) => {
    test.setTimeout(90_000);
    const api = await apiContext();
    const [town] = (await (await api.get('/v1/pay/public/map/places?q=Berlin')).json()).filter((t) => t.cc === 'DE');
    const sent = await api.post('/v1/pay/public/map/suggestions', { data: {
        name: 'Corner Cafe', category: 'food', address: 'Teststrasse 12a', town, dgb: true, proofUrl: 'https://example.org/', sameAsChecked: true,
    } });
    expect(sent.status()).toBe(201);
    const headers = bearer(reviewer.token);
    const [waiting] = (await (await api.get('/v1/pay/operator/map', { headers })).json()).suggestions;
    const at = { lat: 52.5245, lon: 13.4106, version: waiting.version };
    expect((await api.post(`/v1/pay/operator/map/places/${waiting.id}/approve`, { headers, data: at })).status()).toBe(409);
    expect((await api.post(`/v1/pay/operator/map/places/${waiting.id}/approve`, { headers, data: { ...at, sameAsChecked: true } })).ok()).toBe(true);

    const context = await browser.newContext({ reducedMotion: 'reduce' });
    const page = await context.newPage();
    page.setDefaultTimeout(15_000);
    await seedMerchant(page, owner);
    await page.goto('/merchant/map');
    const same = page.locator(`[data-same="${waiting.id}"]`);
    await same.getByRole('button', { name: /This is the same place/ }).click();
    await expect(same).toContainText('Waiting for DigiPay');
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.screenshot({ path: `${shots}/map-same-place.png` });

    const desk = await browser.newContext({ reducedMotion: 'reduce' });
    const op = await desk.newPage();
    op.setDefaultTimeout(15_000);
    await seedMerchant(op, reviewer);
    await op.goto('/operator/map');
    const claim = op.locator(`[data-replaces="${waiting.id}"]`);
    await expect(claim).toContainText('Teststrasse 12a, Berlin');
    await expect(op.locator('[data-map-item] .map-card-name').first()).toBeVisible();
    if (shots) await op.screenshot({ path: `${shots}/map-operator-same.png` });
    await claim.getByRole('button').click();
    await expect(claim).toHaveCount(0);
    expect((await api.get(`/v1/pay/public/map/listings/${waiting.id}`)).status()).toBe(404);
    await context.close();
    await desk.close();
});

const WORLD = [
    { name: 'Berlin Bikes', lat: 52.52, lon: 13.41, cat: 'services', new: true },
    { name: 'Manila Mart', lat: 14.6, lon: 120.98, cc: 'PH', cat: 'shopping' },
    { name: 'Lima Lunch', lat: -12.05, lon: -77.04, cc: 'PE' },
    { name: 'Lagos Lounge', lat: 6.52, lon: 3.38, cc: 'NG', dd: true },
];
const showWorld = async (page) => {
    const world = list(WORLD);
    await page.route(DATA, (r) => r.fulfill({ json: world }));
    await page.route('**/map/data/listings/lst_*', (r) => r.fulfill({ json: world.items.find((i) => r.request().url().endsWith(i.id)) }));
};
const cardName = (page) => page.locator('[data-map-card] .map-card-name');
/** A picture of the map alone. */
const picture = async (page) => {
    const b = await page.locator('[data-map-canvas] canvas').boundingBox();
    return page.screenshot({ clip: { x: b.x + 100, y: b.y + 100, width: b.width - 200, height: b.height - 200 } });
};
/** How many pixels clearly differ. Drawing the same thing twice may change a few edges by a shade. */
const changed = (page, one, two) => page.evaluate(async (pictures) => {
    const [a, b] = await Promise.all(pictures.map(async (text) => {
        const image = await createImageBitmap(new Blob([Uint8Array.from(atob(text), (c) => c.charCodeAt(0))]));
        const c = new OffscreenCanvas(image.width, image.height).getContext('2d');
        c.drawImage(image, 0, 0);
        return c.getImageData(0, 0, image.width, image.height).data;
    }));
    let count = 0;
    for (let i = 0; i < a.length; i += 4) if (Math.abs(a[i] - b[i]) > 24) count++;
    return count;
}, [one.toString('base64'), two.toString('base64')]);
const still = async (page, shoot = picture) => {
    const before = await shoot(page);
    await page.waitForTimeout(700);
    return await changed(page, before, await shoot(page)) < 20;
};

test('the globe is a photo of Earth with cards for countries, and goes on without the photo', async ({ page }) => {
    test.setTimeout(120_000);
    page.setDefaultTimeout(15_000);
    const seen = watch(page);
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await showWorld(page);
    const shoot = async (photos) => {
        await page.goto('about:blank');
        await page.goto('/map');
        await ready(page);
        await drawn(page);
        if (photos) await expect.poll(() => page.evaluate(() => performance.getEntriesByType('resource').filter((r) => /earth-(day|night)/.test(r.name) && r.responseEnd).length)).toBe(2);
        // The pins and the names come last: until then the globe may look finished without them.
        await expect(async () => {
            await page.mouse.move(790, 480);
            await page.mouse.move(795, 465);
            await expect(page.locator('[data-map-canvas] canvas')).toHaveCSS('cursor', 'pointer', { timeout: 500 });
        }).toPass({ timeout: 15_000 });
        await page.mouse.move(700, 20);
        await expect(async () => expect(await still(page)).toBe(true)).toPass();
        return picture(page);
    };
    const photo = await shoot(true);
    await expectNoSeriousA11yViolations(page);

    // The browser may take the drawing memory away; the photo comes back with it.
    const lose = () => page.evaluate(async () => {
        const memory = document.querySelector('[data-map-canvas] canvas').getContext('webgl2').getExtension('WEBGL_lose_context');
        memory.loseContext();
        await new Promise((done) => setTimeout(done, 300));
        memory.restoreContext();
    });
    await lose();
    await expect(async () => expect(await changed(page, photo, await picture(page))).toBeLessThan(2000)).toPass({ timeout: 15_000 });

    // A card beside the globe goes to its country.
    const card = page.locator('.map-callout', { hasText: 'Nigeria' });
    await expect(card).toContainText('1 place');
    await card.click();
    await expect(rows(page)).toHaveText(['Lagos Lounge']);
    await expect(page.locator('.map-callout')).toHaveCount(0);
    expect([seen.outside, seen.errors]).toEqual([[], []]);

    await page.route('**/earth-*.webp', (r) => r.abort());
    const simple = await shoot(false);
    expect(await changed(page, photo, simple)).toBeGreaterThan(20_000);
    await expect(rows(page)).toHaveCount(4);
    expect(seen.errors).toEqual([]);
});

test('the globe opens facing the only places there are, also when they arrive after the map', async ({ browser }) => {
    test.setTimeout(120_000);
    const only = list([{ name: 'Manila Mart', lat: 14.6, lon: 120.98, cc: 'PH', cat: 'shopping' }]);
    for (const [viewport, late] of [[{ width: 1280, height: 800 }, false], [{ width: 390, height: 844 }, true]]) {
        const context = await browser.newContext({ viewport, reducedMotion: 'reduce' });
        const page = await context.newPage();
        page.setDefaultTimeout(15_000);
        let arrive;
        const there = late ? new Promise((done) => { arrive = done; }) : null;
        await page.route(DATA, async (r) => { await there; await r.fulfill({ json: only }); });
        await page.goto('/map');
        if (late) {
            await expect(page.locator('[data-map-play]')).toBeVisible();
            arrive();
        }
        await ready(page);
        await drawn(page);
        const card = page.locator('.map-callout');
        await expect(card).toContainText('Philippines');
        // Hardly anything there yet: it asks for more, and one place is no surprise.
        await expect(page.locator('[data-map-invite]')).toContainText('Know a place that takes DigiByte?');
        await expect(page.getByRole('button', { name: 'Suggest it' })).toBeVisible();
        await expect(page.getByRole('button', { name: 'Surprise me' })).toBeHidden();
        await expectNoSeriousA11yViolations(page);
        // It isn't a view someone chose, so a reload doesn't keep it.
        expect(await page.evaluate(() => history.state?.digipayMapAt ?? null)).toBeNull();
        // There and back again.
        const views = page.getByRole('group', { name: 'View of the world' });
        await views.getByRole('button', { name: 'Flat' }).click();
        await expect(page.locator('[data-map-legend]')).toBeVisible();
        if (late) await expect(card).toHaveCount(0); else await expect(card).toContainText('Philippines');
        if (shots) await page.screenshot({ path: `${shots}/map-facing-flat-${viewport.width}.png` });
        await views.getByRole('button', { name: 'Globe' }).click();
        await expect(page.locator('[data-map-legend]')).toBeHidden();
        await expect(card).toContainText('Philippines');
        await expect(async () => expect(await still(page)).toBe(true)).toPass();
        if (shots) await page.screenshot({ path: `${shots}/map-facing-${viewport.width}.png` });
        await context.close();
    }
});

test('the globe stops and turns by its button, countries are listed, and a phone shows one of them', async ({ page, browser }) => {
    test.setTimeout(120_000);
    page.setDefaultTimeout(15_000);
    const seen = watch(page);
    await page.emulateMedia({ reducedMotion: 'no-preference' });
    await showWorld(page);
    await page.goto('/map');
    await ready(page);
    await drawn(page);
    const stop = page.getByRole('button', { name: 'Stop the globe' }), go = page.getByRole('button', { name: 'Turn the globe' });
    await expect(stop).toBeVisible();
    await stop.click();
    await expect(go).toBeVisible();
    await expect(async () => expect(await still(page)).toBe(true)).toPass();
    await go.click();
    await expect(stop).toBeVisible();
    expect(await still(page)).toBe(false);
    // Anything else still stops it too.
    await page.keyboard.press('Shift');
    await expect(go).toBeVisible();
    // Pressed twice before the map has faded: the last one counts.
    const choice = (name) => page.getByRole('group', { name: 'View of the world' }).getByRole('button', { name });
    await choice('Flat').click();
    await choice('Globe').click();
    await expect(choice('Globe')).toHaveAttribute('aria-pressed', 'true');
    await expect(page.locator('[data-map-canvas]')).toHaveCSS('opacity', '1');
    await expect(page).toHaveURL(/\/map$/);
    await choice('Flat').click();
    await expect(page.getByRole('list', { name: 'Colours: places per country' })).toBeVisible();
    await expect(go).toBeHidden();
    await choice('Globe').click();
    await expect(go).toBeVisible();

    // The countries by keyboard.
    const summary = page.locator('[data-map-countries] summary');
    await expect(summary).toHaveText('Countries (4)');
    await summary.focus();
    await page.keyboard.press('Enter');
    const peru = page.getByRole('button', { name: /^Peru\s*1 place$/ });
    await expect(peru).toBeVisible();
    await expect.poll(() => peru.locator('img').evaluate((i) => i.naturalWidth)).toBe(80);
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.screenshot({ path: `${shots}/map-countries.png` });
    await peru.focus();
    await page.keyboard.press('Enter');
    await expect(rows(page)).toHaveText(['Lima Lunch']);
    await expect(page.locator('[data-map-title]')).toBeFocused();
    expect([seen.outside, seen.errors]).toEqual([[], []]);

    // Pressing the button asks for it, also on a device set to less motion. Without a flag there are letters.
    const context = await browser.newContext({ viewport: { width: 390, height: 844 }, reducedMotion: 'reduce', hasTouch: true, isMobile: true });
    const phone = await context.newPage();
    phone.setDefaultTimeout(15_000);
    await showWorld(phone);
    await phone.route('**/flags/de.webp', (r) => r.abort());
    await phone.goto('/map');
    await ready(phone);
    await drawn(phone);
    const card = phone.locator('.map-callout');
    await expect(card).toHaveCount(1);
    await expect(card).toContainText('Germany');
    await expect(card.locator('.map-flag')).toHaveText('DE');
    expect(await phone.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
    await expectNoSeriousA11yViolations(phone);
    await phone.getByRole('button', { name: 'Turn the globe' }).tap();
    await expect(phone.getByRole('button', { name: 'Stop the globe' })).toBeVisible();
    expect(await stillPhone(phone)).toBe(false);
    await card.tap();
    await expect(rows(phone)).toHaveText(['Berlin Bikes']);
    await context.close();
});

for (const theme of ['light', 'dark']) test(`the flat view colours countries, and a link opens it (${theme})`, async ({ page }) => {
    test.setTimeout(120_000);
    page.setDefaultTimeout(15_000);
    const seen = watch(page), shapes = [];
    page.on('request', (r) => { if (/countries\.json/.test(r.url())) shapes.push(r.url()); });
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await page.addInitScript((t) => { if (location.protocol !== 'about:') localStorage.setItem('dp-theme', t); }, theme);
    await showWorld(page);
    await page.goto('/map');
    await ready(page);
    await drawn(page);
    const choice = (name) => page.getByRole('group', { name: 'View of the world' }).getByRole('button', { name });
    const legend = page.getByRole('list', { name: 'Colours: places per country' });
    await expect(choice('Globe')).toHaveAttribute('aria-pressed', 'true');
    await expect(legend).toBeHidden();
    // Only for those who want it.
    expect(shapes).toEqual([]);
    await choice('Flat').focus();
    await page.keyboard.press('Enter');
    await expect(choice('Flat')).toHaveAttribute('aria-pressed', 'true');
    await expect(legend).toBeVisible();
    await expect(legend.getByRole('listitem')).toHaveText(['None', '1–4', '5–19', '20–99', '100+']);
    await expect.poll(() => shapes.length).toBe(1);
    await expect(page).toHaveURL(/#view=flat$/);
    await expect(async () => expect(await still(page)).toBe(true)).toPass();
    await expectNoSeriousA11yViolations(page);
    if (shots) await page.screenshot({ path: `${shots}/map-flat-${theme}.png` });

    // From west to east the whole world is there, so Brazil, where nothing is, can be worked out.
    const box = await page.locator('[data-map-canvas] canvas').boundingBox();
    const at = (lat, lon) => {
        const world = box.width, y = (a) => (Math.PI - Math.log(Math.tan(Math.PI / 4 + (a * Math.PI) / 360))) / (2 * Math.PI) * world;
        const middle = Math.min(world - box.height / 2, Math.max(box.height / 2, y(25)));
        return { x: box.x + box.width / 2 + ((lon - 10) / 360) * world, y: box.y + box.height / 2 + y(lat) - middle };
    };
    const brazil = at(-10, -52);
    await expect(async () => {
        await page.mouse.click(brazil.x, brazil.y);
        await expect(page.locator('[data-map-message]')).toHaveText('No places in Brazil yet.', { timeout: 1000 });
    }).toPass({ timeout: 15_000 });
    await page.getByRole('button', { name: 'Be the first to add one' }).click();
    await expect(page.getByRole('dialog')).toHaveAccessibleName('Suggest a place in Brazil that takes DigiByte');
    await expect(page.getByRole('dialog')).toContainText('Search for a town in Brazil.');
    await page.keyboard.press('Escape');
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await expect(page.locator('[data-map-offer]')).toBeHidden();
    // Arequipa: below Lima's pin, which opens its card and covers most of a country this far out.
    const peru = at(-16.4, -71.5);
    await page.mouse.click(peru.x, peru.y);
    await expect(rows(page)).toHaveText(['Lima Lunch']);
    await expect(legend).toBeHidden();

    // A link and a reload keep the view; going back to the globe takes it out of the address.
    await page.goto('about:blank');
    await page.goto('/map#view=flat');
    await ready(page);
    await expect(choice('Flat')).toHaveAttribute('aria-pressed', 'true');
    await expect(legend).toBeVisible();
    await choice('Globe').click();
    await expect(legend).toBeHidden();
    await expect(page).toHaveURL(/\/map$/);
    await expect(rows(page)).toHaveCount(4);
    expect([seen.outside, seen.errors]).toEqual([[], []]);

    // Without the shapes the rest goes on, and Retry brings them.
    await page.route('**/countries.json', (r) => r.abort(), { times: 1 });
    await page.goto('about:blank');
    await page.goto('/map#view=flat');
    await ready(page);
    await expect(page.locator('[data-map-partial]')).toBeVisible();
    const before = shapes.length;
    await page.locator('[data-map-reload]').click();
    await expect.poll(() => shapes.length).toBe(before + 1);
    await expect(page.locator('[data-map-partial]')).toBeHidden();
});

test('the globe turns until someone does something, and "Surprise me" flies to another place each time', async ({ page }) => {
    test.setTimeout(120_000);
    page.setDefaultTimeout(15_000);
    const seen = watch(page);
    await page.emulateMedia({ reducedMotion: 'no-preference' });
    await showWorld(page);
    await page.goto('/map');
    await ready(page);
    await drawn(page);
    const surprise = page.getByRole('button', { name: 'Surprise me' });
    await page.waitForTimeout(3000);
    if (shots) await page.screenshot({ path: `${shots}/map-turning.png` });
    for (let i = 0; i < 3; i++) expect(await still(page)).toBe(false);
    await expect(rows(page)).toHaveCount(4);

    // A key anywhere stops it, and it stays that way. Turning isn't the visitor's doing, so a link doesn't tell where it came to.
    await page.keyboard.press('Shift');
    await expect(async () => expect(await still(page)).toBe(true)).toPass();
    await page.waitForTimeout(1000);
    expect(await still(page)).toBe(true);
    expect(await page.evaluate(() => history.state?.digipayMapAt ?? null)).toBeNull();

    // What is new says so, in the list and on the card.
    await expect(page.locator('.map-row', { hasText: 'Berlin Bikes' })).toContainText('New · Services');
    await expect(page.locator('.map-row', { hasText: 'Lima Lunch' })).not.toContainText('New');
    await page.locator('.map-row', { hasText: 'Berlin Bikes' }).click();
    await expect(page.locator('[data-map-card] .is-new')).toHaveText('New');
    await page.getByRole('button', { name: 'Back to the list' }).click();

    // It flies: the scale is not at once what it is on arrival.
    const scale = page.locator('.maplibregl-ctrl-scale');
    await expect(async () => expect(await still(page)).toBe(true)).toPass();
    const arrived = await scale.textContent();
    let last = null;
    const names = new Set();
    for (let i = 0; i < 5; i++) {
        await surprise.click();
        await expect(cardName(page)).not.toHaveText(last ?? '');
        last = await cardName(page).textContent();
        names.add(last);
        await page.waitForTimeout(1200);
        if (i > 0) expect(await scale.textContent(), last).not.toBe(arrived);
        if (shots && i === 1) await page.screenshot({ path: `${shots}/map-surprise-flying.png` });
        await expect(async () => expect(await still(page)).toBe(true)).toPass();
    }
    expect(names.size).toBeGreaterThan(1);
    if (shots) await page.screenshot({ path: `${shots}/map-surprise.png` });
    await expectNoSeriousA11yViolations(page);

    // Only from what the filters leave; when that is nothing, it says so.
    await page.getByRole('button', { name: 'Back to the list' }).click();
    await page.locator('[data-filter="cat=shopping"]').click();
    for (let i = 0; i < 2; i++) {
        await surprise.click();
        await expect(cardName(page)).toHaveText('Manila Mart');
        await page.getByRole('button', { name: 'Back to the list' }).click();
    }
    await page.locator('[data-filter="cur=dd"]').click();
    await surprise.click();
    await expect(page.locator('[data-map-message]')).toContainText('No places match the filters');
    await expect(page.locator('[data-map-card]')).toBeHidden();
    expect(seen.outside).toEqual([]);
    expect(seen.errors).toEqual([]);
});

test('with less motion the globe is still and "Surprise me" jumps, on a phone and by keyboard', async ({ browser }) => {
    test.setTimeout(90_000);
    const context = await browser.newContext({ viewport: { width: 390, height: 844 }, reducedMotion: 'reduce', colorScheme: 'dark' });
    const page = await context.newPage();
    page.setDefaultTimeout(15_000);
    await page.addInitScript(() => localStorage.setItem('dp-theme', 'dark'));
    await showWorld(page);
    await page.goto('/map');
    await ready(page);
    await drawn(page);
    await expect(async () => expect(await stillPhone(page)).toBe(true)).toPass();
    await page.waitForTimeout(1500);
    expect(await stillPhone(page)).toBe(true);
    if (shots) await page.screenshot({ path: `${shots}/map-surprise-phone.png` });
    await expectNoSeriousA11yViolations(page);

    const surprise = page.getByRole('button', { name: 'Surprise me' });
    let last = '';
    for (let i = 0; i < 3; i++) {
        await surprise.focus();
        await page.keyboard.press('Enter');
        await expect(cardName(page)).not.toHaveText(last);
        last = await cardName(page).textContent();
        await expect(page.getByRole('button', { name: 'Back to the list' })).toBeFocused();
        // There at once: metres or a few kilometres on the scale, not a continent.
        await expect(page.locator('.maplibregl-ctrl-scale')).toHaveText(/^([1-9]\skm|\d+\sm)$/, { timeout: 400 });
    }
    if (shots) { await page.waitForTimeout(1000); await page.screenshot({ path: `${shots}/map-surprise-phone-card.png` }); }
    await context.close();
});

/** On a phone the list covers the lower half of the map. */
function stillPhone(page) {
    return still(page, () => page.screenshot({ clip: { x: 60, y: 150, width: 260, height: 200 } }));
}
