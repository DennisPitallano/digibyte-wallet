# Tasks: Storefront QR Designer

**Input**: Design documents in `specs/045-storefront-qr/` ([plan](plan.md), [spec](spec.md), [research](research.md),
[data model](data-model.md), [contracts](contracts/), [quickstart](quickstart.md))

**Tests**: included, because the plan and quickstart require coverage and this adds anonymous endpoints. Write each
story's tests first and see them fail.

**Format**: `[ID] [P?] [Story?] description with file path`. `[P]` = different files, no unfinished dependency.

## Phase 1: Setup

- [X] T001 Create branch `feature/storefront-qr` from `main`, then confirm `dotnet test tests/DigiByte.Pay.Api.Tests` and `dotnet test tests/DigiByte.Pay.Web.Tests` pass before any change
- [X] T002 Amend `.specify/memory/constitution.md` (MINOR, 1.3.0, with a Sync Impact Report): anonymous storefront checkout creation is allowed only when the merchant turned it on, rate-limited and capped, and it can move no funds. Land it as its own change before any code

## Phase 2: Foundational (blocks every story)

- [X] T003 [P] Add `PayPageEnabled` (bool, default false) to `src/DigiByte.Pay.Api/Data/PayStore.cs` and `ShopperNote` (string, max 60, nullable) to `src/DigiByte.Pay.Api/Data/PaySession.cs`
- [X] T004 Configure both fields and an index on `Sessions (StoreId, Source, Status, ExpiresAt)` in `src/DigiByte.Pay.Api/Data/DigiPayDbContext.cs`, then add an EF migration `AddStorefront` in `src/DigiByte.Pay.Api/Migrations/`
- [X] T005 Add the matching SQLite dev shims (`ALTER TABLE` for both columns, `CREATE INDEX IF NOT EXISTS`) beside the existing ones in `src/DigiByte.Pay.Api/Program.cs`
- [X] T006 Write tests in `tests/DigiByte.Pay.Api.Tests/StoreAddressAllocatorTests.cs`: 20 concurrent session creations on one xpub store get 20 different addresses; indexes continue from `NextAddressIndex`
- [X] T007 Create `src/DigiByte.Pay.Api/Services/StoreAddressAllocator.cs` that takes the next index with one `UPDATE "Stores" SET "NextAddressIndex" = "NextAddressIndex" + 1 ... RETURNING` (follow `Services/DdAddressAllocator.cs`), register it in `Program.cs`, and use it in POST `/sessions` in `src/DigiByte.Pay.Api/Endpoints/PaymentsEndpoints.cs`
- [X] T008 Write tests in `tests/DigiByte.Pay.Api.Tests/StorePayPageSettingTests.cs`: off by default; turning on without an xpub returns 400 `pay_page_needs_xpub`; changing the receive setting away from an xpub turns it off; a POS key gets 403; a change writes an audit entry
- [X] T009 Add `payPageEnabled` to PATCH `/v1/pay/stores/{id}` and to store reads in `src/DigiByte.Pay.Api/Endpoints/StoresEndpoints.cs` and `Endpoints/MerchantMeEndpoints.cs`, with the rules tested in T008

**Checkpoint**: the database, safe address allocation and the on/off setting work.

## Phase 3: User Story 2 - Scan, enter the amount and pay (P1)

Built first because the sign in User Story 1 links to this page.

**Goal**: a shopper opens `/pay/store/{storeId}`, enters an amount and gets a normal checkout the merchant can see.

**Independent test**: turn the page on for a testnet store (PATCH), open the link, pay, and see it in the dashboard.

### Tests

