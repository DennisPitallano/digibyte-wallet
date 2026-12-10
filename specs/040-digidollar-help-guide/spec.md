# Feature Specification: DigiDollar Guide Page (Animated Mint & Redeem Walkthrough)

**Feature Branch**: `040-digidollar-help-guide`

**Created**: 2026-12-11

**Status**: Draft

**Input**: User description: "can you check if we already added documentation on the help page on how to mint and redeem DigiDollar for first time users and steps by steps including how the computations works". Revision (2026-12-11): "we should create a dedicated doc/help page for DigiDollar, a better UI/UX explanations, add animations that mimics the actual minting and redeeming"

## Current State (checked 2026-12-11)

The Help page has 18 topics. **None covers DigiDollar.** The only first-time guidance is a one-line mascot tip on the DigiDollar screen. Minting has been on for every user since 2026-12-11.

The Mint, Vault and Redeem screens already have rich visuals: a steel vault door with a wheel and a progress ring, a progress checklist while a vault is sealed (Signed, Sent, Waiting for a block, Vault sealed), a 4-block price countdown ring, a lock-period picker, a time-locked bar and a coin animation on success. The guide reuses these visuals so that what users watch in the guide is what they later see when they mint for real.

## Clarifications

### Session 2026-12-11

- Q: A Help topic, or a dedicated page? → A: A **dedicated DigiDollar guide page** with its own visual design and animations. The Help page keeps a short DigiDollar entry that leads to it.
- Q: How should mint and redeem be explained? → A: With **animations that mimic the real mint and redeem**: the same vault door, steps and figures the real screens show, played as a demonstration with sample numbers. Nothing is signed or sent.
- Q: Should the wallet actively offer the guide the first time someone opens the Mint flow? → A: Yes, once: a dismissible "New to DigiDollar? Watch a 1-minute demo" card with Watch and Skip, never shown again after either choice. It never blocks minting.
- Q: Should the guide still be reachable when DigiDollar is turned off for the user (feature switch off, regtest, or turned off mid-session)? → A: Yes, always reachable from Help. While DigiDollar is off, a banner says "DigiDollar isn't available in this wallet yet" and the "Mint for real" and "See my vaults" actions are hidden.
- Q: What sample DGB price should the demos and worked examples use? → A: A realistic recent price, rounded and fixed at release, labelled "sample price, [month year]"; one price everywhere (demos, worked examples, calculator default), with the step-by-step arithmetic shown.
- Q: Should demonstrations advance by themselves after Play, and how long should a full run take? → A: Auto-advance: about 60 seconds for the mint demonstration and about 45 for redeem, at least 5 seconds per step; auto-pause while the user touches or scrolls the caption; Next and Back take over at any time.
- Q: Should the guide open for someone with no wallet yet or a locked wallet? → A: Yes, like Help and the multisig guide: no wallet or unlock needed. "Mint for real" and "See my vaults" lead to unlock (or to wallet creation when there is none) and then on to Mint or the vault list.
- Q: What does "smooth on a mid-range phone" mean for the guide's animations? → A: At least 55 frames per second during every animation with the processor slowed 4× (a stand-in for a 4-year-old mid-range Android); the guide readable within 2 seconds; no single block of work freezing the page for more than 100 ms.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - A dedicated, inviting DigiDollar guide page (Priority: P1)

A first-time user opens the DigiDollar guide from Help, from the DigiDollar screen or from the DigiDollar menu. The page opens with a short animated hero: DGB coins drop into a vault, the door closes, and DigiDollar comes out. Below it, the guide is laid out as a small number of clearly separated chapters (What is DigiDollar, Mint, How the numbers work, Your vault while it is locked, Redeem, Questions), with a chapter bar that shows where the reader is and lets them jump between chapters.

**Why this priority**: Minting locks DGB for between 30 days and 10 years. A guide that users actually open and read is the minimum that must exist now that minting is on for everyone, and the page is the frame every other story lives in.

**Independent Test**: Give the page to five people who have never used DigiDollar; each can open it from Help in under 30 seconds and answer "Can I get my DGB back early?", "Can my vault be liquidated?", "Who holds my DGB while it is locked?" and "Can I change the fee?" from the first chapter alone.

**Acceptance Scenarios**:

