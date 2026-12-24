# Feature Specification: Keep the "Sent" Card Open Until Done

**Feature Branch**: `feature/send-success-done`

**Created**: 2026-12-24

**Status**: Draft

**Input**: User description: "Keep the "Sent" success popup on the Send page open until the person closes it with a Done button, instead of auto-navigating to Home after 1.2 seconds. User feedback (Windows, Brave): the popup disappears too fast to read, and a new user may be anxious about what happened. Done goes to Home and refreshes as today. No countdown / auto-close. Payment-link (ReturnTo) behaviour unchanged. Button label translated in all supported languages."

## Clarifications

### Session 2026-12-24

- Q: Should the "Sent" card offer anything besides the Done button? → A: No. Done only, which goes to Home.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Read the confirmation, then close it (Priority: P1)

A person sends DGB from the Send page. The "Sent" card appears with the amount, the shortened transaction ID and, when the mascot is fully on, Baku's message. It stays on screen for as long as they want. When they have read it, they press **Done** and land on Home with an up-to-date balance and history.

**Why this priority**: This is the whole request. The card now leaves after about a second, so people can't read it and may wonder whether the payment went through.

**Independent Test**: Make a send, wait well past the old delay, confirm the card is still there, press Done, and confirm Home shows with refreshed data.

**Acceptance Scenarios**:

1. **Given** a send has just succeeded, **When** the person does nothing, **Then** the card stays on screen with no countdown and no automatic move to another page.
2. **Given** the card is showing, **When** the person presses Done, **Then** they are taken to Home and the balance and history are fetched afresh.
3. **Given** a send to several recipients, **When** the card shows, **Then** it shows the total and the number of recipients and closes the same way.
4. **Given** the payment was sent but no peer has confirmed it yet, **When** the card shows, **Then** that note is readable for as long as the card is open.
5. **Given** the card is showing, **When** a keyboard or screen reader user reaches it, **Then** Done has focus and can be activated with Enter or Space.

---

### Edge Cases

- **Payment requested by a website** (payment link with a checked return address): the card keeps its current two choices, "Return to {host}" and stay in the wallet. No Done button is added.
- **Tapping outside the card or pressing Escape**: the card stays open, so it can't be dismissed by accident.
- **Done pressed twice**: the person ends on Home once, with no error.
- **Enter held or repeated while confirming by keyboard**: the card must not close before the person has seen it.
- **A new app version is waiting**: the "Update available" banner stays out of the way until the card is closed, so it can't cover Done.
- **Wallet locks while the card is open**: the lock screen takes over as it does anywhere else, and the card does not offer a way past it.
- **Person leaves with browser Back or reloads**: the payment is already sent and appears in history. Nothing is sent again.
- **Card taller than a small phone screen** (long note and Baku message): Done can still be reached.
- **Send fails**: no success card; the current error handling is unchanged.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: After a successful send from the Send page, the success card MUST stay open until the person closes it. It MUST NOT close or move on by itself, and MUST NOT show a countdown.
- **FR-002**: When the payment was not requested by a website, the card MUST show a clearly visible **Done** button and no other action (no "View transaction" or "Send another").
- **FR-003**: Pressing Done MUST take the person to Home and refresh the balance and history, as the automatic move does today.
- **FR-004**: Done MUST be the only way to close that card from within it. Tapping outside it and pressing Escape MUST NOT close it.
- **FR-005**: While the card is open, the person MUST NOT be able to send the same payment again from the form behind it, by pointer or keyboard.
- **FR-006**: Done MUST receive keyboard focus when the card appears and MUST be announced by its label.
- **FR-007**: The button label MUST appear in every language the wallet supports (English and Spanish), following a language change like the rest of the card.
- **FR-008**: The card for a website-requested payment MUST keep its content and choices as they are today. The one change is that keyboard focus now stays inside it (FR-005).
- **FR-009**: The card's content, sound, haptic feedback, animation and reduced-motion behaviour MUST stay as they are.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: The card is still on screen 60 seconds after a successful send if the person has not acted.
- **SC-002**: One tap or key press takes the person from the card to Home.
- **SC-003**: After Done, Home shows the just-sent payment as soon as the network reports it, no later than it does today.
- **SC-004**: The person who reported the problem confirms they can now read the whole message.

## Assumptions

- A Done button was chosen over a 5-second countdown: any fixed time can be too short for a first-time user or someone using a screen reader.
- The extra tap on every send is an acceptable cost. There is no setting to restore the automatic move.
- Only the DGB Send page is in scope. Other success screens, such as DigiDollar send, mint and redeem, are unchanged.
- The card's design stays; only the button is added.
- No new data is stored and no new service is needed, so behaviour when a service is unreachable is the same as today.
