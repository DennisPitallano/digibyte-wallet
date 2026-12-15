# Feature Specification: Preview Lock Periods Without Enough DGB

**Feature Branch**: `042-mint-lock-preview`

**Created**: 2026-12-15

**Status**: Draft

**Input**: User description: "DigiDollar mint: let a user whose DGB balance isn't enough still open the Lock step, to validate and preview each lock period's computations and details and how much more DGB is needed. Minting stays blocked until a lock period is covered. Amount must still be $100 to $100,000 with a quote. The one-hour trial is unchanged."

This changes acceptance scenario 1 of User Story 8 in [spec 016](../016-digidollar-mint-redeem-service/spec.md), which keeps the Amount step's button disabled for an amount the DGB cannot cover.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - See what each lock period takes before having the DGB (Priority: P1)

A person who does not yet have enough DGB enters the DigiDollar amount they have in mind and goes on to the Lock step. They compare the lock periods: how much DGB each one locks, its collateral ratio and its unlock date. They leave knowing how much DGB to get.

**Why this priority**: Today the flow stops at the amount, so the people who most need the figures, those still deciding how much DGB to get, cannot see them.

**Independent Test**: With a wallet holding too little DGB for every lock period, enter $100, continue, and pick several lock periods. The figures show for each, and no mint can be started.

**Acceptance Scenarios**:

1. **Given** an amount in range that no lock period's requirement is covered for, **When** the price quote has arrived, **Then** the shortfall is said on the Amount step and the button reads "See lock periods" and takes the person to the Lock step.
2. **Given** the Lock step in that state, **When** it opens, **Then** every lock period shows its collateral ratio and the DGB it would lock, and each is marked as needing more DGB.
3. **Given** the Lock step, **When** the person picks a lock period the DGB does not cover, **Then** the DGB to lock, the ratio, the unlock date and how much more DGB is needed are shown for that lock period.
4. **Given** the Lock step, **When** the picked lock period is not covered, **Then** the button to Review stays disabled.
5. **Given** a wallet with no DGB at all, **When** the person enters an amount in range, **Then** they can preview the lock periods the same way.

---

### User Story 2 - Continue to mint once a lock period is covered (Priority: P2)

A person whose DGB covers some lock periods but not others reaches the Lock step, sees which ones are covered, picks one and continues as they do today.

**Why this priority**: This already works today and must keep working.

**Independent Test**: With DGB enough for a 90-day lock but not a 30-day one, continue from the Amount step and confirm a covered lock period is already picked and Review can be opened.

**Acceptance Scenarios**:

1. **Given** DGB that covers 30 days, **When** the person continues, **Then** 30 days is picked and Review can be opened.
2. **Given** DGB that covers only longer locks, **When** the person continues, **Then** the shortest covered lock period is picked.
3. **Given** the person then picks an uncovered lock period, **Then** that choice stays picked, its shortfall shows and the button to Review is disabled until a covered one is picked.
4. **Given** the picked lock period is not covered, **When** the person taps "Change amount" in the shortfall notice on the Lock step, **Then** the Amount step opens with their amount kept, so they can lower it.

---

### User Story 3 - The DigiDollar guide says the same (Priority: P2)

A person reads the DigiDollar guide before minting, or opens it from the Mint screen. What it says about not having enough DGB, and about the Amount and Lock steps, matches what the Mint screen now does. So does the Help page's "How do I mint DigiDollar?" answer.

**Why this priority**: The guide is where people go when they can't mint. If it still says the Review step shows the figures, or doesn't mention that the lock periods can be compared without enough DGB, they won't find the preview.

**Independent Test**: Open the guide's question "I don't have enough DGB to mint" and the mint demonstration's Amount and Lock captions, in English and Spanish, and check each against the Mint screen.

**Acceptance Scenarios**:

1. **Given** the guide's "I don't have enough DGB to mint" answer, **When** it is read, **Then** it says that "See lock periods" on the Amount step shows each lock period's DGB and how much more is needed for the one picked, and that minting opens once a lock period is covered. It no longer says the Review step shows these figures without enough DGB.
2. **Given** the mint demonstration's Amount step caption, **When** it is read, **Then** it says that without enough DGB you can still go on to compare the lock periods.
3. **Given** the mint demonstration's Lock step caption, **When** it is read, **Then** it says that a lock period your DGB doesn't cover is marked "More DGB", and that picking it shows how much more is needed.
4. **Given** the Help page's "How do I mint DigiDollar?" answer, **When** it is read, **Then** its lock-period step says that without enough DGB, "See lock periods" shows what each one needs.
5. **Given** the guide and Help in Spanish, **When** the same texts are read, **Then** they say the same.

---

