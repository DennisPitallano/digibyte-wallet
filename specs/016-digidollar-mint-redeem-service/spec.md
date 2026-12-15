# Feature Specification: DigiDollar mint and redeem: wallet service and screens

**Feature Branch**: `feature/016-digidollar-mint-redeem-service`

**Created**: 2026-12-07

**Status**: Draft

**Input**: User description: "DigiDollar mint and redeem wallet service (spec 016 in the DigiDollar series, following spec 015). The wallet service layer for minting and redeeming DigiDollar from a recovery-phrase wallet: collateral quotes from GET /api/digidollar/collateral/estimate checked with CollateralCalculator.CheckQuote and usable for 4 blocks; coin selection and handling of fragmented coins (consolidation_pending); a fresh owner key per mint counted toward the wallet's unused-address limit (FR-010a from 015); tracking vaults with POST /api/digidollar/vaults/by-owner; releasing coins of mints that expired unmined; redeeming with GET .../redeem-needs using the builder and the node's err_ratio_bps, never Core's wallet; fees fixed by Core policy (mint 0.1 DGB floor at 500,000 sat/kB, redeem 35,000,000 sat/kB) presented as fixed; behaviour when the home node or index is unavailable (503 indexer_behind / node_not_synced), with no third-party fallback. Service only, no screens (spec 017 adds screens behind a feature switch)." Revision input (2026-12-07): "Revamp and enhance the UI/UX for DigiDollar: a smooth user journey, a slick, modern UI that is easy to follow, easy navigation, animations, loaders and realistic vaults." Then: "Can we include it in spec 16?" The maintainer chose to merge the screens (planned as spec 017) into this spec, behind a feature switch.

**Numbering note**: This spec is "016" in the DigiDollar series that spec 015 names (015 foundations, 016 wallet service and, since the revision, its screens). The folder number 016 is already used by `016-multisig-management-revamp`; the repository has duplicate prefixes before (009, 032), and spec 015 refers to this work as spec 016 throughout, so the series number is kept.

## Background

