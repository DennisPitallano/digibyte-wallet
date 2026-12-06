# Data Model: Node API Status Page & Test Console

**Feature**: [spec.md](spec.md) · **Research**: [research.md](research.md)

There's no database. Server entities live in memory in NodeApi; browser entities live in the console tab's memory.

## Server side (NodeApi)

### NodeStatusSnapshot

One shared reading, served by `GET /api/status` ([contracts/status-endpoint.md](contracts/status-endpoint.md)). Built by `NodeStatusService`; at most one is built every 5 seconds (FR-021).

| Field | Type | Source | Notes |
|-------|------|--------|-------|
| `state` | enum `ok` \| `syncing` \| `starting` \| `unreachable` | `NodeHealthService` | The page shows Healthy / Syncing / Starting / Unreachable |
| `network` | `mainnet` \| `testnet` | `NodeConfig.IsTestnet` | Always present |
| `nodeVersion` | string? | health | |
| `recommendedVersion` | string? | `DGB_RECOMMENDED_VERSION` | null = no recommendation set |
| `versionOk` | bool | health | false → warning (Story 1, scenario 4) |
| `blocks`, `headers`, `lag` | int? | health | |
| `syncProgress` | decimal? 0–1 | blocks / headers | null when headers unknown |
| `peers` | int? | health | Count only; never addresses (FR-005) |
| `txindex` | bool | health | |
| `lastBlockAgeSeconds` | `Figure<long>` | `getbestblockhash` → `getblockheader.time` | |
| `mempoolTxCount` | `Figure<int>` | `getmempoolinfo.size` | |
| `sizeOnDiskBytes` | `Figure<long>` | `getblockchaininfo.size_on_disk` | read by the health check; not shown in `/api/health` |
| `pruned` | bool? | `getblockchaininfo.pruned` | null when the node doesn't say |
| `digiDollar` | `DdStatus` | see below | |
| `build` | string | `BuildInfo.Commit` | |
| `takenAt` | UTC timestamp | clock | When this reading was taken |
| `refreshing` | bool | service | true while a newer reading is being taken |

**`Figure<T>`**: `{ "value": T | null, "available": bool }`. `available: false` means that one call failed while the node itself answered (FR-002a).

**DdStatus**

| Field | Type | Notes |
|-------|------|-------|
| `enabled` | bool | false → the other fields are absent; the page says "DigiDollar off" |
| `deploymentActive` | bool? | `getdigidollardeploymentinfo.enabled` |
| `indexBehind` | int? | node height − `DdIndexStatus.TipHeight`; 0 = caught up |
| `oraclePriceUsd` | `Figure<decimal>` | `getoracleprice.price_usd` |
| `oracleAgeSeconds` | int? | now − `getoracleprice.last_update_time` (or `age_seconds` if sent) |
| `oracleStale` | bool? | node's `is_stale`, or `oracleAgeSeconds > NODEAPI_ORACLE_STALE_SECONDS` (default 1800) |
| `system` | `DdSystem?` | `getdigidollarstats`: `health_percentage`, `health_status`, `total_dd_supply` (cents), `total_collateral_dgb`, `active_positions` |
| `protection` | `DdProtection?` | `getprotectionstatus`: `overall.status`, `dca.current_multiplier`/`tier`, `err.active`, `volatility.current_volatility`/`protection_threshold` (percent), minting restricted (oracle or volatility part) and its reason (`none` → null) |
| `oracles` | `DdOracles?` | `getoracles` + `getoracleprice` + `getdigidollardeploymentinfo`, see below |

`DdOracles`: `total` (`oracle_total_slots`), `required` (`oracle_consensus_required`), `reporting` (count with `status: reporting`), `online` (count with `heartbeat_status: fresh`), `priceHeight` (`last_update_height`), `validityBlocks`, and `list` sorted by id. Each `DdOracle`: `id`, `name`, `status`, `priceUsd` (null when 0), `updatedAgeSeconds` (now − `last_update`, null when 0), `heartbeat`, `heartbeatAgeSeconds`, `version`. Endpoints and public keys are left out.

