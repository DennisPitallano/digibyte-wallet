# Feature Specification: DigiDollar mint and redeem foundations

**Feature Branch**: `feature/digidollar-mint-redeem-foundations`

**Created**: 2026-11-16

**Revised**: 2026-12-07 (rewritten now that the project runs its own full node; see "What changed in this revision"). Corrected the same day after a review against DigiByte Core v9.26.7 consensus code (Clarifications, review session).

**Status**: Draft

**Input**: User description: "DigiDollar mint and redeem foundations (spec 015). Make minting and redeeming DigiDollar possible in the wallet later, without any UI in this spec: pin down the exact mint and redeem transaction formats from the DigiByte Core documentation and real mainnet transactions, build and verify the transaction builders and a collateral position reader against those transactions." Revision input (2026-12-07): "Now that the node is fully implemented, re-read the DigiByte Core documentation and assess our current setup." The assessment found that our own node now supplies the price, health and collateral checks the first draft planned to get from the gateway and digibyte.io.

## Background

The wallet can show DigiDollar balances and history, and send DigiDollar it already holds. It cannot create new DigiDollar (mint, by locking DGB as collateral) or give DigiDollar back to unlock the collateral (redeem). Spec 001 (FR-028) keeps both out of the wallet, and that rule stays in force here.

The project now runs its own DigiByte Core v9.26.7 full node behind the node API (specs 004, 038, `docs/HOME_NODE.md`). The node API already wraps the node's DigiDollar calls, but the mint, redeem and position calls (`/mint`, `/redeem`, `/positions`, `/positions/{id}/redemption`) act on the **node's own wallet**: the operator's keys and DGB. They can never mint or redeem for a wallet user, whose keys stay on their device. A user's mint has to be built and signed by the wallet itself.

Four things stand between the wallet and minting or redeeming:

1. **The exact transaction formats are not written down in this project** or checked against real mainnet transactions. The DigiByte Core sources and documentation are specific (see "Format as read from DigiByte Core v9.26.7" below), but nothing here has been verified against chain data.
2. **The wallet has no way to build or read them.** The cryptography layer can build and sign DigiDollar sends and read a mint's DigiDollar amount. It cannot build a mint or a redeem, or read a whole vault (collateral, unlock height, tier, owner) back from the chain.
3. **The node API cannot answer per-user questions about vaults.** `listdigidollarpositions` and `getredemptioninfo` only see vaults in the node's own wallet. A user who minted, or who restores a wallet that minted, needs a public read that finds vaults by owner key, the way `/addresses/utxos` finds DigiDollar by address.
4. **A mint's collateral depends on network state the wallet cannot compute**: the oracle price the next block will use, system health (a total over every open vault) and the health factor it implies, and whether minting is paused. The node's `estimatecollateral` reports all of these, including Core's own 1% wallet safety margin and the reason when minting is restricted. A redeem under the emergency (ERR) rule needs the extra burn, which the node computes from the same health.

This spec produces the foundations: the verified formats, the transaction builders and reader, and the node API reads a later wallet flow needs. It adds nothing a wallet user can see or press.

Terms: "golden vector" means a real transaction from the chain (raw bytes plus the facts it should decode to) used as the test that the builders and reader are right. "Vault" means one locked collateral output together with the DigiDollar minted against it; DigiByte Core and the operator routes call it a "position" (`listdigidollarpositions`, `/positions`), and this spec uses "position" only when naming those. The new public node API reads are named `vaults` so they are never confused with the operator's `/positions`, which act on the node's own wallet. "Owner key" is the x-only public key written in the mint's data output; the vault's spending paths check a signature from it, and the mint's DigiDollar output pays to it (tweaked, key path only).

## What changed in this revision

| First draft (2026-11-16, 2026-12-05) | This revision | Why |
|---|---|---|
| Story 4: the SPV gateway reads and verifies the oracle commitment from blocks | **Removed.** | Our full node already validates the oracle bundles and serves the price it checks mints against (`getoracleprice`, and the next-block quote inside `estimatecollateral`). Re-verifying in the gateway duplicates consensus code for no gain while we run our own node. |
| Story 5: decide whether to retire digibyte.io for the oracle display | **Removed from this spec.** | Moving spec 014's display to the node's price is a separate, small change to a shipped feature. Recorded as a follow-up. |
| Story 6: health from digibyte.io through the `DigiByte.Api` relay, plus project-chosen margins (5-point boundary bump, 20-block freshness, 2% price tolerance) | **Replaced** by the node's `estimatecollateral`. | The node computes the next-block health, factor, restriction and the 1% wallet margin exactly as Core's own wallet does. Our extra margins guarded against an unverified third-party source we no longer need. |
| Vaults read only from raw transactions | **Added**: a node API read of vaults by owner key, and of the emergency burn. | `listdigidollarpositions` / `getredemptioninfo` only cover the node's wallet. |
| Emergency redeem through the ERR leaf, burning exactly the required amount; fees as rules | **Corrected** (review against Core consensus code): always the Normal leaf, burn at least the requirement, lock time and sequence rules added, fees recorded as Core's wallet policy, Thaw Day recorded as passed, owner-key and restore rules added. | Core's wallet signs only the Normal leaf and consensus decides normal versus emergency from health, checking the burn as a minimum. |
| Pure collateral calculator required to match `estimatecollateral` | **Kept, smaller**: used to check the node's answer, not to replace it. | A wallet-side check that the node's figure follows the published formula catches a wrong or tampered answer before funds are locked. |

## Format as read from DigiByte Core v9.26.7