- [X] T010 [P] [US2] Write `tests/DigiByte.Pay.Api.Tests/StorefrontEndpointTests.cs` for both endpoints in `contracts/api.md`: every status and error code; default currency (else USD, `DD` read as USD); minimum 0.1 DGB; maximum 10,000 US dollars' worth, or 10,000,000 DGB with no rate; no rate allows DGB only; only `storeName`, `network`, `available`, `currency`, `rateAvailable` returned
- [X] T011 [P] [US2] Write `tests/DigiByte.Pay.Api.Tests/StorefrontLimitTests.cs`: 5 new checkouts a minute per visitor and 20 per store; refused input does not count; at most 15 open unpaid per store; expiry 10 minutes; with 15 unused indexes past the highest paid one the oldest safe-to-reuse storefront address is reused; reuse follows `data-model.md`, with cases for unpaid POS and API checkouts (never counted), a changed xpub, a DigiDollar-paid checkout (its DGB address comes from the DGB payment option), an explorer outage or slow answer, and at most 3 candidates checked; 503 `busy` only at 15 open
- [X] T012 [P] [US2] Add to `tests/DigiByte.Pay.Api.Tests/InvoiceMonitorSharedAddressTests.cs`: an address with any transaction, confirmed or not, is never reused; after reuse, a late payment of a different amount within 3 days settles the old checkout
- [X] T013 [P] [US2] Write `tests/DigiByte.Pay.Api.Tests/StorefrontListingTests.cs`: storefront + `Expired` rows are left out of the list, counts, CSV and analytics unless `status=expired`; no `session.expired` webhook for them; a late payment returns the row and notifies; `shopperNote` is in merchant reads and CSV (last column) and absent from public session reads and the payment URI; the owner's read of `GET /sessions/{id}` includes the note, anonymous and other-merchant reads don't; webhooks never carry the note; a storefront checkout returns the store name as `merchantName`
- [X] T014 [P] [US2] Write `tests/DigiByte.Pay.Web.Tests/StorePayTests.cs`: amount and note form, off message, not found, errors keep the typed values (including 429 and `busy`), success navigates to `/pay/{sessionId}`

### Implementation

