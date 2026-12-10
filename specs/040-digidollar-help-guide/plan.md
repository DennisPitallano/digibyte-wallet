# Implementation Plan: DigiDollar Guide Page (Animated Mint & Redeem Walkthrough)

**Branch**: `040-digidollar-help-guide` | **Date**: 2026-12-11 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/040-digidollar-help-guide/spec.md`

## Summary

Add a dedicated, animated DigiDollar guide at `/help/digidollar`. It works without a wallet and has six chapters: basics, a mint demonstration, the computation with an interactive calculator, a vault timeline, a redeem demonstration with an emergency-rule variant, and questions. The Help page gets a DigiDollar topic that links to it. The Mint steps and the Redeem review get "How is this calculated?" links that open the matching chapter and step. The first time the Mint flow opens, it offers the demonstration once.

Technical approach:

- **Math.** Every figure comes from the consensus code the real flows already use (`CollateralCalculator`, `EmergencyBurnCalculator`, `DigiDollarConsensus` in `DigiByte.Crypto`). A pure `DigiDollarGuideMath` service in `DigiByte.Web/Services` composes them into worked examples, so the guide cannot drift from the Review screens (FR-018).
- **Visuals.** Demonstrations reuse the real presentational components (vault door, sealing checklist, step bar, time-lock bar, coin burst). The four components bound to the live mint view model are switched to a small read-only interface. The real view model implements it unchanged, and an in-memory demo model implements it with sample data. Nothing in the guide can reach the mint, redeem or node services (FR-008), and a reflection test enforces this.
- **Animation.** CSS keyframes in `app.css` (transform and opacity only), driven by a small C# step player. Every animation has a `prefers-reduced-motion` end state.

While planning I found that the spec's emergency-rule formula ("minted ÷ system health") did not match Core. Core uses stepped bands. The spec is corrected (FR-010, Story 4); see [research.md](research.md) R1.

## Technical Context

**Language/Version**: C# (SDK default) / .NET 10 (`net10.0`) (Blazor WebAssembly PWA), Razor components, plain JavaScript helpers, CSS (Tailwind build plus `wwwroot/css/app.css`)

**Primary Dependencies**: existing only: `DigiByte.Crypto` (DigiDollar calculators and consensus table), `DigiByte.Web` services (`LocalizationService`, `DigiDollarViewModel` for formatting, `DigiDollarFeatureFlag`, `AppState`/localStorage, `WalletService` only through the read-only `IGuideWalletPresence`), existing DigiDollar components. No new packages, no third-party animation library (CSP: self-hosted only).

**Storage**: one localStorage key per device for the one-time first-mint offer (`dgb-dd-guide-offer`). No other persisted data.

**Testing**: xUnit in `tests/DigiByte.Wallet.Tests` (it already references `DigiByte.Web`). Guide math (agreement with the Crypto calculators, worked examples, ERR bands), demo script timing, route and query parsing, the offer flag, locale key parity (existing `LocaleFilesTests`), and a reflection test that guide components inject no transaction or node service. Manual quickstart for visuals, reduced motion and performance.

**Target Platform**: modern mobile and desktop browsers running the installed or browser PWA; offline-capable via the existing service worker.

**Project Type**: web application (static Blazor WASM client); no backend change.

**Performance Goals**: SC-007: ≥ 55 fps for every guide animation with 4× CPU slowdown; no main-thread task > 100 ms; guide readable < 2 s after app load.

**Constraints**: works with no wallet and no connection; no network request from the guide (FR-024 live price deferred); `prefers-reduced-motion` respected everywhere; 360 px width; English and Spanish; strict CSP unchanged.

**Scale/Scope**: 1 new page, ~8 new guide components, 7 new service files (math, routes, demo, calculator, availability, offer, demo mint display) plus 1 interface, 3 existing components re-typed to that interface (`DdRedeemPricing` reused as is), 4 existing pages plus the nav menu touched (Help, DigiDollar hub, Mint, Redeem; `NavMenu`), ~250 new locale keys per language.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle / rule | Applies? | Assessment |
|---|---|---|
| I. Self-custody | Yes (read-only) | The guide reads no keys, seeds or wallet data and sends nothing. **Pass** |
| II. In-browser cryptography | No new crypto | No signing path is touched; the guide only calls pure calculators. **Pass** |
| III. Test-first for Crypto & Wallet | Indirect | No change to `DigiByte.Crypto` or `DigiByte.Wallet`. The new pure guide math and demo player still get tests first in `DigiByte.Wallet.Tests` (agreement with Core's calculators, ERR bands, rounding, timing). **Pass** |
| IV. Boundary discipline | Yes | Collateral, burn and fee rules stay in `DigiByte.Crypto` and are called, not copied. Guide composition lives in `DigiByte.Web`. No new reference direction. **Pass** |
| V. Resilience & graceful degradation | Yes | No backend dependency, fully offline. The optional live price (FR-024) is deferred, so the guide has no live dependency at all. **Pass** |
| CSP / self-hosted assets | Yes | CSS keyframes and inline SVG only; no CDN, no new `connect-src`. **Pass** |
| Secret hygiene | Yes | Only a non-secret "offer seen" flag in localStorage. **Pass** |
| Conventional commits, build and test gates | Yes | `feat(web):` / `docs:` commits; `dotnet build` and `dotnet test` on Wallet.Tests. **Pass** |
| Documentation rule | Yes | A user-visible behaviour change, so `docs/PROCESS_FLOWS.md` (DigiDollar section) gains a "Guide and in-context help" entry in the same PR. **Pass (planned task)** |

No violations, so Complexity Tracking stays empty.

## Project Structure

### Documentation (this feature)

```text
specs/040-digidollar-help-guide/
├── plan.md              # This file
├── research.md          # Phase 0: decisions R1–R12
├── data-model.md        # Phase 1: guide entities and state
├── quickstart.md        # Phase 1: how to validate end to end
├── contracts/
│   ├── guide-routes.md       # URLs, query parameters, entry and exit points
│   ├── guide-math.md         # DigiDollarGuideMath API and invariants
│   └── mint-display.md       # IDdMintDisplay interface shared by real and demo mint
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks, not created here)
```

### Source Code (repository root)

```text
src/DigiByte.Web/
├── Pages/
│   ├── DigiDollarGuide.razor              # NEW  /help/digidollar: hero, chapter bar, six chapters, banner
│   ├── Help.razor                         # EDIT DigiDollar topic + link; link colour for /help/digidollar
│   ├── DigiDollar.razor                   # EDIT "How DigiDollar works" entry; mascot tip text
│   ├── DigiDollarMint.razor               # EDIT per-step "How is this calculated?" links; one-time offer card
│   └── DigiDollarRedeem.razor             # EDIT review-step help link
├── Components/DigiDollar/
│   ├── Guide/                             # NEW  everything below is demo-only, injects no tx/node service
│   │   ├── DdGuideHero.razor              #      coins → vault → DigiDollar intro animation
│   │   ├── DdGuideChapterBar.razor        #      sticky chapter tabs, scroll-spy
│   │   ├── DdGuidePlayer.razor            #      Play/Pause/Next/Back/Replay + caption + "Demo" label
│   │   ├── DdGuideMintDemo.razor          #      Amount → Lock → Review → Confirm → Sealing → Success
│   │   ├── DdGuideRedeemDemo.razor        #      Ready → Review → Confirm → Opening → Done (+ emergency)
│   │   ├── DdGuideCalculator.razor        #      formula build-up, controls, tier table, health gauge, timeline
│   │   ├── DdGuideVaultTimeline.razor     #      vault states on a scrubbable timeline
│   │   └── DdGuideOfferCard.razor         #      one-time "Watch a 1-minute demo" card
│   ├── DdTierPicker.razor                 # EDIT Vm type → IDdMintDisplay
│   ├── DdQuoteRing.razor                  # EDIT Vm type → IDdMintDisplay
│   ├── DdMintPricing.razor                # EDIT Vm type → IDdMintDisplay; hide oracle card when Demo
│   └── DdRedeemPricing.razor              #      reused as is with a sample PreparedRedeem
├── Services/
│   ├── IDdMintDisplay.cs                  # NEW  read-only view of a mint for display components
│   ├── DigiDollarMintViewModel.cs         # EDIT implements IDdMintDisplay (no behaviour change)
│   ├── DemoMintDisplay.cs                 # NEW  sample IDdMintDisplay, no services
│   ├── DigiDollarGuideMath.cs             # NEW  pure: worked examples from Crypto calculators
│   ├── DigiDollarGuideDemo.cs             # NEW  demo scripts, timings, DemoPlayer
│   ├── DigiDollarGuideCalculator.cs       # NEW  calculator inputs and steps
│   ├── DigiDollarGuideAvailability.cs     # NEW  Off/MintPaused/NeedsSeedWallet/Available + IGuideWalletPresence
│   ├── DigiDollarGuideRoutes.cs           # NEW  chapter/step/from parsing + link builders (SafeReturnPath)
│   └── DigiDollarGuideOffer.cs            # NEW  one-time offer flag (localStorage)
├── Layout/MainLayout.razor                # EDIT add /help/digidollar to HiddenNavPaths
├── Program.cs                             # EDIT register guide services
├── wwwroot/css/app.css                    # EDIT .dd-guide-* keyframes + reduced-motion blocks
├── wwwroot/js/dom-helpers.js              # EDIT scroll-spy + caption pause observers (no deps)
└── wwwroot/locales/{en,es}.json           # EDIT dd.guide.*, help.digidollar.* keys

