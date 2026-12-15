---
description: "Tasks for 043: help for minting without enough DGB"
---

# Tasks: Help for Minting Without Enough DGB

**Input**: Design documents from `/specs/043-mint-short-dgb-help/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: included. The constitution (Principle III) and [research R7](research.md#r7-tests-constitution-iii) call for tests of the new view-model figures and address parsers. Write each story's tests first and see them fail. There is no bUnit for the web app: razor changes are checked with the [quickstart](quickstart.md).

**Organization**: by user story, so each can be built and checked on its own.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: US1–US4 from spec.md
- Paths are from the repository root.

---

## Phase 1: Setup

**Purpose**: start from spec 042's code, which this builds on.

- [X] T001 Make sure PR DennisPitallano/digibyte-wallet#190 (`feat/mint-lock-preview`) is merged, then rebase `feat/mint-short-dgb-help` on `main`. If it is not merged yet, ask the owner whether to rebase onto `feat/mint-lock-preview` instead. Confirm `MintInsteadCents`, `ShortfallUsdCents`, `OffersChangeAmount`, `AmountIsPreviewOnly` exist in `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs` and `DigiDollarMintRoutes` exists in `src/DigiByte.Web/Services/DigiDollarMintRoutes.cs`.
- [X] T002 Build and run the baseline: `dotnet build src/DigiByte.Web` then `dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName~DigiDollarMint|FullyQualifiedName~Receive"` (in the background; it can take several minutes). Record which tests fail before any change.

---

## Phase 2: Foundational

**Purpose**: the strings every story uses, added once so later tasks don't edit the same lines of the locale files.

- [X] T003 Add to `src/DigiByte.Web/wwwroot/locales/en.json` (keep CRLF line endings), next to the related keys: `dd.mint.lock.haveShare` "You have {0}%", `dd.mint.lock.haveUnderOne` "You have under 1%", `dd.mint.lock.haveShareAria` "you have {0}% of the DGB it needs", `dd.mint.lock.haveUnderOneAria` "you have under 1% of the DGB it needs", `dd.mint.err.longestLock` "You'd need {0} at 10 years, {1} more than you have.", `dd.mint.lock.nextReason` "Needs more DGB for this lock", `receive.fromMint` "This is what your DigiDollar mint still needs, with a little extra in case the price moves.", `receive.backToMint` "Back to mint".
- [X] T004 [P] Add the same eight keys in Spanish to `src/DigiByte.Web/wwwroot/locales/es.json` (CRLF), using the terms the Mint screen already uses in Spanish (e.g. "Tienes {0}%"; for "Back to mint" use the Spanish word the Mint screen already uses for minting).

**Checkpoint**: baseline known, strings present in both languages.

---

## Phase 3: User Story 1 - See how close the DGB is on every lock tile (Priority: P1) 🎯 MVP

**Goal**: an uncovered tile says "You have N%" in place of "More DGB".

**Independent Test**: with DGB about half of what the 10-year lock needs for $1,000, every uncovered tile shows its share, shares fall as the ratio rises, covered tiles keep "Covered" (quickstart check 1).

### Tests for User Story 1

- [X] T005 [US1] Create `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintShortHelpTests.cs` with tests for the static `DigiDollarMintViewModel.CoverShare(long availableSats, long needSats)`: available 0 → `Zero`; available > 0 but share under 1% → `UnderOne`; share = ⌊available × 100 / need⌋ (e.g. 40.9% → 40); available ≥ need → `Percent(99)` (only called for uncovered tiles); need ≤ 0 → null.
- [X] T006 [US1] In the same file, tests for the instance `CoverShare(LockTier)` built from quotes like `MintPricingTests` does: null for a covered tier (same test as `EstimateShort`), null when `AvailableSats` is unknown, null for the trial; the picked tier uses its own quote's `CollateralSats + FeeSats`; other tiers use `EstimateCollateralSats(tier)` plus the last quote's fee. See them fail.

### Implementation for User Story 1

