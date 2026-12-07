---

description: "Task list for 015 DigiDollar mint and redeem foundations"
---

# Tasks: DigiDollar mint and redeem foundations

**Input**: Design documents from `specs/015-digidollar-mint-redeem-foundations/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: Required.
- Constitution Principle III makes tests a merge gate for `DigiByte.Crypto`, with negative paths.
- The spec requires golden-vector tests (FR-013, SC-002), a test for every refusal and malformed input (FR-015, SC-003), and the regtest checks in CI (FR-013a, SC-004).
- In every story, write the tests first and confirm they fail before writing the implementation.

**Organization**: Tasks are grouped by user story. All five stories are P1; they're ordered by dependency.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependency on an unfinished task).
- **[Story]**:
  - US1: format record
  - US2: builders and signer
  - US3: reader
  - US4: node API vault reads
  - US5: collateral quote check

## Path Conventions

These are existing projects:
- Cryptography: `src/DigiByte.Crypto/` (new code goes in `src/DigiByte.Crypto/DigiDollar/`), with tests in `tests/DigiByte.Crypto.Tests/DigiDollar/`.
- Node API: `src/DigiByte.NodeApi/DigiDollar/` and `src/DigiByte.NodeApi/Endpoints/DigiDollarEndpoints.cs`, with tests in `tests/DigiByte.NodeApi.Tests/`.

The DigiByte Core v9.26.7 source references are in [research.md](research.md); line numbers are at tag `v9.26.7`.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Branch, folders, test plumbing.

- [X] T001 Create branch `feature/015-digidollar-mint-redeem` from `main`, after `docs/015-clarify` has merged. Confirm `dotnet build` and `dotnet test` pass at the start.
- [X] T002 [P] Create the folders `src/DigiByte.Crypto/DigiDollar/` and `src/DigiByte.Crypto/DigiDollar/Models/`, and `tests/DigiByte.Crypto.Tests/DigiDollar/` and `tests/DigiByte.Crypto.Tests/DigiDollar/Vectors/`. Add `Vectors/*.json` as `CopyToOutputDirectory=PreserveNewest` in `tests/DigiByte.Crypto.Tests/DigiByte.Crypto.Tests.csproj`.
- [X] T003 [P] Add the shared test helper `tests/Shared/RegtestNode.cs`, and link it into both test projects with `<Compile Include="..\Shared\RegtestNode.cs" Link="Shared\RegtestNode.cs" />` in `tests/DigiByte.Crypto.Tests/DigiByte.Crypto.Tests.csproj` and `tests/DigiByte.NodeApi.Tests/DigiByte.NodeApi.Tests.csproj`. A linked source file keeps one copy without one test project referencing another:
  - It's a JSON-RPC client for the `docker-compose.yml` regtest node: `DD_REGTEST=1` turns it on, and `DD_REGTEST_RPC` (default `http://127.0.0.1:18443`) sets the address. It uses the regtest credentials already in `docker-compose.yml`.
  - It wraps `generatetoaddress`, `sendrawtransaction`, `testmempoolaccept`, `getrawtransaction`, `getblockhash`, `invalidateblock`, `reconsiderblock`, `enablemockoracle`, `setmockoracleprice`, `estimatecollateral`, `getprotectionstatus`, and the regtest node wallet's `createwallet` and `mintdigidollar` (for setup vaults that don't need this project's builders).
  - Mark every test that uses it with `[Trait("Category", "DdRegtest")]`, and skip it when `DD_REGTEST` isn't `1`, following `DigiDollarRegtestAcceptanceTests.cs`.
- [X] T004 [P] Create `tests/DigiByte.Crypto.Tests/DigiDollar/Vectors/golden-vectors.json` as an empty array, plus `tests/DigiByte.Crypto.Tests/DigiDollar/GoldenVectors.cs`.
  - `GoldenVectors.cs` loads the file into records with the fields in data-model.md "GoldenVector": `id`, `network`, `kind` (`mint`, `redeem-full`, `redeem-change` or `redeem-err`), `block`, `height`, `txid`, `hex`, `spentOutputs[]`, `facts`, `feeRateIsDefault`, `feeSats`, `buildHeight?` and `source` (`mainnet-chain`, `testnet26-chain` or `regtest-core-wallet`).
  - It also exposes them as xUnit `MemberData`.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: The consensus tables, the collateral script and owner-key derivation. Every story uses them.

**⚠️ CRITICAL**: No user story work can start until this phase is done.

### Tests first

- [X] T005 [P] Write `tests/DigiByte.Crypto.Tests/DigiDollar/DigiDollarConsensusTests.cs`:
  - Every tier in research R3 maps index ↔ lock blocks ↔ ratio: 240/1000, 172800/500, 518400/400, 1036800/350, 2102400/300, 4204800/275, 6307200/250, 10512000/225, 14716800/212, 21024000/200.
  - An unknown index or lock-block count returns `null`.
  - `UnlockHeight(build, tier) = build + lockBlocks + 100`, and `LastMintableHeight(unlock, tier) = unlock − lockBlocks`.
  - The real mint at height 24,402,725 (tier 4, unlock 26,505,184) is still mintable at that height.
  - `For(network)` returns `MinOutputCents` 100, `MinMintCents` 10,000, `MaxMintCents` 10,000,000, `ConfirmationBufferBlocks` 100, and `DdCoinType` 20 on mainnet and 1 on testnet and regtest.
- [X] T006 [P] Write `tests/DigiByte.Crypto.Tests/DigiDollar/CollateralScriptTests.cs`:
  - The Normal and ERR leaf bytes equal the templates in research R2. The opcodes 0xbb, 0xbc and 0xbe are written as raw bytes, and the numbers are minimally encoded.
  - The internal key equals the NUMS x-only `50929b74c1a04954b78b4b6035e97a5e078a5a0f28ec96d547bfee9ace803ac0`.
  - The output key equals a hand-computed BIP341 tree (TapLeaf and TapBranch tagged hashes with the two branches sorted, then TapTweak).
  - The Normal control block verifies against the output key.
  - `ScriptPubKey` for the known mainnet mint `c59a6716…f011` (already in `DdTxParserTests`) equals its collateral output. Take the facts from its data output.
  - An owner key that isn't a valid x-only point is refused.
- [X] T007 [P] Extend `tests/DigiByte.Crypto.Tests/DigiDollarKeyDerivationTests.cs`:
  - The new untweaked-key accessor returns, for index i, an x-only public key whose BIP86 tweak equals the existing receive key. Check this against the Core vectors from spec 001 for coin type 0, and against the wallet's own coin type 20.
  - Negative paths: wrong network, wrong coin type for the network, and a negative index.

### Implementation

- [X] T008 [P] Implement `src/DigiByte.Crypto/DigiDollar/LockTier.cs` and `src/DigiByte.Crypto/DigiDollar/DigiDollarConsensus.cs`. Follow data-model.md "LockTier", "DigiDollarNetwork", and `contracts/crypto-api.md` "Consensus tables":
  - There's one static tier table, the same for all networks.
  - Include `TierByIndex`, `TierByLockBlocks`, `UnlockHeight`, `LastMintableHeight` and `For(Network)` for mainnet, testnet26 and regtest.
  - Constants: `MIN_DD_TX_FEE` 10,000,000; `MIN_DD_FEE_RATE` 35,000,000 sat/kB; `DUST_THRESHOLD` 1,000; `COLLATERAL_DUST` 546; `MAX_FEE_RATIO` 0.5; `MINT_LOCK_CONFIRMATION_BUFFER_BLOCKS` 100.
  - Confirm the lock-block counts against `collateralRatios` in Core's `src/consensus/digidollar.h` (v9.26.7). If they differ, fix both the code and research R3. Makes T005 pass.
- [X] T009 Implement `src/DigiByte.Crypto/DigiDollar/CollateralScript.cs` per `contracts/crypto-api.md`:
  - `For(unlockHeight, principalCents, ownerXOnly)` builds both leaves as `TapScript` with leaf version 0xC0.
  - It builds a `TaprootSpendInfo` with NBitcoin's `TaprootBuilder`: NUMS internal key, both leaves at depth 1, in the order Core's `src/digidollar/scripts.cpp` adds them.
  - It exposes `ScriptPubKey`, `NormalLeaf`, `ErrLeaf` and `NormalControlBlock`.
  - Reuse the push-number helpers in `src/DigiByte.Crypto/Transactions/DigiDollarScripts.cs`. Makes T006 pass.
- [X] T010 [P] Add an untweaked owner-key accessor to `src/DigiByte.Crypto/KeyGeneration/DigiDollarKeyDerivation.cs`: `(Key untweakedPrivate, byte[] ownerXOnly)` for external index i on a given coin type. Keep it internal to Crypto plus `InternalsVisibleTo` the tests, unless spec 016 needs it public. Makes T007 pass.
- [X] T011 [P] Add the shared models to `src/DigiByte.Crypto/DigiDollar/Models/`:
  - `CoinInput` (outpoint, value, scriptPubKey) and `DdCoinInput` (`CoinInput` + amountCents).
  - `BuildResult`: `Built(Transaction unsigned, IReadOnlyList<TxOut> spentOutputs, long feeSats, long? dgbChangeSats, long? ddChangeCents)` | `Refused(string reason, string detail)`. A refusal never carries a transaction.
  - `VaultFacts` and `RedeemFacts`, with the fields in data-model.md.
  - `CollateralEstimate` and `CollateralQuote` (`Quote` with `UsableUntilHeight = Height + 4` | `NoQuote(reason)`).

**Checkpoint**: The tier table, collateral script and owner keys pass their tests. The stories can start.

---

## Phase 3: User Story 3 - Read a vault back from the chain (Priority: P1)

**Goal**: A pure reader that classifies a transaction as mint, redeem, neither or invalid, and returns vault facts or closing facts (FR-011, FR-014, FR-015).

**Why first**: US1 uses the reader to check the golden vectors, and the US4 index stores what the reader returns (research R9).

**Independent Test**: `dotnet test tests/DigiByte.Crypto.Tests --filter "FullyQualifiedName~VaultReader"` passes on the known mainnet mint plus synthetic mints and redeems, and every malformed case returns `Invalid`.

### Tests for User Story 3

- [X] T012 [P] [US3] Write `tests/DigiByte.Crypto.Tests/DigiDollar/VaultReaderTests.cs`, happy paths:
  - The known mainnet mint `c59a6716…f011` decodes to 50,000 cents, tier 4, unlock 26,505,184, the owner key, the collateral outpoint and amount, and the DD output.
  - A synthetic full redeem has no data output, so `DdChangeCents = 0`.
  - A synthetic redeem with change reads `"DD" 3 <change>`.
  - Burned cents = DD inputs (from the `ddInputCents` callback) − change.
  - A transfer (type 2) and a plain DGB transaction return `Neither`.
  - A mint with the change output before the collateral is still read, because the collateral is found by script.
- [X] T013 [P] [US3] Add the malformed-input tests to `tests/DigiByte.Crypto.Tests/DigiDollar/VaultReaderTests.cs` (FR-015). Each must return the named `Invalid(reason)` and never a vault:
  - a truncated data output → `truncated`
  - a wrong `"DD"` marker → `bad_marker`
  - an unknown tier → `unknown_tier`
  - a collateral script that doesn't match the payload → `script_payload_mismatch`
  - two DD data outputs → `duplicate_data_output`
  - extra pushes after the owner key → `trailing_bytes`
  - a DD output whose amount isn't the principal, or whose key isn't the owner key tweaked → `dd_output_mismatch`
  - a redeem carrying the old `OP_DIGIDOLLAR` data output → `legacy_redeem_data`
  - a mint read with the wrong network's parameters → refused

### Implementation for User Story 3

- [X] T014 [US3] Add mint-payload and redeem-payload parsers to `src/DigiByte.Crypto/Transactions/DigiDollarScripts.cs`:
  - Mint: `OP_RETURN "DD" 1 <cents> <unlock> <tier> <owner32>`. Redeem: `OP_RETURN "DD" 3 <change>`.
  - Script numbers must be minimally encoded, with no trailing pushes.
  - Use the existing transfer-amount parser as the model.
- [X] T015 [US3] Implement `src/DigiByte.Crypto/DigiDollar/VaultReader.cs` and `src/DigiByte.Crypto/DigiDollar/Models/ReadResult.cs` per `contracts/crypto-api.md` "Reader" and data-model.md "VaultFacts", "RedeemFacts" and "ReadResult".
  - The type comes from `nVersion` (`& 0xFFFF == 0x0770`, type = `nVersion >> 24`).
  - For a mint, rebuild `CollateralScript.For(...)` and require it to appear exactly once among the outputs. Require exactly one DD output equal to the principal, paying to the owner key tweaked.
  - For a redeem, the closed outpoint is input 0.
  - It's pure (FR-012). Makes T012 and T013 pass.

**Checkpoint**: The reader is complete and testable on its own.

---

## Phase 4: User Story 1 - A written, verified description of mint and redeem (Priority: P1) 🎯 MVP

**Goal**: The format record and at least 6 golden vectors, with each rule marked as confirmed on chain or source only (FR-001–FR-006, SC-001).

**Independent Test**:
- Every rule in `docs/research/digidollar-mint-redeem-format.md` cites a txid or a source file.
- `GoldenVectorReaderTests` reads every vector to its recorded facts.

### Tests for User Story 1

- [X] T016 [P] [US1] Write `tests/DigiByte.Crypto.Tests/DigiDollar/GoldenVectorReaderTests.cs`:
  - For every vector in `golden-vectors.json`, `VaultReader` returns exactly the recorded `facts`.
  - Every vector has a `source`, `network`, `block` and `txid`, and its hex hashes to that txid.
  - The minimum set is present: at least 2 mints of different tiers, 1 `redeem-full`, and `redeem-change` / `redeem-err` or a recorded reason why there isn't one.
  - The file holds at least 6 vectors in total (FR-006).
  - No field anywhere in the file looks like a private key (WIF or xprv). Covers FR-026.

### Implementation for User Story 1

- [X] T017 [US1] Find candidate vectors on the mainnet home node's DigiDollar index: mint (type 1) and redeem (type 3) txids, from the `dd_tx` table or the NodeApi history reads, read-only.
  - Choose at least two mints of different tiers (including `c59a6716…f011`), one full redeem, and a redeem with DigiDollar change if one exists.
  - Note the block, height and txid of each in a scratch list. Don't read or copy any node RPC credentials.
- [X] T018 [US1] For each chosen txid, record in `tests/DigiByte.Crypto.Tests/DigiDollar/Vectors/golden-vectors.json`:
  - The raw hex and block from `getrawtransaction <txid> true`.
  - The spent outputs (value, scriptPubKey, and DD cents for DD inputs) from the funding transactions.
  - The `facts` and the `feeSats`.
  - `feeRateIsDefault`: true when the fee equals `DigiDollarFeeEstimator.Fee` for that transaction. Fill it in once T028 exists; until then, write `null`.
  - For mints, `buildHeight = unlock − lockBlocks − 100`.
- [ ] T019 [US1] Fill the gaps from testnet26: a redeem with change, or any tier mainnet hasn't shown. Do it the same way as T018, with `source: "testnet26-chain"`. The emergency-redeem vector comes from the US2 regtest suite (T034), with `source: "regtest-core-wallet"`.
  - Status 2026-12-07: no testnet26 gap is left, because mainnet supplied mints at every tier, a full redeem and a redeem with change. Still open: the emergency-redeem vector. The regtest suite's emergency redeem was made by our builder, not by Core's wallet, so it isn't a `regtest-core-wallet` vector. Core's wallet can't make one on regtest either: at 4% health `redeemdigidollar` burns only the principal and its own mempool rejects the result (`bad-collateral-release-partial-burn`, 10,000 < 12,500). The RPC takes health from the ERR state or `GetCurrentSystemHealth`, not from what consensus checks. Blocked until Core fixes this, or until a real emergency redeem appears on testnet26 or mainnet.
  - T059 done 2026-12-07: quickstart §1–3 ran locally, `digidollar-regtest` is green on PR #165, the PR is marked security-relevant, and all 12 golden vectors are byte-exact, so none are listed as differing.
- [X] T020 [US1] Write `docs/research/digidollar-mint-redeem-format.md` (FR-001–FR-005). It covers:
  - The mint and redeem layout, scripts and NUMS key, the data payloads and version marker, the unlock-height rule and confirmation window.
  - The tiers, health factor bands, collateral formula and rounding, and the 1% margin.
  - The limits and minimum DD output per network.
  - The fee policy, with Core's exact formula from research R6.
  - The redeem consensus rules, the emergency burn and its 125% cap, Thaw Day as passed, and the post-quantum plan as "planned, not built".
  - Each rule gets a column for "confirmed on chain (txid)" or "source only (file:line @ v9.26.7)".
  - A conflicts table listing both sides and the rule chosen (the chain wins).
  - A list of the unconfirmed rules the builders depend on, so SC-001 can be measured: at least 90% must be confirmed.
- [X] T021 [US1] Link the format record from `specs/015-digidollar-mint-redeem-foundations/research.md` (header) and from `docs/ARCHITECTURE.md`'s DigiDollar section.

**Checkpoint**: The formats are written down and checked against the chain. MVP delivered.

---

## Phase 5: User Story 2 - Build mint and redeem transactions that match the chain exactly (Priority: P1)

**Goal**: Pure mint and redeem builders, Core's fee calculation, the emergency-burn calculator and signing, proven against the golden vectors, on regtest in CI, and once on testnet26 (FR-007–FR-010a, FR-012–FR-015, FR-022a, FR-022b, SC-002–SC-004).

**Independent Test**:
- `dotnet test tests/DigiByte.Crypto.Tests --filter "FullyQualifiedName~DigiDollar"` rebuilds every vector byte for byte and covers every refusal.
- With the regtest node up, `DD_REGTEST=1 … --filter Category=DdRegtest` confirms the valid cases and rejects the invalid ones.

### Tests for User Story 2

- [X] T022 [P] [US2] Write `tests/DigiByte.Crypto.Tests/DigiDollar/DigiDollarFeeEstimatorTests.cs`:
  - Hand-computed cases of `vsize0 = floor((base×3 + base + 110×inputs)/4)`, `vsize = vsize0 + floor(vsize0×35/100)` and `fee = max(floor(vsize × 35_000_000 / 1000), 10_000_000)`, with `base` the size of the unsigned transaction without witness.
  - The 0.1 DGB floor applies for typical 1–5 input mints.
  - Every golden vector with `feeRateIsDefault: true` gets its recorded `feeSats`.
- [X] T023 [P] [US2] Write `tests/DigiByte.Crypto.Tests/DigiDollar/EmergencyBurnCalculatorTests.cs`:
  - `RatioBps`: health ≥ 100 → 10000; 95–99 → 9500; 90–94 → 9000; 85–89 → 8500; below 85 → 8000.
  - `Required(p, h)` = p when h ≥ 100, else `ceil(p × 10000 / bps)`. Check every health from 1 to 99, for p in {100, 10000, 50000, 10000000} (SC-006).
  - The result is never above `p × 1.25`.
  - p ≤ 0 returns 0.
- [X] T024 [P] [US2] Write `tests/DigiByte.Crypto.Tests/DigiDollar/MintBuilderTests.cs`:
  - Golden: for each mint vector, build from its facts plus inputs taken from the vector. Outputs, order, scripts, amounts and payload must equal it; DGB change must equal it when `feeRateIsDefault`. Covers SC-002.
  - Refusals, one test each (data-model.md "MintRequest"), each returning `Refused` with no transaction:
    - `amount_out_of_range` (9,999 and 10,000,001 cents), `unknown_tier`. (`dd_output_below_minimum` stays in the builder as a guard but can't trigger for a mint, since the 10,000-cent minimum mint is above the 100-cent minimum output; it's tested through the redeem's DigiDollar change in the redeem builder tests.)
    - `quote_mismatch`, `quote_stale` (build height − quote height = 5)
    - `collateral_below_requirement`, and collateral below 546
    - `multisig_not_supported` (a P2WSH/P2SH funding input), `insufficient_funds`
    - `no_change_address`, `wrong_network`, `invalid_owner_key`
    - fee above 50% of the inputs
  - Change below 1,000 sats goes to the fee and no change output is made.
- [X] T025 [P] [US2] Write `tests/DigiByte.Crypto.Tests/DigiDollar/RedeemBuilderTests.cs`:
  - Golden: for each redeem vector, the outputs and the presence or absence of the data output equal the real transaction. DGB change matches when `feeRateIsDefault`.
  - For every built redeem:
    - `nLockTime == UnlockHeight`
    - inputs in the order collateral, DD, fee, with sequence `0xFFFFFFFE` on the collateral and DD inputs and `0xFFFFFFFF` on the fee inputs
    - output 0 returns the full collateral
    - DD change, when there is some, is a DD output followed by `"DD" 3 <change>`
    - at least one DGB output
    - DGB outputs ≤ collateral + fee inputs
  - Refusals (data-model.md "RedeemRequest"), each returning `Refused` with no transaction:
    - `not_unlocked`, `burn_mismatch` (the required burn differs from `EmergencyBurnCalculator`), `burn_above_cap`
    - `dd_inputs_short`, `dd_change_below_minimum`, `insufficient_fee_inputs`
    - `no_change_address` (spec acceptance 8), `wrong_network`, `multisig_not_supported`
- [X] T026 [P] [US2] Write `tests/DigiByte.Crypto.Tests/DigiDollar/DigiDollarSignerTests.cs`:
  - `SignMint` gives valid key-path/P2WPKH witnesses. Verify them with NBitcoin's script evaluator on the non-DigiDollar inputs.
  - `SignRedeem`: input 0's witness is `[sig64, NormalLeaf, NormalControlBlock]`. The signature verifies under BIP340 against the owner key, over the BIP341 script-path sighash (`SIGHASH_DEFAULT`, Normal leaf hash, all spent outputs).
  - The DD and fee inputs verify by key path.
  - Negative paths:
    - signing input 0 with the **tweaked** owner key gives a signature that doesn't verify against the owner key;
    - an owner key whose x-only key differs from the collateral's is refused before signing;
    - the ERR leaf never appears in a witness;
    - a missing or short spent-outputs list is refused.
- [X] T027 [US2] Write `tests/DigiByte.Crypto.Tests/DigiDollar/BuildReadRoundTripTests.cs`: for random valid mint and redeem requests (seeded), `VaultReader.Read(builder output)` returns facts equal to the request (US3 acceptance 5).

### Implementation for User Story 2

- [X] T028 [P] [US2] Implement `src/DigiByte.Crypto/DigiDollar/DigiDollarFeeEstimator.cs` exactly as in research R6 and `contracts/crypto-api.md`. There's no fee-rate parameter (FR-007b). Makes T022 pass.
- [X] T029 [P] [US2] Implement `src/DigiByte.Crypto/DigiDollar/EmergencyBurnCalculator.cs` (`RatioBps`, `Required`) from Core's `src/consensus/err.cpp:100`. Use `Int128` for the multiplication. Makes T023 pass.
- [X] T030 [P] [US2] Add `MintRequest` and `RedeemRequest` to `src/DigiByte.Crypto/DigiDollar/Models/`, with the fields in data-model.md.
- [X] T031 [US2] Implement `src/DigiByte.Crypto/DigiDollar/MintBuilder.cs` per research R1:
  - Run every validation in data-model.md "MintRequest" first.
  - Version `0x0770 | (1<<24)`. Inputs = the funding coins in the caller's order.
  - Outputs: collateral (`CollateralScript.For(UnlockHeight(build, tier), cents, owner)`), then the zero-value DD P2TR to the owner key tweaked (reuse `DigiDollarScripts`), then the mint data output, then change.
  - Two-pass fee as Core does (`txbuilder.cpp:515–548`). Change below 1,000 goes to the fee. Refuse a fee above 50% of the inputs.
  - Makes T024 pass.
- [X] T032 [US2] Implement `src/DigiByte.Crypto/DigiDollar/RedeemBuilder.cs` per research R4:
  - Run the validations in data-model.md "RedeemRequest", including `EmergencyBurnCalculator.Required(principal, health) == RequiredBurnCents` and the 125% cap.
  - Version `0x0770 | (3<<24)`, `nLockTime = UnlockHeight`.
  - Inputs: collateral, then DD inputs (`0xFFFFFFFE`), then fee coins (`0xFFFFFFFF`).
  - Outputs: the full collateral to `CollateralDestination`; then, when change > 0, the DD change output and `"DD" 3 <change>`; then fee change (at least 1,000) to `ChangeAddress`. The change address is required.
  - The fee comes from the fee coins only.
  - Throw on a failed post-build check (data-model.md).
  - Makes T025 pass.
- [X] T033 [US2] Implement `src/DigiByte.Crypto/DigiDollar/DigiDollarSigner.cs` per research R7 and `contracts/crypto-api.md` "Signer":
  - `SignMint`: key path, or P2WPKH where the funding input is P2WPKH.
  - `SignRedeem`: input 0 uses NBitcoin's `TaprootExecutionData` with the Normal leaf hash, a `TaprootReadyPrecomputedTransactionData` over all spent outputs, and `Key.SignTaprootScriptSpend` with the untweaked owner key; the witness is `[sig, leaf, controlBlock]`. The other inputs are signed by key path as `DigiDollarTransferBuilder` does.
  - Refuse an owner key that doesn't match the collateral.
  - Makes T026 and T027 pass.
- [X] T034 [US2] Write `tests/DigiByte.Crypto.Tests/DigiDollar/DigiDollarMintRedeemRegtestTests.cs`. It's marked `[Trait("Category","DdRegtest")]` and uses `RegtestNode` from T003. Cases (research R11, quickstart §3):
  1. `enablemockoracle true`, then a high price; fund a test wallet by mining.
  2. Mint each tier 0–9 with `MintBuilder` and `DigiDollarSigner`, quoting from `estimatecollateral` at most 4 blocks old; every mint confirms.
  3. Mine 340 blocks, then redeem the tier-0 vault in full; it confirms. Then mint a tier-0 vault, send part of its DD, and redeem it with DD change; it confirms.
  4. Lower the price until `getprotectionstatus` shows health below 100%:
     - a normal-burn redeem is rejected with `redemption-err-active`;
     - a redeem burning `EmergencyBurnCalculator.Required − 1` is rejected;
     - the full emergency redeem confirms. Save its hex and spent outputs as the `redeem-err` golden vector (T019).
  5. These are rejected with the expected reason:
     - `nLockTime ≠ unlock`;
     - collateral paying the fee (`bad-collateral-release-excessive`), using a hand-modified transaction;
     - a redeem before unlock;
     - a long-tier redeem attempt before unlock.
- [X] T035 [US2] Create `.github/workflows/digidollar-regtest.yml` (FR-013):
  - Trigger on **every** `pull_request` to `main`, with no workflow-level `paths:` filter. A required check with a path filter never runs on other pull requests and leaves them waiting forever.
  - Runs on `ubuntu-latest`.
  - Steps:
    1. Check out with `fetch-depth: 0`.
    2. Path gate: `git diff --name-only origin/${{ github.base_ref }}...HEAD`, matched against `src/DigiByte.Crypto/`, `src/DigiByte.NodeApi/DigiDollar/`, `src/DigiByte.NodeApi/Endpoints/DigiDollarEndpoints.cs`, `tests/DigiByte.Crypto.Tests/DigiDollar/`, `tests/DigiByte.NodeApi.Tests/Dd`, `docker/digibyted/` and the workflow file. If nothing matches, the job prints "no DigiDollar changes" and ends successfully; every later step is conditional on a match. No third-party action is used.
    3. Set up .NET 10.
    4. `docker compose up -d --build digibyted`.
    5. Wait for the healthcheck, up to 3 min.
    6. `dotnet test tests/DigiByte.Crypto.Tests --filter "Category=DdRegtest"` and `dotnet test tests/DigiByte.NodeApi.Tests --filter "Category=DdRegtest"`, with `DD_REGTEST=1`.
    7. Always run `docker compose down -v`.
  - No repository secrets.
  - After the workflow has run once on the PR, the maintainer adds `digidollar-regtest` as a **required status check** in `main`'s branch protection (FR-013). Record this in the PR description.
- [X] T036 [US2] Make sure the default `dotnet test` in `.github/workflows/wallet-tests.yml` doesn't run the `DdRegtest` or `DdTestnet` categories. They skip without `DD_REGTEST=1` / `DD_TESTNET=1`; confirm that, or add `--filter "Category!=DdRegtest&Category!=DdTestnet"` if any of them would fail rather than skip.
- [X] T037 [US2] Write `tests/DigiByte.Crypto.Tests/DigiDollar/DigiDollarTestnetRoundTripTests.cs`, an opt-in test marked `[Trait("Category","DdTestnet")]` that runs only with `DD_TESTNET=1`. It's a test rather than a console app, so no new project is added (plan: "No new project").
  - `DD_TESTNET_RPC` gives the testnet26 node's address. `DD_TESTNET_WIF` gives a throwaway funded test key, never committed or logged.
  - `MintTier0`: builds and signs a tier-0 $100 mint from a fresh `estimatecollateral`, sends it, and prints the txid.
  - `RedeemTier0`: given `DD_TESTNET_MINT_TXID`, and once the tip is at or past the unlock height (240 + 100 blocks later), asks the node for health, builds and signs the redeem, sends it, and prints the txid.
  - It logs no keys (FR-026).
- [ ] T038 [US2] Run the testnet26 round trip once with T037. Record both txids, the heights and the fees in `docs/research/digidollar-mint-redeem-format.md`, and add the two transactions to `golden-vectors.json` as `testnet26-chain` vectors (FR-013b, SC-004).

**Checkpoint**: Mints and redeems are built, signed and accepted by real DigiByte Core nodes. The regtest suite is green in CI.

---

## Phase 6: User Story 4 - Find a wallet's vaults through the node API (Priority: P1)

**Goal**: The node API indexes vaults (using `VaultReader`) and offers vaults-by-owner and redeem-needs reads (FR-016–FR-019, SC-005).

**Independent Test**: `dotnet test tests/DigiByte.NodeApi.Tests --filter "FullyQualifiedName~DdVault"` passes on synthetic chains: states, reorg, limits, behind/not synced.

### Tests for User Story 4

- [X] T039 [P] [US4] Write `tests/DigiByte.NodeApi.Tests/DdVaultIndexTests.cs`, using the patterns and `DdTestTx` helpers in `DdIndexStoreTests.cs`:
  - Connecting a block with a mint inserts a `dd_vault` row with every column from data-model.md.
  - A block with its redeem sets `redeem_txid`, `redeem_height`, `dd_burned_cents` and `dd_change_cents`.
  - Disconnecting the redeem block clears `redeem_*`; disconnecting the mint block deletes the row.
  - A store at `user_version` 2 resets to 3, and `dd_vault` is emptied with the other tables.
  - `owner_key` lookups use `ix_dd_vault_owner`.
- [X] T040 [P] [US4] Write `tests/DigiByte.NodeApi.Tests/DdVaultReadHandlersTests.cs` for vaults-by-owner, per `contracts/vaults-by-owner.md`:
  - 200 keys answer 200 and 201 keys answer `413 too_many_keys`.
  - Missing or empty `ownerKeys` → `400 invalid_request`; a bad key → `400 invalid_owner_key` with the bad entries.
  - Index more than 6 blocks behind → `503 indexer_behind {lagBlocks}`; node in IBD → `503 node_not_synced`; disabled → `503 digidollar_disabled`.
  - Every key asked for is present (`[]` when empty), and a key not asked for never appears.
  - States as in research R14: `pending` (mempool), `expired` (seen in the mempool, `tip ≥ unlock − lockBlocks`, not mined), `open`, `unlockable` (`tip ≥ unlock`), `redeemed`; and `pendingRedeemTxid` when a redeem is in the mempool.
  - `blocksToUnlock = max(0, unlock − height)`.
  - A 200-key request against a store holding 10,000 vaults answers in under 1 s (plan Performance Goals).
- [X] T041 [P] [US4] Add redeem-needs tests to `tests/DigiByte.NodeApi.Tests/DdVaultReadHandlersTests.cs`, per `contracts/vault-redeem-needs.md`, with a fake `getprotectionstatus`:
  - Health ≥ 100 → `requiredBurnCents = principal`.
  - Health 87 with `err_ratio_bps` 8500 and principal 50,000 → 58,824.
  - `err_ratio_bps` null → `canRedeem:false, reason:"err_unavailable"`.
  - Before unlock → `not_unlocked` with the right `blocksToUnlock`.
  - Redeemed → `redeemed`; a redeem in the mempool → `redeem_pending`; a mempool-only mint → `not_mined`.
  - Unknown outpoint → `404 vault_not_found`; bad txid → `400 invalid_outpoint`; RPC failure or a missing field → `502 node_error`.

### Implementation for User Story 4

- [X] T042 [US4] Extend `src/DigiByte.NodeApi/DigiDollar/DdIndexStore.cs`:
  - Add `dd_vault` with the columns in data-model.md, PK `(mint_txid, collateral_vout)`, and `CREATE INDEX ix_dd_vault_owner ON dd_vault(owner_key)`.
  - `IndexVersion = 3`, and add `dd_vault` to the delete list in `ResetIfOlderVersion`.
  - Add `InsertVault`, `MarkVaultRedeemed`, `RollbackVaults(height)`, `GetVaultsByOwners(keys)` and `GetVault(outpoint)`. Makes T039 pass with T043.
- [X] T043 [US4] In `src/DigiByte.NodeApi/DigiDollar/DdTxParser.cs` and `src/DigiByte.NodeApi/DigiDollar/DdIndexSync.cs`:
  - For type 1 and type 3 transactions, call `DigiByte.Crypto.DigiDollar.VaultReader` (research R9) and store the `VaultFacts` and `RedeemFacts`. Get DD input cents from `dd_output`.
  - Check `mint_height ≤ LastMintableHeight(unlock, tier)`, and log and skip a mint that fails it, because consensus wouldn't have accepted it.
  - Roll back on disconnect.
  - Keep the transfer handling and the PR #159 full-redeem spend fix unchanged; the existing `DdTxParserTests` must still pass.
- [X] T044 [US4] Extend `src/DigiByte.NodeApi/DigiDollar/DdMempoolOverlay.cs` with `PendingMints` (by owner), `PendingRedeems` (by collateral outpoint) and an in-memory `SeenMints`, kept until expiry plus 100 blocks (data-model.md "Mempool overlay additions").
- [X] T045 [US4] Add `GetProtectionStatusAsync` to `src/DigiByte.NodeApi/DigiDollar/RpcDdChainSource.cs` and `src/DigiByte.NodeApi/DigiDollar/IDdChainSource.cs`. It returns `err.current_ratio`, `err.err_ratio_bps` (nullable) and `err.required_burn_per_10000` (nullable) from `getprotectionstatus`.
- [X] T046 [US4] Implement `src/DigiByte.NodeApi/DigiDollar/DdVaultReadHandlers.cs` with `ByOwner` and `RedeemNeeds`, following `contracts/vaults-by-owner.md` and `contracts/vault-redeem-needs.md`:
  - Reuse the `Error`, `Disabled` and `IndexBehind` patterns from `DigiDollarReadHandlers.cs`, with `MaxOwnerKeys = 200`.
  - The burn is `principal` when `errRatioBps == 10000`, else `ceil(principal × 10000 / errRatioBps)`. There's no health-to-ratio table in the node API (research R10).
  - States are computed at read time (research R14).
  - Makes T040 and T041 pass.
- [X] T047 [US4] Map the routes in `src/DigiByte.NodeApi/Endpoints/DigiDollarEndpoints.cs`:
  - `group.MapPost("/vaults/by-owner", DdVaultReadHandlers.ByOwner)` and `group.MapGet("/vaults/{mintTxid}/{collateralVout:int}/redeem-needs", DdVaultReadHandlers.RedeemNeeds)`.
  - Public, with the same rate limit and CORS as `/addresses/utxos`, and not wallet-scoped.
  - Make sure request bodies aren't logged (check the request-logging middleware).
- [X] T048 [US4] Write `tests/DigiByte.NodeApi.Tests/DdVaultRegtestReorgTests.cs`, using the shared `RegtestNode` (T003), marked `[Trait("Category","DdRegtest")]` and run in the `digidollar-regtest` CI job (SC-005):
  - Run the DigiDollar indexer against the regtest node from `docker-compose.yml`.
  - Mint a tier-0 vault and mine it: the vault is `open`. After the unlock height it's `unlockable`.
  - Redeem it and mine the redeem: it's `redeemed`.
  - `invalidateblock` the redeem's block: back to `unlockable` (or `pendingRedeemTxid` once the redeem returns to the mempool).
  - `invalidateblock` the mint's block: the vault drops out of the index (it shows as `pending` while the mint is back in the mempool).
  - `reconsiderblock` both: the vault is `redeemed` again with the same txid and height.

**Checkpoint**: The node API answers vault questions for any owner key, with honest "behind" answers.

---

## Phase 7: User Story 5 - A collateral quote the wallet can check (Priority: P1)

**Goal**: A pure collateral calculator and a quote check against the node's `estimatecollateral` (FR-020–FR-022b, SC-006).

**Independent Test**:
- `dotnet test tests/DigiByte.Crypto.Tests --filter "FullyQualifiedName~CollateralCalculator"` passes, and altered estimates give `NoQuote`.
- `T053`'s regtest suite agrees with `estimatecollateral` for 10 tiers × 4 factors.

### Tests for User Story 5

- [X] T049 [P] [US5] Write `tests/DigiByte.Crypto.Tests/DigiDollar/CollateralCalculatorTests.cs`:
  - `FactorBps`: below 110 → 20000; 110–119 → 15000; 120–149 → 12500; 150 and up → 10000. Test the edges at 109/110, 119/120 and 149/150.
  - `EffectiveRatio = ceil(base × bps / 10000)` for all tiers and bands.
  - `RequiredSats` matches Core's `CalculateRequiredCollateral` (`src/digidollar/validation.cpp:920`), with hand-worked cases including rounding at a price that doesn't divide evenly.
  - `WithWalletMargin(x) = floor(x × 101 / 100)`.
  - `CheckQuote`: a consistent estimate → `Quote` with `UsableUntilHeight = Height + 4`. Otherwise `NoQuote` with the reason: `restricted:<reason>`, `factor_band_mismatch`, `minimum_mismatch` (off by 1 sat), `margin_mismatch`, `missing_field`.

### Implementation for User Story 5

- [X] T050 [US5] Read Core's `CalculateRequiredCollateral` and `GetEffectiveCollateralRatio` at v9.26.7 for the exact integer steps. Implement `src/DigiByte.Crypto/DigiDollar/CollateralCalculator.cs` (`FactorBps`, `EffectiveRatio`, `RequiredSats`, `WithWalletMargin`, `CheckQuote`) per `contracts/crypto-api.md`, using `Int128` where Core uses `__int128`. Update research R3 with the exact formula. Makes T049 pass.
- [X] T051 [US5] Add `CollateralEstimateParser` to `src/DigiByte.Crypto/DigiDollar/Models/CollateralEstimate.cs`. It turns the node API's `/api/digidollar/collateral/estimate` JSON into `CollateralEstimate`; a missing or wrong-typed field gives `NoQuote("missing_field")` and never a default (US5 acceptance 4). Add tests to `tests/DigiByte.Crypto.Tests/DigiDollar/CollateralCalculatorTests.cs` that use a captured regtest response.
- [X] T052 [US5] Check `EstimateCollateral` in `src/DigiByte.NodeApi/Endpoints/DigiDollarEndpoints.cs`. It must pass through, unchanged, Core's restriction flag, reason, minimum collateral, wallet collateral, price, health, factor, effective ratio and height (FR-020). If Core's answer has no height, read the tip height (`getblockcount`) **before** calling `estimatecollateral` and return that, so a quote never claims to be newer than it is (FR-022b). Add whatever is missing, and a test in `tests/DigiByte.NodeApi.Tests/` with a fake RPC response. Document it as the quote source in the route summary and in `docs/HOME_NODE.md`.
- [X] T053 [US5] Write `tests/DigiByte.Crypto.Tests/DigiDollar/CollateralQuoteRegtestTests.cs`, marked `[Trait("Category","DdRegtest")]` and using `RegtestNode` (T003), so it runs in the `digidollar-regtest` CI job (FR-021, SC-006):
  1. `enablemockoracle true` and a high price, then mint one tier-9 vault of a known size **with the regtest node's own wallet** (`mintdigidollar`), so the network has open DigiDollar. Using Core's wallet here keeps US5 independent of US2's builders.
  2. For each health band, set the price that puts health in it: ≥150%, 120–149%, 110–119%, below 110%. Work the price out from health = collateral value ÷ DigiDollar outstanding, and confirm the band with `getprotectionstatus`.
  3. At each band, call `estimatecollateral` for all 10 tiers and compare `FactorBps`, `RequiredSats` and `WithWalletMargin` from `CollateralCalculator` to the satoshi.
  4. Check that `CheckQuote` accepts each real answer.

**Checkpoint**: The wallet can get a collateral quote and check it.

---

## Phase 8: Polish & Cross-Cutting Concerns

- [X] T054 [P] Make the operator-route fixes (FR-023) in `src/DigiByte.NodeApi/Endpoints/DigiDollarEndpoints.cs`:
  - `/mint` returns Core's `consolidation_pending` result as a distinct non-success outcome (for example `409 { error: "consolidation_pending", detail }`).
  - Position states `expired_mint`, `abandoned_mint` and `conflicted_mint` pass through.
  - `/redeem` documents that the amount is the vault's full principal in cents.
  - Add tests in `tests/DigiByte.NodeApi.Tests/`, and confirm the routes are still `DdWalletScoped` and operator-key gated.
- [X] T055 [P] Update `docs/HOME_NODE.md`:
  - The two new reads, without announcing them to integrators (FR-028).
  - The index v3 rebuild (about 1.5 h, `indexer_behind` meanwhile) and that it runs at a quiet time.
  - The rule to roll only the NodeApi container and never stop the node without `-t 1800`.
- [X] T056 [P] Update `docs/ARCHITECTURE.md`: the `DigiByte.Crypto/DigiDollar/` folder, and that the NodeApi index reuses the Crypto `VaultReader`.
- [X] T057 [P] Add an `Unreleased` entry to `CHANGELOG.md` for the Crypto foundations, the node API vault reads, the index rebuild and the CI job. Say that nothing user-visible changed.
- [X] T058 Check boundaries (FR-024, SC-007):
  - `git diff main --stat -- src/DigiByte.Web src/DigiByte.Wallet` shows no changes beyond what's needed to compile.
  - No call to `MintBuilder`, `RedeemBuilder` or the new routes exists outside tests and NodeApi.
  - Spec 014's oracle display and the digibyte.io feed are unchanged: `git diff main` shows nothing in their code paths (FR-027).
  - Add `tests/DigiByte.Crypto.Tests/DigiDollar/PurityTests.cs`. It scans every type in the `DigiByte.Crypto.DigiDollar` namespace and fails on any reference to `HttpClient`, `DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now`, `Random` or `System.IO.File` (FR-012), so the builders, signer and reader stay pure.
  - `dotnet test` passes for every test project.
- [X] T059 Run quickstart §1, §2 and §3 locally and confirm the `digidollar-regtest` job is green on the PR. Mark the PR as security-relevant (new Taproot script-path signing; constitution Principle II and the merge gates), and list in it the golden vectors that aren't byte-exact on change, with their fee rates (SC-002).
- [X] T060 After the PR merges, deploy to the mainnet home node per quickstart §6 (FR-028, SC-005):
  1. At a quiet time the maintainer picks, roll only the NodeApi container of `dgb-mainnet`.
  2. Wait for the index to catch up.
  3. Query vaults-by-owner for each mainnet vector's owner key, and redeem-needs for an open vault. Record the results in the format record.
  - Done 2026-12-07: index caught up at 24,693,306; all 12 vectors matched (format record, *Deployed vault reads*).

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: none.
- **Foundational (Phase 2)**: needs Setup. Blocks every story.
- **US3 reader (Phase 3)**: needs Foundational.
- **US1 format record (Phase 4)**: needs US3, whose reader checks the vectors. T018's `feeRateIsDefault` also needs T028, and T019's emergency vector needs T034. Both can be filled in later without blocking the rest of US1.
- **US2 builders (Phase 5)**: needs Foundational. The golden tests (T024, T025) need vectors from US1 (T018). The round trip (T027) needs US3.
- **US4 node API (Phase 6)**: needs US3, because `VaultReader` is the indexer's decoder. Its regtest reorg test (`T048`) also needs the builders from US2 (T031–T033).
- **US5 quote (Phase 7)**: needs Foundational only. Its regtest suite (`T053`) needs T003 and T050, and runs in the CI job from T035.
- **Polish (Phase 8)**: needs the stories it touches. T060 needs the PR merged.

### User Story Dependencies

```text
Foundational ─┬─► US3 ─┬─► US1 ──(vectors)──► US2 golden tests
              │        └─► US4
              ├─► US2 (builders and signer can start; golden tests wait for US1)
              └─► US5
```

### Within Each User Story

- Tests first; confirm they fail.
- Models, then calculators, then builders and reader, then signer.
- In NodeApi: store, then parser and sync, then overlay and RPC, then handlers, then routes.

### Parallel Opportunities

- Setup: T002, T003 and T004 together.
- Foundational tests T005, T006 and T007 together; then T008, T010 and T011 together (T009 needs T008).
- Once Foundational is done, US3, US5 and the non-golden parts of US2 (T022, T023, T026, T028, T029, T030) can run at the same time.
- US4's tests T039, T040 and T041 together.
- Polish: T054–T057 together.

---

## Parallel Example: User Story 2

```text
# Tests first, in parallel (different files):
T022 DigiDollarFeeEstimatorTests.cs
T023 EmergencyBurnCalculatorTests.cs
T024 MintBuilderTests.cs
T025 RedeemBuilderTests.cs
T026 DigiDollarSignerTests.cs

# Then the independent implementations, in parallel:
T028 DigiDollarFeeEstimator.cs
T029 EmergencyBurnCalculator.cs
T030 Models/MintRequest.cs, Models/RedeemRequest.cs

# Then in order: T031 MintBuilder → T032 RedeemBuilder → T033 DigiDollarSigner → T034 regtest suite → T035 CI job
```

## Parallel Example: User Story 4

```text
T039 DdVaultIndexTests.cs   T040 + T041 DdVaultReadHandlersTests.cs   (parallel)
then T042 → T043 → (T044 ∥ T045) → T046 → T047 → T048
```

---

## Implementation Strategy

### MVP First (Foundational + US3 + US1)

1. Phases 1–2: tier table, collateral script, owner keys.
2. Phase 3: the reader.
3. Phase 4: the golden vectors and the format record.
4. **Stop and check**: every rule is marked and at least 90% are confirmed on chain (SC-001). Every vector reads correctly. This settles the formats before any code builds a transaction that locks funds.

### Incremental Delivery

1. MVP (above): the formats are verified.
2. US2: builders and signer, plus the regtest CI job. This is where real transactions get built; regtest and testnet26 only.
3. US5: the quote check. It can be done in parallel with US2.
4. US4: the node API vault reads.
5. Polish: operator fixes, docs, and the mainnet node deploy at a quiet time.

Each step can be its own PR into `main`. The CI job (T035) must arrive with or before the first PR that adds builders, so they're never merged without the regtest gate.

### Parallel Team Strategy

After Foundational:
- Developer A: US3, then US4.
- Developer B: US2.
- Developer C: US5, then helps with US1's vector gathering.

---

## Notes

- [P] = different files, no dependency on an unfinished task.
- Never send a transaction to mainnet (FR-025). Never commit or log a private key, seed or node RPC credential (FR-026, secret hygiene).
- The chain wins over the source: when a vector disagrees with research.md, fix research.md and the format record, then the code.
- Commit after each task or logical group, using Conventional Commits.
