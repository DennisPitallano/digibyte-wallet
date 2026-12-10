---

description: "Task list for spec 040: DigiDollar guide page (animated mint & redeem walkthrough)"
---

# Tasks: DigiDollar Guide Page (Animated Mint & Redeem Walkthrough)

**Input**: Design documents from `/specs/040-digidollar-help-guide/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: Included. The plan names five test suites, and the constitution's test-first rule applies to the guide math that mirrors consensus rules. Write each test task first and confirm it fails before the matching implementation task.

**Organization**: Tasks are grouped by user story (US1–US6 from spec.md) so each can be built and checked on its own.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: US1–US6 from spec.md
- Paths are repository-relative. The web client is `src/DigiByte.Web/`; tests are `tests/DigiByte.Wallet.Tests/` (it already references `DigiByte.Web`).

## Conventions for every task

- All user-facing text goes in **both** `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json` under `dd.guide.*` (guide) or `help.digidollar.*` (Help topic). The existing `LocaleFilesTests` must stay green.
- Format numbers with `DigiDollarViewModel.Culture` and its `Usd`/`Dgb` helpers (as on the real screens).
- Animations: CSS in `src/DigiByte.Web/wwwroot/css/app.css` under `.dd-guide-*`, animating only `transform`/`opacity`. Every animation needs a matching `@media (prefers-reduced-motion: reduce)` end state, and runs only while its chapter has `.is-playing`.
- Guide components live in `src/DigiByte.Web/Components/DigiDollar/Guide/` (namespace `DigiByte.Web.Components.DigiDollar.Guide`). They MUST NOT `@inject` any of: `IDigiDollarMintService`, `IDigiDollarNodeApi`, `IDigiDollarService`, `IDdFeeSource`, `IDdSessionProvider`, `DigiDollarMintViewModel`, `WalletService`, `DigiDollarMintSwitch`, `DdOracleFeed`, `HttpClient` (research R5). They also MUST NOT render `SlideToConfirm`.
- Every demonstration shows the persistent label `dd.guide.demo.label` ("Demo — nothing is sent").

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: folders, imports and the base styles every story uses.

- [X] T001 Create the folders `src/DigiByte.Web/Components/DigiDollar/Guide/` and `tests/DigiByte.Wallet.Tests/DigiDollarGuide/`, and add `@using DigiByte.Web.Components.DigiDollar.Guide` to `src/DigiByte.Web/_Imports.razor`
- [X] T002 [P] Add the `.dd-guide` base styles to `src/DigiByte.Web/wwwroot/css/app.css`:
  - page container and chapter section spacing (`.dd-guide-chapter`, `scroll-margin-top` for the sticky chapter bar);
  - `.dd-guide-demo-label`;
  - `.dd-guide-caption`;
  - a `.dd-guide-chapter:not(.is-playing) *` rule that sets `animation-play-state: paused`;
  - a `prefers-reduced-motion` block that sets `animation: none` and shows end states for all `.dd-guide-*` classes.
- [X] T003 [P] Add the shared locale keys to `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json`:
  - `dd.guide.page_title`, `dd.guide.title`, `dd.guide.subtitle`, `dd.guide.back`;
  - the chapter titles `dd.guide.ch.basics|mint|numbers|vault|redeem|questions`;
  - the player controls `dd.guide.play|pause|next|back|replay`;
  - `dd.guide.demo.label` ("Demo — nothing is sent" / "Demostración: no se envía nada");
  - `dd.guide.sample.price` ("Sample price, {0}") and `dd.guide.sample.month` (placeholder month, set in T052).

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: guide math, routes, the demo player, the shared mint display interface and the page shell. Every story builds on these.

**⚠️ CRITICAL**: no user-story work starts until this phase is complete.

### Tests first (write, run, see them fail)

- [X] T004 [P] Write `tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideMathTests.cs` covering invariants 1–10 of [contracts/guide-math.md](contracts/guide-math.md):
  - agreement with `CollateralCalculator.RequiredSats`/`WithWalletMargin`/`EffectiveRatio`, for every tier 0–9 × health edges {80, 99, 100, 109, 110, 119, 120, 149, 150, 200} × three prices;
  - `TotalSats == WalletSats + DigiDollarConsensus.MinDdTxFee`;
  - `UnlockHeight == DigiDollarConsensus.UnlockHeight(SampleTipHeight, tier)`;
  - `Redeem(10_000, 80) == 12_500`, `Redeem(10_000, 97) == 10_527`, `Redeem(10_000, 100) == 10_000`;
  - `Redeem(p, h)` equals `EmergencyBurnCalculator.Required` for h 0–200 and never exceeds `Cap(p)`;
  - `Invalid` for an amount outside 10,000–10,000,000 cents, a tier outside 0–9, or health outside 0–30,000;
  - the band lists agree with `FactorBps`/`RatioBps` at every edge;
  - `StandardTiers()` ratios are exactly 500, 400, 350, 300, 275, 250, 225, 212, 200;
  - the default worked example at `SamplePriceMicroUsd` matches `CollateralCalculator`;
  - `ToSampleQuote` has `FundsCover = true`, `AvailableSats = 0`, `ShortfallSats = 0`, and `ToSampleRedeem` has empty `DdInputs`/`FeeInputs`.
- [X] T005 [P] Write `tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideRoutesTests.cs` per [contracts/guide-routes.md](contracts/guide-routes.md):
  - `Parse` maps each `ch` value (`basics|mint|numbers|vault|redeem|questions`) and ignores unknown values;
  - it keeps `step` only when it belongs to that chapter;
  - it accepts `emergency=1`;
  - it drops any `from` that `UnlockGate.SafeReturnPath` rejects (`//evil`, `https://x`, `\\`, `/unlock`, `/welcome`);
  - `ForMintStep(Amount|Lock|Review, trial)` and `ForRedeemReview` produce exactly the URLs in the contract's entry-points table, including `trial=1` inside `from`.