- [X] T007 [US1] Add `CoverShare` (a small record or struct with `Kind` = `Zero`/`UnderOne`/`Percent` and `Percent` 1–99) and the static and instance `CoverShare` methods to `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs`, per [research R1](research.md#r1-the-share-on-each-tile) and [data-model.md](data-model.md#cover-share-per-lock-tile). T005–T006 pass.
- [X] T008 [US1] After T007, add `CoverShare? CoverShare(LockTier tier)` to `src/DigiByte.Web/Services/IDdMintDisplay.cs` and return `null` from `src/DigiByte.Web/Services/DemoMintDisplay.cs` (the demo has no balance, spec 040 FR-008).
- [X] T009 [US1] In `src/DigiByte.Web/Components/DigiDollar/DdTierPicker.razor`, when a tile is short and `Vm.CoverShare(tier)` is not null, write `dd.mint.lock.haveShare` / `haveUnderOne` (0 for `Zero`) in the `.dd-term-fit.is-short` span in place of `dd.mint.amount.needsMoreShort`; keep "More DGB" when the share is null. In `Label(...)`, use `haveShareAria` / `haveUnderOneAria` in place of `dd.mint.amount.needsMore` when a share is known. Ratio meter and DGB figure unchanged ([contract](contracts/ui-mint-short-help.md#lock-tiles-ddtierpicker)).
- [X] T010 [US1] Check at 360 px that "You have under 1%" fits the tile in English and Spanish without overflow; if it doesn't, adjust `.dd-term-fit` wrapping in `src/DigiByte.Web/wwwroot/css/app.css` (no font-size below today's).
  - Checked 2026-12-16: both languages wrap to two lines inside the 90 px tile, no overflow; no CSS change needed.

**Checkpoint**: quickstart check 1 passes; guide demo tiles unchanged.

---

## Phase 4: User Story 2 - Receive DGB with the missing amount filled in (Priority: P1)

**Goal**: "Receive DGB" opens Receive with the picked lock's shortfall + 2% filled in, a "from mint" line, and "Back to mint".

**Independent Test**: make a mint short, tap "Receive DGB", scan the QR code; tap "Back to mint" and land on the Lock step with the same amount and lock (quickstart checks 2–3).

### Tests for User Story 2

- [X] T011 [US2] In `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintShortHelpTests.cs`, tests for `ReceiveShortfallSats`: `ShortfallSats` × 1.02 rounded up to whole DGB (a multiple of 100,000,000 sats); null when the quote covers, has `ShortfallSats` ≤ 0, or there is no quote; the trial gets it too; it uses the quote's (picked) lock even when no lock is covered.
- [X] T012 [US2] In the same file, tests for `DigiDollarMintRoutes.ReceiveFor(long dgbSats, long cents, int tier, bool trial)` (→ `/receive?amount=<whole DGB>&mint=<dollars>&tier=<n>` or `/receive?amount=<DGB>&trial=1`, invariant culture), `LockStep(long cents, int tier)` (→ `/digidollar/mint?step=lock&amount=<dollars>&tier=<n>`) and `LockStepFromQuery(string? amount, string? tier)`: accepts "$100–$100,000 with ≤ 2 decimals; tier 1–9", rejects tier 0, 10, text, and amounts `AmountFromQuery` rejects. `ReceiveFor` with a shortfall above 21,000,000,000 DGB gives plain `/receive`.
- [X] T013 [P] [US2] Create `tests/DigiByte.Wallet.Tests/ReceiveAmountQueryTests.cs` for `ReceiveRoutes.FromQuery(amount, mint, tier, trial)`: `amount` accepted only as "invariant digits with optional `.`, ≤ 8 decimals, > 0, ≤ 21,000,000,000, ≤ 24 characters" (reject 0, -1, 1.123456789, 21000000001, "abc", "1,5", 25+ characters); mint context valid only for `mint` + `tier` per T012 or `trial=1`; an invalid amount with a valid context still gives the context; a valid amount with no or invalid context gives the amount and no context. See T011–T013 fail.

### Implementation for User Story 2

- [X] T014 [P] [US2] Add `ReceiveShortfallSats` to `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs` per [research R2](research.md#r2-receive-taking-an-amount). T011 passes.
- [X] T015 [P] [US2] Add `ReceiveFor`, `LockStep` and `LockStepFromQuery` to `src/DigiByte.Web/Services/DigiDollarMintRoutes.cs` (reuse `AmountFromQuery`; `ReceiveFor` falls back to `/receive` above 21,000,000,000 DGB). T012 passes.
- [X] T016 [US2] After T015, create `src/DigiByte.Web/Services/ReceiveRoutes.cs` with `FromQuery` returning the amount (decimal DGB or null) and the mint context (cents + tier, or trial, or none); expose the Mint target built by `DigiDollarMintRoutes.LockStep` or `/digidollar/mint?trial=1&step=amount`. Never return a URL taken from the query. T013 passes.
- [X] T017 [US2] In `src/DigiByte.Web/Pages/DigiDollarMint.razor` `NoticeView()`, change the `GetMoreDgb` link's `href` from `/receive` to `DigiDollarMintRoutes.ReceiveFor(...)` when `Vm.ReceiveShortfallSats` is known, else `/receive`.
- [X] T018 [US2] In `src/DigiByte.Web/Pages/Receive.razor`, add `[SupplyParameterFromQuery]` for `amount`, `mint`, `tier`, `trial`; in `OnInitializedAsync`, after the address loads, parse with `ReceiveRoutes.FromQuery`. A valid amount opens the request panel and sets it as `PickRequestAmount` does (text in the current culture, QR regenerated); show `receive.fromMint` under the amount only when the mint context is also valid and the amount is still the one from the address. A valid context shows a `receive.backToMint` link (secondary button) to the built target; an amount without valid context only fills in the panel (FR-007). No query: the page as today ([contract](contracts/receive-from-mint.md)). Check that a locked wallet returns from `UnlockGate` with the query intact, and that a watch-only wallet shows the amount (spec Edge Cases).
- [X] T019 [US2] In `src/DigiByte.Web/Pages/DigiDollarMint.razor`, read `amount` + `tier` on `step=lock` via `LockStepFromQuery` (real mint, wallet unlocked, as `GuideAmountToFill` does): set amount and tier on the view model, quote afresh even if a quote is held, then replace the address with `/digidollar/mint?step=lock`. Invalid values: ignore and fall back as today.

**Checkpoint**: quickstart checks 2–3 pass, including after a reload of Receive and from the trial.

---

## Phase 5: User Story 3 - Keep the Lock step's Next button in view on a phone (Priority: P2)

**Goal**: under 1024 px the Lock step's Next is pinned above the menu, with a reason when disabled.

**Independent Test**: at 360 px pick a covered tile at the top and tap Next without scrolling; at 1280 px it sits in place (quickstart check 5).

- [X] T020 [P] [US3] Add an optional `Class` parameter to `src/DigiByte.Web/Components/Multisig/StickyAction.razor`, appended to the `sticky-action` div's classes; existing callers unchanged.
- [X] T021 [P] [US3] In `src/DigiByte.Web/wwwroot/css/app.css`, next to `.sticky-action`, add `@media (min-width: 1024px) { .sticky-action-phone { position: static; margin: 0; padding: 0; background: none; backdrop-filter: none; -webkit-backdrop-filter: none; } }`.
- [X] T022 [US3] In `src/DigiByte.Web/Pages/DigiDollarMint.razor`, replace the Lock step's Next button with `<StickyAction Class="sticky-action-phone" Label="@L.T("dd.mint.next")" Disabled="..." OnAction="() => Go(MintStep.Review)" DisabledReason="..."/>`, same disabled rule as today; `DisabledReason` = `dd.mint.lock.nextReason` only while `Vm.Quote is { FundsCover: false }` and not quoting. Make sure it is the last element of the step so nothing sits under it. Amount and Review buttons unchanged.
- [X] T023 [US3] Check in the browser at 360 px and 768 px (bottom menu, with and without the DigiDollar name tab) and at 1280 px (rail): pinned above the menu, nothing hidden at the end of the page, in place on wide screens; light and dark themes.

**Checkpoint**: quickstart check 5 passes. Real-phone check (T029) still to do.

---

## Phase 6: User Story 4 - Know how far the longest lock is when nothing is covered (Priority: P2)

**Goal**: with no lock covered, the notice says what the 10-year lock needs and how much more that is.

**Independent Test**: $10,000 with a wallet that covers no lock: the Amount and Lock notices show the line, it hides with 10 years picked, figures match the 10-year tile + fee (quickstart check 4).

- [X] T024 [US4] In `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintShortHelpTests.cs`, tests: `LongestLockNeedSats` = `EstimateCollateralSats(tier 9)` + last quote's fee; `ShowsLongestLock` true only when no tile reads "Covered" (`NoTileCovered`: every tier short by `EstimateShort`, the picked tier by its quote's `FundsCover`), `Tier != 9` and the need is known; false when any tile is covered — including DGB within 2% of the 10-year need, where `AmountIsPreviewOnly` is still true — for the trial, and with no quote. See them fail.
- [X] T025 [US4] Add `NoTileCovered`, `LongestLockNeedSats` and `ShowsLongestLock` to `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs` per [research R4](research.md#r4-the-10-year-line) (reuse `LongestLock`; do not use `AmountIsPreviewOnly`, which keeps the 2% margin). T024 passes.
- [X] T026 [US4] In `src/DigiByte.Web/Pages/DigiDollarMint.razor` `NoticeView()`, after the `dd.mint.err.shortUsd` line and before the buttons, when `Vm.ShowsLongestLock`: a `text-xs` line with `dd.mint.err.longestLock`, figures by `DigiDollarMintViewModel.CompactDgb` + " DGB" (need, and need − available floored at 0), with the exact `Vm.Dgb(...)` figures in a `sr-only` span and the compact text `aria-hidden`. Both steps; no new button.

**Checkpoint**: quickstart check 4 passes.

---

## Phase 7: Polish & Cross-Cutting Concerns

- [X] T027 [P] Update `dd.guide.q.short.body` in `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json` (CRLF) to say that uncovered lock periods show how much of their DGB you have, and that Receive DGB fills in the missing amount (FR-016). Guide demo unchanged.
- [X] T028 [P] Update the mint-flow text in `docs/PROCESS_FLOWS.md` and add an `Unreleased` entry to `CHANGELOG.md` (shares on tiles, Receive filled in with Back to mint, pinned Next on phones, 10-year line).
- [ ] T029 Real-phone check (FR-010): iOS Safari and Android Chrome, each in the browser and as the installed app, per [quickstart](quickstart.md) check 6; fill in its results table. Needs the owner's phones: ask, don't skip.
- [X] T030 Run the whole `dotnet test tests/DigiByte.Wallet.Tests` (in the background) and the quickstart checks 1–8; compare failures with the T002 baseline.
  - 2026-12-16: 5,450 passed; the only failures are the 7 `LiveExplorerBenchmarks` (live explorer, fail locally). Browser: an empty mainnet wallet at 360/768/1280 px, dark and light; Receive filled in (shortfall + 2%), Back to mint, the mint address through unlock. A wallet that covers some locks was checked by unit tests only.
- [ ] T031 Commit by story with Conventional Commits (e.g. `feat(digidollar): show how close the DGB is on each lock tile (spec 043)`); do not push without the owner's go-ahead.

---

## Dependencies & Execution Order

- **Setup (T001–T002)** → **Foundational (T003–T004)** → stories.
- **US1 (T005–T010)**, **US2 (T011–T019)**, **US3 (T020–T023)** and **US4 (T024–T026)** don't depend on each other. US2, US3 and US4 all touch `DigiDollarMint.razor` (T017/T019, T022, T026) and US1, US2, US4 touch `DigiDollarMintViewModel.cs` and `MintShortHelpTests.cs`, and US1 (T010) and US3 (T021) may both edit `src/DigiByte.Web/wwwroot/css/app.css`: do those tasks one at a time.
- Within a story: tests → view model / routes → razor.
- **Polish**: T027–T028 any time after Phase 2; T029 after US3; T030–T031 last.

## Parallel Examples

- Phase 2: T003 and T004.
- US1: none inside the story (T008 needs T007's `CoverShare` type; T005–T006 share one test file).
- US2: T013 (its own test file) alongside T011–T012, which share `MintShortHelpTests.cs` and go one after the other; then T014 alongside T015. T016 waits for T015 (`LockStep`).
- US3: T020 and T021 together, then T022.
- Across stories: US3 (StickyAction, CSS) can run while US1 or US4 works in the view model.

## Implementation Strategy

1. **MVP**: Setup, Foundational, US1 → the tiles say how close the DGB is. Check and commit.
2. **US2**: Receive filled in, with Back to mint. Check and commit.
3. **US4** then **US3**: the 10-year line, then the pinned button and its real-phone check.
4. **Polish**: guide text, docs, changelog, full test run.
