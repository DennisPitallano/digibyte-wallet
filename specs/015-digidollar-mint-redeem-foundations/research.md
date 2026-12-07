# Research: DigiDollar mint and redeem foundations

**Feature**: [spec.md](spec.md) | **Plan**: [plan.md](plan.md) | **Format record**: [digidollar-mint-redeem-format.md](../../docs/research/digidollar-mint-redeem-format.md) | **Date**: 2026-12-07

**Source**: DigiByte Core at tag `v9.26.7`, read from source. File and line references are to that tag. Each fact below is **source only** until it's confirmed on chain; the format record (`docs/research/digidollar-mint-redeem-format.md`) carries the confirmed/unconfirmed mark for each rule (FR-004).

The Technical Context has no open NEEDS CLARIFICATION items. The entries below record the facts and decisions the design depends on.

---

## R1. Mint transaction layout

**Facts** (`src/digidollar/txbuilder.cpp`, `MintTxBuilder::BuildMintTransaction`, from line 418):
- `nVersion = 0x0770 | (1 << 24)` (`SetDigiDollarType(DD_TX_MINT)`).
- Inputs: the funding coins only, in the caller's order. Core's selector sorts by value, largest first.
- Outputs, in order:
  0. Collateral: P2TR (R2), value = the collateral locked.
  1. DigiDollar: a zero-value P2TR to the owner key tweaked with no script tree (`CreateDigiDollarP2TR`).
  2. Data: `OP_RETURN "DD" <1> <dd_cents> <unlock_height> <tier> <owner_xonly_32>`, script numbers minimally encoded.
  3. DGB change, only if it's at least 1,000 sats (`DUST_THRESHOLD`). Otherwise the leftover goes to the fee.
- Unlock height = build height + the tier's lock blocks + 100 (`MINT_LOCK_CONFIRMATION_BUFFER_BLOCKS`).
- The fee comes from the funding coins: first without a change output, then again with one (lines 515–548). If the fee is above 50% of the inputs (`MAX_FEE_RATIO`), the mint is refused.
- Older mints may put change before the collateral (v9.26.6 release note 10).

**Decision**: The mint builder copies this order and the two-pass fee exactly. The reader finds the collateral output by rebuilding its script from the data output's facts, never by its position.

**Rationale**: Golden vectors are compared byte for byte (SC-002), and older mints must still be read.

**Alternatives considered**: Letting NBitcoin's `TransactionBuilder` order the outputs and pick the fee was rejected: it shuffles and estimates differently, so vectors wouldn't match.

## R2. Collateral output script

**Facts** (`src/digidollar/scripts.cpp`, `scripts.h:38`):
- Internal key = NUMS x-only `50929b74c1a04954b78b4b6035e97a5e078a5a0f28ec96d547bfee9ace803ac0`.
- Two leaves at depth 1, leaf version `0xC0`:
  - Normal: `<h> OP_CLTV OP_DROP OP_DIGIDOLLAR(0xbb) <cents> OP_DDVERIFY(0xbc) <owner32> OP_CHECKSIG`
  - ERR: `<h> OP_CLTV OP_DROP 100 OP_CHECKCOLLATERAL(0xbe) OP_NOT OP_VERIFY OP_DIGIDOLLAR <cents> OP_DDVERIFY <owner32> OP_CHECKSIG`
- Consensus rebuilds this script and rejects a mismatch (`bad-collateral-reconstruction`, `bad-collateral-nums-mismatch`).

**Decision**:
- `CollateralScript` builds both leaves as raw `Script` bytes. The 0xbb/0xbc/0xbe opcodes are written as raw bytes, because NBitcoin has no names for them.
- It builds the `TaprootSpendInfo` with NBitcoin's `TaprootBuilder` (both leaves at depth 1) and gets the output key, the P2TR script and the Normal-leaf control block from it.
- The leaf order inside the tree follows Core's `TaprootBuilder` calls. The merkle root sorts the two branch hashes, so only the control block depends on the order, and that's checked against regtest.

**Rationale**: The output key must match Core's to the byte, or every mint is invalid. NBitcoin 9.0.5 implements BIP341 tree hashing.

**Alternatives considered**: Hand-rolled TapLeaf/TapBranch hashing was rejected: it duplicates NBitcoin's tested code. It's kept as a cross-check in the tests.

## R3. Collateral formula, health bands and margin

