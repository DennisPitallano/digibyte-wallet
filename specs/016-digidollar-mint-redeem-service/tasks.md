# Tasks: DigiDollar mint and redeem: wallet service and screens

**Input**: Design documents from `specs/016-digidollar-mint-redeem-service/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: Required. Constitution Principle III makes wallet and cryptography logic test-first, so every service story writes its failing tests before the code. Screens are checked in the browser preview against the design canvas (no bUnit in the repo, research R12).

**Organization**: Tasks are grouped by user story. The order follows the plan's delivery order: the hub (US7) ships to everyone first, then the service (US1–US6, test-first, no screen), then the screens behind the switch (US8–US10).

**Repo rules that apply to every task**: commit locally and push only when the maintainer says "push"; never put a key, seed or password in a fixture, doc or log (tests generate their keys at run time); never send a transaction to mainnet from a test. Regtest suites use `[Trait("Category", "DdRegtest")]` and return early unless `DD_REGTEST=1` (see `tests/Shared/RegtestDd.cs`).

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: The user story the task serves (US1–US10)

## Path Conventions

- Service: `src/DigiByte.Wallet/` (models in `Models/`, services in `Services/`, new folder `Services/DigiDollarMint/`, store in `Storage/DigiDollarStore.cs`)
- Builders and calculators (spec 015, consumed as they are): `src/DigiByte.Crypto/DigiDollar/`
- Screens: `src/DigiByte.Web/` (pages in `Pages/`, new components in `Components/DigiDollar/`, services in `Services/`)
- Unit tests: `tests/DigiByte.Wallet.Tests/DigiDollarMint/`; shared doubles in `tests/DigiByte.Wallet.Tests/DdTestDoubles.cs`

---

## Phase 1: Setup (shared infrastructure)

**Purpose**: Folders, configuration and test plumbing that every later phase uses.

- [x] T001 Create the folders `src/DigiByte.Wallet/Services/DigiDollarMint/`, `src/DigiByte.Web/Components/DigiDollar/` and `tests/DigiByte.Wallet.Tests/DigiDollarMint/` (add a placeholder only if the build needs one; remove it once real files land)
- [x] T002 [P] Add `"MintEnabled": false` to the `"DigiDollar"` section of `src/DigiByte.Web/wwwroot/appsettings.json`, next to `ViewEnabled`, `SendEnabled` and `OracleEnabled`; leave `appsettings.Development.json` without it so local runs default to off too
- [x] T003 [P] Link the regtest helpers into the wallet test project: add `<Compile Include="..\Shared\RegtestNode.cs" Link="Shared\RegtestNode.cs" />` and `<Compile Include="..\Shared\RegtestDd.cs" Link="Shared\RegtestDd.cs" />` to `tests/DigiByte.Wallet.Tests/DigiByte.Wallet.Tests.csproj`, as the Crypto and NodeApi test projects already do
- [x] T004 [P] Widen `.github/workflows/digidollar-regtest.yml`: add `src/DigiByte\.Wallet/Services/DigiDollarMint/`, `src/DigiByte\.Wallet/Services/DigiDollarNodeApiClient\.cs`, `tests/DigiByte\.Wallet\.Tests/DigiDollarMint/`, `docker-compose\.yml` and `docker/node-api/` to the path-gate regex (the job now depends on the node API container too); change "Start the regtest node" to `docker compose up -d --build digibyted node-api` and wait for `dgb-node-api` to answer `GET http://localhost:5260/api/health` with 200 after the node is healthy; add a step "Wallet mint regtest suite" that runs `dotnet test tests/DigiByte.Wallet.Tests --filter "Category=DdRegtest&FullyQualifiedName~MintRedeemRegtest"` with `DD_REGTEST: "1"` and `DD_NODEAPI_URL: http://localhost:5260`
- [x] T005 [P] Turn on the DigiDollar index in the regtest node API: add `DIGIDOLLAR_ENABLED=true` to the `node-api` service's environment in `docker-compose.yml` (the index stays in memory and the reads are unavailable without it, see `src/DigiByte.NodeApi/NodeApiApp.cs`). Then confirm, against the running containers, that `GET /api/digidollar/collateral/estimate`, `POST /api/digidollar/vaults/by-owner` and `GET /api/digidollar/vaults/{txid}/{vout}/redeem-needs` answer on regtest. Check that the index reads regtest outputs correctly, since the node API maps `IsTestnet=true` to the testnet network; fix any gap in `DigiByte.NodeApi` under its own tests. Note the setting in `specs/016-digidollar-mint-redeem-service/quickstart.md` section 2. Must be done before Phase 10 — *`DIGIDOLLAR_ENABLED=true` is in compose and quickstart section 2. Port 5260 was taken by the home node API, so the reads were confirmed against the node API run from source on 5262 (quickstart's command) over the regtest node: estimate, by-owner and redeem-needs all answer, and the index reads regtest outputs (the wallet and the node API both label regtest DigiDollar addresses with the testnet prefix, so they agree; only Core wants the regtest prefix). No node API change needed.*
- [x] T006 [P] Correct the regtest filter in `specs/016-digidollar-mint-redeem-service/quickstart.md`, `plan.md` and `research.md` from `Category=Regtest` to `Category=DdRegtest`, and add `DD_REGTEST=1` to the quickstart's regtest command

---

## Phase 2: Foundational (blocking prerequisites)

**Purpose**: Models, the three node API reads, the unavailability mapping, the fee-source addition and the test doubles. Every service story (US1–US6) needs them. The hub (US7) does not, so Phase 3 can start in parallel with this phase.

**⚠️ CRITICAL**: No service story (US1–US6) may start until this phase is complete.

### Tests for the foundation (write first, see them fail)

- [x] T007 [P] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/NodeApiReadsTests.cs` against `DigiDollarNodeApiClient` with the existing `StubHandler` pattern from `tests/DigiByte.Wallet.Tests/DigiDollarNodeApiClientTests.cs`: (a) `GetCollateralEstimateAsync(cents, tier)` sends `GET /api/digidollar/collateral/estimate?amountCents=<cents>&tier=<n>` and parses through `CollateralEstimateParser`; (b) `GetVaultsByOwnerAsync` sends `POST /api/digidollar/vaults/by-owner` with `{ "ownerKeys": [...] }`, "at most 200 per call (the client splits larger lists)" (test 450 keys → 3 calls, answers merged, `height` kept), and no key appears in any URL; (c) `GetRedeemNeedsAsync` parses `height, canRedeem, reason, health, errActive, errRatioBps, requiredBurnCents, requiredBurnPer10000`; (d) the failure table of `contracts/node-api-client.md`: `503 indexer_behind` with `detail.lagBlocks` → `IndexBehind(lag)`, `503 node_not_synced` → `NodeSyncing`, `503 digidollar_disabled` → `DigiDollarDisabled`, timeout / connection failure / other 5xx / `502 node_error` / broken circuit → `Unreachable`, `404 vault_not_found` on redeem-needs → not mined, `400`/`413` → `DdApiException`, a missing or wrong-typed field → `missing_field` for an estimate and `Unreachable` for the reads ("A default is never guessed")
- [x] T008 [P] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/EsploraMintReadsTests.cs`: `EsploraDigiDollarApi` answers all three reads with `NoNodeForNetwork`, and `OracleEnrichedDigiDollarApi` passes the three reads through unchanged
- [x] T009 [P] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintStateStoreTests.cs`: a `DigiDollarState` with `MintAttempts`, `PendingRedeems`, `VaultCache`, `Reminders` and `LabsMintEnabled` round-trips through `DigiDollarStore` (encrypted), an old state without these fields loads with empty lists and `LabsMintEnabled = false`, `MintAttempts` keeps "at most 200 kept, oldest expired dropped first", and the serialized state contains no private key, seed or WIF (scan the JSON for the test wallet's xprv and WIFs)
- [x] T010 [P] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/FreshInternalScriptsTests.cs`: `WalletService.GetFreshInternalScriptsAsync(2)` returns two distinct P2WPKH scripts on the internal (change) chain, advances the change index past both, never touches `NextReceiveIndex`, and a second call returns two new scripts

### Implementation of the foundation

