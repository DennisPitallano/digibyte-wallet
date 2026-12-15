# Data Model: Mint Help After DGB Is Sent

Nothing is saved. All of this is page or view-model state, rebuilt on each visit.

## Incoming unconfirmed DGB (`ArrivingSats`, view model)

- **Source**: `DdArrival.IncomingUnconfirmedSats(history)`: transactions with `Direction == Received` and `Confirmations == 0` ([R1](research.md#r1-incoming-unconfirmed-dgb)).
- **Type**: `long?`. Null while unknown (no read yet, or the read failed); 0 when none. Never negative.
- **Counts toward**: the notice wording, tile "Arriving" and the Receive amount. **Never** toward `AvailableSats`, "Covered", `FundsCover`, "Mint $X instead" or Next (FR-004, FR-013).
- **Trial**: applies the same way (spec edge case); the trial's amount and rules are unchanged.

## Arrival state (view model)

| Field | Type | Rule |
|---|---|---|
| `ArrivalState` | `None` / `Covers` / `Partly` | [R4](research.md#r4-notice-states); `None` when the quote covers, there is no quote, or `ArrivingSats` is null or 0 |
| `ArrivingSince` | `DateTimeOffset?` | set the first time `ArrivingSats` > 0 in this visit; cleared when it returns to 0 or the wallet changes |
| `TakesLong` | `bool` | `ArrivingSince` is set and `now − ArrivingSince ≥ 10 min` (FR-002a) |
| `JustConfirmed` | `bool` | set when a quote taken after arriving DGB was seen covers the picked lock; cleared by `SetTier`, `SetAmount`, `Start` and `LeaveStep()`, which the page calls on every step change (FR-005a) |
| `RemainingShortfallSats` | `long?` | `ShortfallSats − ArrivingSats` in `Partly`; null otherwise |
| `ShortfallUsdCents` | `long?` | spec 042's, from `RemainingShortfallSats` in `Partly`; null in `Covers` |
| `ReceiveShortfallSats` | `long?` | spec 043's, but from `ShortfallSats − ArrivingSats` when `Partly`; null when `Covers` |
| `ArrivingCovers(tier)` | `bool` | tile short by spec 043's test and `need ≤ AvailableSats + ArrivingSats`; false for the demo |

State changes:

```text
None ──(history read: incoming unconfirmed > 0)──▶ Partly or Covers
Partly ◀──(more arrives / price moves)──▶ Covers
Covers/Partly ──(confirmed DGB grew → fresh quote covers)──▶ Confirmed (JustConfirmed)
Covers/Partly ──(fresh quote still short)──▶ Partly or None (spec 043 shortfall)
Covers/Partly ──(payment no longer seen)──▶ None
```

## Watch (view model)

- `ArrivalCheck` = 15 s. Running while the page says the Amount or Lock step shows a shortfall or arriving DGB; stopped when covered, on another step, on wallet change and on dispose ([R3](research.md#r3-the-mint-screens-watch)).
- Each tick: read confirmed and incoming unconfirmed DGB; re-quote only when confirmed DGB grew since the last quote.

## Arrived on Receive (page)

| Field | Type | Rule |
|---|---|---|
| `arrivalBaseline` | `HashSet<string>?` | ids of incoming transactions in the first complete history load; only when opened with valid mint details |
| `arrived` | `DdArrived(long Sats, bool AnyUnconfirmed)?` | `DdArrival.ArrivedSince(baseline, load)`; shown when `Sats > 0` |
| asked | `decimal` | spec 043's `fromMint.AmountDgb` |