**Facts**:
- `CalculateRequiredCollateral` (`src/digidollar/validation.cpp:920`):
  - Base ratio from the tier table.
  - Health resolved canonically.
  - `effectiveRatio = GetEffectiveCollateralRatio(base, health)`, which after Thaw Day is `ceil(base × bps / 10000)`.
  - `required = ceil(cents × 10^8 × effectiveRatio × 100 / price_micro_usd)`. The exact integer steps are copied into the calculator, and the tests check them against `estimatecollateral`.
- Health factor (DCA) bands, in bps: below 110% → 20000; 110–119 → 15000; 120–149 → 12500; 150 and up → 10000.
- Wallet margin: `ApplyCollateralSafetyMargin(x) = floor(x × 101 / 100)` (`txbuilder.cpp:117`).
- Tiers: lock blocks and ratio, the same on every network (`collateralRatios`):

  | Tier | Lock | Lock blocks (15 s) | Ratio |
  |---|---|---|---|
  | 0 | 1 hour | 240 | 1000% |
  | 1 | 30 days | 172,800 | 500% |
  | 2 | 90 days | 518,400 | 400% |
  | 3 | 180 days | 1,036,800 | 350% |
  | 4 | 1 year | 2,102,400 | 300% |
  | 5 | 2 years | 4,204,800 | 275% |
  | 6 | 3 years | 6,307,200 | 250% |
  | 7 | 5 years | 10,512,000 | 225% |
  | 8 | 7 years | 14,716,800 | 212% |
  | 9 | 10 years | 21,024,000 | 200% |

  The block counts are taken from `LockDaysToBlocks` (`days × 5760`; 365 days a year). The format record re-reads them from `collateralRatios` before they're frozen. The real mint at block 24,402,725 (tier 4, unlock 26,505,184 = 24,402,684 + 2,102,400 + 100) matches the tier-4 count, assuming it was built 41 blocks earlier. That's checked in the vector.
- Limits: 10,000–10,000,000 cents per mint. Minimum DigiDollar output 100 cents (`minOutputAmount`, `src/consensus/digidollar.h:88`), the same on every network in the source.

**Decision**:
- `CollateralCalculator` holds these tables.
- `CheckQuote(estimate)` recomputes `required` from the estimate's price, tier and health, and checks three things: the reported factor matches the band, `minimum == required`, and `wallet == floor(required × 101 / 100)`.
- If any check fails, there's no quote (FR-021, FR-022).

**Rationale**: The node is trusted for state (price, health), but the arithmetic is checked locally, so a wrong or altered answer can't lock the wrong amount.

**Alternatives considered**:
- Accepting the node's figure unchecked: rejected by FR-021.
- Computing health in the wallet: impossible, because it's a total over every open vault.

## R4. Redeem transaction layout

**Facts** (`txbuilder.cpp`, `BuildRedemptionTransaction`, about lines 1225–1420):
- `nVersion = 0x0770 | (3 << 24)`. `nLockTime` = the vault's unlock height.
- Inputs, in order:
  0. The collateral outpoint, with sequence `0xFFFFFFFE`.
  1. The DigiDollar inputs, with sequence `0xFFFFFFFE`.
  2. The fee inputs, with the default sequence `0xFFFFFFFF`.
- Outputs, in order:
  0. Collateral return: the **full** collateral to the collateral destination (`CalculateCollateralReturn`).
  1. Only if there's DigiDollar change: a zero-value DigiDollar P2TR to the owner key, then `OP_RETURN "DD" <3> <change_cents>`.
  2. Fee change, only if it's at least 1,000 sats. It goes to the change address, or to the collateral destination if there's no change address.
- Fee = `max(CalculateFee(tx), MIN_DD_TX_FEE)`. A caller-supplied minimum can raise it. It's paid from the fee inputs only; the build fails if those are empty or too small.
- Burn = `GetRequiredDDBurn(principal, health)` (R5). The DigiDollar inputs must cover it; change = inputs − burn.
- Consensus: the burn is at least the requirement for the health of the **block that mines it**. DGB outputs ≤ collateral + fee inputs. There's at least one DGB output. Some DigiDollar is burned. The legacy OP_DIGIDOLLAR data output is invalid. The collateral is at least 546 sats.
- The vault can be spent once `tip + 1 > nLockTime` (IsFinalTx with CLTV). So a redeem can be mined in block `unlock_height + 1`, and relayed once the tip is at the unlock height.

**Decision**: The redeem builder copies this order exactly. It always uses the Normal leaf.

The project rule in spec acceptance 8 is stricter than Core: the builder **requires** a wallet change address and refuses without one. Core falls back to the collateral address, but the wallet always has a change address, so requiring it costs nothing.