- [X] T015 [P] [US2] Create `src/DigiByte.Pay.Api/Services/StorefrontLimiter.cs`: singleton with 5/minute per visitor (`TrustedClient.AddressOf`) and 20/minute per store, returning `Retry-After`
- [X] T016 [US2] Create `src/DigiByte.Pay.Api/Services/StorefrontCheckoutService.cs` (research R1, R3, R5, R6): per-store lock; eligibility (`Xpub` and `PayPageEnabled`); price through `DgbPriceService` filling `FiatCurrency`, `FiatAmount`, `DgbPriceAtCreation`; note trimmed, control characters removed, max 60; 15-open cap; unused run and reuse exactly as in `data-model.md` (a checkout's DGB address is its DGB `PaySessionOption` when it has one, else `Address`; only DGB addresses matching the current xpub; highest paid index over every source; distinct unused storefront addresses above it; reuse `Expired` or `Voided` unpaid checkouts, or DigiDollar-paid ones after the 3-day watch, with no open checkout on the address, oldest expiry first; new address if none is reusable); check the explorer shows no transactions with a call that reports failure, not `ReadDgbAsync`, which returns an empty list on errors, and do not reuse if it fails; try at most 3 candidates within 3 seconds in all, then take a new address, so the store lock is never held by a slow explorer; `Source = "storefront"`; expiry 10 minutes; start on DGB, set `BuyerChoice` under the same conditions as `SessionOptionService.Allowed`, never make a DD address at creation
- [X] T017 [US2] Add GET `/stores/{id}/pay-page` and POST `/stores/{id}/checkouts` to `src/DigiByte.Pay.Api/Endpoints/PublicEndpoints.cs` as in `contracts/api.md`; limiter applied after validation; register services in `Program.cs`
- [X] T018 [US2] In `src/DigiByte.Pay.Api/Endpoints/PaymentsEndpoints.cs` hide storefront + `Expired` rows unless `status=expired` (list, total, CSV), add `shopperNote` to merchant responses only, include it in `GET /sessions/{id}` only for the owner (`MerchantAuthenticator.GetCallerAsync`, and the store for a POS key), append the CSV column; for `storefront` checkouts return the store name as `MerchantName`, and keep `shopperNote` out of webhook payloads
- [X] T019 [US2] Apply the same exclusion to analytics and daily stats in `src/DigiByte.Pay.Api/Endpoints/StoresEndpoints.cs`
- [X] T020 [US2] In `src/DigiByte.Pay.Api/Services/InvoiceMonitor.cs` send no `session.expired` webhook for storefront sessions; check that the shared-address handling treats a reused xpub address as shared
- [X] T021 [P] [US2] Move the visitor-address headers from `src/DigiByte.Pay.Web/Components/Pages/Signin.razor` into `src/DigiByte.Pay.Web/Components/Shared/Ui/VisitorHeaders.cs` and use it in both places
- [X] T022 [US2] Create `src/DigiByte.Pay.Web/Components/Pages/StorePay.razor` (`/pay/store/{StoreId}`) as in `contracts/ui.md`: shopper layout and theme picker, numeric keyboard, note max 60, DGB fallback with no rate, errors beside the field, no Baku
- [X] T023 [US2] In `src/DigiByte.Pay.Web/Components/Pages/Dashboard.razor` show a "Storefront" chip and the note on payment rows, and poll every 5 seconds while the Payments section is open and visible; show the note in `Components/Pages/SessionDetail.razor`

**Checkpoint**: a shopper can pay through the link and staff see it without reloading.

## Phase 4: User Story 1 - Print a ready-made QR sign (P1)

**Goal**: the merchant opens "Storefront QR", turns on the pay page and prints a poster.

**Independent test**: print the poster, scan it with a phone, reach that store's pay page.

### Tests

- [ ] T024 [P] [US1] Write `tests/DigiByte.Pay.Web.Tests/StorefrontPanelTests.cs`: section route `/merchant/storefront-qr`; load failed (retry, no sign); no xpub (link to Settings#receive); page off (print disabled, turn-on button); ready; test-network mark; QR encodes exactly `{web base}/pay/store/{storeId}`; switching store updates the sign

### Implementation

- [ ] T025 [US1] Add `new("storefront", "storefront-qr", "Storefront QR", "printer", 0, false, false, Payments)` to `src/DigiByte.Pay.Web/Components/Pages/Merchant/DashboardSections.cs` and update `DashboardRouteTests.cs` if it lists sections
- [ ] T026 [P] [US1] Create `src/DigiByte.Pay.Web/Components/Shared/StorefrontSign.razor`: SVG sized in mm (poster 190 × 259 mm, QR 150 mm), store name, QR drawn as vector modules from QRCoder (level H, 4-module margin, dark on white), pay steps that never mention or promise DigiDollar, DigiByte mark, "TEST – do not pay" on testnet/regtest, long names fitted so nothing covers the QR
- [ ] T027 [US1] Create `src/DigiByte.Pay.Web/Components/Shared/StorefrontPanel.razor`: preview, states from `contracts/ui.md`, turn on / turn off (confirmation), copy link, open pay page, print button
- [ ] T028 [US1] Render `StorefrontPanel` for the `storefront` section in `src/DigiByte.Pay.Web/Components/Pages/Dashboard.razor` (wiring only)
- [ ] T029 [US1] Add print styles in `src/DigiByte.Pay.Web/wwwroot/css/digipay-dashboard.css`: only the sheet prints, true size, `@page` for A4 or Letter, a paper choice in the panel (A4 by default, US Letter for stores whose currency is USD), unaffected by theme or background-colour settings; check the stylesheet's `media` loading trick in `Components/App.razor` still applies it

**Checkpoint**: MVP complete (User Stories 1 and 2).

## Phase 5: User Story 3 - Formats and shop styling (P2)

**Goal**: four formats, three styles, accent, wording and logo, with a live preview.

**Independent test**: change each option, print each format on A4 and Letter, compare with the preview.

- [ ] T030 [P] [US3] Add tests to `tests/DigiByte.Pay.Web.Tests/StorefrontPanelTests.cs`: each format's sizes and copy count; headline max 40, message max 90; invalid stored values fall back to defaults; accent never colours QR modules or their background; reset
- [ ] T031 [US3] Create `src/DigiByte.Pay.Web/Components/Shared/StorefrontDesign.cs`: `format` poster|card|tent|stickers (default poster), `style` classic|bold|ink-saver (classic), `accent` `#rrggbb` (DigiByte blue), `headline` ≤40 ("Pay with DigiByte"), `message` ≤90 (empty), `paper` a4|letter (a4, letter for USD stores), `logo` data URL or null
- [ ] T032 [US3] Extend `StorefrontSign.razor` with counter card (105 × 148 mm, cut marks, QR 65 mm), table tent (two 100 × 125 mm faces, one rotated 180°, fold guide, QR 60 mm) and stickers (3 × 4 of 60 × 62 mm, cut guides, QR 36 mm)
- [ ] T033 [US3] Add the classic, bold and ink-saver styles to `StorefrontSign.razor`, readable in black and white
- [ ] T034 [P] [US3] Create `src/DigiByte.Pay.Web/wwwroot/storefront.js` (load it in `Components/App.razor`): save and read the design in `localStorage["digipay.storefront.{storeId}"]`; accept PNG, JPEG or WebP up to 5 MB, scale to 600 px, return a data URL; refuse SVG and non-images with a reason; cover the file checks and storage fallbacks with `node --test` in `src/DigiByte.Pay.Web/tests/js/storefront.test.mjs`
- [ ] T035 [US3] Add the option controls to `StorefrontPanel.razor` (side by side on wide screens, below the preview on phones, keyboard and screen-reader labels), saved per store

**Checkpoint**: every format and style previews and prints.

## Phase 6: User Story 4 - Save and share the file (P3)

**Goal**: save the sign as PDF or PNG; choices are still there next time.

**Independent test**: save both, open them elsewhere, reload the page and see the same choices.

- [ ] T036 [P] [US4] Add to `StorefrontPanelTests.cs`: Save as PDF and Download PNG are disabled while the page is off; the PDF hint shows
- [ ] T037 [US4] Add PNG export to `src/DigiByte.Pay.Web/wwwroot/storefront.js`: draw the sheet SVG to a canvas at 300 dpi with fonts and logo embedded as data URLs, download as `storefront-{store}-{format}.png`; extend `tests/js/storefront.test.mjs` for the file name and 300 dpi size
- [ ] T038 [US4] Add "Save as PDF" (print window with a short "choose Save as PDF" hint) and "Download PNG" to `StorefrontPanel.razor`

**Checkpoint**: all four stories work.

## Phase 7: Polish and release

- [ ] T039 [P] Update `docs/ARCHITECTURE.md`, `docs/PROCESS_FLOWS.md`, the merchant docs in `src/DigiByte.Pay.Web/Components/Pages/Docs.razor` and `CHANGELOG.md`
- [ ] T040 [P] Check how far the merchant's DigiDollar wallet looks ahead on its key (research R6) and record the answer in `research.md`; raise it with the owner if abandoned switches could exceed it
- [ ] T041 Check the panel and pay page on phone, tablet and desktop widths, light and dark, keyboard only
- [ ] T042 Run `quickstart.md`, including printing each format on A4 and US Letter and scanning with a phone (needs a person with a printer)
- [ ] T043 Before release, set the same `DigiPay:TrustedClientKey` on both apps, and flag the pull request as security-relevant

## Dependencies

- Setup → Foundational → US2 → US1 → US3 → US4 → Polish.
- US1 needs US2's page to scan to. US3 and US4 extend US1's sign; US4 does not need US3.
- Same-file order: T018 before T013 passes; T026 → T032 → T033; T027 → T035 → T038; T034 → T037.

## Parallel opportunities

- Foundational: T003 alone, then T006 and T008 can be written together.
- US2 tests: T010, T011, T012, T013, T014. US2 code: T015 and T021 alongside T016.
- US1: T024 and T026. US3: T030 and T034. Polish: T039, T040.

## Implementation strategy

1. **MVP**: Phases 1 to 4 (User Stories 2 and 1): a poster that takes payments. Neither story is useful alone.
2. Add formats and styling (US3), then file saving (US4).
3. Finish Phase 7 before merging to `main`, which deploys live.
