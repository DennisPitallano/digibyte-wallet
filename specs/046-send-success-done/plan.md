# Implementation Plan: Keep the "Sent" Card Open Until Done

**Branch**: `feature/send-success-done` | **Date**: 2026-12-24 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/046-send-success-done/spec.md`

## Summary

Remove the 1.2-second delay and automatic move to Home after a send, and give the success card a **Done** button. The card follows the pattern already used by the "request paid" and "first payment" cards: a focused primary button and a focus trap. See [research.md](research.md).

## Technical Context

**Language/Version**: C# / Blazor WebAssembly, hand-written CSS in `wwwroot/css/app.css`

**Primary Dependencies**: Existing only (`domHelpers.trapFocus` / `releaseFocus`, `LocalizationService`)

**Storage**: N/A

**Testing**: Existing `tests/DigiByte.Wallet.Tests` (locale parity and locale files). There is no component test project for the web app, so the card is checked by hand ([quickstart.md](quickstart.md)).

**Target Platform**: Browser / installed PWA, desktop and mobile

**Project Type**: Web app (client only)

**Performance Goals**: N/A

**Constraints**: No change to sending, signing or broadcasting

**Scale/Scope**: One component, one page, two locale files, one CSS rule, one shared focus helper, one doc line, the animation test page

## Constitution Check

| Principle | Result |
|-----------|--------|
| I. Self-custody | Pass: no key or seed handling |
| II. In-browser cryptography | Pass: no change |
| III. Test-first for crypto and wallet logic | Pass: `DigiByte.Crypto` and `DigiByte.Wallet` are not touched |
| IV. Boundary discipline | Pass: `DigiByte.Web` only |
| V. Resilience | Pass: no new dependency |
| Documentation gate | Update `docs/PROCESS_FLOWS.md` in the same PR |
| Spec-Kit workflow | Spec and clarification done |

Re-checked after design: no violations.

## Project Structure

### Documentation (this feature)

```text
specs/046-send-success-done/
├── spec.md
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── contracts/success-card.md
└── tasks.md          # created by /speckit-tasks
```

### Source Code (repository root)

```text
src/DigiByte.Web/
├── Components/Shared/TxSuccessOverlay.razor   # Done button, OnDone, focus trap
├── Pages/Send.razor                           # remove delay and auto-navigation; handle OnDone
├── Pages/TestAnimations.razor                 # preview closes with Done, not after 3 s
└── wwwroot/
    ├── css/app.css                            # tall card can scroll
    ├── js/dom-helpers.js                      # trapFocus: Shift+Tab from the dialog itself stays inside
    └── locales/{en,es}.json                   # send.success.done
docs/PROCESS_FLOWS.md                          # "Success → navigate to /" line
```

**Structure Decision**: Change the existing files. No new component, service or project.