**Rationale**: Same as R1. Vectors and the regtest node decide whether the order is right.

**Alternatives considered**: Burning more than the requirement as a buffer against a health drop was rejected. Consensus would accept it, but it would burn the user's DigiDollar. A rejected redeem loses nothing and is simply rebuilt (spec edge cases).

## R5. Emergency (ERR) burn

**Facts** (`src/consensus/err.cpp:100`):
- At health 100% or more, the burn is the principal.
- Below 100%: `ratioBps = CalculateERRRatioBps(health)`. The bands are 95–99 → 9500; 90–94 → 9000; 85–89 → 8500; below 85 → 8000 (`ERR_RATIO_MIN_BPS`).
- `required = ceil(principal × 10000 / ratioBps)`. At most principal × 1.25.
- `getprotectionstatus` returns `err.current_ratio` (health), `err.err_ratio_bps` and `err.required_burn_per_10000`. The last two are `null` while the ERR candidate is active but not ready.

**Decision**:
- `EmergencyBurnCalculator.Required(principal, health)` copies the bands and the ceiling division.
- The redeem builder refuses a required burn that differs from it, or one above 125% (FR-022a).
- Tests cover every health from 1 to 99 and check against `required_burn_per_10000` for principal 10000 on regtest (SC-006).

**Rationale**: The same check-the-node pattern as R3.

**Alternatives considered**: Trusting `required_burn_per_10000` scaled to the principal was rejected: scaling a ceilinged value doesn't reproduce `ceil(principal × 10000 / bps)` for every principal.

## R6. Fee calculation

**Facts** (`txbuilder.cpp:1717`, `:151`; `src/rpc/digidollar.cpp:1807`):
- `vsize0 = floor((base × 3 + base + 110 × inputs) / 4)`, where `base` is the serialized size of the **unsigned** transaction (no witness).
- `vsize = vsize0 + floor(vsize0 × 35 / 100)`.
- `fee = floor(vsize × feeRate / 1000)`, with `feeRate = 35,000,000` sat/kB (0.35 DGB/kB), then `max(fee, 10,000,000)` (0.1 DGB).
- **Mints differ** (found 2026-12-07): the Qt wallet passes `feeRate = 500,000` sat/kB to the mint builder (`src/qt/walletmodel.cpp:985`), so a normal mint's calculated fee is about 0.0017 DGB and it pays the 0.1 DGB floor. The `mintdigidollar` RPC passes 35,000,000. On mainnet 1,011 of 1,052 mints paid the floor; the other 41 match the RPC rate. The mint builder follows the Qt wallet; redeems use 35,000,000.
- **Corrected during implementation**: 35,000,000 sat/kB is 35,000 sats per vB, so a normal one-input mint or redeem (about 340 vB after the 35% uplift) comes to about 0.116–0.12 DGB, **above** the 0.1 DGB floor. This entry first said the floor always applies; that was a factor-of-ten slip. The real mainnet mint `c59a6716…` paid exactly 0.1 DGB, explained by the Qt mint rate above (conflict C1 in the format record, now closed).
- Change below 1,000 sats is added to the fee.

**Decision**: `DigiDollarFeeEstimator` copies these steps on the unsigned skeleton the builder has made, using the same two passes as Core (R1). Mints use `MintFee` (500,000 sat/kB), redeems `Fee` (35,000,000 sat/kB). There's no caller-chosen fee rate in this spec (FR-007b).

**Rationale**: Byte-exact DGB change in the vectors (SC-002).

**Alternatives considered**: Reusing `DigiDollarTransferBuilder`'s sat/vB estimate was rejected: it's a different formula.

## R7. Owner keys and signing

**Facts** (`src/wallet/digidollarwallet.cpp`; spec clarifications):
- The owner key is the **untweaked** x-only key of a BIP86 DigiDollar key: `m/86'/20'/0'/0/i` on mainnet and `m/86'/1'/0'/0/i` on testnet26. Core's own wallet uses coin type 0 on mainnet.
- The minted DigiDollar goes to that key **tweaked** (key-path P2TR).
- The collateral is spent through the Normal leaf: witness = `[sig64, normal_leaf_script, control_block]`.
- The signature is BIP340 Schnorr with the untweaked private key over the BIP341 script-path sighash (`SIGHASH_DEFAULT`, ext_flag 1, leaf hash of the Normal leaf), using all spent outputs' amounts and scripts.
- The DigiDollar and fee inputs are key-path spends with the tweaked keys, as the transfer builder already does.

