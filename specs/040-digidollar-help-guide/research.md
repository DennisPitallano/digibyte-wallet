# Research: DigiDollar Guide Page (spec 040)

Every decision below was checked against the code on `feat/digidollar-mint-for-everyone` (2026-12-11).

## R1. The emergency-rule (ERR) formula: correction to the spec

- **Finding**: `EmergencyBurnCalculator` (`src/DigiByte.Crypto/DigiDollar/Calculators.cs`) does not divide by system health. It maps health to a stepped emergency ratio: ≥ 100% → 100% (no emergency); 95–99% → 95%; 90–94% → 90%; 85–89% → 85%; below 85% → 80%. The required burn is `ceil(principal × 10000 / ratioBps)`, so it is at most 125%. The real Redeem review (`DdRedeemPricing.razor`) already shows `DD = principal ÷ ratio%`.
- **Decision**: the spec's "minted ÷ system health" was wrong whenever health is between 80% and 100% (at 97% health it gives $103.09; Core requires $105.27). Story 4 scenario 3 and FR-010 are corrected to the band table, and examples at 97% and 80% are added. The guide computes both through `EmergencyBurnCalculator.Required`.
- **Alternatives**: keep the simple wording as an approximation. Rejected: FR-018 requires exact agreement, and users would see a different figure on the real review.

## R2. Where the guide's numbers come from

- **Decision**: a new pure static class `DigiDollarGuideMath` in `DigiByte.Web/Services` composes the existing calculators:
  - `CollateralCalculator.FactorBps`, `EffectiveRatio`, `RequiredSats` and `WithWalletMargin`;
  - `EmergencyBurnCalculator.RatioBps`, `Required` and `Cap`;
  - `DigiDollarConsensus.AllTiers`, `UnlockHeight` and `MinDdTxFee`.

  It returns worked-example records with every intermediate line (see [contracts/guide-math.md](contracts/guide-math.md)).
- **Rationale**: Principle IV (rules live once, in the lowest layer). It guarantees FR-018 because the guide and the Review screen run the same arithmetic, including Core's ceilings and the 1% floor margin. The mint fee in examples is `MinDdTxFee` (0.1 DGB), which is what `MintFee` returns for any normal mint. The redeem fee is described as a size-based rate of 0.35 DGB/kB with a 0.1 DGB floor (`MinDdFeeRate`), and the sample shows 0.1 DGB.
- **Alternatives**: hard-code the tables in locale text. Rejected, because it would drift. Moving the composition into `DigiByte.Wallet`: unnecessary, because it is presentation-only, and Web services are already tested from `DigiByte.Wallet.Tests`.

## R3. Route and access without a wallet

