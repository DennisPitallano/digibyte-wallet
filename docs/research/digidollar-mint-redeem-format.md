# DigiDollar mint and redeem: the format record

**Spec**: [015 DigiDollar mint and redeem foundations](../../specs/015-digidollar-mint-redeem-foundations/spec.md) (FR-001 to FR-005) · **Research**: [research.md](../../specs/015-digidollar-mint-redeem-foundations/research.md)

**Checked against**: DigiByte Core **v9.26.7**. Source read: `src/digidollar/txbuilder.cpp`, `src/digidollar/scripts.cpp` and `scripts.h`, `src/digidollar/validation.cpp`, `src/consensus/digidollar.h`, `src/consensus/err.cpp`, `src/rpc/digidollar.cpp`, `src/wallet/digidollarwallet.cpp`. Chain data: mainnet mint `c59a6716028c720666e7c07c0de63bcca4388f1051013e7e7eb7635e4a6cf011` (block `6f25a240…1835`, height 24,402,725), recorded as the golden vector `mainnet-mint-tier4-c59a6716`.

**Evidence column.** Each rule is either **chain** (confirmed by a real transaction, txid given) or **source** (read from the v9.26.7 source only, `file:line`). The code that implements each rule is in `src/DigiByte.Crypto/DigiDollar/`.

**Status on 2026-12-07.** Only one real transaction has been recorded so far. More mainnet vectors (a second tier, a full redeem, a redeem with change) wait on the home node's DigiDollar index finishing its resync (tasks T017–T019). The regtest suites (T034, T035, T048) passed against a local v9.26.7 regtest node on 2026-12-07; see [Regtest evidence](#regtest-evidence-2026-12-07). Regtest results count as **regtest**, not **chain**, so SC-001's count below is unchanged. The testnet26 round trip (T038) hasn't been run yet; see [Unconfirmed rules](#unconfirmed-rules-the-builders-depend-on).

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
| Core's wallet always spends the Normal leaf: witness `[sig64, normal_leaf, control_block]`, BIP340 over the BIP341 script-path sighash, `SIGHASH_DEFAULT`. | source `digidollarwallet.cpp` |

## 4. Tiers, collateral and margin

| Tier | Lock | Lock blocks | Ratio | Evidence |
|---|---|---|---|---|
| 0 | 1 hour | 240 | 1000% | source |
| 1 | 30 days | 172,800 | 500% | source |
| 2 | 90 days | 518,400 | 400% | source |
| 3 | 180 days | 1,036,800 | 350% | source |
| 4 | 1 year | 2,102,400 | 300% | chain (lock blocks, `c59a6716…`); ratio source |
| 5 | 2 years | 4,204,800 | 275% | source |
| 6 | 3 years | 6,307,200 | 250% | source |
| 7 | 5 years | 10,512,000 | 225% | source |
| 8 | 7 years | 14,716,800 | 212% | source |
| 9 | 10 years | 21,024,000 | 200% | source |

