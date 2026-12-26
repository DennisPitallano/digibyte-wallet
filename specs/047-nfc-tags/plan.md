# Implementation Plan: NFC Tags

**Branches**: `feature/nfc-docs`, `feature/nfc-storefront-tags`, `feature/nfc-personal-tags`, `feature/nfc-scanner` (see Delivery order) | **Date**: 2026-12-26 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/047-nfc-tags/spec.md`

## Summary

Merchants write their store's pay page link, and wallet users their payment link, to an NFC tag from Chrome on Android.
Any phone that reads tags opens the link. One shared script in `DigiByte.UI` does the tag work for both sites; the pages
behind the links, the payment link format and its checks already exist. No server, endpoint or database change.
See [research.md](research.md).

## Technical Context

**Language/Version**: C# / .NET 10, Blazor WebAssembly (wallet) and Blazor Server (DigiPay), plain JavaScript

**Primary Dependencies**: Web NFC (built into Chrome on Android); existing QRCoder and Tailwind; no new packages

**Storage**: Browser only. Wallet secure storage: one tag draft per wallet, and an optional purpose on address labels

**Testing**: xUnit (`DigiByte.Wallet.Tests`, `DigiByte.Pay.Web.Tests`), `node --test` with a fake tag reader, Playwright for
DigiPay, and real phones and tags for what no test can show

**Target Platform**: Writing and reading in the app: Chrome 89+ on Android (locking 100+). Tapping: Android, iPhone XS+

**Project Type**: Two web front ends in one repository, sharing a UI library

**Performance Goals**: write and check a tag in under 1 minute; tap to ready checkout in under 30 seconds

**Constraints**: self-hosted scripts, wallet CSP unchanged, payment details only after `#`, page must stay visible while
waiting for a tag

**Scale/Scope**: 1 shared script, 2 write panels, 1 scanner view, 1 wallet service, 1 paragraph and button on `/pay`

## Constitution Check

| Principle | Before design | After design |
|---|---|---|
| I Self-custody | Pass: a tag holds a public link only | Pass: the script writes only `https` links (and `http://localhost` for testing), and each site passes it only the store link or payment link it built |
| II In-browser cryptography | Pass: no signing or secrets | Pass |
| III Test-first for Crypto/Wallet | Triggered by `DigiByte.Wallet` | Pass: tests first, including negative paths |
| IV Boundaries | Shared script needs a home | Pass: `DigiByte.UI`, which both sites already reference |
| V Graceful degradation | Must define | Pass: copy link and steps where NFC is missing; Receive, Send and the scanner never depend on it |
| CSP | Must not relax | Pass: script served from the site itself; Web NFC needs no CSP entry |
| Address handling | Must validate | Pass: tapped content goes through `PaymentLink`/`ScanRouter` |
| Auth boundary | Not triggered | Pass: no new calls |
| Documentation | Must update | Pass: part of every release |

No violations, so no complexity tracking is needed. The scanner's new store link rule is security-relevant and must be
flagged in its pull request.

## Project Structure

### Documentation (this feature)

```text
specs/047-nfc-tags/
├── spec.md, plan.md, research.md, data-model.md, quickstart.md
├── contracts/nfc-script.md, contracts/tag-content.md, contracts/ui.md
├── checklists/requirements.md
└── tasks.md            # from /speckit-tasks
```

### Source Code (repository root)

```text
src/DigiByte.UI/wwwroot/js/nfc.js           # new: the only code that talks to the tag reader
src/DigiByte.Pay.Web/
├── Components/App.razor                    # loads the script
└── Components/Shared/                      # new StorefrontNfc.razor, placed in StorefrontPanel.razor;
                                            # Ui/ConfirmDialog.razor can bind its confirm button
src/DigiByte.Wallet/
├── Services/NfcTagService.cs               # new: tag address, draft, copies, replacement
├── Services/NfcTagSize.cs                  # new: how much room a link needs
└── Services/AddressLabelService.cs         # optional purpose on a label
src/DigiByte.Web/
├── Components/Wallet/NfcTagSheet.razor     # new, opened from Pages/Receive.razor
├── Components/Shared/QrScannerModal.razor  # tag view and store link view
├── Services/DigiPayStoreLink.cs            # new: recognises an official store link
├── Services/NfcService.cs, wwwroot/js/nfc.js   # unused today: removed
├── Pages/Pay.razor                         # how to continue in another wallet
└── wwwroot/locales/en.json, es.json
tests/DigiByte.Wallet.Tests/  tests/DigiByte.Pay.Web.Tests/  tests/DigiByte.Pay.E2E/
src/DigiByte.Pay.Web/tests/js/nfc.test.mjs  # covers the shared script
README.md, CHANGELOG.md, docs/ARCHITECTURE.md, docs/ROADMAP.md, docs/PROCESS_FLOWS.md
```

**Structure Decision**: extend the two existing sites. Browser code is shared through `DigiByte.UI`, already used by both,
rather than copied. `StorefrontNfc` is its own component because `StorefrontPanel` is already long.

## Delivery order

Each release is its own branch and pull request. Merging to `main` deploys live, so nothing is merged half-finished.

| Release | Story | Contents | Needs first |
|---|---|---|---|
| 1 | 4 | README, roadmap and architecture list NFC as planned | Nothing |
| 2 | 1 | Shared script, storefront panel, DigiPay docs | Phone checks P1 to P4 |
| 3 | 2 | Tag service, Receive sheet, `/pay` help, old NFC code removed | Phone checks P5 and P6 |
| 4 | 3 | Tag reading, store links and the network check in the scanner | Release 3, which loads the script in the wallet |

The phone checks are in [quickstart.md](quickstart.md). P1 to P4 come early in release 2, with a throwaway test page
(tasks T009), because they can change the script's flow.

## Risks

| Risk | Response |
|---|---|
| Chrome refuses to write from the "tag found" event, which is not a tap on the page | Phone check P1. Fallback: a second "Write now" tap, then hold the tag again |
| No second read while the tag stays on the phone | The check step already says to lift the tag and tap again |
| Details after `#` are lost on a platform | Phone check P5. Personal tags are not offered there (spec, Assumptions) |
| The wrong tag gets locked | The tag is read and compared again just before locking (research R4) |
| Web NFC changes or is withdrawn | One script to change; copying the link always works |
