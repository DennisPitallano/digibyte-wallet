# Data Model: DigiDollar Guide Page (spec 040)

All entities live in memory in the browser. The only persisted value is the offer flag (`GuideOffer`). Amounts use the same units as the real flows: DigiDollar in **cents**, DGB in **sats**, the price in **micro-USD per DGB**, and health in **percent**.

Spec Key Entities map to these names: **DigiDollar guide page** → `GuideChapter` and `GuideLink`; **Demonstration** → `DemoScript`, `DemoStep` and `DemoPlayer`; **Calculator** → `CalculatorInputs` (and `MintWorkedExample`); **Worked example** → `MintWorkedExample` and `RedeemWorkedExample`; **Vault timeline** → `VaultTimelineStage`; **Reference values** → the Crypto consensus tables, read through `DigiDollarGuideMath`.

## GuideChapter (enum)

`Basics`, `Mint`, `Numbers`, `Vault`, `Redeem`, `Questions`, in this order (FR-001).

| Field | Notes |
|---|---|
| Query key | `basics`, `mint`, `numbers`, `vault`, `redeem`, `questions`; an unknown or absent value opens at the top |
| Anchor id | `dd-guide-{key}`, the scroll and focus target for the chapter bar and deep links |

## GuideLink

A parsed `/help/digidollar` address (see [contracts/guide-routes.md](contracts/guide-routes.md)).

| Field | Type | Rule |
|---|---|---|
| Chapter | `GuideChapter?` | from `ch`; null means the top of the page |
| Step | `string?` | from `step`; kept only if it names a step of that chapter's demonstration |
| ReturnPath | `string?` | from `from`; kept only if `UnlockGate.SafeReturnPath` accepts it, otherwise null (Back then goes to `/help`) |

## DemoScript / DemoStep

| Field | Type | Rule |
|---|---|---|
| Script.Kind | `Mint` \| `RedeemNormal` \| `RedeemEmergency` | |
| Script.Steps | `DemoStep[]` | Mint: `amount`, `lock`, `review`, `confirm`, `sealing`, `success`. Redeem: `ready`, `review`, `confirm`, `opening`, `done` |
| Step.Id | `string` | stable; used in `?step=` |
| Step.Duration | `TimeSpan` | ≥ 5 s each; mint total 60 s ± 10, redeem total 45 s ± 10 (FR-007a) |
| Step.ScreenNameKey | locale key | the real screen's own title key, so names match (FR-007) |
| Step.CaptionKey | locale key | `dd.guide.{script}.{step}.caption` |

## DemoPlayer (state)

| State | Enters on | Leaves on |
|---|---|---|
| `Idle` | page load; deep link without a step | Play → `Playing` |
| `Playing` | Play, Replay | step timer → next step; last step ends → `Ended`; caption touch/scroll or Pause → `Paused`; Next/Back → stays `Playing` on the new step with a fresh timer |
| `Paused` | Pause, caption interaction, deep link with a step | Play → `Playing`; Next/Back → `Paused` on the new step |
| `Ended` | last step's timer | Replay → `Playing` from step 1; Back → `Paused` |

With reduced motion on, `Playing` never starts a timer; only Next advances.

| Field | Type |
|---|---|
| Script | `DemoScript` |
| Index | `int` (0 … Steps−1) |
| State | as above |
| Remaining | `TimeSpan` of the current step when paused, so Play resumes instead of restarting the step |

## DemoMintDisplay : IDdMintDisplay

An in-memory sample mint for the real display components (see [contracts/mint-display.md](contracts/mint-display.md)).

