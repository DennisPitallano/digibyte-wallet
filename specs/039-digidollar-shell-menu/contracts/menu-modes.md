# UI Contract: Menu Modes (personal, shared wallet, DigiDollar)

**Feature**: [../spec.md](../spec.md) | **Data model**: [../data-model.md](../data-model.md)

The menu is one component (`Layout/NavMenu.razor`) drawn as a floating bottom bar on phones and as a side rail at 1024 px and wider. This contract fixes what it shows in each mode. Tests and reviews check against it.

## 1. Mode by address

| Address | Mode |
|---|---|
| `multisig/{id}`, `multisig/{id}/…` (not `create`, `import`, `room`, `sign-room`) | Shared wallet (spec 026, unchanged) |
| `digidollar`, `digidollar/…` | DigiDollar, if DigiDollar is visible for the active wallet; else Personal |
| anything else, including `settings/digidollar-key` | Personal |

Screens that hide the menu (`MainLayout.HiddenNavPaths`, `ShellChrome.HideNav`) keep hiding it.

## 2. DigiDollar mode

**Bar**: `<nav data-shell="digidollar" aria-label="DigiDollar navigation">`, pill tinted with the DigiDollar accent.

| # | Label | Kind | Target | `aria-current="page"` on | Badge |
|---|---|---|---|---|---|
| 1 | Overview | link | `/digidollar` | `digidollar` | none |
| 2 | Activity | link | `/digidollar/activity` | `digidollar/activity` | none |
| 3 | Scan (Paste / Scan on desktop) | button | opens the app scanner | never | none |
| 4a | Vaults (when Vaults is shown) | link | `/digidollar/vaults` | Vaults list, a vault, Redeem, Core vaults | ready-to-redeem count, "99+" cap |
| 4b | Receive (when Vaults is hidden) | link | `/digidollar/receive?from=overview` | `digidollar/receive` | none |
| 5 | More | button | opens the More list (unchanged, multisig count included) | never | as personal mode |

A screen under a place marks the place it was opened from: Mint, Send, and Receive while position 4 is Vaults mark Activity or Vaults when `from` says so, and Overview otherwise (`DdMenuPlaces.Current`). Until it is known whether position 4 is Vaults or Receive, position 4 is an empty, inert slot.

**Name tab** (above the bar; above the rail at ≥ 1024 px, as the shared wallet's):
- Content: DigiDollar mark + "DigiDollar".
- Action: navigate to `/`.
- Accessible name: "DigiDollar. Back to {active wallet name}".

**Accessible names**

| Element | English text (key) |
|---|---|
| nav | "DigiDollar navigation" (`nav.dd.label`) |
| Overview | "DigiDollar overview" (`nav.dd.overview.aria`) |
| Activity | "DigiDollar activity" (`nav.dd.activity.aria`) |
| Vaults | "Your DigiDollar vaults" (`nav.dd.vaults.aria`), plus ". 1 vault is ready to redeem" / ". {0} vaults are ready to redeem" (`nav.dd.count.ready.one` / `.other`) |
| Receive | "Receive DigiDollar" (`nav.dd.receive.aria`) |
| Name tab | "DigiDollar. Back to {0}" (`nav.dd.leave`) |
| Scan | as personal mode |

Visible labels: `nav.overview`, `nav.activity`, `nav.scan` / `nav.paste_scan`, `nav.dd.vaults` ("Vaults"), `nav.dd.receive` ("Receive"), `nav.more`, `nav.dd.name` ("DigiDollar"). Every key exists in `en.json` and `es.json`.

## 3. Scan routing in DigiDollar mode

| Scanned or pasted | Result |
|---|---|
| DigiDollar address, or `digidollar:` code, valid for this network | DigiDollar Send opens with the recipient filled in; any amount in the code is ignored. Nothing goes in the address bar. |
| DigiDollar address for another network | Same as "can't open" below (the address does not validate) |
| DGB address, `digibyte:` request, this wallet's payment link | Personal routing (DGB Send), plus the toast "Paying in DGB, so you are leaving DigiDollar." (`nav.dd.leaving_dgb`) |
| Digi-ID, room invite, multisig proposal, redeem script | Personal routing, unchanged |
| Anything else | "This wallet can't open that code…" (unchanged), nothing opens |

Personal and shared-wallet Scan behaviour does not change.

## 4. DigiDollar hub changes

- No Overview / Vaults / Activity tab strip. Each section has a visually hidden heading naming it.
- Overview's action row: Receive, Send, Mint (or the Mint teaser). No Scan.
- Addresses `/digidollar`, `/digidollar/vaults`, `/digidollar/activity` and every `?from=` back rule are unchanged.

## 5. Leaving

| Event | Result |
|---|---|
| Name tab | `/`, personal menu |
| Active wallet changes while in DigiDollar mode | `/` of the new wallet, personal menu |
| More → any row | That screen, in its own mode |
| Back on any DigiDollar screen | As spec 016 FR-039 (unchanged) |
