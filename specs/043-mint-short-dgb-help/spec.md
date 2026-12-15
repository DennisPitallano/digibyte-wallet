# Feature Specification: Help for Minting Without Enough DGB

**Feature Branch**: `feat/mint-short-dgb-help`

**Created**: 2026-12-16

**Status**: Draft

**Input**: User description: "Next round of DigiDollar mint UX for people who don't have enough DGB: how close the DGB is on each lock tile, Receive with the missing DGB filled in, the Next button in view on phones, and how much DGB the longest lock would need when nothing is covered. Minting stays blocked until the picked lock is covered; the one-hour trial is unchanged; text in English and Spanish."

This builds on [spec 042](../042-mint-lock-preview/spec.md) (preview every lock period without enough DGB, "Mint $X instead", "Change amount", "Minting $X"). Previewing from the last signed price while the network waits for a new one is a separate idea and is not part of this spec.

## Clarifications

### Session 2026-12-16

- Q: How much should Receive ask for when opened from the Mint notice? → A: The shortfall plus 2% for price moves, rounded up to whole DGB (FR-006).
- Q: Which Mint steps pin their main button on phones? → A: The Lock step only; Amount and Review keep today's layout (FR-008).
- Q: Where does the 10-year line show when no lock is covered? → A: In the Amount step's notice, and on the Lock step while a lock other than 10 years is picked; hidden whenever 10 years is picked, on either step (FR-011).
- Q: How does an uncovered tile show how close the DGB is? → A: Text only: "You have 40%" replaces "More DGB" in the same place and colour; no second bar (FR-001).
- Q: Does the one-hour trial's "Receive DGB" fill in its shortfall too? → A: Yes, the same way (plus 2%); the trial's amount, lock and minting rules are unchanged (FR-006, FR-015).
- Q: With no lock covered and a short lock picked, which shortfall does Receive fill in? → A: Always the picked lock's (+2%), matching the notice; to ask for less, pick a longer lock first (FR-006).
- Q: Does the 10-year line come with a button that picks the 10-year lock? → A: No, text only; the notice keeps its current buttons (FR-011).
- Q: Does the DigiDollar guide's "I don't have enough DGB to mint" answer change too? → A: Yes, it mentions the tile shares and the filled-in Receive amount; the mint demonstration is unchanged (FR-016).
- Q: How does someone get back to their mint from Receive? → A: Receive opened from the Mint notice shows a "Back to mint" link that reopens Mint with the same amount and lock, quoted afresh (FR-007a).

## User Scenarios & Testing *(mandatory)*

### User Story 1 - See how close the DGB is on every lock tile (Priority: P1)

A person whose DGB covers some lock periods only partly looks at the Lock step's tiles. Instead of a bare "More DGB" on each tile they can't afford, every such tile says how much of what it needs they already have ("You have 40%"). They can see at a glance that the 5-year lock is nearly in reach while the 30-day one is far off.

**Why this priority**: The tiles are what people compare. "More DGB" on eight of nine tiles says nothing about which lock is worth aiming for; a share does, and it needs no new screen.

**Independent Test**: With a wallet holding about half of what the 10-year lock needs for $1,000, open the Lock step and read every tile. Each tile the DGB does not cover shows its share, the shares fall as the ratio rises, and the covered tiles keep "Covered".

**Acceptance Scenarios**:

1. **Given** the Lock step with an amount the DGB covers only partly at some lock, **When** the tiles show, **Then** each uncovered tile shows "You have N%", where N is the DGB available divided by what that lock needs (its DGB to lock plus the network fee), rounded down to a whole percent.
2. **Given** a tile the DGB covers, **When** the tiles show, **Then** it keeps its "Covered" mark and shows no percentage.
3. **Given** the picked tile, **When** its own quote has arrived, **Then** its share is worked out from that quote's exact figures; the other tiles use the estimate they already show.
4. **Given** a wallet with no DGB available, **When** the tiles show, **Then** each says "You have 0%".
5. **Given** the DGB covers less than 1% of a lock, **When** that tile shows, **Then** it says "You have under 1%" rather than 0%, unless the DGB available is zero.
6. **Given** the DGB is short by less than 1% of a lock, **When** that tile shows, **Then** it says "You have 99%", never 100%, and it still counts as not covered.
7. **Given** a screen reader on a tile, **When** the tile is read, **Then** its label says the share in words ("you have 40% of the DGB it needs") in place of "needs more DGB".
8. **Given** the wallet's language is Spanish, **When** the tiles show, **Then** the share reads in Spanish.

