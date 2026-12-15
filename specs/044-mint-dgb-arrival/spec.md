# Feature Specification: Mint Help After DGB Is Sent

**Feature Branch**: `feat/mint-dgb-arrival`

**Created**: 2026-12-16

**Status**: Draft

**Input**: User description: "Mint help after DGB is sent (044): (1) when the Mint screen is short only because some of the DGB has arrived but isn't confirmed yet, say so ("waiting for confirmation") instead of the full shortfall; (2) Receive opened from the Mint notice notices when the payment arrives and offers "Your DGB arrived — Back to mint"; (3) Help's "How do I mint DigiDollar?" answer mentions the tile shares and Receive DGB. Builds on spec 043 (PR #191). English and Spanish."

This builds on [spec 043](../043-mint-short-dgb-help/spec.md): "Receive DGB" in the Mint notice opens Receive with the shortfall (plus 2%) filled in, and "Back to mint" returns to the same amount and lock. Today the Mint screen counts only confirmed DGB, so a person who sends the DGB and taps "Back to mint" straight away still sees the full shortfall, with nothing saying why. Receive checks for incoming payments by itself, but says nothing on the page about the mint.

## Clarifications

### Session 2026-12-16

- Q: While DGB is waiting for a confirmation, do the lock tiles show it too? → A: Yes: an uncovered tile that confirmed plus arriving DGB would cover adds "Arriving" under its share; "Covered" and Next still wait for the confirmation (FR-004a).
- Q: When the arriving DGB confirms and the picked lock becomes covered, how does the Mint screen say so? → A: The notice briefly says "Your DGB is confirmed — you can mint now" and screen readers hear it once; no sound, vibration or automatic move to Review (FR-005a).
- Q: When the DGB asked for has fully arrived on Receive, does the page go back to the mint by itself? → A: No: the "arrived" message offers "Back to mint" as its main button and the page never moves by itself (FR-008).
- Q: Does Help's mint answer also say received DGB needs a confirmation first? → A: Yes, one sentence: received DGB counts once it has a confirmation, usually under a minute, and the Mint screen updates by itself (FR-011).
- Q: Which payments count as "your DGB arrived" on Receive? → A: Any new incoming payment to any address of this wallet, not only the address shown, since the Mint screen counts all of the wallet's DGB (FR-006).
- Q: Does the Mint notice say anything when DGB waits a long time for a confirmation? → A: Yes: after 10 minutes without one it adds "This is taking longer than usual. Check the payment with whoever sent it." (FR-002a).
- Q: Does the Mint screen watch for incoming DGB whenever the picked lock is short, or only once DGB is already waiting? → A: Whenever the notice shows a shortfall or DGB waiting for a confirmation, it checks the wallet's DGB every 15 seconds, so DGB sent while the person stays on the Mint screen shows up without leaving it (FR-005).
- Q: While DGB that would cover the picked lock is waiting for a confirmation, does the notice still offer "Mint $X instead"? → A: No: it is hidden while waiting, "Change amount" stays, and it comes back if the payment is dropped or still leaves the lock short (FR-002).

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Know that the DGB is on its way, not missing (Priority: P1)

Someone was short for a mint, received DGB (from an exchange or another wallet) and came back to the Mint screen before that payment has a confirmation. Instead of the full shortfall, the notice says the DGB has arrived and is waiting for a confirmation. When the confirmation comes, the Mint screen picks it up and prices the mint again by itself, so the person can go on without reloading.

**Why this priority**: This is the moment the spec 043 flow is most likely to confuse: the person did exactly what the screen asked, and the screen still says they are short by the same amount.

**Independent Test**: With a wallet short for a $100 mint, send it enough DGB, open the Lock step before the payment confirms, and check the notice says it is waiting for a confirmation (not "You need X DGB more"). Wait for one confirmation without touching the screen and check the lock becomes covered and Next is enabled.

**Acceptance Scenarios**:

1. **Given** the confirmed DGB is short for the picked lock, and confirmed plus incoming unconfirmed DGB covers it, **When** the Mint notice shows, **Then** it says the DGB has arrived and is waiting for a confirmation, gives the unconfirmed amount, and shows neither "Receive DGB" nor "Mint $X instead" ("Change amount" stays).
2. **Given** incoming unconfirmed DGB that still leaves the picked lock short, **When** the notice shows, **Then** it gives what is still missing after counting that DGB, plus a line saying how much is waiting for a confirmation; "Receive DGB" fills in only the part still missing (plus 2%, as in spec 043).
3. **Given** the notice is waiting for a confirmation, **When** the payment confirms, **Then** the Mint screen reads the DGB again and fetches a fresh price within 30 seconds, without the person doing anything, and the notice and tiles update; if the picked lock is now covered, the notice says "Your DGB is confirmed — you can mint now" and screen readers hear it once.
4. **Given** no incoming unconfirmed DGB, **When** the notice shows, **Then** it is exactly as in spec 043.
5. **Given** DGB is waiting for a confirmation, **When** the person looks at the lock tiles, **Then** each tile's "Covered" mark and "You have N%" still count confirmed DGB only, an uncovered tile that confirmed plus arriving DGB would cover adds "Arriving" under its share, and Next stays disabled until the picked lock is covered by confirmed DGB.

