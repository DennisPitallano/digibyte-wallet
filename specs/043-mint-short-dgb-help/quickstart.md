# Quickstart: Help for Minting Without Enough DGB

## Prerequisites

- Spec 042 merged (or this branch on top of `feat/mint-lock-preview`).
- Unit tests: `dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName~MintShortHelp|FullyQualifiedName~ReceiveAmountQuery"`.
- A wallet with DGB that covers some lock for $1,000 but not the 30-day one, and a wallet that covers none for $10,000 (see the local Mint testing notes: clean origin, mainnet, oracle may wait).

## Checks

1. **Shares (US1)**: $1,000, Lock step. Uncovered tiles say "You have N%", falling as the ratio rises; covered tiles say "Covered". Pick an uncovered tile: its share follows its own quote. A screen reader reads "you have N% of the DGB it needs". Switch to Spanish.
2. **Receive (US2)**: on the short 30-day lock, tap "Receive DGB". The panel is open with the shortfall + 2% (whole DGB), the "from mint" line shows, and the QR code scans as a payment request for that amount. Change it, clear it. Open Receive from the menu: no amount, no line, no "Back to mint". Try `/receive?amount=0`, `?amount=1.123456789`, `?amount=abc`: bare Receive. Try `/receive?amount=500` (no mint details): the amount is filled in, with no "from mint" line and no "Back to mint". Lock the wallet, open the Receive address from Mint: after unlocking, the amount and "Back to mint" are still there. Repeat with a watch-only wallet.
3. **Back to mint (US2)**: from step 2 tap "Back to mint": Lock step, same amount and lock, a fresh quote. Repeat after reloading Receive, and from the one-hour trial (opens the trial's Amount step).
4. **10-year line (US4)**: $10,000 with the no-cover wallet. The Amount step's notice adds the 10-year line; on Lock it shows with 30 days picked and disappears with 10 years picked. Figures match the 10-year tile + fee. No line once a tile reads "Covered", including an amount within 2% of covering the 10-year lock.
5. **Pinned Next (US3)**: at 360 px, pick a covered tile at the top and tap Next without scrolling. With an uncovered tile the button is disabled with its reason. At 1280 px the button is in place.
6. **Real phones (FR-010)**: iOS Safari and Android Chrome, each in the browser and as the installed app: the button sits above the menu and the system bar, covers nothing at the end of the page, and stays put when the keyboard opens and closes (amount field on Amount, then Lock). Record device, OS and result here before release.
7. **Unchanged**: the guide's mint demo shows no shares; the trial's own flow is as before; nothing can be sent short.
8. **Guide (FR-016)**: "I don't have enough DGB to mint" mentions the shares and the filled-in Receive amount, in English and Spanish.

## Real-phone results

| Device / OS | Browser | Installed app | Result |
|---|---|---|---|
| | | | |
