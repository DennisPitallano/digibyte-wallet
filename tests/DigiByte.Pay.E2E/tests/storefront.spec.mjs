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

    // Off by default: the sign previews, and the one thing to do is turn it on.
    await page.goto('/merchant/storefront-qr');
    const png = page.getByRole('button', { name: 'Download PNG' });
    await expect(page.locator('.storefront-sheet svg')).toBeVisible();
    await expect(png).toHaveCount(0);
    await page.getByRole('button', { name: 'Turn on and get my sign' }).click();
    await expect(png).toBeEnabled();
    await expect(page.getByText('Your sign is ready.')).toBeVisible();

    // The sign carries the chosen border, the logo and the link to the pay page.
    await page.getByText('Change the design').click();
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
    await expect(shopper.getByText("This shop isn't taking payments here right now.")).toBeVisible();

    await phone.close();
    await api.dispose();
});

// specs/047: the merchant puts the same link on an NFC tag. The reader is a fake; real tags need a phone (quickstart.md).
test('storefront: the pay page link goes on an NFC tag, or can be copied where tags cannot be written', async ({ page, browser }) => {
    const api = await apiContext();
    const { token, merchantId } = await devSignin(api);
    const res = await api.patch(`/v1/pay/stores/${storeId}`, { headers: bearer(token), data: { payPageEnabled: true } });
    expect(res.ok(), await res.text()).toBeTruthy();

    // This browser has no NFC: the link and the steps for another app, and no write button.
    await seedMerchant(page, { token, merchantId });
    await page.goto('/merchant/storefront-qr');
    const plain = page.locator('[data-nfc-card]');
    await expect(plain.getByRole('button', { name: 'Copy link for the tag' })).toBeVisible();
    await expect(plain.locator('[data-nfc-action]')).toHaveCount(0);
    await expectNoSeriousA11yViolations(page);

    // One with a reader. Like Chrome, it refuses to start outside the person's own click.
    const phone = await browser.newContext({ viewport: { width: 375, height: 812 } });
    const merchant = await phone.newPage();
    await merchant.addInitScript(() => {
        window.tag = { records: [], locked: false };
        window.NDEFReader = class extends EventTarget {
            async scan({ signal }) {
                if (!navigator.userActivation.isActive) throw new DOMException('no click', 'NotAllowedError');
                window.holdTag = () => {
                    if (signal.aborted) return;
                    const event = new Event('reading');
                    event.message = { records: window.tag.records };
                    this.dispatchEvent(event);
                };
            }
            async write({ records }) {
                window.tag.records = records.map(r => ({ recordType: r.recordType, data: new TextEncoder().encode(r.data) }));
            }
            async makeReadOnly() { window.tag.locked = true; }
        };
    });
    await seedMerchant(merchant, { token, merchantId });
    await merchant.goto('/merchant/storefront-qr');
    const card = merchant.locator('[data-nfc-card]');
    const hold = () => merchant.evaluate(() => window.holdTag());

    // Written, then ready only once it has been read back.
    await card.getByRole('button', { name: 'Write NFC tag' }).click();
    await expect(card.getByRole('heading', { name: 'Hold the tag to your phone' })).toBeFocused();
    await hold();
    await expect(card.getByRole('heading', { name: 'Checking the tag' })).toBeVisible();
    await hold();
    await expect(card.getByRole('heading', { name: 'Tag ready' })).toBeVisible();
    const written = await merchant.evaluate(() => new TextDecoder().decode(window.tag.records[0].data));
    expect(written).toBe(await merchant.locator('.storefront-sheet [data-qr]').getAttribute('data-url'));
    await expectNoSeriousA11yViolations(merchant);

    // Locking asks first, then needs the same tag.
    await card.getByRole('button', { name: 'Lock tag' }).click();
    await expect(merchant.getByRole('alertdialog').or(merchant.getByRole('dialog'))).toBeVisible();
    await expectNoSeriousA11yViolations(merchant);
    expect(await merchant.evaluate(() => window.tag.locked)).toBe(false);
    await merchant.getByRole('button', { name: 'Lock for good' }).click();
    await expect(card.getByRole('heading', { name: 'Hold the same tag to your phone' })).toBeVisible();
    await hold();
    await expect(card.getByRole('heading', { name: 'Tag locked' })).toBeFocused();
    expect(await merchant.evaluate(() => window.tag.locked)).toBe(true);

    // The tag just made is still against the phone: that is not another tag.
    await card.getByRole('button', { name: 'Write another' }).click();
    await card.getByRole('button', { name: 'Write NFC tag' }).click();
    await expect(card.getByText('Hold the next tag')).toBeVisible();
    await hold();
    await expect(card.getByRole('heading', { name: "This tag already has this store's link" })).toBeFocused();
    await expectNoSeriousA11yViolations(merchant);

    // Something else on the next tag: replaced only when asked.
    await merchant.evaluate(() => { window.tag = { records: [{ recordType: 'text', data: new TextEncoder().encode('old') }], locked: false }; });
    await card.getByRole('button', { name: 'Write another' }).click();
    await expect(card.getByRole('button', { name: 'Cancel' })).toBeVisible();
    await hold();
    await expect(card.getByRole('button', { name: 'Replace' })).toBeVisible();
    expect(await merchant.evaluate(() => window.tag.records[0].recordType)).toBe('text');
    await card.getByRole('button', { name: 'Replace' }).click();
    await expect(card.getByRole('heading', { name: 'Hold the tag to your phone' })).toBeVisible();
    await hold();
    await expect(card.getByRole('heading', { name: 'Checking the tag' })).toBeVisible();
    await hold();
    await expect(card.getByRole('heading', { name: 'Tag ready' })).toBeVisible();

    // A tag that never comes: Cancel stops waiting.
    await card.getByRole('button', { name: 'Not now' }).click();
    await card.getByRole('button', { name: 'Write another' }).click();
    await card.getByRole('button', { name: 'Write NFC tag' }).click();
    await card.getByRole('button', { name: 'Cancel' }).click();
    await expect(card.getByRole('heading', { name: 'Stopped waiting' })).toBeVisible();

    // The printed sheet never includes the card.
    await merchant.emulateMedia({ media: 'print' });
    await expect(card).toBeHidden();

    await phone.close();
    await api.dispose();
});