### User Story 4 - Try your own amount in the mint demonstration (Priority: P3)

A person watching the guide's mint demonstration wants to see the figures for the amount they have in mind, not only the $100 example. On the demonstration's Amount step they type an amount or tap a preset, and the rest of the demonstration (lock periods, review, confirm and done) uses it.

**Why this priority**: It lets people check the figures for their own amount before going near a real mint, but the guide's calculator already does the arithmetic, so this is a convenience.

**Independent Test**: In the guide, open the mint demonstration, type $2,500 on the Amount step and step through to the end. Every figure follows $2,500 at the sample price, and nothing reads or touches the wallet.

**Acceptance Scenarios**:

1. **Given** the demonstration's Amount step, **When** the person taps the amount field or a preset, **Then** the demonstration pauses, and they can type any amount or pick a preset ($100, $500, $1,000, $2,500).
2. **Given** an amount from $100 to $100,000, **When** they continue, **Then** the lock period tiles, the review figures, the confirm text and the done screen all use that amount at the guide's sample price.
3. **Given** an amount outside $100 to $100,000 or left empty, **When** it is entered, **Then** the range shows as the reason, the demonstration cannot move past the Amount step, and the figures keep the last valid amount.
4. **Given** the person has entered an amount, **When** they press Replay or pick another lock period, **Then** their amount is kept.
5. **Given** the person has not touched the amount, **When** the demonstration plays, **Then** it types $100 as it does today.
6. **Given** the person entered their own amount, **When** they tap "Mint for real" at the end, **Then** the real Mint screen opens on the Amount step with that amount filled in, and the lock period is not carried over. If they did not change the amount, the Amount step opens empty as it does today.

### Edge Cases

- The amount is below $100 or above $100,000: the reason shows and the person cannot continue, as today.
- No price quote (price source unreachable or still being awaited, or the quote is being fetched): the person cannot continue, and the reason shows, as today. No figures are invented.
- DGB is short only because some is held by a mint or redeem not yet in a block: the message says to wait, and the preview is still available.
- DGB arrives or the price changes while previewing: the Lock step does not re-price by itself. The marks and the button to Review update with the next quote, which comes when the person picks a lock period (also the one already picked), taps Retry where it is offered, or opens the Mint screen again.
- The Review step is opened directly by its address without enough DGB: nothing can be sent, as today.
- The one-hour trial has no Lock step: without enough DGB it cannot continue, as today.

## Clarifications

### Session 2026-12-16

- Q: How does a person who is short on the Lock step go back to lower the amount? → A: Besides the header's Back arrow, the shortfall notice offers "Change amount", reusing the Review step's button text (User Story 2 scenario 4, FR-014).
- Q: How do we make a multi-million-DGB shortfall easier to act on? → A: Say what the missing DGB is worth in dollars at the quote's signed price (FR-015), and on the Lock step offer "Mint $X instead" with the most the DGB covers at the picked lock (FR-016). The figures row shows whole DGB from a million up so it fits a phone (FR-017).

### Session 2026-12-15

