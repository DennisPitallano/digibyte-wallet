// Journey: a merchant signs in, creates a payment, and follows it from waiting to a receipt.
import { test, expect } from '@playwright/test';
import { apiContext, advance, devSignin, createSession, seedMerchant, latestSessions, expectNoSeriousA11yViolations } from './helpers.mjs';

test('merchant: dev sign-in → new payment → live updates → checkout → receipt', async ({ page }) => {
    const api = await apiContext();

    // Sign in with the Development-only button.
    await page.goto('/merchant/signin');
    await page.getByRole('button', { name: 'Sign in as dev merchant (local testing)' }).click();
    await expect(page).toHaveURL(/\/merchant\/?$/);
    await expect(page.getByRole('heading', { name: 'Overview', level: 1 })).toBeVisible();
    await expect(page.locator('main').getByRole('link', { name: 'New payment' }).first()).toBeVisible();

    const token = await page.evaluate(() => localStorage.getItem('digipay-token'));
    expect(token, 'sign-in stores the session token').toBeTruthy();

    // New payment for 25 DGB with a label.
    await page.locator('main').getByRole('link', { name: 'New payment' }).first().click();
    await expect(page.getByRole('heading', { name: 'New payment', level: 1 })).toBeVisible();
    await page.getByRole('button', { name: 'DGB', exact: true }).click();
    await page.getByLabel('Amount (DGB)').fill('25');
    await page.getByLabel(/^What it's for/).fill('E2E coffee');
    const create = page.getByRole('button', { name: 'Create payment' });
    await expect(create).toBeEnabled();
    await create.click();
    await expect(page.getByText('Payment created')).toBeVisible();
    await page.getByRole('link', { name: 'View payment' }).click();

    // The payment page: waiting for the customer.
    await expect(page).toHaveURL(/\/merchant\/sessions\/[^/?#]+/);
    const sessionId = decodeURIComponent(new URL(page.url()).pathname.split('/').pop());
    await expect(page.getByRole('heading', { name: 'Payment', level: 1 })).toBeVisible();
    await expect(page.locator('.ui-badge[data-status="pending"]').first()).toBeVisible();
    await expect(page.getByText('25 DGB').first()).toBeVisible();
    await expect(page.getByText('E2E coffee').first()).toBeVisible();

    // Paid with 3 confirmations, from the sandbox. The page must pick it up by itself (it polls every 10s).
    await page.evaluate(() => { window.__e2eNoReload = true; });
    await advance(api, token, sessionId, { to: 'paid', confirmations: 3 });
    await expect(page.locator('.ui-badge[data-status="paid"]').first()).toBeVisible({ timeout: 30_000 });
    await expect(page.getByText('3 of 6 confirmations')).toBeVisible();
    expect(await page.evaluate(() => window.__e2eNoReload), 'updated without a reload').toBe(true);

    // The customer's checkout shows the same progress.
    await page.goto(`/pay/${encodeURIComponent(sessionId)}`);
    await expect(page.locator('.ui-confirm-panel-value')).toHaveText('3 of 6');

    // Fully confirmed: the open checkout updates live.
    await advance(api, token, sessionId, { to: 'confirmed' });
    await expect(page.getByRole('heading', { name: 'Payment confirmed' })).toBeVisible({ timeout: 30_000 });

    // The receipt is the store's own, to print or to save as a PDF.
    await page.getByRole('link', { name: 'View receipt' }).click();
    await expect(page).toHaveURL(new RegExp(`/pay/${sessionId}/receipt`));
    await expect(page.locator('#receipt-heading')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Print or save as PDF' })).toBeVisible();

    await api.dispose();
});

test('a phone pays with its own wallet first, and can still show the code', async ({ browser }) => {
    const api = await apiContext();
    const { token } = await devSignin(api);
    const session = await createSession(api, token, { amount: 5, label: 'E2E phone' });
    const phone = await browser.newContext({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });
    const page = await phone.newPage();

    await page.goto(`/pay/${encodeURIComponent(session.id)}`);
    await expect(page.getByRole('link', { name: 'Open in wallet' })).toBeInViewport();
    const code = page.getByRole('img', { name: 'Scan to pay' });
    await expect(code).toBeHidden();
    await page.getByText('Show the code for another phone').tap();
    await expect(code).toBeVisible();

    await page.goto('/merchant/signin');
    await expect(page.getByRole('link', { name: 'Open my wallet app' })).toHaveAttribute('href', /^digiid:/);
    await expect(page.getByRole('img', { name: 'Scan with your DigiByte wallet' })).toBeHidden();

    await phone.close();
    await api.dispose();
});

test('a new payment on screen says so once the customer has paid', async ({ page }) => {
    const api = await apiContext();
    const shop = await devSignin(api);
    await seedMerchant(page, shop);
    await page.goto('/merchant/links'); // the old address
    await page.getByRole('button', { name: 'DGB', exact: true }).click();
    await page.getByLabel('Amount (DGB)').fill('3');
    await page.getByRole('button', { name: 'Create payment' }).click();
    await expect(page.getByRole('img', { name: 'QR code for the payment page' })).toBeVisible();
    const link = await page.locator('#np-link').textContent();
    await advance(api, shop.token, link.trim().split('/').pop(), { to: 'paid' });
    await expect(page.locator('[data-created] .ui-badge[data-status="paid"]')).toBeVisible({ timeout: 20_000 });
    await expect(page.getByRole('img', { name: 'QR code for the payment page' })).toBeHidden();
    await api.dispose();
});

test('a tablet is connected by opening the scanned address and one tap', async ({ page, browser }) => {
    const api = await apiContext();
    await seedMerchant(page, await devSignin(api));
    await page.goto('/merchant/pos');
    await page.getByRole('button', { name: 'Get a code' }).click();
    await expect(page.getByRole('img', { name: /opens the till on the tablet/ })).toBeVisible();
    const code = (await page.locator('.dash-pair-code').textContent()).trim();

    const tablet = await (await browser.newContext({ viewport: { width: 820, height: 1180 }, hasTouch: true })).newPage();
    await tablet.goto(`/pos#pair=${code}`);
    await expect(tablet.locator('#pos-pair-code')).toHaveValue(code);
    await expect(tablet).toHaveURL(/\/pos$/); // the code is out of the address
    await tablet.getByRole('button', { name: 'Connect this device' }).click();
    await expect(tablet.locator('#pos-pair-code')).toBeHidden();
    await expect(page.getByText('Tablet paired')).toBeVisible({ timeout: 20_000 });

    // "Did it go through?": the till's own list says so, and has the receipt.
    await tablet.keyboard.type('7');
    await expect(tablet.locator('.dp-pos-charge')).toBeEnabled();
    await tablet.keyboard.press('Enter');
    await expect(tablet.getByRole('img', { name: 'Scan to pay' })).toBeVisible();
    const shop = await devSignin(api);
    const [sale] = await latestSessions(api, shop.token, 1);
    await advance(api, shop.token, sale.id, { to: 'paid' });
    await tablet.getByRole('button', { name: 'Till menu' }).click();
    await tablet.getByRole('button', { name: /^Recent sales/ }).click();
    const row = tablet.locator(`[data-sale="${sale.id}"]`);
    await expect(row.getByText('Payment received')).toBeVisible();
    await row.getByRole('button', { name: /^Show receipt/ }).click();
    await expect(row.getByRole('img', { name: 'QR code for the receipt' })).toBeVisible();
    await expectNoSeriousA11yViolations(tablet);
    await tablet.context().close();
    await api.dispose();
});

test('the docs: an old link lands on the new page, and search finds a section', async ({ page }) => {
    await page.goto('/docs#webhooks');
    await expect(page).toHaveURL(/\/docs\/webhooks#webhooks$/);
    await expect(page.locator('#webhooks')).toBeInViewport();
    await page.getByRole('searchbox', { name: 'Search the docs' }).fill('idempotency');
    await page.getByRole('link', { name: /Safe retries/ }).first().click();
    await expect(page).toHaveURL(/\/docs\/payments#retries$/);
    await expect(page.locator('#retries')).toBeInViewport();
});

test('merchant: connect a website in steps, and read back what was done', async ({ page }) => {
    const api = await apiContext();
    await seedMerchant(page, await devSignin(api));
    await page.goto('/merchant/connect');

    await page.getByRole('button', { name: /^WooCommerce/ }).click();
    await expect(page.getByRole('heading', { name: '1. Install the plugin' })).toBeVisible();
    await page.locator('#new-key-label').fill('E2E shop');
    await page.getByRole('button', { name: 'Create key' }).click();
    await expect(page.getByText(/^dgp_/).first()).toBeVisible();
    await expectNoSeriousA11yViolations(page);

    // Once the key is put away, its step folds and the next one is named.
    await page.getByRole('button', { name: 'Dismiss' }).click();
    await expect(page.locator('[data-done-step] summary')).toContainText('2. Create a key');
    await expect(page.locator('[data-connect-next]')).toContainText('step 3');
    await expectNoSeriousA11yViolations(page);

    // An address people guess opens the right page.
    await page.goto('/merchant/activity');
    const entry = page.locator('[data-action="key.create"]').filter({ hasText: 'You created the API key “E2E shop”' });
    await expect(entry).toBeVisible();
    await page.locator('[data-kind="map"]').click();
    await expect(entry).toHaveCount(0);
    await page.locator('[data-kind="keys"]').click();
    await expect(entry).toBeVisible();
    await expectNoSeriousA11yViolations(page);
});