---

### User Story 2 - Receive DGB with the missing amount filled in (Priority: P1)

A person sees on the Mint screen that they need 1,250,000 DGB more and taps "Receive DGB". The Receive page opens with a payment request for that amount already in the QR code, the copy and the share link, so they can send it to themselves from an exchange or ask someone for exactly that.

**Why this priority**: Receive DGB is the first way out the notice offers. Today it opens a bare address and the person has to remember and retype a seven-digit figure.

**Independent Test**: Make a mint short by a known amount, tap "Receive DGB" in the notice, and scan the QR code. It carries the address and the missing DGB; Copy and Share carry the same request.

**Acceptance Scenarios**:

1. **Given** a Mint notice that offers "Receive DGB" for a known shortfall, **When** the person taps it, **Then** the Receive page opens with the request panel open and the amount set to the shortfall plus 2% for price moves, rounded up to a whole DGB, and the QR code, Copy and Share carry that payment request.
2. **Given** the Receive page opened that way, **When** it shows, **Then** a short line says the amount is what the DigiDollar mint still needs, with a little extra in case the price moves, so the person knows where it came from.
3. **Given** the Receive page opened that way, **When** the person clears or changes the amount, **Then** it behaves as any request they typed; nothing is saved and the next visit to Receive starts without an amount.
4. **Given** the Receive page is opened from anywhere else (menu, home, a link without an amount), **When** it shows, **Then** it is as today, with no amount.
5. **Given** an address with an amount that is not a valid DGB amount (zero, negative, too many decimals, above the largest request, not a number), **When** the Receive page opens, **Then** the amount is ignored and the page opens as today.
6. **Given** a shortfall that is not known (no quote yet), **When** the notice offers "Receive DGB", **Then** it opens Receive with no amount, as today.
7. **Given** Receive opened from the Mint notice, **When** the person taps "Back to mint" (for example after the DGB arrived), **Then** the Mint screen opens on the Lock step with the same amount and lock picked, and fetches a fresh quote so the new DGB counts. From the one-hour trial it reopens the trial's Amount step.
8. **Given** Receive opened any other way, **When** it shows, **Then** there is no "Back to mint" link.

---

### User Story 3 - Keep the Lock step's Next button in view on a phone (Priority: P2)

On a phone, the Lock step's Next button sits below nine tiles, the figures row, the notice and the pricing explanation, so a person who picks a covered tile at the top must scroll to find it. On narrow screens the button stays at the bottom of the screen, above the menu, while the page scrolls under it, and when it can't be used it says why.

**Why this priority**: It saves a scroll for everyone who mints on a phone, but nothing is blocked without it.

**Independent Test**: On a 360 px wide screen, open the Lock step, pick a covered tile at the top, and tap Next without scrolling. Then on a real phone, check the button sits above the bottom menu and the system bar and covers no tile once scrolled to the end.

**Acceptance Scenarios**:

1. **Given** a screen narrower than 1024 px (where the bottom menu shows), **When** the Lock step shows, **Then** its Next button stays in view at the bottom of the screen, above the bottom menu and the device's system bar, while the content above scrolls under it.
2. **Given** the page is scrolled to the end, **When** the button reaches its own place, **Then** it rests there and covers nothing below it.
3. **Given** the picked lock is not covered, **When** the button shows disabled, **Then** a short reason sits with it ("Needs more DGB for this lock"), so a person who can't see the notice knows why.
4. **Given** a wider screen, **When** the Lock step shows, **Then** the button stays where it is today, at the end of the step.
5. **Given** a real phone (one iOS and one Android, in the browser and as the installed app), **When** the Lock step is checked by hand, **Then** the button is fully visible and tappable, nothing is hidden behind it at the end of the page, and the on-screen keyboard does not leave it floating mid-screen.

---

### User Story 4 - Know how far the longest lock is when nothing is covered (Priority: P2)