---

### User Story 2 - See on Receive that the DGB has arrived, and go back to the mint (Priority: P1)

Someone opened Receive from the Mint notice and is waiting for a payment. When it arrives, the page says so, with how much arrived against what was asked, and puts "Back to mint" right there, so they don't have to remember to go back or scroll to find the link.

**Why this priority**: Receive already watches for payments; without a word on the page, people wait on Receive after the money has arrived or leave without returning to the mint.

**Independent Test**: Open Receive from the Mint notice, send the requested DGB to the shown address, and check that within 30 seconds of the network seeing the payment the page shows "Your DGB arrived" with the amount and a "Back to mint" button that reopens the mint.

**Acceptance Scenarios**:

1. **Given** Receive was opened from the Mint notice, **When** a payment to the wallet arrives that wasn't there when the page opened (confirmed or not), **Then** a message on the page says the DGB arrived, gives the amount, and offers "Back to mint" as its main button.
2. **Given** the payments that arrived since opening add up to less than the amount asked, **When** the message shows, **Then** it says how much arrived of how much was asked ("50,000 of 164,120 DGB arrived") and still offers "Back to mint".
3. **Given** the payment hasn't confirmed yet, **When** the message shows, **Then** it says it is waiting for a confirmation, and "Back to mint" is still offered (the Mint screen explains the wait, User Story 1).
4. **Given** Receive was not opened from the Mint notice (no valid mint details in its address), **When** a payment arrives, **Then** this message does not show; the page behaves as today.
5. **Given** the message is showing, **When** it appears, **Then** screen readers hear it once, politely, without moving focus.

---

### User Story 3 - Find the same help in Help (Priority: P3)

Someone reads Help's "How do I mint DigiDollar?" answer. It mentions that each lock tile says how much of its DGB they have, that "Receive DGB" opens Receive with the missing amount filled in and a way back to the mint, and that DGB just received counts once it has a confirmation.

**Why this priority**: Help is where people look when they're stuck; spec 043 updated the DigiDollar guide but not Help.

**Independent Test**: Open Help in English and in Spanish and read the "How do I mint DigiDollar?" answer.

**Acceptance Scenarios**:

1. **Given** Help is open, **When** the person opens "How do I mint DigiDollar?", **Then** the answer mentions the shares on the lock tiles, "Receive DGB" filling in the missing amount, "Back to mint", and that received DGB counts once it has a confirmation (usually under a minute), in English and Spanish.

---

### Edge Cases