- **Decision**: the page is `Pages/DigiDollarGuide.razor` at `@page "/help/digidollar"`, with no `AuthGuard` and no `DigiDollarRouteGuard`, mirroring `Pages/MultisigGuide.razor`. Add it to `MainLayout.HiddenNavPaths`. Deep links use query parameters `ch` (chapter), `step` (demonstration step) and `from` (return path). `from` is accepted only through `UnlockGate.SafeReturnPath`, so it is never an open redirect.
- **Real actions (FR-012a)**: "Mint for real" navigates to `/digidollar/mint` and "See my vaults" to `/digidollar/vaults`. Those pages already sit inside `AuthGuard`, which sends a locked wallet to `/unlock?returnUrl=…` and no wallet to `/welcome`. So the required flow needs no new routing code.
- **Returning to Mint (FR-005)**: `DigiDollarMintViewModel` is scoped (one instance for the app's lifetime in WASM). `DigiDollarMint.OnInitializedAsync` keeps the draft unless it is empty, finished or the trial mode changed. The page reads `?step=amount|lock|review`. So `from=/digidollar/mint?step=review` restores the step and values with no change to the mint page. The existing quote-expiry handling ("Get a fresh price") covers a price that went stale while the user was reading.

## R4. Reusing the real visuals (FR-006)

- **Finding**: there are two groups of components.
  - **Purely presentational** (parameters only): `DdVaultDoor`, `DdSealingSteps`, `DdStepBar`, `DdTimeLockBar`, `DdCoinBurst`. These are reused as is.
  - **Bound to live objects**: `DdTierPicker`, `DdQuoteRing` and `DdMintPricing` take `DigiDollarMintViewModel`, whose constructor needs the mint service and the node API. `DdMintPricing` also renders `DdOracleCard`, which reads the live oracle feed. `DdRedeemPricing` takes a `PreparedRedeem` record (plain data) and uses `DigiDollarViewModel` only for formatting.
- **Decision**: introduce a read-only interface `IDdMintDisplay` (see [contracts/mint-display.md](contracts/mint-display.md)) with exactly the members those three components read. `DigiDollarMintViewModel` implements it with no behaviour change, and the components' `Vm` parameter type changes to the interface. The guide supplies `DemoMintDisplay`, an in-memory implementation built from `DigiDollarGuideMath`. `DdMintPricing` gets a `Demo` flag that replaces the live oracle card with a "Sample price, [month year]" line. `DdRedeemPricing` is reused with a sample `PreparedRedeem` (empty input lists, sample health).
- **Alternatives**:
  - Copy the markup into guide-only look-alikes. Rejected: it drifts the moment the real screens change, which is what the spec's visual-consistency assumption warns about.
  - Construct a real `DigiDollarMintViewModel` with stub services. Rejected: it puts transaction-capable types into the guide and weakens FR-008.

## R5. Proving the demonstrations cannot transact (FR-008)

- **Decision**: there are two layers of protection.
  - **By construction**: guide components live in `DigiByte.Web.Components.DigiDollar.Guide`. Demo data comes only from `DigiDollarGuideMath` and `DigiDollarGuideDemo`, which have no service dependencies. The demo slide-to-confirm is a guide-local look-alike that copies the styles of `Components/Shared/SlideToConfirm.razor` but has no confirm callback; the real `SlideToConfirm` is never rendered in the guide.
  - **By test**: `GuideIsolationTests` reflects over every component in that namespace, plus `DigiDollarGuide`, and fails if any `[Inject]` property is one of: `IDigiDollarMintService`, `IDigiDollarNodeApi`, `IDigiDollarService`, `IDdFeeSource`, `IDdSessionProvider`, `DigiDollarMintViewModel`, `WalletService`, `DigiDollarMintSwitch`, `DdOracleFeed` and `HttpClient`. The only storage the guide may write is through `DigiDollarGuideOffer`. Allowed injections are `LocalizationService`, `NavigationManager`, `IJSRuntime` (animation and observer helpers), `DigiDollarViewModel` (formatting only), `DigiDollarFeatureFlag`, `AppState`, `IGuideWalletPresence` and `DigiDollarGuideOffer`. Razor `@inject` compiles to `[Inject]` properties, so this is checkable.
- **Quickstart check**: the network panel shows no request while demonstrations and the calculator run (FR-024 off).

## R6. Animation technique and performance (SC-007)

- **Decision**: animations are CSS keyframes and transitions in `wwwroot/css/app.css` under `.dd-guide-*`.
  - Only `transform` and `opacity` are animated; no layout properties.
  - Inline SVG, the same as the vault door.
  - Figures count up with the existing `domHelpers.countUp`, which already skips animation under reduced motion and renders the final text first.
  - A small `domHelpers.guideObserve` uses `IntersectionObserver`. It sets the active chapter for the chapter bar (scroll-spy), and it adds `.is-playing` only to the chapter on screen, so off-screen animations never run.
  - Each `@media (prefers-reduced-motion: reduce)` block shows end states.
- **Rationale**: compositor-only properties keep 55+ fps under 4× CPU slowdown. Keeping the C# player to one state change per step (≥ 5 s apart) keeps Blazor re-renders far below the 100 ms long-task limit. No library is needed, so CSP is unchanged.
- **Alternatives**: Lottie or a JS animation library. Rejected: a third-party asset, CSP review, bundle weight, and it would not reuse the real components.

## R7. Demonstration player timing (FR-007a)

- **Decision**: each demo script is an ordered list of steps, each with a duration. The mint durations are 8 + 10 + 12 + 6 + 14 + 10 s = 60 s. The redeem durations are 8 + 12 + 6 + 11 + 8 s = 45 s. Every step is at least 5 s.
- The player is a C# state machine: Idle → Playing ↔ Paused → Ended. A single cancellable `Task.Delay` advances to the next step.
- Pointer-down, wheel or scroll on the caption pauses it (through a JS observer calling back into .NET). Next and Back cancel the timer and move one step.
- Under reduced motion, Play shows the first step and only Next advances.
- Deep links (`?ch=mint&step=review`) open the player paused on that step.
- **Tests**: script order equals the real `MintStep` order plus Confirm; totals are within ±10 s; there is no step under 5 s; the transitions are covered.

## R8. Sample price (FR-016a)

- **Decision**: a single constant `DigiDollarGuideMath.SamplePriceMicroUsd` and a label month key `dd.guide.sample.month`. Both are set in the implementation PR from the oracle's price at that time, rounded to two significant figures. It is used everywhere: demonstrations, worked example, and calculator default. It changes only with a code change. A test asserts the worked example equals `CollateralCalculator` output at that constant, so updating it cannot break the agreement.
- **Alternatives**: read the price at run time (rejected: that is FR-024, which is optional and can fail offline). $0.01 (rejected in clarification).

## R9. One-time first-mint offer (FR-005a)

- **Decision**: `DigiDollarGuideOffer` stores a localStorage key `dgb-dd-guide-offer` (`"watched"` or `"skipped"`), following `AppState`'s existing localStorage pattern. It is per device, not per wallet, matching "on this device" in Story 6.
- `DigiDollarMint` shows `DdGuideOfferCard` above the Amount step when the key is absent and the mint is not a trial. The card is non-modal, so the amount field stays usable. Watch sets the key and navigates to `/help/digidollar?ch=mint&from=/digidollar/mint?step=amount`. Skip sets the key and hides the card.
- If storage fails (private mode), the card does not show, rather than showing every time.

## R10. Availability banner and real-action states (FR-003a, FR-012)

- **Decision**: the guide evaluates availability without needing a wallet.
  - `off` when `DigiDollarFlags.ViewEnabled` is false or `DigiDollarVisibility.IsSupportedNetwork(network)` is false. This shows the "isn't available in this wallet yet" banner and hides the real actions.
  - Otherwise, "Mint for real" is hidden with a "Minting is paused" note when `DigiDollarFeatureFlag.MintEnabled` is false (the release switch, read at startup). The Labs mint switch is not read: doing so would need the mint service, so Labs-only users see "paused" in the guide but can still open Mint from the DigiDollar screen.
  - When a wallet is unlocked and its kind is not `Seed`, the guide shows the "needs a recovery-phrase wallet" note instead.
  - Otherwise both actions are shown.
- The state is evaluated once when the page opens: the switches are read at app startup and don't change during a session, so a change shows after the next reload.
- These reads use only public flags and the network mode, never wallet contents.

## R11. Help topic, search and localisation (FR-003, FR-022)

- **Decision**: add a `digidollar` entry to `Help.razor`'s `sections` with 5–6 Q&As. Help search already matches titles, subtitles, questions and answers, so the answers carry the search terms (mint, redeem, vault, collateral, lock, and the Spanish acuñar, canjear, bóveda, garantía, bloqueo). The `Inline` link colour map gains `/help/digidollar`.
- All guide text goes under the `dd.guide.*` and `help.digidollar.*` keys in `en.json` and `es.json`. The existing `LocaleFilesTests` already fails on missing or extra keys between languages, which covers SC-008.
- Numbers use `DigiDollarViewModel.Culture`, the same as the real screens.
- The Spanish copy needs a fluent review before release (a release checklist item, not a code gate).

## R12. Documentation and performance measurement

- **Docs**: add a "DigiDollar guide and in-context help" subsection to `docs/PROCESS_FLOWS.md` in the same PR, as the constitution's Documentation rule requires.
- **Measuring SC-007**: Chrome DevTools Performance panel with "4× slowdown" CPU throttling, on `/help/digidollar` with each demonstration played through.
  - Frame rate is checked with the FPS meter and the Frames track.
  - Long tasks are checked with a `PerformanceObserver({ type: 'longtask' })` snippet that logs any task over 100 ms.
  - Time to readable is checked from navigation start to the first chapter text being painted, with the app already loaded.

  The steps are in [quickstart.md](quickstart.md).