Spec 015 (merged 2026-12-07 as PR #165, deployed to the mainnet home node) delivered the pieces a mint or redeem needs, but nothing that puts them together for a wallet:

- **Pure builders and a signer** for DigiByte Core v9.26.7's exact mint and redeem formats, proven byte-exact against 12 mainnet golden vectors and accepted by a regtest node (`docs/research/digidollar-mint-redeem-format.md`).
- **A collateral check** (`CollateralCalculator.CheckQuote`) that turns the node's `estimatecollateral` answer into a quote usable for 4 blocks, or "no quote" with a reason; and an **emergency-burn check** (`EmergencyBurnCalculator`).
- **Two public node API reads**: vaults by owner key (`POST /api/digidollar/vaults/by-owner`) and what a redeem of one vault needs now (`GET /api/digidollar/vaults/{mintTxid}/{collateralVout}/redeem-needs`).

What is still missing is the wallet's own logic: which coins fund a mint, which key owns it, how the attempt is remembered until it is mined or can no longer be, how the wallet finds and follows its vaults (including after a restore), how a redeem is put together from the wallet's DigiDollar and DGB, and what the wallet says when its node cannot answer. That is this spec.

This spec adds the **wallet service** and the **screens** on top of it. The screens were first planned as spec 017; they were merged in on 2026-12-07 together with a redesign of the whole DigiDollar area (hub, mint, vaults, redeem), drawn as a playable prototype in the design canvas "DigiDollar UI/UX revamp" (https://claude.ai/artifact/MjkgpLuqi4u15JdxfXoUuX). Minting and redeeming sit behind a **feature switch that ships off**: with it off, users get the redesigned DigiDollar hub (Story 7) but no mint or redeem, and spec 001 FR-028 (no mint or redeem in the wallet) stays in force; with it on, FR-028 is lifted for that wallet.

The hub (Story 7) does not depend on the service and ships to every user first, replacing today's DigiDollar page. The service stories (1 to 6) can be built and tested with no screen, and the mint, vault and redeem screens (Stories 8 to 10) build on them behind the switch.

Terms follow spec 015: a **vault** is one locked collateral output and the DigiDollar minted against it (Core and the operator routes say "position"); the **owner key** is the x-only key in the mint's data output; a **quote** is a node estimate that passed the wallet's check. A **mint attempt** is a mint the wallet signed and broadcast that is not yet known to be mined or expired. The **confirmation window** is the 100 blocks after a mint is built during which it can still be mined (unlock height minus the tier's lock length).

## Clarifications

### Session 2026-12-07 (from the session that started this spec)

- Quotes come from the node API's `GET /api/digidollar/collateral/estimate`, are checked with `CollateralCalculator.CheckQuote`, and are usable for 4 blocks (spec 015 FR-022b).
- Handing out owner keys and counting them toward the unused-address limit moved here from spec 015 (FR-010a).
- Redeems are built by the wallet's own builder using the node's `err_ratio_bps` from `redeem-needs`. Core's wallet is never used: on regtest it cannot make an emergency redeem (format record, "Regtest evidence").
- Fees are fixed by Core's wallet policy and are presented as fixed, never as a choice.
- When the home node or its index is unavailable there is no third-party fallback.

### Session 2026-12-07 (/speckit-clarify)

- Q: When the wallet's DGB is spread over too many small coins to fund one mint, should the mint service merge them itself or only report that a merge is needed? → A: Only report "merge needed", with the number of coins and the DGB they hold. The user merges with the existing Consolidate tool and then gets a new quote; the mint service never sends anything but a mint or a redeem.
- Q: Should a redeem's returned collateral always go to the wallet, or may the user send it to an outside DGB address? → A: Always to a fresh address of the wallet. The user can send it on afterwards with the normal send flow.
- Q: If 20 unused DGB receive addresses are already out, which address does a redeem return the collateral to? → A: A fresh address on the wallet's internal (change) chain. It is the user's own and found by every restore, but never counts toward the receive-address limit, so a redeem is never blocked by it.
- Q: When 20 DigiDollar addresses in a row are already out unused (receive requests, DigiPay payments, failed mints), what happens when the user tries to mint? → A: The mint is refused with a clear reason until the gap closes (for example when one of those addresses is paid), so every vault stays within a normal restore's reach.

### Session 2026-12-07 (screens merged)

- Q: Should the DigiDollar redesign (the design canvas) go into this spec, stay a reference for spec 017, or be a second phase of this spec? → A: Merge the screens into this spec, behind a feature switch that ships off. Spec 017 is no longer needed.

### Session 2026-12-07 (/speckit-clarify, screens)

- Q: Who can turn on DigiDollar minting and redeeming? → A: Both levels: a release setting turns it on for everyone; while it is off, a hidden labs toggle lets testers turn it on for their own wallet.
- Q: Should mainnet users see the 1-hour lock (tier 0, 1000% collateral)? → A: Not in the picker. The picker shows tiers 1 to 9; tier 0 is offered only from a "Try a 1-hour trial vault" link that states its collateral and fee first.
- Q: Should the redesigned hub ship to every user right away, or wait behind the minting switch? → A: Ship it to everyone as soon as it is ready; only Mint, Vaults and Redeem wait for the switch, and the old DigiDollar page is removed.

## User Scenarios & Testing *(mandatory)*

Stories 1 to 6 are the service. Each is told from the point of view of the wallet user it acts for, and each can be tested through the service alone, with no screen. Stories 7 to 10 are the screens that put the service in front of the user, as drawn in the design canvas.

### User Story 1 - Get a mint quote the wallet can stand behind (Priority: P1)

For a DigiDollar amount and lock tier, the wallet asks its node how much DGB the mint must lock, checks the answer, and reports back: the DGB to lock, the fixed network fee, the total DGB the mint takes from the wallet, the unlock height and its approximate date, the price and health the quote was made at, and until which block the quote can be used. If minting is restricted, the quote fails the check, or the node cannot answer, it says so with the reason and gives no figures.

**Why this priority**: Every mint starts here. A quote that is wrong either gets the mint rejected or locks DGB for up to ten years that did not need locking.

**Independent Test**: Against a stub node API returning recorded estimates (good, restricted, altered, missing a field, 503), ask for quotes for every tier and check what the service returns. On regtest with Core's mock oracle, check the service's quote equals `estimatecollateral` to the satoshi.

**Acceptance Scenarios**:

1. **Given** the node answers with a consistent estimate, **When** the service asks for a quote for an amount and tier, **Then** it returns the collateral to lock (the node's wallet collateral, with Core's 1% margin), the fee, the total, the unlock height, the price and health, and the last block the quote may be used at (quote height + 4).
2. **Given** the estimate reports a restriction, **When** a quote is asked, **Then** no quote is given and the node's reason is returned unchanged.
3. **Given** the estimate fails the wallet's check (minimum, factor band or margin mismatch, missing field), **When** a quote is asked, **Then** no quote is given and the reason names the failed check.
4. **Given** the node API answers `503 indexer_behind`, `503 node_not_synced`, `503 digidollar_disabled`, or cannot be reached, **When** a quote is asked, **Then** the answer is "unavailable" with that cause, never a guessed figure, a cached quote, or a third-party price.
5. **Given** an amount outside $100–$100,000 or an unknown tier, **When** a quote is asked, **Then** the service refuses before asking the node.
6. **Given** the wallet's spendable DGB cannot cover the collateral plus the fee, **When** a quote is asked, **Then** the quote is returned with a clear "not enough DGB" flag and the shortfall, so the caller can say so before the user confirms.

---

### User Story 2 - Mint DigiDollar from the wallet (Priority: P1)

With a quote that is still usable, the user confirms a mint. The wallet picks the DGB coins to fund it, takes a fresh owner key, builds the mint with spec 015's builder, signs it on the device, broadcasts it, and records the attempt with the coins it spent reserved. The user's minted DigiDollar arrives at the owner key's DigiDollar address once the mint is mined.

**Why this priority**: This is the feature. Without it, nothing else in the series has a purpose.

**Independent Test**: On regtest (the project's `docker-compose.yml` node with Core's mock oracle), drive the service end to end with a test wallet: quote, mint, mine, and check the vault, the DigiDollar balance and the DGB balance. Against a stub node API, check every refusal path builds and broadcasts nothing.

**Acceptance Scenarios**:

1. **Given** a usable quote and enough spendable DGB, **When** the user confirms the mint, **Then** the service selects coins, assigns a fresh owner key, builds and signs on the device, broadcasts, records the mint attempt, and reserves the spent coins so no other send uses them.
2. **Given** the quote is more than 4 blocks old at the current tip, **When** the user confirms, **Then** the service refuses with "quote expired" and builds nothing; the caller asks for a new quote.
3. **Given** the node rejects the broadcast (for example `insufficient-collateral` after a health band change), **When** the mint is sent, **Then** nothing is recorded as a mint attempt, no coins stay reserved, the owner key is still counted as handed out (it was shown in a signed transaction), and the node's reason is returned.
4. **Given** the user's DGB is spread over too many small coins for one mint, **When** the user confirms, **Then** the service does not mint, sends nothing, and reports that a merge is needed with the number of coins and the DGB they hold, so the caller can point the user to the existing Consolidate tool (FR-010).
5. **Given** the wallet is a multisig wallet, a watch-only wallet, or is locked, **When** a quote or mint is asked, **Then** the service refuses: minting needs an unlocked recovery-phrase wallet.
6. **Given** the fee, **When** a mint is built, **Then** it is what Core's Qt wallet charges (in practice the 0.1 DGB floor), the service reports it as fixed, and there is no way to ask for a different fee.

---

### User Story 3 - See my vaults, including after a restore (Priority: P1)

The wallet keeps a list of its vaults: pending (broadcast, not mined), open (locked), unlockable (lock over, can be redeemed), redeemed, and expired (never mined). Each shows the DGB locked, the DigiDollar minted, the tier, the unlock height with blocks left, and its transactions. A wallet restored from its recovery phrase, on this or another device, finds every mined vault it owns, including vaults DigiByte Core minted from the same phrase.

**Why this priority**: A user who locked DGB for years must always be able to see that it is there and when it frees up. Losing sight of a vault after a restore would look like lost funds.

**Independent Test**: Against a stub node API, check the service merges node answers with its own mint attempts into the right states. On regtest, restore a test wallet that minted on both the wallet's and Core's coin type and check every vault is found.

**Acceptance Scenarios**:

1. **Given** the wallet has handed out owner keys, **When** vaults are refreshed, **Then** the service asks the node API for every owner key the wallet has handed out (in requests of at most 200 keys), and returns each vault with its state and figures.
2. **Given** a restore from a recovery phrase, **When** the wallet scans, **Then** it asks for vaults owned by the external DigiDollar keys on both coin types the wallet already scans for DigiDollar (20, and Core's 0 on mainnet), as far as the last used key plus the wallet's unused-address limit, and records every vault found.
3. **Given** a vault becomes unlockable, **When** vaults are refreshed, **Then** its state changes to unlockable and blocks left is 0.
4. **Given** the node API answers `503` for a vault read, **When** vaults are refreshed, **Then** the service keeps the last list it had, marks it as stale with the time it was last confirmed and the cause, and never shows a partial answer as complete.
5. **Given** the node reports a vault as redeemed, **When** vaults are refreshed, **Then** it shows the redeem txid and height and is no longer offered for redeem.
6. **Given** a vault list is shown, **When** DGB or DigiDollar balances are refreshed, **Then** DGB locked in vaults is never counted as spendable DGB.

---

### User Story 4 - Mints that never confirm give my coins back (Priority: P2)

If a mint is not mined within its confirmation window, it can never be mined. The wallet notices, marks the attempt as expired, releases the coins it reserved so they can be spent again, and keeps a record that the attempt happened.

**Why this priority**: Without this, a mint that missed its window would freeze the user's DGB in the wallet's view indefinitely. It happens rarely (a fee or relay problem, or a node restart losing the mempool), so it follows the main flow.

**Independent Test**: On regtest, broadcast a mint to a node that does not mine it (or drop it from the mempool), mine past the window, and check the service releases the coins exactly once the window has passed. Against a stub, check a mint mined in the last block of its window is never released.

**Acceptance Scenarios**:

1. **Given** a mint attempt whose last minable height has passed and that the node does not report as mined, **When** the service checks its attempts, **Then** it marks the attempt expired and releases its reserved coins.
2. **Given** a mint attempt still inside its window that has left the node's mempool, **When** the service checks, **Then** it rebroadcasts once and keeps the coins reserved until the window passes.
3. **Given** the node API is unavailable, **When** the window passes, **Then** the coins stay reserved until the service can confirm against the node that the mint is not mined; it never releases on time alone without a successful read.
4. **Given** one of an expired attempt's coins has since been spent by another transaction (the mint was double-spent), **When** the service checks, **Then** it marks the attempt expired and does not try to reserve or rebroadcast it again.
5. **Given** an attempt expired, **When** the user mints again, **Then** a new owner key is used; the expired attempt's key is never reused.

---

### User Story 5 - Redeem a vault (Priority: P1)

When a vault is unlockable, the user redeems it: the wallet asks its node what the redeem needs now (the burn, normal or emergency), checks the burn, picks the DigiDollar to burn and the DGB to pay the fee, builds the redeem with spec 015's builder, signs it on the device (including the owner key's script-path signature), and broadcasts it. The full collateral returns to a fresh DGB address on the wallet's internal (change) chain (never an outside address); any DigiDollar left over returns to the owner's DigiDollar address.

**Why this priority**: Minting without redeeming would lock users' DGB with no way out through the wallet.

**Independent Test**: On regtest with the mock oracle, mint and redeem a tier-0 vault through the service at health above 100% and at health below 100% (emergency burn), and check the redeem confirms and the collateral returns. Against a stub, check every refusal and the "requirement changed" path.

**Acceptance Scenarios**:

1. **Given** an unlockable vault and enough DigiDollar and DGB, **When** the user asks to redeem, **Then** the service gets `redeem-needs`, checks the required burn against Core's formula for the node's health and `err_ratio_bps`, and reports the burn, whether the emergency rule applies, the fixed fee, the collateral that returns and any DigiDollar change, before anything is signed.
2. **Given** the user confirms, **When** the redeem is sent, **Then** it is built by the wallet's builder (Normal leaf, lock time = unlock height), signed on the device, broadcast, recorded as a pending redeem, and its DigiDollar and DGB inputs are reserved.
3. **Given** the node's required burn disagrees with Core's formula, **When** a redeem is prepared, **Then** the service refuses and builds nothing.
4. **Given** the wallet holds less DigiDollar than the required burn, **When** a redeem is prepared, **Then** the service refuses with the shortfall in cents.
5. **Given** the wallet has no spendable DGB for the fee, **When** a redeem is prepared, **Then** the service refuses and says the fee must come from DGB outside the vault (the collateral cannot pay it).
6. **Given** health falls between preparing and mining and the node rejects the redeem (`redemption-err-active` or `bad-collateral-release-partial-burn`), **When** the rejection comes back, **Then** the reserved coins are released, the service fetches `redeem-needs` again, and returns "requirement changed" with the new burn; it never rebuilds and broadcasts a larger burn without a new confirmation.
7. **Given** a vault that is not yet unlocked, already redeemed, has a redeem pending, or for which the node cannot give the emergency ratio (`err_unavailable`), **When** a redeem is asked, **Then** the service refuses with that reason.
8. **Given** the redeem is mined, **When** vaults are refreshed, **Then** the vault shows as redeemed and the returned collateral appears in the wallet's DGB balance.

---

### User Story 6 - Clear answers when my node can't help (Priority: P2)

Minting and redeeming depend on the project's own node. When it is down, still syncing, or its index is behind, the wallet says so in a way the screens show plainly (Story 7), while sending, receiving and balances keep working.

**Why this priority**: The project's constitution (Principle V) requires every new backend dependency to define its degraded mode and never block DGB core flows.

**Independent Test**: Against a stub node API returning each failure, check every service call returns the matching "unavailable" cause and that DGB and DigiDollar send, receive and balance calls are unaffected.

**Acceptance Scenarios**:

1. **Given** the node API returns `503 indexer_behind` with a lag, **When** any mint, redeem or vault call is made, **Then** the answer is "unavailable: index catching up" with the lag in blocks.
2. **Given** `503 node_not_synced`, **When** a call is made, **Then** the answer is "unavailable: node syncing".
3. **Given** the node API cannot be reached or times out, **When** a call is made, **Then** the answer is "unavailable: node unreachable", and the service does not try any third-party source.
4. **Given** any of the above, **When** the user sends or receives DGB or DigiDollar, **Then** those flows behave exactly as they do today.

---

### User Story 7 - A DigiDollar home that is easy to find your way around (Priority: P1)

The user opens DigiDollar and lands on one hub with three tabs: **Overview**, **Vaults** and **Activity**. Overview shows the spendable DigiDollar balance on a hero card (with the total in vaults and the network's health beside it), four actions in one row (Receive, Send, Scan, Mint), a row of vault cards, and recent activity. Vaults lists every vault with totals. Activity is the full history with CSV export. A chip in the header always shows whether the wallet's node is online, syncing or offline. Every screen below the hub has one back button and a title that says where the user is.

**Why this priority**: It is what every DigiDollar user sees first, minting or not. It replaces today's single long page and makes room for vaults without crowding sending and receiving.

**Independent Test**: With the feature switch off and on, open DigiDollar on a phone-sized and a desktop-sized screen in both themes and both languages, and check the tabs, actions, vault row, activity, node chip and back buttons against the design canvas, using sample wallets (no DigiDollar, DigiDollar only, DigiDollar and vaults).

**Acceptance Scenarios**:

1. **Given** the switch is off and the wallet has no vaults, **When** the user opens DigiDollar, **Then** they see the hub with Overview and Activity, Receive, Send and Scan, the mint teaser as today, and no Vaults tab or Mint action.
2. **Given** the switch is on, **When** the user opens DigiDollar, **Then** the Vaults tab and the Mint action appear, and Overview shows a row of vault cards (or an invitation to open a first vault when there are none).
3. **Given** the node is syncing or offline, **When** the user opens DigiDollar, **Then** the header chip says so, a banner explains what still works (send, receive, balances) and what waits (mint, redeem), and the Mint action is disabled with the reason on tap or focus.
4. **Given** the balance or history is loading, **When** the hub opens, **Then** shaped placeholders that shimmer stand in for the hero card and rows, and the layout does not jump when the data arrives.
5. **Given** any screen below the hub, **When** the user presses back (or the browser's back), **Then** they return to the screen they came from, keeping the tab they left.
6. **Given** today's DigiDollar features (receive, send, scan, CSV export, oracle status, health banner, explorer links, the network badge off mainnet), **When** the hub replaces today's page, **Then** each is still reachable within two taps.

---

### User Story 8 - Mint in three clear steps (Priority: P1)

The user taps Mint and is walked through three steps with a progress bar: **Amount** (a large amount field, quick picks of $100, $500, $1,000 and $2,500, and the DGB available), **Lock** (lock periods of 30 days to 10 years as tiles showing length and collateral ratio, plus a separate link to a 1-hour trial vault, a live figure of the DGB to lock, and a plain "no liquidations" note), and **Review** (what they receive, the DGB locked, the unlock date, the network fee marked **Fixed**, the total from the wallet, and a ring that counts down the quote's 4 blocks). They confirm with the wallet's slide-to-confirm control. A safe door closes and its wheel turns while a checklist ticks through Signed, Sent, Waiting for a block and Vault sealed; then a success screen shows the amount minted and offers an unlock-day reminder.

**Why this priority**: It is the feature users asked for. Locking DGB for up to ten years needs the clearest flow in the wallet.

**Independent Test**: On regtest, with the switch on, mint through the screens at several tiers; check every step, figure and state against the service (Stories 1 and 2) and the design canvas, including an expired quote, each refusal, and each node failure.

**Acceptance Scenarios**:

1. **Given** the Amount step, **When** the user enters an amount outside $100 to $100,000, **Then** the reason shows under the field and the step's button stays disabled. **When** the amount is in range but their DGB cannot cover it, **Then** the shortfall is said and they can still open the Lock step to preview each lock period and the DGB it needs; the Lock step's button stays disabled until a lock is covered. (A trial has no Lock step, so its button stays disabled.)
2. **Given** the Lock step, **When** the user picks a lock period, **Then** the DGB to lock, the ratio and the unlock date update at once, and the picked tile is clearly marked for sight and for screen readers.
3. **Given** the Review step, **When** the quote's ring runs out (4 blocks), **Then** the confirm control is replaced by "Get a fresh price", which fetches a new quote without leaving the step.
4. **Given** the Review step, **When** the fee is shown, **Then** it is marked Fixed with a one-line reason, and nothing on any step lets the user change it.
5. **Given** the user slides to confirm, **When** the mint is signed and broadcast, **Then** the sealing screen shows each step as it happens and the success screen follows once the node accepts it; if the node rejects it, the user sees the reason in plain words and a way back to Review with a fresh price.
6. **Given** the service reports "merge needed", **When** the user confirms, **Then** the screen explains that their DGB is in too many small pieces and offers a button to the Consolidate tool.
7. **Given** the success screen, **When** the user leaves the unlock-day reminder on, **Then** the wallet reminds them when that vault becomes redeemable (FR-047).

---

### User Story 9 - Vaults that look and feel like vaults (Priority: P1)

Each vault is drawn as a steel safe door with bolts, a wheel and the DigiDollar mark, inside a ring that fills as the lock time passes. The door shows the vault's state at a glance: locked (blue ring), confirming (an amber dashed ring that turns), ready to redeem (a green glow and a small wiggle of the wheel), and opening (the wheel turns back and the door swings open on redeem). Opening a vault shows the door large, its figures (minted, DGB locked, lock period, unlock date), and a bar of the time locked with the block heights.

**Why this priority**: A user who locked DGB for years must see at a glance that it is there and when it frees up. A vault that looks like one makes "locked, not lost" obvious.

**Independent Test**: With sample vaults in every state, check the door, ring, labels and detail screen against the design canvas, with motion on and with reduced motion, in both themes.

**Acceptance Scenarios**:

1. **Given** a vault in each state (pending, open, unlockable, redeem pending, redeemed, expired), **When** it is shown, **Then** the door, ring colour, label and available action match its state, and the state is also given in text, never by colour alone.
2. **Given** an open vault, **When** its detail opens, **Then** it shows the unlock date, the days left, the percentage of the lock elapsed, and the current and unlock block heights.
3. **Given** the vault list is stale because the node is unavailable, **When** vaults are shown, **Then** each says when it was last confirmed, and no action that needs the node is offered.
4. **Given** the user has asked the system for reduced motion, **When** any vault animation would play, **Then** the door shows its end state at once with no movement.
5. **Given** an expired mint attempt, **When** the Vaults tab is shown, **Then** it appears in a "Didn't go through" group with its reason and the note that its DGB is free again, never as a vault.

---

### User Story 10 - Redeem without surprises (Priority: P1)

From a vault that is ready, the user taps Redeem and sees one review screen: the DGB they get back, the DigiDollar to return, their DigiDollar after, the fixed fee, and a plain note on whether the emergency rule applies (and if so, how much extra DigiDollar it takes and why). They slide to redeem; the door's wheel turns back and the door swings open while the wallet waits for a block; a done screen confirms the DGB is back in their balance.

**Why this priority**: Without a clear way out, nobody should be invited in.

**Independent Test**: On regtest, redeem through the screens at health above and below 100%; check the review against `redeem-needs` and the service, and the "requirement changed", shortfall and fee cases.

**Acceptance Scenarios**:

1. **Given** health of 100% or more, **When** the review shows, **Then** it says the user returns exactly what they minted.
2. **Given** health below 100%, **When** the review shows, **Then** it says the emergency rule applies, shows the extra DigiDollar in dollars and as a percentage, and explains it in one sentence before the user can confirm.
3. **Given** the wallet holds less DigiDollar than the burn, **When** the review shows, **Then** it shows the shortfall and does not offer the confirm control.
4. **Given** the service returns "requirement changed", **When** the user is on the review or the opening screen, **Then** they come back to the review with the new figures highlighted and must confirm again.
5. **Given** the redeem is mined, **When** the done screen shows, **Then** the vault moves to redeemed and the DGB appears in the wallet balance.

---

### Edge Cases

- **Quote ages out while the user reads it.** The service reports the last usable block with every quote; at confirm it checks the tip again and refuses a stale quote (US2-2).
- **Health band changes between quote and mining.** The 1% margin covers only small price moves. A band change gets the mint rejected at broadcast or not mined; if rejected, no coins stay reserved (US2-3); if accepted and then dropped, the attempt expires and its coins are released (US4).
- **The mint's DGB change.** Core refuses a Taproot change address for a mint, so the service always gives the builder a non-Taproot DGB change address of the wallet. Change under 1,000 sats goes to the fee, as Core does; the service reports the actual fee.
- **Fee above half the inputs.** For a mint this only happens when the DGB is in many tiny coins, so the service reports "merge needed" (FR-010), never an internal error.
- **Coins already reserved.** Coins reserved by a pending DGB send, DigiDollar send, mint attempt or redeem are never selected for another mint or redeem.
- **Unconfirmed coins.** Only confirmed DGB coins fund a mint or pay a redeem fee, so a mint never depends on a transaction that might not be mined inside the window.
- **Two devices, one recovery phrase.** Mint attempts are recorded on the device that made them. Another device sees the vault once the node sees the mint (pending from the node's mempool, then open). Each device chooses owner keys from the same sequence, so the service skips keys the node already reports a vault for and keys at or below the highest used index the wallet knows.
- **A vault with a redeem pending in the node's mempool that this device did not make.** It is shown as redeem pending and not offered for redeem.
- **Unlock height reached but not yet relayable.** A redeem relays once the tip reaches the unlock height (format record section 7); the service treats a vault as unlockable only from that height, matching `redeem-needs`.
- **DigiDollar spread over many outputs.** The redeem uses as many DigiDollar outputs as needed, largest first, and returns change to the owner's DigiDollar address if it is at least the 100-cent minimum; change below the minimum is avoided by choosing a different set of outputs, or burned if no other set works, and the service reports the extra burn before confirm.
- **Emergency burn up to 125% of principal.** A user who minted $1,000 may need up to $1,250 of DigiDollar to redeem during an emergency. The service reports this as a shortfall when the wallet holds less; buying DigiDollar is out of scope.
- **DigiPay merchants with many unpaid DigiDollar addresses.** A merchant is the most likely user to hit FR-012's gap rule, since unpaid payment addresses count; the refusal names DigiPay payment addresses as a cause.
- **Reorg removes a mined mint or redeem.** The vault's state follows the node API's answer on the next refresh; a mint attempt that falls back out of a block returns to pending and is again watched against its window.
- **Testnet26.** No public testnet26 node API serves the vault reads yet (spec 015 follow-up). On testnet26 the service answers "unavailable: no node for this network" until one is configured; it never borrows mainnet's.
- **Owner keys and privacy.** Owner keys go to the project's own node API in the request body only, as spec 015 requires; nothing else learns them.
- **Switch turned off with vaults open.** Turning the switch off hides Mint, but never hides vaults the wallet already has or the way to redeem them: a wallet with vaults always shows the Vaults tab and Redeem.
- **Small and large screens.** The hub and every mint and redeem step work from a 360-pixel-wide phone to the desktop layout, in both themes; long amounts and Spanish text wrap rather than clip.
- **A screen reader user.** Every step, tile, ring and door has a text equivalent (for example "Price valid for 42 more seconds", "Vault, $1,000, unlocks in 137 days"), and the countdown is announced at most every 15 seconds.
- **The user leaves mid-mint.** Leaving any mint step before confirming loses nothing; leaving after confirming keeps the mint attempt, and the hub shows it as confirming.

## Requirements *(mandatory)*

### Functional Requirements

**Scope and access**

- **FR-001**: The wallet MUST gain a mint and redeem service that offers: quote, mint, list vaults, refresh vaults, prepare redeem, and redeem. It MUST be usable only from an unlocked recovery-phrase (single-key) wallet and MUST refuse multisig, watch-only and locked wallets with a stated reason (spec 015 FR-007a).
- **FR-002**: Every mint and redeem screen, button, route and menu entry MUST sit behind the DigiDollar minting feature switch (FR-050), which ships off. With the switch off, no mint or redeem path is reachable, the mint teaser stays as today, and spec 001 FR-028 stays in force. The service MUST NOT be called by any flow other than this spec's screens.
- **FR-003**: The service MUST work on mainnet and testnet26, take the network from the active wallet, and never mix networks. On a network without a configured node API that serves the vault reads, every call MUST answer "unavailable: no node for this network".

**Quotes**

- **FR-004**: A quote MUST come only from the project's own node API (`GET /api/digidollar/collateral/estimate`) and MUST be checked with spec 015's collateral check before it is returned. A restricted, inconsistent, malformed or unavailable estimate MUST give "no quote" with the reason; the service MUST NOT fall back to an assumed health factor, a cached quote, or any third-party price.
- **FR-005**: A quote MUST report: the DGB to lock (the node's wallet collateral, including Core's 1% margin), the fixed fee, the total DGB the mint takes, the unlock height and an approximate unlock date (15-second blocks), the price and health it was made at, the height it applies to, and the last height it may be used at (applies-to height + 4). It MUST also report whether the wallet's spendable DGB covers the total, and the shortfall if not.
- **FR-006**: The service MUST refuse a quote request with an amount outside the network's mint limits or an unknown tier before contacting the node. It MUST offer all ten tiers; which tiers the screens show is set by FR-041.

**Minting**

- **FR-007**: At confirm, the service MUST re-read the tip and refuse a quote whose applies-to height is more than 4 blocks below the build height, building nothing.
- **FR-008**: The service MUST select funding coins only from the wallet's confirmed, single-key DGB coins that spec 015's builder accepts (P2WPKH and P2TR; the wallet's DGB addresses are P2WPKH today) and that are not reserved by any pending transaction. It MUST select largest coins first, as Core's wallet does, and use as few coins as cover the collateral plus the fee.
- **FR-009**: The service MUST give the builder a non-Taproot DGB change address owned by the wallet, and MUST report the fee the builder actually computed, including any change under 1,000 sats added to it.
- **FR-010**: When covering a mint would need more coins than Core's wallet allows in one mint (the limit at which Core answers `consolidation_pending`; its value is read from Core v9.26.7 in the plan), or the builder refuses for too many inputs or a fee above half the inputs, the service MUST NOT mint and MUST return "merge needed" with the number of coins and the DGB they hold. The service MUST NOT build or send a merge itself: merging is done with the wallet's existing Consolidate tool, after which the caller asks for a new quote.
- **FR-011**: Each mint MUST use a fresh owner key: the next unused external DigiDollar key of the wallet (`m/86'/20'/0'/0/i` on mainnet, `m/86'/1'/0'/0/i` on testnet26), skipping any index already used on chain, already handed out as a DigiDollar receive address, or already reported by the node as owning a vault. An owner key MUST never be used for a second mint, including after its mint expired or was rejected.
- **FR-012**: Owner keys MUST be counted toward the wallet's limit on unused DigiDollar receive addresses (20, the restore scan's gap limit), together with ordinary DigiDollar receive addresses. An owner key counts as used once the node API reports a mined vault for it; an expired or rejected mint's key stays unused. When 20 keys in a row past the last used one are unused (receive addresses, DigiPay payment addresses and owner keys of expired or rejected mints alike), the service MUST refuse a new mint with a reason that says the gap closes once one of those addresses is paid, rather than hand out a key a normal restore would not reach. It MUST NOT offer a mint that only the deep recovery search would find.
- **FR-013**: After building, the service MUST sign on the device (spec 015's signer), broadcast through the wallet's existing broadcast path to the project's node, and only on acceptance record a **mint attempt** (txid, raw transaction, owner key index, amount, tier, collateral, fee, build height, last minable height, coins spent) and reserve the coins spent. A rejected broadcast MUST leave nothing reserved and return the node's reason.
- **FR-014**: Fees MUST be exactly what Core's wallet charges (spec 015 FR-007b: a mint at 500,000 sat/kB with the 0.1 DGB floor; a redeem at 35,000,000 sat/kB with the same floor). The service MUST present the fee as fixed by the network's wallet policy and MUST NOT accept a fee rate or fee amount from its caller.

**Vault tracking**

- **FR-015**: The service MUST keep, per wallet and network, a list of vaults combining its own mint attempts and the node API's `vaults/by-owner` answers, each with: state (pending, open, unlockable, redeem pending, redeemed, expired), collateral outpoint and DGB, DigiDollar principal, tier, unlock height, blocks left, mint txid and height, redeem txid and height, and the time it was last confirmed by the node.
- **FR-016**: A refresh MUST ask `vaults/by-owner` for every owner key the wallet has handed out, in requests of at most 200 keys, and MUST update states from the node's answer. A refresh MUST run with the wallet's DigiDollar refresh, and on demand.
- **FR-017**: A restore from a recovery phrase MUST look for vaults owned by the external DigiDollar keys on both coin types the wallet scans for DigiDollar (20 and Core's 0 on mainnet; 1 on testnet26), up to the highest used index plus the unused-address limit, extending while new vaults are found, and MUST record every vault found.
- **FR-018**: When a vault read fails (`503 indexer_behind`, `503 node_not_synced`, `503 digidollar_disabled`, unreachable), the service MUST keep the last list, mark it stale with the cause and the time last confirmed, and MUST NOT present it as current.
- **FR-019**: DGB locked in vaults MUST NOT count as spendable DGB anywhere in the wallet. The service MUST report the total DGB locked and DigiDollar minted across open and unlockable vaults.

**Expired mints**

- **FR-020**: For each mint attempt, the service MUST, once the tip passes its last minable height and a successful node read shows it not mined, mark it expired and release its reserved coins. It MUST NOT release coins on elapsed time or a failed read alone.
- **FR-021**: A mint attempt that leaves the node's mempool while still inside its window MUST be rebroadcast once, as DigiDollar sends are today. If any of its coins has been spent elsewhere, the attempt MUST be marked expired (double-spent) and not rebroadcast.
- **FR-022**: Expired attempts MUST stay in the vault list's history with their reason (window passed, double-spent) and MUST never be offered for redeem.

**Redeeming**

- **FR-023**: Preparing a redeem MUST read `redeem-needs` for the vault and refuse when `canRedeem` is false, with the node's reason (not unlocked, redeemed, redeem pending, not mined, emergency ratio unavailable).
- **FR-024**: The service MUST check the node's required burn against Core's formula for the node's reported health and `err_ratio_bps` (spec 015 FR-022a) and refuse a mismatch. It MUST use only the node's figures and its own builder; it MUST NOT call any Core wallet RPC or the node API's operator routes.
- **FR-025**: The prepared redeem MUST report, before anything is signed: the burn in cents, whether the emergency rule applies and its ratio, the fixed fee, the full collateral that returns, the DigiDollar change if any, and the height the figures were computed at.
- **FR-026**: The service MUST select DigiDollar inputs from the wallet's unreserved DigiDollar outputs to cover the burn, largest first, preferring a set whose change is zero or at least the network's minimum DigiDollar output; DigiDollar change MUST go to the vault owner's DigiDollar address. It MUST select DGB fee coins under the same rules as FR-008. The collateral MUST return to a fresh DGB address on the wallet's internal (change) chain, chosen by the service, which never counts toward the receive-address limit, so a redeem is never blocked by it; the service MUST NOT accept a collateral destination from its caller. A user who wants the DGB elsewhere sends it on with the normal send flow.
- **FR-027**: At confirm, the service MUST build the redeem with spec 015's builder, sign on the device (including the owner key's script-path signature), broadcast, and on acceptance record a pending redeem and reserve its DigiDollar and DGB inputs. If more than 4 blocks have passed since the figures were computed, it MUST read `redeem-needs` again first and return "requirement changed" if the burn differs.
- **FR-028**: If the node rejects a redeem because the requirement rose (`redemption-err-active`, `bad-collateral-release-partial-burn`), the service MUST release the reserved inputs, read `redeem-needs` again, and return "requirement changed" with the new burn. It MUST NOT rebuild and broadcast with a larger burn without a new confirmation from its caller.
- **FR-029**: The service MUST refuse a redeem, with the shortfall, when the wallet's unreserved DigiDollar is below the required burn, or its unreserved confirmed DGB cannot pay the fee. It MUST state that the fee cannot come from the collateral.

**Unavailability and resilience**

- **FR-030**: Every service call that needs the node MUST map node API failures to a distinct "unavailable" cause: index catching up (with the lag), node syncing, DigiDollar disabled, node unreachable or timed out, no node for this network. There MUST be no third-party fallback for quotes, vaults or redeem figures.
- **FR-031**: Failures of the mint and redeem service MUST NOT affect DGB or DigiDollar balance, send, receive or history, which keep working as today (constitution Principle V).

**Safety**

- **FR-032**: No private key, seed or password may leave the device or appear in logs, records or test fixtures. Mint attempts and vault records store public data only (txids, raw signed transactions, key indexes, amounts).
- **FR-033**: Owner keys MUST be sent only in request bodies to the project's own node API, never in a URL, and never to any other service.
- **FR-034**: No test in this spec may send a transaction to mainnet. End-to-end checks run on the project's regtest node with Core's mock oracle; a testnet26 run waits for the public testnet26 node API (spec 015 follow-up).

**Screens: hub and navigation**

- **FR-035**: The DigiDollar area MUST become one hub with three tabs, Overview, Vaults and Activity, as in the design canvas. The hub MUST ship to every user as soon as it is ready, independent of the minting switch, and MUST replace today's DigiDollar page, which is removed; only Mint, the Vaults content and Redeem wait for the switch. The Vaults tab MUST show only when the switch is on or the wallet has at least one vault or mint attempt.
- **FR-036**: Overview MUST show the spendable DigiDollar balance, the total DigiDollar minted in open vaults, the network's health, one row of actions (Receive, Send, Scan, and Mint when the switch is on), a row of vault cards, and recent activity. Activity MUST hold the full history and today's CSV export.
- **FR-037**: Every DigiDollar feature reachable today (receive, send, scan, CSV export, oracle status, health banner, explorer links, the network badge off mainnet) MUST stay reachable within two taps of the hub.
- **FR-038**: The header MUST always show the node's state (online, syncing, offline). When the node is not online, a banner MUST say what still works and what waits, and the Mint action MUST be disabled with its reason available on tap and to screen readers.
- **FR-039**: Each screen below the hub MUST have one back control that returns to the screen the user came from, keeping the tab; the browser's back MUST do the same.

**Screens: mint**

- **FR-040**: Mint MUST be three steps (Amount, Lock, Review) with a progress bar and one main button per step. Leaving before confirming MUST lose nothing and send nothing.
- **FR-041**: The Lock step MUST show the lock periods as tiles with length and collateral ratio, the DGB to lock updating as the user picks, and a one-line "no liquidations" note. The picker MUST show tiers 1 to 9. Tier 0 (1 hour, 1000%) MUST be offered only through a separate "Try a 1-hour trial vault" link that states the DGB it locks and the fixed fee before the user can continue.
- **FR-042**: The Review step MUST show what the user receives, the DGB locked, the unlock date, the fee marked Fixed with a one-line reason, the total from the wallet, the price and health the quote was made at, and a ring counting down the quote's 4 blocks. When the quote expires, the confirm control MUST be replaced by "Get a fresh price".
- **FR-043**: Mint and redeem MUST be confirmed with the wallet's existing slide-to-confirm control (`docs/UI_STYLE.md`), never a single tap.
- **FR-044**: After confirming, a sealing screen MUST show each step as it happens (signed, sent, waiting for a block, sealed). Every refusal from the service MUST be shown in plain words with the next thing the user can do (fresh price, Consolidate, wait for the node, get more DGB).

**Screens: vaults and redeem**

- **FR-045**: Each vault MUST be drawn as a safe door in a progress ring, with a distinct look for each vault state: pending → confirming, open → locked, unlockable → ready to redeem, redeem pending → opening, redeemed → redeemed, expired → expired (shown only in the "Didn't go through" group, FR-048); the door also plays a closing animation on the sealing screen. Its state is also given in text. A vault's detail MUST show its figures, the time locked as a bar with the block heights, and Redeem only when it is ready.
- **FR-046**: Redeem MUST be one review screen (DGB back, DigiDollar to return, DigiDollar after, fixed fee, whether the emergency rule applies and what it costs) followed by an opening screen and a done screen. A "requirement changed" answer MUST bring the user back to the review with the changed figures highlighted.
- **FR-047**: After a mint the user MUST be offered an unlock-day reminder, on by default. The wallet MUST show a reminder on the DigiDollar hub and on the wallet's home when a vault becomes redeemable; it MAY also use device notifications where the wallet already has them.
- **FR-048**: Expired mint attempts MUST appear in the Vaults tab in their own "Didn't go through" group, with their reason and a note that their DGB is free again.

**Screens: quality and rollout**

- **FR-049**: The screens MUST use the shared style layer (`docs/UI_STYLE.md`: buttons, cards, headings, tabs, choices, motion), work in light and dark themes, from 360-pixel phones to desktop, in English and Spanish, with touch targets of at least 44 pixels and text contrast of at least 4.5:1. Every animation (entrances, door, wheel, coins, countdown, shimmer) MUST stop under the system's reduced-motion setting, and no animation may delay a user's action by more than 1.5 seconds beyond the network's own time.
- **FR-050**: Minting and redeeming MUST be behind a DigiDollar minting feature switch that ships off. It has two levels: a release setting in the wallet's configuration, set by the project, turns minting on for every wallet; while that is off, a hidden labs toggle (not listed in Settings, reached by a deliberate gesture such as tapping the app version several times) lets a tester turn it on for their own wallet only, after a warning that mint locks real DGB. The labs toggle MUST be stored per wallet and MUST NOT be shown or mentioned anywhere a regular user looks. A wallet that already has vaults MUST always show them and allow redeeming, whatever the switch says.

**Vaults minted in DigiByte Core** *(added 2026-12-08)*

- **FR-051**: A vault minted in DigiByte Core is owned by a key from Core's own seed, which this wallet does not hold. The wallet MUST let the user watch such vaults by pasting the output of Core's `listdescriptors` command: it MUST read the Taproot (`tr()`) extended public keys in it, search each branch (`/0/*`, `/1/*`) by the restore search of FR-017 (index 0 to the last vault + 20, extended while a batch finds one), and list those vaults apart from the wallet's own, marked watch-only, with "redeem it in DigiByte Core" on a redeemable one.
- **FR-052**: If the pasted text holds any private extended key (`listdescriptors true`), the wallet MUST refuse the whole paste, clear it from the input, and keep or send nothing from it. It MUST also refuse keys that are all marked for the other network (an `xpub` on testnet, a `tpub` on mainnet).
- **FR-053**: Core vaults MUST NOT count in the wallet's totals (FR-019), raise unlock reminders (FR-047) or be redeemable here; a failed Core read MUST leave the wallet's own vault list untouched. The user MUST be able to stop watching a Core key. Core vaults refresh with the wallet's vault refresh, including when a block can change one.

### Key Entities *(include if feature involves data)*

- **Watched Core account**: The extended public key of one Core Taproot descriptor, its BIP32 fingerprint (how the wallet names it), the branches seen, and when it was added. Public data only, kept in the wallet's encrypted DigiDollar state on this device.

- **Mint quote**: For one amount and tier at one height: DGB to lock, fixed fee, total, unlock height and approximate date, price, health, applies-to height, last usable height, funds-cover flag and shortfall; or "no quote" with a reason.
- **Mint attempt**: A mint this device signed and broadcast: txid, raw transaction, owner key index, amount, tier, collateral, fee, build height, last minable height, coins spent, state (pending, mined, expired) and expiry reason.
- **Owner key allocation**: The external DigiDollar key index handed out for a mint, counted with DigiDollar receive addresses toward the unused-address limit; used once the node reports a mined vault for it.
- **Vault (wallet view)**: A vault as the wallet shows it: state (pending, open, unlockable, redeem pending, redeemed, expired), collateral outpoint and DGB, principal, tier, unlock height, blocks left, mint and redeem txids and heights, time last confirmed, stale flag and cause.
- **Prepared redeem**: For one vault at one height: burn, emergency flag and ratio, fee, collateral returned, DigiDollar change, inputs chosen, computed-at height; or a refusal with a reason and shortfall.
- **Feature switch**: Whether minting and redeeming are offered in this wallet: on if the release setting is on, or if this wallet's hidden labs toggle is on; off by default. Vaults already held are always shown.
- **Unlock reminder**: For one vault: on or off, and whether it has been shown.
- **Service unavailability**: The cause a call could not be answered: index catching up (lag), node syncing, DigiDollar disabled, unreachable, no node for this network.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: On regtest with the mock oracle, a test wallet driven only through the service mints in all 10 tiers and redeems a tier-0 vault at health above 100% and below 100%, and every one confirms; DGB and DigiDollar balances after each step are correct to the satoshi and the cent.
- **SC-002**: The service's quote equals the node's estimate to the satoshi for all 10 tiers at each of the 4 health factors, and 100% of restricted, altered, malformed and unavailable estimates in the tests give "no quote" with the right reason.
- **SC-003**: In tests, no mint is ever built from a quote more than 4 blocks old, and no fee other than Core's policy fee is ever produced.
- **SC-004**: A wallet restored from its recovery phrase finds 100% of the mined vaults minted from that phrase in the tests, on the wallet's and Core's coin types.
- **SC-005**: A mint attempt that is never mined has its coins released within one vault refresh after its window passes and the node confirms it unmined, and never before; a mint mined in the last block of its window is never released.
- **SC-006**: No owner key is used twice across every test, including after expired and rejected mints, and no mint is allowed while 20 DigiDollar addresses in a row past the last used one (receive, DigiPay and owner keys) are unused.
- **SC-007**: For every node failure (each `503` cause, unreachable, timeout), 100% of service calls return the matching "unavailable" cause, and the existing DGB and DigiDollar send, receive, balance and history tests still pass unchanged.
- **SC-008**: A redeem rejected because the requirement rose leaves no inputs reserved and returns the new burn in 100% of the tests; no redeem is ever broadcast with a burn its caller did not confirm.
- **SC-009**: With the switch off, a review finds no mint or redeem path reachable, and the existing wallet, cryptography and node API test suites pass.
- **SC-010**: In a moderated test with at least 5 people who have never minted, at least 4 complete a first mint on regtest from the hub, unaided, in under 2 minutes, and all 5 can say afterwards when their DGB unlocks.
- **SC-011**: Every DigiDollar feature available today is reachable within two taps of the new hub.
- **SC-012**: The hub and every mint and redeem screen pass the project's accessibility checks (contrast of at least 4.5:1, touch targets of at least 44 pixels, keyboard and screen-reader paths, reduced motion) in both themes and both languages.
- **SC-013**: Every screen in the design canvas has a matching wallet screen, and a design review signs off each one in both themes before the switch is turned on for anyone.

## Assumptions

- Spec 015's builders, signer, collateral check, emergency-burn check and the two node API reads are used as they are. If the plan finds one of them needs a change, that change is made in the cryptography layer or node API under their own tests, not worked around in the service.
- The home node's DigiDollar index has finished its version-3 rebuild before this spec's live checks run.
- The project's regtest node (`docker-compose.yml`) with Core's mock oracle is the end-to-end test bed, as in spec 015. Regtest needs a fresh mock price before mining DigiDollar transactions, and is subject to the pre-Thaw mint freeze (format record); the tests work around both as spec 015's suites do.
- The wallet's existing pieces are reused: its broadcast path to the project's node, its DigiDollar send's input reservation and single rebroadcast, its DigiDollar key derivation and restore scan, its DGB coin reads, and its encrypted local storage for records.
- The unused-address limit is the DigiDollar restore scan's gap limit of 20 (the deep recovery scan of 500 stays a recovery tool and does not raise the limit for handing out owner keys).
- Fees, collateral margin, mint limits and tiers are Core v9.26.7's; a later Core release that changes them is a new spec.
- Mint and redeem stay single-key only; multisig mint and redeem is a later follow-up (spec 015 clarification).
- The design canvas "DigiDollar UI/UX revamp" (https://claude.ai/artifact/MjkgpLuqi4u15JdxfXoUuX) is the reference for the screens' layout, states and motion. Its figures (price, health, balances, vaults) are samples, and its slide control is simplified to a tap; the wallet uses its real slide-to-confirm.
- Unlock reminders are shown by the wallet itself when it is opened; device notifications are used only where the wallet already supports them.
- Follow-ups outside this spec: a public testnet26 node API serving the vault reads (needed before testnet26 vaults work); spec 015's open tasks T038 (testnet26 round trip) and T019 (an emergency-redeem vector made by Core's wallet).
