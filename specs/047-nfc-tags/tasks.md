# Tasks: NFC Tags

**Input**: Design documents in `specs/047-nfc-tags/` ([plan](plan.md), [spec](spec.md), [research](research.md),
[data model](data-model.md), [contracts](contracts/), [quickstart](quickstart.md))

**Tests**: included. The constitution requires them for `DigiByte.Wallet`, and the plan and quickstart require them
elsewhere. Write each story's tests first and see them fail.

**Format**: `[ID] [P?] [Story?] description with file path`. `[P]` = different files, no unfinished dependency.
**(phone)** = needs a real phone and tags, so a person does it.

**Order**: phases follow the release order in FR-028, so the documentation story comes before the shared script it does not
need. Each release is its own branch from `main` and its own pull request. Merging deploys live.

## Phase 1: Setup

- [X] T001 Commit `specs/047-nfc-tags/` on a new branch `feature/nfc-docs` made from `main`, leaving the unrelated uncommitted files alone

## Phase 2: User Story 4 - Read an honest description (P1) - Release 1

**Goal**: the documentation stops claiming NFC works.

**Independent test**: every NFC statement in the repository's documentation matches the released apps, which have none.

- [X] T002 [P] [US4] In `README.md`, remove the "NFC tap-to-pay" feature line and mention NFC tags only as planned, linking `docs/ROADMAP.md`
- [X] T003 [P] [US4] In `docs/ROADMAP.md`, replace the checked "NFC tap-to-pay (Web NFC API)" with unchecked items for storefront tags, personal tags and tapping in the scanner (specs/047)
- [X] T004 [P] [US4] In `docs/ARCHITECTURE.md`, correct the `NfcService` row: present but unused, to be replaced by specs/047
- [X] T005 [US4] Add the correction to `CHANGELOG.md` under Unreleased, then search the repository for "nfc", "tap-to-pay" and "contactless" to confirm no other claim is left

**Checkpoint**: Release 1 can ship.

## Phase 3: Foundational - shared tag script (blocks US1, US2 and US3)

On branch `feature/nfc-storefront-tags`, made from `main` after release 1.

- [X] T006 Write `src/DigiByte.Pay.Web/tests/js/nfc.test.mjs` with a fake `NDEFReader`, covering the rules and states in `contracts/nfc-script.md`: `facts` without a permission prompt; blank; one "empty" record; occupied, then replaced; same link already there; mismatch; the read event delivered during a write is ignored; every `failed` reason; hidden page; 60-second timeout; late event from an old session; a lock waits for a tag, and another tag gives `different` with nothing locked; `http://localhost` with any port accepted; every other `http://` link refused, including `http://localhost.example.com`; `read` capped at 4,096 characters; `bind` runs inside the click event
- [X] T007 Create `src/DigiByte.UI/wwwroot/js/nfc.js` (`window.digiNfc`: `facts`, `write`, `lock`, `read`, `bind`, `unbind`, `cancel`) to pass T006, following the session diagram in `data-model.md`. Update the comment in `src/DigiByte.UI/DigiByte.UI.csproj`, which says the library holds only styles, fonts and images
- [X] T008 Load `_content/DigiByte.UI/js/nfc.js` with `defer` in `src/DigiByte.Pay.Web/Components/App.razor`
- [ ] T009 **(phone)** Make a throwaway page in the session's scratch folder, not in the repository, that loads `src/DigiByte.UI/wwwroot/js/nfc.js` and offers write, check and lock for a real `https://` link. Open it on the phone as `localhost` over USB (see `quickstart.md`), run checks P1 to P4 and record the results in `specs/047-nfc-tags/research.md` under R3, R4 and R5
- [ ] T010 Apply what T009 found to `src/DigiByte.UI/wwwroot/js/nfc.js`, `src/DigiByte.Pay.Web/tests/js/nfc.test.mjs` and `contracts/nfc-script.md`: a second "Write now" tap if P1 failed, always lifting the tag if P2 failed, the error list for P3, no locking if P4 failed (allowed by FR-008)

**Checkpoint**: the script writes, checks and locks a real tag.

## Phase 4: User Story 1 - Put a tap-to-pay tag on my counter (P1) - Release 2

**Goal**: a merchant writes their store's pay page link to a tag from the storefront designer.

**Independent test**: write a tag for a store, tap it with an Android phone and an iPhone, pay, and see the payment in that
store's dashboard.

### Tests