1. **Given** the Help page, **When** the user browses or searches for DigiDollar, mint, redeem, vault, collateral or lock (or the Spanish equivalents), **Then** a DigiDollar entry appears and opens the guide page.
2. **Given** the DigiDollar screen or the DigiDollar menu, **When** the user taps "How DigiDollar works", **Then** the guide page opens.
3. **Given** the guide page opens, **When** it loads, **Then** the hero animation plays once, followed by a one-sentence summary and a "Start the tour" action leading to the first chapter.
4. **Given** the first chapter, **When** the user reads it, **Then** it answers in plain words, each with a small illustration: what DigiDollar is; what a vault is; that the DGB stays under the user's own keys; that there is no early redeem and no liquidation; that the fee is fixed; that redeeming needs the DigiDollar minted plus a little DGB for the fee.
5. **Given** any chapter, **When** the user scrolls, **Then** the chapter bar marks the current chapter and tapping another chapter scrolls to it.
6. **Given** the guide, **When** the user taps back, **Then** they return to where they came from (Help, the DigiDollar screen, or the Mint or Redeem step that linked to it).

---

### User Story 2 - Watch a mint, step by step (Priority: P1)

In the Mint chapter, the user plays a demonstration that looks like the real mint: the Amount screen fills in $100, the 1-year lock tile is picked and the DGB to lock counts up, the Review screen shows each line with the countdown ring running, a finger slides the confirm control, the vault door closes and its wheel turns while the checklist ticks Signed, Sent, Waiting for a block, Vault sealed, and the success screen shows the DigiDollar arriving. Under the demonstration, a caption for each step says what the user is looking at and what to check.

**Why this priority**: The mint is the one irreversible action in the flow. Seeing it happen first, with the same visuals, is the clearest way to remove surprise.

**Independent Test**: A first-time user watches the mint demonstration once, then completes a mint on testnet without help, and recognises each real screen as one they saw in the demonstration.

**Acceptance Scenarios**:

1. **Given** the Mint chapter, **When** the user taps Play, **Then** the demonstration runs through Amount, Lock, Review, Confirm, Sealing and Success, each looking like the real screen and named as the real screen names it.
2. **Given** the demonstration is playing, **When** the user taps Pause, Next, Back or Replay, **Then** it pauses, moves one step forward or back, or restarts; the step caption always matches the step shown. If the user taps Play and does nothing else, the demonstration reaches Success in about 60 seconds with each step visible for at least 5 seconds; touching or scrolling a caption pauses it until Play is tapped again.
3. **Given** any demonstration step, **Then** a visible "Demo — nothing is sent" label is shown, the slide control cannot start a real mint, and the demonstration works without a wallet balance, without a connection and with minting paused on the network.
4. **Given** the Lock step of the demonstration, **When** the user taps another lock period tile, **Then** the DGB to lock and the unlock date in the demonstration update to that period, using the same sample price.
5. **Given** the Review step, **Then** the caption explains each line (DigiDollar received, DGB locked, unlock date, fixed fee, total from the wallet) and the countdown ring: a price is usable for 4 blocks, about one minute.
6. **Given** the Sealing step, **Then** the caption explains each checklist item, that the DigiDollar arrives once the mint is in a block, and that a mint never included within about 100 blocks releases its DGB back to the wallet.
7. **Given** the demonstration finishes, **Then** a "Mint for real" action opens the real Mint flow (when minting is available to this wallet) and "Next: how the numbers work" continues the guide.

---

### User Story 3 - See how the numbers are computed (Priority: P1)

In the "How the numbers work" chapter, the user sees the mint formula built up on screen one piece at a time, each piece animating into the total: the dollar amount, multiplied by the lock period's ratio, multiplied by the health factor, divided by the DGB price, plus the 1% safety margin, plus the fixed fee. The user can change the amount, lock period, sample price and system health with simple controls and watch each figure recalculate.

**Why this priority**: The user explicitly asked how the computations work. Seeing each step of the sum is what makes the Review figures trustworthy.

**Independent Test**: With only this chapter, a tester computes the DGB to lock for a given amount, lock period, price and health on paper and matches the wallet's Review figure within 1% for the same inputs.

**Acceptance Scenarios**:

