# DigiDollar mint and redeem: the format record

**Spec**: [015 DigiDollar mint and redeem foundations](../../specs/015-digidollar-mint-redeem-foundations/spec.md) (FR-001 to FR-005) · **Research**: [research.md](../../specs/015-digidollar-mint-redeem-foundations/research.md)

**Checked against**: DigiByte Core **v9.26.7**. Source read: `src/digidollar/txbuilder.cpp`, `src/digidollar/scripts.cpp` and `scripts.h`, `src/digidollar/validation.cpp`, `src/consensus/digidollar.h`, `src/consensus/err.cpp`, `src/rpc/digidollar.cpp`, `src/wallet/digidollarwallet.cpp`. Chain data: 12 mainnet transactions recorded as golden vectors in `tests/DigiByte.Crypto.Tests/DigiDollar/Vectors/golden-vectors.json`: one mint at each tier 0–9 (the first was `c59a6716…f011`, tier 4, height 24,402,725), the full redeem `e615bcaa…`, and the redeem with change `aa93849a…`. Also the home node's DigiDollar index on 2026-12-07 (tip 24,692,780): 1,052 mints and 391 redeems, with 120 mints sampled across that history.

**Evidence column.** Each rule is either **chain** (confirmed by a real transaction, txid given) or **source** (read from the v9.26.7 source only, `file:line`). The code that implements each rule is in `src/DigiByte.Crypto/DigiDollar/`.