Recorded here so the research has a starting point; each line is "documentation/source only" until the research confirms it on chain (FR-004). Sources: `DIGIDOLLAR_WALLET_INTEGRATION.md`, `RELEASE_v9.26.6.md`, `RELEASE_v9.26.7.md`, `src/consensus/digidollar.h`, `src/digidollar/scripts.cpp`, `src/digidollar/txbuilder.cpp`, `src/rpc/digidollar.cpp` at tag `v9.26.7`.

- **Version**: a DigiDollar transaction has `nVersion & 0xFFFF == 0x0770`; the type is `nVersion >> 24` (1 mint, 2 transfer, 3 redeem).
- **Mint outputs**: a collateral output (P2TR, value = the DGB locked), one zero-value DigiDollar output (P2TR to the owner key tweaked with no script tree), the data output, then DGB change. Older mints may order change differently (v9.26.6 note 10).
- **Mint data output**: `OP_RETURN "DD" 1 <dd_cents> <unlock_height> <tier> <owner_xonly_32>`. One real mainnet mint (block 24,402,725, txid `c59a6716…f011`, already a test vector in `DdTxParserTests`) decodes to 50,000 cents, unlock height 26,505,184, tier 4, consistent with the rule below.
- **Unlock height**: the height the mint is built at + the tier's lock length in blocks + 100 (`MINT_LOCK_CONFIRMATION_BUFFER_BLOCKS`). A block may include the mint only while the lock left to run is at least the tier's full length, so a mint that is not mined within about 100 blocks can never be mined.
- **Collateral output**: Taproot with a fixed unspendable internal key (`GetCollateralNUMSKey`) and two script leaves at depth 1, leaf version 0xC0:
  - Normal: `<unlock_height> OP_CHECKLOCKTIMEVERIFY OP_DROP OP_DIGIDOLLAR <dd_cents> OP_DDVERIFY <owner_xonly> OP_CHECKSIG`
  - ERR: `<unlock_height> OP_CHECKLOCKTIMEVERIFY OP_DROP 100 OP_CHECKCOLLATERAL OP_NOT OP_VERIFY OP_DIGIDOLLAR <dd_cents> OP_DDVERIFY <owner_xonly> OP_CHECKSIG`
  - `OP_DIGIDOLLAR` (0xbb), `OP_DDVERIFY` (0xbc) and `OP_CHECKCOLLATERAL` (0xbe) are DigiDollar opcodes in Tapscript OP_SUCCESSx slots, enforced from the buried activation height (mainnet 23,869,440).
  - Core's own wallet signs **only the Normal leaf**, also during an emergency (`src/wallet/digidollarwallet.cpp`, the collateral signer). The ERR leaf is in every vault's script tree, so the builders must include it to get the right output key, but nothing in Core's wallet spends through it; it would need an extra collateral-ratio witness value. The network decides normal versus emergency from system health (see Redeem).
  - Consensus rebuilds the expected collateral script from the mint's amount, unlock height and owner key and rejects a mismatch (`bad-collateral-reconstruction`, `bad-collateral-nums-mismatch`). The collateral must be at least 546 satoshis (`collateral-dust`).