A person whose DGB covers no lock period at all, not even the 10-year one, sees how much DGB the 10-year lock would need and how much more that is than they have ("You'd need 2.3M DGB at 10 years, 1.8M more than you have"). They can decide between adding DGB and lowering the amount.

**Why this priority**: Today the notice states the shortfall for the picked lock (often the 30-day, the most expensive), which makes the gap look bigger than the best case. The cheapest lock's figure is the honest distance.

**Independent Test**: With a wallet that covers no lock for $10,000, enter $10,000 on the Amount step and continue. The notice names the 10-year lock's DGB and its shortfall, and they match what the 10-year tile and its own quote say on the Lock step.

**Acceptance Scenarios**:

1. **Given** an amount the DGB covers at no lock period and a lock other than 10 years picked, **When** the Amount step's shortfall notice shows, **Then** it also says how much DGB the 10-year lock would need and how much more that is than the DGB available.
2. **Given** the Lock step with no lock period covered and a lock other than 10 years picked, **When** the notice shows, **Then** it says the same line under the picked lock's shortfall.
3. **Given** the 10-year lock is picked, **When** the notice shows, **Then** the line does not repeat, since the picked lock's shortfall is already that figure.
4. **Given** at least one lock tile reads "Covered", **When** the notice shows, **Then** the line does not show (the longer-lock button already points to the covered one).
5. **Given** a figure of a million DGB or more, **When** it shows, **Then** it is written short as on the tiles ("2.3M DGB"), with the exact figure in the screen-reader text.
6. **Given** the figures, **When** compared, **Then** the 10-year figure equals the DGB the 10-year tile shows plus the network fee, and the "more than you have" figure equals that minus the DGB available.

### Edge Cases

