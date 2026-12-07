# Contract: vaults by owner key

`POST /api/digidollar/vaults/by-owner`. Public, no key. The rate limit and CORS are the same as `/api/digidollar/addresses/utxos`. Covers FR-017 and FR-019.

Request bodies are never logged. Owner keys never appear in the URL.

## Request

```json
{ "ownerKeys": ["<64 hex x-only>", "..."] }
```

- 1–200 keys. Duplicates are removed; the order is kept.
- Each key must be 64 hex characters and a valid x-only point.

## Response 200

```json
{
  "height": 24690900,
  "vaults": {
    "<ownerKey>": [
      {
        "mintTxid": "c59a…f011",
        "collateralVout": 0,
        "collateralSats": 1234567890,
        "principalCents": 50000,
        "tier": 4,
        "unlockHeight": 26505184,
        "mintHeight": 24402725,
        "state": "open",
        "blocksToUnlock": 1814284,
        "redeemTxid": null,
        "redeemHeight": null,
        "pendingRedeemTxid": null
      }
    ]
  }
}
```

- Every key asked for is present. A key with no vaults gets `[]`.
- `state` is one of `pending`, `open`, `unlockable`, `expired`, `redeemed` (research R14).
- `blocksToUnlock` is `max(0, unlockHeight − height)`.
- `mintHeight` is `null` for `pending` and `expired`.
- `redeemTxid` and `redeemHeight` are set only when the state is `redeemed`.
- `pendingRedeemTxid` is set when a redeem of this vault is in the mempool.
- Nothing about keys that weren't asked for is ever returned.

## Errors

The shape is `{ "error": "<code>", "detail"?: ... }`, as in `DigiDollarReadHandlers`.

| Status | `error` | When |
|---|---|---|
| 400 | `invalid_request` | `ownerKeys` is missing or empty. |
| 400 | `invalid_owner_key` | `detail` lists the bad entries. |
| 413 | `too_many_keys` | More than 200 keys. |
| 503 | `indexer_behind` | `detail: { lagBlocks }`. The index is more than 6 blocks behind the tip, or has no status. |
| 503 | `node_not_synced` | The node reports `initialblockdownload`. |
| 503 | `digidollar_disabled` | DigiDollar reads are switched off in config. |

The response is never a partial list presented as complete (FR-019).

## Tests

These go in `DdVaultReadHandlersTests`:
- 200 keys pass and 201 return 413.
- A bad key returns 400.
- The index behind and the node not synced return 503.
- Each state comes from synthetic chain data: pending, expired, open, unlockable, redeemed.
- A reorg rolls back a redeem (back to unlockable) and a mint (removed).
- A key that wasn't asked for never appears.
