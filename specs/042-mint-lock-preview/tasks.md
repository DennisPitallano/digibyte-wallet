---
description: "Tasks for 042: preview lock periods without enough DGB"
---

# Tasks: Preview Lock Periods Without Enough DGB

**Input**: Design documents from `/specs/042-mint-lock-preview/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: included. The constitution (Principle III) and [research R8](research.md#r8-tests-constitution-iii) call for tests of the mint view model and the demo logic. Write each story's tests first and see them fail.

**Organization**: by user story, so each can be built and checked on its own.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: US1–US4 from spec.md
- Paths are from the repository root.

---

## Phase 1: Setup

**Purpose**: start from a known state. Part of the change is already drafted in the working tree.

- [X] T001 Check the drafts already in the working tree against [research R1](research.md#r1-what-lets-the-amount-step-go-on): `AmountCanContinue` in `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs` reads `AmountInRange && !Quoting && Quote is { } q && (!Trial || q.FundsCover)`; the `NextFromAmount` summary in `src/DigiByte.Web/Pages/DigiDollarMint.razor`; the test `ShortForEveryLock_CanPreviewTheLocks_ButNoneIsCovered` in `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintPricingTests.cs`; acceptance scenario 1 of US8 in `specs/016-digidollar-mint-redeem-service/spec.md`. Keep them; fix anything that differs. Before the first commit, move the work off `main` onto a feature branch (constitution "Branching"; name agreed with the owner, e.g. `feat/mint-lock-preview`).
- [X] T002 Build and run the baseline: `dotnet build src/DigiByte.Web` then `dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName~DigiDollarMint|FullyQualifiedName~DigiDollarGuide"` (run in the background; it can take several minutes). Record which tests fail before any further change.

---

## Phase 2: Foundational

**Purpose**: none of the stories shares a blocking prerequisite beyond Phase 1. The two strings used by more than one story are added here so later tasks don't edit the same lines at once.

- [X] T003 Add `dd.mint.amount.seeLocks` ("See lock periods") and `dd.mint.err.longerLockHere` ("You need {0} more to lock for {1}. Locking for {2} or longer needs less DGB, and yours covers it.") to `src/DigiByte.Web/wwwroot/locales/en.json`, next to `dd.mint.next` and `dd.mint.err.longerLock`.
- [X] T004 [P] Add the same two keys in Spanish to `src/DigiByte.Web/wwwroot/locales/es.json` ("Ver periodos de bloqueo"; the longerLock Spanish text without its last sentence "Eliges el bloqueo en el siguiente paso.").

**Checkpoint**: baseline known, shared strings present.

---

## Phase 3: User Story 1 - See what each lock period takes before having the DGB (Priority: P1) 🎯 MVP

**Goal**: with too little DGB for any lock period, the Amount step's button reads "See lock periods" and opens the Lock step. Every tile says "More DGB", the picked lock shows its shortfall, and Review stays closed.

**Independent Test**: [quickstart](quickstart.md) rows 1–3, 6, 7.

### Tests for User Story 1

