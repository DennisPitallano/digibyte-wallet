# Feature Specification: DigiDollar mint and redeem foundations

**Feature Branch**: `feature/digidollar-mint-redeem-foundations`

**Created**: 2026-11-16

**Revised**: 2026-12-07 (rewritten now that the project runs its own full node; see "What changed in this revision")

**Status**: Draft

**Input**: User description: "DigiDollar mint and redeem foundations (spec 015). Make minting and redeeming DigiDollar possible in the wallet later, without any UI in this spec: pin down the exact mint and redeem transaction formats from the DigiByte Core documentation and real mainnet transactions, build and verify the transaction builders and a collateral position reader against those transactions." Revision input (2026-12-07): "Now that the node is fully implemented, re-read the DigiByte Core documentation and assess our current setup." The assessment found that our own node now supplies the price, health and collateral checks the first draft planned to get from the gateway and digibyte.io.

## Background

The wallet can show DigiDollar balances and history, and send DigiDollar it already holds. It cannot create new DigiDollar (mint, by locking DGB as collateral) or give DigiDollar back to unlock the collateral (redeem). Spec 001 (FR-028) keeps both out of the wallet, and that rule stays in force here.

The project now runs its own DigiByte Core v9.26.7 full node behind the node API (specs 004, 038, `docs/HOME_NODE.md`). The node API already wraps the node's DigiDollar calls, but the mint, redeem and position calls (`/mint`, `/redeem`, `/positions`, `/positions/{id}/redemption`) act on the **node's own wallet**: the operator's keys and DGB. They can never mint or redeem for a wallet user, whose keys stay on their device. A user's mint has to be built and signed by the wallet itself.

Four things stand between the wallet and minting or redeeming:

1. **The exact transaction formats are not written down in this project** or checked against real mainnet transactions. The DigiByte Core sources and documentation are specific (see "Format as read from DigiByte Core v9.26.7" below), but nothing here has been verified against chain data.
2. **The wallet has no way to build or read them.** The cryptography layer can build and sign DigiDollar sends and read a mint's DigiDollar amount. It cannot build a mint or a redeem, or read a whole position (collateral, unlock height, tier, owner) back from the chain.
3. **The node API cannot answer per-user questions about positions.** `listdigidollarpositions` and `getredemptioninfo` only see positions in the node's own wallet. A user who minted, or who restores a wallet that minted, needs a public read that finds positions by owner key, the way `/addresses/utxos` finds DigiDollar by address.
4. **A mint's collateral depends on network state the wallet cannot compute**: the oracle price the next block will use, system health (a total over every open vault) and the health factor it implies, and whether minting is paused. The node's `estimatecollateral` reports all of these, including Core's own 1% wallet safety margin and the reason when minting is restricted. A redeem under the emergency (ERR) rule needs the extra burn, which the node computes from the same health.

This spec produces the foundations: the verified formats, the transaction builders and reader, and the node API reads a later wallet flow needs. It adds nothing a wallet user can see or press.

Terms: "golden vector" means a real transaction from the chain (raw bytes plus the facts it should decode to) used as the test that the builders and reader are right. "Position" or "vault" means one locked collateral output together with the DigiDollar minted against it. "Owner key" is the x-only public key written in the mint's data output; the vault's spending paths check a signature from it, and the mint's DigiDollar output pays to it (tweaked, key path only).

## What changed in this revision