1. **Given** the chapter opens, **Then** a worked example is built up step by step with every intermediate figure: $100, 1-year lock at 300%, factor 1.0, the sample price → minimum DGB ($300 ÷ sample price) → that plus the 1% margin → that plus the 0.1 DGB fee as the total from the wallet. The sample price is a realistic recent DGB price, rounded and fixed at release, labelled "sample price, [month year]".
2. **Given** the controls, **When** the user changes the amount ($100–$100,000), the lock period, the sample price or the system health, **Then** each line of the sum updates with a short counting animation, and the changed line is highlighted.
3. **Given** the lock period control, **Then** the full table of lock periods and ratios is visible (30 days 500%, 90 days 400%, 180 days 350%, 1 year 300%, 2 years 275%, 3 years 250%, 5 years 225%, 7 years 212%, 10 years 200%), with the picked one marked, and the 1-hour trial vault (1000%) described separately.
4. **Given** the system health control, **Then** a gauge shows the health bands and their factors (1.0 at 150% or more; 1.25 at 120–149%; 1.5 at 110–119%; 2.0 below 110%), with a plain explanation of what system health means.
5. **Given** the chapter, **Then** it explains the unlock date: a block height (one block about every 15 seconds) counted from when the mint is built, plus a 100-block window to be included, shown as an animated timeline with today, the inclusion window and the unlock day marked.
6. **Given** the chapter, **Then** it explains the fees: 0.1 DGB for a mint in practice; a size-based redeem fee of at least 0.1 DGB; both fixed by DigiByte's own wallet policy, which this wallet matches.
7. **Given** the chapter, **Then** it explains why figures can change between screens (price and system health move; a fresh price is needed after 4 blocks; a mint can be refused if the health band changes before it is in a block, and the DGB is kept).

---

### User Story 4 - Watch a redeem, including the emergency rule (Priority: P2)

In the Redeem chapter, the user plays a demonstration that looks like the real redeem: the vault's ring fills to "Ready to redeem" and its wheel wiggles, the Redeem review shows the DGB coming back, the DigiDollar to return and the fixed fee, the user slides to redeem, the wheel turns back and the door swings open, the DigiDollar is burned and the DGB flows back into the balance. A switch lets the user replay it under the emergency rule, where the extra DigiDollar needed is shown animating into the amount to return, with the reason.

**Why this priority**: Redeeming happens months or years after minting, but a user must understand before minting that getting DGB back needs the DigiDollar.

**Independent Test**: From this chapter alone, a reader states the DigiDollar needed to redeem a $100 vault at 120% and at 80% system health ($100 and $125) and where the DGB goes.

**Acceptance Scenarios**:

1. **Given** the Redeem chapter, **When** the user taps Play, **Then** the demonstration runs through Ready, Review, Confirm, Opening and Done, matching the real screens, with the same playback controls and "Demo" label as the mint demonstration.
2. **Given** the normal case, **Then** the caption explains that at 100% system health or more the user returns the DigiDollar minted, the full collateral returns to their own wallet, the fee comes from other DGB (the locked DGB cannot pay it), and any leftover DigiDollar stays with them.
3. **Given** the user turns on "Emergency rule", **When** the demonstration replays, **Then** the review shows the higher amount (DigiDollar minted ÷ the emergency ratio for the system-health band: 95% at 95–99% health, 90% at 90–94%, 85% at 85–89%, 80% below 85%; so never more than 125% of what was minted) with worked examples ($100 at 97% health → $105.27; $100 at 80% health → $125), and the caption explains why the rule exists.
4. **Given** the chapter, **Then** it explains that the amount needed is checked when the redeem is prepared and again when it is in a block; if it changed, the wallet shows the new amount and asks again, never taking more without a new confirmation.
5. **Given** the chapter, **Then** it says what to do without enough DigiDollar (receive or acquire some first) or enough DGB for the fee.

---

### User Story 5 - Follow a vault's life on one timeline (Priority: P2)

The "Your vault while it is locked" chapter shows one vault's whole life as an animated timeline: minted, confirming, locked (the ring filling over time), ready to redeem, opened. Each stage shows the vault door in that state, as the user's own vaults look in the wallet, with a sentence on what the user can and cannot do then and the optional unlock-day reminder.

**Why this priority**: Users who lock DGB for years need to recognise their vault's states and know it is "locked, not lost". It builds on Stories 2 and 4.

**Independent Test**: Show a tester each vault state from their own vault list; they name the state and what they can do with it, having seen only the timeline.

**Acceptance Scenarios**:

1. **Given** the timeline, **When** the user scrubs or taps a stage, **Then** the vault door shows that state (confirming, locked, ready, opening, redeemed, and expired for a mint never included), with the state also given in text.
2. **Given** each stage, **Then** a sentence says what the user can do (wait, set a reminder, redeem) and that the locked DGB is not counted as spendable.