- No quote yet, or the quote is being fetched: no percentages, no 10-year line and no amount in the Receive link; the tiles show "…" as today. No figures are invented.
- DGB available is unknown (balance still loading): tiles show neither "Covered" nor a share, as today.
- Some DGB is held by a mint or redeem not yet in a block: shares and the 10-year line use the DGB available (what a quote counts), and the notice still says to wait.
- The price or the DGB changes while on the Lock step: shares and the 10-year line follow the next quote, as the tiles and notice do today (spec 042 edge cases).
- "Mint $X instead" changes the amount: shares, the 10-year line and the Receive amount follow the new amount's quote.
- The one-hour trial has no Lock step: no tiles, no pinned Lock button and no 10-year line. Its notice's "Receive DGB" fills in its shortfall (plus 2%) like any other; the trial's amount, lock and minting rules are unchanged.
- The guide's mint demonstration has no wallet balance: it shows no shares, no 10-year line and no prefilled Receive, and its button is not pinned.
- A shortfall above the largest amount the Receive request accepts: the amount is not filled in and Receive opens as today.
- The wallet is watch-only or locked: Receive opens as it does today for that wallet, with the amount filled in where Receive can show an address. A locked wallet keeps the whole Receive address (amount and mint details) through unlocking.
- A Receive address with an amount but no valid mint details (for example a link someone shared): the amount is filled in as if typed, with no "from mint" line and no "Back to mint".

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: On the Lock step, every lock tile the DGB available does not cover MUST show the share of its need the DGB covers, as "You have N%" in place of "More DGB" (same place and colour, text only, no extra bar): DGB available divided by the tile's DGB to lock plus the network fee, rounded down to a whole percent and kept between "under 1%" and 99%. Zero DGB shows 0%.
- **FR-002**: A tile the DGB covers MUST keep its "Covered" mark and show no share. The covered/not-covered mark MUST be decided exactly as today (spec 042).
- **FR-003**: The picked tile's share MUST use its own quote's exact DGB and fee once that quote has arrived; the others MUST use the same estimate their DGB figure shows.
- **FR-004**: Each tile's accessible label MUST say the share in words in place of "needs more DGB".
- **FR-005**: The Receive page MUST accept an amount in its address and, when it is a valid DGB request amount, open with the request panel open and that amount set, as if typed. Any other amount MUST be ignored. An amount alone only fills in the panel, as typing it would; it says nothing about a mint.
- **FR-006**: "Receive DGB" in the Mint notice, for a real mint and for the one-hour trial alike, MUST open Receive with the current shortfall (the DGB still needed for the picked lock, counting the network fee) plus 2% for price moves (the margin "Mint $X instead" keeps), rounded up to a whole DGB, when that shortfall is known; otherwise with no amount. It is always the picked lock's shortfall, also when no lock is covered (not the 10-year lock's), so it matches the notice.
- **FR-007**: Receive opened with a Mint shortfall MUST say the amount is what the DigiDollar mint still needs, with a margin for price moves, and only when the address also carries valid mint details (amount and lock, or the trial). A valid amount without them MUST NOT show that line or "Back to mint". The amount MUST NOT be saved, and opening Receive any other way MUST start without one.
- **FR-007a**: Receive opened from the Mint notice MUST show a "Back to mint" link. It MUST reopen the Mint screen on the Lock step with the same amount and lock (for the one-hour trial, the trial's Amount step) and fetch a fresh quote. Receive opened any other way MUST NOT show it.
- **FR-008**: On screens narrower than 1024 px (where the bottom menu shows instead of the side rail), the Lock step's Next button MUST stay in view at the bottom of the screen above the bottom menu and system bar, and rest in its own place once the page is scrolled to it, using the same behaviour as the wallet's other pinned main buttons. Wider screens keep today's layout. The Amount and Review steps' buttons are not pinned.
- **FR-009**: While the Lock step's Next button is disabled because the picked lock is not covered, it MUST show a short reason with it.
- **FR-010**: Before release, the pinned button MUST be checked by hand on at least one real iOS phone and one real Android phone, in the browser and as the installed app (recorded in the quickstart).
- **FR-011**: When no lock period is covered, the shortfall notice on the Amount and Lock steps, while a lock other than 10 years is picked, MUST also say the DGB the 10-year lock would need and how much more that is than the DGB available.
- **FR-012**: The 10-year figure MUST equal the 10-year tile's DGB to lock plus the network fee under the same quote, and MUST NOT show when any lock tile reads "Covered" (the same test the tiles use, FR-002, without the 2% margin of the longer-lock button). It is text only and adds no button to the notice.
- **FR-013**: Figures of a million DGB or more in the new texts MUST be written short as on the tiles, with the exact figure in their accessible text.
- **FR-014**: Every new text MUST be in English and Spanish.
- **FR-015**: Minting MUST stay impossible while the picked lock is not covered, and the one-hour trial MUST behave as it does today apart from FR-006 and FR-007a.
- **FR-016**: The DigiDollar guide's "I don't have enough DGB to mint" answer MUST mention the shares on the tiles and that "Receive DGB" fills in the missing amount, in English and Spanish. The guide's mint demonstration is unchanged (it has no balance).

### Key Entities

- **Lock share**: for one lock period and the current amount, the DGB available as a whole percent of what that lock needs (DGB to lock plus fee). Shown only when not covered.
- **Mint shortfall request**: the DGB still needed for the picked lock plus 2%, rounded up to whole DGB, passed to Receive as a one-time payment request amount.
- **Longest-lock distance**: the DGB the 10-year lock needs for the current amount, and how much more than the DGB available that is.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: On the Lock step, a person can tell which uncovered lock period is closest to being covered without picking any tile.
- **SC-002**: From a short mint, a person can show a QR code for the missing DGB (plus the 2% margin) in one tap (the notice's "Receive DGB"), with no figure typed.
- **SC-003**: On a 360 px wide screen, a person can pick a covered tile and go on to Review without scrolling.
- **SC-004**: For every lock period and the 10-year line, the shares and DGB figures shown equal what the same quote gives for that lock, to the whole percent and the whole DGB.
- **SC-005**: No mint can be started with less DGB than the picked lock and fee require (unchanged from spec 042 SC-003).

## Assumptions

- "What a lock needs" counts the network fee, as the shortfall in spec 042 FR-004 does; the 2% margin "Mint $X instead" keeps for price moves is not added to the share.
- The Receive page today has a request-amount panel but takes no amount from its address; adding that is part of this spec and is not used by anything else yet.
- The wallet already has a pinned main button pattern on other screens (above the floating menu); the Lock step reuses it rather than inventing a new one.
- The phone layout is everything under 1024 px, where the wallet shows its floating bottom menu.
- The ratio meter on each tile is unchanged; the share is text.
- No new service is relied on, and sending, receiving and other wallet functions are unaffected.