- [X] T006 [P] Write `tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideDemoScriptTests.cs`:
  - the mint script ids are `amount, lock, review, confirm, sealing, success`;
  - the redeem script ids are `ready, review, confirm, opening, done`;
  - the mint total is 60 s ± 10 and the redeem total 45 s ± 10, with every step ≥ 5 s;
  - each step's `ScreenNameKey` exists in `en.json`;
  - the `DemoPlayer` transitions are Idle→Playing→Paused→Playing→Ended→Replay; Pause keeps `Remaining`; Next/Back clamp at the ends;
  - with reduced motion, Play never schedules a timer.

  Use an injectable delay or clock so the tests don't wait in real time.
- [X] T007 [P] Write `tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideIsolationTests.cs`. Reflect over `typeof(DigiByte.Web.Pages.DigiDollarGuide).Assembly`:
  - for every type in namespace `DigiByte.Web.Components.DigiDollar.Guide`, plus `DigiByte.Web.Pages.DigiDollarGuide`, fail if any `[Inject]` property type is in the forbidden list in "Conventions" above;
  - fail if any `DemoMintDisplay` constructor parameter is a service type (only `MintWorkedExample` and `CultureInfo` are allowed).
- [X] T008 [P] Write `tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideAvailabilityTests.cs` for the data-model `GuideAvailability` table:
  - `Off` when `ViewEnabled` is false or the network is `regtest`;
  - `MintPaused` when `MintEnabled` is false (the Labs switch is ignored);
  - `NeedsSeedWallet` for an unlocked `PrivateKey`/`WatchOnly`/`Multisig` wallet;
  - `Available` for no wallet, a locked wallet, or an unlocked `Seed` wallet.

### Implementation

- [X] T009 [P] Implement `src/DigiByte.Web/Services/DigiDollarGuideMath.cs`. It is a pure static class with no I/O, no clock and no services.
  - Records: `MintWorkedExample`, with the 10 lines of data-model.md (AmountCents, Tier, Health, FactorBps, EffectiveRatioPercent, PriceMicroUsd, MinimumSats, WalletSats, FeeSats, TotalSats, UnlockHeight, LockDays, BufferBlocks, plus `IsValid` and `InvalidReason` ∈ `amount_range|tier|health|price`); and `RedeemWorkedExample` (PrincipalCents, Health, Emergency, RatioBps, RequiredBurnCents, ExtraCents, CapCents, FeeSats).
  - Constants: `SamplePriceMicroUsd` (temporary value, set in T052), `SampleTipHeight`, `DefaultHealth = 150`, `DefaultAmountCents = 10_000`, `DefaultTier = 4`, `SecondsPerBlock = 15`.
  - Methods: `Mint`, `Redeem`, `HealthFactorBands`, `EmergencyBands`, `StandardTiers`, `TrialTier`, `ToSampleQuote` (builds a `MintQuote` with a `CollateralQuote` `Source`) and `ToSampleRedeem` (builds a `PreparedRedeem` with empty input lists).
  - Every figure comes from `CollateralCalculator`, `EmergencyBurnCalculator` and `DigiDollarConsensus`, never copied arithmetic. T004 must now pass.
- [X] T010 [P] Implement `src/DigiByte.Web/Services/DigiDollarGuideRoutes.cs` with `enum GuideChapter { Basics, Mint, Numbers, Vault, Redeem, Questions }`, the `GuideLink` record (Chapter, Step, ReturnPath, Emergency), `Parse(string? query)`, `For(...)`, `ForMintStep(MintStep, bool trial)` and `ForRedeemReview(bool emergency, string redeemPath)`.
  - Valid steps per chapter: mint `amount|lock|review|confirm|sealing|success`; redeem `ready|review|confirm|opening|done`; numbers `formula|tiers|health|unlock|fees`.
  - Check `from` with `UnlockGate.SafeReturnPath`.
  - T005 must now pass.
- [X] T011 [P] Implement `src/DigiByte.Web/Services/DigiDollarGuideDemo.cs`:
  - `DemoStep(Id, Duration, ScreenNameKey, CaptionKey)`;
  - `DemoScripts.Mint` with durations 8, 10, 12, 6, 14, 10 s;
  - `DemoScripts.Redeem` with durations 8, 12, 6, 11, 8 s;
  - `DemoPlayer` with the states `Idle|Playing|Paused|Ended`, `Index`, `Remaining` and the methods `Play`, `Pause`, `Next`, `Back`, `Replay`, `JumpTo(stepId, paused: true)`, `ReducedMotion` mode (Play only shows the step; only Next advances), a `Changed` event, and an injectable `Func<TimeSpan, CancellationToken, Task>` delay.

  T006 must now pass.
