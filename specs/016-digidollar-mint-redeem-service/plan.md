# Implementation Plan: DigiDollar mint and redeem: wallet service and screens

**Branch**: `feature/016-digidollar-mint-redeem-service` | **Date**: 2026-12-07 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/016-digidollar-mint-redeem-service/spec.md`

## Summary

Give recovery-phrase wallets a way to mint and redeem DigiDollar, and redesign the DigiDollar area around it.

- **Service (`DigiByte.Wallet`).** A new `DigiDollarMintService` composes spec 015's pure pieces (`MintBuilder`, `RedeemBuilder`, `DigiDollarSigner`, `CollateralCalculator`, `EmergencyBurnCalculator`) with the wallet's existing seams: `IDigiDollarNodeApi` (three new reads), `IDdFeeSource` (DGB coins and change scripts), `IDdSessionProvider` (keys) and `DigiDollarStore` (encrypted local state). It quotes, selects coins (Core's 400-input cap), hands out owner keys under the 20-key gap rule, broadcasts, records mint attempts and pending redeems, reserves their coins, merges node vault reads with local attempts, and releases expired attempts only after a successful node read.
- **Screens (`DigiByte.Web`).** The DigiDollar page becomes a three-tab hub that ships to everyone. A three-step mint, vault detail and one-screen redeem sit behind a two-level switch: `DigiDollar:MintEnabled` in `appsettings.json`, or a per-wallet hidden labs toggle opened by tapping the version badge seven times. Vaults are drawn as a CSS safe door (`DdVaultDoor`) that follows the design canvas, with every animation stopped under reduced motion.
- **No node API code change expected.** The three node API reads already exist (spec 015). The regtest `node-api` container turns on its DigiDollar index (`DIGIDOLLAR_ENABLED=true` in `docker-compose.yml`), and any gap found there is fixed in `DigiByte.NodeApi` under its own tests (spec Assumptions). No new dependency.

## Technical Context

**Language/Version**: C# 13 on .NET 10 (`net10.0`); Blazor WebAssembly for the wallet UI.

**Primary Dependencies**: NBitcoin (already in `DigiByte.Crypto`), spec 015's `DigiByte.Crypto.DigiDollar` builders and calculators, Tailwind CSS plus the shared style layer `src/DigiByte.UI/wwwroot/css/ui.css`. No new package.

**Storage**: The existing encrypted IndexedDB store through `DigiDollarStore` (`DigiDollarState` per wallet and network) gains mint attempts, pending redeems, a vault cache, unlock reminders and the labs flag. Public data only (FR-032).

**Testing**: xUnit. Unit tests in `tests/DigiByte.Wallet.Tests` with the existing `DdTestDoubles` (stub node API, fee source, clock). End-to-end on the project's regtest node (`docker-compose.yml`, Core v9.26.7, mock oracle) driven through the node API, in a `Category=DdRegtest` class (gated by `DD_REGTEST=1`) run by the existing `digidollar-regtest` CI job (path filter widened). UI checked in the browser preview against the design canvas in both themes, both languages, phone and desktop widths.

**Target Platform**: The wallet PWA in modern mobile and desktop browsers (static WebAssembly host).

**Project Type**: Web application (Blazor WebAssembly client over a class library), with existing independent backend services.

**Performance Goals**: The hub paints from cache at once and refreshes in the background. A quote answers in under 2 seconds on a healthy node. A mint from confirm to broadcast takes under 3 seconds on a mid-range phone (signing included). Animations hold 60 fps and add at most 1.5 seconds beyond network time (FR-049).

**Constraints**: Keys never leave the device (constitution I, II). No third-party fallback for quotes, vaults or redeem figures (FR-030). Fees fixed by Core's policy (FR-014). Coins at most 400 per mint (Core's `MAX_TX_INPUTS`). Strict CSP unchanged: all CSS and fonts self-hosted. No mainnet transaction from any test (FR-034).

**Scale/Scope**: One wallet holds a handful to a few hundred vaults (owner-key reads in batches of 200). Five new screens (hub tabs, mint, vault, redeem, labs sheet), about 15 new components, about 120 new strings in English and Spanish.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-checked after Phase 1 design (below).*

| Principle | How this plan complies | Status |
|---|---|---|
| I. Self-custody | Owner keys, funding keys and signing stay in the wallet. The node API receives owner public keys (body only) and signed transactions, as DigiDollar sends already do. Collateral returns only to the wallet's own internal-chain address. | Pass |
| II. In-browser cryptography | All building and signing runs in WebAssembly through spec 015's pure builders and signer. Servers are public-chain relays; the node API's operator mint and redeem routes are never called. | Pass |
| III. Test-first for crypto and wallet logic | Every service path (quote, selection, owner-key gap, mint, attempt expiry, vault merge, redeem, requirement changed, each unavailability cause) gets unit tests written first in `DigiByte.Wallet.Tests`, with negative paths (wrong network, locked wallet, multisig, stale quote, 401 coins). Regtest end-to-end in CI. | Pass |
| IV. Boundary discipline | `DigiByte.Crypto` unchanged unless a test shows a builder gap. Service in `DigiByte.Wallet` (depends on Crypto only). Screens in `DigiByte.Web`. Node API unchanged. No inverted reference. | Pass |
| V. Resilience | Spec defines the degraded mode (FR-018, FR-030, FR-031, FR-038): the hub shows the node chip and banner, mint and redeem wait, DGB and DigiDollar send, receive and balances are untouched. | Pass |
| Security: CSP, secrets, address handling | No new origin; vault door is CSS only. No secret in logs or state. The service accepts no address from the user (collateral and change are the wallet's own). | Pass |

No violations, so Complexity Tracking is empty.

## Project Structure

### Documentation (this feature)

```text
specs/016-digidollar-mint-redeem-service/
├── plan.md              # This file
├── research.md          # Phase 0: decisions R1–R12
├── data-model.md        # Phase 1: entities, states, storage
├── quickstart.md        # Phase 1: how to prove it works
├── contracts/
│   ├── mint-service.md        # IDigiDollarMintService: calls, results, refusals
│   ├── node-api-client.md     # The three node API reads as the wallet calls them
│   └── screens-and-switch.md  # Routes, tabs, the two-level switch, labs gesture
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
src/DigiByte.Wallet/
├── Models/
│   ├── DigiDollarModels.cs           # DigiDollarState: + MintAttempts, PendingRedeems, VaultCache, Reminders, LabsMintEnabled
│   └── DigiDollarMintModels.cs       # NEW: quote, attempt, vault view, prepared redeem, result and refusal types
└── Services/
    ├── IDigiDollarNodeApi.cs          # + GetCollateralEstimateAsync, GetVaultsByOwnerAsync, GetRedeemNeedsAsync
    ├── DigiDollarNodeApiClient.cs     # + the three reads; 503 causes mapped (contracts/node-api-client.md)
    ├── EsploraDigiDollarApi.cs        # + the three reads answer "no node for this network"
    ├── OracleEnrichedDigiDollarApi.cs # + pass-through
    ├── IDdFeeSource.cs                # + GetFreshInternalScriptsAsync(count) for redeem collateral and change
    └── DigiDollarMint/                # NEW
        ├── IDigiDollarMintService.cs
        ├── DigiDollarMintService.cs   # orchestration, gate, persistence
        ├── MintCoinSelector.cs        # largest first, confirmed, unreserved, ≤ 400 inputs
        ├── OwnerKeyAllocator.cs       # next external DD key under the 20-key gap rule
        ├── VaultTracker.cs            # node reads + local attempts → wallet vault list; restore search
        ├── MintAttemptWatcher.cs      # window, rebroadcast once, double-spend, release
        ├── RedeemPlanner.cs           # redeem-needs check, DD and fee selection, requirement changed
        └── MintUnavailable.cs         # node failures → one cause enum