The page shows DigiDollar as **healthy** when `deploymentActive && indexBehind == 0 && !oracleStale`. This is worked out in the page, not sent by the server.

**Never included** (FR-005): wallet name, fee reserve, peer addresses, file paths, RPC host, any key.

**State transitions** (per reading, no memory between readings except the cached snapshot):

```text
health RPC error/unreachable     → unreachable  (other figures: available=false)
health -28 (loading block index) → starting
lag > 3 or IBD or txindex building → syncing
otherwise                        → ok
```

### ConsoleRouteCatalog entry

A static classification of every mapped route (R4).

| Field | Type | Notes |
|-------|------|-------|
| `method` | string | GET / POST |
| `template` | string | e.g. `/api/address/{address}/balance` |
| `effect` | `Read` \| `Change` | A route not in the catalogue counts as `Change` (fail closed) |
| `exampleBody` | JSON? | For POST reads only |

**Rule**: every endpoint in `EndpointDataSource` under `/api` appears exactly once; a unit test enforces this. `access` (public / operator / wallet-scoped) isn't stored here; it's worked out from `OperatorRouteGate` and `WalletScopedRoutes`, so there's one source of truth.

### Console rate-limit window

The existing `MetricsRateLimiter`, as a second instance: per client address, 30 requests a minute, fixed window, in memory only. It's never logged, and an entry is dropped when its window ends.

## Browser side (console tab, memory only)

### EndpointDescription

Built from `/openapi/v1.json`.

| Field | From |
|-------|------|
| `area` | OpenAPI tag (Blockchain, Address, Transaction, Network, DigiDollar, System, …) |
| `method`, `path`, `summary` | operation |
| `parameters[]` | `{ name, in: path\|query, type, required }` |
| `bodyExample` | `x-nodeapi-example` |
| `access` | `x-nodeapi-access`: `public` \| `operator` \| `wallet-scoped` |
| `effect` | `x-nodeapi-effect`: `read` \| `change` |

Derived UI state:
- `effect = change` → "read-only console: cannot be sent from here"; no send button; copy-as-command still offered.
- `access ≠ public` and no key → shown as locked.

### TestRequest (history entry)

| Field | Notes |
|-------|-------|
| `endpoint` | method + path template |
| `params`, `body` | as filled in |
| `sentAt` | local time |
| `status` | HTTP status, or `network-error` |
| `durationMs` | |
| `response` | body text (kept for the last 20 only) |
| `usedKey` | bool. **Never the key itself** (FR-012, SC-006) |

History keeps the last 20 entries, oldest dropped first, and is lost when the tab closes.

### OperatorKey

A single string in module scope. It's cleared by "forget key", a reload or closing the tab, and is never written to storage, history, copied commands or the DOM after entry (R7).

### NodeDetails (`details`)

Absent when the node is unreachable. Each part is null when its call fails; the rest of the reading is unaffected.

| Part | Source | Fields |
|------|--------|--------|
| `mempool` | `getmempoolinfo` (the same call as `mempoolTxCount`) | `bytes`, `usageBytes` (`usage`), `maxBytes` (`maxmempool`), `totalFeeDgb` (`total_fee`), `minFeeDgbPerKb` (`mempoolminfee`) |
| `network` | `getnetworkinfo`, `getnettotals`, `uptime` | `peersIn`/`peersOut` (`connections_in`/`_out`), `protocolVersion`, `reachable` (names of networks with `reachable: true`), `bytesReceived`/`bytesSent`, `uptimeSeconds`, `warnings` ("" → null). No addresses. |
| `chain` | `getchaintxstats`, newest block header | `txCount`, `txPerSecond` (`txrate`), `tipAlgo` (`pow_algo`), `tipTxs` (`nTx`) |
| `algorithms` | `getmininginfo` | one per algorithm (sha256d, scrypt, skein, qubit, odo, then any other): `name`, `difficulty`, `hashesPerSecond` (`networkhashesps`) |
| `recentBlocks` | block headers | the last 16 blocks, newest first: `height`, `hash`, `algo`, `txs`, `time`. Walked back from the tip through `previousblockhash` until a block already held (matched by hash, so reorgs are followed); after the first reading this is about one header call per new block. |

