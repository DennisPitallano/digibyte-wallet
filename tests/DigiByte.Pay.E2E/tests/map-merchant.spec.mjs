// Journey (specs/048 US2): a merchant puts their store on the merchant map; an operator looks it over, hides it and shows it again.
import { expect } from '@playwright/test';
import { merchant, operator } from '../scripts/digi-id.mjs';
import { isStreets, test } from './streets.mjs';
import { apiContext, bearer, digiIdSignin, seedMerchant, expectNoSeriousA11yViolations } from './helpers.mjs';

test('merchant map: find the address → place the pin → publish → operator hides and restores', async ({ page, browser }) => {
    // Drawing maps without a graphics card is slow on test machines.
    test.setTimeout(180_000);
    const api = await apiContext();
    const shop = await digiIdSignin(api, merchant);
    const reviewer = await digiIdSignin(api, operator);
    const listing = async () => (await api.get(`/v1/pay/stores/${shop.storeId}/map-listing`, { headers: bearer(shop.token) })).json();

    // Every request of the pages must stay on this machine, but for the streets.
    const outside = [];
    const errors = [];
    const watch = (p) => {
        p.on('request', (r) => { if (/^(https?|wss?):/.test(r.url()) && new URL(r.url()).hostname !== 'localhost' && !isStreets(r.url())) outside.push(r.url()); });
        p.on('pageerror', (e) => errors.push(String(e)));
    };
    watch(page);

    page.setDefaultTimeout(15_000);
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await seedMerchant(page, shop);
    await page.goto('/merchant/map');
    await expect(page.locator('[data-map-closed]')).toContainText('will appear when the map opens');
    await expect(page.locator('[data-pin-map] canvas')).toBeVisible();
    await expect(page.locator('[data-publish]')).toBeDisabled();

    // The address search, then the pin by keyboard.
    await page.getByLabel('Address', { exact: true }).fill('Teststrasse 12, Berlin');
    await page.locator('[data-find-address]').click();
    await page.locator('[data-map-results] button').click();
    const pin = page.locator('button.map-pin');
    await expect(pin).toBeVisible();
    await expect(page.locator('#map-country')).toHaveValue('DE');
    await expect(page.locator('#map-lat')).toHaveValue('52.52437');
    await pin.focus();
    await page.keyboard.press('ArrowUp');
    await page.keyboard.press('Shift+ArrowRight');
    await expect(page.locator('#map-lon')).not.toHaveValue('13.41053');
    expect(Number(await page.locator('#map-lat').inputValue())).toBeGreaterThan(52.52437);

    // Where they are now, and back.
    await page.context().grantPermissions(['geolocation']);
    await page.context().setGeolocation({ latitude: 52.5201, longitude: 13.4049, accuracy: 12 });
    await page.locator('[data-pin-here]').click();
    await expect(page.locator('[data-here-note]')).toHaveText('Pin placed where you are. Move it if needed.');
    await expect(page.locator('#map-lat')).toHaveValue('52.5201');
    await expect(page.locator('[data-street-view]')).toHaveAttribute('href', /viewpoint=52\.5201%2C13\.4049/);

    // About, with hours.
    await page.getByLabel('Name on the map').fill('Corner <b>Cafe</b>');
    await page.getByRole('radio', { name: 'Food and drink' }).check();
    await expect(page.locator('[data-map-missing]')).toHaveCount(0);
    await page.getByLabel('Website (optional)').fill('https://example.org/cafe');
    await page.getByLabel('Show opening hours').check();
    await page.getByLabel('Monday, closes').fill('12:30');
    await expect(page.locator('#map-zone')).toHaveValue('Europe/Berlin');

    // The preview, drawn as text.
    const preview = page.locator('[data-map-preview] .map-card');
    await expect(preview.locator('.map-card-name')).toHaveText('Corner <b>Cafe</b>');
    await expect(preview).toContainText('09:00 to 12:30');
    await expect(preview).toContainText("DigiPay hasn't verified them");
    await expect(preview.getByRole('link', { name: 'example.org' })).toHaveAttribute('rel', /noopener noreferrer/);
    await page.getByLabel('Name on the map').fill('Corner Cafe');
    await expect(preview.locator('.map-card-name')).toHaveText('Corner Cafe');
    await expectNoSeriousA11yViolations(page);

    if (process.env.E2E_SHOTS) await page.screenshot({ path: `${process.env.E2E_SHOTS}/desktop-light.png`, fullPage: true });
    await page.locator('[data-publish]').click();
    await expect(page.locator('[data-save]')).toHaveText('Save changes');
    const saved = await listing();
    expect(saved.state).toBe('published');
    expect(saved.listing.hours.mon).toEqual(['09:00-12:30']);

    // Someone who isn't an operator sees the normal not-found page.
    await page.goto('/operator/map');
    await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible();

    // The operator.
    const context = await browser.newContext({ reducedMotion: 'reduce', colorScheme: 'dark' });
    const op = await context.newPage();
    op.setDefaultTimeout(15_000);
    watch(op);
    await seedMerchant(op, reviewer);
    await op.addInitScript(() => localStorage.setItem('dp-theme', 'dark'));
    await op.goto('/merchant');
    await op.locator('[data-map-operator]:visible').first().click();
    const item = op.locator('[data-map-item]');
    await expect(item.locator('.map-card-name')).toHaveText('Corner Cafe');
    await item.getByRole('button', { name: 'Show on a map' }).click();
    await expect(item.locator('canvas')).toBeVisible();
    await expectNoSeriousA11yViolations(op);

    await item.locator('[data-hide]').click();
    await op.getByLabel('Reason').fill('This is a test shop');
    await expectNoSeriousA11yViolations(op);
    await op.getByRole('dialog').getByRole('button', { name: 'Hide' }).click();
    await expect(op.locator('[data-tab="hidden"]')).toContainText('(1)');

    // The merchant sees why, and can't publish.
    await page.goto('/merchant/map');
    await expect(page.locator('[data-map-hidden]')).toContainText('This is a test shop');
    await expect(page.locator('[data-publish]')).toHaveCount(0);
    await page.getByRole('button', { name: 'Ask for another look' }).click();
    await expect(page.locator('[data-map-hidden]')).toContainText('Waiting for DigiPay');
    await expectNoSeriousA11yViolations(page);

    await op.reload();
    await op.locator('[data-tab="hidden"]').click();
    await expect(item).toContainText('asked for another look');
    await item.locator('[data-restore]').click();
    await expect(op.locator('[data-tab="hidden"]')).toContainText('(0)');
    expect((await listing()).state).toBe('published');

    // An area instead of the address, in the dark and on a phone.
    await page.addInitScript(() => localStorage.setItem('dp-theme', 'dark'));
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto('/merchant/map');
    await page.locator('[data-approximate]').click();
    await expect(page.locator('#map-address')).toHaveCount(0);
    await expect(page.locator('[data-pin-place]')).toContainText('Visitors see: Near');
    await expectNoSeriousA11yViolations(page);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
    // Nothing sticks out of its card.
    expect(await page.evaluate(() => [...document.querySelectorAll('form .card')].every((c) => c.scrollWidth <= c.clientWidth))).toBe(true);
    await page.locator('[data-save]').click();
    await expect.poll(async () => (await listing()).listing.approximate).toBe(true);
    expect((await listing()).listing.address).toBeNull();
    // Off the map again, so that the journeys in map.spec.mjs start without it.
    expect((await api.delete(`/v1/pay/stores/${shop.storeId}/map-listing`, { headers: bearer(shop.token) })).ok()).toBe(true);

    if (process.env.E2E_SHOTS) {
        await page.screenshot({ path: `${process.env.E2E_SHOTS}/phone-dark.png`, fullPage: true });
        await op.screenshot({ path: `${process.env.E2E_SHOTS}/operator-dark.png`, fullPage: true });
    }
    expect(outside).toEqual([]);
    expect(errors).toEqual([]);
    await context.close();
});