tests/DigiByte.Wallet.Tests/DigiDollarGuide/   # NEW
├── GuideMathTests.cs           # agreement with CollateralCalculator/EmergencyBurnCalculator, examples, bands
├── GuideDemoScriptTests.cs     # step order matches real screens, 60 s/45 s ±10, ≥ 5 s per step
├── GuideRoutesTests.cs         # chapter/step parsing, unsafe "from" rejected, link per mint/redeem step
├── GuideAvailabilityTests.cs   # availability states from flags, network and wallet kind
├── GuideCalculatorTests.cs     # input ranges, steps, changed-line tracking
├── GuideOfferTests.cs          # shown once, never after Watch or Skip
└── GuideIsolationTests.cs      # reflection: guide components inject no mint/redeem/node/wallet-write service

docs/PROCESS_FLOWS.md                      # EDIT DigiDollar: guide and in-context help
```

**Structure Decision**: a client-only change in `DigiByte.Web`, following the existing multisig guide pattern (`Pages/MultisigGuide.razor` at `/help/multisig`, no `AuthGuard`). Guide-only components sit in `Components/DigiDollar/Guide/` so the isolation test can target one namespace. Logic is in plain C# services under `Services/` and tested from `DigiByte.Wallet.Tests`, the same way `DigiDollarMintViewModel` and the hub routes are tested today.

## Phase summary

- **Phase 0** ([research.md](research.md)): 12 decisions, covering the ERR formula correction, routing without a wallet, reusing the components, demo isolation, animation and performance, the player timing model, the sample price, the offer storage, availability states, i18n and search, the docs rule, and the performance measurement method. No NEEDS CLARIFICATION remains.
- **Phase 1**: [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md).

## Constitution Check (post-design)

Re-checked after Phase 1. The design adds no dependency, no backend call, no secret and no CSP change. Real-flow components change only their parameter type (to an interface the real view model already satisfies), so mint and redeem behaviour is unchanged; the existing mint tests keep passing. All gates **Pass**.

## Complexity Tracking

None.
