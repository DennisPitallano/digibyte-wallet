# Implementation Plan: DigiDollar Menu Mode

**Branch**: `feature/039-digidollar-shell-menu` (not created yet; branch from `main`) | **Date**: 2026-12-10 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/039-digidollar-shell-menu/spec.md`

## Summary

Give DigiDollar a mode of the app's existing menu, as spec 026 did for shared wallets. On every DigiDollar screen the five positions become Overview, Activity, Scan, Vaults (Receive when Vaults is hidden) and More, with a "DigiDollar" name tab above the bar or rail that leads back to the wallet's home. The hub drops its in-page tab strip and its Scan tile, and the menu's Scan pays in DigiDollar.

Technically: `ShellContext` gains a DigiDollar kind decided from the address (one pure, tested function), `NavMenu` draws the new mode using the existing visibility, mint-switch and vault-list services, `ScanRouter` learns to recognise a DigiDollar code and hands it to DigiDollar Send in memory, and a small state service counts vaults ready to redeem. Web layer only; nothing in `DigiByte.Crypto` or `DigiByte.Wallet` changes.

## Technical Context

**Language/Version**: C# / .NET 10 (`global.json`), Blazor WebAssembly

**Primary Dependencies**: existing only: `DigiByte.Web` layout (`MainLayout`, `NavMenu`, `ShellContext`), DigiDollar services (`DigiDollarViewModel`, `DigiDollarMintSwitch`, `IDigiDollarMintService`), `ScanRouter`, `DigiDollarAddressValidator` (`DigiByte.Crypto`, read only), Tailwind + `wwwroot/css/app.css`

**Storage**: none new (reads the saved vault list already on the device)

**Testing**: xUnit in `tests/DigiByte.Wallet.Tests` (references `DigiByte.Web`): `ShellContextTests`, `ScanRouterTests`, `DdHubRoutesTests`, `LocaleFilesTests`, new `DdMenuTests`; manual run per [quickstart.md](quickstart.md)

**Target Platform**: modern mobile and desktop browsers (installed PWA on phones); bar below 1024 px, side rail from 1024 px

**Project Type**: web application (static Blazor WASM client)

**Performance Goals**: the menu switches mode in the same render as the page (no flash of the personal menu on a DigiDollar screen); no extra network call from the menu

**Constraints**: CSP unchanged; no scanned address in the URL (FR-010); every new string in `en.json` and `es.json`; WCAG: one `aria-current`, names per contract, distinguishable by more than colour

**Scale/Scope**: 9 DigiDollar routes, 1 layout component, 1 page, 2 DigiDollar components, ~14 new text keys

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Check | Status |
|---|---|---|
| I. Self-custody | No keys, seeds or passwords touched; nothing new leaves the device | Pass |
| II. In-browser cryptography | No signing or server change; address validation stays client-side | Pass |
| III. Test-first for Crypto & Wallet | No change in `DigiByte.Crypto` or `DigiByte.Wallet`. Pure logic added in `DigiByte.Web` (route map, scan parsing, ready count) still gets tests first, in `DigiByte.Wallet.Tests` | Pass |
| IV. Boundary discipline | Web only. DigiDollar code parsing moves from a component into `ScanRouter` so there is one parser; address validation stays in `DigiByte.Crypto` | Pass |
| V. Resilience | The menu reads only local state (visibility, mint switch, saved vaults); when the node is down the mode still works and Activity/Receive/leave stay reachable (spec edge case "hub cannot load") | Pass |
| Security: address handling | Scanned DigiDollar address validated with `DigiDollarAddressValidator.IsValid` before use | Pass |
| Security: CSP | No new assets or origins | Pass |
| Workflow: docs | `docs/UI_STYLE.md` (menu modes) and `docs/PROCESS_FLOWS.md` (DigiDollar navigation) updated in the same PR | Planned |

**Post-design re-check (after Phase 1)**: unchanged, all pass. No violations, so Complexity Tracking is empty.

## Project Structure

### Documentation (this feature)

```text
specs/039-digidollar-shell-menu/
├── spec.md
├── plan.md              # this file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/
│   └── menu-modes.md    # Phase 1: menu per mode, scan routing, accessible names
├── checklists/
│   └── requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks, not created here)
```

### Source Code (repository root)

```text
src/DigiByte.Web/
├── Layout/
│   ├── ShellContext.cs          # + ShellKind.DigiDollar, DdSection, IsDigiDollar, digidollar route map
│   ├── NavMenu.razor            # + DigiDollar mode: positions, name tab, Vaults count, DD scan routing, wallet-switch exit
│   └── MainLayout.razor         # InSharedWallet → HasNameTab (shared or DigiDollar)
├── Services/
│   ├── ScanRouter.cs            # + TryDigiDollarAddress (moved ExtractAddress rule)
│   ├── DdRecipientHandoff.cs      # new: in-memory one-shot handoff to DigiDollar Send
│   ├── DdMenuState.cs           # new: ready-to-redeem count from the saved vault list (+ static DdMenuCount.Ready)
│   └── DdHubRoutes.cs           # − TabAfterKey (no caller left)
├── Pages/
│   └── DigiDollar.razor         # − DdHubTabs; section headings instead of tabpanel
├── Components/DigiDollar/
│   ├── DdHubTabs.razor          # deleted
│   ├── DdActionRow.razor        # − Scan tile
│   └── DigiDollarSendForm.razor # takes DdRecipientHandoff on open; uses ScanRouter's parser
├── Program.cs                   # register DdRecipientHandoff, DdMenuState (scoped)
└── wwwroot/
    ├── css/app.css              # DigiDollar name-tab/accent modifier; − .dd-tabs*
    └── locales/en.json, es.json # nav.dd.* keys