| Field | Value |
|---|---|
| AmountCents | 10,000 ($100) by default; the Lock step of the demonstration can change the tier only |
| Tier | 4 (1 year, 300%) by default; any of 1–9 when the user picks a tile (FR-009) |
| Trial | false |
| AvailableSats | null (hides the "you have" line: demos never show the user's balance) |
| Quote | a `MintQuote` built from `DigiDollarGuideMath.Mint(...)` at the sample price, health 150%, sample tip height |
| QuoteLeft / QuoteExpired | driven by the player during the Review step only: the full `QuoteLife` (60 s) down to 0 at 5× speed over the 12 s step; `QuoteExpired` stays false, so the demo never shows "Get a fresh price" |
| Culture | `DigiDollarViewModel.Culture` |
| IsDemo | true |

## Sample redeem

These are `PreparedRedeem` values used only for display.

| Field | Normal | Emergency |
|---|---|---|
| Health | 150 | 80 (with the band table showing 97 → $105.27 as a second example) |
| ErrRatioBps | 10000 | `EmergencyBurnCalculator.RatioBps(80)` = 8000 |
| RequiredBurnCents | 10,000 | `EmergencyBurnCalculator.Required(10_000, 80)` = 12,500 |
| BurnCents | = RequiredBurnCents | = RequiredBurnCents |
| Emergency | false | true |
| FeeSats | `DigiDollarConsensus.MinDdTxFee` (0.1 DGB) | same |
| CollateralReturnSats | the sample mint's `WalletSats` | same |
| DdChangeCents | 0 | 0 |
| DdInputs / FeeInputs | empty | empty |
| Vault / ComputedAtHeight | sample, non-matching any real vault | same |

## MintWorkedExample (output of `DigiDollarGuideMath.Mint`)

| Line | Field | Derivation (Crypto calculator) |
|---|---|---|
| 1 | AmountCents | input |
| 2 | Tier (LockBlocks, RatioPercent) | `DigiDollarConsensus.TierByIndex` |
| 3 | Health, FactorBps | input; `CollateralCalculator.FactorBps(health)` |
| 4 | EffectiveRatioPercent | `CollateralCalculator.EffectiveRatio(tier, health)` |
| 5 | PriceMicroUsd | input (sample) |
| 6 | MinimumSats | `CollateralCalculator.RequiredSats(cents, tier, health, price)` |
| 7 | WalletSats (with the 1% margin) | `CollateralCalculator.WithWalletMargin(MinimumSats)` |
| 8 | FeeSats | `DigiDollarConsensus.MinDdTxFee` |
| 9 | TotalSats | WalletSats + FeeSats |
| 10 | UnlockHeight, LockDays, BufferBlocks | `DigiDollarConsensus.UnlockHeight(sampleTip, tier)`; days at 15 s per block; 100 |

Validation: amount within 10,000–10,000,000 cents and tier 0–9. An out-of-range input returns `Invalid` with a reason key and no figures. Health outside 0–30000 gives `Invalid`, matching `EffectiveRatio` returning 0.

## RedeemWorkedExample (output of `DigiDollarGuideMath.Redeem`)

| Field | Derivation |
|---|---|
| PrincipalCents, Health | input |
| Emergency | Health < 100 |
| RatioBps | `EmergencyBurnCalculator.RatioBps(health)` |
| RequiredBurnCents | `EmergencyBurnCalculator.Required(principal, health)` |
| ExtraCents | RequiredBurnCents − PrincipalCents |
| CapCents | `EmergencyBurnCalculator.Cap(principal)` |
| FeeSats | `MinDdTxFee` (shown with the note "size-based, at least this") |

## CalculatorInputs

| Field | Range | Default |
|---|---|---|
| AmountCents | 10,000–10,000,000 (quick picks $100, $500, $1,000, $2,500 as on the real Amount step) | 10,000 |
| Tier | 1–9 (the trial is described, not selectable) | 4 |
| PriceMicroUsd | sample × 0.25 … × 4, in steps | `SamplePriceMicroUsd` |
| Health | 80–200% in steps covering every band edge (80, 85, 90, 95, 100, 110, 120, 150, 200) | 150 |
| Changed | which line changed last (drives the highlight) | none |

## VaultTimelineStage (enum)

`Confirming`, `Locked`, `Ready`, `Opening`, `Redeemed`, `Expired`. Each one maps to `DdVaultDoor` `State`/`Closing`/`Progress`, a state label key and one guidance sentence key (FR-011).

## GuideAvailability (computed)

| Value | Condition | Real actions |
|---|---|---|
| `Off` | `!flags.ViewEnabled` or the network is not mainnet/testnet | hidden, with the banner (FR-003a) |
| `MintPaused` | otherwise and `!DigiDollarFeatureFlag.MintEnabled` (release switch; Labs switch not read) | "Mint for real" replaced by a paused note; "See my vaults" shown |
| `NeedsSeedWallet` | an unlocked wallet whose kind ≠ Seed | both replaced by the recovery-phrase note |
| `Available` | otherwise (including no wallet or a locked wallet) | both shown; `AuthGuard` routes to welcome or unlock |

## GuideOffer (persisted)

| Field | Storage | Values |
|---|---|---|
| State | localStorage `dgb-dd-guide-offer` | absent (show once), `watched`, `skipped` |

Transitions: absent → `watched` (Watch) or `skipped` (Skip). There is no way back except clearing site data. A storage error is treated as "do not show".
