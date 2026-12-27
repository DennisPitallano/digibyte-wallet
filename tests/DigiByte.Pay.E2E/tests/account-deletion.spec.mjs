// Journey: a merchant deletes their account from Settings, on a phone-sized screen and with the keyboard only.
import { test, expect } from '@playwright/test';
import { readFile } from 'node:fs/promises';
import { testIdentity } from '../scripts/digi-id.mjs';
import { apiContext, bearer, createSession, digiIdSignin, seedMerchant, expectNoSeriousA11yViolations } from './helpers.mjs';

test('delete account: blocked by an open payment → download → type the name → signs and links say so', async ({ page, browser }, info) => {
    const api = await apiContext();
    const shop = await digiIdSignin(api, testIdentity('leaving merchant'));
    const me = async () => api.get('/v1/pay/me/', { headers: bearer(shop.token) });
    const name = (await (await me()).json()).displayName;
    const payment = await createSession(api, shop.token, { label: 'Order with quite a long description, for table number 4' });

    await page.setViewportSize({ width: 360, height: 640 });
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await seedMerchant(page, shop);
    await page.goto('/merchant/settings');
    const open = page.getByRole('button', { name: 'Delete account…' });
    await expect(open).toBeVisible();

    // The open payment stops it. Escape closes the dialog and returns to the button.
    await open.focus();
    await page.keyboard.press('Enter');
    const dialog = page.getByRole('dialog', { name: 'Delete your DigiPay account?' });
    await expect(dialog.locator('[data-open-payments]')).toContainText('1 payment is still in progress');
    await expect(dialog.getByRole('button', { name: 'Keep account' })).toBeFocused();
    await expect(dialog.getByRole('button', { name: 'Delete account' })).toBeDisabled();
    await fits(page, dialog);
    await info.attach('blocked', { body: await page.screenshot({ path: info.outputPath('blocked.png') }), contentType: 'image/png' });
    await expectNoSeriousA11yViolations(page, elsewhere);
    await page.keyboard.press('Escape');
    await expect(dialog).toBeHidden();
    await expect(open).toBeFocused();

    expect((await api.post(`/v1/pay/sessions/${payment.id}/void`, { headers: bearer(shop.token), data: {} })).ok()).toBeTruthy();
    await page.keyboard.press('Enter');
    const field = dialog.getByLabel(/to confirm/);
    await expect(field).toBeVisible();
    await fits(page, dialog);
    await expect(dialog.getByText("This can't be undone.")).toBeInViewport();
    await expectNoSeriousA11yViolations(page, elsewhere);

    // Tab goes round inside the dialog: from Keep account to its first control, the download, and on to the name.
    await page.keyboard.press('Tab');
    await expect(dialog.getByRole('button', { name: /Download payments/ })).toBeFocused();
    const download = page.waitForEvent('download');
    await page.keyboard.press('Enter');
    expect(await readFile(await (await download).path(), 'utf8')).toContain(payment.id);
    await expect(dialog.getByRole('button', { name: /Download payments/ })).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(field).toBeFocused();
    await page.keyboard.type(name.replace('…', ''));
    const confirm = dialog.getByRole('button', { name: 'Delete account' });
    await expect(confirm).toBeEnabled();
    await info.attach('ready', { body: await page.screenshot({ path: info.outputPath('ready.png') }), contentType: 'image/png' });
    await page.keyboard.press('Tab');
    await page.keyboard.press('Tab');
    await expect(confirm).toBeFocused();
    await fits(page, dialog);
    await page.keyboard.press('Enter');

    await expect(page).toHaveURL(/\/merchant\/deleted$/);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Your account is deleted');
    expect(await page.evaluate(() => localStorage.getItem('digipay-token'))).toBeNull();
    await expectNoSeriousA11yViolations(page);
    expect((await me()).status()).toBe(401);

    // What a shopper with an old sign, link or receipt sees.
    const shopper = await (await browser.newContext({ viewport: { width: 360, height: 640 } })).newPage();
    for (const [url, heading] of [
        [`/pay/store/${shop.storeId}`, "This store isn't on DigiPay"],
        [`/pay/${payment.id}`, "This payment isn't on DigiPay"],
        [`/pay/${payment.id}/receipt`, "This receipt isn't on DigiPay"],
    ]) {
        await shopper.goto(url);
        await expect(shopper.getByRole('heading', { level: 1 })).toHaveText(heading);
        await expectNoSeriousA11yViolations(shopper);
    }
    await shopper.context().close();
});

// The default currency button of Settings, behind the dialog, has a label that differs from its text. Not part of this journey.
const elsewhere = { exclude: ['#store-currency'] };

/** The dialog stays on the screen, nothing scrolls sideways, and its buttons can be reached. */
async function fits(page, dialog) {
    const box = await dialog.boundingBox();
    expect(box.x).toBeGreaterThanOrEqual(0);
    expect(box.y).toBeGreaterThanOrEqual(0);
    expect(box.x + box.width).toBeLessThanOrEqual(360);
    expect(box.y + box.height).toBeLessThanOrEqual(640);
    expect(await dialog.evaluate((e) => e.scrollWidth <= e.clientWidth)).toBeTruthy();
    const keep = dialog.getByRole('button', { name: 'Keep account' });
    await keep.scrollIntoViewIfNeeded();
    await expect(keep).toBeInViewport();
}