- [X] T005 [P] [US1] In `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintPricingTests.cs`, add `ShortForEveryLock_IsPreviewOnly`. With `WalletWith(0.30m)`, `AmountIsPreviewOnly` is true and `AmountCanContinue` is true. With `WalletWith(0.99m)` (a longer lock covered), `AmountIsPreviewOnly` is false. With `WalletWith(1.5m)`, it is false. Add `HeldDgbShort_CanStillPreview`: with enough DGB held by a pending mint or redeem to cover the shortfall (use the existing test environment's held-coin setup, as for the `dd.mint.err.heldDgb` notice), `AmountCanContinue` is true and the notice is `dd.mint.err.heldDgb`; assert `AmountIsPreviewOnly` equals `CoveringTier() is null` for that quote (spec edge case "DGB is short only because some is held"). Add `ThePickedLocksFigures_AreTheQuotes` (SC-002): for tiers 1, 5 and 9 with `WalletWith(0.30m)`, after `SetTier(n)` and `QuoteAsync()`, the notice's shortfall argument equals `Dgb(Quote.ShortfallSats)`, and `EstimateCollateralSats(tier n)` from the previous quote is within 1% of the new `Quote.CollateralSats`.
- [X] T006 [P] [US1] In `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintPricingTests.cs`, add `ATrialShort_CannotGoOn_AndIsNotPreviewOnly`: a trial view model (`Start(trial: true)`) quoted short has `AmountCanContinue` false and `AmountIsPreviewOnly` false (FR-009).
- [X] T007 [P] [US1] In `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintPricingTests.cs`, add `NoQuote_CannotGoOn`: before a quote, while `Quoting`, and when the quote failed (`ReadsDown = MintUnavailable.OracleWaiting`), `AmountCanContinue` is false (edge case "no price quote").
- [X] T008 [P] [US1] In `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintViewModelTests.cs`, add `ConfirmWhileShort_SendsNothing`: with a short quote (picked lock not covered), `ConfirmAsync` returns false or the service reports the shortfall, and no attempt is recorded (SC-003). Use the existing test environment in that file.

### Implementation for User Story 1

- [X] T009 [US1] In `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs`, add `public bool AmountIsPreviewOnly => !Trial && Quote is { FundsCover: false } && CoveringTier() is null;` next to `AmountCanContinue`, with a one-line summary per [data-model.md](data-model.md). T005–T007 now pass.
- [X] T010 [US1] In `src/DigiByte.Web/Pages/DigiDollarMint.razor`, Amount step's button (`@onclick="NextFromAmount"`): show `L.T(Vm.AmountIsPreviewOnly ? "dd.mint.amount.seeLocks" : "dd.mint.next")`, still `disabled="@(!AmountOk)"` (FR-001a, [contract](contracts/ui-mint-preview.md)).
- [X] T011 [US1] Check that `ConfirmAsync` in `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs` refuses a quote with `FundsCover == false` before calling `_mint.MintAsync`. If T008 shows it doesn't, add `if (!quote.FundsCover) return false;` after the expiry check. Review's slide and the Lock step's button already check `FundsCover`, so leave them as they are.

**Checkpoint**: US1 works alone: a short wallet can open the Lock step and compare tiles, and can't mint.

---

## Phase 4: User Story 2 - Continue to mint once a lock period is covered (Priority: P2)

**Goal**: covered amounts work as before, and the Lock step's notice reads correctly there (FR-006, FR-007).

**Independent Test**: [quickstart](quickstart.md) rows 4–5.

### Tests for User Story 2

- [X] T012 [P] [US2] In `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintPricingTests.cs`, add `ShortForEveryLock_TheLockIsLeftAlone`. With `WalletWith(0.30m)`, after `PickCoveringTierIfShort()` and `QuoteAsync()` the tier is still 1 (FR-006: never changed by itself when none is covered). The existing tests `ShortForThirtyDays_ButCoveredLonger_CanGoOn_AndStartsOnTheCoveringLock` and `ALockThePersonPicked_IsNeverChangedForThem` must still pass unchanged.

### Implementation for User Story 2
 Also add `PickingTheSameLockAgain_QuotesAgain`: on the Lock step with tier 2 picked and quoted, calling the page's pick path for tier 2 (`SetTier(2)` then `QuoteAsync()`) asks the service for a new quote, so new DGB or a new price shows (spec edge case). If `SetTierCore` returns early for the same tier, `QuoteAsync()` still runs, which the test confirms.
- [X] T013 [US2] In `src/DigiByte.Web/Pages/DigiDollarMint.razor`, `NoticeView()`: when `n.Action == DdNextAction.UseLongerLock` and `step == MintStep.Lock`, render `dd.mint.err.longerLockHere` with the same three arguments instead of `n.Key` (FR-007, [research R4](research.md#r4-shortfall-wording-on-the-lock-step-fr-007)). The Amount step keeps `dd.mint.err.longerLock`.

**Checkpoint**: US1 and US2 together: the whole Mint-screen change.

---

## Phase 5: User Story 3 - The DigiDollar guide says the same (Priority: P2)

**Goal**: the guide's and Help's texts match the Mint screen (FR-010).

**Independent Test**: [quickstart](quickstart.md) rows 8–9, in English and Spanish.

### Implementation for User Story 3

- [X] T014 [P] [US3] In `src/DigiByte.Web/wwwroot/locales/en.json`, reword `dd.guide.q.short.body`, `dd.guide.mint.amount.caption`, `dd.guide.mint.lock.caption` and `help.digidollar.2.a` as in [contracts/ui-mint-preview.md](contracts/ui-mint-preview.md). The Amount caption also says the amount can be changed here (for US4). No text may still say Review shows the figures when DGB is short. In `help.digidollar.2.a`, keep the numbered Markdown list and add the See lock periods line to step 3.
- [X] T015 [P] [US3] In `src/DigiByte.Web/wwwroot/locales/es.json`, give the same four keys Spanish text saying the same facts, in the file's existing style ("acuñar", "bloqueo", "100 $").
- [X] T016 [US3] Check that no other guide or Help text says a short mint's figures are seen on Review: search `en.json` and `es.json` for `Review`/`Revisar` and `enough DGB`/`suficientes DGB` near `dd.guide.` and `help.digidollar.` keys, and fix any found.

**Checkpoint**: guide and Help match the Mint screen.

---

## Phase 6: User Story 4 - Try your own amount in the mint demonstration (Priority: P3)

**Goal**: the guide's mint demonstration takes a typed amount or preset; every later step follows it; "Mint for real" carries it (FR-011–FR-013).

**Independent Test**: [quickstart](quickstart.md) rows 10–16.

### Tests for User Story 4

- [X] T017 [P] [US4] Create `tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideDemoAmountTests.cs`:
  - `AtAmount_KeepsTheTier_AndRecomputes`: `new DemoMintDisplay(DigiDollarGuideMath.Mint(10_000, 4, 150, SamplePriceMicroUsd), culture).AtAmount(250_000)` has `Example.AmountCents == 250_000`, `Example.Tier == 4`, and `WalletSats` equal to `DigiDollarGuideMath.Mint(250_000, 4, 150, SamplePriceMicroUsd).WalletSats`.
  - `AtTier_KeepsAnEnteredAmount`.
  - `EstimateShort_IsAlwaysFalse` (no "More DGB" in the demo, FR-012).
- [X] T018 [P] [US4] In `tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideDemoAmountTests.cs`, test `DemoPlayer.CanLeave` with a fake delay, following the existing player tests in `tests/DigiByte.Wallet.Tests/DigiDollarGuide/`. While `CanLeave` returns false:
  - `Next()` does nothing.
  - `JumpTo("review")` does nothing.
  - The step timer ending doesn't advance; the player stays on `amount`, paused.
  - `Back()` and `Replay()` still work.

  Once it returns true, `Next()` advances.
- [X] T019 [P] [US4] Create `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintAmountQueryTests.cs` for `DigiDollarMintRoutes.AmountFromQuery(string?)`:
  - Returns cents for `"100"`, `"2500"`, `"2500.5"` and `"100000"`.
  - Returns null for null, `""`, `"99.99"`, `"100000.01"`, `"abc"`, `"-5"`, `"1e3"`, `"2,500"` and `"2500.555"`.
  - Parses with invariant culture.

### Implementation for User Story 4

- [X] T020 [P] [US4] In `src/DigiByte.Web/Services/DemoMintDisplay.cs`, add `public DemoMintDisplay AtAmount(long amountCents) => new(DigiDollarGuideMath.Mint(amountCents, _example.Tier, _example.Health, _example.PriceMicroUsd), Culture);`. Don't change the constructor: `GuideIsolationTests.DemoMintDisplay_TakesOnlyASampleAndACulture` must still pass.
- [X] T021 [P] [US4] In `src/DigiByte.Web/Services/DigiDollarGuideDemo.cs`, add `public Func<bool>? CanLeave { get; set; }` to the player, meaning "the current step may be left forwards". Use it in three places:
  - `Next()` and forward `JumpTo` do nothing while `CanLeave?.Invoke() == false`.
  - In `RunAsync`, when the step's time ends and it returns false: stop on the step, set `State = DemoState.Paused`, and raise `Changed`.
  - `Back`, `Replay` and backward jumps are unaffected.
- [X] T022 [P] [US4] Create `src/DigiByte.Web/Services/DigiDollarMintRoutes.cs` with `public static long? AmountFromQuery(string? value)`, following the T019 rules:
  - `decimal.TryParse` with `NumberStyles.AllowDecimalPoint` and `CultureInfo.InvariantCulture`.
  - At most 2 decimals.
  - From `DigiDollarMintViewModel.MinCents` to `MaxCents` after converting to cents.
  
  Add `public static string AmountStep(long? cents)`, which returns `/digidollar/mint?step=amount`, plus `&amount=<dollars>` when cents is set, formatted `0.##` in invariant culture.
- [X] T023 [US4] In `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuidePlayer.razor`, disable the Next button while `player.CanLeave?.Invoke() == false`, and disable step dots after the current one likewise. Expose a parameter `Func<bool>? CanLeave` and pass it to the player (depends on T021).
- [X] T024 [US4] In `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideMintDemo.razor`, Amount step ([contract](contracts/ui-guide-demo-amount.md)). Depends on T020 and T023.
  - Add fields `amountTouched` (false), `amountText` and `amountValid`.
  - **Before the person touches it**: keep the `TypedAmount` animation, shown inside a real `<input id="dd-guide-demo-amount" inputmode="decimal">`. The animation fills its value; the input isn't `readonly`.
  - **First touch** (`@onfocus`, a keypress, or a preset tap): set `amountTouched = true`, call `player?.Player.Pause()`, and show `amountText`.
  - **Typing** (`@oninput`): parse with `L.CurrentLocale`'s culture as the real page does.
    - In range (`DigiDollarGuideMath.MinCents`–`MaxCents`): `demo = demo.AtAmount(cents)` and `amountValid = true`.
    - Otherwise: `amountValid = false` and the range `<p>` turns red with `aria-live="polite"`.
  - **Presets**: turn the inert `<span class="dd-guide-pick">` into `<button type="button" aria-pressed>` that set the amount.
  - Pass `CanLeave="() => !amountTouched || amountValid"` to `DdGuidePlayer`.
- [X] T025 [US4] In `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideMintDemo.razor`, later steps:
  - On the sealing step, pass `Tier="DdVaultText.Tier(demo.Example.AmountCents)"` to `DdVaultDoor` (it already uses `demo.Example.AmountCents` elsewhere).
  - Keep `demo` across Replay and `RebuildAtTier` (`AtTier` keeps the amount).
  - In `OnParametersSet`, rebuild on a locale change at the current amount and tier, not at `DefaultAmountCents`.
- [X] T026 [US4] In `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideMintDemo.razor`, `MintForReal()`: `Nav.NavigateTo(DigiDollarMintRoutes.AmountStep(amountTouched && amountValid && demo.Example.AmountCents != DigiDollarGuideMath.DefaultAmountCents ? demo.Example.AmountCents : null))` (FR-013).
- [X] T027 [US4] In `src/DigiByte.Web/Pages/DigiDollarMint.razor`, read `[SupplyParameterFromQuery(Name = "amount")] public string? AmountQuery`. In `OnInitializedAsync`, when the code reaches `Vm.Start(IsTrial)` for a fresh mint (not `step=sealing`, not a trial) and `DigiDollarMintRoutes.AmountFromQuery(AmountQuery)` returns cents:
  - Call `Vm.SetAmount(cents)`.
  - Set `amountText` the same way `PickAmount` does.
  - Let the existing `OnParametersSetAsync` quote it.

  Remove `amount` from the address afterwards with `Nav.NavigateTo("/digidollar/mint?step=amount", replace: true)`, so Back and reloads don't refill it. Ignore `AmountQuery` in `OnParametersSetAsync`. Check that this replace neither starts a new mint (no second `Vm.Start`) nor resets the amount or asks for the quote twice: `OnParametersSetAsync` sees `Vm.AmountInRange` with no quote and quotes once.
- [X] T028 [US4] Check the unlock path: with the wallet locked, `AuthGuard` sends `/digidollar/mint?step=amount&amount=2500` through `/unlock?returnUrl=…`. Confirm `UnlockGate.SafeReturnPath` keeps the query (it returns `target` whole) and that T027 fills $2,500 after unlock. No code change is expected in `src/DigiByte.Web/Services/UnlockGate.cs`.

**Checkpoint**: all four stories work.

---

## Phase 7: Polish & Cross-Cutting Concerns

- [X] T029 [P] Check `docs/PROCESS_FLOWS.md` and `docs/ARCHITECTURE.md` for text on the mint's Amount step requiring enough DGB, and update it per the constitution's Documentation rule. If none mentions it, note that in the PR.
- [X] T030 [P] Check at 360 px wide (quickstart row 17):
  - The "See lock periods" button stays on one line.
  - The demo's amount field and presets fit without sideways scrolling.

  Adjust in `src/DigiByte.Web/wwwroot/css/app.css` only if needed, reusing `.dd-guide-picks` / `.dd-guide-pick` from the calculator.
- [X] T031 Run `dotnet test tests/DigiByte.Wallet.Tests` (all) in the background and `dotnet build` for `src/DigiByte.Web`. All must pass, including `GuideIsolationTests`.
- [X] T032 Walk [quickstart.md](quickstart.md) rows 1–17 in the preview browser. Record the results and screenshots for the PR, including both languages for rows 8–9.
  - Walked 2026-12-16 on a throwaway mainnet test wallet with no DGB (127.0.0.1:5257): $2,500 carried from ?amount= through unlock, the address cleaned to ?step=amount, "See lock periods" opened Lock with all nine tiles marked "More DGB", the 30-day and 10-year picks showed 5,715,255.87 and 2,286,102.41 DGB short, and Next stayed disabled. Guide demo: typing, presets, the out-of-range hold, every step following $2,500 and "Mint for real" checked in the browser; Spanish checked in the locale file, not on screen.

---

## Dependencies & Execution Order

### Phases

- Setup (T001–T002) → Foundational (T003–T004) → stories → Polish.
- **US1** needs T003. **US2** needs T004 and US1's T009/T010 (same file and view model). **US3** needs only Phase 1. **US4** needs only Phase 1; T026 needs T022, and the Mint page part (T027) is best done after T010/T013 because they all edit `DigiDollarMint.razor`.
- Polish after the stories you're shipping.

### Within stories

- Write the tests first (T005–T008, T012, T017–T019) and see them fail, then implement.
- `DigiDollarMint.razor` is edited by T010, T013 and T027: do them one after another.
- `en.json`/`es.json`: T003/T004 before T014/T015.
- `DdGuideMintDemo.razor`: T024 → T025 → T026.

### Parallel opportunities

- T003 ∥ T004.
- US1 tests T005–T008 together (two files).
- US3 (T014 ∥ T015) can run alongside US1 and US2: only the locale files are touched, at different keys.
- US4: T017 ∥ T018 ∥ T019, then T020 ∥ T021 ∥ T022.
- T029 ∥ T030.

## Parallel Example: User Story 4

```text
Task: "T017 AtAmount tests in tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideDemoAmountTests.cs"
Task: "T019 AmountFromQuery tests in tests/DigiByte.Wallet.Tests/DigiDollarMint/MintAmountQueryTests.cs"
then
Task: "T020 DemoMintDisplay.AtAmount in src/DigiByte.Web/Services/DemoMintDisplay.cs"
Task: "T021 DemoPlayer.CanLeave in src/DigiByte.Web/Services/DigiDollarGuideDemo.cs"
Task: "T022 DigiDollarMintRoutes in src/DigiByte.Web/Services/DigiDollarMintRoutes.cs"
```

## Implementation Strategy

- **MVP (US1)**: T001–T011. A short wallet can preview the lock periods and can't mint. It can ship alone; the guide's old text is still true apart from saying Review shows the figures.
- **Next (US2 + US3)**: correct Lock-step wording and matching guide and Help texts. Ship US3 with US1 if possible, so the guide doesn't send people to Review.
- **Then (US4)**: the editable demo amount and "Mint for real" carrying it. It's independent, so it can be a separate PR.
- Commit each story on its own (`feat(web): …`), with `feat:`/`docs:`/`test:` per Conventional Commits. Don't push until asked.

## Phase 8: Follow-ups (2026-12-16)

- [X] T033 [US2] FR-014: `DigiDollarMintViewModel.OffersChangeAmount` (test `Short_OffersToChangeTheAmount_OnlyWhileShort` in `MintPricingTests.cs`) and a "Change amount" button in the Lock step's notice in `src/DigiByte.Web/Pages/DigiDollarMint.razor`; quickstart row 18.
- [X] T034 Add spec 042 to `CHANGELOG.md` [Unreleased] and the Change amount button to `docs/PROCESS_FLOWS.md`.
- [X] T035 [US4] In `DdGuideMintDemo.razor`, rewrite a typed demo amount in the new language's number format when the language changes, so the next keystroke isn't misread (e.g. "2500.5" read as 25,005 in Spanish).
- [X] T036 Check the Spanish Mint and guide screens in the browser (quickstart rows 8–9, 18). Checked 2026-12-16: guide caption and demo in Spanish, "2500,5" typed → "$2.500,50 acuñados", "Acuñar de verdad" → unlock → "2500,5" filled, "Ver periodos de bloqueo", tiles "Faltan DGB", notice with "Recibir DGB" and "Cambiar monto".
- [X] T037 Dollar shortfall (FR-015), "Mint $X instead" (FR-016) and the readable "DGB to lock" figure (FR-017): `ShortfallUsdCents`, `MintInsteadCents`, `FigureDgb` in src/DigiByte.Web/Services/DigiDollarMintViewModel.cs, NoticeView in src/DigiByte.Web/Pages/DigiDollarMint.razor, keys `dd.mint.err.shortUsd` and `dd.mint.lock.mintInstead` (en, es); tests in MintPricingTests and MintViewModelTests. Checked 2026-12-16 at 360 px, light mode: "That DGB is worth about $12,625.01 at the network's price." on Amount and Lock; "5,658,897 / DGB" wraps before the unit with no sideways scroll. "Mint $X instead" not seen on screen: the test wallet has no DGB, so $100 is out of reach and the button rightly hides; covered by tests.
- [X] T038 "Minting $X" beside the Lock step's title (FR-018, key `dd.mint.lock.minting`, en and es); the guide's "not enough DGB" answer mentions the dollar shortfall and Mint $X instead; process flows, UI contract and quickstart rows 19–21 cover FR-015–018.