- [x] T011 Create `src/DigiByte.Wallet/Models/DigiDollarMintModels.cs` with the records of `data-model.md`: `MintQuote` (`AmountCents` "10,000–10,000,000 ¢", `Tier` "tier 0–9", `CollateralSats`, `FeeSats` "estimate shown before build = 10,000,000", `TotalSats` "collateral + fee", `UnlockHeight`, `UnlockDateEstimate` "15 s blocks", `PriceMicroUsd`, `Health`, `Height`, `UsableUntilHeight` "height + 4", `FundsCover`, `ShortfallSats`); `MintAttempt` (`Txid`, `RawTxHex`, `OwnerIndex`, `OwnerCoinType`, `AmountCents`, `Tier`, `CollateralSats`, `FeeSats`, `BuildHeight`, `UnlockHeight`, `LastMinableHeight` "build + 100", `SpentCoins`, `Rebroadcasted` "once at most", `State` Pending/Mined/Expired, `ExpiredReason` WindowPassed/DoubleSpent/null, `CreatedAt`); `Vault` keyed by `(MintTxid, CollateralVout)` with `State` Pending/Open/Unlockable/RedeemPending/Redeemed/Expired and the fields of the data model, `ProgressPercent` "(tip − mint height) / (unlock − mint height), clamped 0–100"; `VaultCache`; `PreparedRedeem` (`BurnCents` "≥ required", `DdChangeCents` "0 or ≥ 100", `ComputedAtHeight`, inputs as outpoints); `PendingRedeem`; `UnlockReminder` (`Enabled` "default true", `ShownAt`); and the result unions and refusal reasons of `contracts/mint-service.md` (`QuoteResult`, `MintResult`, `VaultList`, `RedeemPrepResult`, `RedeemResult`, `MintRefusal` with `WalletNotSupported`, `AmountOutOfRange`, `UnknownTier`, `InsufficientDgb(shortfallSats)`, `OwnerKeyGap`, `NotUnlocked`, `Redeemed`, `RedeemPending`, `NotMined`, `EmergencyRatioUnavailable`, `BurnMismatch`, `InsufficientDd(shortfallCents)`, `NoFeeCoins`, `BuilderRefused(code)`). Amounts are integers: DGB in satoshis, DigiDollar in cents
- [x] T012 Create `src/DigiByte.Wallet/Services/DigiDollarMint/MintUnavailable.cs` (types in the `DigiByte.Wallet.Models` namespace, with the `DdRead<T>` holder the reads return): the cause type `IndexBehind(lagBlocks)`, `NodeSyncing`, `DigiDollarDisabled`, `Unreachable`, `NoNodeForNetwork`, plus `RedeemNeeds` and `NodeVault` read models used by the client
- [x] T013 Extend `DigiDollarState` in `src/DigiByte.Wallet/Models/DigiDollarModels.cs` with `MintAttempts`, `PendingRedeems`, `VaultCache`, `Reminders` and `LabsMintEnabled` (default false), and add the address role `Owner` to the DigiDollar address record; trim `MintAttempts` to 200 (oldest expired first) on save in `src/DigiByte.Wallet/Storage/DigiDollarStore.cs` (makes T009 pass)
- [x] T014 Add `GetCollateralEstimateAsync(long amountCents, int tier, CancellationToken)`, `GetVaultsByOwnerAsync(IReadOnlyList<string> ownerKeys, CancellationToken)` and `GetRedeemNeedsAsync(string txid, int vout, CancellationToken)` to `src/DigiByte.Wallet/Services/IDigiDollarNodeApi.cs`, each returning either its value or a `MintUnavailable` cause
- [x] T015 Implement the three reads in `src/DigiByte.Wallet/Services/DigiDollarNodeApiClient.cs` per `contracts/node-api-client.md`, through the existing Polly policy; split owner-key lists into batches of 200; turn request logging off for the by-owner call; log txids and states only (makes T007 pass)
- [x] T016 [P] Implement the three reads in `src/DigiByte.Wallet/Services/EsploraDigiDollarApi.cs` (always `NoNodeForNetwork`) and pass them through in `src/DigiByte.Wallet/Services/OracleEnrichedDigiDollarApi.cs` (makes T008 pass)
- [x] T017 Add `Task<IReadOnlyList<Script>> GetFreshInternalScriptsAsync(int count, CancellationToken ct)` to `src/DigiByte.Wallet/Services/IDdFeeSource.cs` and implement it in `src/DigiByte.Wallet/Services/WalletService.cs` by advancing the change index (makes T010 pass)
- [x] T018 Extend the doubles in `tests/DigiByte.Wallet.Tests/DdTestDoubles.cs`: `FakeDdNodeApi` gains scriptable answers for the three reads (value, any `MintUnavailable` cause, broadcast accept or reject with a reason, and a tip height) and records the owner keys it was asked for; `FakeDdFeeSource` gains confirmed/unconfirmed coins, `GetFreshInternalScriptsAsync`, and a record of `MarkDgbChangeUsedAsync`; add a test helper that builds a fresh test wallet from a mnemonic generated at run time (no mnemonic in source)
- [x] T019 Create `src/DigiByte.Wallet/Services/DigiDollarMint/IDigiDollarMintService.cs` with the calls of `contracts/mint-service.md` (`GetQuoteAsync`, `MintAsync`, `GetVaultsAsync`, `RefreshVaultsAsync`, `RestoreVaultsAsync`, `PrepareRedeemAsync`, `RedeemAsync`, `GetTotals`), and a `DigiDollarMintService` shell in `src/DigiByte.Wallet/Services/DigiDollarMint/DigiDollarMintService.cs` that resolves the session through `IDdSessionProvider` first (missing, locked, multisig or watch-only → `Refused(WalletNotSupported)`), holds one `SemaphoreSlim` gate per wallet for state-changing calls (like `DigiDollarService._gate`), and exposes the set of coins reserved by mint attempts and pending redeems
- [x] T020 Make the existing DGB and DigiDollar send paths skip coins reserved by mint attempts and pending redeems: read the reserved set from `DigiDollarState` in `src/DigiByte.Wallet/Services/DigiDollarService.cs` (fee coins, around the existing `reserved` filter) and in the DGB send's coin selection in `src/DigiByte.Wallet/Services/WalletService.cs`; add a test in `tests/DigiByte.Wallet.Tests/DigiDollarMint/ReservationTests.cs` that a coin reserved by a mint attempt is never picked by a DD send or a DGB send. *Done for the DD send (fee and DD inputs). The DGB send needed no change: once a mint or redeem is broadcast its inputs are spent in the mempool, and the DGB send's coin list already leaves out mempool-spent outputs; it has no reservation store to extend.*
- [x] T021 Register `IDigiDollarMintService` → `DigiDollarMintService` as scoped in `src/DigiByte.Web/Program.cs`, next to `IDigiDollarService`

**Checkpoint**: Foundation ready. Service stories can begin; the hub (Phase 3) can already be in progress.

---

## Phase 3: User Story 7 - A DigiDollar home that is easy to find your way around (Priority: P1) 🎯 Ships first

**Goal**: Replace today's DigiDollar page with a three-tab hub (Overview, Vaults, Activity) for every user, with the node chip, banner and skeletons, and every feature of today within two taps. No service dependency: with the switch off and no vaults, the Vaults tab and Mint action are hidden.