- [X] T012 [P] Implement `src/DigiByte.Web/Services/DigiDollarGuideAvailability.cs`: `enum GuideAvailability { Off, MintPaused, NeedsSeedWallet, Available }` and `Evaluate(DigiDollarFeatureFlag flag, string? network, bool walletUnlocked, DdWalletKind kind)`, where `MintPaused` means `!flag.MintEnabled`. Use `DigiDollarVisibility.IsSupportedNetwork`; read no wallet contents. In the same file, add the read-only `IGuideWalletPresence` (`bool IsUnlocked`, `DdWalletKind Kind`) and its implementation `GuideWalletPresence(WalletService)`. It returns `WalletService.IsUnlocked` and `DigiDollarVisibility.KindFromWalletType(ActiveWallet?.WalletType)`, and exposes nothing else. Register it in `src/DigiByte.Web/Program.cs`. T008 must now pass.
- [X] T013 Create `src/DigiByte.Web/Services/IDdMintDisplay.cs` with exactly the members in [contracts/mint-display.md](contracts/mint-display.md): `Trial`, `AvailableSats`, `Quote`, `QuoteLeft`, `QuoteExpired`, `WatchingOracle`, `Culture`, `IsDemo`, `EstimateCollateralSats(LockTier)`, `EstimateShort(LockTier)` and `Dgb(long)`. Make `DigiDollarMintViewModel` in `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs` implement it, adding only `public bool IsDemo => false`.
- [X] T014 Re-type the `Vm` parameter from `DigiDollarMintViewModel` to `IDdMintDisplay` in `src/DigiByte.Web/Components/DigiDollar/DdTierPicker.razor`, `DdQuoteRing.razor` and `DdMintPricing.razor` (depends on T013). In `DdMintPricing.razor`, when `Vm.IsDemo`, render a `dd.guide.sample.price` row in place of `<DdOracleCard …/>`. Static calls (`DigiDollarMintViewModel.QuoteLife`, `CompactDgb`) stay unchanged.
- [X] T015 Create `src/DigiByte.Web/Services/DemoMintDisplay.cs` implementing `IDdMintDisplay`:
  - constructor `(MintWorkedExample example, CultureInfo culture)`; `IsDemo = true`, `Trial = false`, `AvailableSats = null`;
  - `Quote` comes from `DigiDollarGuideMath.ToSampleQuote`;
  - `QuoteLeft` is settable by the player, and `QuoteExpired` is always false;
  - `EstimateCollateralSats(tier)` uses `DigiDollarGuideMath.Mint(amount, tier.Index, health, price).WalletSats`, and `EstimateShort` is always false;
  - `Dgb` uses the same format as the real view model.

  Depends on T009 and T013. T007 must now pass for this type.
- [X] T016 Run `dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName~DigiDollarMint"` and confirm the existing mint tests still pass after T013–T014 (no behaviour change in the real flow).
- [X] T017 [P] Add to `src/DigiByte.Web/wwwroot/js/dom-helpers.js`:
  - `guideObserve(root, dotnetRef)`: an `IntersectionObserver` with threshold 0.35. It toggles `.is-playing` on the visible `.dd-guide-chapter` and calls `dotnetRef.invokeMethodAsync('OnChapterVisible', id)` for the scroll-spy.
  - `guideCaptionPause(el, dotnetRef)`: `pointerdown`, `wheel` and `scroll` on the caption call `OnCaptionInteract` once per gesture.
  - `guideDispose(root)` to disconnect both.

  No dependencies. Reuse the existing `prefersReducedMotion`.
- [X] T018 Create the page shell `src/DigiByte.Web/Pages/DigiDollarGuide.razor`:
  - `@page "/help/digidollar"`, with no `AuthGuard` and no `DigiDollarRouteGuard`; `<PageTitle>` from `dd.guide.page_title`;
  - a back button that goes to `GuideLink.ReturnPath ?? "/help"`, styled like `MultisigGuide.razor`;
  - six empty `<section class="dd-guide-chapter" id="dd-guide-{key}">` blocks, each with an `<h3 tabindex="-1">` title;
  - parse the query with `DigiDollarGuideRoutes.Parse`; after first render, scroll to and focus the requested chapter;
  - call `domHelpers.guideObserve`, and dispose it in `DisposeAsync`.

  Add `"/help/digidollar"` to `HiddenNavPaths` in `src/DigiByte.Web/Layout/MainLayout.razor`.
- [X] T019 Create `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuidePlayer.razor`, a shared shell for any `DemoScript`:
  - **Parameters**: `DemoScript Script`, `string? StartStep`, and `RenderFragment<DemoStep> StepContent`.
  - **Display**: Play/Pause, Back, Next and Replay buttons (labelled, 44 px targets); step dots; the step's real screen name (`ScreenNameKey`) and caption (`CaptionKey`) in an `aria-live="polite"` region; the persistent `dd.guide.demo.label`.
  - **Behaviour**: wire `domHelpers.guideCaptionPause` to `DemoPlayer.Pause`, and set `ReducedMotion` from `domHelpers.prefersReducedMotion`. With a `StartStep`, call `JumpTo(StartStep, paused: true)`. Stop the timer on dispose.

