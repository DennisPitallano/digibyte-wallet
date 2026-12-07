# Quickstart: proving the mint and redeem foundations work

**Feature**: [spec.md](spec.md) | **Plan**: [plan.md](plan.md) | **Contracts**: [contracts/](contracts/)

Each step names the requirement or success criterion it proves. Nothing here sends a transaction to mainnet (FR-025).

## Prerequisites

- .NET 10 SDK, and Docker Desktop (or Docker on Linux).
- For step 5 only: a synced testnet26 node (`docker-compose.testnet.yml`) and a small amount of testnet DGB in a throwaway test wallet. No keys are committed.
- For step 6 only: SSH or console access to the mainnet home node (`docs/HOME_NODE.md`).

## 1. Unit tests: builders, reader, calculators, signer (SC-002, SC-003, SC-006)

```powershell
dotnet test tests/DigiByte.Crypto.Tests --filter "FullyQualifiedName~DigiByte.Crypto.Tests.DigiDollar"
```

Expected:
- Every golden vector is rebuilt byte for byte; DGB change is compared too when `feeRateIsDefault` is true.
- Every vector reads back to its facts.
- Every refusal and malformed case passes.
- The emergency-burn table holds for health 1–99.
- No test is skipped except the regtest ones (category `DdRegtest`).

## 2. Node API tests: index, states, reorg, limits (FR-016–FR-019)

```powershell
dotnet test tests/DigiByte.NodeApi.Tests --filter "FullyQualifiedName~DdVault"
```

Expected:
- The state tests pass: pending, expired, open, unlockable, redeemed.
- A reorg rolls back mints and redeems.
- 201 keys return `413 too_many_keys`.
- An index that's behind returns `503 indexer_behind`.
- Index version 2 resets to 3.

## 3. Regtest against a real node (FR-013 a, SC-004)

```powershell
docker compose up -d --build digibyted
```

```powershell
$env:DD_REGTEST = "1"; dotnet test tests/DigiByte.Crypto.Tests --filter "Category=DdRegtest"; dotnet test tests/DigiByte.NodeApi.Tests --filter "Category=DdRegtest"
```

Expected (the suite drives these through the mock oracle; research R11):
- One mint per tier, 0–9, confirms.
- A tier-0 redeem confirms after the unlock height, both a full redeem and one with DigiDollar change.
- After the price is lowered until health is below 100%:
  - A normal-burn redeem is rejected with `redemption-err-active`.
  - The emergency-burn redeem confirms.
  - A redeem one cent short of the burn is rejected.
- Rejected cases:
  - wrong `nLockTime`;
  - collateral paying the fee (`bad-collateral-release-excessive`);
  - a redeem before the unlock height;
  - a stale or altered quote, which is refused by the builder before anything is sent.
- `estimatecollateral` agrees with `CollateralCalculator` for all 10 tiers and all 4 factors (SC-006).

Tear down:

```powershell
docker compose down -v
```

The node API suite also checks that the vault index follows `invalidateblock` and `reconsiderblock` (SC-005). The same suites run in CI as the `digidollar-regtest` job. It runs on every pull request, skips itself at once when no DigiDollar path changed (research R11), and is a required check, so a failure blocks the merge.

## 4. Gather and check golden vectors (FR-006, SC-001)

On the home node, list mint and redeem txids from the DigiDollar index. Then, for each chosen txid, save the result of `getrawtransaction <txid> true` and its spent outputs into `golden-vectors.json` as described in [data-model.md](data-model.md). Expected:
- At least 6 vectors: 2 mainnet mints of different tiers, 1 mainnet full redeem, and a redeem with change and an emergency redeem where they exist.
- Each gap is filled from testnet26 or regtest and labelled by `source`.
- Step 1 passes with them.

## 5. One live round trip on testnet26 (FR-013 b, SC-004)

1. Set `DD_TESTNET=1`, `DD_TESTNET_RPC` and `DD_TESTNET_WIF` (a throwaway funded test key, never committed).
2. Run `dotnet test tests/DigiByte.Crypto.Tests --filter "FullyQualifiedName~DigiDollarTestnetRoundTripTests.MintTier0"`. It builds a tier-0 $100 mint from a quote no more than 4 blocks old, signs it, sends it and prints the txid.
3. Wait for 240 + 100 blocks, about 85 minutes.
4. Set `DD_TESTNET_MINT_TXID` and run the `RedeemTier0` test. It takes the burn from the node, then builds, signs and sends the redeem.

Expected: both confirm. Record both txids in the format record. Nothing about this test is in CI.

## 6. Deploy to the mainnet home node (FR-028, SC-005)

1. At a quiet time the maintainer picks, build and roll **only** the NodeApi container of the `dgb-mainnet` compose project. Don't touch the node container (and never stop it with less than `-t 1800`).
2. Watch the index rebuild. DigiDollar reads answer `503 indexer_behind` until it catches up (about 1.5 h).
3. Check that `/api/digidollar/health` reports a small lag.
4. For each mainnet golden vector's owner key, call `POST /api/digidollar/vaults/by-owner`. Expected: exactly the vault the reader found, with the right state. A redeemed vector shows `redeemed` with its txid.
5. Call `GET .../redeem-needs` for an open vault. Expected: `canRedeem: false`, `reason: not_unlocked`, the right `blocksToUnlock`, and `health` equal to `getprotectionstatus`.

## 7. Nothing user-visible changed (FR-024, SC-007)

```powershell
dotnet test
```

Expected: all existing suites pass. A review of the diff finds no change under `src/DigiByte.Web`, and no route, menu or text change. The builders and the new reads have no caller outside tests and the node API.
