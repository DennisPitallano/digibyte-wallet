# Research: Mint Help After DGB Is Sent

## R1. Incoming unconfirmed DGB

**Decision**: Sum the `AmountSatoshis` of transactions in the wallet's history load (`WalletService.LoadTransactionHistoryAsync(0, 50)`) with `Direction == Received` and `Confirmations == 0`. The view model gets it through a new delegate in `Program.cs`, beside `availableSats` (which stays `GetBalanceAsync().ConfirmedSatoshis`). A failed or incomplete load (`!load.Complete`) gives null: "unknown", not 0.

**Rationale**: `WalletBalance.UnconfirmedSatoshis` is `PendingSatoshis`, a net: an unconfirmed send pulls it down, so incoming DGB can be hidden by an outgoing one; and the full-read path (no change-only sync) leaves it at 0. The history records already say which side a transaction is on, and Receive and Home already read the same first 50.

**Alternatives considered**: the balance's pending figure (wrong for mixed sends, missing on one path); a new explorer call for mempool outputs (new network dependency, Principle V); counting only the address shown (rejected in clarify: the Mint screen counts the whole wallet).

## R2. One helper for arriving DGB

**Decision**: a static `DdArrival` in `DigiByte.Web/Services` with:

- `IncomingUnconfirmedSats(IEnumerable<TransactionRecord>)` → long: R1's sum, never negative.
- `ArrivedSince(IReadOnlySet<string> baseline, IEnumerable<TransactionRecord>)` → `DdArrived(long Sats, bool AnyUnconfirmed)`: incoming transactions whose id isn't in the baseline.

**Rationale**: both pages need the same rule ("incoming, not ours"); one tested function keeps them in step and needs no browser.

**Alternatives considered**: logic in each page (untestable without bUnit, drifts).

## R3. The Mint screen's watch

**Decision**: `WatchArrival()` / `StopArrivalWatch()` / `ArrivalTickAsync()` on `DigiDollarMintViewModel`, built like `WatchOracle()` (a `PeriodicTimer` of `ArrivalCheck` = 15 s, a `CancellationTokenSource`, generation check against wallet switches). The page starts it when the Amount or Lock step shows a shortfall notice or arriving DGB, and stops it when the quote covers, on another step, on leaving and on dispose. Each tick reads confirmed DGB (the existing balance delegate) and incoming unconfirmed DGB (the history delegate): two reads, both answered from the change-only sync's cache between blocks; when the confirmed balance is higher than `_confirmedAtQuote` (the confirmed balance read when the last quote was taken; not the quote's `AvailableSats`, which leaves out DGB held by a mint in progress, `HeldSats`) it clears `_availableFromQuote` and calls `QuoteAsync()` (a fresh price, FR-005); otherwise it only updates `ArrivingSats`.

**Rationale**: the oracle wait is the pattern the screen already uses to fix itself without a tap; the same shape is tested by `OracleTickAsync` tests.

**Alternatives considered**: reacting to Home's balance refresh (not running on the Mint screen); re-quoting every tick (needless quotes, oracle load).

## R4. Notice states

**Decision**: with `need` = the picked lock's collateral + fee from the quote, `confirmed` = the quote's `AvailableSats`, `arriving` = `ArrivingSats`:

| State | When | Notice | Buttons |
|---|---|---|---|
| None | arriving is 0 or unknown | spec 043 | spec 043 |
| Covers | quote short and confirmed + arriving ≥ need | "{0} has arrived and is waiting for a confirmation." (+ 10-minute hint) | "Change amount" only |
| Partly | quote short and confirmed + arriving < need | "You need {0} more for this." (`RemainingShortfallSats` = shortfall − arriving, with its dollar line) + "{1} is waiting for a confirmation." | as spec 043; "Receive DGB" asks for (shortfall − arriving) × 1.02, rounded up |
| Confirmed | `JustConfirmed`: the first quote after arriving DGB was seen covers | "Your DGB is confirmed — you can mint now." | as covered |

`ArrivingSince` is set when `ArrivingSats` first becomes > 0 in this visit and cleared when it returns to 0, on `LeaveStep()` and on a wallet switch; `TakesLong` = now − `ArrivingSince` ≥ 10 minutes. `JustConfirmed` clears on `SetTier`, `SetAmount`, `Start` and `LeaveStep()`, which the page calls on every step change. Tiles: `ArrivingCovers(tier)` = the tile is short by spec 043's test and (estimate + fee) ≤ confirmed + arriving; the picked tile uses its quote.

**Rationale**: keeps every confirmed-only rule (FR-004) where it is and adds the arriving figure only to wording and the Receive amount.

**Alternatives considered**: folding arriving DGB into `AvailableSats` (would move "Covered" and `FundsCover`: forbidden by FR-004 and FR-013).

## R5. Receive noticing the payment

**Decision**: when `fromMint is { MintTarget: not null }`, the first complete history load Receive does (its `CheckForPaymentsAsync` on open, or `LoadHistoryAsync`) sets `arrivalBaseline` = the ids of incoming transactions. Each later `CheckForPaymentsAsync` (the existing 15-second `AutoRefreshLoop`) computes `DdArrival.ArrivedSince(baseline, load.Transactions)`. A non-zero result shows the message (`role="status"`, `aria-live="polite"`) with "X DGB arrived" or "X of Y DGB arrived", "waiting for a confirmation" while any is unconfirmed, and "Back to mint" as `btn-primary`. The spec 043 "Back to mint" secondary link stays for before anything arrives. Re-announced only when `Sats` changes (FR-009): the text is only re-rendered then.

**Rationale**: the page already polls and already has the transactions; a baseline set is the simplest "new since opening" rule (a payment already in that first read, seconds after opening, counts as "already there"; the spec's Edge Cases say so) and survives unlock (a new page instance takes a new baseline, as the spec's edge case says).

**Alternatives considered**: timestamps after page open (clock skew, explorer times); the existing toast announcer (not on the page, not tied to the mint).

## R6. Words

**Decision**: tile line "Arriving" / "En camino"; notice and Receive strings as in [contracts](contracts/ui-mint-arriving.md). Help's `help.digidollar.2.a` keeps its four numbered steps and adds to step 3 the shares, "Receive DGB", "Back to mint" and one sentence on the confirmation.

**Rationale**: "En camino" is the everyday Spanish for something on its way; "Llegando" reads as a gerund fragment on a tile.

## R7. Tests (Constitution III)

**Decision**: tests first for `DdArrival` (incoming only, unconfirmed only, baseline, sums, never negative) and for the view model: each R4 state, `TakesLong` at 10 minutes (the view model's existing injectable `now` clock), `JustConfirmed` set and cleared, `ArrivalTickAsync` re-quoting only when confirmed DGB grows, the watch stopping when covered, `ArrivingCovers` per tile, `ReceiveShortfallSats` net of arriving DGB, and the trial. Run each new test red before the code (the 043 run skipped seeing them fail).