- Q: Where is how much more DGB is needed shown? → A: For the picked lock period only; the other tiles keep "More DGB" (keeps tiles readable on small phones).
- Q: When the DGB isn't enough, what does the Amount step's button say? → A: "See lock periods" when no lock period is covered; "Next" when at least one is.
- Q: Does the DigiDollar guide (help page) change too? → A: Yes: its "not enough DGB" answer and the mint demonstration's Amount and Lock captions describe the preview, in English and Spanish; planning added the Help page's "How do I mint DigiDollar?" answer (User Story 3, FR-010).
- Q: Can people type their own amount in the guide's mint demonstration? → A: Yes: the Amount step takes a typed amount or a preset, pauses the demonstration, and every later step follows it at the sample price (User Story 4, FR-011, FR-012).
- Q: When someone types their own amount in the demo and taps "Mint for real", is it filled in on the real Mint screen? → A: Yes, the amount only (not the lock period), and only if they changed it from $100 (FR-013).
- Q: Should the guide's animated mint demo also show a wallet without enough DGB? → A: No new scene: the demo has no balance, so it never shows "More DGB" (its amount became editable later, FR-011).

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: On the Amount step, a person MUST be able to continue to the Lock step when the amount is from $100 to $100,000 and has a current price quote, whether or not their DGB covers it.
- **FR-001a**: The Amount step's button MUST read "See lock periods" when no lock period is covered, and "Next" when at least one is (including when only a longer lock than 30 days is covered). It MUST switch as soon as a new quote changes which lock periods are covered.
- **FR-002**: The Amount step MUST still say when the DGB is short, and keep offering the ways to fix it: receive DGB, a longer lock where one is covered, and a lower amount where at least $100 can be afforded.
- **FR-003**: The Lock step MUST show for every lock period its length, collateral ratio, the DGB it would lock (marked as an estimate where it is one) and whether the available DGB covers it.
- **FR-004**: For the picked lock period, the Lock step MUST show the DGB to lock, the ratio, the unlock date and, when not covered, how much more DGB is needed, counting the network fee.
- **FR-005**: The step to Review and the sending of a mint MUST remain impossible while the picked lock period is not covered.
- **FR-006**: When no lock period is covered, the wallet MUST NOT change the picked lock period by itself. When only longer ones are covered, it MUST pick the shortest covered one, unless the person has picked a lock period on the Lock step since.
- **FR-007**: Messages about a shortfall MUST read correctly on the step where they appear (for example, not "on the next step" when already on the Lock step).
- **FR-008**: The shortfall figure MUST be shown for the picked lock period only; the other tiles keep their short "More DGB" mark, and picking one shows its figure.
- **FR-009**: The one-hour trial MUST behave as it does today.
- **FR-010**: The DigiDollar guide MUST describe the preview where it talks about not having enough DGB and about the mint's Amount and Lock steps (User Story 3), and on the Help page's "How do I mint DigiDollar?" answer, in every language the wallet offers (English and Spanish today). No text in the guide may still say that the figures for a short mint are seen on the Review step. No scene is added to the animated mint demonstration, which has no wallet balance and so never shows "More DGB" (its amount becomes editable, FR-011).
- **FR-011**: The mint demonstration's Amount step MUST accept a typed amount and the preset amounts, as the real Amount step does (User Story 4). Typing or tapping there MUST pause the demonstration. Every later step MUST use the entered amount at the guide's sample price. An amount outside $100 to $100,000 MUST show the range and stop the demonstration from leaving the Amount step. The entered amount MUST be kept on Replay and when a lock period is picked, and $100 stays the default.
- **FR-012**: The demonstration MUST still use only sample figures and MUST NOT read the wallet (no balance, so no "More DGB" marks), sign, send or contact the network, as spec 040 FR-008 and FR-012a require.
- **FR-013**: When the person entered their own amount in the mint demonstration, "Mint for real" MUST open the real Amount step with that amount filled in, also after the unlock screen it may pass through first (spec 040 FR-012a). With no wallet, "Mint for real" goes to the welcome screen as today and the amount is not kept (a new wallet has no DGB to mint with yet). Only the amount is carried; the lock period is not. An untouched demonstration opens the Amount step empty, as today. The real Amount step checks the amount and gets a live quote as for any typed amount.
- **FR-014**: While the picked lock period is not covered, the Lock step's shortfall notice MUST offer "Change amount" beside Receive DGB or the longer-lock button. It opens the Amount step with the amount kept. It MUST NOT show once the picked lock period is covered, or for the one-hour trial, whose amount is fixed.
- **FR-015**: While a real mint is short, the shortfall notice MUST also say what the missing DGB is worth in dollars at the quote's signed price, rounded up to the cent ("That DGB is worth about $12,625.01 at the network's price.").
- **FR-016**: On the Lock step, while the picked lock period is not covered and the DGB covers at least $100 at it, the notice MUST offer "Mint $X instead": the most the DGB covers at that lock, in whole dollars and kept 2% under for price moves. Tapping it sets that amount and quotes it on the Lock step, keeping the lock. It MUST NOT show when even $100 is out of reach.
- **FR-017**: The Lock step's "DGB to lock" figure MUST stay readable at 360 px: whole DGB from a million up (Review keeps the exact figure), breaking only before "DGB", never cut off.
- **FR-018**: The Lock step MUST show the amount being minted ("Minting $2,500") beside its title, updated when "Mint $X instead" changes it.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A person with no DGB can find the DGB needed for any of the nine lock periods, from the Mint screen, in under one minute.
- **SC-002**: For every lock period, the DGB and shortfall shown when it is picked equal what a mint at that lock period would require under the same quote.
- **SC-003**: No mint can be started with less DGB than the picked lock period and fee require.

## Assumptions

- A preview needs the same live price quote as a mint; there is no offline or made-up preview.
- "Details" means what the Lock step and its pricing explanation already show; no new calculations or screens are added.
- The Lock step's button to Review stays disabled while the picked lock period is not covered, so the fee breakdown on Review is not part of the preview. Opening Review by its address while short shows it with sending disabled (see Edge Cases).
- The preset amounts and their "More DGB" marks are unchanged.
- This extends spec 040 FR-009 (pick a lock period in the mint demonstration) to the amount as well; the Amount caption mentions that the amount can be changed.
- No new service is relied on, and sending, receiving and other wallet functions are unaffected.
