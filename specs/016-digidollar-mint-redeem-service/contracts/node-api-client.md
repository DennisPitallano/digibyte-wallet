# Contract: the node API reads, as the wallet calls them

Three methods added to `IDigiDollarNodeApi`, implemented in `DigiDollarNodeApiClient`. The server side is spec 015's ([vaults-by-owner](../../015-digidollar-mint-redeem-foundations/contracts/vaults-by-owner.md), [vault-redeem-needs](../../015-digidollar-mint-redeem-foundations/contracts/vault-redeem-needs.md)) and the existing `GET /api/digidollar/collateral/estimate`. No node API code change is expected; the regtest container only turns on its DigiDollar index (tasks T005), and any gap found is fixed in the node API under its own tests.

| Method | Request | Parsed into |
|---|---|---|
| `GetCollateralEstimateAsync(cents, tier)` | `GET /api/digidollar/collateral/estimate?amountCents=<cents>&tier=<n>` | `CollateralEstimate` via `CollateralEstimateParser` (spec 015); then `CollateralCalculator.CheckQuote` |
| `GetVaultsByOwnerAsync(keys)` | `POST /api/digidollar/vaults/by-owner` with `{ "ownerKeys": [...] }`, at most 200 per call (the client splits larger lists) | map owner key → list of node vaults, plus `height` |
| `GetRedeemNeedsAsync(txid, vout)` | `GET /api/digidollar/vaults/{txid}/{vout}/redeem-needs` | `RedeemNeeds` (height, canRedeem, reason, health, errActive, errRatioBps, requiredBurnCents, requiredBurnPer10000) |

## Failure mapping

| Server answer | Wallet result |
|---|---|
| `503 indexer_behind` (`detail.lagBlocks`) | `Unavailable(IndexBehind(lag))` |
| `503 node_not_synced` | `Unavailable(NodeSyncing)` |
| `503 digidollar_disabled` | `Unavailable(DigiDollarDisabled)` |
| timeout, connection failure, other 5xx, `502 node_error` | `Unavailable(Unreachable)` |
| `404 vault_not_found` (redeem-needs) | `Refused(NotMined)` |
| `400` or `413` | a bug in the client: thrown as `DdApiException` and covered by tests |
| a missing or wrong-typed field | `NoQuote(missing_field)` for an estimate; `Unavailable(Unreachable)` for the reads. A default is never guessed. |
| explorer backend (`EsploraDigiDollarApi`) | `Unavailable(NoNodeForNetwork)` for all three |

## Rules

- Owner keys only in the POST body; the client's request logging is disabled for this call.
- Every call uses the existing Polly policy (retry, timeout, circuit breaker); a broken circuit maps to `Unreachable`.
- There is no third-party fallback.