**Checkpoint**: math, routes, player, availability and display interface pass their tests; `/help/digidollar` opens with six empty chapters and no wallet.

---

## Phase 3: User Story 1 - A dedicated, inviting DigiDollar guide page (Priority: P1) 🎯 MVP

**Goal**: the guide page opens from Help, the hub and the menu. It shows the animated hero, the chapter bar, the plain-language basics, the questions and the availability banner.

**Independent Test**: from a fresh profile with no wallet, open Help → search "mint" → open the guide; the hero plays once, the chapter bar tracks scrolling, and the first chapter answers the four basics questions (quickstart scenarios 1, 2, 12).

### Implementation for User Story 1

- [X] T020 [P] [US1] Create `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideHero.razor`: an inline SVG where DGB coins drop into a vault (`DdVaultDoor` `Closing="true"`), the door closes, and a DigiDollar coin (`DigiDollarLogo`) rises out.
  - It plays once per page view, followed by `dd.guide.hero.summary` and a "Start the tour" button that scrolls to `#dd-guide-basics`.
  - Add the `.dd-guide-hero-*` keyframes (≈ 2.5 s, transform/opacity only) with a reduced-motion end state to `src/DigiByte.Web/wwwroot/css/app.css`.
- [X] T021 [P] [US1] Create `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideChapterBar.razor`:
  - a sticky, horizontally scrollable tab row of the six chapters with `aria-current="true"` on the active one, updated from the page's `OnChapterVisible`;
  - a tap scrolls to the chapter and focuses its heading;
  - it fits at 360 px with no page-level sideways scroll.
- [X] T022 [US1] Fill the Basics chapter in `src/DigiByte.Web/Pages/DigiDollarGuide.razor` with six short answers, each with a small illustration (`DdVaultDoor` sizes 48–64, `DigiDollarLogo`):
  1. what DigiDollar is;
  2. what a vault is;
  3. the DGB stays under your own keys;
  4. no early redeem;
  5. no liquidation;
  6. the fee is fixed; redeeming needs the DigiDollar minted plus a little DGB.

  Add the keys `dd.guide.basics.*` to `en.json` and `es.json`.
- [X] T023 [US1] Fill the Questions chapter in `src/DigiByte.Web/Pages/DigiDollarGuide.razor` (FR-020) as an accordion of: not enough DGB to mint; quote expired ("Get a fresh price"); minting paused (emergency state, large price swing, no reliable price); mint never included (DGB released after about 100 blocks); not enough DigiDollar or DGB to redeem; amount changed at redeem (re-confirm). Also: watch-only, multisig and private-key wallets cannot mint; the figures are the values at the time of writing and the Review screen shows the one that applies. Add the keys `dd.guide.q.*` to `en.json` and `es.json`.
- [X] T024 [US1] Add the availability region to `src/DigiByte.Web/Pages/DigiDollarGuide.razor`:
  - inject `DigiDollarFeatureFlag` (the view switch, plus `MintEnabled` for the paused state), `AppState` (network), `IGuideWalletPresence` (from T012) and `DigiDollarViewModel` (formatting only). Do **not** inject `DigiDollarMintSwitch`: it depends on the mint service and needs a refresh before its value is reliable;
  - evaluate `DigiDollarGuideAvailability.Evaluate` once on init; the inputs don't change during a session;
  - render `Off` → banner `dd.guide.off.banner`, `MintPaused` → note `dd.guide.mintPaused`, `NeedsSeedWallet` → note `dd.guide.needsSeed`;
  - expose `GuideAvailability` as a cascading value for the demos' end actions.
- [X] T025 [US1] Add the `digidollar` topic to `sections` in `src/DigiByte.Web/Pages/Help.razor` (title, subtitle, purple-and-DigiDollar icon) with 5–6 Q&As:
  - the answers use the search terms DigiDollar, mint, redeem, vault, collateral and lock, and their Spanish forms acuñar, canjear, bóveda, garantía and bloqueo in `es.json`;
  - the first answer includes `[Open the DigiDollar guide](/help/digidollar)`;
  - add `/help/digidollar` to the `Inline` link colour map;
  - add the keys `help.digidollar.*` to `en.json` and `es.json`.
- [X] T026 [US1] Add a "How DigiDollar works" entry (`dd.guide.entry`):
  - in `src/DigiByte.Web/Pages/DigiDollar.razor` (hub), linking to `/help/digidollar?from=/digidollar`;
  - in the DigiDollar menu section of `src/DigiByte.Web/Layout/NavMenu.razor`, linking to `/help/digidollar?from=<current base-relative path>`, so Back returns to the screen the menu was opened from.

**Checkpoint**: US1 works on its own. The page is reachable and readable, with empty demo chapters labelled "coming up" until US2–US5 land.

---