- **Outgoing unconfirmed DGB**: only incoming unconfirmed DGB counts as "on its way"; DGB the wallet is sending (spent but not confirmed) never makes the notice say DGB is arriving.
- **Unconfirmed DGB covers more than needed**: the notice still waits for the confirmation; Next stays disabled until confirmed DGB covers the picked lock (no minting from unconfirmed DGB).
- **The payment never confirms** (dropped or replaced): after 10 minutes the notice says it is taking longer than usual (FR-002a); it goes back to spec 043's shortfall once the wallet no longer sees the payment.
- **The price moves while waiting**: the fresh price after the confirmation may still leave the lock short; the notice then shows the new shortfall as in spec 043.
- **Several payments arrive on Receive**: the message adds them up and updates as more arrive.
- **The wallet locks while waiting on Receive**: unlocking returns to Receive with the same address (spec 043); payments seen before the lock count as "already there" after it, so the message shows only for payments seen after reopening.
- **A payment arrived before Receive opened**: it is not "arrived" for the message; the Mint screen already counts it (User Story 1). The same holds for a payment the wallet first sees before Receive's own first read of the wallet's history, a few seconds after it opens.
- **DGB sent while the person stays on the Mint screen** (no Receive): the Mint screen's own check picks it up within 15 seconds of the wallet seeing it (FR-005).
- **The one-hour trial**: both stories apply the same way; the trial's amount and rules are unchanged.
- **Another wallet is picked while waiting**: the Mint screen starts clean for that wallet as today, and Receive's message is for the wallet the page shows.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The Mint screen MUST know how much incoming DGB the wallet sees but has no confirmation yet, separately from its confirmed DGB.
- **FR-002**: When confirmed DGB is short for the picked lock and confirmed plus incoming unconfirmed DGB covers it, the Mint notice on the Amount and Lock steps MUST say the DGB has arrived and is waiting for a confirmation, with the unconfirmed amount, in place of the shortfall line, its dollar value and the 10-year line; it MUST NOT offer "Receive DGB" or "Mint $X instead" ("Change amount" stays). Both come back if the payment is dropped or no longer covers the lock.
- **FR-002a**: When incoming DGB has waited 10 minutes or more for a confirmation (from when the Mint screen first saw it unconfirmed in this visit; leaving the Mint screen ends the visit), the notice MUST add "This is taking longer than usual. Check the payment with whoever sent it."; it MUST go away once the DGB confirms or is no longer seen.
- **FR-003**: When incoming unconfirmed DGB leaves the picked lock still short, the notice MUST give what is still missing after counting it, plus a line with the amount waiting for a confirmation; its dollar line MUST give what that remaining amount is worth; "Receive DGB" MUST fill in that remaining amount plus 2%, rounded up to whole DGB.
- **FR-004**: Lock tiles ("Covered", "You have N%"), "Mint $X instead" (when shown, FR-002), the 10-year line's "more than you have" and whether minting is allowed MUST keep counting confirmed DGB only.
- **FR-004a**: While incoming unconfirmed DGB is shown, every lock tile that confirmed DGB doesn't cover but confirmed plus incoming unconfirmed DGB would MUST add "Arriving" under its share, in its accessible label too; it MUST NOT read "Covered".
- **FR-005**: While the Mint notice shows a shortfall or incoming unconfirmed DGB, the Mint screen MUST check the wallet's DGB again at least every 15 seconds: newly arrived unconfirmed DGB then shows as waiting for a confirmation (FR-002, FR-003), and once DGB confirms it MUST fetch a fresh price by itself; the person does not reload, leave the screen or tap anything. It MUST stop checking when the lock is covered or the person leaves the Amount and Lock steps.
- **FR-005a**: When that fresh price shows the picked lock covered, the notice MUST say "Your DGB is confirmed — you can mint now" until the person picks another lock, changes the amount or leaves the step, and screen readers MUST hear it once, politely; the screen MUST NOT play a sound, vibrate or move to Review by itself.
- **FR-006**: Receive opened with valid mint details (spec 043 FR-007a) MUST note the wallet's incoming payments when it opens, and MUST show an "arrived" message when an incoming payment to any address of the wallet that wasn't there arrives, confirmed or not; the wallet's own sends and their change never count.
- **FR-007**: The "arrived" message MUST give the DGB that arrived since the page opened; when that is less than the amount asked, it MUST say "X of Y DGB arrived"; while any of it is unconfirmed, it MUST say it is waiting for a confirmation.
- **FR-008**: The "arrived" message MUST offer "Back to mint" as its main button, going where spec 043's "Back to mint" link goes. Receive MUST NOT leave the page by itself, however much has arrived.
- **FR-009**: The "arrived" message MUST be announced once to screen readers, politely, without moving focus, and again only when the amount changes or the payment confirms.
- **FR-010**: Receive without valid mint details MUST behave as today.
- **FR-011**: Help's "How do I mint DigiDollar?" answer MUST mention the shares on the lock tiles, that "Receive DGB" opens Receive with the missing amount filled in, "Back to mint", and, in one sentence, that DGB just received counts once it has a confirmation, usually under a minute, and the Mint screen then updates by itself.
- **FR-012**: Every new text MUST be in English and Spanish.
- **FR-013**: Minting MUST stay impossible while the picked lock is not covered by confirmed DGB, and the one-hour trial MUST behave as it does today apart from FR-002, FR-003 and FR-006–FR-009.

### Key Entities

- **Incoming unconfirmed DGB**: DGB paid to the wallet that has no confirmation yet; never negative; does not include change from the wallet's own sends.
- **Arrived on Receive**: the DGB in payments to the wallet first seen after Receive opened from the Mint notice, with whether any is unconfirmed.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A person who returns to the Mint screen with enough DGB sent but not confirmed never sees "You need X DGB more" for DGB that has already arrived.
- **SC-002**: Once that DGB confirms, the Mint screen shows the lock as covered within 30 seconds, with no reload and no tap.
- **SC-003**: On Receive opened from the Mint notice, the "arrived" message shows within 30 seconds of the network seeing the payment.
- **SC-004**: From the "arrived" message, a person is back on their mint, same amount and lock, in one tap.
- **SC-005**: Help's mint answer covers the 043 tools in both languages.

## Assumptions

- "Confirmed" means at least one confirmation, the wallet's existing meaning of its confirmed balance; on DigiByte this usually takes under a minute.
- The wallet's balance already separates confirmed and unconfirmed DGB; incoming unconfirmed DGB is the unconfirmed part when it is positive.
- Receive's existing payment check (about every 15 seconds while the page is open) is what notices the payment; no new connection to the network is needed.
- The wallet's existing "payment received" notice keeps working as today; the new message is on the Receive page itself and only when opened from the Mint notice.
- Spec 043 (PR #191) is merged or merged first; this builds on its routes and texts.
- No new real-phone check is needed beyond spec 043's: nothing new is pinned or placed over the menu.
