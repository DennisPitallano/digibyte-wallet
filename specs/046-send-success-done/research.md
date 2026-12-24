# Research: Keep the "Sent" Card Open Until Done

## Cause

`Send.razor` waits `Task.Delay(1200)` after a send, then navigates to `/?refresh=1`. A website-requested payment returns before the delay.

## Decisions

**Who navigates**: The card raises `OnDone`; `Send.razor` navigates to `/?refresh=1`, as `OnStay` does today.
*Rationale*: the card stays free of routing, and the test page can close its preview. *Rejected*: navigating inside the card.

**Focus**: As in `RequestPaidOverlay` and `FirstReceiveCelebration`: `trapFocus` on first render, focus Done, `releaseFocus` on dispose. No Escape handler (FR-004).
*Rationale*: an existing, working pattern. *Rejected*: marking the whole page `inert`.

**Focus trap on the website-payment card too**: Yes. FR-005 covers any open success card, and the trap changes none of that card's choices (FR-008). Today the keyboard can Tab into the form behind it.

**Gap in the focus trap**: From reading `trapFocus`, when the dialog itself has focus (after a click on the card), Shift+Tab is not caught and can reach the page behind. Fix it in the shared helper, which also covers the other dialogs that use it.

**Navigation bar**: Already hidden while any `.modal-overlay` is open (`app.css`), so pointer users can't leave by it. No change.

**Auto-lock**: `MainLayout.OnAutoLocked` navigates to the unlock page, which disposes the Send page and the card. After unlocking, Send opens fresh. No change needed.

**Tall card on a small screen**: `.modal-overlay` centres its content and does not scroll, so a tall card could be cut off with Done out of reach. Let the overlay scroll when it holds `.celebrate-card`, centring only while the card fits (`safe center`, with `center` as the fallback).
*Note*: the same rule also covers the other two celebration cards; check them once.

**Label**: New key `send.success.done` ("Done" / "Listo"). *Rejected*: reusing `firstreceive.done`, which ties two features' wording together.

**Held Enter key**: A keyboard user confirms a send, and focus then moves to Done. A held or repeated Enter could close the card at once. By reading `ConfirmGestureBase`, it would: confirming is a 1-second hold, and a button clicks on every repeat of Enter. So Done ignores a click that comes from a repeated key; a fresh press closes the card.