## Phase 4: User Story 2 - Watch a mint, step by step (Priority: P1)

**Goal**: an auto-playing mint demonstration that uses the real mint components with sample data.

**Independent Test**: quickstart scenarios 3, 4 and 5. Play runs Amount → Success in about 60 s; the caption pauses it on touch; picking the 10-year tile lowers the DGB to lock; the network panel shows no requests.

### Implementation for User Story 2

- [X] T027 [US2] Create `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideMintDemo.razor`, rendered inside `DdGuidePlayer` with `DemoScripts.Mint`, and holding a `DemoMintDisplay` built from `DigiDollarGuideMath.Mint(DefaultAmountCents, DefaultTier, DefaultHealth, SamplePriceMicroUsd)`.
  - **amount**: a read-only look-alike of the Amount step using the real classes, with $100 typing in and the quick picks $100/$500/$1,000/$2,500 from `DigiDollarMintViewModel.QuickPicksCents`.
  - **lock**: `<DdTierPicker Vm="demo" Selected="tier" OnPick="RebuildAtTier"/>`. Picking a tile rebuilds the `DemoMintDisplay` at that tier (FR-009).
  - **review**: `<DdMintPricing Vm="demo" Open="true"/>` and `<DdQuoteRing Vm="demo"/>`, with `QuoteLeft` running the ring's full 60 s (`DigiDollarMintViewModel.QuoteLife`) down to 0 at 5× speed across the step's 12 s, so it empties as in the real flow; the caption states the real "about one minute (4 blocks)".
  - **confirm**: a guide-local slide animation (`.dd-guide-slide`) that copies the look of `src/DigiByte.Web/Components/Shared/SlideToConfirm.razor` (same track, handle and label styles, with the real `dd.mint.slide` label) but has no confirm callback. Do NOT use `SlideToConfirm` itself.
  - **sealing**: `<DdVaultDoor Closing="true" …/>` and `<DdSealingSteps Reached="n"/>`, with n advancing 1→4 across the 14 s step.
  - **success**: `<DdCoinBurst/>` and the amount minted.
  - Show `<DdStepBar Current=…/>` above the content.
- [X] T028 [US2] Add the mint captions `dd.guide.mint.{amount|lock|review|confirm|sealing|success}.caption` to `en.json` and `es.json`. Cover:
  - the $100–$100,000 range and needing DGB for the collateral plus the fee;
  - the lock trade-off and the separate 1-hour trial at 1000%;
  - each Review line, and the 4-block (about one minute) price window;
  - Signed, Sent, Waiting for a block and Vault sealed;
  - DigiDollar arriving once the mint is in a block;
  - release after about 100 blocks if it is never included.

  Point each step's `ScreenNameKey` in `DemoScripts.Mint` at the real mint screen title keys.
- [X] T029 [US2] Add the end-of-demo actions to `DdGuideMintDemo.razor`: "Mint for real" goes to `/digidollar/mint?step=amount`, shown only for `GuideAvailability.Available` (FR-012), and "Next: how the numbers work" scrolls to `#dd-guide-numbers`. Mount `<DdGuideMintDemo/>` in the Mint chapter of `src/DigiByte.Web/Pages/DigiDollarGuide.razor`, passing `GuideLink.Step` when `Chapter == Mint`.
- [X] T030 [P] [US2] Add the demo keyframes `.dd-guide-type`, `.dd-guide-slide` and `.dd-guide-tile-pick` (transform/opacity only, with reduced-motion end states) to `src/DigiByte.Web/wwwroot/css/app.css`.

**Checkpoint**: the mint demonstration plays end to end and cannot transact (T007 still green).

---

## Phase 5: User Story 3 - See how the numbers are computed (Priority: P1)

**Goal**: an animated, interactive build-up of the mint formula, with the lock-period table, health gauge, unlock timeline and fee explanation.

**Independent Test**: quickstart scenario 6. At $1,000, 1 year and health 115%, the factor shows ×1.5 and every line recounts; the figures equal `GuideMathTests` expectations.

### Tests for User Story 3

- [X] T031 [P] [US3] Write `tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideCalculatorTests.cs` for `GuideCalculatorState`:
  - amount clamps to 10,000–10,000,000 cents;
  - tier accepts only 1–9;
  - the price steps are exactly ×0.25, ×0.5, ×1, ×2, ×4 of `SamplePriceMicroUsd`;
  - the health values are exactly {80, 85, 90, 95, 100, 110, 120, 150, 200};
  - `Changed` names the last field set;
  - `Example` equals `DigiDollarGuideMath.Mint` for the current inputs.

### Implementation for User Story 3

