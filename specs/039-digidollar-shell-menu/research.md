# Research: DigiDollar Menu Mode

**Feature**: [spec.md](spec.md) | **Plan**: [plan.md](plan.md) | **Date**: 2026-12-10

Technical Context has no open unknowns. Each decision below is grounded in the code as of `facd30b`.

## R1. Where the mode is decided

- **Decision**: Extend `Layout/ShellContext` with a third kind, `ShellKind.DigiDollar`, and a `DdSection` (Overview, Activity, Vaults, Receive, None). `ShellContext.Resolve(path)` stays the only place that maps an address to a mode.
- **Rationale**: Spec 026 put that decision in one pure function so the menu and the page can never disagree after a reload or a deep link (FR-002 here). It already has unit tests (`tests/DigiByte.Wallet.Tests/ShellContextTests.cs`), so the new routes get the same coverage cheaply.
- **Alternatives considered**: A flag set by each DigiDollar page on a shared service (as `ShellChrome.HideNav` does). Rejected: it is set after the page renders, so the menu would flicker from personal to DigiDollar, and a page that forgets to set it breaks FR-002.

## R2. Route → section map

| Address (base-relative) | Section | Position marked |
|---|---|---|
| `digidollar` | Overview | 1 |
| `digidollar/activity` | Activity | 2 |
| `digidollar/vaults`, `digidollar/vaults/{txid}/{vout}`, `…/redeem`, `digidollar/core-vaults` | Vaults | 4 (when position 4 is Vaults) |
| `digidollar/receive` | Receive | 4 (only when position 4 is Receive) |
| `digidollar/mint`, `digidollar/send` | None | none |
| `settings/digidollar-key` | personal mode | (unchanged) |

- **Decision**: As above. Matching is case-insensitive and ignores query and fragment, like the shared-wallet rules.
- **Rationale**: It follows the screens' own back targets (`DdHubRoutes.BackTo`; Core vaults' Back goes to `/digidollar/vaults`), so the menu and Back agree (spec FR-006, FR-008).

## R3. When DigiDollar mode is actually shown

- **Decision**: The menu shows DigiDollar mode only when `ShellContext` says DigiDollar **and** `DigiDollarViewModel.Visibility.Visible` is true for the active wallet: the same test `DigiDollarRouteGuard` uses. Otherwise the personal menu.
- **Rationale**: FR-004. It mirrors how the shared menu waits for the shared wallet's config before switching (never a mode with nothing behind it).
- **Alternatives considered**: Trusting the address alone. Rejected: on a watch-only wallet the guard turns the person away, and the menu would briefly show DigiDollar mode over a "not available" screen.

## R4. Position 4: Vaults or Receive

- **Decision**: `DigiDollarMintSwitch.ShowVaults` decides (true → Vaults, false → Receive). Until `MintSwitch.Known`, position 4 renders as Receive without a current mark only if `ShowVaults` is false; the hub already waits for `Known` before drawing tabs, and the menu re-renders on `MintSwitch.Changed`.
- **Rationale**: The same switch the hub uses for its Vaults tab (spec 016 FR-035), so the menu and hub never disagree (clarification Q2). `Changed` covers "Vaults appear while open" without a reload.

## R5. Ready-to-redeem count

- **Decision**: A small scoped `DdMenuState` service holds the number of the active wallet's own vaults in `VaultState.Unlockable`, read from `IDigiDollarMintService.GetVaultsAsync` (the saved list, no network call) and re-read on `IDigiDollarMintService.Changed`. The pure counting rule (`DdMenuCount.Ready(VaultList)`) is a static function with unit tests. Core-watched vaults are excluded, as the hub's `ready` list excludes them (they cannot be redeemed here).
- **Rationale**: FR-017 asks for the same number as the hub's "ready to redeem" pill (`ready = vaults.Where(State == Unlockable)` in `Pages/DigiDollar.razor`). `DdReminders.Due` is not that number: reminders can be dismissed.
- **Alternatives considered**: Reading the hub's in-page list. Rejected: the menu must show the count on screens where the hub is not loaded (a vault's screen, Mint).

## R6. Scan in DigiDollar mode