- **Tiers** (lock blocks at 15 s, collateral ratio): 0: 240, 1000% (testing/onboarding) · 1: 30 days, 500% · 2: 90 d, 400% · 3: 180 d, 350% · 4: 1 y, 300% · 5: 2 y, 275% · 6: 3 y, 250% · 7: 5 y, 225% · 8: 7 y, 212% · 9: 10 y, 200%. Non-canonical lengths are rejected. The table is the same on every network in the source (`collateralRatios`, `src/consensus/digidollar.h`), so mainnet should accept tier 0; to be confirmed on chain.
- **Collateral**: `required_sats = dd_cents × 10^8 × ratio × factor / price_micro_usd` (exact rounding to be confirmed from `CalculateRequiredCollateral`), with the health factor 1.0 at ≥150% health, 1.25 at 120–149%, 1.5 at 110–119%, 2.0 below 110%. Core's wallet locks `required × 101 / 100` (`ApplyCollateralSafetyMargin`).
- **Limits**: mint $100 to $100,000 (10,000 to 10,000,000 cents); a minimum DigiDollar output (`GetMinimumDDOutput`, value to be read per network).
- **Fees**: Core's wallet computes a DigiDollar fee as a rate on its size estimate, at least 0.1 DGB (`MIN_DD_TX_FEE`). Redeems use 0.35 DGB/kB (`MIN_DD_FEE_RATE`). Mints use the rate the Qt wallet passes, 0.005 DGB/kB (`src/qt/walletmodel.cpp:985`), so any normal mint pays the 0.1 DGB floor, as mainnet mints do (format record, conflict C1). This is **wallet policy, not a network rule**: neither consensus nor the node's relay rules enforce it beyond the normal minimum relay fee. This project matches it exactly, including Core's size estimate (`EstimateTransactionVSize`, `src/digidollar/txbuilder.cpp`: 110 witness bytes per input plus a 35% margin; exact formula to be read in the research), so our transactions pay what Core's wallet pays and real transactions built at the default rate can be reproduced to the satoshi. The fee is paid from ordinary DGB inputs; consensus forbids using the collateral for it (see Redeem).
- **Redeem**: spends the collateral output through the Normal leaf after the unlock height, burns DigiDollar (DigiDollar inputs minus any DigiDollar change), returns the collateral to an address, and DGB change to the wallet. Partial redemption does not exist. What consensus checks (`src/digidollar/validation.cpp`):
  - The lock time must equal the vault's unlock height exactly, and the collateral and DigiDollar inputs use sequence `0xFFFFFFFE` so the lock time is checked (`src/digidollar/txbuilder.cpp`).
  - **Normal or emergency is decided by the system health of the block that mines the redeem**, not by the leaf used. At 100% health or more the burn must be at least the vault's principal. Below 100% it must be at least `GetRequiredDDBurn(principal, health)` = principal / the emergency ratio, at most 125% of principal (`src/consensus/err.cpp`), and a redeem burning only the principal is rejected (`redemption-err-active`, `bad-collateral-release-partial-burn`). The burn is checked as **at least** the requirement, never exactly.
  - DGB outputs may not exceed the collateral plus the separate DGB fee inputs (`bad-collateral-release-excessive`), so the collateral cannot pay the fee; at least one DGB output is required (`bad-redeem-no-dgb-output`); some DigiDollar must be burned (`bad-redeem-dd-not-burned`).
  - The data output `OP_RETURN "DD" 3 <dd_change>` is present **only when there is DigiDollar change**; a full redeem has none (fixed in the node API index by PR #159). The old `OP_DIGIDOLLAR` data output is invalid (`bad-redeem-legacy-dd-opreturn`).
- **Thaw Day** (mainnet block 24,490,000, testnet26 432,100) **has passed on both networks** (mainnet was at 24,690,859 on 2026-12-07). Health now counts the principal of open vaults; a new price check replaces the old mint freeze; the emergency burn can be larger than under the old rules. The pre-Thaw rules are history: every new golden vector comes from after Thaw Day, and older vectors are kept only to test the reader.
- **Planned, not built**: the post-quantum mint payload (`doc/DIGIDOLLAR_OPRETURN_PQC_MINT_PLAN.md`) is not implemented by the builders here.

## Clarifications

### Session 2026-11-16

- Q: If the DigiByte Core post-quantum mint plan changes the mint data payload, which format should the builders target? → A: Only the format real mainnet transactions use today. The post-quantum layout is recorded as "planned, not built".
- Q: Should the builders also support multisig wallets for minting and redeeming, or only single-key wallets? → A: Single-key (recovery-phrase) wallets only, matching spec 001 FR-030. Multisig mint and redeem is a later follow-up.

### Session 2026-12-05 (superseded 2026-12-07)

- The decisions to take system health from digibyte.io, with the project's own margins and freshness rules, are withdrawn. The node supplies health (see Session 2026-12-07).

### Session 2026-12-07

- Q: Where do the price, health, factor and minting restrictions for a quote come from? → A: The project's own node, through the node API's existing public `GET /api/digidollar/collateral/estimate` (`estimatecollateral`), which does not use a node wallet.
- Q: Is it safe for the wallet to trust the node's estimate? → A: The node is the project's own, and a wrong estimate cannot lose funds: too little collateral makes the network reject the mint (`insufficient-collateral`) and the DGB stays in the wallet; too much is returned on redeem. The wallet still checks the estimate against the published formula (FR-021) so a wrong answer is caught before a mint is built.
- Q: What if the node API is unreachable? → A: No quote and no mint or redeem. The wallet never falls back to an assumed health factor or a third-party price.
- Q: Should the node API's operator mint/redeem routes (which use the node's own wallet) be kept? → A: Kept for operator use, unchanged in purpose, with the small fixes in FR-023. They are never used by a wallet flow.
- Q: Where are the builders' mints and redeems proven valid by a real DigiByte Core node? → A: Both: a local regtest node with Core's mock oracle checks every rule, emergency redeems included, and one tier-0 mint and redeem round trip runs on testnet26 with the real oracle.
- Q: How do the builders work out the DGB fee, given that golden vectors are compared to the satoshi? → A: They copy Core's fee calculation exactly (its size estimate, 0.35 DGB/kB, at least 0.1 DGB), so vectors match including DGB change; a vector made with a non-default fee rate is compared on everything except the change, with the reason recorded.
- Q: How many owner keys may the wallet send in one request when it asks the node API for its vaults? → A: Up to 200, the same as `/addresses/utxos`, with the same `413` error above it.
- Q: Should the regtest node checks run in GitHub CI or locally before merging? → A: In CI, as a separate job that starts a DigiByte Core v9.26.7 regtest node and runs them, only on pull requests that change the cryptography layer or the node API's DigiDollar code; a failure blocks the merge.
- Q: Should the node API's new vault reads and index change go live on the home node in this spec, or wait for spec 016? → A: Go live in this spec, unannounced and unused by the wallet, with the one-time index rebuild run at a quiet time the maintainer chooses.
- Q: Should the node API's vault reads also go live for testnet26 in this spec? → A: No, mainnet only. The code supports testnet26 and is tested on regtest and testnet26, but deploying a public testnet26 node API is a follow-up before spec 016 offers testnet26 vaults.
- Q: How long after getting a collateral quote may the wallet still build a mint from it? → A: Up to 4 blocks (about 1 minute): the mint builder refuses a quote whose height is more than 4 blocks below the build height, and a new quote is fetched.
- Q: FR-010a counts each mint's owner key toward the wallet's limit on unused addresses, but this spec has no wallet flow that hands out keys. Should that counting rule move to spec 016? → A: Yes. FR-010a keeps "a fresh owner key per mint, never reused"; counting it toward the unused-address limit is spec 016's job, because the wallet service is what hands out owner keys.
- Q: Which name should the new public node API reads use, "vaults" or "positions" (the operator routes' word), and which word should the spec use? → A: "Vaults": `/api/digidollar/vaults/by-owner` and `/api/digidollar/vaults/{mintTxid}/{collateralVout}/redeem-needs`. The spec says "vault" throughout and keeps "position" only when naming Core's calls and the operator routes.

### Session 2026-12-07 (review against Core consensus code)

- Q: Which script path does an emergency redeem use? → A: The Normal leaf, as Core's wallet does. Consensus picks normal or emergency rules from system health and checks the burn; it does not look at which leaf was used. The ERR leaf is built into the script tree (it changes the output key) but the builders never spend through it.
- Q: Must the burn equal the required amount? → A: No. Consensus requires at least the requirement, computed from the health of the block that mines the redeem. The builder burns at least the requirement known when it builds. If health falls before the redeem is mined and the requirement rises, the network rejects the redeem and nothing is lost; the later wallet flow (spec 016) rebuilds it.
- Q: Are the 0.35 DGB/kB rate and 0.1 DGB minimum network rules? → A: No, they are Core's wallet policy. The project matches them by choice.
- Q (2026-12-07): Mainnet mints pay the 0.1 DGB floor, not the 0.35 DGB/kB formula. Which should the mint builder follow? → A: Match Core's Qt wallet: mints are priced at 0.005 DGB/kB with the 0.1 DGB floor; redeems stay at 0.35 DGB/kB.
- Q: Should the emergency burn come only from the node? → A: The node supplies health and its own figure for the burn; the wallet also checks that figure against Core's formula (FR-022a), the same way it checks the collateral estimate.
- Q: Which keys are owner keys, and how are vaults found on restore? → A: A fresh external DigiDollar key per mint (`m/86'/20'/0'/0/i` on mainnet, `m/86'/1'/0'/0/i` on testnet26): its untweaked key is the owner key in the data output and its tweaked key receives the minted DigiDollar, exactly as in Core. Restore asks the node API for vaults owned by the keys the wallet derives on both coin types it already scans for DigiDollar (20 and Core's 0 on mainnet), so vaults minted by DigiByte Core from the same recovery phrase are found too.

## User Scenarios & Testing *(mandatory)*

The people served by this spec are the wallet's maintainers and the later specs that build on it (016: wallet service and vault tracking; 017: screens behind a switch). Wallet users benefit when those ship.

### User Story 1 - A written, verified description of mint and redeem (Priority: P1)

A maintainer opens one document and finds, for mint and for redeem: every output and its order, the collateral script and its two spending paths, the data payload and each of its fields, the lock tiers with their collateral ratios and lock lengths, the unlock-height rule and the confirmation window it implies, the mint limits, the minimum DigiDollar output, the fee rules, what makes a redeem valid, what changes under the emergency (ERR) rule and at Thaw Day. Each rule is marked as confirmed against real chain data or as taken from documentation only.

**Why this priority**: Everything else depends on getting the formats right. A wrong lock script or amount rule in a transaction that locks real funds can strand them for up to ten years.

**Independent Test**: For each rule, find the real transaction or the source passage that backs it. Pick any captured mint or redeem and read it by hand using only the document. Every field must match.

**Acceptance Scenarios**:

1. **Given** the research is done, **When** a maintainer looks up the mint, **Then** the document lists each output, its order, value and script form, the two collateral leaves byte for byte, and the data fields with their encodings, citing a real transaction for each.
2. **Given** the research is done, **When** a maintainer looks up the tiers, **Then** each shows its lock length and ratio, and whether it was seen on chain or only in the source.
3. **Given** a documented rule conflicts with a real transaction, **When** the maintainer reads the document, **Then** both sources are listed with the rule the wallet follows (the chain wins).
4. **Given** a rule could not be confirmed from chain data, **When** the maintainer reads the document, **Then** it is marked unconfirmed and a later spec cannot treat it as settled.

---

### User Story 2 - Build mint and redeem transactions that match the chain exactly (Priority: P1)

A maintainer can ask the cryptography layer to build an unsigned mint (DigiDollar amount, tier, the height it is built at, owner key, collateral amount, funding coins, change address) and an unsigned redeem (a vault, the DigiDollar to burn, DigiDollar inputs, fee coins, destination, change address), and sign each with the wallet's keys. The bytes match what the real network produces for the same inputs, and the node accepts them.

**Why this priority**: This is the core of "possible". With correct builders, the later service and UI work is plumbing.

**Independent Test**: For each golden vector, feed the builder the inputs read from that transaction and compare outputs, order, scripts, amounts and payload with the real one. Then check that the builder refuses invalid requests, and that built-and-signed mints and redeems confirm on a regtest node driven by the mock oracle (every rule, emergency redeems included) and in one tier-0 round trip on testnet26.

**Acceptance Scenarios**:

1. **Given** the inputs of a real mainnet mint, **When** the builder builds a mint, **Then** the outputs, their order, scripts (including the collateral output's Taproot key from the two leaves and the unspendable internal key), amounts and data payload equal the real transaction's.
2. **Given** the inputs of a real mainnet redeem (full, and with DigiDollar change where one exists), **When** the builder builds a redeem, **Then** the outputs and the presence or absence of the data output equal the real transaction's.
3. **Given** a mint request below the minimum, above the maximum, with an unknown tier, or with collateral below the requirement at the price and factor given, **When** the builder is asked to build it, **Then** it refuses with a reason and builds nothing.
4. **Given** a redeem for a vault whose unlock height has not been reached, for less than the required burn, or whose DigiDollar inputs do not cover the burn, **When** the builder is asked to build it, **Then** it refuses with a reason.
5. **Given** the node reports system health below 100% and a required burn, **When** a redeem is built, **Then** it spends the collateral through the Normal leaf, burns at least that amount, returns any DigiDollar change with the matching data output, and refuses if the requirement is above 125% of the principal or disagrees with Core's formula for that health.
6. **Given** any redeem, **When** it is built, **Then** its lock time equals the vault's unlock height, the collateral and DigiDollar inputs use sequence `0xFFFFFFFE`, there is at least one DGB output, and the DGB outputs do not exceed the collateral plus the fee inputs.
7. **Given** the fee policy, **When** a mint or redeem is built, **Then** the fee equals what Core's wallet computes for the same inputs and outputs (on Core's size estimate, 0.005 DGB/kB for a mint and 0.35 DGB/kB for a redeem, at least 0.1 DGB), and is paid from funding coins, never from the collateral.
8. **Given** a redeem names a destination for the collateral, **When** the wallet cannot also supply its own change address, **Then** the builder refuses, so leftover DGB never goes to an address the wallet does not own.
9. **Given** mints for every tier and redeems at health above and below 100%, built and signed with test keys on a regtest node whose price and health are set through Core's mock oracle, **When** they are sent to that node and mined, **Then** every valid one confirms and every invalid one is rejected with the expected reason (FR-013).
10. **Given** a tier-0 mint built and signed with test keys on testnet26, **When** it is sent and, after its 240-block lock, redeemed, **Then** both confirm (FR-013).

---

### User Story 3 - Read a vault back from the chain (Priority: P1)

Given a raw transaction, a maintainer can find out whether it is a mint, a redeem, or neither; for a mint, read the vault it created (collateral outpoint and amount, DigiDollar minted, tier, unlock height, owner key); for a redeem, which vault it closed and the DigiDollar burned and returned.

**Why this priority**: Redeem needs to know what was locked and when it unlocks, and the reader is the check that the builder's output is understood the same way the chain's is.

**Independent Test**: Run the reader over every golden vector and over ordinary transfers and plain DGB transactions.

**Acceptance Scenarios**:

1. **Given** a real mint, **When** the reader reads it, **Then** it returns the collateral amount and outpoint, DigiDollar in cents, tier, unlock height and owner key, and confirms the collateral script equals the one rebuilt from those facts.
2. **Given** a real redeem, full or with change, **When** the reader reads it, **Then** it returns the vault it closed, the DigiDollar burned and any DigiDollar change.
3. **Given** a transfer or a plain DGB transaction, **When** the reader reads it, **Then** it reports "not a mint or redeem".
4. **Given** truncated, malformed or contradictory data (a tier that does not match the unlock height, a collateral script that does not match the payload, two data outputs), **When** the reader reads it, **Then** it reports "invalid" with the reason and never returns a vault.
5. **Given** the same transaction built by the builder and read by the reader, **When** the facts are compared, **Then** they equal the inputs.

---

### User Story 4 - Find a wallet's vaults through the node API (Priority: P1)

A later wallet flow can ask the node API, with only owner keys in the request body, for every vault those keys own: open, unlockable, redeemed, and mints that are still unconfirmed or can no longer confirm. It can also ask for what a redeem of one vault needs right now: whether it can be redeemed, the required burn (normal or emergency), and the blocks left until unlock.

**Why this priority**: Without it the wallet cannot list a user's vaults, restore them from a recovery phrase, or redeem under the emergency rule correctly after Thaw Day.

**Independent Test**: Index a range of mainnet blocks that contains known mints and redeems, then query by each mint's owner key and compare with the reader's facts and with the node's own view of the chain.

**Acceptance Scenarios**:

1. **Given** the index has seen a mint, **When** the wallet asks with its owner key, **Then** the vault is returned with collateral outpoint and amount, DigiDollar minted, tier, unlock height, mint height and state, and nothing about any key not asked for.
2. **Given** the vault's collateral has been spent by a redeem, **When** the wallet asks, **Then** the vault shows as redeemed with the redeem txid and height.
3. **Given** a mint is in the mempool, or its confirmation window has passed without it being mined, **When** the wallet asks, **Then** the vault shows as pending or expired, never as open.
4. **Given** a reorg removes a mint or a redeem, **When** the index rolls back, **Then** the vault's state follows the chain the node sees.
5. **Given** a vault, **When** the wallet asks what a redeem needs, **Then** the answer gives can-redeem, blocks to unlock, the required burn and whether the emergency rule applies, using the node's current health, and the same height it was computed at.
6. **Given** the node API is not synced or the index is still catching up, **When** the wallet asks, **Then** the answer says so instead of returning a partial list as complete.

---

### User Story 5 - A collateral quote the wallet can check (Priority: P1)

A maintainer can get, for a DigiDollar amount and tier, the DGB a mint must lock, from the node, and check it in the cryptography layer against the published formula before building the mint.

**Why this priority**: The mint builder takes the collateral as an input. A wrong figure either gets the mint rejected or locks DGB needlessly for years.

**Independent Test**: For every tier and health factor (1.0, 1.25, 1.5, 2.0) at a set mock price on regtest or testnet26, the wallet's check agrees with `estimatecollateral` to the satoshi; altered answers are refused.

**Acceptance Scenarios**:

1. **Given** an amount and tier, **When** the node API's estimate is asked, **Then** it returns the minimum collateral, the collateral Core's wallet would lock (with the 1% margin), price, health, factor, effective ratio, the height or block it applies to, and the restriction and its reason.
2. **Given** an estimate, **When** the wallet checks it, **Then** the minimum equals the formula for that price, tier and factor, the factor matches the health band, and the wallet collateral equals the minimum plus 1%; any mismatch refuses the quote.
3. **Given** minting is restricted (emergency state, price-swing pause, no eligible price), **When** a quote is asked, **Then** none is given and the node's reason is returned.
4. **Given** the node API is unreachable or answers with a missing or wrong-typed field, **When** a quote is asked, **Then** the answer is "unavailable", never a guessed factor or a third-party price.

---

### Edge Cases

- The mint is not mined within its confirmation window (about 100 blocks). It can never be mined; the wallet must treat its coins as free again and show the attempt as expired, not as a vault (Story 4 state; the coin release itself is spec 016's job).
- Health crosses a factor boundary between the quote and the block that mines the mint. The 1% margin covers small price moves only; a factor change gets the mint rejected with the DGB kept, and the later screen offers a fresh quote.
- The user takes longer than 4 blocks to confirm a mint. The builder refuses the stale quote and a new one is fetched, so a mint is never built on a quote more than about a minute old.
- Funding coins are too fragmented for one transaction. Core's own wallet merges coins first (`consolidation_pending`); the builder refuses with a reason and does not partly build. Whether the wallet offers a merge is spec 016's choice.
- The documentation, source and chain disagree on a field, an order or a limit. The chain wins; the conflict is recorded.
- A tier has never appeared on chain (for example the longest locks). It is marked unconfirmed and the builder follows the source rule.
- Tier 0 (1 hour, 1000%) is described as "testing/onboarding" but is in the same consensus table on every network. The research confirms on chain whether mainnet accepts it; spec 017 decides whether users see it.
- Health falls below 100% between building a normal redeem and the block that mines it. The network rejects it (`redemption-err-active`), the DigiDollar and collateral stay where they were, and the redeem is rebuilt with the emergency burn.
- A vault was minted by DigiByte Core from the same recovery phrase. Its owner key is on Core's coin type (0 on mainnet); the restore search covers it.
- A redeem's DigiDollar inputs come from several outputs. The burn is their total minus any DigiDollar change.
- A mint that was never mined and that the node API never saw unconfirmed (or saw only before its last restart) cannot be reported as expired: nothing on chain records it. The node API reports expired only for mints it saw in its mempool since it last started; the wallet's own record of its attempts is spec 016's job.
- Old mints place change before the collateral. The reader finds the collateral by script, not by output index.
- Different networks use different activation heights and minimum outputs. Builders, reader and node API reads take the network as an input and never mix them.
- Fixture transactions are public chain data. No private key or seed appears in a fixture; test keys are generated by the tests.

## Requirements *(mandatory)*

### Functional Requirements

**Research and record**

- **FR-001**: The project MUST have a written record of the mint: outputs and order, script form of each output, both collateral leaves and the unspendable internal key, the zero-value DigiDollar output and its tweak, the data payload with each field and encoding, the version marker, the unlock-height rule and confirmation window.
- **FR-002**: The record MUST cover redeem: what makes it valid (unlock height reached; a burn of at least the principal, or at least the emergency burn when the health of the block that mines it is below 100%), the inputs and their witness for the script path used, the outputs, when the data output is present, where collateral and change go, and how the fee is paid.
- **FR-003**: The record MUST list the ten tiers with lock length and ratio, the health factor bands, the collateral formula and rounding, Core's 1% wallet margin, the mint limits, the minimum DigiDollar output per network, the fee rate and floor, the emergency burn rule and its limit, and what Thaw Day changes.
- **FR-004**: Every rule MUST be marked "confirmed on chain" (with the transaction it was seen in) or "documentation/source only". Conflicts MUST be listed with both sides and the chosen rule.
- **FR-005**: The record MUST name the DigiByte Core release the formats were checked against (v9.26.7 at the time of writing) and the documents and source files read. The post-quantum mint plan MUST be listed as "planned, not built" and MUST NOT be implemented.
- **FR-006**: The project MUST hold at least six real golden vectors: at least two mainnet mints of different tiers, one mainnet full redeem (no data output), and, where they exist, a redeem with DigiDollar change and an emergency-rule redeem. Testnet26 vectors MAY stand in for rules mainnet has not shown. Each vector MUST record its source (network, block, txid).

**Transaction builders and reader (cryptography layer)**

- **FR-007**: The cryptography layer MUST provide a mint builder that returns an unsigned mint in the recorded format from: DigiDollar amount, tier, build height, owner key, collateral amount, funding coins, change address and network. It MUST compute the unlock height by the recorded rule.
- **FR-007a**: The builders MUST support recovery-phrase (single-key) wallets only. A request naming a multisig owner or funding input MUST be refused.
- **FR-007b**: Both builders MUST compute the fee exactly as Core's wallet does for DigiDollar transactions: Core's size estimate (`EstimateTransactionVSize`) at the Qt wallet's rate, at least 0.1 DGB. That rate is 0.005 DGB/kB for a mint (`src/qt/walletmodel.cpp:985`) and 0.35 DGB/kB for a redeem. No other fee rate is offered in this spec.
- **FR-008**: The cryptography layer MUST provide a redeem builder that returns an unsigned redeem from: vault, required burn, DigiDollar inputs, fee coins, collateral destination, change address and network. It MUST always spend the collateral through the Normal leaf, set the lock time to the vault's unlock height, use sequence `0xFFFFFFFE` on the collateral and DigiDollar inputs, and burn at least the required burn (DigiDollar inputs minus DigiDollar change).
- **FR-009**: Both builders MUST refuse, with a stated reason and no output, any request that breaks a recorded rule: amount outside the limits, unknown tier, collateral below the requirement at the price and factor given, DigiDollar output below the minimum, unlock height not reached, burn below the required one, a required burn above 125% of principal or not matching Core's formula for the health given, DGB outputs above the collateral plus fee inputs, no DGB output, DigiDollar inputs that do not cover the burn, funding that cannot cover amount and fee, or no wallet-owned change address.
- **FR-010**: The cryptography layer MUST provide signing for both: the mint's ordinary inputs, and the redeem's collateral script-path input plus its DigiDollar and fee inputs. The collateral input needs a Schnorr signature by the **untweaked** owner private key over the script-path sighash for the Normal leaf, with that leaf and its control block in the witness. This is a new capability: the wallet's DigiDollar keys today only sign key-path spends with the tweaked key.
- **FR-010a**: The mint's owner key MUST be a fresh external DigiDollar key of the wallet, never reused for another mint. The cryptography layer provides the owner key for any index (untweaked key and its tweaked receive key); choosing the index and counting it toward the wallet's limit on unused addresses is spec 016's job.
- **FR-011**: The cryptography layer MUST provide a reader that classifies a raw transaction as mint, redeem or neither, returns vault facts for a mint and closing facts for a redeem, rebuilds the collateral script from the mint's facts and checks it matches, and reports malformed or contradictory data as invalid with a reason.
- **FR-012**: Builders, signers and reader MUST be pure: no network access, no clock reads, no randomness except through caller-supplied keys and the signature scheme's nonce rules.
- **FR-013**: Each builder MUST be tested against every relevant golden vector for equal outputs, order, scripts, amounts and data payload. Because the collateral script uses DigiDollar opcodes that no library outside DigiByte Core executes, built-and-signed transactions MUST also be checked by real DigiByte Core nodes in two places: (a) a local regtest node (the project's `docker-compose.yml` regtest service) with Core's mock oracle (`enablemockoracle`, `setmockoracleprice`) setting the price, which drives health, where every rule is exercised, including mints in every tier, normal redeems, emergency redeems at health below 100%, a normal redeem rejected after health falls below 100%, and each refusal case the network itself enforces; (b) one tier-0 mint and its redeem on testnet26 with the real oracle and test funds, sent, mined and recorded. The regtest checks in (a) MUST run automatically in CI as a separate job that starts a DigiByte Core v9.26.7 regtest node, triggered by pull requests that change the cryptography layer (`DigiByte.Crypto`) or the node API's DigiDollar code, and a failure MUST block the merge. The job MUST be a required check in branch protection, so it runs on every pull request and passes at once when none of those paths changed; otherwise pull requests outside those paths would wait on it forever. The testnet26 round trip in (b) is run once and recorded, not in CI.
- **FR-014**: Builders and reader MUST work for mainnet and testnet26, take the network as an input, and refuse a request whose addresses belong to the other network.
- **FR-015**: Following the project's rules for the cryptography layer, the tests MUST include each refusal in FR-009 and the reader's malformed-input paths (truncated, wrong marker, wrong tier, script that does not match the payload, trailing bytes).

**Node API reads (public, no node wallet)**

- **FR-016**: The node API's DigiDollar index MUST record, for every mint it indexes, the vault facts from FR-011, and for every redeem the vault it closed, with reorg rollback as the index already does for DigiDollar outputs. Adding this MUST rebuild the index once (the index version mechanism from PR #159).
- **FR-017**: The node API MUST offer a read of vaults by owner key (`POST /api/digidollar/vaults/by-owner`): owner keys only in the request body (never in the URL), at most 200 keys per request (above that, `413` with the error `too_many_keys`, matching `/addresses/utxos`), every vault of the keys asked for in the answer (owner keys are never reused, so about one per key), the same error shape and wallet-data rules as `/addresses/utxos`, and states open, unlockable, pending, expired, redeemed. Pending and expired come from the mempool overlay and the confirmation window.
- **FR-018**: The node API MUST offer a read of what a redeem of one vault needs now (`GET /api/digidollar/vaults/{mintTxid}/{collateralVout}/redeem-needs`): can-redeem, blocks to unlock, the required burn and whether the emergency rule applies, and the height the answer was computed at. The health and the emergency ratio MUST come from the node's own figures (`getprotectionstatus` `err.current_ratio` and `err.err_ratio_bps`). The node API applies only Core's final step, `ceil(principal × 10000 / err_ratio_bps)` (the principal itself when the ratio is 10000), and MUST NOT hold its own table from health to ratio, which could drift from Core. The node's `err.required_burn_per_10000` is returned alongside as a check. The answer MUST include the health it was computed from.
- **FR-019**: Both reads MUST say when the node is not synced or the index is behind the tip, rather than return an incomplete list as complete.
- **FR-020**: The node API's existing `GET /api/digidollar/collateral/estimate` MUST be documented as the quote source, and MUST pass through Core's restriction, reason, minimum collateral, wallet collateral (with margin), price, health, factor and effective ratio unchanged.

**Collateral quote check (cryptography layer)**

- **FR-021**: The cryptography layer MUST provide a pure collateral calculator using Core's formula and rounding, and a check that an estimate is internally consistent: the minimum equals the formula for its price, tier and factor; the factor matches its health band; the wallet collateral equals the minimum plus 1%. It MUST be tested against `estimatecollateral` for all 10 tiers and the 4 factors at a set mock price.
- **FR-022**: No quote MUST be given when the estimate reports a restriction, fails the check in FR-021, or is unavailable. The wallet MUST NOT fall back to an assumed factor or to digibyte.io.
- **FR-022a**: The cryptography layer MUST provide a pure emergency-burn calculator with Core's formula and rounding (`GetRequiredDDBurn`, `src/consensus/err.cpp`), and the redeem builder MUST refuse a required burn that disagrees with it for the principal and health given.
- **FR-022b**: A quote MUST carry the block height it applies to, and the mint builder MUST refuse a quote whose height is more than 4 blocks below the build height (about 1 minute at 15-second blocks); the caller then fetches a new quote. If the node does not report the height its estimate applies to, the node API adds the tip height it read **before** asking for the estimate, so a quote never claims to be newer than it is.

**Operator routes (node wallet)**

- **FR-023**: The node API's operator routes MUST keep working for operator use, with these corrections: `/mint` MUST return Core's `consolidation_pending` result as a distinct, non-success outcome; position states `expired_mint`, `abandoned_mint` and `conflicted_mint` MUST be passed through and documented; `/redeem` MUST document that the amount is the vault's full principal in cents. They MUST stay unreachable from a browser and MUST NOT be called by any wallet flow.

**Boundaries**

- **FR-024**: This spec MUST NOT add any screen, button, route, menu entry or text a wallet user can reach, MUST NOT call the builders or the new node API reads from any wallet flow, and MUST NOT change spec 001 FR-028. The mint teaser stays as it is.
- **FR-025**: This spec MUST NOT send any transaction to mainnet. Live checks use a local regtest node and testnet26 with test funds only.
- **FR-026**: No private key, seed or password may be stored in a fixture, document or log. Test keys are generated by the tests.
- **FR-027**: This spec MUST NOT change spec 014's oracle display or the digibyte.io feed. Moving that display to the node's price is a separate follow-up.
- **FR-028**: The index change and the new node API reads MUST be deployed to the mainnet home node in this spec (no public testnet26 node API is deployed here; the code still takes the network as an input and is tested on regtest and testnet26), with the one-time index rebuild (about 1.5 hours of DigiDollar reads reporting the index as behind) run at a quiet time the maintainer chooses. They MUST NOT be called by the wallet or announced in the wallet's settings, integrator documentation or any public page until spec 016 uses them.

### Key Entities *(include if feature involves data)*

- **Golden vector**: A real chain transaction as raw bytes, its network, block and txid, and the facts it must decode to.
- **Format record**: The written description of mint and redeem, tiers, limits, fees and the emergency and Thaw Day rules, with each rule's evidence level.
- **Lock tier**: One of ten levels with a lock length and a collateral ratio.
- **Mint request / Redeem request**: The inputs a builder takes (FR-007, FR-008).
- **Vault (Core: position)**: Collateral outpoint and amount, DigiDollar minted, tier, unlock height, owner key, mint height, network, and a state: pending, open, unlockable, expired, redeemed (with the redeem txid).
- **Redeem requirement**: For one vault at one height: can-redeem, blocks to unlock, required burn, emergency flag.
- **Collateral estimate**: The node's answer for an amount and tier: minimum and wallet collateral, price, health, factor, effective ratio, restriction and reason, and the height it applies to.
- **Collateral quote**: An estimate that passed the wallet's check (FR-021), with the height it applies to and usable for 4 blocks from that height (FR-022b), or "no quote" with the reason.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Every rule in the format record is marked confirmed or documentation/source only, and at least 90% of the rules the builders depend on are confirmed against real chain transactions; the rest are listed by name.
- **SC-002**: The builders reproduce 100% of the golden vectors (outputs, order, scripts, amounts and data payload). DGB change matches to the satoshi for every vector built at Core's default fee rate; a vector built at another rate is compared on everything except the change, and each such exception is listed with its fee rate. The reader decodes 100% of the vectors to their recorded facts.
- **SC-003**: Every refusal in FR-009 and every malformed case in FR-015 has a test, and none returns a vault or a transaction.
- **SC-004**: On regtest with the mock oracle, mints in all 10 tiers and redeems at health above and below 100% built by the builders confirm, and each network-enforced invalid case is rejected with the expected reason; these regtest checks pass in the CI job on the pull request that adds the builders; on testnet26 one tier-0 mint and its redeem confirm, with both txids recorded.
- **SC-005**: On the live home node, over a mainnet block range containing every golden vector, the node API's vaults-by-owner read returns exactly the vaults the reader finds for each owner key, with the right state. Reorg handling is proven in the node API tests on synthetic chains and against the regtest node with `invalidateblock` and `reconsiderblock`, not on the live node.
- **SC-006**: The wallet's collateral check agrees with `estimatecollateral` to the satoshi for all 10 tiers × 4 health factors, the emergency-burn calculator agrees with Core's `GetRequiredDDBurn` across health values from 1% to 99%, and every altered, restricted or unavailable estimate in the tests gives "no quote".
- **SC-007**: No wallet screen, route or flow changes: a review finds no user-reachable difference, and the existing wallet, cryptography and node API test suites still pass.

## Assumptions

- The project's own DigiByte Core node (v9.26.7 or later) and node API stay available and synced, as described in `docs/HOME_NODE.md`. If it is down, minting and redeeming are unavailable in later specs; there is no third-party fallback.
- The project's regtest node (`docker-compose.yml`) runs DigiByte Core v9.26.7 with DigiDollar active from height 0 and the mock-oracle calls available, so it can be driven to any price, and through the price to any health. A testnet26 node and test funds are available for the one live round trip (spec 001 FR-029); if none is running, standing one up (`docker-compose.testnet.yml`) is part of the plan.
- Real mainnet mints exist (one is already a test vector). If no mainnet full redeem, redeem with change or emergency redeem exists yet, testnet26 vectors stand in and the rule is marked accordingly.
- The wallet's existing DigiDollar keys serve as owner keys: they are BIP86 keys whose untweaked key matches what Core writes in the mint data output and whose tweaked key matches the minted DigiDollar output (`DigiDollarKeyDerivation`, checked against Core vectors in spec 001). Vaults are recoverable from the recovery phrase by asking the node API for the owner keys the wallet derives on both coin types it scans.
- The cryptography layer's current dependencies suffice for Taproot script trees and script-path signing; any new dependency is proposed in the plan and flagged as security-relevant under the project's rules.
- Sending owner keys to the project's own node API is the same exposure as the existing address-scoped DigiDollar reads, under the same rules (keys in the body, no logging of request bodies).
- Follow-ups outside this spec: a public testnet26 node and node API serving the vault reads (needed before spec 016 offers testnet26 vaults), spec 016 (wallet service: quotes, coin selection and merges, expired-mint coin release, vault tracking, and handing out owner keys counted toward the unused-address limit), spec 017 (screens behind a switch), multisig mint and redeem, and moving spec 014's oracle display from digibyte.io to the node's price.