**Decision**:
- `DigiDollarSigner` takes the unsigned redeem plus the spent outputs, the owner `Key` (untweaked) and the input keys.
- It uses NBitcoin's `TaprootExecutionData` with the leaf hash for the script path, `Key.SignTaprootScriptSpend`, and `KeyPath` signing for the rest.
- `DigiDollarKeyDerivation` gains a way to hand out the untweaked private key for index i, internal to the Crypto layer.

**Rationale**: FR-010. The wallet's keys only did key-path signing until now.

**Alternatives considered**: Spending through the ERR leaf in an emergency was rejected (review clarification): Core never does it, and it needs an extra witness value.

## R8. Golden vectors and where they come from

**Decision**:
- Vectors are taken from the mainnet home node's DigiDollar index, which can list mint and redeem txids by type.
- For each vector, `getrawtransaction <txid> true` gives the raw hex, block and height. The spent outputs are recorded too: the redeem signer and sighash tests need their amounts and scripts.
- They're stored in `tests/DigiByte.Crypto.Tests/DigiDollar/Vectors/golden-vectors.json` with `network`, `block`, `height`, `txid`, `hex`, `spentOutputs`, `facts`, `feeRateIsDefault` and `source`. There are no keys.
- Minimum set (FR-006):
  - Two mainnet mints of different tiers: the known tier-4 mint `c59a6716…f011` plus one more.
  - One mainnet full redeem.
  - A redeem with DigiDollar change, if mainnet has one.
  - An emergency redeem: none is expected on mainnet while health is at or above 100%, so a regtest one stands in, marked as such.
  - Testnet26 vectors fill any other gaps.
- A vector whose fee doesn't match Core's default policy gets `feeRateIsDefault: false`, with the fee it paid. It's compared on everything except the change (SC-002).

**Rationale**: Real data beats the source. The index already knows where the transactions are.

**Alternatives considered**: Building vectors with Core's wallet on regtest only was rejected as the main source: it would prove agreement with Core's builder, not with real mainnet transactions. Regtest is kept for the cases mainnet lacks.

## R9. One reader for the wallet and the node API

**Decision**:
- `VaultReader` in `DigiByte.Crypto` is the only decoder of mints and redeems.
- NodeApi's `DdTxParser` keeps its transfer handling. For type 1 and type 3 transactions it calls `VaultReader` and stores the result in `dd_vault`.
- NodeApi already references Crypto through `DigiByte.Wallet`, so no new reference is needed.

**Rationale**: Principle IV (one owner per concept). And SC-005 says the index must equal "the vaults the reader finds", which is true by construction when it is the reader.

**Alternatives considered**: Extending `DdTxParser` alone was rejected: it would make two decoders that could drift.

## R10. Redeem needs: where the burn comes from (FR-018)

**Decision**:
- `GET .../redeem-needs` reads `getprotectionstatus` once and takes `err.current_ratio` (health) and `err.err_ratio_bps` from it.
- `required_burn = principal` when `err_ratio_bps` is 10000, else `ceil(principal × 10000 / err_ratio_bps)`.
- It returns `health`, `errRatioBps`, the node's `requiredBurnPer10000` (as a check) and the height.
- If `err_ratio_bps` is `null` (ERR candidate not ready), the answer is `canRedeem: false` with `reason: "err_unavailable"`.

**Rationale**:
- FR-018 (revised after `/speckit-analyze`) forbids the node API holding its own health-to-ratio table, the part that could drift from Core. That table stays in the node.
- The remaining step is the ceiling division Core performs on the same two numbers. The wallet re-checks the result with `EmergencyBurnCalculator` anyway (FR-022a).
- Core has no public, wallet-free call that computes the burn for any principal: `getredemptioninfo` only covers positions in the node's wallet.

**Alternatives considered**:
- Scaling `required_burn_per_10000`: wrong rounding (R5).
- Calling `getredemptioninfo`: it's wallet-scoped, and the vault isn't in the node's wallet.
- Patching Core to add an RPC: out of the project's control.

## R11. Regtest CI job

**Facts**:
- `docker-compose.yml` builds `docker/digibyted`, which downloads the official v9.26.7 tarball and checks it against the release's SHA256SUMS.
- It runs regtest with DigiDollar active from height 0, RPC on 127.0.0.1:18443, and the regtest-only credentials already in the compose file.
- Mock oracle RPCs (regtest only): `enablemockoracle true|false`, `setmockoracleprice <micro_usd>`, `getmockoracleprice`.
- Health isn't set directly. It follows from the price and the open vaults: lowering the price after minting pushes health below 100%.

