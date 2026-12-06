# Contract: `GET /api/status`

Public, read-only, no key. It isn't rate-limited because it's served from the shared reading (FR-021). It sits beside `/api/health` and doesn't replace it: `/api/health` is unchanged (FR-020).

## Response

- **200** while the node is `ok`, `syncing` or `starting`.
- **503** when it's `unreachable`. The body is still the full shape below, with figures `available: false`, so the page can render it.

```json
{
  "state": "syncing",
  "network": "mainnet",
  "nodeVersion": "9.26.0",
  "recommendedVersion": "9.26.0",
  "versionOk": true,
  "blocks": 22104511,
  "headers": 22104590,
  "lag": 79,
  "syncProgress": 0.999996,
  "peers": 11,
  "txindex": true,
  "lastBlockAgeSeconds": { "value": 42, "available": true },
  "mempoolTxCount":      { "value": 17, "available": true },
  "sizeOnDiskBytes":     { "value": 48318382080, "available": true },
  "pruned":              false,
  "digiDollar": {
    "enabled": true,
    "deploymentActive": true,
    "indexBehind": 0,
    "oraclePriceUsd": { "value": 0.01234, "available": true },
    "oracleAgeSeconds": 240,
    "oracleStale": false,
    "system": { "healthPercent": 189, "healthStatus": "healthy", "supplyCents": 32589076,
                "collateralDgb": 259927555.65, "positions": 661 },
    "protection": { "overall": "secure", "dcaMultiplier": 1, "dcaTier": "healthy", "errActive": false,
                    "volatilityPercent": 0.37, "volatilityLimitPercent": 20,
                    "mintingRestricted": false, "restrictedReason": null },
    "oracles": {
      "total": 35, "required": 7, "reporting": 31, "online": 34,
      "priceHeight": 24690863, "validityBlocks": 20,
      "list": [
        { "id": 0, "name": "DigiByte.Io Oracle", "status": "reporting", "priceUsd": 0.002384,
          "updatedAgeSeconds": 903, "heartbeat": "fresh", "heartbeatAgeSeconds": 307, "version": "v9.26.7" }
      ]
    }
  },
  "details": {
    "mempool":   { "bytes": 1143, "usageBytes": 2592, "maxBytes": 50000000, "totalFeeDgb": 0.1143, "minFeeDgbPerKb": 0.001 },
    "network":   { "peersIn": 0, "peersOut": 18, "protocolVersion": 70019, "reachable": ["ipv4", "ipv6"],
                   "bytesReceived": 34242980, "bytesSent": 23008301, "uptimeSeconds": 11856, "warnings": null },
    "chain":     { "txCount": 55066509, "txPerSecond": 0.0903, "tipAlgo": "skein", "tipTxs": 2 },
    "algorithms": [ { "name": "sha256d", "difficulty": 430655263.56, "hashesPerSecond": 3.088e16 } ],
    "recentBlocks": [ { "height": 24690965, "hash": "31041f6b…", "algo": "skein", "txs": 2, "time": 1796593949 } ]
  },
  "build": "00a9b80",
  "takenAt": "2026-12-06T08:15:02Z",
  "refreshing": false
}
```

When DigiDollar is off: `"digiDollar": { "enabled": false }`. `system`, `protection` and `oracles` are each left out when
their call fails; the rest of the reading is unaffected. Oracle endpoints and public keys are never included.

`details` is absent when the node is unreachable. Inside it, each part (`mempool`, `network`, `chain`, `algorithms`,
`recentBlocks`) is null when its call failed. `network` never includes `localaddresses` or peer addresses.

## Guarantees

| # | Guarantee | Spec |
|---|-----------|------|
| S1 | The node is asked for status at most once every 5 seconds, however many callers there are; concurrent callers share one refresh | FR-021, SC-008 |
| S2 | One failing sub-call sets only that figure's `available: false`; `state` changes only from the health call | FR-002a |
| S3 | The body never contains a wallet name, fee reserve, peer addresses, host names, paths or keys | FR-005 |
| S4 | `Cache-Control: no-store` (freshness is handled by the server's shared reading) | FR-003 |
| S5 | Answers within 10 s even if the node hangs (sub-calls time out; the previous snapshot is returned with `refreshing: true`) | Edge case "health check is slow" |
| S6 | First request after startup, with no snapshot yet: waits up to 10 s for the first reading; if it isn't ready, answers 503 with `state: "unreachable"`, all figures `available: false`, `refreshing: true` | research R2 |
