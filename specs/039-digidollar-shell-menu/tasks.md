---

description: "Task list for DigiDollar Menu Mode"
---

# Tasks: DigiDollar Menu Mode

**Input**: Design documents from `specs/039-digidollar-shell-menu/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/menu-modes.md](contracts/menu-modes.md), [quickstart.md](quickstart.md)

**Tests**: Included for the pure logic only (route map, DigiDollar address scan, handoff, ready count), as plan.md's Constitution Check commits to (Principle III spirit; tests in `tests/DigiByte.Wallet.Tests`, which references `DigiByte.Web`). Write each test task first and see it fail. Menu rendering is checked by the manual run in quickstart.md.

**Organization**: Tasks are grouped by user story so each story can be built and checked on its own.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: The user story the task belongs to (US1 to US4 in spec.md)

## Path Conventions

Single client project: `src/DigiByte.Web/`, tests in `tests/DigiByte.Wallet.Tests/`, text in `src/DigiByte.Web/wwwroot/locales/{en,es}.json`.

---

## Phase 1: Setup

**Purpose**: Know the starting point is green.

- [X] T001 Create `feature/039-digidollar-shell-menu` from an up-to-date `main` (constitution: branches follow `feature/<slug>`), then run `dotnet build src/DigiByte.Web/DigiByte.Web.csproj` and `dotnet test tests/DigiByte.Wallet.Tests` on the current branch and note any failures that existed before this feature (so later failures can be told apart)

---

## Phase 2: Foundational (blocks every story)

**Purpose**: The one place that decides "this screen is a DigiDollar screen" (research R1, R2; data-model `ShellContext`).

- [X] T002 Add DigiDollar cases to `tests/DigiByte.Wallet.Tests/ShellContextTests.cs`: `digidollar` → Kind DigiDollar, DdSection Overview; `digidollar/activity` → Activity; `digidollar/vaults`, `digidollar/vaults/{64-hex}/0`, `digidollar/vaults/{64-hex}/0/redeem?from=overview`, `digidollar/core-vaults` → Vaults; `digidollar/receive?from=vaults` → Receive; `digidollar/mint`, `digidollar/send?scan=1` → None; `DigiDollar/Activity` (mixed case) → Activity; `settings/digidollar-key` → Personal; existing multisig cases unchanged and `DdSection` is `None` for them. Run and see them fail
- [X] T003 In `src/DigiByte.Web/Layout/ShellContext.cs` add `ShellKind.DigiDollar`, a `DdSection` enum (`None`, `Overview`, `Activity`, `Vaults`, `Receive`), a `DdSection` property on the record (default `None`, so existing constructor calls still compile), `IsDigiDollar`, and the `digidollar` branch in `Resolve` per research R2 ("Matching is case-insensitive and ignores query and fragment"). Update the doc comment to name spec 039. Make T002 pass

**Checkpoint**: `ShellContext.Resolve` gives the right mode and section for every address in research R2.

---

## Phase 3: User Story 1 - The menu knows I am in DigiDollar (Priority: P1) 🎯 MVP

**Goal**: On every DigiDollar screen the menu shows Overview, Activity, Scan, Vaults or Receive, More, with exactly one position marked current, and the hub loses its in-page tab strip.

**Independent Test**: quickstart.md manual checks 1, 2 (tab strip part), 3, 4, 5, 12, 13, 14, 15 at 375 px and ≥ 1024 px.

- [X] T004 [P] [US1] Add text keys to `src/DigiByte.Web/wwwroot/locales/en.json` and `src/DigiByte.Web/wwwroot/locales/es.json`: `nav.dd.label` ("DigiDollar navigation"), `nav.dd.overview.aria` ("DigiDollar overview"), `nav.dd.activity.aria` ("DigiDollar activity"), `nav.dd.vaults` ("Vaults"), `nav.dd.vaults.aria` ("Your DigiDollar vaults"), `nav.dd.receive` ("Receive"), `nav.dd.receive.aria` ("Receive DigiDollar"), with Spanish equivalents (contracts/menu-modes.md §2)
- [X] T005 [US1] In `src/DigiByte.Web/Layout/NavMenu.razor` inject `DigiDollarViewModel` and `DigiDollarMintSwitch`; add `private bool DigiDollar => Context.IsDigiDollar && Dd.Visibility.Visible && !Shared` (research R3); subscribe to `Dd.Changed` and `MintSwitch.Changed` (and unsubscribe in `Dispose`) and call `MintSwitch.RefreshAsync()` once when entering DigiDollar mode if `!MintSwitch.Known`
- [X] T006 [US1] In `src/DigiByte.Web/Layout/NavMenu.razor` render DigiDollar mode: positions 1 and 2 as links to `/digidollar` and `/digidollar/activity` with `nav.overview` / `nav.activity` labels and the `nav.dd.*.aria` names; Scan unchanged in position 3; position 4 a link to `/digidollar/vaults` ("Vaults", shield icon) when `MintSwitch.ShowVaults`, else to `/digidollar/receive?from=overview` ("Receive", receive icon) (research R4); More unchanged. Set `data-shell="digidollar"`, `aria-label` from `nav.dd.label`, and a DigiDollar accent for `--nav-accent`. Add any missing icons to `src/DigiByte.Web/Layout/NavIcons.cs`
- [X] T007 [US1] In `src/DigiByte.Web/Layout/NavMenu.razor` extend `ActiveIndex` for DigiDollar mode per data-model "DigiDollar menu positions": Overview → 0, Activity → 1, Vaults → 3 only when position 4 is Vaults, Receive → 3 only when position 4 is Receive, otherwise −1 (Mint, Send mark none; More is never current in this mode). Hide the one-time moved tip unless in personal mode
- [X] T008 [US1] In `src/DigiByte.Web/Pages/DigiDollar.razor` remove `<DdHubTabs …/>` and the `role="tabpanel"` / `aria-labelledby` wrapper attributes; give each section a visually hidden `<h3 class="sr-only">` (the page title is already the `h2`) with `dd.hub.tab.overview` / `dd.hub.tab.vaults` / `dd.hub.tab.activity` (research R7). Keep the three `@page` routes, the `Tab == "vaults" && !ShowVaults → overview` fallback and the `@key` behaviour
- [X] T009 [P] [US1] Delete `src/DigiByte.Web/Components/DigiDollar/DdHubTabs.razor`; remove `.dd-tabs`, `.dd-tabs-thumb`, `.dd-tab`, `.dd-tab-icon` rules (including the reduced-motion and forced-colors lines) from `src/DigiByte.Web/wwwroot/css/app.css`; remove the `dd.hub.tabs` key from both locale files if nothing else uses it
- [X] T010 [P] [US1] Remove `DdHubRoutes.TabAfterKey` from `src/DigiByte.Web/Services/DdHubRoutes.cs` and its test cases from `tests/DigiByte.Wallet.Tests/DigiDollarMint/DdHubRoutesTests.cs` (no other caller; checked with grep)

**Checkpoint**: US1 can be tested on its own: the DigiDollar menu shows and marks the right position. Position 1 is now Overview, so until US2 lands the only ways out are More and the browser's Back: ship US1 and US2 together.

---

## Phase 4: User Story 2 - Leave and come back without losing my place (Priority: P1)

**Goal**: A "DigiDollar" name tab above the bar or rail leads home in one tap; a wallet switch ends the mode.

**Independent Test**: quickstart.md manual checks 6, 7, and Back in check 4.

- [X] T011 [P] [US2] Add `nav.dd.name` ("DigiDollar") and `nav.dd.leave` ("DigiDollar. Back to {0}") with Spanish equivalents to `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json`
- [X] T012 [US2] In `src/DigiByte.Web/Layout/NavMenu.razor` render the name tab in DigiDollar mode: a `<button class="nav-shared-tab nav-dd-tab" data-testid="nav-dd-tab">` with `<DigiDollarLogo Size="14" />` and `nav.dd.name`, `aria-label` = `nav.dd.leave` formatted with `WalletService.ActiveWallet?.Name`, and `@onclick` → `Nav.NavigateTo("/")` (research R9; contracts §2 "Name tab")
- [X] T013 [P] [US2] In `src/DigiByte.Web/wwwroot/css/app.css` add the `.nav-dd-tab` modifier (DigiDollar accent for the text and border, logo sized like the shared tab's icon); reuse the `.nav-shared-tab` placement rules so it sits above the rail at ≥ 1024 px
- [X] T014 [US2] In `src/DigiByte.Web/Layout/MainLayout.razor` rename `InSharedWallet` to `HasNameTab` and make it true for `ShellContext` Shared or DigiDollar, so `main-with-shared-nav` padding applies under the DigiDollar name tab too (research R10)
- [X] T015 [US2] In `src/DigiByte.Web/Layout/NavMenu.razor` `OnStateChanged`, navigate to `/` when the active wallet changes and `Context.IsShared || Context.IsDigiDollar` (FR-015)

**Checkpoint**: US1 + US2 are the MVP: the full menu mode, entered from the Home card and left in one tap.

---

## Phase 5: User Story 3 - Scan pays in the right currency (Priority: P2)

**Goal**: In DigiDollar mode the menu's Scan opens DigiDollar Send for a DigiDollar code, warns when a DGB code leaves DigiDollar, and the Overview's own Scan tile goes (clarification Q3).

**Independent Test**: quickstart.md manual checks 2 (action row), 8, 9, 10; `ScanRouterTests` and `DdMenuTests` handoff cases.

- [X] T016 [P] [US3] Add tests to `tests/DigiByte.Wallet.Tests/ScanRouterTests.cs` for `ScanRouter.TryDigiDollarAddress(data, network, out string address)`: a valid testnet DigiDollar address on testnet → true with that address; the same address on mainnet → false; `digidollar:<addr>` and `digidollar:<addr>?amount=5&label=x` → true with just the address ("any query parameters (including an amount) are ignored"); surrounding whitespace trimmed; a DGB address → false; a `digibyte:` URI → false; empty → false. Move the existing `DigiDollarSendForm.ExtractAddress` cases (if any) here. See them fail
- [X] T017 [P] [US3] Create `tests/DigiByte.Wallet.Tests/DigiDollarMint/DdMenuTests.cs` with `DdRecipientHandoff` tests: `Take()` returns what `Set()` held once, then null; a second `Set()` replaces the first; `Take()` on an empty handoff returns null. See them fail
- [X] T018 [US3] In `src/DigiByte.Web/Services/ScanRouter.cs` add `TryDigiDollarAddress`, moving the address-extraction rule from `DigiDollarSendForm.ExtractAddress` (bare address or `digidollar:`-style URI) and validating with `DigiDollarAddressValidator.IsValid(address, network)`. Make T016 pass
- [X] T019 [US3] Create `src/DigiByte.Web/Services/DdRecipientHandoff.cs` (in-memory, one-shot, never stored or put in a URL; modelled on `PaymentHandoff`) and register it as scoped in `src/DigiByte.Web/Program.cs`. Make T017 pass
- [X] T020 [US3] In `src/DigiByte.Web/Components/DigiDollar/DigiDollarSendForm.razor` use `ScanRouter`'s parser in place of `ExtractAddress` (delete it), and on initialise `Take()` from `DdRecipientHandoff`: fill the recipient (leave the amount empty) and run the check immediately. Also re-take when the address's `scanned=` counter changes while Send is open
- [X] T021 [P] [US3] Add `nav.dd.leaving_dgb` ("Paying in DGB, so you are leaving DigiDollar.") with Spanish to `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json`
- [X] T022 [US3] In `src/DigiByte.Web/Layout/NavMenu.razor` `OnScannedAsync`: when in DigiDollar mode, try `ScanRouter.TryDigiDollarAddress` first with `AppState.NetworkMode`; on success `DdRecipientHandoff.Set(...)` and navigate to `/digidollar/send?from=overview&scanned={++scanCount}`. When in DigiDollar mode and the code is a DGB payment, show `nav.dd.leaving_dgb` with `Notifications.Info` before the existing personal routing. All other codes route exactly as in personal mode (contracts §3)
- [X] T023 [US3] In `src/DigiByte.Web/Components/DigiDollar/DdActionRow.razor` remove the Scan tile (`/digidollar/send?scan=1…`); keep Receive, Send and Mint or its teaser. Leave `scan=1` handling in `DigiDollarSendForm.razor` in place (research R8)

**Checkpoint**: Scanning from the menu in DigiDollar mode never opens DGB Send for a DigiDollar code.

---

## Phase 6: User Story 4 - See ready vaults from the menu (Priority: P3)

**Goal**: The Vaults position shows how many vaults are ready to redeem, on every DigiDollar screen.

**Independent Test**: quickstart.md manual check 11; `DdMenuTests` count cases.

- [X] T024 [P] [US4] Add count tests to `tests/DigiByte.Wallet.Tests/DigiDollarMint/DdMenuTests.cs` for `DdMenuCount.Ready(VaultList)`: counts own vaults with `VaultState.Unlockable` only; Open, Pending, RedeemPending, Redeemed, Expired not counted; Core-watched vaults excluded; empty list → 0. See them fail
- [X] T025 [US4] Create `src/DigiByte.Web/Services/DdMenuState.cs` with static `DdMenuCount.Ready(VaultList)` and a scoped `DdMenuState` that reads `IDigiDollarMintService.GetVaultsAsync` (the saved list; "Never triggers a network call"), re-reads on `IDigiDollarMintService.Changed`, exposes `Ready` and a `Changed` event; register it in `src/DigiByte.Web/Program.cs`. Make T024 pass
- [X] T026 [P] [US4] Add `nav.dd.count.ready.one` ("1 vault is ready to redeem") and `nav.dd.count.ready.other` ("{0} vaults are ready to redeem") with Spanish to `src/DigiByte.Web/wwwroot/locales/en.json` and `es.json`
- [X] T027 [US4] In `src/DigiByte.Web/Layout/NavMenu.razor` inject `DdMenuState`, load it on entering DigiDollar mode and when the active wallet changes, re-render on its `Changed`, and when position 4 is Vaults and `Ready > 0` show `<span class="nav-badge-count" data-testid="nav-vaults-count">@CountBadge.Text(Ready)</span>` ("capped at \"99+\"") and append the count text to the Vaults `aria-label`

**Checkpoint**: All four stories work together.

---

## Phase 7: Polish & Cross-Cutting

- [X] T028 [P] Document the three menu modes (personal, shared wallet, DigiDollar) and the name-tab rule in `docs/UI_STYLE.md`, and DigiDollar navigation (enter from Home card, menu positions, leave by name tab) in `docs/PROCESS_FLOWS.md`
- [X] T029 [P] Add an Unreleased entry for the DigiDollar menu mode to `CHANGELOG.md`
- [X] T030 Run `dotnet build` and `dotnet test tests/DigiByte.Wallet.Tests` (including `LocaleFilesTests` for en/es parity) and fix any failure introduced by this feature
- [X] T031 Run quickstart.md checks 1–17 with the `digibyte-web` launch configuration at 375 px and at ≥ 1024 px, in light and dark, and with a screen reader for check 17; record anything that fails against spec.md before calling the feature done
  - Run 2026-12-10 against the home node API (mainnet), with a throwaway wallet, at 375 px and on the wide rail. Passed: menu mode and labels, current place on Overview / Activity / Vaults (none on Receive and Send), Receive in position 4 with minting off and Vaults after turning labs minting on, the hub with no tab strip and no Scan tile (hidden heading present), the name tab back to Home by mouse and keyboard, Scan of a `digidollar:` code with an amount (DigiDollar Send with the recipient only, nothing in the URL, empty again after Back), Scan of a DGB request (DGB Send, "leaving DigiDollar" note, personal menu), light and dark, Spanish.
  - Found and fixed: the menu's Paste / Scan panel refused a typed or pasted DigiDollar code before the menu could route it (`ScanHandOff` now accepts one in DigiDollar mode).
  - Not run: the Vaults count with a ready vault (this wallet has none; the rule is unit-tested), a real screen reader (accessible names checked in the accessibility tree instead), and check 7. No DigiDollar screen has a wallet switcher, and locking returns to Home, so a wallet switch can't start from a DigiDollar screen today; the guard only covers that case if a switcher is added later.
- [X] T032 Mark the new Spanish strings for native-speaker review in `specs/028-spanish-language-option/translation-review.md` (money-related wording rule in `docs/ARCHITECTURE.md`)

---

## Dependencies & Execution Order

### Phase dependencies

- Setup (T001) → Foundational (T002–T003) → user stories.
- US1 (T004–T010) depends only on Foundational.
- US2 (T011–T015) depends on Foundational and on T005–T006 (the DigiDollar branch of the menu exists to hang the name tab on). Ship it together with US1: US1 alone has no one-tap way out.
- US3 (T016–T023) depends on Foundational and T005 (the `DigiDollar` mode flag). T023 (removing the hub's Scan tile) must ship with T022, never before it.
- US4 (T024–T027) depends on Foundational and T006 (position 4 exists).
- Polish after the stories being shipped.

### Within each story

- Test tasks first, see them fail, then implementation.
- Locale tasks are [P] with code tasks but must land in the same change (LocaleFilesTests).
- `NavMenu.razor` tasks (T005–T007, T012, T015, T022, T027) touch one file: do them in order, not in parallel.

### Parallel opportunities

- T009 and T010 alongside T008.
- T011, T013 alongside T012.
- T016, T017, T021 together at the start of US3.
- T024 and T026 together at the start of US4.
- Once T005–T006 are in, US3's T016–T021 and US4's T024–T026 can proceed in parallel (different files); their `NavMenu.razor` tasks (T022, T027) then go one after the other.
- T028, T029 together.

### Parallel example: User Story 3

```text
T016 ScanRouterTests DigiDollar cases     (tests/DigiByte.Wallet.Tests/ScanRouterTests.cs)
T017 DdRecipientHandoff tests               (tests/DigiByte.Wallet.Tests/DigiDollarMint/DdMenuTests.cs)
T021 nav.dd.leaving_dgb text              (wwwroot/locales/en.json, es.json)
```

---

## Implementation Strategy

### MVP (US1 + US2)

1. T001–T003.
2. US1 (T004–T010) and US2 (T011–T015).
3. Stop and run quickstart checks 1–7, 12–15. This already removes the duplicate Activity, marks where you are, and gives a one-tap way out.

### Incremental delivery

1. MVP as above.
2. US3: DigiDollar-aware Scan and the action row without Scan (checks 2, 8–10).
3. US4: ready-to-redeem count (check 11).
4. Polish (T028–T032).

---

## Notes

- Commit locally after each phase; do not push until asked.
- No change in `DigiByte.Crypto` or `DigiByte.Wallet`; `DigiDollarAddressValidator` is only called.
- Nothing new is stored and nothing new leaves the device.