The table is the same on mainnet, testnet26 and regtest (`collateralRatios`, `src/consensus/digidollar.h`).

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
fee    = max(floor(vsize × 35,000,000 / 1000), 10,000,000)      # 0.35 DGB/kB, floor 0.1 DGB
```

- The mint fee is computed twice: without a change output, then with one. Change below 1,000 sats goes to the fee. A fee above 50% of the inputs is refused. *source*.
- The redeem fee is computed once, before the fee change output is added, and paid from the fee inputs only. *source*.
- See [conflict C1](#conflicts): this formula doesn't give the fee the real mint paid.

## 7. Redeem

### Layout

| # | Input | Sequence | Evidence |
|---|---|---|---|
| 0 | The collateral outpoint | `0xFFFFFFFE` | source `txbuilder.cpp` ≈1225–1420 |
| 1… | DigiDollar inputs | `0xFFFFFFFE` | source |
| … | Fee inputs | `0xFFFFFFFF` | source |

| # | Output | Evidence |
|---|---|---|
| 0 | Collateral return: the **full** collateral. | source |
| 1 | Only with DigiDollar change: a zero-value P2TR to the owner key tweaked, then `OP_RETURN "DD" <3> <change_cents>`. | source |
| last | Fee change, only if ≥ 1,000 sats. | source |

- `nLockTime` = the vault's unlock height. The vault can be spent once `tip + 1 > nLockTime`, so a redeem is relayed once the tip reaches the unlock height. *source*.
- A full redeem (no change) has no DigiDollar output and no data output. *chain (index)*: the node index already handles these (PR #159); no full-redeem vector is recorded yet.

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
| C1 | Research R6 said every normal mint or redeem pays the 0.1 DGB floor (estimating 300–600 vB at about 0.01–0.02 DGB). | The formula in section 6 gives 35,000 sats per vB, so the real mint's skeleton (base 227 bytes, vsize 342) comes to **11,970,000 sats (0.1197 DGB)**, above the floor. The real mint `c59a6716…` paid exactly **10,000,000**. | **Open.** R6's arithmetic was wrong by a factor of ten and is corrected. The builders follow Core's source formula, and the mainnet vector is marked `feeRateIsDefault: false`, so it's compared on everything except the DGB change. The regtest suite decides what v9.26.7 itself charges; if it charges the floor, the estimator changes to match. |
| C2 | Research R3 took the tier lock blocks from `LockDaysToBlocks` (`days × 5760`). | The chain confirms only tier 4 (2,102,400). | Source values kept; tiers other than 4 wait for vectors (T018/T019). |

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
| Fee (C1) | Core's mempool accepted the builders' redeem fee of 0.1162 DGB. That shows the formula's fee is enough, not that Core would refuse 0.1 DGB, so C1 stays open. |

Not covered by regtest yet: mint limits and the minimum DD output, the mint change threshold, the legacy data output rejection, the burn checked at the mining block's health, and the confirmation window.

Two regtest behaviours the suites work around, neither a builder rule:

- Thaw Day isn't scheduled on regtest, so the legacy volatility freeze applies: mints are refused when the mock price is more than about 20% from where it started (6,500). The suites start at 7,000. Redeems aren't frozen. A restart clears the freeze.
- A block with a DD mint or redeem needs a fresh oracle bundle. With a stale mock price the miner leaves DD transactions out without an error (`generateblock` says `bad-oracle-missing`), so the suites set the price again before mining.

## Unconfirmed rules the builders depend on

SC-001 asks that at least 90% of the rules the builders depend on are confirmed on chain. Today **9 of 27 (33%)** are, so SC-001 isn't met yet. Confirmed: version marker; mint output order; mint data payload; DD output to the owner key tweaked; NUMS key; both leaves and the leaf version; leaf script encoding; unlock-height rule (consistent); tier 4 lock blocks.

Unconfirmed (source only), and what will confirm each:

| Rule | Confirmed by |
|---|---|
| Lock blocks of tiers 0–3 and 5–9 | mainnet/testnet26 vectors (T018/T019); regtest every-tier mints (T034) |
| Collateral ratios and DCA bands | regtest quote suite (T035) |
| Required collateral formula and 1% margin | regtest quote suite (T035) |
| Mint limits and minimum DD output | regtest (T034) |
| Fee formula (C1) | regtest (T034) |
| Mint change threshold and two-pass fee | regtest (T034) |
| Redeem input order and sequences | full-redeem vector (T018); regtest (T034) |
| Redeem output order, full collateral return | as above |
| Redeem DD change and data output | redeem-change vector (T018/T019); regtest (T034) |
| Redeem `nLockTime` and relay height | regtest (T034) |
| Collateral can't pay the fee | regtest (T034) |
| Legacy data output rejected | regtest (T034) |
| Normal-leaf witness and sighash | regtest (T034); testnet26 (T038) |
| ERR bands and ceiling division | regtest (T034, `required_burn_per_10000`) |
| ERR 125% cap | regtest (T034) |
| Burn checked at the mining block's health | regtest (T034) |
| Confirmation window (mint after `unlock − lock blocks` invalid) | regtest (T048 indexer check) |
| `getprotectionstatus` field names | regtest (T034, T048) |
