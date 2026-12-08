# Contract: screens, routes and the minting switch

The visual reference is the design canvas "DigiDollar UI/UX revamp" (https://claude.ai/artifact/MjkgpLuqi4u15JdxfXoUuX). All screens use `docs/UI_STYLE.md` classes and work in both themes, at 360 px to desktop widths, in English and Spanish.

## Routes

| Route | Screen | Behind the switch? |
|---|---|---|
| `/digidollar` | Hub, Overview tab | No (FR-035) |
| `/digidollar/vaults` | Hub, Vaults tab | Shown when `ShowVaults` (data-model.md) |
| `/digidollar/activity` | Hub, Activity tab (history + CSV export) | No |
| `/digidollar/receive`, `/digidollar/send` | unchanged pages, reached from the action row | No |
| `/digidollar/mint` | Mint: Amount → Lock → Review (the step kept in `?step=`), then sealing and done | Yes; redirects to `/digidollar` when off |
| `/digidollar/mint?trial=1` | The 1-hour trial vault (tier 0), with its cost stated first | Yes |
| `/digidollar/vaults/{txid}/{vout}` | Vault detail | Shown when `ShowVaults` |
| `/digidollar/vaults/{txid}/{vout}/redeem` | Redeem: review → opening → done | Shown when `ShowVaults` |

Tabs change the URL, so the browser's back keeps the tab (FR-039). The mint steps use `?step=amount|lock|review`, so back moves one step. The sealing and opening screens replace their history entry, so back can't re-send.

## The minting switch

- **Release setting.** `wwwroot/appsettings.json`: `"DigiDollar": { "ViewEnabled": …, "SendEnabled": …, "OracleEnabled": …, "MintEnabled": false }`.
- **Labs toggle.** Tapping the version badge on Settings 7 times within 3 seconds opens `LabsSheet` (no visible entry otherwise). The sheet has one toggle, "DigiDollar minting (beta)", with the warning "Minting locks real DGB, for as long as you choose." Turning it on needs `SlideToConfirm`. It is stored per wallet as `DigiDollarState.LabsMintEnabled`. The sheet also says when the release setting is already on.
- **Effect.** `IsMintOn` shows the Mint action, "Open a new vault" and the routes above. With it off, the mint teaser stays as today. Vaults and Redeem stay reachable whenever the wallet has any vault or attempt.

## Components and their states

| Component | States | Reduced motion |
|---|---|---|
| `DdNodeChip` | online · syncing · offline | the syncing pulse stops |
| `DdVaultDoor` (size, state, progress) | one look per vault state (data-model.md): Pending → confirming · Open → locked · Unlockable → ready · RedeemPending → opening · Redeemed → redeemed · Expired → expired; plus a closing animation used only on the sealing screen | the end state at once |
| `DdQuoteRing` | fresh (blue) · under 30 s (amber) · under 12 s (red) · expired; announced at most every 15 s | the ring updates without animating |
| `DdSealingSteps` | signed → sent → waiting for a block → sealed | ticks without the pulse |
| `DdSkeleton` | shimmer placeholders matching the final layout | static grey |
| `DdCoinBurst` | the success burst | not shown |

## Accessibility

- Tabs use `role="tablist"`, with `aria-selected` on each tab.
- Tier tiles and the reminder toggle use `aria-pressed` and `role="switch"` respectively, with values written as `"true"`/`"false"`, never bare booleans.
- Every door has a text label, for example "Vault, $1,000, unlocks in 137 days".
- Touch targets are at least 44 px, and text contrast is at least 4.5:1.