**Independent Test**: With the switch off and on, open `/digidollar` at 360 px and desktop widths, in both themes and both languages, with three sample wallets (no DigiDollar, DigiDollar only, DigiDollar and vaults), and compare tabs, actions, vault row, activity, node chip and back behaviour with the design canvas (https://claude.ai/artifact/MjkgpLuqi4u15JdxfXoUuX).

### Implementation for User Story 7

- [x] T022 [US7] Add `MintEnabled` to `src/DigiByte.Web/Services/DigiDollarFeatureFlag.cs` and read `DigiDollar:MintEnabled` (default false) where the flag is built in `src/DigiByte.Web/Program.cs`
- [x] T023 [US7] Create `src/DigiByte.Web/Services/DigiDollarMintSwitch.cs`: `IsMintOn = Config.MintEnabled || State.LabsMintEnabled`; `ShowVaults = IsMintOn || MintAttempts.Any() || VaultCache.Vaults.Any()`; raises a change event when either input changes; register it as scoped in `src/DigiByte.Web/Program.cs`. Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintSwitchTests.cs` first (the test project already references `DigiByte.Web`): each combination of release setting and labs flag, and `ShowVaults` true with the switch off when the wallet has a vault or a mint attempt
- [x] T024 [P] [US7] Create `src/DigiByte.Web/Components/DigiDollar/DdSkeleton.razor`: shimmer placeholders shaped like the hero card, an action row, vault cards and activity rows, so the layout does not move when data arrives; static grey under `prefers-reduced-motion`
- [x] T025 [P] [US7] Create `src/DigiByte.Web/Components/DigiDollar/DdNodeChip.razor` (online · syncing · offline, colour plus text, the syncing pulse stops under reduced motion) and `src/DigiByte.Web/Components/DigiDollar/DdNodeBanner.razor` (what still works: send, receive, balances; what waits: mint, redeem), fed from the node state `DigiDollarViewModel` already reads
- [x] T026 [P] [US7] Create `src/DigiByte.Web/Components/DigiDollar/DdBalanceHero.razor`: spendable DigiDollar balance, total DigiDollar in open vaults (hidden when zero and the switch is off), the network's health, and the existing oracle status
- [x] T027 [P] [US7] Create `src/DigiByte.Web/Components/DigiDollar/DdActionRow.razor`: Receive, Send, Scan, and Mint only when `IsMintOn`; Mint disabled when the node is not online, with the reason on tap and focus and to screen readers; 44 px targets
- [x] T028 [P] [US7] Create `src/DigiByte.Web/Components/DigiDollar/DdHubTabs.razor`: Overview, Vaults (only when `ShowVaults`), Activity; `role="tablist"` with `aria-selected="true"`/`"false"` (never bare booleans); each tab changes the URL to `/digidollar`, `/digidollar/vaults` or `/digidollar/activity`
- [x] T029 [US7] Rewrite `src/DigiByte.Web/Pages/DigiDollar.razor` as the hub: routes `/digidollar`, `/digidollar/vaults`, `/digidollar/activity`; header with title and `DdNodeChip`; `DdNodeBanner` when not online; Overview = `DdBalanceHero`, `DdActionRow`, a vault-card row slot (empty for now; with the switch on and no vaults, an invitation to open a first vault), the mint teaser as today when the switch is off, and recent activity; Activity = the full history with today's CSV export; `DdSkeleton` while loading; move today's health banner, explorer links and the off-mainnet network badge into the hub; remove the old page's markup. Keep the existing `DigiDollarViewModel` as the data source — *The layout keyed its page wrapper on the URL path, so every tab switch rebuilt the page (guards, data load, entrance animation). `DdHubRoutes.PageKey` gives the three hub routes one key; `MainLayout` uses it. The skeleton drops the vault row when the wallet shows no vaults, so nothing jumps.*
- [x] T030 [US7] Make every screen below the hub return to the tab the user came from: give `src/DigiByte.Web/Pages/DigiDollarReceive.razor` and `src/DigiByte.Web/Pages/DigiDollarSend.razor` one back control that goes to the referring hub route (default `/digidollar`), and check the browser's back does the same
- [x] T031 [P] [US7] Add the hub strings (`dd.hub.*`: tabs, chip states, banner, teaser, invitation, empty states, skeleton labels) to `src/DigiByte.Web/wwwroot/locales/en.json` and `src/DigiByte.Web/wwwroot/locales/es.json`
- [x] T032 [P] [US7] Add the hub's motion to `src/DigiByte.Web/wwwroot/css/app.css` (tab underline, entrance fade, shimmer) with a `@media (prefers-reduced-motion: reduce)` block that stops all of it; use `docs/UI_STYLE.md` classes for buttons, cards, headings and tabs — *`tailwind.css` is rebuilt too: the hub uses arbitrary sizes (`h-[148px]` and others) the committed build did not have. The build only regenerates it when `node_modules` exists (`npm ci` in `src/DigiByte.Web`).*
- [x] T033 [US7] Browser check in the preview (`dotnet run --project src/DigiByte.Web/DigiByte.Web.csproj --urls http://localhost:5251`): the four acceptance scenarios of US7 plus "each of today's features reachable within two taps" (receive, send, scan, CSV export, oracle status, health banner, explorer links, network badge off mainnet); light and dark, English and Spanish, 360 px and desktop; record findings in the PR description — *Checked 2026-12-07 at 5251 against the regtest node API (5262), via a temporary dev-only `NodeApiUrl` and CSP entry that were not committed. (1) switch off: Overview/Activity, Receive/Send/Scan, teaser toast, no Vaults or Mint. (2) switch on: Vaults tab, Mint, first-vault invitation, Vaults totals. (3) node stopped: "Node offline" chip, banner, Mint `aria-disabled` with `dd-mint-why`. (4) skeleton while loading. (5) back control and browser back return to the tab. (6) CSV export, oracle panel, health banner and TESTNET badge on the hub. Light and dark, English and Spanish, 360 px and desktop. At 360 px the chip moved below the title so the network badge keeps its room. Tab switch about 270 ms in the debug build. Found in passing, not this spec: Baku tips (`BakuCatalog.cs`) are English-only, and a backend failure that throws (not "unavailable") leaves the old and new page on the skeleton.*

**Checkpoint**: The hub is complete and can ship to everyone on its own (FR-035).

---

## Phase 4: User Story 1 - Get a mint quote the wallet can stand behind (Priority: P1)

**Goal**: For an amount and tier, return a checked quote (collateral, fixed fee, total, unlock height and date, price, health, last usable height, funds cover and shortfall) or a reason with no figures.

**Independent Test**: Against `FakeDdNodeApi` with recorded estimates (good, restricted, altered, missing field, each 503), ask for quotes in every tier; on regtest with the mock oracle, the quote equals `estimatecollateral` to the satoshi.

### Tests for User Story 1 (write first, see them fail)

- [x] T034 [P] [US1] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/QuoteTests.cs`: a consistent estimate gives `Quote` with `CollateralSats` = the node's wallet collateral (1% margin), `FeeSats` = 10,000,000, `TotalSats` = collateral + fee, `UsableUntilHeight` = height + 4, `UnlockHeight` and a date at 15 s per block (US1-1); a restriction gives `NoQuote` with the node's reason unchanged (US1-2); each failed `CollateralCalculator.CheckQuote` (minimum, factor band, margin mismatch, missing field) gives `NoQuote` naming the check (US1-3); each `MintUnavailable` cause gives `Unavailable(cause)` with no figure and no cached quote (US1-4); an amount below 10,000 ¢ or above 10,000,000 ¢, or tier outside 0–9, is refused before any node call (the fake records zero calls) (US1-5); spendable confirmed unreserved DGB below the total gives `FundsCover = false` and the exact `ShortfallSats` (US1-6); all ten tiers are offered by the service (FR-006); wrong network and locked, multisig or watch-only wallets are refused

### Implementation for User Story 1

- [x] T035 [US1] Implement `GetQuoteAsync` in `src/DigiByte.Wallet/Services/DigiDollarMint/DigiDollarMintService.cs`: validate amount and tier first; call `GetCollateralEstimateAsync`; check with `CollateralCalculator.CheckQuote`; price the fee with `DigiDollarFeeEstimator.MintFee` floor (10,000,000 sats shown before build); compute funds cover from confirmed, unreserved `IDdFeeSource` coins; never fall back to a cached quote or another source (makes T034 pass)

**Checkpoint**: Quotes work on their own through the service.

---

## Phase 5: User Story 2 - Mint DigiDollar from the wallet (Priority: P1)

**Goal**: With a usable quote, select coins, take a fresh owner key under the gap rule, build, sign, broadcast, and only on acceptance record the attempt and reserve its coins.

**Independent Test**: Against the fakes, every refusal path builds and broadcasts nothing; on regtest, quote → mint → mine and check the vault and both balances.

### Tests for User Story 2 (write first, see them fail)

- [x] T036 [P] [US2] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintCoinSelectorTests.cs`: only confirmed (`Confirmations ≥ 1`), unreserved P2WPKH coins are chosen; largest first; as few as cover collateral + fee; one more coin is taken when the builder's exact fee falls short; needing more than 400 coins returns `MergeNeeded(coinCount, totalSats)` (test 401 coins of 1 DGB for a 400.5 DGB need); a builder refusal for too many inputs or a fee above half the inputs also returns `MergeNeeded`
- [x] T037 [P] [US2] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/OwnerKeyAllocatorTests.cs`: the next external DD key (`m/86'/20'/0'/0/i` mainnet, `m/86'/1'/0'/0/i` testnet26); skips indexes handed out as receive addresses, used on chain, or reported by `vaults/by-owner`; a key is "used" only after a payment or a mined vault; 20 consecutive unused indexes past the last used one (receive, DigiPay, expired or rejected owner keys alike) → `Refused(OwnerKeyGap)`; the index is saved before signing (simulate a crash after save and before broadcast: the next mint takes the following index); an expired or rejected mint's key is never reused
- [x] T038 [P] [US2] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintTests.cs`: a usable quote and enough DGB → coins selected, owner key assigned, built with `MintBuilder`, signed with `DigiDollarSigner`, broadcast, attempt recorded with every field of the data model (`LastMinableHeight` = build height + 100), coins reserved, `MarkDgbChangeUsedAsync` called (US2-1); tip more than 4 blocks past the quote height → `QuoteExpired`, nothing built (US2-2); a broadcast reject (for example `insufficient-collateral`) → `Rejected(nodeReason)`, no attempt, no reservation, owner index still advanced (US2-3); `MergeNeeded` sends nothing (US2-4); multisig, watch-only or locked → `Refused(WalletNotSupported)` (US2-5); the fee equals Core's policy fee and there is no fee parameter anywhere on the service (US2-6, assert by reflection that no public method takes a fee or rate); mint change goes to a non-Taproot script; change under 1,000 sats is added to the fee and the result reports that actual fee (FR-009); nothing in any log line contains a key, owner key or raw transaction

### Implementation for User Story 2

- [x] T039 [P] [US2] Implement `src/DigiByte.Wallet/Services/DigiDollarMint/MintCoinSelector.cs` per research R3 (max 400 inputs, research R1) (makes T036 pass)
- [x] T040 [P] [US2] Implement `src/DigiByte.Wallet/Services/DigiDollarMint/OwnerKeyAllocator.cs` per research R2, sharing `Account.NextReceiveIndex` and `Addresses` (role `Owner`) with DD receive addresses, gap 20 = `DigiDollarService.GapLimit` (makes T037 pass)
- [x] T041 [US2] Implement `MintAsync` in `src/DigiByte.Wallet/Services/DigiDollarMint/DigiDollarMintService.cs` under the gate: re-read the tip (`NetworkHealth.NodeHeight`), refuse a stale quote, select coins, allocate and save the owner index, build with `MintBuilder` (change to `GetDgbChangeScriptAsync`), sign with `DigiDollarSigner`, broadcast through the existing broadcast path, and only on acceptance save the `MintAttempt` and its reservations and call `MarkDgbChangeUsedAsync`; map builder refusals (too many inputs or a fee above half the inputs → `MergeNeeded`, as T036 tests; other codes → `BuilderRefused(code)`) (makes T038 pass)

**Checkpoint**: A mint can be made end to end through the service.

---

## Phase 6: User Story 3 - See my vaults, including after a restore (Priority: P1)

**Goal**: Keep a vault list that merges node reads with local attempts, stays honest when the node is down, and finds every vault after a restore on coin types 20 and 0.

**Independent Test**: Against the fakes, merged states come out right; on regtest, a restored wallet finds every vault minted on both coin types.

### Tests for User Story 3 (write first, see them fail)

- [x] T042 [P] [US3] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/VaultTrackerTests.cs`: refresh asks `vaults/by-owner` for every handed-out owner key in batches of at most 200 (US3-1); the state mapping of `data-model.md` (node `pending` → Pending, `open` → Open, `unlockable` → Unlockable or RedeemPending when `pendingRedeemTxid` is set or a local PendingRedeem exists, `redeemed` → Redeemed, `expired` → Expired; a local attempt the node doesn't list → Pending inside its window, Expired after a successful read past it); unlockable shows 0 blocks left (US3-3); a 503 or unreachable read keeps the last list, sets `Stale`, `StaleCause` and keeps `LastConfirmedAt`, and never returns a partial list as current (US3-4); a redeemed vault shows its redeem txid and height and is not offered for redeem (US3-5); `ProgressPercent` clamps to 0–100; `GetVaultsAsync` makes no network call
- [x] T043 [P] [US3] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/VaultRestoreTests.cs`: restore asks for external keys on coin type 20 and 0 on mainnet (1 on testnet26) from index 0 to the highest used index + 20, extends while a batch finds a vault, records every vault found (US3-2, FR-017); a vault at index 35 behind a used index at 20 is found; nothing past the gap is asked for
- [x] T044 [P] [US3] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/LockedDgbTests.cs`: DGB in Open and Unlockable vaults never counts as spendable DGB in the wallet balance (US3-6, FR-019); `GetTotals()` sums DGB locked and DD minted over Open and Unlockable vaults only

### Implementation for User Story 3

- [x] T045 [US3] Implement `src/DigiByte.Wallet/Services/DigiDollarMint/VaultTracker.cs` per research R7 (merge, cache, stale marking, restore search) (makes T042 and T043 pass)
- [x] T046 [US3] Implement `GetVaultsAsync`, `RefreshVaultsAsync`, `RestoreVaultsAsync(progress)` and `GetTotals` in `src/DigiByte.Wallet/Services/DigiDollarMint/DigiDollarMintService.cs`; run the vault refresh with the wallet's DigiDollar refresh (hook into the existing refresh in `src/DigiByte.Wallet/Services/DigiDollarService.cs` or its caller in `src/DigiByte.Web/Services/DigiDollarViewModel.cs`, without changing DD send) and run `RestoreVaultsAsync` from the existing DD restore scan. Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/VaultRefreshHookTests.cs` first: a DigiDollar refresh also runs `RefreshVaultsAsync` (FR-016), a vault-refresh failure leaves the DigiDollar balance and history result unchanged (FR-031), and the restore scan triggers `RestoreVaultsAsync`
- [x] T047 [US3] Exclude collateral outputs from spendable DGB: make the DGB balance and coin reads in `src/DigiByte.Wallet/Services/WalletService.cs` never count a known vault's collateral outpoint as spendable: T044's tests decide. If they already pass (collateral outputs are not the wallet's P2WPKH coins, so they should never appear), make no change here and keep the tests as the guard. If they fail, add an explicit skip of collateral outpoints to the balance and coin reads (makes T044 pass). *T044 passed unchanged: no change made.*

**Checkpoint**: Vaults are visible and survive a restore.

---

## Phase 7: User Story 5 - Redeem a vault (Priority: P1)

**Goal**: For an unlockable vault, read what the redeem needs, check the burn, choose DD and fee coins, report everything before signing, then build, sign, broadcast, and handle "requirement changed".

**Independent Test**: Against the fakes, every refusal and the "requirement changed" path; on regtest, redeem a tier-0 vault at health 299% and at 4%.

### Tests for User Story 5 (write first, see them fail)

- [x] T048 [P] [US5] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/RedeemPlannerTests.cs`: `PrepareRedeemAsync` reads `redeem-needs` and reports burn, emergency flag and ratio, fee at 35,000,000 sat/kB with the 0.1 DGB floor, full collateral returned, DD change and computed-at height, before anything is signed (US5-1, FR-025); `canRedeem = false` → `Refused` with not unlocked / redeemed / redeem pending / not mined / emergency ratio unavailable (US5-7); a required burn that disagrees with `EmergencyBurnCalculator` for the node's health and `errRatioBps` → `Refused(BurnMismatch)` (US5-3); DD below the burn → `Refused(InsufficientDd(shortfallCents))` (US5-4); no confirmed unreserved DGB for the fee → `Refused(NoFeeCoins)` with the note that the collateral cannot pay it (US5-5); DD inputs largest first, preferring zero change or change ≥ 100 ¢, else burning the remainder and reporting `ExtraBurnCents`; DD change goes to the vault owner's DD address; collateral goes to a fresh internal-chain script from `GetFreshInternalScriptsAsync` and no public method accepts a destination
- [x] T049 [P] [US5] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/RedeemTests.cs`: confirm builds with `RedeemBuilder` (Normal leaf, lock time = unlock height), signs including the owner key's script-path signature, broadcasts, records a `PendingRedeem` and reserves its DD and DGB inputs (US5-2); confirm more than 4 blocks after `ComputedAtHeight` re-reads `redeem-needs` and returns `RequirementChanged` if the burn differs (FR-027); a reject of `redemption-err-active` or `bad-collateral-release-partial-burn` releases every reservation, re-reads `redeem-needs` and returns `RequirementChanged(newBurn)` with nothing rebroadcast (US5-6, SC-008); after the node shows the vault redeemed, the pending redeem is removed and the vault is Redeemed (US5-8); no Core wallet RPC or operator route is ever called (the fake fails the test if one is)

### Implementation for User Story 5

- [x] T050 [US5] Implement `src/DigiByte.Wallet/Services/DigiDollarMint/RedeemPlanner.cs` per research R8 (makes T048 pass)
- [x] T051 [US5] Implement `PrepareRedeemAsync` and `RedeemAsync` in `src/DigiByte.Wallet/Services/DigiDollarMint/DigiDollarMintService.cs` under the gate, saving the pending redeem and reservations only after acceptance, and removing a pending redeem when the vault reads as redeemed during refresh (makes T049 pass) — *Done in `DigiDollarMintService.Redeem.cs`. Burning a remainder under 100 ¢ needed a small spec 015 builder change: `RedeemRequest.ExtraBurnCents` (0–99), tested in `RedeemBuilderTests`. Confirm re-plans on current coins and returns `RequirementChanged` if the burn, fee or collateral would differ from what the user saw.*

**Checkpoint**: Mint, see and redeem all work through the service: the service MVP.

---

## Phase 8: User Story 4 - Mints that never confirm give my coins back (Priority: P2)

**Goal**: Watch each mint attempt against its 100-block window, rebroadcast once, mark expired on a passed window or double-spend, and release coins only after a successful node read.

**Independent Test**: Against the fakes, a mint mined in the last block of its window is never released; on regtest, a mint left unmined for 101 blocks is released.

### Tests for User Story 4 (write first, see them fail)

- [x] T052 [P] [US4] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintAttemptWatcherTests.cs`: tip past `LastMinableHeight` and a successful read not listing it → Expired/WindowPassed, coins released (US4-1); inside the window and gone from the mempool → rebroadcast once, `Rebroadcasted = true`, coins still reserved, no second rebroadcast (US4-2); window passed but the read fails → coins stay reserved (US4-3, FR-020); a coin spent by another transaction → Expired/DoubleSpent, no rebroadcast (US4-4); a mint listed with a mint height at `LastMinableHeight` → Mined, never released as expired (SC-005); a reorg that puts a mined mint back to pending → Pending and watched again; the next mint after an expiry uses a new owner key (US4-5)

### Implementation for User Story 4

- [x] T053 [US4] Implement `src/DigiByte.Wallet/Services/DigiDollarMint/MintAttemptWatcher.cs` per research R6, using the vault read and a coin-spent check from the existing DGB coin reads (makes T052 pass)
- [x] T054 [US4] Run the watcher inside `RefreshVaultsAsync` in `src/DigiByte.Wallet/Services/DigiDollarMint/DigiDollarMintService.cs`, keeping expired attempts in the list with their reason and never offering them for redeem (FR-022)

**Checkpoint**: No mint can freeze DGB in the wallet's view.

---

## Phase 9: User Story 6 - Clear answers when my node can't help (Priority: P2)

**Goal**: Every mint, redeem and vault call answers with the matching unavailability cause; DGB and DigiDollar send, receive, balance and history are untouched.

**Independent Test**: Against the fakes, each failure gives its cause on every call, and the existing send, receive, balance and history suites pass unchanged.

### Tests for User Story 6 (write first, see them fail)

- [x] T055 [P] [US6] Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/UnavailabilityTests.cs`: a theory over every service call × every cause (`IndexBehind(lag)` with the lag kept, `NodeSyncing`, `DigiDollarDisabled`, `Unreachable` for timeout and unreachable, `NoNodeForNetwork` on testnet26 with no node API) returns `Unavailable(cause)` and never contacts any other source (US6-1–3, FR-030); with the fake node API failing, DGB and DD balance, send, receive and history calls on `DigiDollarService` and `WalletService` still succeed (US6-4, FR-031)

### Implementation for User Story 6

- [x] T056 [US6] Close any gap T055 finds in `src/DigiByte.Wallet/Services/DigiDollarMint/DigiDollarMintService.cs` so every call maps through `MintUnavailable`, and confirm the network comes from the active wallet and testnet26 never borrows mainnet's node API (FR-003) — *Gaps closed: `MintAsync` takes its tip from the node's estimate read (not health), so a node that can't serve mints answers with its cause and a network with no node API never broadcasts; `RedeemAsync` reads `redeem-needs` at every confirm (FR-027 asks for it after 4 blocks; reading it always also catches a burn that rose sooner, before a doomed broadcast); a vault the wallet hasn't listed still asks the node, so "no node" wins over "not mined".*
- [x] T057 [US6] Run the full existing suites (`dotnet test tests/DigiByte.Wallet.Tests`, `dotnet test tests/DigiByte.Crypto.Tests`, `dotnet test tests/DigiByte.NodeApi.Tests`) and fix any regression (SC-007, SC-009) — *Wallet 4325, Crypto 771, NodeApi 603: all pass.*

---

## Phase 10: Service end to end on regtest (US1–US6)

**Purpose**: Prove the service against a real Core v9.26.7 regtest node and the node API (SC-001, SC-002, SC-004, SC-005). Needs T003–T005.

- [x] T058 Write `tests/DigiByte.Wallet.Tests/DigiDollarMint/MintRedeemRegtestTests.cs` (`[Trait("Category", "DdRegtest")]`, returns early unless `DD_REGTEST=1`; node API at `DD_NODEAPI_URL`, default `http://localhost:5260`): fund a run-time test wallet from the regtest node, set a fresh mock price as spec 015's suites do, and drive `DigiDollarMintService` through a real `DigiDollarNodeApiClient`. Cases: (a) the quote equals `estimatecollateral` to the satoshi in all 10 tiers (SC-002); (b) mints in tiers 0–9 confirm and read back through `vaults/by-owner`, with DGB and DD balances right to the satoshi and cent (SC-001); (c) a tier-0 vault redeems at health 299% (burn = principal) and at 4% (burn = 125% of principal), and the collateral returns to an internal-chain address; (d) a mint left unmined for 101 blocks (broadcast, then evicted or never relayed) is reported expired and its coins are spendable again (SC-005); (e) a normal redeem rejected after the health drops returns "requirement changed" with no coins reserved (SC-008); (f) a wallet restored from the same phrase finds every vault, including one minted on coin type 0 (SC-004) — *Case (f) on regtest covers coin type 1; coin type 0 (Core's mainnet path) is searched on mainnet only and is covered by `VaultRestoreTests` against the fake. Case (e) serves the confirm one stale `redeem-needs` answer, so the node itself rejects the principal-only burn.*
- [x] T059 Run `docker compose up -d digibyted node-api` and `DD_REGTEST=1 dotnet test tests/DigiByte.Wallet.Tests --filter "Category=DdRegtest&FullyQualifiedName~MintRedeemRegtest"` locally (in the background; it can take several minutes) and fix failures until all cases pass — *All 5 cases pass against Core v9.26.7 regtest (node API from source on 5262). The node's reject for (e) was `bad-collateral-release-partial-burn`, which the service maps to "requirement changed".*

**Checkpoint**: The service is proven; screens can rely on it.

---

## Phase 11: User Story 8 - Mint in three clear steps (Priority: P1)

**Goal**: Behind the switch, a three-step mint (Amount → Lock → Review) with the quote ring, the fixed fee, slide to confirm, the sealing screen, the done screen and the reminder; plus the hidden labs toggle that turns minting on for one wallet.

**Independent Test**: On regtest with the switch on, mint through the screens at several tiers, including an expired quote, each refusal and each node failure, and compare each step with the design canvas.

### Implementation for User Story 8

- [x] T060 [P] [US8] Create `src/DigiByte.Web/Components/DigiDollar/LabsSheet.razor`: one toggle "DigiDollar minting (beta)", the warning "Minting locks real DGB, for as long as you choose.", turning on through `SlideToConfirm`, turning off with one tap; saves `DigiDollarState.LabsMintEnabled` for the active wallet; says when the release setting is already on
- [x] T061 [US8] Add the seven-tap gesture to `src/DigiByte.Web/Components/Shared/VersionBadge.razor`: seven taps within 3 seconds open `LabsSheet` (only where the badge is shown in `src/DigiByte.Web/Pages/Settings.razor`); keep the tap counting in a plain class `src/DigiByte.Web/Services/LabsGesture.cs` with an injectable clock, tested first in `tests/DigiByte.Wallet.Tests/DigiDollarMint/LabsGestureTests.cs` (7 taps within 3 s open it; 6 taps, or 7 spread over more than 3 s, do not; the count resets after opening); no visible hint, no Settings entry, no mention anywhere a regular user looks (FR-050) — *While gesture taps keep coming, the version dialog waits 450 ms, so a single tap still shows the version but seven quick taps open only the labs sheet.*
- [x] T062 [P] [US8] Create `src/DigiByte.Web/Components/DigiDollar/DdStepBar.razor` (three steps, current and done states, labelled for screen readers)
- [x] T063 [P] [US8] Create `src/DigiByte.Web/Components/DigiDollar/DdTierPicker.razor`: tiles for tiers 1–9 with length and collateral ratio, `aria-pressed="true"`/`"false"`, a separate "Try a 1-hour trial vault" link that leads to `?trial=1`, and the "no liquidations" note (FR-041)
- [x] T064 [P] [US8] Create `src/DigiByte.Web/Components/DigiDollar/DdQuoteRing.razor`: counts 60 seconds from the quote's arrival (blue, amber under 30 s, red under 12 s), also expires when the view model reports the tip past `UsableUntilHeight`, announces the time left at most every 15 seconds, updates without animating under reduced motion (research R5)
- [x] T065 [P] [US8] Create `src/DigiByte.Web/Components/DigiDollar/DdSealingSteps.razor` (signed → sent → waiting for a block → sealed; ticks without the pulse under reduced motion) and `src/DigiByte.Web/Components/DigiDollar/DdCoinBurst.razor` (success burst; not shown under reduced motion)
- [x] T066 [US8] Create `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs` over `IDigiDollarMintService`: step state, amount and tier, the current quote, a 15-second tip check while on Review, the mint result, refusal and unavailability messages mapped to plain words with the next action (fresh price, Consolidate, wait for the node, get more DGB) (FR-044); register it as scoped in `src/DigiByte.Web/Program.cs` — *The wallet balance comes in as a delegate, so the view model is tested over the real service and fakes (`MintViewModelTests`); messages are mapped in `DdMintNotices`.*
- [x] T067 [US8] Create `src/DigiByte.Web/Pages/DigiDollarMint.razor` at `/digidollar/mint`, redirecting to `/digidollar` when `IsMintOn` is false: Amount (large field, quick picks $100, $500, $1,000, $2,500, DGB available, the reason under the field and the button disabled when out of range or not covered) → Lock (`DdTierPicker`, live DGB to lock, ratio and unlock date) → Review (receive, DGB locked, unlock date, fee marked Fixed with a one-line reason, total, price and health, `DdQuoteRing`, `SlideToConfirm`, replaced by "Get a fresh price" when expired) → sealing (`DdSealingSteps`) → done (amount minted, `DdCoinBurst`, the unlock-day reminder switch, on by default). Keep the step in `?step=amount|lock|review` so back moves one step; replace the history entry for sealing so back cannot re-send; leaving before confirm sends nothing (FR-040, FR-042, FR-043)
- [x] T068 [US8] Handle `?trial=1` in `src/DigiByte.Web/Pages/DigiDollarMint.razor`: tier 0 fixed, the DGB it locks and the fixed fee stated before the user can continue (FR-041)
- [x] T069 [US8] Show the service's answers on the mint screens: "merge needed" with a button to `src/DigiByte.Web/Pages/ConsolidateUtxos.razor`'s route; `OwnerKeyGap` with the "closes once one of those addresses is paid" reason, naming unpaid DigiPay payment addresses as a likely cause (spec edge case "DigiPay merchants"; string from T071); `Rejected` in plain words with a way back to Review and a fresh price; each `Unavailable` cause (US8-5, US8-6)
- [x] T070 [US8] Turn on the Mint action and "Open a new vault" in `src/DigiByte.Web/Pages/DigiDollar.razor` and `src/DigiByte.Web/Components/DigiDollar/DdActionRow.razor` when `IsMintOn`, linking to `/digidollar/mint` — *Already linked in Phase 3 (`DdActionRow`, the invitation card and "Open a new vault").*
- [x] T071 [P] [US8] Add `dd.mint.*` and `labs.*` strings to `src/DigiByte.Web/wwwroot/locales/en.json` and `src/DigiByte.Web/wwwroot/locales/es.json` (steps, quick picks, tier names and ratios, trial link and cost note, fixed-fee reason, ring announcements, sealing steps, every refusal and unavailability message, reminder, labs sheet and warning)
- [x] T072 [US8] Browser check with the switch on (labs toggle) against the regtest node API: US8 scenarios 1–7, the expired-quote swap, merge needed, each node failure, back moving one step, and nothing sent when leaving before confirm — *Checked 2026-12-07 on regtest through the dev server. The browser wallet is on testnet and the node API only takes regtest addresses for DGB reads, so a scratchpad proxy (not committed) swapped `dgbt1`/`dgbrt1` both ways; the CSP and `NodeApiUrl` edits were temporary too. Labs gesture and sheet turned minting on. $100 in 30 days went Amount → Lock → Review. Browser back went one step. The quote ran out and Review showed "Get a fresh price". The slide minted, the sealing screen waited for the block, and the done screen showed with the reminder on. With the node down, the Amount step named it with a retry. On regtest a block includes a mint only after the mock oracle price is refreshed (as `RegtestDd.MineAsync` does). Merge-needed and the refusals are covered by `MintViewModelTests` and the service suites, not by the browser check.*

**Checkpoint**: A tester can mint from the screens.

---

## Phase 12: User Story 9 - Vaults that look and feel like vaults (Priority: P1)

**Goal**: Draw each vault as a CSS safe door in a progress ring, by state, with a detail screen; show expired attempts in "Didn't go through"; show unlock reminders.

**Independent Test**: With sample vaults in every state, compare the door, ring, labels and detail with the design canvas's `Vault.dc.html`, with motion on and off, in both themes.

### Implementation for User Story 9

- [x] T073 [P] [US9] Create `src/DigiByte.Web/Components/DigiDollar/DdVaultDoor.razor` (parameters: size, state, progress) per research R10: SVG progress ring, conic-gradient frame, radial-gradient door, eight bolts, three-spoke wheel, the self-hosted DigiDollar logo; one state class per vault state: `is-confirming` (Pending), `is-locked` (Open), `is-ready` (Unlockable), `is-opening` (RedeemPending), `is-redeemed` (Redeemed), `is-expired` (Expired), plus `is-closing` for the sealing screen's animation (FR-045); a text label such as "Vault, $1,000, unlocks in 137 days"; the state also in text, never by colour alone
- [x] T074 [P] [US9] Add the door's classes and keyframes (`dd-close`, `dd-turn`, `dd-open`, `dd-wiggle`, `dd-spin`) to `src/DigiByte.Web/wwwroot/css/app.css`, themed through CSS variables, with every animation off under `prefers-reduced-motion` (the end state at once)
- [x] T075 [P] [US9] Create `src/DigiByte.Web/Components/DigiDollar/DdVaultCard.razor` (hub row card), `src/DigiByte.Web/Components/DigiDollar/DdVaultRow.razor` (Vaults tab row) and `src/DigiByte.Web/Components/DigiDollar/DdTimeLockBar.razor` (time locked with current and unlock block heights)
- [x] T076 [US9] Fill the Vaults tab and the Overview vault-card row in `src/DigiByte.Web/Pages/DigiDollar.razor` from `IDigiDollarMintService.GetVaultsAsync` (cache first, refresh in the background): totals from `GetTotals`, vaults by state, a "Didn't go through" group for expired attempts with their reason and "its DGB is free again" (FR-048), and "last confirmed" on each vault with node actions hidden when the list is stale (US9-3)
- [x] T077 [US9] Create `src/DigiByte.Web/Pages/DigiDollarVault.razor` at `/digidollar/vaults/{txid}/{vout}` (reachable when `ShowVaults`): the door large, minted, DGB locked, lock period, unlock date, days left, percent elapsed, `DdTimeLockBar`, explorer links, and Redeem only when Unlockable
- [x] T078 [P] [US9] Create `src/DigiByte.Web/Components/DigiDollar/DdUnlockReminder.razor` and show it on the hub and in `src/DigiByte.Web/Pages/Home.razor` when a vault with an enabled, unshown reminder turns Unlockable ("Your $250 vault is ready to redeem"); mark it shown when dismissed or acted on; save reminders from the mint done screen's switch (FR-047, research R11)
- [x] T079 [P] [US9] Add `dd.vault.*` strings (states, door labels, detail fields, "Didn't go through", stale note, reminder) to `src/DigiByte.Web/wwwroot/locales/en.json` and `src/DigiByte.Web/wwwroot/locales/es.json`
- [x] T080 [US9] Browser check: US9 scenarios 1–5 with sample vaults in every state, motion on and reduced, both themes, 64 px cards to the 230 px hero
  - Checked 2026-12-07 on regtest at 800 px, light theme, Spanish: hub Overview card and Vaults tab (totals, rows for a locked, a ready and a redeemed vault), vault detail (door, figures, time-lock bar, explorer link, Redeem only when ready), and the unlock reminder on Home. Two fixes came out of it: the reminder now reloads when the vault list refreshes and refreshes it in the background (at most every 5 minutes) while a vault is locked, so it shows on Home without opening the hub; a vault opening within a day says "unlocks today" instead of "in 1 day" (`VaultTextTests`). Not run in the browser: dark theme, reduced motion, 360 px, and the Expired and "Didn't go through" states.

---

## Phase 13: User Story 10 - Redeem without surprises (Priority: P1)

**Goal**: One review screen, an opening screen and a done screen, with the emergency rule explained and "requirement changed" handled.

**Independent Test**: On regtest, redeem through the screens at health above and below 100%, and the requirement-changed, shortfall and fee cases.

### Implementation for User Story 10

- [x] T081 [US10] Add redeem state to `src/DigiByte.Web/Services/DigiDollarMintViewModel.cs` (or a sibling `DigiDollarRedeemViewModel.cs` in the same folder): prepare, confirm, requirement changed with the changed figures flagged, refusals and causes in plain words
- [x] T082 [US10] Create `src/DigiByte.Web/Pages/DigiDollarRedeem.razor` at `/digidollar/vaults/{txid}/{vout}/redeem` (reachable when `ShowVaults`, whatever the switch says): review with DGB back, DD to return, DD after, fixed fee, and the emergency note (extra DD in dollars and as a percentage, one-sentence reason) when health < 100%; the shortfall and no confirm control when DD is short; `SlideToConfirm`; opening screen (door wheel turns back, door swings open; history entry replaced); done screen; "requirement changed" returns to the review with the new figures highlighted and needs a new slide (FR-046)
- [x] T083 [P] [US10] Add `dd.redeem.*` strings to `src/DigiByte.Web/wwwroot/locales/en.json` and `src/DigiByte.Web/wwwroot/locales/es.json`
- [x] T084 [US10] Browser check on regtest: US10 scenarios 1–5 at health above and below 100%, requirement changed, DD shortfall, no fee coins
  - Checked 2026-12-07 on regtest: trial vault minted, mined past unlock, reviewed (DGB back, DD to return, DD after, fixed fee), slid to redeem, opening screen, done screen after one block, list shows it Redeemed. The door now shows the redeemed state on the done screen. Health was above 100%, so the emergency note, requirement changed and DD shortfall were covered by `RedeemViewModelTests` and the service tests, not in the browser. "No fee coins" showed falsely at first: the node API's address lookups use `scantxoutset`, which runs one at a time, and the wallet treats a "scan already in progress" error as an empty address (predates this spec; listed as a follow-up).
  - Emergency case checked in the browser on 2026-12-07: health 95%, review showed $105.27 to return with the note "$5.27 more (5.3% extra)" and the reason; redeem broadcast and done. That check also found "DigiDollar after" reading a stale balance; the page now refreshes the balance and hides the row until it has. The offline banner no longer promises Send when Send is hidden.

**Checkpoint**: All screens are in; minting stays off for everyone except labs testers.

---

## Phase 14: Polish and cross-cutting concerns

- [x] T085 [P] Accessibility pass on the hub and every mint, vault and redeem screen: contrast ≥ 4.5:1 and touch targets ≥ 44 px in both themes, keyboard paths, screen-reader labels and announcements, reduced motion (SC-012); fix findings in the components above
  - Done 2026-12-07 with an in-page audit (WCAG contrast from computed colours, 44 px targets) on the hub tabs, vault detail and mint screens in both themes, plus a keyboard and live-region review. Fixed: inactive hub tab text (4.23:1 → slate-600), received amounts (emerald-600 → 700), oracle panel labels in dark (3.87:1), explorer links and mint amount picks raised to 44 px, and arrow/Home/End keys on the hub tabs, which used a roving tabindex but had no key handling, so only the selected tab was reachable. After the fixes the audit is clean in both themes, apart from the shared Baku tip's 28 px close button (outside this spec, listed as a follow-up). The slide control, sealing steps and redeem notices already announce through live regions, and every door animation stops under reduced motion (CSS review; the browser tool can't emulate the OS setting).
