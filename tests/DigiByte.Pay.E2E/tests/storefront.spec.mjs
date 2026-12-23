// Journey (specs/045): a merchant turns on the pay page and saves the sign; a shopper scans it on a phone and reaches
// the checkout; the payment shows in the merchant's list.
import { readFileSync } from 'node:fs';
import { test, expect } from '@playwright/test';
import { apiContext, devSignin, bearer, latestSessions, seedMerchant, expectNoSeriousA11yViolations } from './helpers.mjs';

const storeId = 'sto_devmerchant000001';

test('storefront: turn on → print design → shopper scans and pays → merchant sees it', async ({ page, browser }) => {
    const api = await apiContext();
    const { token, merchantId } = await devSignin(api);
    const setPayPage = async (payPageEnabled) => {
        const res = await api.patch(`/v1/pay/stores/${storeId}`, { headers: bearer(token), data: { payPageEnabled } });
        expect(res.ok(), await res.text()).toBeTruthy();
    };
    await setPayPage(false);
    await seedMerchant(page, { token, merchantId });

    // Off by default: the sign previews but can't be saved.
    await page.goto('/merchant/storefront-qr');
    const png = page.getByRole('button', { name: 'Download PNG' });
    await expect(page.locator('.storefront-sheet svg')).toBeVisible();
    await expect(png).toBeDisabled();
    await page.getByRole('button', { name: 'Turn on pay page' }).click();
    await expect(png).toBeEnabled();

    // The sign carries the chosen border, the logo and the link to the pay page.
    await page.locator('[data-border-option="rounded"]').click();
    await expect(page.locator('.storefront-sheet [data-border="rounded"]')).toHaveCount(1);
    await expect(page.locator('.storefront-sheet [data-qr-logo]')).toHaveCount(1);
    const payUrl = await page.locator('.storefront-sheet [data-qr]').getAttribute('data-url');
    expect(new URL(payUrl).pathname).toBe(`/pay/store/${storeId}`);
    await expectNoSeriousA11yViolations(page);

    // The merchant's own logo goes on the sign and into the code, and is still there after a reload.
    await page.locator('#sf-logo').setInputFiles({
        name: 'logo.png',
        mimeType: 'image/png',
        buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhWpW2QAAAABJRU5ErkJggg==', 'base64'),
    });
    await expect(page.locator('.storefront-sheet [data-logo]')).toHaveCount(1);
    await page.locator('[data-qr-logo-option="mine"]').click();
    await expect(page.locator('.storefront-sheet [data-qr-logo]')).toHaveAttribute('href', /^data:image\//);
    await page.reload();
    await expect(page.locator('.storefront-sheet [data-logo]')).toHaveCount(1);
    await expect(page.locator('.storefront-sheet [data-border="rounded"]')).toHaveCount(1);

    // The picture is a real PNG of the whole sheet at 300 dpi (its size is in the file's header).
    const download = page.waitForEvent('download');
    await png.click();
    const file = readFileSync(await (await download).path());
    expect(file.subarray(1, 4).toString()).toBe('PNG');
    expect([file.readUInt32BE(16), file.readUInt32BE(20)]).toEqual([2244, 3059]);

    // The shopper, on a phone, with no sign-in.
    const phone = await browser.newContext({ viewport: { width: 375, height: 812 } });
    const shopper = await phone.newPage();
    await shopper.goto(payUrl);
    await expect(shopper.getByRole('heading', { level: 1 })).toContainText('Dev store');
    await expectNoSeriousA11yViolations(shopper);
    const amount = shopper.getByLabel(/^Amount/);
    const note = `E2E table ${Date.now() % 100000}`;
    // Typing before the page is interactive is lost, so fill until the form answers.
    await expect(async () => {
        await amount.fill('3.50');
        await shopper.getByLabel(/^Note for the shop/).fill(note);
        await shopper.getByRole('button', { name: 'Continue' }).click();
        await expect(shopper).toHaveURL(/\/pay\/ses_[^/?#]+$/, { timeout: 5_000 });
    }).toPass({ timeout: 30_000 });
    const sessionId = shopper.url().split('/').pop();
    await expect(shopper.getByText(/DGB/).first()).toBeVisible();

    const [session] = await latestSessions(api, token, 1);
    expect(session.id).toBe(sessionId);

    // The merchant's list marks it and shows the note.
    await page.goto('/merchant/sessions');
    await expect(page.getByText(note).first()).toBeVisible();
    await expect(page.getByText('Storefront', { exact: true }).locator('visible=true').first()).toBeVisible();

    // Turned off again, a printed sign takes no payments.
    await setPayPage(false);
    await shopper.goto(payUrl);
    await expect(shopper.getByText("This store isn't taking payments this way.")).toBeVisible();

    await phone.close();
    await api.dispose();
});
