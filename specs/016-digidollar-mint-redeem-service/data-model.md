# Data model: DigiDollar mint and redeem

All records are per wallet and network, stored in the existing encrypted `DigiDollarState` through `DigiDollarStore`. They hold public data only (FR-032): no key, seed or password. Amounts are integers: DGB in satoshis, DigiDollar in cents.

## DigiDollarState (extended)

| Field | Type | Notes |
|---|---|---|
| `Account`, `Addresses`, `Cache`, `PendingSends` | existing | unchanged |
| `MintAttempts` | list of MintAttempt | new; at most 200 kept, oldest expired dropped first |
| `PendingRedeems` | list of PendingRedeem | new |
| `VaultCache` | VaultCache? | new; last good vault list |
| `Reminders` | list of UnlockReminder | new |
| `LabsMintEnabled` | bool | new; default false (R9) |

Owner keys use the existing `Account.NextReceiveIndex` and `Addresses` (role `Owner` added to the address record), so the gap rule counts receive and owner keys together (R2).

## MintQuote (in memory)

From `CollateralQuote` (spec 015) plus wallet context.

| Field | Type | Rule |
|---|---|---|
| `AmountCents`, `Tier` | long, int | 10,000–10,000,000 ¢; tier 0–9 |
| `CollateralSats` | long | the node's wallet collateral (with 1% margin), checked by `CheckQuote` |
| `FeeSats` | long | estimate shown before build = 10,000,000; the actual fee is reported after build |
| `TotalSats` | long | collateral + fee |
| `UnlockHeight`, `UnlockDateEstimate` | int, date | build height + lock blocks + 100; 15 s blocks |
| `PriceMicroUsd`, `Health` | long, int | from the estimate |
| `Height`, `UsableUntilHeight` | int, int | quote height; height + 4 |
| `FundsCover`, `ShortfallSats` | bool, long | from unreserved confirmed coins |

## MintAttempt

| Field | Type | Notes |
|---|---|---|
| `Txid`, `RawTxHex` | string | the signed mint |
| `OwnerIndex`, `OwnerCoinType` | int, int | key index on the external DD chain |
| `AmountCents`, `Tier`, `CollateralSats`, `FeeSats` | | |
| `BuildHeight`, `UnlockHeight`, `LastMinableHeight` | int | last minable = build + 100 |
| `SpentCoins` | list of outpoint | reserved until mined or expired |
| `Rebroadcasted` | bool | once at most (R6) |
| `State` | Pending, Mined, Expired | |
| `ExpiredReason` | WindowPassed, DoubleSpent, null | |
| `CreatedAt` | timestamp | |

**Transitions**: Pending → Mined (the node lists it with a mint height) · Pending → Expired/WindowPassed (tip > LastMinableHeight and a successful read shows it not mined) · Pending → Expired/DoubleSpent (a coin spent elsewhere) · Mined → Pending (a reorg removes it and the node lists it pending again). Reservations are released on Mined (coins are spent on chain) and on Expired.

## Vault (wallet view)

Key: `(MintTxid, CollateralVout)`.

| Field | Type | Source |
|---|---|---|
| `State` | Pending, Open, Unlockable, RedeemPending, Redeemed, Expired | node state, or the local attempt for Pending/Expired |
| `CollateralSats`, `PrincipalCents`, `Tier` | | node, or attempt |
| `UnlockHeight`, `BlocksToUnlock` | int | node |
| `MintHeight`, `RedeemTxid`, `RedeemHeight`, `PendingRedeemTxid` | | node |
| `OwnerKey` (x-only hex), `OwnerIndex`, `OwnerCoinType` | | wallet |
| `ProgressPercent` | int | (tip − mint height) / (unlock − mint height), clamped 0–100 |

**State mapping**: node `pending` → Pending · `open` → Open · `unlockable` → Unlockable (or RedeemPending when `pendingRedeemTxid` is set or a local PendingRedeem exists) · `redeemed` → Redeemed · `expired` → Expired. A local attempt that the node doesn't list → Pending while inside its window, else Expired after a successful read.

## VaultCache

`Vaults` (list of Vault), `Height`, `LastConfirmedAt`, `Stale` (bool), `StaleCause` (MintUnavailable?).

## PreparedRedeem (in memory)

| Field | Type | Rule |
|---|---|---|
| `Vault` | key | |
| `BurnCents` | long | ≥ required; = required + any unavoidable change under 100 ¢ |
| `RequiredBurnCents`, `ExtraBurnCents` | long | |
| `Emergency`, `ErrRatioBps`, `Health` | bool, int, int | from `redeem-needs`, checked by `EmergencyBurnCalculator` |
| `FeeSats` | long | builder's fee at 35,000,000 sat/kB, floor 0.1 DGB |
| `CollateralReturnSats` | long | the vault's full collateral |
| `DdChangeCents` | long | 0 or ≥ 100 |
| `DdInputs`, `FeeInputs` | outpoints | chosen, not yet reserved |
| `ComputedAtHeight` | int | rebuilt if the tip is more than 4 blocks past this at confirm |

## PendingRedeem

`Txid`, `RawTxHex`, `Vault` key, `BurnCents`, `ReservedDdInputs`, `ReservedFeeInputs`, `BroadcastHeight`, `Rebroadcasted`. Removed when the node shows the vault redeemed (or on reject, with reservations released).

## UnlockReminder

`Vault` key, `Enabled` (default true), `ShownAt` (timestamp?). It shows once, when the vault first turns Unlockable.

## MintUnavailable (cause)

`IndexBehind(lagBlocks)` · `NodeSyncing` · `DigiDollarDisabled` · `Unreachable` · `NoNodeForNetwork`. Mapping in [contracts/node-api-client.md](contracts/node-api-client.md).

## Feature switch (computed)

`IsMintOn = Config.MintEnabled || State.LabsMintEnabled`. `ShowVaults = IsMintOn || MintAttempts.Any() || VaultCache.Vaults.Any()`.
