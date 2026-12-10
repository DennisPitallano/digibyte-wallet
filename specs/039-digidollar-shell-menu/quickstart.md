# Quickstart: Validate DigiDollar Menu Mode

**Feature**: [spec.md](spec.md) | **Contract**: [contracts/menu-modes.md](contracts/menu-modes.md)

## Prerequisites

- .NET SDK from `global.json`.
- A testnet wallet created from a recovery phrase, with some DigiDollar, so DigiDollar is visible (a watch-only wallet is used for one negative check).
- For the Vaults checks: minting on for this wallet (the labs switch, or `DigiDollar:MintEnabled` in a local appsettings override) and at least one vault; for the Receive checks, minting off and no vaults (the shipped default).

## Automated checks

```powershell
dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName~ShellContextTests|FullyQualifiedName~ScanRouterTests|FullyQualifiedName~DdMenu|FullyQualifiedName~DdHubRoutesTests|FullyQualifiedName~LocaleFilesTests"
```

Expected: all pass, including the new cases for every address in [research R2](research.md#r2-route--section-map), DigiDollar address scan (valid, wrong network, `digidollar:` code with parameters ignored, DGB address rejected), and the ready count (Unlockable own vaults only, Core-watched excluded).

Then the full suite: `dotnet build` and `dotnet test` for `tests/DigiByte.Wallet.Tests`.

## Manual run

Start the `digibyte-web` launch configuration (http://localhost:5251), unlock the test wallet, and check at a phone width (375 px) and at a desktop width (≥ 1024 px, side rail).

| # | Do | Expect (spec) |
|---|---|---|
| 1 | Home → DigiDollar card | Menu reads Overview, Activity, Scan, Vaults/Receive, More; Overview current; "DigiDollar" name tab above it (US1-1) |
| 2 | Look at the hub | No Overview/Vaults/Activity tab strip; action row is Receive, Send, Mint (FR-007, FR-012) |
| 3 | Tap Activity in the menu | DigiDollar history, Activity current (US1-2) |
| 4 | Open a vault from Vaults | Vaults current; Overview and Activity one tap away; Back returns to Vaults (US1-3, US2-2) |
| 5 | Reload on each DigiDollar screen; open one by pasting its address | Same menu, same current position (US1-4, SC-005) |
| 6 | Tap the name tab | Wallet home, personal menu (US2-1) |
| 7 | Switch wallet from a DigiDollar screen | New wallet's home, personal menu (US2-3) |
| 8 | Menu Scan / Paste: a testnet DigiDollar address, then `digidollar:<that address>?amount=5` | DigiDollar Send with the recipient filled and the amount empty both times; the address bar holds no address (US3-1) |
| 9 | Menu Scan: a DGB address | DGB Send, plus the "leaving DigiDollar" message (US3-2) |
| 10 | Menu Scan: random text | "Can't open that code", nothing opens (US3-3) |
| 11 | With 2 vaults Unlockable | Vaults shows "2" on every DigiDollar screen; screen reader reads "2 vaults are ready to redeem" (US4) |
| 12 | Minting off, no vaults | Position 4 is Receive; it is current on DigiDollar Receive |
| 13 | Switch minting on in labs while on Overview | Position 4 turns into Vaults without a reload |
| 14 | Watch-only wallet, open `/digidollar` | Personal menu (FR-004) |
| 15 | Settings → DigiDollar key | Personal menu (FR-003) |
| 16 | Switch the language to Spanish in DigiDollar mode | All menu text in Spanish, no raw keys (FR-020) |
| 17 | Keyboard and screen reader: Tab through the bar | Each position announced with the names in the contract; the current one says "current page" |