- [x] T086 [P] Layout pass at 360 px, tablet and desktop in English and Spanish: long amounts and Spanish text wrap, never clip (FR-049)
  - Checked 2026-12-07 in Spanish: hub Vaults tab and vault detail at 360 px in dark theme (no horizontal overflow, long labels wrap), and every mint, vault and redeem screen at 800 px. Tablet and desktop widths were not checked separately.
- [x] T087 [P] Measure that no animation delays an action by more than 1.5 s beyond network time, that a quote answers in under 2 s on a healthy node, and that a mint from confirm to broadcast takes under 3 s on a mid-range phone profile (FR-049, plan performance goals)
  - Measured 2026-12-07 on regtest at desktop speed, without CPU throttling (the browser tool can't emulate a phone CPU). Quote: review ready 48 ms after Next, with the estimate call taking 16 ms. Mint: broadcast 2.19 s after the slide was released, including the wallet's fee-coin lookups through the dev proxy, which sends them one at a time. Emergency redeem: broadcast 1.04 s after release. The sealing and opening screens keep Continue usable while they animate, so no animation delays an action. The under-3 s target on a mid-range phone still needs a real device; it is added to the release gate.
- [x] T088 Switch-off review (SC-009): with `MintEnabled` false and the labs flag off, confirm no route, button or menu reaches mint or redeem for a wallet with no vaults, and that a wallet with vaults still shows them and Redeem; also search the code for every reference to `IDigiDollarMintService` and confirm only `DigiDollarMintViewModel` (and the redeem view model, if T081 adds one) and the vault and hub pages use it, with no other flow calling it (FR-002)
  - Done 2026-12-07. `IDigiDollarMintService` is used only by the mint and redeem view models, the hub, vault and redeem pages, `DigiDollarMintSwitch` and `DdReminders`. Every mint link (action row, hub invite, New vault, tier picker) is behind `IsMintOn`, and the mint page sends you back when it is off. One gap was fixed: with minting off and no locked vault, the hub's "open your first vault" invite linked to mint; it now shows "See all" to the vault list instead.
- [x] T089 [P] Privacy review: grep the new code and test output for owner keys, raw transactions and keys in log calls; confirm owner keys go only in the `vaults/by-owner` body (FR-032, FR-033)
  - Done 2026-12-07: no log calls in the new mint, vault or redeem code; owner keys are sent only in the `vaults/by-owner` POST body (`DigiDollarNodeApiClient`); the browser's network log showed no owner key in any URL.
- [x] T090 [P] Update `docs/UI_STYLE.md` with the new DigiDollar components and motion rules if they add patterns the style guide doesn't cover yet
  - Added "DigiDollar vault door and mint screens" to `docs/UI_STYLE.md`.
- [x] T091 Run every step of `specs/016-digidollar-mint-redeem-service/quickstart.md` (unit, regtest, browser table) and record the results in the PR description
  - Done 2026-12-07; the results are in the PR description. Unit tests: 279 mint tests and 4372 across the whole Wallet suite pass. Regtest: `MintRedeemRegtestTests` passed 5 of 5 against Core on regtest through the node API on :5262. Browser: trial mint, unlock reminder, normal redeem, emergency redeem at 95% health (extra $5.27, 5.3%), node offline (chip, banner, Mint disabled), 360 px in dark theme, and Spanish throughout. Not run: the labs gesture again (checked in T072), the OS reduced-motion setting, and the design-canvas comparison (part of the T092 gate).
- [x] T092 Prepare the release gate (not done in code): the design sign-off per screen in both themes (SC-013), the moderated test with 5 first-time users (SC-010) and the read-only mainnet `vaults/by-owner` check; list them as open items in the PR description, since `MintEnabled` stays false until they pass
  - Listed as open items in `docs/ROADMAP.md`; they also go in the PR description.
- [x] T093 [P] Update the project docs as the constitution's documentation gate requires: `docs/ARCHITECTURE.md` (the mint service in `DigiByte.Wallet`, its seams and the three node API reads it uses), `docs/PROCESS_FLOWS.md` (the mint, vault refresh and expiry, and redeem flows, including "requirement changed" and the node-unavailable states), and `docs/ROADMAP.md` (the hub shipped, minting behind `DigiDollar:MintEnabled` and the labs toggle, and the release gate of T092)
  - Updated `docs/ARCHITECTURE.md`, `docs/PROCESS_FLOWS.md` and `docs/ROADMAP.md`.

---

## Phase 15: Vaults minted in DigiByte Core (watch-only, FR-051 to FR-053)

**Added 2026-12-08** after a question from review: a vault minted in DigiByte Core uses Core's own seed, so this wallet could neither see nor redeem it.

- [x] T094 Read Core's `listdescriptors` output in `src/DigiByte.Wallet/Services/DigiDollarMint/CoreDescriptors.cs`: Taproot `tr()` extended public keys grouped by key with their branches, refusing any private key (key data starting 0x00, whatever the prefix) and keys all marked for the other network (FR-051, FR-052)
- [x] T095 Search and store watched Core accounts in `DigiDollarMintService.Core.cs`: the FR-017 gap search per branch, a separate `CoreVaultCache` and `CoreWatches` in the DigiDollar state, run after the wallet's own refresh; a failed read marks only the Core list stale (FR-053)
- [x] T096 Add `src/DigiByte.Web/Pages/DigiDollarCoreVaults.razor` (paste, watched keys with Stop watching, Core vaults with redeemed ones folded) and the "From DigiByte Core" section on the Vaults tab with a count and amount; `DdVaultRow` draws a Core vault as a watch-only row with an explorer link to its mint (FR-051, FR-053)
- [x] T097 English and Spanish text, and tests in `tests/DigiByte.Wallet.Tests/DigiDollarMint/CoreVaultWatchTests.cs`: reading the paste, the private-key and wrong-network refusals saving nothing, keys matching the wallet's own Core-path derivation, the gap search, apartness from totals and redeem, a stale read, and stop watching
- [x] T098 Prove FR-051 on regtest: `MintRedeemRegtestTests.G_` has a fresh Core wallet mint with `mintdigidollar`, passes Core's real `listdescriptors` answer to `AddCoreWatchAsync`, finds the vault watch-only (branch 0, index 0) and refuses `listdescriptors true`; a legacy wallet's "non-descriptor wallets" error is explained, not called empty
- [x] T099 Document Core watching in `docs/ARCHITECTURE.md`, `docs/PROCESS_FLOWS.md` and `docs/ROADMAP.md`
- [x] T100 Node API vault list (merged from `feature/nodeapi-vault-list`, f38d34f): `GET /api/digidollar/vaults` with state filter, paging and per-state totals but no owner keys, and the status page's `/vaults` tab; documented in `docs/HOME_NODE.md` and `docs/ARCHITECTURE.md`
- [x] T101 Deleting a wallet removes its DigiDollar data (`DigiDollarStore.StorageKeys`, called from `WalletService.DeleteWalletAsync`); a vault the wallet owns is listed once, as its own, when a watched Core key also finds it
- [x] T102 Stale vault notes say why (index catching up, syncing, DigiDollar off, no node, unreachable: `DdMintNotices.StaleCause`) and Core rows show when they were last confirmed (FR-018); the Core page says when adding failed, asks before Stop watching, notes keys left out for the other network, and has Copy for the command, Paste for the box, and folds its steps once a key is watched
- [x] T103 A stale vault list is read again on the next block even when no vault is due (`DdHubView.VaultsDueForRefresh`, FR-018); stale notes have Try again (`DdStaleNote`); a ready vault on a stale list says why Redeem waits; "Didn't go through" cards show when each mint was tried and its copyable txid, newest first, older ones folded
- [x] T104 The vault page has the unlock-day reminder switch for confirming and locked vaults, so one turned off after the mint can be turned back on (`IsReminderOnAsync`, FR-047); Home shows the DGB locked in vaults under the balance, linking to the Vaults tab (`DdLockedLine`, FR-019)
- [x] T105 The redeem review says when DigiDollar change under the minimum is burned with the redeem (`DigiDollarRedeemViewModel.SmallChangeBurned`, edge case "DigiDollar spread over many outputs"); the review note text meets 4.5:1 in the light theme (SC-012)
- [x] T106 SC-012 sweep of the DigiDollar styles: upcoming mint step labels, upcoming sealing steps, the info and amount-edit icons and the amount placeholder meet 4.5:1 in light and dark; info buttons are 44 px to tap (`app.css`)

---

## Dependencies and execution order

### Phase dependencies

- **Setup (Phase 1)**: no dependencies.
- **Foundational (Phase 2)**: after Setup; blocks US1–US6.
- **US7 hub (Phase 3)**: after Setup only (T022 and T023 need nothing from Phase 2 except `LabsMintEnabled` on `DigiDollarState`, which T013 adds; do T013 first if Phase 3 starts early). Can run in parallel with Phase 2 and ship on its own.
- **US1 (Phase 4)**: after Phase 2.
- **US2 (Phase 5)**: after US1 (needs a quote).
- **US3 (Phase 6)**: after Phase 2; its merge of local attempts is fully testable once US2's `MintAttempt` writes exist, but the tracker can be built against fake attempts in parallel with US2.
- **US5 (Phase 7)**: after US3 (needs the vault list and pending-redeem merge).
- **US4 (Phase 8)**: after US2 and US3.
- **US6 (Phase 9)**: after US1, US2, US3 and US5 (covers every call).
- **Regtest (Phase 10)**: after US1–US6 and T003–T005.
- **US8 (Phase 11)**: after US1, US2 and US7 (and Phase 10 for a trustworthy screen check).
- **US9 (Phase 12)**: after US3 and US7; T078 after US8's done screen.
- **US10 (Phase 13)**: after US5 and US9.
- **Polish (Phase 14)**: after the stories it checks.

### Within each story

- Tests first, and they must fail before the code lands (Principle III).
- Models before services, services before screens.
- Commit after each task or logical group, locally only.

### Parallel opportunities

- Setup: T002–T006 all [P].
- Foundational: T007–T010 (tests) together; then T016 beside T014/T015; T018 beside T011–T013.
- The whole hub (Phase 3) beside Phase 2 and the service phases.
- US2: T036–T038 together, then T039 and T040 together.
- US3: T042–T044 together.
- US8: T060, T062–T065 and T071 together; US9: T073–T075, T078, T079 together.

---

## Parallel example: User Story 2

```text
# Write the three failing suites together:
T036 MintCoinSelectorTests.cs
T037 OwnerKeyAllocatorTests.cs
T038 MintTests.cs

# Then the two independent classes together:
T039 MintCoinSelector.cs
T040 OwnerKeyAllocator.cs

# Then the orchestration that uses both:
T041 MintAsync in DigiDollarMintService.cs
```

## Parallel example: User Story 7 (hub)

```text
T024 DdSkeleton.razor
T025 DdNodeChip.razor + DdNodeBanner.razor
T026 DdBalanceHero.razor
T027 DdActionRow.razor
T028 DdHubTabs.razor
T031 hub strings
T032 hub motion CSS
# then T029 rewrites DigiDollar.razor with them
```

---

## Implementation strategy

### First release: the hub (US7)

1. Phase 1 (Setup), then Phase 3 (US7), with T013 pulled forward.
2. Check the hub in the browser (T033) and ship it to everyone; minting is still off.

### Service MVP (US1, US2, US3, US5)

1. Phase 2 (Foundational).
2. US1 → US2 → US3 → US5, each test-first.
3. **Stop and validate**: quote, mint, see and redeem pass their unit suites.
4. Add US4 and US6, then prove everything on regtest (Phase 10).

### Screens behind the switch (US8, US9, US10)

1. US8 with the labs toggle, then US9, then US10.
2. Polish (Phase 14).
3. `MintEnabled` stays false until the design sign-off, the moderated test and the mainnet read check pass (T092).

---

## Notes

- [P] tasks touch different files and depend on no unfinished task.
- [Story] labels map each task to its user story for traceability.
- The service never accepts a fee or a destination from its caller, and never calls a Core wallet RPC or the node API's operator routes.
- Avoid: vague tasks, two tasks editing the same file at once, and cross-story dependencies that break a story's independent test.
