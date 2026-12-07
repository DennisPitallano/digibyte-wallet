# Contract: IDigiDollarMintService

The wallet-side service the screens call (`src/DigiByte.Wallet/Services/DigiDollarMint/`). It never throws for an expected outcome: every call returns a result with a refusal or unavailability case. Exceptions are reserved for bugs and cancellation.

Every call first resolves the session (`IDdSessionProvider`). A missing, locked, multisig or watch-only wallet gives `Refused(WalletNotSupported)`. A network without a node API that serves the vault reads gives `Unavailable(NoNodeForNetwork)`.

## Calls

| Call | Returns | Spec |
|---|---|---|
| `GetQuoteAsync(amountCents, tier)` | `QuoteResult`: `Quote(MintQuote)` · `NoQuote(reason)` · `Refused(reason)` · `Unavailable(cause)` | FR-004–006 |
| `MintAsync(MintQuote)` | `MintResult`: `Minted(MintAttempt)` · `QuoteExpired` · `MergeNeeded(coins, sats)` · `Rejected(nodeReason)` · `Refused(reason)` · `Unavailable(cause)` | FR-007–014 |
| `GetVaultsAsync()` | `VaultList(vaults, stale, staleCause, lastConfirmedAt)` from cache, no network | FR-015, FR-018 |
| `RefreshVaultsAsync()` | `VaultList`; also runs the attempt watcher (expiry, rebroadcast, release) and reminders | FR-016, FR-020–022, FR-047 |
| `RestoreVaultsAsync(progress)` | `VaultList` after the restore search | FR-017 |
| `PrepareRedeemAsync(vaultKey)` | `RedeemPrepResult`: `Prepared(PreparedRedeem)` · `Refused(reason, shortfall?)` · `Unavailable(cause)` | FR-023–026, FR-029 |
| `RedeemAsync(PreparedRedeem)` | `RedeemResult`: `Sent(PendingRedeem)` · `RequirementChanged(PreparedRedeem)` · `Rejected(nodeReason)` · `Refused(reason)` · `Unavailable(cause)` | FR-027–028 |
| `GetTotals()` | DGB locked and DD minted across Open and Unlockable vaults | FR-019 |

## Refusal reasons

`WalletNotSupported` · `AmountOutOfRange` · `UnknownTier` · `InsufficientDgb(shortfallSats)` · `OwnerKeyGap` (20 unused DD keys in a row, FR-012) · `NotUnlocked` · `Redeemed` · `RedeemPending` · `NotMined` · `EmergencyRatioUnavailable` · `BurnMismatch` · `InsufficientDd(shortfallCents)` · `NoFeeCoins` · `BuilderRefused(code)` (any other spec 015 refusal, code passed through).

## Rules every call keeps

- **One at a time.** Calls that change state (mint, redeem, refresh) run under one gate per wallet, like `DigiDollarService._gate`.
- **Fee.** Never a parameter. A mint is priced by `DigiDollarFeeEstimator.MintFee` and a redeem by the 35,000,000 sat/kB rate, both floored at 0.1 DGB.
- **Order around the broadcast.** The owner key index is saved before signing. Attempts and pending redeems are saved, and coins reserved, only after the node accepts the broadcast. A reject saves nothing but the advanced key index.
- **No outside destination.** Collateral returns to a fresh internal-chain script, and mint change goes to a non-Taproot change script. No address is accepted from the caller.
- **Data the node API sees.** Owner keys go only in the `vaults/by-owner` body. No other call sends keys.
- **Logging.** Txids and states only, never raw keys, owner keys or raw transactions.