- [X] T011 [P] [US1] Write `tests/DigiByte.Pay.Web.Tests/StorefrontNfcTests.cs` for the DigiPay table in `contracts/ui.md`: no write or copy while the pay page is off; copy and steps when writing is not possible; the button carries exactly the sign's link; each state's text, including every row of "When something goes wrong"; test store warning; the lock dialog's confirm button carries the script's lock action and does not go through the server, while a dialog without it works as before; replace asks first; locking recommended with "Not now" and a confirmation, and absent when `canLock` is false; "ready" only from the `ready` state; the link is offered on `https` and `http://localhost`, and neither write nor copy on any other `http` address
- [X] T012 [P] [US1] Extend `tests/DigiByte.Pay.E2E/tests/storefront.spec.mjs`: with a fake reader injected, write and check a tag; without one, only the copy route shows; run the existing accessibility check on both

### Implementation

- [X] T013 [US1] Create `src/DigiByte.Pay.Web/Components/Shared/StorefrontNfc.razor` to pass T011, using `digiNfc.bind` for the buttons (research R2), `Ui/CopyButton`, `Ui/ConfirmDialog` and `Ui/LiveAnnouncer`; cancel and unbind on dispose and when the store changes. Extend `src/DigiByte.Pay.Web/Components/Shared/Ui/ConfirmDialog.razor` with an optional confirm button bound to the script, because its button goes through the server today
- [X] T014 [US1] Place it in `src/DigiByte.Pay.Web/Components/Shared/StorefrontPanel.razor`, passing the same `PayUrl` as the sign, `PayPageEnabled`, `StoreName` and `Network`; extend the "Turn off the pay page?" text to mention tags
- [X] T015 [US1] Style the card in `src/DigiByte.Pay.Web/wwwroot/css/digipay-dashboard.css` for phone and desktop, light and dark, and reduced motion, and keep it out of the printed sheet
- [X] T016 [P] [US1] Document tags beside "Storefront QR sign" in `src/DigiByte.Pay.Web/Components/Pages/Docs.razor`: which phones can write and which can tap, NTAG215 as the suggested type, writing with another app, placing beside the sign, locking and checking for swapped tags
- [X] T017 [P] [US1] Update `docs/ARCHITECTURE.md`, `docs/PROCESS_FLOWS.md`, `docs/ROADMAP.md`, `README.md` and `CHANGELOG.md` for storefront tags only, with supported phones and limits, and without calling it contactless card payment
- [ ] T018 [US1] Run the DigiPay groups in `quickstart.md`: `tests/DigiByte.Pay.Web.Tests`, `npm test` in `src/DigiByte.Pay.Web`, and the storefront journey in `tests/DigiByte.Pay.E2E`. Take before (from `main`) and after screenshots of the wallet's style gallery (`/test-animations`) and of DigiPay's checkout and dashboard Overview, in light and dark, as `specs/032-digipay-ui-refresh/contracts/ui-style-contract.md` requires for any change to `src/DigiByte.UI`, and put them in the pull request
- [ ] T019 [US1] **(phone)** Run "End to end" step 1 of `quickstart.md`, 10 taps per phone (SC-002), timing SC-001 and SC-003, and record the results in `specs/047-nfc-tags/quickstart.md`. Then run step 4 and the T047 checks on this release's screens before it ships

**Checkpoint**: Release 2 can ship.

## Phase 5: User Story 2 - Make a tag that pays me (P2) - Release 3

**Goal**: a wallet user writes a tip or receive tag from Receive.

**Independent test**: write a tag with and without an amount, tap each with a phone that has the wallet and one that does not,
and check the address and amount shown.

On branch `feature/nfc-personal-tags`, made from `main` after release 2.

- [ ] T020 [US2] **(phone)** Run checks P5 and P6 from `quickstart.md` with a tag-writing app and record them in `specs/047-nfc-tags/research.md` under R9. If details after `#` are lost on a platform, update `spec.md` to leave it out before continuing

### Tests

- [X] T021 [P] [US2] Extend `tests/DigiByte.Wallet.Tests/AddressLabelServiceTests.cs`: stored labels without a purpose still read; renaming keeps `nfc-tag`; clearing the name keeps it too and puts back the default name
- [X] T022 [P] [US2] Write `tests/DigiByte.Wallet.Tests/NfcTagServiceTests.cs`: a new tag gets its own labelled address and leaves Receive's address alone; the same address after a failure and after a reload; the draft ends after a checked write or a copied link; copies use no new address; a replacement starts only from an address with the purpose, amount and name empty; the 20-address limit passes through; a single-address wallet gets no draft before agreeing; an unreadable or wrong-network draft is dropped; deleting the wallet deletes the draft; a name the address already has is kept and only the purpose is added
- [X] T023 [P] [US2] Write `tests/DigiByte.Wallet.Tests/NfcTagLinkTests.cs` for links and sizes: reads back through `PaymentLink.TryRead` on its network and is refused on another; no `message`, price lock or `return`; refused without `https`, except on `http://localhost`; amount "More than 0, below 21,000,000,000, at most 8 decimals"; name "At most 60 characters as the person sees them (an emoji is one) and at most 256 UTF-16 units, the payment link reader's limit, after trimming; control characters removed"; a name of combined emoji reads back at 256 UTF-16 units and is refused above it; sizes of about 98, 165 and 830 bytes choose NTAG213, NTAG215 and NTAG216, and a larger link reports that none fits

