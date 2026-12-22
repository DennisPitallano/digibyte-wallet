# Research: Storefront QR

**Date**: 2026-12-23. Findings are from reading the code on `main` at `7e2d0f63`.

## R1. Unpaid checkouts and the wallet's address gap (FR-020) — APPROVED 2026-12-23

**Finding.** An xpub store gives each DGB payment the next index. The DigiByte wallet, like most wallets, stops
looking after 20 unused addresses in a row (`WalletService.ReceiveGapLimit`; deep scan 500). Strangers can start 20
checkouts a minute, so abandoned ones would push later payments out of sight within a minute.

**The conflict.** A new address every time (FR-017) and a bounded run of unused addresses (FR-020) cannot both hold
without limit: either checkouts are refused, or addresses are used again.

**Decision** (approved by the owner; spec FR-017, FR-020, SC-006 updated).
- At most **15** storefront checkouts per store may be open and unpaid.
- Storefront checkouts expire after **10 minutes** (not the store's default).
- When the store already has 15 unused indexes past its highest paid one, a new storefront checkout takes the address
  of the oldest storefront checkout that is safe to reuse (expired or voided unpaid, or paid in DigiDollar after its
  3-day watch) instead of a new one. Never an open one, and never an address that received DGB.
- Only storefront addresses under the current xpub are counted and reused, and one is reused only when the explorer
  shows no transactions on it. If none is safe to reuse, a new address is taken; only 15 open checkouts make the shopper
  wait. In rare cases the unused run can therefore pass 15.

**What it gives up.** Money paid late, after the address was reused, can mark the newer checkout paid: within 3 days
only if the amounts match within 1%, later whatever the amount. The money reaches the merchant either way. This is an
exception to FR-017 and SC-006. Someone holding
15 checkouts open can also block the pay page for up to 10 minutes.

**Alternatives.** Refuse rather than reuse (strict FR-017, but 15 abandoned checkouts block the store for the 3-day late
window). Always a new address and tell merchants to deep-scan (breaks FR-020, and other wallets may show nothing).

## R2. Taking an address index safely

**Finding.** `POST /v1/pay/sessions` reads `NextAddressIndex`, adds one and saves later, so two requests at once can
get the same address. Anonymous traffic makes that likely.
**Decision.** One `StoreAddressAllocator` using `UPDATE … RETURNING`, as `DdAddressAllocator` does, used by both the
existing endpoint and the storefront. Choosing a reused address is serialised per store (in-process lock; DigiPay runs
one API instance).

## R3. Who creates the checkout

**Decision.** New anonymous endpoints under `/v1/pay/public/stores/{id}`. The client sends only an amount, a unit and a
note; address, rate and DGB amount are decided by the API.
**Rejected.** Pay.Web holding a merchant key; putting the amount in DGB from the browser.

## R4. Limits (FR-019)

**Finding.** Pay.Web calls the API from its own server, so per-IP limits see one caller unless
`DigiPay:TrustedClientKey` is set on both apps (`TrustedClient`, `Signin.razor`).
**Decision.** A singleton limiter checks 5/minute per visitor and 20/minute per store after validation, so refused
input doesn't count. `DigiPay:TrustedClientKey` is a **deployment requirement**: without it every visitor shares 5 a
minute. The same visitor-header code moves to a shared helper.

## R5. Currency and amount

**Decision.** Store `DefaultCurrency`, else USD (`DD` is read as USD). `DgbPriceService` converts; `FiatCurrency`,
`FiatAmount` and `DgbPriceAtCreation` are filled, so the existing buyer choice applies. With no rate, the shopper may
enter DGB. Bounds: at least 0.1 DGB; at most 10,000 US dollars' worth (10,000,000 DGB when there is no rate).

## R6. DigiDollar

**Decision.** A storefront checkout starts on DGB and makes a DD address only when the shopper switches (also for
stores whose default is DD), because DD addresses are never reused. **To verify in implementation:** how far the
merchant's DD wallet looks ahead on its key.

**Answer (checked 2026-12-23).** The wallet's normal restore scan stops after 20 unused receive addresses
(`DigiDollarService.GapLimit`). "Look further for DigiDollar" goes 500 (`DeepScanGapLimit`), and DigiPay warns the
merchant when more than 500 DD addresses in a row are unpaid (`DdUnpaidRunWarningAt`). Each storefront checkout that
is switched to DD and abandoned uses one. The limits allow up to 90 open-and-expired checkouts an hour per store, so
someone doing it on purpose could pass 500 in about six hours. No money is lost (the key derives every address),
but the wallet would not show a DD payment beyond the search. Only stores with DigiDollar on are affected.
**Owner decision (2026-12-23): cut off at 400.** A new storefront checkout offers DD only while the key's unpaid run is
under 400 (`DdCutoffRun`); DGB is unaffected. Checkouts already open (at most 15) can still switch, so storefront use
stays short of 500. A paid DD payment at a higher index, from the till or a link, resets the run and brings DD back.

## R7. Expired unpaid checkouts (FR-018)

**Decision.** `Source = "storefront"`. Lists, counts, CSV and analytics leave out storefront + Expired unless the
status filter is `expired`. `ExpireIfDueAsync` sends no webhook for them. A late payment changes the status, so the
checkout returns and notifies as usual.

## R8. New payments appearing on their own

**Decision.** The Payments section polls every 5 seconds while open and visible, not only while a listed payment can
still change. **Rejected:** a merchant SignalR group (new authenticated hub surface for one list).

## R9. Drawing, printing and saving the sign

**Decision.** One SVG per sheet, sized in millimetres, built in Blazor. The QR is drawn as vector modules from QRCoder
(level H, 4-module margin). Print with `@page` and print CSS; PNG by drawing the same SVG to a canvas at 300 dpi in the
browser. Fonts and logo are embedded as data URLs so print, preview and PNG match.
**Layout.** Everything fits 190 × 259 mm, inside both A4 and US Letter. A paper choice sets `@page`.

| Format | Size on the sheet | QR width |
|--------|-------------------|----------|
| Poster | 190 × 259 mm | 150 mm (10:1 for 1.5 m) |
| Counter card | 105 × 148 mm, cut marks | 65 mm |
| Table tent | two 100 × 125 mm faces, one rotated 180° | 60 mm |
| Stickers | 3 × 4 of 60 × 62 mm | 36 mm |

**Rejected.** Server-side PDF (new dependency); HTML-to-image libraries (tainted canvas, uneven output).

## R10. Merchant logo

**Decision.** PNG, JPEG or WebP up to 5 MB, scaled in the browser to 600 px and kept with the design in
`localStorage`, per store. It is never uploaded. SVG files are refused.