---

### User Story 6 - Reach the right part of the guide from the real screens (Priority: P2)

A user on a Mint step or the Redeem review taps "How is this calculated?" and lands on the matching part of the guide, then returns without losing what they entered.

**Why this priority**: Most users will not visit Help first. Help in context is what first-time users actually read.

**Independent Test**: From each Mint step and from the Redeem review, open the link, read, go back, and confirm the step and the values are unchanged.

**Acceptance Scenarios**:

1. **Given** a Mint step (Amount, Lock or Review) or the Redeem review, **When** the user taps the help link, **Then** the guide opens at the matching part: Amount → the formula in "How the numbers work"; Lock → the lock-period table there; Review → the mint demonstration paused on Review; the Redeem review → the redeem demonstration paused on Review (its emergency version when the emergency rule applies).
2. **Given** the user returns, **Then** the step and entered values are unchanged; if the price window ended meanwhile, the screen offers a fresh price as it already does.
3. **Given** the DigiDollar screen's mascot tip, **Then** it invites first-time users to the guide.
4. **Given** the user opens the Mint flow for the first time on this device, **Then** a dismissible card "New to DigiDollar? Watch a 1-minute demo" offers Watch (opens the mint demonstration) and Skip; after either choice it never appears again, and the Amount step stays usable underneath it.

---

### Edge Cases

- **Reduced motion**: with the device's reduced-motion setting on, every animation is replaced by its end state or a simple fade, demonstrations advance only on Next, and no information is lost.
- **Slow or low-end phones**: animations meet SC-007 and never block reading or scrolling; only the chapter on screen animates. There is no automatic simplification beyond the reduced-motion setting.
- **Offline**: the whole guide, including demonstrations and the calculator with sample values, works with no connection.
- **Minting paused or restricted on the network**: the guide still plays. It cannot see network restrictions (an emergency state, a large price swing, no reliable price) because it never contacts the node (FR-008), so "Mint for real" opens Mint whenever the release switch is on, and the Mint screen explains any restriction as it already does. The Questions chapter (FR-020) explains these reasons in general terms. When the release switch is off, "Mint for real" says minting is paused.
- **DigiDollar turned off for this user**: the guide still opens from Help with an "isn't available in this wallet yet" banner; real-action buttons are hidden (FR-003a). The switches are read when the app starts, so a change shows after the next reload.
- **No wallet yet, or wallet locked**: the whole guide opens from the welcome screen's Help link or a direct link; real-action buttons lead to the welcome (create or restore) screen or to unlock first (FR-012a).
- **Wallet cannot mint** (watch-only, multisig, locked): demonstrations play; "Mint for real" explains that minting needs an unlocked recovery-phrase wallet.
- **Mistaking a demonstration for a real mint**: the "Demo" label is always visible, demonstration screens use sample figures that do not match the user's balance, and no demonstration control can sign, send or change wallet data.
- **Spanish selected**: every caption, label, table and example appears in Spanish with locale number formatting.
- **Screen readers**: each demonstration step is announced as its caption; animated figures are announced once at their final value; the chapter bar and playback controls are labelled.
- **Small screens**: the guide, demonstrations and calculator work at 360 pixels wide without sideways scrolling.
- **Rule changes in DigiByte Core**: the guide notes that ratios, factors, the cap and fees are the values at the time of writing and that the Review screen always shows the figure that applies.

## Requirements *(mandatory)*

### Functional Requirements

**Dedicated page and entry points**

- **FR-001**: The wallet MUST provide a dedicated DigiDollar guide page with its own address, a back action, an animated hero, and chapters in this order: What is DigiDollar; Mint; How the numbers work; Your vault while it is locked; Redeem; Questions.
- **FR-002**: The guide MUST have a chapter bar that shows the current chapter and jumps to any chapter.
- **FR-003**: The Help page MUST list a DigiDollar entry (title, subtitle, icon, a few key questions) that opens the guide, and Help search MUST find it for DigiDollar, mint, redeem, vault, collateral, lock and their Spanish equivalents.
- **FR-003a**: The Help entry and the guide MUST stay reachable when DigiDollar is turned off for the user (feature switch off, or a network other than mainnet or testnet). While it is off, the guide MUST show a banner "DigiDollar isn't available in this wallet yet" and MUST hide "Mint for real" and "See my vaults"; demonstrations and the calculator keep working.
- **FR-004**: The DigiDollar screen and the DigiDollar menu MUST offer "How DigiDollar works", opening the guide.
- **FR-005**: Each Mint step and the Redeem review MUST link to the matching part of the guide (Amount → the formula, Lock → the lock-period table, Review → the mint demonstration paused on Review, Redeem review → the redeem demonstration paused on Review), and returning MUST restore the step and entered values.
- **FR-005a**: The first time the Mint flow opens on a device, the wallet MUST show a one-time, dismissible card offering the mint demonstration (Watch / Skip). It MUST NOT block or delay minting, and MUST NOT reappear once Watch or Skip has been chosen.

