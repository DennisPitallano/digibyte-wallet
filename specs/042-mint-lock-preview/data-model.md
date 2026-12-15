# Data Model: Preview Lock Periods Without Enough DGB

**Feature**: [spec.md](spec.md) | **Date**: 2026-12-15

Nothing is stored and no record changes shape. These are the in-memory states the screens read.

## Mint quote (existing, `MintQuote`)

Unchanged. The fields this feature reads:

| Field | Use here |
|---|---|
| `FundsCover` | false means the picked lock period isn't covered: Lock's button and Review's slide stay off |
| `ShortfallSats` | collateral + fee − available DGB: the "more DGB needed" figure for the picked lock (FR-004) |
| `AvailableSats`, `HeldSats` | the DGB that the tiles' "Covered" or "More DGB" marks are measured against |
| `CollateralSats`, `Tier` | the base for each tile's estimate |

## Amount step state (`DigiDollarMintViewModel`)

| Property | Rule |
|---|---|
| `AmountCanContinue` (changed) | amount from $100 to $100,000, not quoting, a quote exists, and the mint is not a trial or the quote is covered |
| `AmountIsPreviewOnly` (new) | not a trial, a quote exists, `FundsCover` false, and no lock period is covered (`CoveringTier()` null). It decides the "See lock periods" label |

What the Amount step's button shows:

```text
no quote / quoting / out of range  → "Next", disabled
quote, picked lock covered         → "Next"
quote, only a longer lock covered  → "Next"  (on to Lock, the shortest covered lock picked)
quote, no lock covered             → "See lock periods" (on to Lock, the lock unchanged)
trial, not covered                 → "Next", disabled
```

## Demo amount (`DdGuideMintDemo` and `DemoMintDisplay`)

| Item | Rule |
|---|---|
| `DemoMintDisplay.AtAmount(cents)` (new) | the same sample (tier, health, sample price) at another amount |
| amount touched | false until the person focuses the field or taps a preset. While false, the step animates $100 |
| amount text | what is typed. When it parses to $100–$100,000 the display is rebuilt at it; otherwise the range shows and the display keeps the last valid amount |
| `CanLeave` for step `amount` | the typed text is a valid amount (always true while untouched) |

Lifetime: the component's. Replay keeps it; leaving the guide drops it.

## Mint for real link

| Case | Address |
|---|---|
| amount untouched | `/digidollar/mint?step=amount` (as today) |
| amount changed and valid | `/digidollar/mint?step=amount&amount=<whole dollars>` |

The Mint page accepts `amount` only from 100 to 100,000 (whole or with up to two decimals, invariant culture), and only when it starts a fresh, non-trial mint.