| First draft (2026-11-16, 2026-12-05) | This revision | Why |
|---|---|---|
| Story 4: the SPV gateway reads and verifies the oracle commitment from blocks | **Removed.** | Our full node already validates the oracle bundles and serves the price it checks mints against (`getoracleprice`, and the next-block quote inside `estimatecollateral`). Re-verifying in the gateway duplicates consensus code for no gain while we run our own node. |
| Story 5: decide whether to retire digibyte.io for the oracle display | **Removed from this spec.** | Moving spec 014's display to the node's price is a separate, small change to a shipped feature. Recorded as a follow-up. |
| Story 6: health from digibyte.io through the `DigiByte.Api` relay, plus project-chosen margins (5-point boundary bump, 20-block freshness, 2% price tolerance) | **Replaced** by the node's `estimatecollateral`. | The node computes the next-block health, factor, restriction and the 1% wallet margin exactly as Core's own wallet does. Our extra margins guarded against an unverified third-party source we no longer need. |
| Positions read only from raw transactions | **Added**: a node API read of positions by owner key, and of the emergency burn. | `listdigidollarpositions` / `getredemptioninfo` only cover the node's wallet. |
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
- **Tiers** (lock blocks at 15 s, collateral ratio): 0: 240, 1000% (testing/onboarding) · 1: 30 days, 500% · 2: 90 d, 400% · 3: 180 d, 350% · 4: 1 y, 300% · 5: 2 y, 275% · 6: 3 y, 250% · 7: 5 y, 225% · 8: 7 y, 212% · 9: 10 y, 200%. Non-canonical lengths are rejected.
- **Collateral**: `required_sats = dd_cents × 10^8 × ratio × factor / price_micro_usd` (exact rounding to be confirmed from `CalculateRequiredCollateral`), with the health factor 1.0 at ≥150% health, 1.25 at 120–149%, 1.5 at 110–119%, 2.0 below 110%. Core's wallet locks `required × 101 / 100` (`ApplyCollateralSafetyMargin`).
- **Limits**: mint $100 to $100,000 (10,000 to 10,000,000 cents); a minimum DigiDollar output (`GetMinimumDDOutput`, value to be read per network).
- **Fees**: 0.35 DGB/kB (`MIN_DD_FEE_RATE`) on Core's size estimate, at least 0.1 DGB (`MIN_DD_TX_FEE`), paid from ordinary DGB inputs, never from the collateral.
- **Redeem**: spends the collateral output by a script path after the unlock height, burns DigiDollar inputs equal to the vault's full principal (normal) or the larger ERR burn, returns the collateral to an address, and DGB change to the wallet. The data output `OP_RETURN "DD" 3 <dd_change>` is present **only when there is DigiDollar change**; a full redeem has none (fixed in the node API index by PR #159). Partial redemption does not exist.
- **Thaw Day** (mainnet block 24,490,000, testnet26 432,100): health counts the principal of open vaults; a new price check replaces the old mint freeze; the ERR burn can be larger than before. Redeem must take the burn from the node, not compute it locally from older rules.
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

## User Scenarios & Testing *(mandatory)*

The people served by this spec are the wallet's maintainers and the later specs that build on it (016: wallet service and position tracking; 017: screens behind a switch). Wallet users benefit when those ship.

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

A maintainer can ask the cryptography layer to build an unsigned mint (DigiDollar amount, tier, the height it is built at, owner key, collateral amount, funding coins, change address) and an unsigned redeem (a position, the DigiDollar to burn, DigiDollar inputs, fee coins, destination, change address), and sign each with the wallet's keys. The bytes match what the real network produces for the same inputs, and the node accepts them.

**Why this priority**: This is the core of "possible". With correct builders, the later service and UI work is plumbing.

**Independent Test**: For each golden vector, feed the builder the inputs read from that transaction and compare outputs, order, scripts, amounts and payload with the real one. Then check that the builder refuses invalid requests, and that a built-and-signed mint and redeem pass the node's acceptance check on testnet26.

**Acceptance Scenarios**:

