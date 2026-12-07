# Contract: what a vault's redeem needs now

`GET /api/digidollar/vaults/{mintTxid}/{collateralVout}/redeem-needs`. Public, no key, the same rate limit as the other DigiDollar reads. Covers FR-018 and FR-019.

The path holds only a public outpoint, never a key.

## Response 200

```json
{
  "height": 26505200,
  "mintTxid": "c59a…f011",
  "collateralVout": 0,
  "principalCents": 50000,
  "unlockHeight": 26505184,
  "blocksToUnlock": 0,
  "canRedeem": true,
  "reason": null,
  "health": 87,
  "errActive": true,
  "errRatioBps": 8500,
  "requiredBurnCents": 58824,
  "requiredBurnPer10000": 11765
}
```

- `height` is the tip the answer was computed at.
- `health`, `errRatioBps` and `requiredBurnPer10000` come straight from one `getprotectionstatus` call made at that height: `err.current_ratio`, `err.err_ratio_bps` and `err.required_burn_per_10000`.
- `requiredBurnCents` is `principalCents` when `errRatioBps == 10000`, else `ceil(principalCents × 10000 / errRatioBps)` (research R10). The wallet re-checks it with `EmergencyBurnCalculator` (FR-022a). The node API never holds the health-to-ratio table.
- `errActive` is `health < 100`.
- `canRedeem` is `true` only if all of these hold:
  - the vault is mined;
  - it isn't redeemed;
  - no redeem of it is in the mempool;
  - `height ≥ unlockHeight`;
  - `errRatioBps` isn't null.
- When `canRedeem` is false, `reason` is one of: `not_unlocked`, `redeemed`, `redeem_pending`, `not_mined`, `err_unavailable` (the ERR candidate isn't ready, so the node returned null figures).

## Errors

| Status | `error` | When |
|---|---|---|
| 400 | `invalid_outpoint` | The txid isn't 64 hex characters, or the vout is negative. |
| 404 | `vault_not_found` | The index has no vault at that outpoint, and the mempool has none either. |
| 503 | `indexer_behind` / `node_not_synced` / `digidollar_disabled` | As in [vaults-by-owner.md](vaults-by-owner.md). |
| 502 | `node_error` | `getprotectionstatus` failed or was missing a field. No figures are guessed. |

## Tests

These go in `DdVaultReadHandlersTests` and run on regtest:
- Health ≥ 100 gives burn = principal.
- At each band (97, 92, 87 and 50) the burn matches `EmergencyBurnCalculator`.
- `required_burn_per_10000 == ceil(10000 × 10000 / bps)` on regtest.
- Null figures give `err_unavailable`.
- Before unlock gives `not_unlocked` with the right `blocksToUnlock`.
- A redeem in the mempool gives `redeem_pending`.