src/DigiByte.Web/
├── Services/
│   ├── DigiDollarFeatureFlag.cs      # + MintEnabled (DigiDollar:MintEnabled)
│   ├── DigiDollarMintSwitch.cs       # NEW: release setting OR this wallet's labs flag; vaults always visible
│   └── DigiDollarMintViewModel.cs    # NEW: screen state over IDigiDollarMintService
├── Pages/
│   ├── DigiDollar.razor              # REWRITTEN: hub with Overview / Vaults / Activity tabs
│   ├── DigiDollarMint.razor          # NEW: /digidollar/mint (Amount → Lock → Review → sealing → done)
│   ├── DigiDollarVault.razor         # NEW: /digidollar/vaults/{txid}/{vout}
│   └── DigiDollarRedeem.razor        # NEW: /digidollar/vaults/{txid}/{vout}/redeem
├── Components/DigiDollar/            # NEW components
│   ├── DdHubTabs.razor  DdNodeChip.razor  DdNodeBanner.razor  DdBalanceHero.razor  DdActionRow.razor
│   ├── DdVaultDoor.razor  DdVaultCard.razor  DdVaultRow.razor  DdTimeLockBar.razor
│   ├── DdTierPicker.razor  DdQuoteRing.razor  DdStepBar.razor  DdSealingSteps.razor  DdCoinBurst.razor
│   ├── DdUnlockReminder.razor  DdSkeleton.razor
│   └── LabsSheet.razor               # hidden labs toggle (Settings)
├── Components/Shared/VersionBadge.razor  # + seven-tap gesture opens LabsSheet
├── wwwroot/css/app.css               # + dd-vault keyframes and classes (wallet-only), reduced-motion rules
├── wwwroot/locales/en.json, es.json  # + dd.hub.*, dd.mint.*, dd.vault.*, dd.redeem.*, labs.*
└── wwwroot/appsettings.json          # + "DigiDollar": { "MintEnabled": false }