- [X] T032 [US3] Implement `src/DigiByte.Web/Services/DigiDollarGuideCalculator.cs`. `GuideCalculatorState` holds the data-model `CalculatorInputs` (AmountCents 10,000–10,000,000, default 10,000; Tier 1–9, default 4; PriceMicroUsd from the sample × {0.25, 0.5, 1, 2, 4}, default ×1; Health ∈ {80, 85, 90, 95, 100, 110, 120, 150, 200}, default 150; Changed). It also has setters and a computed `Example`. T031 must now pass.
- [X] T033 [US3] Create `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideCalculator.razor`.
  - **(a) formula**: the lines amount × ratio × factor ÷ price = minimum, then + 1% = DGB to lock, then + fee = total. Each line counts up with `domHelpers.countUp`, the changed line gets `.dd-guide-changed`, and the whole build-up is labelled with `dd.guide.sample.price`.
  - **(b) controls**: amount quick picks plus an input, lock period select, price stepper and health stepper.
  - **(c) tiers**: the table of `StandardTiers()` with the picked row marked, and the trial (1000%) described below it.
  - **(d) health**: the gauge from `HealthFactorBands()` with a plain explanation of system health.
  - **(e) unlock**: a timeline from today through the 100-block inclusion window to unlock day, at 15 s per block.
  - **(f) fees**: 0.1 DGB for a mint in practice; a redeem is size-based at 0.35 DGB/kB, at least 0.1 DGB, paid from DGB outside the vault.
  - **(g) why figures change**: the 4-block price window, and health-band changes before inclusion.

  Sub-sections have ids `formula`, `tiers`, `health`, `unlock` and `fees`. Highlight the one named by `GuideLink.Step`.
- [X] T034 [US3] Mount `<DdGuideCalculator StartStep=…/>` in the Numbers chapter of `src/DigiByte.Web/Pages/DigiDollarGuide.razor`, and add the keys `dd.guide.numbers.*` (all of (a)–(g), plus a screen-reader text for each formula line that is read once at its final value) to `en.json` and `es.json`.
- [X] T035 [P] [US3] Add `.dd-guide-line-in`, `.dd-guide-changed` and `.dd-guide-gauge-needle` (transform/opacity only, with reduced-motion end states) to `src/DigiByte.Web/wwwroot/css/app.css`.

**Checkpoint**: with US1–US3 done, the P1 MVP is complete.

---

## Phase 6: User Story 4 - Watch a redeem, including the emergency rule (Priority: P2)

**Goal**: a redeem demonstration with normal and emergency variants that uses the real redeem pricing component.

**Independent Test**: quickstart scenario 7. Normal: return $100. Emergency at 80%: $125, with the band table showing 97% → $105.27.

### Implementation for User Story 4

- [X] T036 [US4] Create `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideRedeemDemo.razor`, rendered inside `DdGuidePlayer` with `DemoScripts.Redeem`. It has an "Emergency rule" switch that defaults to `GuideLink.Emergency` and replays the demo when toggled.
  - **ready**: `<DdVaultDoor State=Unlockable …/>` (the wiggle) and `<DdTimeLockBar Ready="true" …/>`.
  - **review**: `<DdRedeemPricing Prepared="sample" PrincipalCents="10_000"/>`, where `sample = DigiDollarGuideMath.ToSampleRedeem(Redeem(10_000, emergency ? 80 : 150), mintExample)`.
  - **confirm**: the guide-local slide look-alike from T027, with the `dd.redeem.slide` label.
  - **opening**: the door wheel turns back and swings open, the DigiDollar is burned and the DGB flows back.
  - **done**: the DGB returns to the balance.
  - In the emergency variant, add the band table from `EmergencyBands()` with the worked examples $100 at 97% → $105.27 and $100 at 80% → $125, calculated through `DigiDollarGuideMath.Redeem`.
- [X] T037 [US4] Add the captions `dd.guide.redeem.{ready|review|confirm|opening|done}.caption` and `dd.guide.redeem.emergency.*` to `en.json` and `es.json`. Cover:
  - the full collateral returns to your own wallet;
  - the fee comes from other DGB;
  - leftover DigiDollar stays with you;
  - why the emergency rule exists;
  - the amount is re-checked at inclusion and re-confirmed if it changed;
  - what to do without enough DigiDollar or DGB.

  Add the end action "See my vaults" → `/digidollar/vaults` (shown for `Available`/`MintPaused`), and mount the demo in the Redeem chapter of `src/DigiByte.Web/Pages/DigiDollarGuide.razor`.
- [X] T038 [P] [US4] Add `.dd-guide-door-open`, `.dd-guide-burn` and `.dd-guide-flow` (transform/opacity only, with reduced-motion end states) to `src/DigiByte.Web/wwwroot/css/app.css`.

**Checkpoint**: the redeem demonstration plays both variants and cannot transact.

---

## Phase 7: User Story 5 - Follow a vault's life on one timeline (Priority: P2)

**Goal**: one vault's whole life on a scrubbable timeline, using the real vault door.

**Independent Test**: quickstart scenario 8. Each stage shows the matching door state with its name in text and one guidance sentence.

### Implementation for User Story 5

- [X] T039 [US5] Create `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideVaultTimeline.razor` with the data-model `VaultTimelineStage` values `Confirming, Locked, Ready, Opening, Redeemed, Expired`.
  - Map each stage to `DdVaultDoor` `State` (`VaultState`) as the vault list renders it: Confirming → `Pending`, Locked → `Open` (with `Progress` 0→100 while scrubbing), Ready → `Unlockable`, Opening → `RedeemPending`, Redeemed → `Redeemed`, Expired → `Expired`.
  - Add tappable stage markers, plus a range input for scrubbing that is keyboard-operable and announces the stage.
  - Show each state's name in text (never colour alone) and one guidance sentence (wait, set the unlock-day reminder, redeem; locked DGB is not counted as spendable).
