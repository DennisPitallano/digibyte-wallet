# Quickstart: check the lock preview, guide texts and demo amount

**Feature**: [spec.md](spec.md) | **Contracts**: [ui-mint-preview.md](contracts/ui-mint-preview.md), [ui-guide-demo-amount.md](contracts/ui-guide-demo-amount.md)

## Automated

```powershell
dotnet test tests/DigiByte.Wallet.Tests --filter "FullyQualifiedName~DigiDollarMint|FullyQualifiedName~DigiDollarGuide"
```

Expected: all pass, including `GuideIsolationTests` and the new preview and demo-amount tests.

## By hand (testnet wallet, DigiDollar minting on)

| # | Do | Expect | Covers |
|---|---|---|---|
| 1 | Wallet with almost no DGB. Mint → enter $100 | Notice "You need X more"; button reads **See lock periods** and is enabled | FR-001, FR-001a, FR-002 |
| 2 | Tap it | Lock step on 30 days; every tile says "More DGB"; the notice gives the shortfall; the button to Review is disabled | FR-003–FR-005, FR-008 |
| 3 | Pick 10 years | Figures and shortfall change; it stays picked; the button is still disabled | FR-004, FR-006 |
| 4 | Wallet that covers 90 days but not 30, $100 | Button reads **Next**; Lock opens on 90 days, which can go to Review | US2 |
| 5 | On Lock in case 4, pick 30 days | Notice has no "on the next step"; "Use 90 days" button | FR-007 |
| 6 | Open `/digidollar/mint?step=review` while short | Review shows, slide disabled | edge case |
| 7 | Trial with too little DGB | Its button stays disabled | FR-009 |
| 8 | Guide → Questions → "I don't have enough DGB", and the mint demo's Amount and Lock captions, in English and Spanish | Mention See lock periods and More DGB; nothing says Review shows short figures | FR-010 |
| 9 | Help → DigiDollar → "How do I mint" | Mentions See lock periods | FR-010 |
| 10 | Guide mint demo: let it play | Types $100 as before | US4-5 |
| 11 | Tap the field, type 2500, step through | Pauses; tiles, review, confirm, sealing door (Obsidian) and done show $2,500 | FR-011 |
| 12 | Type 50 | Range in red; Next and later dots do nothing | FR-011 |
| 13 | Type 2500, Replay; pick another tile | Still $2,500 | FR-011 |
| 14 | At the end, Mint for real (unlocked) | Real Amount step with $2,500 filled in, 30 days | FR-013 |
| 15 | Same with the wallet locked | Unlock, then the Amount step with $2,500 | FR-013 |
| 16 | Mint for real without changing the amount | Amount step empty | FR-013 |
| 17 | 360 px wide: Amount step with "See lock periods", demo Amount field | One line, no sideways scroll | spec 040 edge case |
| 18 | Short on Lock, tap **Change amount** | Amount step with the amount kept; the button is gone once a covered lock is picked | FR-014 |
| 19 | Short on Amount or Lock | Under the DGB shortfall, "That DGB is worth about $… at the network's price." | FR-015 |
| 20 | Wallet with DGB for about $1,000, ask $5,000, Lock step | "Mint $9xx instead"; tap it → "Minting $9xx" beside the title, a covered quote, same lock, Next enabled | FR-016, FR-018 |
| 21 | 360 px wide, short wallet, Lock step | "DGB to lock" in whole DGB, wrapped only before "DGB"; no sideways scroll | FR-017 |