tests/DigiByte.Wallet.Tests/
├── ShellContextTests.cs         # + DigiDollar routes and sections
├── ScanRouterTests.cs           # + DigiDollar address / URI / wrong network
├── DigiDollarMint/DdHubRoutesTests.cs   # − TabAfterKey cases
└── DigiDollarMint/DdMenuTests.cs        # new: ready count, handoff one-shot

docs/UI_STYLE.md, docs/PROCESS_FLOWS.md
```

**Structure Decision**: Single client project (`src/DigiByte.Web`) with tests in the existing `tests/DigiByte.Wallet.Tests`, which already references the web project and holds the shell and scan tests. No new project.

## Phase 0: Research

See [research.md](research.md). All decisions made; no open unknowns. Key ones: mode from the address (R1–R2), shown only when DigiDollar is visible (R3), position 4 from `ShowVaults` (R4), ready count from the saved vault list (R5), DigiDollar scan through an in-memory handoff (R6).

## Phase 1: Design

- [data-model.md](data-model.md): `ShellContext` extension, positions, ready count, scanned DigiDollar address handoff.
- [contracts/menu-modes.md](contracts/menu-modes.md): what the menu shows in each mode, accessible names and text keys, scan routing, hub changes, leaving.
- [quickstart.md](quickstart.md): automated filters and 17 manual checks mapped to the spec.

## Implementation order (for /speckit-tasks)

1. `ShellContext` + tests (US1 foundation).
2. `NavMenu` DigiDollar mode: positions, current mark, name tab, accent, padding, wallet-switch exit, moved tip hidden (US1, US2).
3. Hub: remove tab strip and Scan tile; section headings; delete `DdHubTabs`, `TabAfterKey`, `.dd-tabs*` (US1).
4. `ScanRouter.TryDigiDollarAddress` + `DdRecipientHandoff` + Send form takes it; "leaving DigiDollar" toast (US3).
5. `DdMenuState` ready count on Vaults (US4).
6. Text keys (en, es), docs, quickstart run at phone and desktop widths.

## Complexity Tracking

No constitution violations.