### Implementation

- [X] T024 [US2] Add the optional `Purpose` to `AddressLabel` in `src/DigiByte.Wallet/Services/AddressLabelService.cs`, kept by `SetLabelAsync`, to pass T021
- [X] T025 [P] [US2] Create `src/DigiByte.Wallet/Services/NfcTagSize.cs`: bytes a link needs and the smallest of NTAG213 (144), NTAG215 (504) and NTAG216 (888) that fits, or none; advice only, never blocks
- [X] T026 [US2] Create `src/DigiByte.Wallet/Services/NfcTagService.cs` and `src/DigiByte.Wallet/Models/NfcTagDraft.cs` (key `nfc-tag-draft:{walletId}`, fields and rules from `data-model.md`) using `IRequestAddressSource`, `AddressLabelService` and `PaymentLink.Create`, to pass T022 and T023
- [X] T027 [US2] Remove the draft with the wallet in `DeleteWalletAsync` in `src/DigiByte.Wallet/Services/WalletService.cs`
- [X] T028 [US2] In `src/DigiByte.Web`, load `_content/DigiByte.UI/js/nfc.js` in `wwwroot/index.html`, register `NfcTagService` in `Program.cs`, and delete the unused `Services/NfcService.cs`, its registration and `wwwroot/js/nfc.js`
- [X] T029 [US2] Add all wallet wording from `contracts/ui.md` for this story, including "When something goes wrong" and the restore note, to `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json`
- [X] T030 [US2] Create `src/DigiByte.Web/Components/Wallet/NfcTagSheet.razor` with the steps in `contracts/ui.md`: the address is ready before **Write** appears (research R2); own-currency amounts through `RequestAmounts.ToDgb` with the DGB amount shown; single-address warning; copy route; copies; plain **Lock tag** link with the permanent warning, whose confirm button uses `digiNfc.bind`; cancel on close
- [X] T031 [US2] Open it from `src/DigiByte.Web/Pages/Receive.razor` with **Write NFC tag**, and offer **Write tag again** in "Your addresses" for addresses with the tag purpose; extend the too-many-unused message to point there. For a single-address wallet, which has no such list, the sheet says that **Write NFC tag** reuses its address
- [X] T032 [US2] In `src/DigiByte.Web/Pages/Pay.razor`, add the help sentence and **Copy payment link** to the read-only view, copying `PaymentLink.Create` output, whose round trip T023 covers; the wording is checked by hand in P6
- [X] T033 [P] [US2] Update `docs/ARCHITECTURE.md`, `docs/PROCESS_FLOWS.md`, `docs/ROADMAP.md`, `README.md` and `CHANGELOG.md` for personal tags, with supported phones, limits, the shared-address privacy note and what a restore does not bring back
- [X] T034 [US2] Run the wallet groups in `quickstart.md` (`tests/DigiByte.Wallet.Tests`, `npm test` in `src/DigiByte.Web`), then publish `src/DigiByte.Web` and run `tools/verify-sw-manifest.py` so installed apps can update with the new script. If this release changes `src/DigiByte.UI`, take the screenshots listed in T018 before and after the change
- [ ] T035 [US2] **(phone)** Run "End to end" step 2 of `quickstart.md`, including the restore, with 10 taps per phone (SC-002), and record the results there. Then run step 4 and the T047 checks on this release's screens before it ships

**Checkpoint**: Release 3 can ship.

## Phase 6: User Story 3 - Tap a tag from the wallet (P3) - Release 4

**Goal**: the wallet's scanner accepts a tapped tag, and official store links from a tag or QR code.

**Independent test**: open the scanner on a supported phone and tap a personal tag, a storefront tag, an unrelated web link and
an empty tag.

On branch `feature/nfc-scanner`, made from `main` after release 3.

### Tests

- [X] T036 [P] [US3] Write `tests/DigiByte.Wallet.Tests/DigiPayStoreLinkTests.cs`: accepts the official link; refuses a look-alike host, another port, `http`, a user name in the address, a query, a fragment, an extra path, and ids that are empty, over 64 characters or outside letters, digits, `_` and `-`
- [X] T037 [P] [US3] Extend `tests/DigiByte.Wallet.Tests/ScanHandOffTests.cs`: a store link is recognised only when the page allows it; a recovery phrase or private key from a tag is never handed on from the menu or Send; unknown tag text is not kept; a payment for another network is refused from every route, for the menu and Send, and other pages behave as before (use mainnet against a test network, or `dgbt1`/`dgbrt1` addresses: older-style testnet and regtest addresses are identical, so both are accepted on either); personal tag content decides exactly as the same QR code