**Demonstrations that mimic the real flows**

- **FR-006**: The Mint and Redeem chapters MUST each include a demonstration that reproduces the real screens in order, using the same visual elements as the real flows (vault door, lock-period tiles, price countdown ring, a look-alike of the slide-to-confirm control (the real control is never used, FR-008), sealing checklist, time-locked bar, success and done screens), so that the real flow looks the same as the demonstration.
- **FR-007**: Demonstrations MUST offer Play/Pause, Next, Back and Replay, with a caption per step that names the real screen and explains what to check.
- **FR-007a**: After Play, a demonstration MUST advance by itself: the mint demonstration in about 60 seconds end to end and the redeem demonstration in about 45 (each within ±10 seconds), with every step shown for at least 5 seconds. It MUST pause by itself while the user touches or scrolls the caption, and Next or Back MUST take over at any time. With reduced motion on, it advances only on Next (see Edge Cases).
- **FR-008**: Demonstrations MUST use sample figures, carry a persistent "Demo — nothing is sent" label, and MUST NOT sign, send, reserve coins, create owner keys, contact the node or change any wallet data.
- **FR-009**: The mint demonstration MUST let the user pick a different lock period and see the sample DGB to lock and unlock date change.
- **FR-010**: The redeem demonstration MUST offer a normal and an emergency-rule version, showing the extra DigiDollar needed and why. The emergency amount MUST be explained as the amount minted divided by the emergency ratio of the current system-health band (95%, 90%, 85% or 80%), rounded up to the cent, as the real Redeem review computes it.
- **FR-011**: The vault timeline MUST show every vault state (confirming, locked, ready, opening, redeemed, expired) with the same door visuals as the user's vault list and the state named in text.
- **FR-012**: When a demonstration ends, the guide MUST offer the real action ("Mint for real" / "See my vaults") when available, or say why it is not.
- **FR-012a**: The guide MUST open without a wallet and without unlocking, like Help and the multisig guide. It MUST read no wallet contents (keys, addresses, balances, vaults); it may read only whether a wallet is unlocked and what kind it is. With a locked wallet, "Mint for real" and "See my vaults" MUST go to unlock and then on to Mint or the vault list; with no wallet, they MUST go to the welcome (create or restore) screen.

**Explaining the computation**

