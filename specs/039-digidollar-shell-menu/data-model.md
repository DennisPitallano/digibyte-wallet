# Data Model: DigiDollar Menu Mode

**Feature**: [spec.md](spec.md) | **Research**: [research.md](research.md)

Nothing is stored and nothing new leaves the device. Every entity below lives in memory and is worked out from the address, the saved vault list or a scanned code.

## ShellContext (extended)

Which menu a screen gets. A pure function of the base-relative address (`ShellContext.Resolve`).

| Field | Type | Rule |
|---|---|---|
| `Kind` | `ShellKind` | `Personal`, `Shared` (spec 026) or **`DigiDollar`** (new) |
| `SharedWalletId` | string? | Set only when `Kind = Shared` |
| `Section` | `SharedSection` | Shared-wallet section; `None` otherwise |
| `DdSection` | **`DdSection`** (new) | `Overview`, `Activity`, `Vaults`, `Receive` or `None`; set only when `Kind = DigiDollar`, else `None` |
| `IsShared` | bool | `Kind == Shared` |
| `IsDigiDollar` | bool (new) | `Kind == DigiDollar` |

**Validation**: an address whose first segment is `digidollar` (any case) resolves to `DigiDollar`, with the section from [research R2](research.md#r2-route--section-map). Every other address resolves as before; `settings/digidollar-key` stays `Personal`. Query and fragment are ignored.

## Menu mode shown (derived in the menu, not stored)

`DigiDollar` is shown only when `ShellContext.IsDigiDollar` **and** the active wallet's DigiDollar visibility is `Visible` (research R3). Otherwise `Personal`.

## DigiDollar menu positions (derived)

| Position | Destination | Shown when | Marked current when |
|---|---|---|---|
| 1 | Overview `/digidollar` | always | `DdSection = Overview` |
| 2 | Activity `/digidollar/activity` | always | `DdSection = Activity` |
| 3 | Scan (button) | always | never |
| 4 | Vaults `/digidollar/vaults` | `ShowVaults` | `DdSection = Vaults` |
| 4 | Receive `/digidollar/receive?from=overview` | `!ShowVaults` | `DdSection = Receive` |
| 5 | More (button) | always | never in DigiDollar mode |

**State transition**: `ShowVaults` false → true (minting switched on, or a vault found by a rescan) changes position 4 from Receive to Vaults on the next `DigiDollarMintSwitch.Changed`, with no reload. On the Vaults screen when `ShowVaults` turns false, the hub already moves the person to Overview.

## Ready-to-redeem count

| Field | Type | Rule |
|---|---|---|
| `Ready` | int ≥ 0 | Count of the active wallet's own vaults (not Core-watched) with `VaultState.Unlockable`, from the saved vault list |

Shown on position 4 only when it is Vaults and `Ready > 0`, capped at "99+" (`CountBadge.Text`). Re-read on `IDigiDollarMintService.Changed` and when the active wallet changes. Never triggers a network call.

## Scanned DigiDollar address (handoff)

What the menu's Scan carries to DigiDollar Send in DigiDollar mode, in memory and one-shot.

| Field | Type | Rule |
|---|---|---|
| `Address` | string | Passes `DigiDollarAddressValidator.IsValid` for the app's network. Taken from a bare address or a `digidollar:`-style code; any query parameters (including an amount) are ignored |

**Lifecycle**: set by the menu's Scan in DigiDollar mode → taken once by DigiDollar Send on open → cleared whether or not it was used. A reload or a new tab starts empty. Never put in the address bar, never stored.
