# Data Model: Help for Minting Without Enough DGB

Nothing is stored. Everything below is worked out from the current quote and the DGB available, or read from an address.

## Cover share (per lock tile)

| Field | Meaning |
|---|---|
| `Kind` | `Zero`, `UnderOne` or `Percent` |
| `Percent` | 1–99, only for `Percent` |

- Need = the tier's DGB to lock + network fee: the picked tier's own quote when it is that tier's quote, otherwise the estimate the tile shows plus the last quote's fee.
- Share = ⌊available × 100 / need⌋. Available 0 → `Zero`; share 0 with available > 0 → `UnderOne`; share ≥ 100 while not covered → `Percent(99)`.
- None (null) when the tile is covered, when available or the estimate is unknown, for the trial, and in the guide demo.

## Mint shortfall request (Receive link)

| Field | Source | Rule |
|---|---|---|
| `amount` (DGB) | `Quote.ShortfallSats` | × 1.02, rounded up to whole DGB; only when the quote is short with a shortfall > 0 |
| `mint` (dollars) | `AmountCents` | real mint only; $100–$100,000 |
| `tier` | `Tier` | real mint only; 1–9 |
| `trial` | `Trial` | `1` for the one-hour trial instead of `mint`/`tier` |

Parsed on Receive by `ReceiveRoutes.FromQuery`: an invalid `amount` is dropped (Receive opens bare); without valid mint details the amount only fills in the panel, with no "from mint" line and no "Back to mint". `ReceiveFor` gives plain `/receive` above the 21,000,000,000 DGB request maximum.

## Longest-lock distance

| Field | Rule |
|---|---|
| `LongestLockNeedSats` | 10-year estimate for this amount + last quote's fee |
| `MoreSats` | `LongestLockNeedSats − AvailableSats`, at least 0 |
| `ShowsLongestLock` | not the trial, no tile reads "Covered" (`NoTileCovered`, the tiles' own test without the 2% margin), 10 years not picked, need known |

## State transitions

- New quote (lock picked, Retry, "Mint $X instead", Back to mint) → shares, Receive amount and the 10-year line are worked out again.
- Mint → Receive (with query) → "Back to mint" → Mint Lock step with amount and tier set from the address, quoted afresh, query dropped.