- **FR-013**: The "How the numbers work" chapter MUST build the mint formula step by step on screen: amount × lock-period ratio × health factor ÷ DGB price = minimum DGB; + 1% safety margin = DGB to lock; + fixed fee = total from the wallet.
- **FR-014**: The chapter MUST include interactive controls for amount ($100–$100,000), lock period, sample price and system health, recalculating every line, highlighting what changed.
- **FR-015**: The chapter MUST show the lock-period table (all nine periods with ratios, plus the separate 1-hour trial vault at 1000%) and a health gauge with the four factor bands.
- **FR-016**: The guide MUST include worked examples with every intermediate figure for a mint, a normal redeem and an emergency redeem, with all prices labelled as samples.
- **FR-016a**: The guide MUST use one sample DGB price throughout (demonstrations, worked examples and the calculator's default): a realistic recent price, rounded and fixed at release, labelled "sample price, [month year]". It changes only with a guide update, never at run time (except the optional FR-024).
- **FR-017**: The guide MUST explain the 4-block price window, the approximately 100-block inclusion window, the unlock date as a block height at about 15 seconds per block (shown as a timeline), and the fixed fees (0.1 DGB mint in practice; size-based redeem of at least 0.1 DGB, paid from DGB outside the vault).
- **FR-018**: Every figure, ratio, band, cap, fee, limit and block window in the guide MUST match the values the real mint and redeem flows use at the time of release.

**Plain-language basics**

- **FR-019**: The guide MUST state plainly: the DGB stays under the user's own keys throughout; no early redeem; no liquidation; the full collateral returns to the user's own wallet; minting and redeeming need an unlocked recovery-phrase wallet.
- **FR-020**: The Questions chapter MUST answer the common problems: not enough DGB to mint, quote expired, minting paused, mint not included, not enough DigiDollar or DGB to redeem, amount changed at redeem.

**Motion, language and access**

- **FR-021**: All animations MUST respect the device's reduced-motion setting by showing end states, and MUST never be the only way information is given.
- **FR-022**: All text MUST be in English and Spanish with locale-appropriate number formatting.
- **FR-023**: The guide MUST work offline, at 360 pixels wide, and with screen readers (captions announced per step, animated figures announced at their final value, controls labelled, nothing by colour alone).

**Optional**

- **FR-024** *(P3, deferred: not in this release; see Assumptions)*: The calculator MAY offer "Use today's price", filling the sample price and health from the network; when unavailable it MUST keep the sample values and say so.

### Key Entities

- **DigiDollar guide page**: the dedicated page with hero, chapter bar and six chapters, addressable per chapter so the real screens can link to a chapter and step.
- **Demonstration**: a scripted, ordered set of steps (mint: Amount, Lock, Review, Confirm, Sealing, Success; redeem: Ready, Review, Confirm, Opening, Done; with a normal and an emergency variant) each with a screen look-alike, sample figures and a caption.
- **Calculator**: inputs (amount, lock period, sample price, system health) and the ordered lines of the computation with their results.
- **Vault timeline**: the ordered vault states with the door look and a sentence of guidance each.
- **Reference values**: lock periods and ratios, health bands and factors, the 1% margin, the 125% cap, fees, limits and block windows, kept in agreement with the real flows.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A first-time user opens the guide from Help, the DigiDollar screen or a Mint step in under 30 seconds.
- **SC-002**: In a test with at least 5 people new to DigiDollar, at least 4 answer the four basics questions (Story 1) correctly after the first chapter.
- **SC-003**: At least 4 of 5 testers who watched the mint demonstration then complete a real testnet mint without help, and recognise each real screen.
- **SC-004**: At least 4 of 5 testers compute the DGB to lock within 1% of the wallet's Review figure, and the DigiDollar needed at 80% system health exactly, using only the guide.
- **SC-005**: Every figure in the guide matches the real flows (100% agreement in a review against the flows before release).
- **SC-006**: With reduced motion on, every chapter can be fully read and every demonstration stepped through with no information missing.
- **SC-007**: With the processor slowed 4× (a stand-in for a 4-year-old mid-range Android phone), every animation in the guide runs at 55 frames per second or more, no single block of work freezes the page for more than 100 ms, and the guide is readable in under 2 seconds once the app has loaded (with or without a wallet).
- **SC-008**: 100% of guide text is present in English and Spanish.

## Assumptions

- **Format**: a dedicated guide page, with a short entry on the Help page leading to it, following the existing multisig guide pattern but with its own animated design.
- **Visual consistency**: demonstrations reuse the visuals already on the real Mint, Vault and Redeem screens, so the guide and the real flow stay alike; when the real screens change, the demonstrations are updated with them.
- **Audience**: first-time users with no knowledge of collateral or stablecoins; technical terms are explained where they first appear.
- **Values**: the ratios, health bands, 1% margin, 125% cap, 4-block price window, 100-block inclusion window, $100–$100,000 range and fees recorded in specs 015 and 016 and used by the current flows.
- **Sample figures, not live ones**, so the guide never goes stale: one realistic sample price fixed at release (FR-016a); a live price is an optional P3 addition.
- **Screens referenced** are those delivered in spec 016 and the DigiDollar menu from spec 039.
- **Out of scope**: sending or receiving DigiDollar, financial or investment advice, DigiPay merchant use, DigiByte Core's internal scripts, and video or narrated audio.
- **Deferred**: FR-024 ("Use today's price") is not in this release. It would need the live price feed inside the guide, which the rule that demonstrations never contact the node (FR-008) keeps out. It can be added later as a separate change that passes a read-only price snapshot into the guide.
- **"Mint for real" follows the mint release switch**: it shows "Minting is paused" when the release switch is off, even for someone who has turned on the Labs mint switch; they can still open Mint from the DigiDollar screen. Reading the Labs switch would need the mint service inside the guide.
- **Dependency**: Spanish copy needs a fluent review before release.