tests/DigiByte.Wallet.Tests/
├── DdTestDoubles.cs                  # + stub reads for estimate, vaults, redeem-needs
└── DigiDollarMint/                   # NEW: unit suites per class + MintRedeemRegtestTests (Category=DdRegtest)

.github/workflows/digidollar-regtest.yml  # path filter + src/DigiByte.Wallet/Services/DigiDollarMint/, tests/DigiByte.Wallet.Tests/DigiDollarMint/
```

**Structure Decision**: The existing three-layer layout. The service lives in `DigiByte.Wallet` next to `DigiDollarService`, reusing its store, node API client and seams, but as its own class so DigiDollar send stays unchanged. Screens live in `DigiByte.Web` under the existing DigiDollar pages and components. `DigiByte.Crypto` and `DigiByte.NodeApi` are consumed as spec 015 left them.

## Delivery order

1. **Hub (Story 7)**, behind nothing: tabs, node chip, skeletons, today's features moved in. Ships to everyone.
2. **Service (Stories 1–6)**, test-first, no screen.
3. **Mint, vault and redeem screens (Stories 8–10)** behind the switch; labs sheet.
4. Design sign-off per screen (SC-013) and the moderated usability test (SC-010) before `MintEnabled` is turned on.

## Post-design Constitution Check

Re-checked after research, data model and contracts: still no violations.

- The node API client sends owner keys only in the `vaults/by-owner` body (contracts/node-api-client.md), and the client's request logging stays off for that call.
- `DigiDollarState` additions hold only txids, raw signed transactions, key indexes, amounts and heights (data-model.md).
- The labs flag is per wallet and changes nothing about custody.
- The CSS vault door adds no external asset; the DigiDollar logo is already self-hosted.

## Complexity Tracking

None.