**Status on 2026-12-07.** 12 mainnet vectors are recorded (T017–T018), and every one reads back and rebuilds in the tests. The regtest suites (T034, T035, T048) passed against a local v9.26.7 regtest node; see [Regtest evidence](#regtest-evidence-2026-12-07). Regtest results are listed apart from **chain** evidence, because SC-001 counts real chain transactions. The testnet26 round trip (T038) hasn't been run yet. See [Unconfirmed rules](#unconfirmed-rules-the-builders-depend-on).

---

## 1. Version marker

| Rule | Evidence |
|---|---|
| `nVersion = (type << 24) \| 0x0770`; low 16 bits `0x0770` mark a DigiDollar transaction. | chain: `c59a6716…` has version 16,779,120 = `0x01000770` |
| Mint is type 1, transfer type 2, redeem type 3. | chain (mint); source `txbuilder.cpp` `SetDigiDollarType` (redeem) |

## 2. Mint

### Layout

| # | Output | Evidence |
|---|---|---|
| 0 | Collateral: P2TR (section 3), value = DGB locked. | chain: `c59a6716…` vout 0 |
| 1 | DigiDollar: zero-value P2TR to the owner key **tweaked**, no script tree. | chain: vout 1, key `d1242ac5…` = tweak of owner `7a1ec770…` |
| 2 | Data: `OP_RETURN "DD" <1> <cents> <unlock_height> <tier> <owner_xonly_32>`. | chain: vout 2 |
| 3 | DGB change, only if ≥ 1,000 sats (`DUST_THRESHOLD`); never a taproot address. | chain: vout 3 is P2WPKH; threshold source `txbuilder.cpp` |

- Inputs are the funding coins in the caller's order; Core's selector sorts largest first. *source* `txbuilder.cpp:418`.
- Older mints may put change before the collateral (v9.26.6 release note 10), so the reader finds the collateral by rebuilding its script, never by position. *source*.

### Data payload

Every field is a **data push**, never `OP_1`…`OP_16`; numbers are CScriptNum, minimally encoded; tier 0 is `OP_0` (empty push). The parser rejects non-minimal numbers, a wrong marker, a missing field and trailing pushes. *chain*: `c59a6716…` payload `02 4444 01 01 03 50c300 04 e06f9401 01 04 20 <owner>` = type 1, 50,000 cents, unlock 26,505,184, tier 4.

### Unlock height

`unlock = build height + tier lock blocks + 100` (`MINT_LOCK_CONFIRMATION_BUFFER_BLOCKS`). A mint can be mined only up to `unlock − lock blocks`, a 100-block confirmation window. *chain (consistent)*: `c59a6716…` unlock 26,505,184 = 24,402,684 + 2,102,400 + 100, mined at 24,402,725, inside the window (build height inferred, not recorded on chain). Window *source* `validation.cpp`.

## 3. Collateral script

| Rule | Evidence |
|---|---|
| Internal key: NUMS x-only `50929b74c1a04954b78b4b6035e97a5e078a5a0f28ec96d547bfee9ace803ac0`. | chain: `c59a6716…` output key rebuilt byte for byte |
| Two leaves at depth 1, leaf version `0xC0`, Normal first. | chain: as above |
| Normal: `<h> OP_CLTV OP_DROP OP_DIGIDOLLAR(0xbb) <cents> OP_DDVERIFY(0xbc) <owner32> OP_CHECKSIG`. | chain: as above |
| ERR: `<h> OP_CLTV OP_DROP 100 OP_CHECKCOLLATERAL(0xbe) OP_NOT OP_VERIFY OP_DIGIDOLLAR <cents> OP_DDVERIFY <owner32> OP_CHECKSIG`. | chain: as above |
| `<h>` uses `push_int64` (`OP_1`…`OP_16` for 1–16); `<cents>` and the `100` are CScriptNum data pushes. | chain: as above |
| Consensus rebuilds the script and rejects a mismatch (`bad-collateral-reconstruction`, `bad-collateral-nums-mismatch`). | source `scripts.cpp` |
| Core's wallet always spends the Normal leaf: witness `[sig64, normal_leaf, control_block]`, BIP340 over the BIP341 script-path sighash, `SIGHASH_DEFAULT`. | chain: redeems `e615bcaa…` and `aa93849a…` (64-byte signature, Normal leaf, 65-byte control block); source `digidollarwallet.cpp` |

## 4. Tiers, collateral and margin

| Tier | Lock | Lock blocks | Ratio | Evidence |
|---|---|---|---|---|
| 0 | 1 hour | 240 | 1000% | chain (lock blocks); ratio regtest |
| 1 | 30 days | 172,800 | 500% | chain (lock blocks); ratio regtest |
| 2 | 90 days | 518,400 | 400% | chain (lock blocks); ratio regtest |
| 3 | 180 days | 1,036,800 | 350% | chain (lock blocks); ratio regtest |
| 4 | 1 year | 2,102,400 | 300% | chain (lock blocks); ratio regtest |
| 5 | 2 years | 4,204,800 | 275% | chain (lock blocks); ratio regtest |
| 6 | 3 years | 6,307,200 | 250% | chain (lock blocks); ratio regtest |
| 7 | 5 years | 10,512,000 | 225% | chain (lock blocks); ratio regtest |
| 8 | 7 years | 14,716,800 | 212% | chain (lock blocks); ratio regtest |
| 9 | 10 years | 21,024,000 | 200% | chain (lock blocks); ratio regtest |

The table is the same on mainnet, testnet26 and regtest (`collateralRatios`, `src/consensus/digidollar.h`). Lock blocks are *chain (consistent)*: in all 10 tier vectors and in 120 mainnet mints sampled across all tiers, `unlock − lock blocks − mined height` is between 3 and 100, inside the 100-block confirmation window. Ratios match `estimatecollateral` on regtest (T035).

- **Health factor (DCA)**, health clamped to 0–30,000%: ≤ 109% → 20000 bps; 110–119 → 15000; 120–149 → 12500; ≥ 150 → 10000. *source* `validation.cpp`.
- **Effective ratio** (after Thaw Day): `ceil(base × bps / 10000)`. *source* `validation.cpp:920`.
- **Required collateral**: `ceil(cents × 10^8 × effectiveRatio × 100 / price_micro_usd)`, in 128-bit integers; 0 if above `MAX_MONEY`. *source* `validation.cpp:920`.
- **Wallet margin**: `floor(x × 101 / 100)` (`ApplyCollateralSafetyMargin`). *source* `txbuilder.cpp:117`.
- `estimatecollateral` returns these figures; the wallet recomputes and checks them (`CollateralCalculator.CheckQuote`). The node API adds the tip height it read first, because Core's answer has none.

## 5. Limits

| Network | Mint min | Mint max | Min DD output | Evidence |
|---|---|---|---|---|
| mainnet | 10,000 ¢ ($100) | 10,000,000 ¢ ($100,000) | 100 ¢ | chain: `c59a6716…` mints 50,000 ¢ (inside); limits source `digidollar.h:88` |
| testnet26 | 10,000 ¢ | 10,000,000 ¢ | 100 ¢ | source |
| regtest | 10,000 ¢ | 10,000,000 ¢ | 100 ¢ | source |

## 6. Fees

Core's DigiDollar fee (`txbuilder.cpp:1717`, `:151`; `src/rpc/digidollar.cpp:1807`):

```text
base   = serialized size of the unsigned transaction (no witness)
vsize0 = floor((base × 3 + base + 110 × inputs) / 4)
vsize  = vsize0 + floor(vsize0 × 35 / 100)
fee    = max(floor(vsize × rate / 1000), 10,000,000)            # floor 0.1 DGB
rate   = 500,000 sat/kB for a mint (Qt wallet, src/qt/walletmodel.cpp:985)
         35,000,000 sat/kB for a redeem (and the mintdigidollar RPC)
```

- The mint fee is computed twice: without a change output, then with one. Change below 1,000 sats goes to the fee. A fee above 50% of the inputs is refused. *source*.
- The redeem fee is computed once, before the fee change output is added, and paid from the fee inputs only. *source*.
- **What the chain shows.** Redeems pay the 35,000,000 rate exactly, priced before the fee change output: `e615bcaa…` paid 12,180,000 (348 vB) and `aa93849a…` paid 18,375,000 (525 vB). Mints pay the floor: at 500,000 sat/kB a mint stays under 0.1 DGB until about 20,000 vB. Every mint vector paid 10,000,000, including a 4-input mint. On the index, 1,011 of 1,052 mints paid the floor, up to the newest (height 24,687,177); the other 41 paid the RPC's 35,000,000 rate and stop at 24,501,298. The builders now match both, and every golden vector's fee and DGB change are byte-exact.

## 7. Redeem

### Layout

| # | Input | Sequence | Evidence |
|---|---|---|---|
| 0 | The collateral outpoint | `0xFFFFFFFE` | chain: `e615bcaa…`, `aa93849a…`; source `txbuilder.cpp` ≈1225–1420 |
| 1… | DigiDollar inputs | `0xFFFFFFFE` | chain: as above |
| … | Fee inputs | `0xFFFFFFFF` | chain: as above |

| # | Output | Evidence |
|---|---|---|
| 0 | Collateral return: the **full** collateral. | chain: both redeems return exactly the vault's collateral |
| 1 | Only with DigiDollar change: a zero-value P2TR to the owner key tweaked, then `OP_RETURN "DD" <3> <change_cents>`. | chain: `aa93849a…` (65,700 ¢ change) |
| last | Fee change, only if ≥ 1,000 sats. | chain: both redeems (P2TR change); threshold source |

- `nLockTime` = the vault's unlock height. The vault can be spent once `tip + 1 > nLockTime`, so a redeem is relayed once the tip reaches the unlock height. *chain*: both redeems carry their vault's unlock height; relay height *regtest* (`non-final` one block early).
- A full redeem (no change) has no DigiDollar output and no data output. *chain*: `e615bcaa…`.

### Consensus rules

All *source* (`src/digidollar/validation.cpp`, `src/consensus/err.cpp`) until the regtest suites run:

- The burn is at least the requirement for the health of the **block that mines it** (section 8).
- DGB outputs ≤ collateral + fee inputs: the collateral can't pay the fee (`bad-collateral-release`).
- At least one DGB output; some DigiDollar is burned; the collateral is at least 546 sats.
- A legacy `OP_RETURN OP_DIGIDOLLAR` data output is rejected (`bad-redeem-legacy-dd-opreturn`).
- Numbers in the data output must be minimally encoded.

## 8. Emergency redeem (ERR)

- Health ≥ 100%: the burn is the principal.
- Below 100%: `ratioBps` = 9500 (95–99%), 9000 (90–94%), 8500 (85–89%), 8000 (< 85%, `ERR_RATIO_MIN_BPS`).
- `required = ceil(principal × 10000 / ratioBps)`, so at most 125% of the principal (the cap).
- `getprotectionstatus` returns `err.current_ratio`, `err.err_ratio_bps` and `err.required_burn_per_10000`; the last two are null while the ERR candidate is active but not ready.

All *source* `err.cpp:100`. Mainnet health has stayed at or above 100%, so no real emergency redeem exists; the regtest suite (T034) supplies one.

## 9. Thaw Day and the post-quantum plan

- **Thaw Day has passed** on both networks (mainnet block 24,490,000; testnet26 432,100). Health now counts the principal of open vaults, a price check replaces the old mint freeze, and the emergency burn can be larger. The pre-Thaw rules are history; new vectors come from after Thaw Day. *source*.
- **Post-quantum mint payload** (`doc/DIGIDOLLAR_OPRETURN_PQC_MINT_PLAN.md`): **planned, not built**. The builders write only the payload real mainnet transactions use today.

---

## Conflicts

The rule is "the chain wins". Where the chain can't decide yet, the conflict stays open.

| # | One side | Other side | Rule chosen |
|---|---|---|---|
| C1 | Research R6 and the first FR-007b: Core prices every DigiDollar transaction at 35,000,000 sat/kB, floor 0.1 DGB. | The chain: redeems pay that rate, but mints pay the 0.1 DGB floor (1,011 of 1,052). The Qt wallet passes 500,000 sat/kB to the mint builder (`src/qt/walletmodel.cpp:985`); the RPC passes 35,000,000. | **Closed 2026-12-07.** The maintainer chose to match the Qt wallet: mints use 500,000 sat/kB (`DigiDollarFeeEstimator.MintFee`), redeems 35,000,000. All 12 mainnet vectors are `feeRateIsDefault: true` and rebuild with byte-exact fees and change. |
| C2 | Research R3 took the tier lock blocks from `LockDaysToBlocks` (`days × 5760`). | At first the chain confirmed only tier 4. | **Closed.** The chain now confirms every tier (section 4), and the source values stand. |

## Regtest evidence (2026-12-07)

The regtest suites ran against the `docker-compose.yml` regtest node (v9.26.7) with keys made per run. Each line is what Core itself did with a transaction the builders made.

| Rule | What regtest showed |
|---|---|
| Lock blocks of every tier | Mints at tiers 0–9 were accepted and mined; spending a tier 0 or tier 9 vault one block early was rejected `non-final`, so the builders' unlock heights match Core's. |
| Collateral ratios, DCA bands, required collateral and the 1% margin | The calculator matched `estimatecollateral` for every tier at health 299%, 130%, 115% and 105%. |
| Redeem input order, sequences, output order, full collateral return | Full redeem and redeem with change were accepted and mined. |
| Redeem DD change and data output | The redeem with change was mined and its DD change read back. |
| Normal-leaf witness and sighash | Every redeem above was signed by the builders' signer. |
| Redeem `nLockTime` | A wrong `nLockTime` was rejected `redemption-timelock-active`. |
| Collateral can't pay the fee | Rejected `bad-collateral-release-incomplete`. |
| ERR band below 85% and ceiling division | At health 4% `getprotectionstatus` gave `err_ratio_bps` 8000; the builders' emergency redeem (125% of principal, the cap) was mined. A normal burn, and a burn one cent short, were rejected `bad-collateral-release-partial-burn`. |
| `getprotectionstatus` field names | `err.current_ratio`, `err.err_ratio_bps`, `err.required_burn_per_10000` (10000 when healthy). |
| Fee (C1) | Core accepted and mined the builders' redeems at 0.35 DGB/kB (0.1162 DGB) and, after C1 closed, their mints at the 0.1 DGB floor for every tier. |

Not covered by regtest yet: mint limits and the minimum DD output, the mint change threshold, the legacy data output rejection, the burn checked at the mining block's health, and the confirmation window.

Two regtest behaviours the suites work around, neither a builder rule:

- Thaw Day isn't scheduled on regtest, so the legacy volatility freeze applies: mints are refused when the mock price is more than about 20% from where it started (6,500). The suites start at 7,000. Redeems aren't frozen. A restart clears the freeze.
- Core's own wallet can't make an emergency redeem on regtest. At 4% health (`err_ratio_bps` 8000) `redeemdigidollar` builds a redeem that burns only the principal, and Core's mempool rejects it: `bad-collateral-release-partial-burn`, burned 10,000 < required 12,500. The RPC reads health from the ERR state or `GetCurrentSystemHealth` (`src/rpc/digidollar.cpp` ≈2813), which on regtest doesn't see what consensus checks. So there's no `regtest-core-wallet` emergency vector (T019). The builders' own emergency redeem was accepted and mined.
- A block with a DD mint or redeem needs a fresh oracle bundle. With a stale mock price the miner leaves DD transactions out without an error (`generateblock` says `bad-oracle-missing`), so the suites set the price again before mining.

## Deployed vault reads (2026-12-07, T060)

PR #165 was deployed to the mainnet home node by rolling only the NodeApi container. The vault index (version 3) rebuilt from height 23,869,440 and caught up at 24,693,306. Then `POST /api/digidollar/vaults/by-owner` was queried with the owner key of every mainnet vector. For the two redeems, that's the owner key from the closed vault's mint data output.

| Vector | State | Tier | Unlock height |
|---|---|---|---|
| mint tier 0 `69a0f7ff…` | redeemed (by a later transaction) | 0 | 23,877,309 |
| mint tier 1 `f4ff8a68…` | unlockable | 1 | 24,043,346 |
| mint tier 2 `6a3c0283…` | redeemed (by a later transaction) | 2 | 24,403,160 |
| mint tier 3 `4d2c47b3…` | open | 3 | 25,011,195 |
| mint tier 4 `c59a6716…` | open | 4 | 26,505,184 |
| mint tier 5 `6ec45a34…` | open | 5 | 28,286,440 |
| mint tier 6 `719c6531…` | open | 6 | 30,488,713 |
| mint tier 7 `43847d5b…` | open | 7 | 34,736,039 |
| mint tier 8 `215cdcdf…` | open | 8 | 38,865,464 |
| mint tier 9 `ababa454…` | open | 9 | 44,893,635 |
| redeem-full `e615bcaa…` (closed vault) | redeemed, `redeemTxid` = `e615bcaa…` | 0 | 24,667,604 |
| redeem-change `aa93849a…` (closed vault) | redeemed, `redeemTxid` = `aa93849a…` | 1 | 24,650,985 |

Every vault was found under its owner key with the right mint outpoint, tier and unlock height, and both redeemed vaults point at the recorded redeem. `GET /api/digidollar/vaults/c59a6716…/0/redeem-needs` at height 24,693,306 returned `canRedeem: false`, reason `not_unlocked`, 1,811,878 blocks to unlock, principal 50,000 ¢, health 200%, ERR inactive, required burn 50,000 ¢ (10,000 per 10,000).

## Unconfirmed rules the builders depend on

SC-001 asks that at least 90% of the rules the builders depend on are confirmed against real chain transactions. Today **16 of 27 (59%)** are, so SC-001 isn't met yet. Counting regtest as well, 22 of 27 (81%) are.

Confirmed on chain:

- Mints: the version marker, the output order, the data payload, and the DD output to the owner key tweaked.
- Collateral script: the NUMS key, both leaves and the leaf version, and the leaf script encoding.
- Timing: the unlock-height rule and the lock blocks of every tier.
- Fees: what Core charges, for mints and redeems (C1, closed).
- Redeems: the input order and sequences, the output order and full collateral return, the DD change and data output, `nLockTime`, and the Normal-leaf witness and sighash.

Confirmed on regtest only. No mainnet transaction can show these:

- Collateral ratios and DCA bands.
- The required collateral formula and the 1% margin.
- Collateral can't pay the fee.
- ERR bands and ceiling division.
- The ERR 125% cap.
- `getprotectionstatus` field names.

Still source only:

| Rule | What would confirm it |
|---|---|
| Mint limits and minimum DD output | a regtest case at the limits |
| Mint change threshold and two-pass fee | a regtest case with change near 1,000 sats |
| Legacy data output rejected | a regtest case |
| Burn checked at the mining block's health | a regtest case that changes health between relay and mining |
| Confirmation window (mint after `unlock − lock blocks` invalid) | a regtest case that mines a mint late |