**Decision**:
- New workflow `.github/workflows/digidollar-regtest.yml` on **every** `pull_request`. Inside the job, a `git diff` path gate checks for changes under `src/DigiByte.Crypto/`, `src/DigiByte.NodeApi/DigiDollar/`, `src/DigiByte.NodeApi/Endpoints/DigiDollarEndpoints.cs` and the DigiDollar tests; with no match it passes at once. A workflow-level `paths:` filter would leave other pull requests waiting forever on a required check.
- Steps:
  1. `docker compose up -d digibyted` and wait for the healthcheck.
  2. `dotnet test --filter Category=DdRegtest` in `DigiByte.Crypto.Tests` and `DigiByte.NodeApi.Tests`, with `DD_REGTEST=1`.
  3. `docker compose down -v`.
- It's added to branch protection as a required check.
- The test suite drives the scenarios:
  - mint every tier at a high price;
  - redeem tier 0 after 240 + 100 blocks;
  - drop the price until health is below 100%, then check that a normal redeem is rejected (`redemption-err-active`) and the emergency redeem confirms;
  - check that a burn one cent short is rejected;
  - check that `nLockTime ≠ unlock` is rejected;
  - check that collateral paying the fee is rejected (`bad-collateral-release-excessive`).
- Tier lengths above 240 blocks: on regtest the test mines the blocks (instant), and a 10-year tier needs 21 M blocks, which is far too many. So for tiers 1–9 the CI job checks that the **mint** confirms, plus one long-tier redeem attempt that's rejected before unlock. Only tier 0 is redeemed end to end.

**Rationale**: FR-013 (a). SC-004 asks for mints in all 10 tiers to confirm, and redeems above and below 100% health, both of which tier 0 covers.

**Alternatives considered**:
- Running it locally only: rejected by clarification (CI, blocking).
- Using `docker/digibyted` from a registry: there's no registry image, and building it in CI is about 1 minute.

## R12. Dependencies

**Decision**: No new packages. NBitcoin 9.0.5 provides `TaprootBuilder`, `TaprootSpendInfo`, `ControlBlock`, `TaprootExecutionData` with a leaf hash, `Key.SignTaprootScriptSpend` and BIP341 sighash with `TaprootReadyPrecomputedTransactionData`. The existing transfer builder already uses the key-path side.

**Rationale**: Principle IV and the spec assumption. A dependency change in Crypto would be security-relevant.

**Alternatives considered**: None needed. If an API is missing, the fallback is a small, tested BIP341 helper inside Crypto, not a new package.

## R13. Index change and deployment

**Decision**:
- `dd_vault` is added (see [data-model.md](data-model.md)) and `IndexVersion` goes to 3.
- The reset from PR #159 already deletes and re-syncs on a version bump; `dd_vault` is added to its delete list.
- Deployment: build and roll the `dgb-mainnet` NodeApi container only. The node container isn't touched; never `docker stop` it without `-t 1800`.
- The rebuild (about 1.5 h) runs at a time the maintainer picks. During it, the DigiDollar reads answer with `index_behind` (FR-019, FR-028).

**Rationale**: It reuses the tested reset path.

**Alternatives considered**: Backfilling vaults in place without a reset was rejected: it would add a second, rarely exercised code path.

## R14. Vault states

**Decision**: The state is computed at read time from the stored facts and `tip`, never stored, except for `redeemed`. Assuming the vault is in the chain or in the mempool:
- `pending`: in the mempool and not yet in a block.
- `expired`: in the mempool or seen in the mempool, `tip ≥ unlock_height − lockBlocks(tier)`, and not mined. A block can no longer accept it, because less than the full lock would be left to run.
- `open`: mined, collateral unspent, `tip < unlock_height`.
- `unlockable`: mined, collateral unspent, `tip ≥ unlock_height`, so a redeem can be relayed now.
- `redeemed`: collateral spent by a mined redeem, with the txid and height. A redeem that's only in the mempool shows as `open` or `unlockable` with `pendingRedeemTxid`.

The index only learns about expired mints it saw in the mempool. A mint never seen there can't be reported: there's nothing to find.

**Rationale**: FR-017, and the spec edge case for the expiry window. Computing states at read time keeps reorgs simple: only `redeemed` and the mint rows roll back.

**Alternatives considered**: Storing the state and updating it on every block was rejected: it means more writes and more reorg risk.
