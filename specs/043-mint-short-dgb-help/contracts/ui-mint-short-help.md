# UI contract: Mint screen help when short on DGB

## Lock tiles (`DdTierPicker`)

| Tile state | Fit line (visible) | Accessible label adds |
|---|---|---|
| Covered | ✓ "Covered" (unchanged) | — |
| Not covered, share known | "You have 40%" / "You have under 1%" / "You have 0%" in the `is-short` style | "you have 40% of the DGB it needs" |
| Availability unknown / no estimate | nothing (unchanged) | — |
| Guide demo | as today (no fit line) | — |

The ratio meter and "≈ DGB" figure are unchanged.

## Shortfall notice (Amount and Lock steps)

Order of lines inside the notice:

1. The shortfall message (unchanged).
2. Dollar worth (spec 042 FR-015, unchanged).
3. **New**, when `ShowsLongestLock` (no tile reads "Covered" and 10 years is not picked): "You'd need 2.3M DGB at 10 years, 1.8M DGB more than you have." Exact figures in visually-hidden text.
4. Buttons: "Receive DGB" now links to `ReceiveFor(...)` (see [receive-from-mint.md](receive-from-mint.md)); the others unchanged.

## Lock step's Next

- Below 1024 px: pinned at the bottom above the floating menu (`StickyAction`, class `sticky-action-phone`). From 1024 px: in place, as today.
- Disabled while the picked lock is not covered, with "Needs more DGB for this lock" under it; no reason while a quote is being fetched.
- Amount and Review buttons unchanged.

## Mint address

`/digidollar/mint?step=lock&amount=<dollars>&tier=<1–9>`: sets the amount and lock, quotes afresh, then the address becomes `/digidollar/mint?step=lock`. Invalid values are ignored and the step falls back as today (no amount → Amount step).