- [X] T040 [US5] Add the keys `dd.guide.vault.*` to `en.json` and `es.json`, mount `<DdGuideVaultTimeline/>` in the Vault chapter of `src/DigiByte.Web/Pages/DigiDollarGuide.razor`, and add `.dd-guide-timeline-*` styles with reduced-motion end states to `src/DigiByte.Web/wwwroot/css/app.css`.

**Checkpoint**: all six chapters are complete.

---

## Phase 8: User Story 6 - Reach the right part of the guide from the real screens (Priority: P2)

**Goal**: "How is this calculated?" links on the Mint steps and the Redeem review, the one-time first-mint offer, and the mascot tip.

**Independent Test**: quickstart scenarios 9, 10 and 11. Each link lands on the matching chapter and step, and returning keeps the step and values; the offer shows once.

### Tests for User Story 6

- [X] T041 [P] [US6] Write `tests/DigiByte.Wallet.Tests/DigiDollarGuide/GuideOfferTests.cs` with a fake JS storage:
  - absent key → `ShouldShow == true`;
  - after `MarkWatched` or `MarkSkipped`, `ShouldShow == false` and localStorage `dgb-dd-guide-offer` equals `"watched"`/`"skipped"`;
  - a storage read error → `ShouldShow == false`;
  - a trial mint never shows the offer.

### Implementation for User Story 6

- [X] T042 [US6] Implement `src/DigiByte.Web/Services/DigiDollarGuideOffer.cs`: localStorage key `dgb-dd-guide-offer` with values `watched|skipped`; absent means show once; any storage error means don't show. Follow the `AppState` localStorage pattern and register it in `src/DigiByte.Web/Program.cs`. T041 must now pass.
- [X] T043 [US6] Create `src/DigiByte.Web/Components/DigiDollar/Guide/DdGuideOfferCard.razor`: a non-modal, dismissible card "New to DigiDollar? Watch a 1-minute demo" (`dd.guide.offer.*`).
  - Watch → `MarkWatched`, then navigate to `DigiDollarGuideRoutes.For(Mint, from: "/digidollar/mint?step=amount")`.
  - Skip → `MarkSkipped` and hide.
  - It never covers the amount field.
- [X] T044 [US6] Edit `src/DigiByte.Web/Pages/DigiDollarMint.razor`:
  - on the Amount, Lock and Review steps, add a "How is this calculated?" link (`dd.guide.howCalculated`) to `DigiDollarGuideRoutes.ForMintStep(step, Vm.Trial)`;
  - above the Amount step, render `<DdGuideOfferCard/>` when `!Vm.Trial && Offer.ShouldShow`.

  Do not change how the page reads `?step=` or keeps its draft (research R3).
- [X] T045 [US6] Edit `src/DigiByte.Web/Pages/DigiDollarRedeem.razor`: on the review step, add the "How is this calculated?" link to `DigiDollarGuideRoutes.ForRedeemReview(prepared.Emergency, <current redeem path>)`.
- [X] T046 [US6] Update the mascot tip `baku.dd.tip.title`/`baku.dd.tip.body` in `en.json` and `es.json` to invite first-time users to the guide, and add the guide link wherever `<BakuMessage MessageId="dd.tip"/>` renders in `src/DigiByte.Web/Pages/DigiDollar.razor`.
- [X] T047 [US6] In `src/DigiByte.Web/Pages/DigiDollarGuide.razor`, pass `GuideLink.Step`/`Emergency` into the matching demo or calculator so a deep link opens the player **paused** on that step, or highlights that Numbers sub-section (contracts/guide-routes.md).

**Checkpoint**: every story works on its own and together.

---

## Phase 9: Polish & Cross-Cutting Concerns

- [X] T048 [P] Add a "DigiDollar guide and in-context help" section to `docs/PROCESS_FLOWS.md` (route, entry points, demo isolation, sample price rule), per the constitution's documentation rule.
- [ ] T049 Performance pass per [quickstart.md](quickstart.md) §4 on `/help/digidollar`: 4× CPU slowdown, ≥ 55 fps for every animation, no long task over 100 ms, readable in under 2 s (SC-007). Fix any regressions in `src/DigiByte.Web/wwwroot/css/app.css` or the guide components (for example, drop `will-change` overuse or batch player re-renders).
- [X] T050 Accessibility pass on `src/DigiByte.Web/Pages/DigiDollarGuide.razor` and `Components/DigiDollar/Guide/*`:
  - at 360 px, no sideways scroll;
  - a screen reader reads captions per step and figures once at their final value;
  - every control is labelled with a target of at least 44 px;
  - focus moves to a chapter heading on jump;
  - no information is given by colour alone (quickstart scenarios 15, 17, 18).