1. **Given** the inputs of a real mainnet mint, **When** the builder builds a mint, **Then** the outputs, their order, scripts (including the collateral output's Taproot key from the two leaves and the unspendable internal key), amounts and data payload equal the real transaction's.
2. **Given** the inputs of a real mainnet redeem (full, and with DigiDollar change where one exists), **When** the builder builds a redeem, **Then** the outputs and the presence or absence of the data output equal the real transaction's.
3. **Given** a mint request below the minimum, above the maximum, with an unknown tier, with collateral below the requirement at the price and factor given, or whose DigiDollar output would be under the minimum, **When** the builder is asked to build it, **Then** it refuses with a reason and builds nothing.
4. **Given** a redeem for a position whose unlock height has not been reached, for less than the required burn, or whose DigiDollar inputs do not cover the burn, **When** the builder is asked to build it, **Then** it refuses with a reason.
5. **Given** the network is under the emergency rule and the node reports a required burn, **When** a redeem is built, **Then** it burns exactly that amount, returns any DigiDollar change with the matching data output, and refuses if the burn is above 125% of the principal.
6. **Given** the fee rules, **When** a mint or redeem is built, **Then** the fee is at least 0.35 DGB/kB on Core's size estimate and at least 0.1 DGB, and is paid from funding coins, never from the collateral.
7. **Given** a redeem names a destination for the collateral, **When** the wallet cannot also supply its own change address, **Then** the builder refuses, so leftover DGB never goes to an address the wallet does not own.
8. **Given** a mint and a redeem built and signed with test keys on testnet26, **When** they are checked with the node's mempool acceptance test, **Then** both are accepted (FR-013).

---

### User Story 3 - Read a position back from the chain (Priority: P1)

Given a raw transaction, a maintainer can find out whether it is a mint, a redeem, or neither; for a mint, read the position it created (collateral outpoint and amount, DigiDollar minted, tier, unlock height, owner key); for a redeem, which position it closed and the DigiDollar burned and returned.

**Why this priority**: Redeem needs to know what was locked and when it unlocks, and the reader is the check that the builder's output is understood the same way the chain's is.

**Independent Test**: Run the reader over every golden vector and over ordinary transfers and plain DGB transactions.

**Acceptance Scenarios**:

1. **Given** a real mint, **When** the reader reads it, **Then** it returns the collateral amount and outpoint, DigiDollar in cents, tier, unlock height and owner key, and confirms the collateral script equals the one rebuilt from those facts.
2. **Given** a real redeem, full or with change, **When** the reader reads it, **Then** it returns the position it closed, the DigiDollar burned and any DigiDollar change.
3. **Given** a transfer or a plain DGB transaction, **When** the reader reads it, **Then** it reports "not a mint or redeem".
4. **Given** truncated, malformed or contradictory data (a tier that does not match the unlock height, a collateral script that does not match the payload, two data outputs), **When** the reader reads it, **Then** it reports "invalid" with the reason and never returns a position.
5. **Given** the same transaction built by the builder and read by the reader, **When** the facts are compared, **Then** they equal the inputs.

---

### User Story 4 - Find a wallet's positions through the node API (Priority: P1)

A later wallet flow can ask the node API, with only owner keys in the request body, for every position those keys own: open, unlockable, redeemed, and mints that are still unconfirmed or can no longer confirm. It can also ask for what a redeem of one position needs right now: whether it can be redeemed, the required burn (normal or emergency), and the blocks left until unlock.

**Why this priority**: Without it the wallet cannot list a user's vaults, restore them from a recovery phrase, or redeem under the emergency rule correctly after Thaw Day.

**Independent Test**: Index a range of mainnet blocks that contains known mints and redeems, then query by each mint's owner key and compare with the reader's facts and with the node's own view of the chain.

**Acceptance Scenarios**:

1. **Given** the index has seen a mint, **When** the wallet asks with its owner key, **Then** the position is returned with collateral outpoint and amount, DigiDollar minted, tier, unlock height, mint height and state, and nothing about any key not asked for.
2. **Given** the position's collateral has been spent by a redeem, **When** the wallet asks, **Then** the position shows as redeemed with the redeem txid and height.
3. **Given** a mint is in the mempool, or its confirmation window has passed without it being mined, **When** the wallet asks, **Then** the position shows as pending or expired, never as open.
4. **Given** a reorg removes a mint or a redeem, **When** the index rolls back, **Then** the position's state follows the chain the node sees.
5. **Given** a position, **When** the wallet asks what a redeem needs, **Then** the answer gives can-redeem, blocks to unlock, the required burn and whether the emergency rule applies, using the node's current health, and the same height it was computed at.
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
- Funding coins are too fragmented for one transaction. Core's own wallet merges coins first (`consolidation_pending`); the builder refuses with a reason and does not partly build. Whether the wallet offers a merge is spec 016's choice.
- The documentation, source and chain disagree on a field, an order or a limit. The chain wins; the conflict is recorded.
- A tier has never appeared on chain (for example the longest locks). It is marked unconfirmed and the builder follows the source rule.
- Tier 0 (1 hour, 1000%) is described as "testing/onboarding". The research records whether mainnet accepts it; spec 017 decides whether users see it.
- Thaw Day passes during the work. Vectors from before and after are both kept; the ERR burn always comes from the node.
- A redeem's DigiDollar inputs come from several outputs. The burn is their total minus any DigiDollar change.
- Old mints place change before the collateral. The reader finds the collateral by script, not by position.
- Different networks use different activation heights and minimum outputs. Builders, reader and node API reads take the network as an input and never mix them.
- Fixture transactions are public chain data. No private key or seed appears in a fixture; test keys are generated by the tests.

## Requirements *(mandatory)*

### Functional Requirements

**Research and record**

- **FR-001**: The project MUST have a written record of the mint: outputs and order, script form of each output, both collateral leaves and the unspendable internal key, the zero-value DigiDollar output and its tweak, the data payload with each field and encoding, the version marker, the unlock-height rule and confirmation window.
- **FR-002**: The record MUST cover redeem: what makes it valid (unlock height reached, burn equal to the principal or the emergency burn), the inputs and their witness for the script path used, the outputs, when the data output is present, where collateral and change go, and how the fee is paid.
- **FR-003**: The record MUST list the ten tiers with lock length and ratio, the health factor bands, the collateral formula and rounding, Core's 1% wallet margin, the mint limits, the minimum DigiDollar output per network, the fee rate and floor, the emergency burn rule and its limit, and what Thaw Day changes.
- **FR-004**: Every rule MUST be marked "confirmed on chain" (with the transaction it was seen in) or "documentation/source only". Conflicts MUST be listed with both sides and the chosen rule.
- **FR-005**: The record MUST name the DigiByte Core release the formats were checked against (v9.26.7 at the time of writing) and the documents and source files read. The post-quantum mint plan MUST be listed as "planned, not built" and MUST NOT be implemented.
- **FR-006**: The project MUST hold at least six real golden vectors: at least two mainnet mints of different tiers, one mainnet full redeem (no data output), and, where they exist, a redeem with DigiDollar change and an emergency-rule redeem. Testnet26 vectors MAY stand in for rules mainnet has not shown. Each vector MUST record its source (network, block, txid).

**Transaction builders and reader (cryptography layer)**

- **FR-007**: The cryptography layer MUST provide a mint builder that returns an unsigned mint in the recorded format from: DigiDollar amount, tier, build height, owner key, collateral amount, funding coins, change address and network. It MUST compute the unlock height by the recorded rule.
- **FR-007a**: The builders MUST support recovery-phrase (single-key) wallets only. A request naming a multisig owner or funding input MUST be refused.
- **FR-008**: The cryptography layer MUST provide a redeem builder that returns an unsigned redeem from: position, required burn, DigiDollar inputs, fee coins, collateral destination, change address and network, using the normal path, or the emergency path when told the emergency rule applies.
- **FR-009**: Both builders MUST refuse, with a stated reason and no output, any request that breaks a recorded rule: amount outside the limits, unknown tier, collateral below the requirement at the price and factor given, DigiDollar output below the minimum, unlock height not reached, burn other than the required one, emergency burn above 125% of principal, DigiDollar inputs that do not cover the burn, funding that cannot cover amount and fee, or no wallet-owned change address.
- **FR-010**: The cryptography layer MUST provide signing for both: the mint's ordinary inputs, and the redeem's collateral script-path input (owner key signature with the leaf and control block for the path used) plus its DigiDollar and fee inputs.
- **FR-011**: The cryptography layer MUST provide a reader that classifies a raw transaction as mint, redeem or neither, returns position facts for a mint and closing facts for a redeem, rebuilds the collateral script from the mint's facts and checks it matches, and reports malformed or contradictory data as invalid with a reason.
- **FR-012**: Builders, signers and reader MUST be pure: no network access, no clock reads, no randomness except through caller-supplied keys and the signature scheme's nonce rules.
- **FR-013**: Each builder MUST be tested against every relevant golden vector for equal outputs, order, scripts, amounts and data payload. Because the collateral script uses DigiDollar opcodes that no library outside DigiByte Core executes, at least one mint and one redeem built and signed with test keys MUST also be accepted by a DigiByte Core node on testnet26 (mempool acceptance test, and mined where test funds allow).
- **FR-014**: Builders and reader MUST work for mainnet and testnet26, take the network as an input, and refuse a request whose addresses belong to the other network.
- **FR-015**: Following the project's rules for the cryptography layer, the tests MUST include each refusal in FR-009 and the reader's malformed-input paths (truncated, wrong marker, wrong tier, script that does not match the payload, trailing bytes).

**Node API reads (public, no node wallet)**

- **FR-016**: The node API's DigiDollar index MUST record, for every mint it indexes, the position facts from FR-011, and for every redeem the position it closed, with reorg rollback as the index already does for DigiDollar outputs. Adding this MUST rebuild the index once (the index version mechanism from PR #159).
- **FR-017**: The node API MUST offer a read of positions by owner key: owner keys only in the request body (never in the URL), a bounded number of keys and results per request, the same error shape and wallet-data rules as `/addresses/utxos`, and states open, unlockable, pending, expired, redeemed. Pending and expired come from the mempool overlay and the confirmation window.
- **FR-018**: The node API MUST offer a read of what a redeem of one position needs now: can-redeem, blocks to unlock, the required burn and whether the emergency rule applies, and the height the answer was computed at. The burn MUST come from the node's own figures (`getprotectionstatus` `err.required_burn_per_10000`, or a node call that computes it for a given principal), never from a formula in the node API that could drift from Core.
- **FR-019**: Both reads MUST say when the node is not synced or the index is behind the tip, rather than return an incomplete list as complete.
- **FR-020**: The node API's existing `GET /api/digidollar/collateral/estimate` MUST be documented as the quote source, and MUST pass through Core's restriction, reason, minimum collateral, wallet collateral (with margin), price, health, factor and effective ratio unchanged.

**Collateral quote check (cryptography layer)**

- **FR-021**: The cryptography layer MUST provide a pure collateral calculator using Core's formula and rounding, and a check that an estimate is internally consistent: the minimum equals the formula for its price, tier and factor; the factor matches its health band; the wallet collateral equals the minimum plus 1%. It MUST be tested against `estimatecollateral` for all 10 tiers and the 4 factors at a set mock price.
- **FR-022**: No quote MUST be given when the estimate reports a restriction, fails the check in FR-021, or is unavailable. The wallet MUST NOT fall back to an assumed factor or to digibyte.io.

**Operator routes (node wallet)**

- **FR-023**: The node API's operator routes MUST keep working for operator use, with these corrections: `/mint` MUST return Core's `consolidation_pending` result as a distinct, non-success outcome; position states `expired_mint`, `abandoned_mint` and `conflicted_mint` MUST be passed through and documented; `/redeem` MUST document that the amount is the vault's full principal in cents. They MUST stay unreachable from a browser and MUST NOT be called by any wallet flow.

**Boundaries**

- **FR-024**: This spec MUST NOT add any screen, button, route, menu entry or text a wallet user can reach, MUST NOT call the builders or the new node API reads from any wallet flow, and MUST NOT change spec 001 FR-028. The mint teaser stays as it is.
- **FR-025**: This spec MUST NOT send any transaction to mainnet. Live checks use testnet26 and test funds only.
- **FR-026**: No private key, seed or password may be stored in a fixture, document or log. Test keys are generated by the tests.
- **FR-027**: This spec MUST NOT change spec 014's oracle display or the digibyte.io feed. Moving that display to the node's price is a separate follow-up.
- **FR-028**: The new node API reads MAY be deployed to the home node in this spec. They MUST NOT be announced in the wallet's settings, integrator documentation or any public page until spec 016 uses them.

### Key Entities *(include if feature involves data)*

- **Golden vector**: A real chain transaction as raw bytes, its network, block and txid, and the facts it must decode to.
- **Format record**: The written description of mint and redeem, tiers, limits, fees and the emergency and Thaw Day rules, with each rule's evidence level.
- **Lock tier**: One of ten levels with a lock length and a collateral ratio.
- **Mint request / Redeem request**: The inputs a builder takes (FR-007, FR-008).
- **Position (vault)**: Collateral outpoint and amount, DigiDollar minted, tier, unlock height, owner key, mint height, network, and a state: pending, open, unlockable, expired, redeemed (with the redeem txid).
- **Redeem requirement**: For one position at one height: can-redeem, blocks to unlock, required burn, emergency flag.
- **Collateral estimate**: The node's answer for an amount and tier: minimum and wallet collateral, price, health, factor, effective ratio, restriction and reason, and the height it applies to.
- **Collateral quote**: An estimate that passed the wallet's check (FR-021), or "no quote" with the reason.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Every rule in the format record is marked confirmed or documentation/source only, and at least 90% of the rules the builders depend on are confirmed against real chain transactions; the rest are listed by name.
- **SC-002**: The builders reproduce 100% of the golden vectors (outputs, order, scripts, amounts and data payload), and the reader decodes 100% of them to their recorded facts.
- **SC-003**: Every refusal in FR-009 and every malformed case in FR-015 has a test, and none returns a position or a transaction.
- **SC-004**: At least one mint and one redeem built and signed with test keys are accepted by a DigiByte Core node on testnet26, with the txids or acceptance results recorded.
- **SC-005**: Over a mainnet block range containing every golden vector, the node API's positions-by-owner read returns exactly the positions the reader finds for each owner key, with the right state, and follows a simulated reorg.
- **SC-006**: The wallet's collateral check agrees with `estimatecollateral` to the satoshi for all 10 tiers × 4 health factors, and every altered, restricted or unavailable estimate in the tests gives "no quote".
- **SC-007**: No wallet screen, route or flow changes: a review finds no user-reachable difference, and the existing wallet, cryptography and node API test suites still pass.

## Assumptions

- The project's own DigiByte Core node (v9.26.7 or later) and node API stay available and synced, as described in `docs/HOME_NODE.md`. If it is down, minting and redeeming are unavailable in later specs; there is no third-party fallback.
- A testnet26 DigiByte Core node and test funds are available for FR-013 (spec 001 FR-029). If none is running, standing one up is part of the plan.
- Real mainnet mints exist (one is already a test vector). If no mainnet full redeem, redeem with change or emergency redeem exists yet, testnet26 vectors stand in and the rule is marked accordingly.
- The wallet's existing DigiDollar keys (Taproot, from the recovery phrase) can serve as owner keys, so positions are recoverable from the recovery phrase by asking the node API for the owner keys the wallet derives. The research confirms which key path the owner key uses.
- The cryptography layer's current dependencies suffice for Taproot script trees and script-path signing; any new dependency is proposed in the plan and flagged as security-relevant under the project's rules.
- Sending owner keys to the project's own node API is the same exposure as the existing address-scoped DigiDollar reads, under the same rules (keys in the body, no logging of request bodies).
- Follow-ups outside this spec: spec 016 (wallet service: quotes, coin selection and merges, expired-mint coin release, position tracking), spec 017 (screens behind a switch), multisig mint and redeem, and moving spec 014's oracle display from digibyte.io to the node's price.
