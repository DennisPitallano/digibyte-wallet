---
description: "Task list for keeping the Sent card open until Done"
---

# Tasks: Keep the "Sent" Card Open Until Done

**Input**: Design documents from `specs/046-send-success-done/` (plan.md, spec.md, research.md, data-model.md, contracts/success-card.md, quickstart.md)

**Tests**: No new automated tests. None were requested and the web app has no component test project. The existing locale tests and manual checks cover the change.

**Organization**: One user story, so there are no setup or foundational tasks.

## Phase 1: User Story 1 - Read the confirmation, then close it (Priority: P1) 🎯 MVP

**Goal**: The "Sent" card stays until the person presses Done, which goes to Home with fresh data.

**Independent Test**: After a send, the card is still there 60 seconds later. Done opens Home with refreshed balance and history. A website payment still shows its own two buttons and no Done.

- [X] T001 [P] [US1] Add the key `send.success.done` next to `send.success.title` in `src/DigiByte.Web/wwwroot/locales/en.json` ("Done") and `src/DigiByte.Web/wwwroot/locales/es.json` ("Listo").
- [X] T002 [US1] In `src/DigiByte.Web/Components/Shared/TxSuccessOverlay.razor`, add `[Parameter] public EventCallback OnDone`. When `ReturnTo` is null, render a `btn-primary w-full` button after the Baku line with `data-autofocus`, `data-testid="tx-success-done"`, text `@L.T("send.success.done")`, and `@onclick="OnDone"`. Leave the `ReturnTo` buttons, content, sound, haptic and animation unchanged. Update the comment at the top of the file, which says the page moves on by itself. No Escape or backdrop-click handler, and no timer.
- [X] T003 [US1] In the same file, trap focus in both card cases, following `Components/Shared/RequestPaidOverlay.razor`: give the overlay `id` and `tabindex="-1"`; on first render call `domHelpers.trapFocus` and, for the Done case, focus the Done button; implement `IAsyncDisposable` and call `domHelpers.releaseFocus` on dispose. Wrap the JS calls in try/catch as that file does. In `src/DigiByte.Web/wwwroot/js/dom-helpers.js`, fix `trapFocus` so that Shift+Tab while the dialog itself has focus (after a click on the card) goes to the last item inside, not to the page behind: treat `document.activeElement === root` like the first item. The other dialogs that use it get the same fix.
- [X] T004 [US1] In `src/DigiByte.Web/Pages/Send.razor`, pass `OnDone="@(() => Nav.NavigateTo("/?refresh=1"))"` to `TxSuccessOverlay`. In `ConfirmSend`, remove the `if (siteReturn is not null) return;` line, `await Task.Delay(1200);`, the automatic `Nav.NavigateTo`, and their two comments, leaving the rest of the method as it is.
- [X] T005 [P] [US1] In `src/DigiByte.Web/wwwroot/css/app.css`, next to the `.modal-overlay:has(.celebrate-card)` rule, let that overlay scroll (`overflow-y: auto; overflow-x: hidden`) and centre the card only while it fits (`align-items: center;` followed by `align-items: safe center;`). Keep the medal above the card fully visible when scrolled to the top.
- [X] T006 [P] [US1] In `src/DigiByte.Web/Pages/TestAnimations.razor`, pass `OnDone="() => showSuccess = false"` to the preview and remove the 3-second delay and reset in `ShowSuccess`.

**Checkpoint**: The story works on its own.

## Phase 2: Polish

- [X] T007 [P] Update the line "Success → green checkmark animation → navigate to /" under `Send` in `docs/PROCESS_FLOWS.md`: the card stays until Done, then Home; a website payment offers return or stay.
- [X] T008 Run `dotnet build src/DigiByte.Web` and `dotnet test tests/DigiByte.Wallet.Tests`; both must pass.
- [X] T009 Follow "Layout, without spending funds" in `specs/046-send-success-done/quickstart.md`, including the first-payment card at 320 × 480.
- [ ] T010 Owner's manual check: follow "Real send" in `specs/046-send-success-done/quickstart.md`. If a held Enter closes the card at once, ignore repeated key presses on Done in `TxSuccessOverlay.razor`.

## Dependencies & Execution Order

- T002 needs the key from T001 to show text. T003 follows T002 (same file). T004 follows T002 (`OnDone`). T006 follows T002.
- T005 and T007 depend on nothing.
- T008 to T010 come after all the changes.

**Parallel**: T001, T005 and T007 can run at any time, each in its own files.

## Implementation Strategy

The one story is the whole release. Do T001 to T007, check with T008 and T009, then T010 before merging, because merging to `main` deploys live.
