// Journey: a paired POS tablet charges a sale and shows the result once it confirms.
import { test, expect } from '@playwright/test';
import { apiContext, devSignin, bearer, advance, latestSessions, seedMerchant, expectNoSeriousA11yViolations } from './helpers.mjs';

test('pos: paired till → type amount → charge → QR → confirmed result', async ({ page }) => {
    const api = await apiContext();
    const { token } = await devSignin(api);

    // Pair a device the way the dashboard does, then claim it the way the tablet does.
    const pairingRes = await api.post('/v1/pay/pos/pairings', {
        headers: bearer(token),
        data: { storeId: 'sto_devmerchant000001', deviceLabel: 'E2E till' },
    });
    expect(pairingRes.ok(), await pairingRes.text()).toBeTruthy();
    const { code } = await pairingRes.json();
    const claimRes = await api.post('/v1/pay/pos/claim', { data: { code } });
    expect(claimRes.ok(), await claimRes.text()).toBeTruthy();
    const claim = await claimRes.json();

    const device = {
        apiKey: claim.apiKey,
        storeId: claim.storeId,
        storeName: claim.storeName ?? 'Dev store (testnet)',
        merchantName: claim.merchantName ?? 'Dev merchant',
    };
    await page.addInitScript((d) => {
        localStorage.setItem('digipay.pos.device:v1', JSON.stringify(d));
        localStorage.setItem('digipay.pos.currency:v1', 'DGB');
    }, device);

    await page.goto('/pos');
    const keypad = page.getByRole('region', { name: 'Keypad' });
    await expect(keypad).toBeVisible();

    // A hardware keyboard drives the keypad; Enter charges.
    await page.keyboard.type('12');
    const charge = page.locator('.dp-pos-charge');
    await expect(charge).toContainText('12');
    await expect(charge).toBeEnabled();
    await page.keyboard.press('Enter');

    // Waiting for the customer, with a QR to scan.
    await expect(page.getByRole('img', { name: 'Scan to pay' })).toBeVisible();
    await expect(page.getByRole('region', { name: 'Payment for the customer' })).toBeVisible();

    const [session] = await latestSessions(api, token, 1);
    expect(session, 'the till created a session').toBeTruthy();
    expect(session.storeId).toBe(device.storeId);
    await advance(api, token, session.id, { to: 'confirmed' });

    // The result screen.
    await expect(page.locator('.dp-pos-result-title')).toHaveText('Paid. Thank you!', { timeout: 30_000 });
    await expect(page.getByAltText('QR code for the receipt')).toBeVisible();
    await page.getByRole('button', { name: /^Next customer/ }).click();
    await expect(keypad).toBeVisible();

    await api.dispose();
});

test('pos: an item added in the dashboard is a button on the tablet, which can be installed', async ({ page, browser }) => {
    const api = await apiContext();
    const signin = await devSignin(api);
    const store = 'sto_devmerchant000001';
    const patch = (posItems) => api.patch(`/v1/pay/stores/${store}`, { headers: bearer(signin.token), data: { posItems } });
    expect((await patch({})).ok()).toBeTruthy();
    await seedMerchant(page, signin);
    await page.goto('/merchant/pos');
    const card = page.locator('[data-pos-items]');
    await card.getByRole('button', { name: /^Prices in/ }).click();
    await page.locator('.ui-picker-row').filter({ hasText: 'DGB' }).first().click();
    await card.getByLabel('Name', { exact: true }).fill('Coffee');
    await card.getByLabel('Price', { exact: true }).fill('3.5');
    await card.getByRole('button', { name: 'Add' }).click();
    await expect(card.getByRole('listitem')).toContainText('3.5 DGB');
    await expectNoSeriousA11yViolations(page);

    const pairing = await (await api.post('/v1/pay/pos/pairings', { headers: bearer(signin.token), data: { storeId: store, deviceLabel: 'Items' } })).json();
    const claim = await (await api.post('/v1/pay/pos/claim', { data: { code: pairing.code } })).json();
    const context = await browser.newContext();
    const till = await context.newPage();
    await till.addInitScript((d) => {
        localStorage.setItem('digipay.pos.device:v1', JSON.stringify(d));
        localStorage.setItem('digipay.pos.currency:v1', 'DGB');
    }, { apiKey: claim.apiKey, storeId: claim.storeId, storeName: claim.storeName, merchantName: claim.merchantName });
    await till.goto('/pos');
    const coffee = till.locator('[data-item="Coffee"]');
    await coffee.click();
    await coffee.click();
    await expect(till.locator('.dp-pos-charge')).toContainText('7');

    const manifest = await till.evaluate(async () => (await fetch(document.querySelector('link[rel=manifest]').href)).json());
    expect(manifest).toMatchObject({ start_url: '/pos', display: 'standalone' });
    for (const icon of manifest.icons) expect((await till.request.get(icon.src)).ok()).toBeTruthy();
    await context.close();
    await patch({});
    await api.dispose();
});