- **Decision**: Add `ScanRouter.TryDigiDollarAddress(data, network, out string address)`: it accepts a bare DigiDollar address or a `digidollar:`-style URI (same rule as `DigiDollarSendForm.ExtractAddress`, moved into `ScanRouter` so there is one parser), and validates with `DigiDollarAddressValidator.IsValid` for the app's network. Query parameters (an amount or anything else) are ignored: the wallet defines no DigiDollar payment request format (DigiDollar Receive's QR code is the bare address), so the amount is always entered by the person (spec FR-010). The menu hands the address to DigiDollar Send through a new in-memory, one-shot `DdRecipientHandoff` (holds only the address; same one-shot, never-stored rules as `PaymentHandoff`) and opens `/digidollar/send?from=…&scanned=n`.
  - In DigiDollar mode: DigiDollar payment → DigiDollar Send. Otherwise the personal routing runs unchanged; when that routing opens DGB Send, a toast says "Paying in DGB, so you are leaving DigiDollar." (FR-011).
  - In personal and shared modes: unchanged (a DigiDollar address there stays "can't open that code", as today; see follow-ups).
- **Rationale**: FR-010 forbids putting the address in the address bar; `PaymentHandoff` already established the in-memory pattern for this (spec 030 FR-021, spec 032 FR-001). One parser avoids two places disagreeing about what a DigiDollar code is (constitution IV).
- **Alternatives considered**: Reusing `PaymentHandoff`. Rejected: it carries `PaymentLinkData` (a DGB address and DGB amount) and is keyed by shared wallet; overloading it would let a DGB payment reach DigiDollar Send. Passing `?to=` in the URL. Rejected by FR-010. Reading an `amount` parameter: rejected for now, as no producer of such a code exists and an invented format would need its own spec.

## R7. The hub without its tab strip

- **Decision**: Remove `<DdHubTabs>` from `Pages/DigiDollar.razor`; replace the `role="tabpanel"` wrapper with a plain section labelled by a visually hidden heading per section ("Overview", "Vaults", "Activity"), so screen readers still announce where they are. Delete `Components/DigiDollar/DdHubTabs.razor`, its `.dd-tabs*` styles, and `DdHubRoutes.TabAfterKey` with its tests (no other caller). The three routes and `DdHubRoutes.PageKey` stay, so switching sections still keeps the page instance (no reload of data).
- **Rationale**: FR-007. A tabpanel with no tablist is invalid ARIA.

## R8. Overview action row

- **Decision**: Remove the Scan tile from `Components/DigiDollar/DdActionRow.razor`; Receive, Send and Mint (or its teaser) stay. The `scan=1` query on DigiDollar Send stays: after this change nothing in the app links to it, but a saved link or a history entry still opens Send with its scanner. The send form's own scan button is unchanged.
- **Rationale**: Clarification Q3 (FR-012).

## R9. Name tab and look

- **Decision**: Reuse the shared wallet's name-tab markup and styles (`.nav-shared-tab`, including its wide-screen placement above the rail) with a DigiDollar modifier class: the DigiDollar mark (`DigiDollarLogo` at 14 px) and the word "DigiDollar". The bar gets `data-shell="digidollar"` and the DigiDollar accent for its pill. Tapping the tab navigates to `/`. Its accessible name: "DigiDollar. Back to {wallet name}".
- **Rationale**: FR-013, FR-014, FR-018. One visual language for "inside something". The mark plus the word make the mode distinguishable without colour.
- **Alternatives considered**: Opening the shared-wallet switcher. Rejected: it has one useful row ("Back to wallet"); a direct tap is faster (spec "Recommended direction").

## R10. Layout padding, wallet switch, moved tip

- **Decision**: `MainLayout`'s `InSharedWallet` becomes `HasNameTab` (`ShellContext` is Shared or DigiDollar), keeping `main-with-shared-nav` padding for both. `NavMenu.OnStateChanged` navigates to `/` when the active wallet changes in DigiDollar mode too (FR-015). The one-time "moved" tip shows only in personal mode.
- **Rationale**: Matches spec 026's handling exactly; padding when DigiDollar mode is withheld (R3) only adds a little space under the "not available" screen, which is harmless.

## R11. Native mobile apps

- **Decision**: No separate work. This repository has no native project: phones run the same `DigiByte.Web` app (installed PWA), so FR-019 holds by construction. If native shells elsewhere host this web app, they render the same menu.

## R12. Text

- **Decision**: New keys under `nav.dd.*` in `wwwroot/locales/en.json` and `es.json` (labels, aria labels, count text, the "leaving DigiDollar" toast). `LocaleFilesTests` already fails on a missing key. `NavMenu.T()` already falls back to English, so a raw key never shows (FR-020). Spanish money-related wording follows the native-speaker review rule in `docs/ARCHITECTURE.md`.

## Follow-ups noted (out of this spec's scope)

- Scanning a DigiDollar address from the personal menu still says "can't open that code". Routing it to DigiDollar Send would be a natural next step, but the spec keeps personal-mode Scan unchanged.