### Implementation

- [X] T038 [US3] Create `src/DigiByte.Web/Services/DigiPayStoreLink.cs`, comparing with the `MerchantDashboardUrl` setting (research R10), to pass T036
- [X] T039 [US3] Extend `src/DigiByte.Web/Services/ScanHandOff.cs` with the store link outcome, the tag source and a wrong-network outcome that takes the wallet's current network, to pass T037; leave `ScanRouter.cs` unchanged
- [X] T040 [US3] Add this story's wording, including the scanner's own `unknown` message, to `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json`
- [X] T041 [US3] In `src/DigiByte.Web/Components/Shared/QrScannerModal.razor`, add an off-by-default parameter for tags, store links and the network check, the tag view (**Tap a tag**, shown only when `canUse`; the camera stops first) and the "Open {host}?" view (new tab, no access back); stop reading on accept, close, hide and dispose
- [X] T042 [US3] Turn the parameter on in `src/DigiByte.Web/Layout/NavMenu.razor` and `src/DigiByte.Web/Pages/Send.razor` only
- [X] T043 [P] [US3] Update `docs/ARCHITECTURE.md`, `docs/PROCESS_FLOWS.md`, `docs/ROADMAP.md`, `README.md` and `CHANGELOG.md` for the scanner, including that scanned codes for another network are now refused and official store links are recognised, and flag the new store link rule as security-relevant in the pull request description
- [X] T044 [US3] Run the wallet groups in `quickstart.md`, checking that the camera, paste, picture and screen routes behave as before, except that in the menu's scanner and Send a payment for another network is now refused and an official store link is recognised. If this release changes `src/DigiByte.UI`, take the screenshots listed in T018 before and after the change
- [ ] T045 [US3] **(phone)** Run "End to end" step 3 of `quickstart.md` and record the results there. Then run step 4 and the T047 checks on this release's screens before it ships

**Checkpoint**: Release 4 can ship.

## Phase 7: Polish and cross-cutting checks

- [ ] T046 [P] **(phone)** Run "End to end" step 4 of `quickstart.md` on an iPhone, Samsung Internet, Firefox for Android and a desktop: no action that cannot work (SC-006)
- [ ] T047 [P] Check the new screens with keyboard and screen reader, light, dark, reduced motion and Spanish, against `contracts/ui.md`
- [ ] T048 Compare every NFC statement in `README.md`, `docs/` and the DigiPay docs page with the released behaviour (SC-007), and set the status in `specs/047-nfc-tags/spec.md`

Progress on 2026-12-27, with all four releases live:

- T047: the wallet's scanner and tag sheet pass with the keyboard, in light and dark, with reduced motion, in English and Spanish, at 320 px, with a simulated reader. DigiPay's card passes by keyboard at 320 px, in light and dark. Left: a real screen reader.
- T048: compared again with the live version, and the spec's status is set. Left: SC-007 holds for real tags only once the phone checks pass.
- T018: the tests ran for the release. The screenshots were not taken: the release added a script to `src/DigiByte.UI` and no styles or components, so the gallery, checkout and Overview pages have nothing to compare.
- Releases 2, 3 and 4 shipped before their phone checks (T019, T035, T045), so those now run on the live sites.

T019, T035 and T045 run these checks for each release's own screens. T046 and T047 repeat them once for everything together.

## Dependencies

```text
Setup ─▶ US4 (release 1) ─▶ Shared script ─▶ US1 (release 2) ─▶ US2 (release 3) ─▶ US3 (release 4) ─▶ Polish
```

- US4 needs nothing else.
- US1, US2 and US3 need the shared script. US2 and US3 don't need US1's screens, but FR-028 fixes the release order.
- US3 needs T028 in release 3, which loads the script in the wallet.
- T020 can be done at any time, even today, and only holds up US2.
- Within a story: tests, then services, then screens, then docs and checks.

## Work that can run at the same time

- **US4**: T002, T003 and T004.
- **Shared script**: none; one script and its tests.
- **US1**: T011 with T012, then T016 with T017 once the wording is settled.
- **US2**: T021, T022 and T023; then T025 beside T024.
- **US3**: T036 with T037.
- **Checks**: the test groups in T018, T034 and T044 don't depend on each other after one build.

## Implementation strategy

**Start with release 1**: it is small, fixes a claim that is wrong today and carries no risk.

**First useful version**: release 2, storefront tags. It works for shoppers on both platforms and proves the shared script.

**Then** releases 3 and 4, each tested and shipped alone. Stop after any release and what has shipped stays complete.