- [ ] T051 Offline and reduced-motion check: DevTools Offline plus reload `/help/digidollar` (everything works), then emulate `prefers-reduced-motion: reduce` (end states only; Play shows step 1; only Next advances) (quickstart scenarios 15, 16).
- [X] T052 Release values: set `DigiDollarGuideMath.SamplePriceMicroUsd` to the oracle price at release, rounded to 2 significant figures, and set `dd.guide.sample.month` in `en.json` and `es.json` to that month. Re-run `GuideMathTests` (invariant 9 must stay green).
- [ ] T053 Ask a fluent Spanish reviewer to read all `dd.guide.*`, `help.digidollar.*` and `baku.dd.tip.*` keys in `src/DigiByte.Web/wwwroot/locales/es.json`, and note the review in the PR description.
- [X] T054 Run the full validation:

  ```powershell
  dotnet build
  dotnet test tests/DigiByte.Wallet.Tests
  ```

  Then walk through every scenario in [quickstart.md](quickstart.md) §3.

**Deferred (not in this list)**: FR-024, the optional "Use today's price" (P3). It would need `DdOracleFeed` inside the guide, which T007 forbids. If it is wanted later, add it as a separate change: the page passes a price snapshot down as a parameter, and the isolation test allows only that read-only path.

---

## Dependencies & Execution Order

### Phase dependencies

- **Setup (Phase 1)**: none.
- **Foundational (Phase 2)**: needs Setup, and blocks all stories.
  - Tests T004–T008 come first and run in parallel.
  - T009, T010, T011 and T012 then run in parallel.
  - T013 → T014 → T016; T015 needs T009 and T013; T018 needs T010 and T017; T019 needs T011 and T017.
- **US1 (Phase 3)**: needs Phase 2.
- **US2 (Phase 4), US3 (Phase 5), US4 (Phase 6), US5 (Phase 7)**: need Phase 2 and the page shell (T018). They do not depend on each other. Each adds its own chapter component and mounts it in `DigiDollarGuide.razor`, so the mount edits are serialised on that one file.
- **US6 (Phase 8)**: needs Phase 2. T047 needs the demos and calculator it routes into (US2–US4), and T044's links work at any point because they land on the chapter even before its demo exists.
- **Polish (Phase 9)**: after the stories chosen for the release.

### User story independence

| Story | Can ship alone? | Needs |
|---|---|---|
| US1 | Yes (MVP shell plus basics, questions and Help topic) | Phase 2 |
| US2 | Yes, inside the shell | Phase 2 (T014 and T015 for the real components) |
| US3 | Yes, inside the shell | Phase 2 (T009) |
| US4 | Yes, inside the shell | Phase 2 (T009, T019) |
| US5 | Yes, inside the shell | Phase 2 |
| US6 | Yes (links land on chapters) | Phase 2 (T010) |

### Within each story

Tests before implementation; services before components; the component before mounting it in the page; the locale keys in the same task or the task right after.

---

## Parallel Examples

### Phase 2 tests (all different files)

```text
T004 GuideMathTests.cs
T005 GuideRoutesTests.cs
T006 GuideDemoScriptTests.cs
T007 GuideIsolationTests.cs
T008 GuideAvailabilityTests.cs
```

### Phase 2 services (after the tests fail)

```text
T009 DigiDollarGuideMath.cs
T010 DigiDollarGuideRoutes.cs
T011 DigiDollarGuideDemo.cs
T012 DigiDollarGuideAvailability.cs
T017 dom-helpers.js
```

### User Story 1

```text
T020 DdGuideHero.razor
T021 DdGuideChapterBar.razor
```

### Across stories, once Phase 2 is done

```text
US2: T027 DdGuideMintDemo.razor
US3: T031 GuideCalculatorTests.cs → T032 → T033 DdGuideCalculator.razor
US4: T036 DdGuideRedeemDemo.razor
US5: T039 DdGuideVaultTimeline.razor
US6: T041 GuideOfferTests.cs → T042 → T043 DdGuideOfferCard.razor
```

The mount tasks (T029, T034, T037, T040, T047) all edit `Pages/DigiDollarGuide.razor`: run them one at a time.

---

## Implementation Strategy

### MVP first (P1: US1 + US2 + US3)

1. Phase 1 Setup → Phase 2 Foundational (all tests green, existing mint tests unchanged).
2. US1: the page, Help topic, basics, questions and banner. **Validate** quickstart scenarios 1, 2 and 12.
3. US2: the mint demo. **Validate** scenarios 3–5 and 14.
4. US3: the numbers chapter. **Validate** scenario 6.
5. Release candidate for P1: run T049–T054 for the chapters that exist.

### Incremental delivery

6. US4 (redeem demo) → scenario 7.
7. US5 (vault timeline) → scenario 8.
8. US6 (in-context links and the offer) → scenarios 9–11.
9. A final polish pass (Phase 9) across everything.

---

## Notes

- Commit with Conventional Commits, for example `feat(web): DigiDollar guide page shell`, `test(web): guide math agrees with Core calculators`, `docs: DigiDollar guide in PROCESS_FLOWS`.
- No change to `DigiByte.Crypto` or `DigiByte.Wallet` source. If one becomes necessary, the constitution's Principle III (tests in the same PR) applies.
- If the real mint or redeem screens change later, update the matching demo step and caption in the same PR (spec assumption "Visual consistency").
