---

description: "Task list for 038 Node API Status Page & Test Console"
---

# Tasks: Node API Status Page & Test Console

**Input**: Design documents from `specs/038-nodeapi-status-console/`

**Prerequisites**: [plan.md](plan.md), [spec.md](spec.md), [research.md](research.md), [data-model.md](data-model.md), [contracts/](contracts/), [quickstart.md](quickstart.md)

**Tests**: Included. The plan (research R10) and quickstart §1 call for xUnit tests of the new service, middleware and route catalogue, and the constitution's merge gate needs `dotnet test` to pass. Write each story's tests first and confirm they fail before the implementation tasks.

**Organization**: Tasks are grouped by user story so each can be built, tested and shipped on its own.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: US1 status page (P1), US2 public console (P2), US3 operator key (P3)

## Path Conventions

Single existing project: `src/DigiByte.NodeApi/`, tests in `tests/DigiByte.NodeApi.Tests/`, proxy config in `docker/node-proxy/`.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Branch and folders.

- [X] T001 Create branch `feature/038-nodeapi-status-console` from `main` and bring over `specs/038-nodeapi-status-console/` (the spec files are untracked on `fix/digidollar-rescan`)
- [X] T002 [P] Create folders `src/DigiByte.NodeApi/wwwroot/assets/` and `src/DigiByte.NodeApi/Console/`, and confirm `dotnet publish src/DigiByte.NodeApi` copies `wwwroot` into the output (the default for `Microsoft.NET.Sdk.Web`; no Dockerfile change expected)

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Page serving, page security headers, the shared stylesheet and a reusable test host. All three stories need these.

**⚠️ CRITICAL**: No user story work can begin until this phase is complete.

- [X] T003 [P] Create a reusable test host in `tests/DigiByte.NodeApi.Tests/NodeApiTestHost.cs`:
  - starts the real NodeApi pipeline on a random port (same approach as `MetricsEndpointsTests.Host`)
  - lets a test choose the environment (`Production` by default) and set `NODEAPI_WRITE_KEY`
  - starts a stub JSON-RPC server inside the test and points `DigiByteNode:Host` at it; the stub answers canned results per method (for example `getblockchaininfo`, `getmempoolinfo`, `getoracleprice`) and **counts calls per method**, so tests can assert that a refused request never reached the node (research R10)
  - lets a test choose the connection's peer address, to test `VisitorAddress`
- [X] T004 [P] Write failing tests in `tests/DigiByte.NodeApi.Tests/PagesTests.cs`:
  - `GET /` and `GET /assets/app.css` return 200 in Production
  - responses carry exactly `Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'`, plus `X-Content-Type-Options: nosniff` and `Referrer-Policy: no-referrer`
  - `GET /api/health` responses do **not** get the page CSP (FR-020)
  - no file under `wwwroot/` contains `http://` or `https://` URLs (FR-018)
  - every `.html` file under `wwwroot/` has `<html lang="en">` (FR-019a)
- [X] T005 Implement `src/DigiByte.NodeApi/Middleware/PageSecurityHeaders.cs`. It adds the three headers from T004 only to responses for `/`, `/console`, `/index.html`, `/console.html` and `/assets/*` (research R8).
- [X] T006 Wire page serving into `src/DigiByte.NodeApi/Program.cs` before `UseCors`:
  - `PageSecurityHeaders`, then `UseDefaultFiles()`, then `UseStaticFiles()`
  - `/console` maps to `wwwroot/console.html`
  - leave the Development-only Scalar block as it is
- [X] T007 [P] Create `src/DigiByte.NodeApi/wwwroot/assets/app.css`:
  - mobile-first layout that works from 375 px up (FR-019)
  - light and dark themes via `prefers-color-scheme`, using system fonts only (no web fonts, FR-018)
  - state badges that always include a text label, not colour alone (FR-019b)
  - a visible `:focus-visible` outline on every control

**Checkpoint**: `dotnet test --filter PagesTests` passes; NodeApi serves static files with the page headers.

---

## Phase 3: User Story 1 - See node status at a glance (Priority: P1) 🎯 MVP

**Goal**: Opening the root address shows the node's state from one shared reading, refreshed on its own.

**Independent Test**: Open `/` with the node (a) current, (b) syncing, (c) stopped; each shows the matching state and figures (quickstart §2).

### Tests for User Story 1 ⚠️

> Write these first and confirm they fail before T011.

- [X] T008 [P] [US1] Write failing tests in `tests/DigiByte.NodeApi.Tests/NodeStatusServiceTests.cs`, using a fake RPC delegate and a test `TimeProvider`:
  - 100 concurrent `GetAsync()` calls → exactly 1 health RPC; a second call within 5 s is served from cache; after 5 s one new reading is taken (FR-021, SC-008)
  - `getmempoolinfo` throws → `mempoolTxCount.available == false` while `state` stays `ok` (FR-002a)
  - health unreachable → `state == "unreachable"` and every `Figure` has `available == false`
  - RPC -28 → `starting`
  - lag > 3 → `syncing`
  - `syncProgress == blocks / headers`, and `null` when headers are unknown
  - DigiDollar off → `digiDollar.enabled == false` with no other DD fields
  - `oracleStale == true` when `age_seconds` > `NODEAPI_ORACLE_STALE_SECONDS` (default 1800)
  - a sub-call hanging past its timeout returns the previous snapshot with `refreshing == true` within 10 s (contract S5)
  - first call after startup with the health RPC hanging → returns within 10 s with `state == "unreachable"`, all figures unavailable, `refreshing == true` (contract S6)
- [X] T009 [P] [US1] Write failing tests in `tests/DigiByte.NodeApi.Tests/StatusEndpointTests.cs` for `GET /api/status` per [contracts/status-endpoint.md](contracts/status-endpoint.md):
  - 200 with the documented JSON shape for `ok`, `syncing` and `starting`; 503 with the full shape for `unreachable`
  - `Cache-Control: no-store`
  - the body never contains the configured DD wallet name, `dgb_fee_reserve`, peer addresses, the RPC host or the write key (FR-005, S3)
  - no key is needed in Production

### Implementation for User Story 1

- [X] T010 [P] [US1] Create the snapshot records in `src/DigiByte.NodeApi/Services/NodeStatusSnapshot.cs` exactly as in [data-model.md](data-model.md):
  - `NodeStatusSnapshot`: `state` enum `ok | syncing | starting | unreachable`; `network` `mainnet | testnet`; `nodeVersion`, `recommendedVersion`, `versionOk`; `blocks`, `headers`, `lag`; `syncProgress` (decimal? 0–1); `peers` (count only); `txindex`; `lastBlockAgeSeconds`; `mempoolTxCount`; `digiDollar`; `build`; `takenAt` (UTC); `refreshing`
  - `Figure<T>` = `{ value: T | null, available: bool }`
  - `DdStatus`: `enabled`; `deploymentActive?`; `indexBehind?`; `oraclePriceUsd` as `Figure<decimal>`; `oracleAgeSeconds?`; `oracleStale`
  - JSON camelCase
- [X] T011 [US1] Implement `src/DigiByte.NodeApi/Services/NodeStatusService.cs` (depends on T010; research R2):
  - singleton taking a `NodeRpcCall` delegate, `NodeHealthService`, `NodeConfig`, `DigiDollarConfig`, `DdIndexStatus` and `TimeProvider`
  - caches one snapshot for 5 s; a `SemaphoreSlim` lets only one refresh run at a time, and callers arriving mid-refresh get the previous snapshot with `refreshing = true`
  - with no snapshot yet, callers wait up to 10 s for the first refresh, then get an `unreachable` snapshot with every figure unavailable and `refreshing = true` (contract S6)
  - fetches each part separately in try/catch: health, `getbestblockhash` → `getblockheader(hash).time`, `getmempoolinfo.size`, and when DD is on `getdigidollardeploymentinfo.enabled`, `getoracleprice.price_usd|age_seconds` and the `DdIndexStatus.TipHeight` gap
  - per-call timeout so `GetAsync` returns within 10 s
  - stale threshold from env `NODEAPI_ORACLE_STALE_SECONDS` (default 1800)
- [X] T012 [US1] Create `src/DigiByte.NodeApi/Endpoints/StatusEndpoints.cs` with `MapStatusEndpoints()`:
  - `GET /api/status` returns the snapshot, 503 when `state == unreachable`
  - sets `Cache-Control: no-store`
  - adds `.WithSummary("Shared node status reading for the status page")` and `.WithTags("System")`
- [X] T013 [US1] Register `NodeStatusService` and map `StatusEndpoints` in `src/DigiByte.NodeApi/Program.cs`, beside the existing `/api/health` (leave `/api/health` unchanged)
- [X] T014 [P] [US1] Create the status page markup in `src/DigiByte.NodeApi/wwwroot/index.html`:
  - links only `assets/app.css` and `assets/status.js`, with no inline script or style (CSP)
  - `<html lang="en">`; all text in English, with no language switch (FR-019a)
  - a state badge, and figure rows for network, version (with a warning slot), height/headers/lag/progress, peers, txindex, last block age, mempool, the DigiDollar block (state, index behind, oracle price + age + stale marker), build and the last-checked time
  - pause/resume and refresh-now buttons
  - a link to `/console`
- [X] T015 [US1] Implement `src/DigiByte.NodeApi/wwwroot/assets/status.js` (depends on T014; research R9, R6a):
  - polls `/api/status` every 15 s (fixed) and never overlaps requests
  - shows "checking…" while a request is in flight
  - maps `ok`/`syncing`/`starting`/`unreachable` to Healthy/Syncing/Starting/Unreachable with text labels
  - on failure, names the cause: a 503 from NodeApi → "Unreachable: node not answering"; a 502 or 504, or no response at all → "Unreachable: Node API not reachable"; in both cases greys out the last values with their time and recovers on the next success (FR-004)
  - per-figure "unavailable" when `available == false`
  - a version warning when `versionOk == false`; "DigiDollar off" when DD is disabled; DigiDollar shown as healthy only when `deploymentActive && indexBehind == 0 && !oracleStale`
  - pause/resume/refresh-now controls
  - writes values with `textContent` only
- [X] T016 [US1] Add the offline page to `docker/node-proxy/Caddyfile` (research R6a, contract "node-proxy offline page"):
  - a `handle_errors 502 504` block; for `path / /index.html /console /console.html` only, `respond` with status 503, `Content-Type: text/html`, `Retry-After: 30` and a small inline HTML page with no scripts saying "Node API offline: the home node can't be reached right now."
  - every other path keeps Caddy's current empty 502, so the wallet and DigiPay see no change
  - a comment explaining why

**Checkpoint**: `dotnet test --filter "NodeStatusService|StatusEndpoint|Pages"` passes, and quickstart §2 passes in the in-app browser. US1 can ship as the MVP.

---

## Phase 4: User Story 2 - Try a public endpoint from the browser (Priority: P2)

**Goal**: A read-only console listing every route from the API's own OpenAPI document, sending public read requests, limited to 30 a minute per visitor.

**Independent Test**: In `/console`, send "block height" (it matches the status page) and "address balance" for a known address; a state-changing route has no send button and the server refuses it (quickstart §3).

### Tests for User Story 2 ⚠️

> Write these first and confirm they fail before T022.

- [X] T017 [P] [US2] Write a failing completeness test in `tests/DigiByte.NodeApi.Tests/ConsoleRouteCatalogTests.cs`:
  - enumerate `EndpointDataSource` for every `/api` route and assert each appears exactly once in `ConsoleRouteCatalog` (SC-004)
  - spot checks: `GET /api/wallet/newaddress` → `Change`; `POST /api/tx/broadcast` → `Change`; `POST /api/util/stop` → `Change`; `POST /api/address/balances` → `Read`; `POST /api/tx/decode` → `Read`; `POST /api/digidollar/addresses/utxos` → `Read`
  - an unknown route → `Change` (fail closed)
- [X] T018 [P] [US2] Write failing tests in `tests/DigiByte.NodeApi.Tests/ConsoleGuardTests.cs` per [contracts/console-guard.md](contracts/console-guard.md):
  - G2: a console-marked `POST /api/util/stop` **with a valid key** → 403 `{"error":"read-only console"}`, and the stub RPC server shows no `stop` call
  - G3: a console-marked public read → passes; a console-marked operator route without a key → the existing 401/503 (FR-015)
  - G1: the 31st console-marked request from one client within a minute → 429 with `Retry-After` and `retryAfterSeconds`; refused requests count too
  - an unmarked request from the same client after the limit → passes (SC-009)
  - two different clients (different `X-Visitor-IP` from a trusted peer) have separate budgets
  - SC-005: a theory over every `OperatorRouteGate.GatedPrefixes` entry and every `WalletScopedRoutes.WalletScopedTemplates` route (placeholders filled with sample values), sent console-marked with no key → 401, 403 or 503, and the stub RPC server records no call
- [X] T019 [P] [US2] Write failing tests in `tests/DigiByte.NodeApi.Tests/VisitorAddressTests.cs` (research R6):
  - a peer in 100.64.0.0/10 or loopback with `X-Visitor-IP: 203.0.113.7` → `RemoteIpAddress` becomes 203.0.113.7, and the console limiter keys on it
  - a peer outside those ranges (for example 192.168.1.20) sending `X-Visitor-IP` → the header is ignored
  - a trusted peer with an unparseable value → ignored
  - `X-Forwarded-For` alone has no effect
- [X] T020 [P] [US2] Write failing tests in `tests/DigiByte.NodeApi.Tests/OpenApiConsoleExtensionsTests.cs`:
  - `GET /openapi/v1.json` returns 200 in Production
  - every `/api` operation has a non-empty `summary`, a tag, `x-nodeapi-access` ∈ {`public`,`operator`,`wallet-scoped`} and `x-nodeapi-effect` ∈ {`read`,`change`}
  - `/api/network/peers` → `operator`; `/api/digidollar/send` → `wallet-scoped`
  - POST reads with examples carry `x-nodeapi-example`

### Implementation for User Story 2

- [X] T021 [P] [US2] Implement `src/DigiByte.NodeApi/Console/ConsoleRouteCatalog.cs` (research R4):
  - a static list of `(method, template, effect Read|Change, exampleBody?)` covering every route in `Endpoints/*.cs`, `Metrics/MetricsEndpoints.cs`, `/api/health` and `/api/status`
  - `Classify(method, path)` matches by template segments like `WalletScopedRoutes` and returns `Change` for anything unknown
  - example bodies for the POST reads: address utxos/balances, tx decode/testmempool, util verify, descriptor info/derive, and DD addresses/utxos, addresses/history and address/validate
- [X] T022 [US2] Implement `src/DigiByte.NodeApi/Console/ConsoleGuard.cs` (depends on T021):
  - middleware that acts only when the request has `X-NodeApi-Console`
  - checks in order: G1, a `MetricsRateLimiter(limit: 30)` instance keyed by `Connection.RemoteIpAddress`, answering 429 + `Retry-After` + `{"error":"console rate limit","retryAfterSeconds":n}`; then G2, `ConsoleRouteCatalog.Classify == Change` → 403 `{"error":"read-only console"}`; otherwise call next
  - lets CORS preflight (OPTIONS) through
  - never logs headers
- [X] T023 [US2] Implement `src/DigiByte.NodeApi/Middleware/VisitorAddress.cs` and wire into `src/DigiByte.NodeApi/Program.cs` (depends on T022; research R6):
  - `VisitorAddress` middleware, first in the pipeline: when `Connection.RemoteIpAddress` is in 100.64.0.0/10 or loopback and `X-Visitor-IP` parses as an `IPAddress`, set `Connection.RemoteIpAddress` to it; otherwise change nothing; never log the value
  - do **not** use `UseForwardedHeaders`
  - `ConsoleGuard`, with its own second `MetricsRateLimiter(limit: 30)` singleton (keyed or named), placed **before** `WriteKeyAuthMiddleware` and `OperatorRouteGate`
- [X] T024 [US2] Update `docker/node-proxy/Caddyfile` (after T016, same file; research R6):
  - a global `servers { trusted_proxies static private_ranges }` block, so `{client_ip}` is the real visitor behind Railway's edge
  - `header_up X-Visitor-IP {client_ip}` in the `reverse_proxy` block (this replaces any value the visitor sent)
  - comments explaining both
- [X] T025 [US2] Implement `src/DigiByte.NodeApi/Console/NodeApiOperationTransformer.cs` (depends on T021):
  - an `IOpenApiOperationTransformer` adding `x-nodeapi-access` (from `OperatorRouteGate.IsGated` → `operator`, `WalletScopedRoutes.IsWalletScoped` → `wallet-scoped`, else `public`), `x-nodeapi-effect` (from `ConsoleRouteCatalog`) and `x-nodeapi-example`
  - register it with `AddOpenApi(o => o.AddOperationTransformer<...>())`, and move `app.MapOpenApi()` out of the Development-only block in `src/DigiByte.NodeApi/Program.cs`
- [X] T026 [P] [US2] Add `.WithSummary("...")`, one plain sentence each, to every route in `src/DigiByte.NodeApi/Endpoints/BlockchainEndpoints.cs`, `AddressEndpoints.cs` and `TransactionEndpoints.cs`
- [X] T027 [P] [US2] Add `.WithSummary("...")` to every route in `src/DigiByte.NodeApi/Endpoints/NetworkEndpoints.cs`, `UtilityEndpoints.cs`, `MiningEndpoints.cs`, `FaucetEndpoints.cs` and `src/DigiByte.NodeApi/Metrics/MetricsEndpoints.cs`
- [X] T028 [P] [US2] Add `.WithSummary("...")` to every route in `src/DigiByte.NodeApi/Endpoints/DigiDollarEndpoints.cs`, `WalletEndpoints.cs`, `KeyEndpoints.cs`, `PsbtEndpoints.cs` and `DescriptorEndpoints.cs`, and to `/api/health` in `Program.cs`
- [X] T029 [P] [US2] Create the console markup in `src/DigiByte.NodeApi/wwwroot/console.html`:
  - links only `assets/app.css` and `assets/console.js`
  - `<html lang="en">`; all text in English, with no language switch (FR-019a)
  - regions: an endpoint list grouped by area with a filter box; a detail pane (method, path, summary, access badge, effect badge, parameter fields, body editor); a response pane (status, time, collapsible headers, body, download); a history list; a link back to `/`
  - all controls reachable by keyboard (FR-019b)
- [X] T030 [US2] Implement `src/DigiByte.NodeApi/wwwroot/assets/console.js` (depends on T029):
  - loads `/openapi/v1.json` and builds `EndpointDescription` entries (area from tag; `parameters[]` `{name, in: path|query, type, required}`; `bodyExample`; `access`; `effect`)
  - required-field and JSON-body checks before sending (FR-009)
  - sends to the same origin only, with `X-NodeApi-Console: 1` (FR-013)
  - measures the duration; pretty-prints JSON, otherwise shows text labelled "not JSON"; collapses or downloads large bodies without freezing the page
  - shows the API's error body on 4xx/5xx, marked as an error; on 429, shows the wait time from `retryAfterSeconds` and doesn't retry
  - `effect == change` → "read-only console: cannot be sent from here", with no send button
  - "copy as command" builds a `curl` line
  - history: last 20 `TestRequest`s, oldest dropped first, with re-run
  - renders with `textContent` only

**Checkpoint**: The US2 tests pass, the whole NodeApi suite stays green (FR-020), and quickstart §3 public rows pass.

---

## Phase 5: User Story 3 - Test operator-only endpoints with the operator key (Priority: P3)

**Goal**: The operator can enter the key for the current tab only and use it on operator-only **read** routes. The key never leaks or persists.

**Independent Test**: Without a key, "peers" is refused; with the key, it returns the peer list; after reload the key is gone; `util/stop` still can't be sent (quickstart §3, last rows).

**Depends on**: US2 (same page and script).

### Tests for User Story 3 ⚠️

- [X] T031 [P] [US3] Extend `tests/DigiByte.NodeApi.Tests/ConsoleGuardTests.cs`:
  - a console-marked `GET /api/network/peers` with the valid key → 200 (Story 3 #2)
  - with a wrong key → 401, and the response body does not contain the sent key
  - console-marked `POST /api/wallet/send`, `/api/digidollar/mint` and `/api/keys/import/privkey` with a valid key → 403 (Story 3 #4)
- [X] T032 [P] [US3] Add a static check in `tests/DigiByte.NodeApi.Tests/PagesTests.cs`: `wwwroot/assets/console.js` contains no `localStorage`, `sessionStorage` or `document.cookie` (FR-014, SC-006)

### Implementation for User Story 3

- [X] T033 [US3] Add the key field to `src/DigiByte.NodeApi/wwwroot/console.html`: `type="password"`, `autocomplete="off"`, a "forget key" button, and a note that it's kept for this tab only
- [X] T034 [US3] Extend `src/DigiByte.NodeApi/wwwroot/assets/console.js` (depends on T033; research R7):
  - keep the key in one module-scope variable only, and clear the input field once it's read
  - send `X-NodeApi-Key` only when a key is set and the route's `access ≠ public`
  - with no key, show `operator` / `wallet-scoped` routes as locked, explaining that the endpoint needs the operator key
  - "forget key" clears the variable and the field
  - history stores `usedKey: true|false`, never the key
  - copy-as-command writes `-H "X-NodeApi-Key: <OPERATOR_KEY>"`
  - change routes stay unsendable even with the key

**Checkpoint**: All three stories work; quickstart §3 passes in full.

---

## Phase 6: Polish & Cross-Cutting Concerns

- [X] T035 [P] Update `docs/HOME_NODE.md`:
  - the status page (`/`) and console (`/console`)
  - the Caddyfile changes (`trusted_proxies`, `X-Visitor-IP`, the offline page for the page addresses) and why they're needed
  - `NODEAPI_ORACLE_STALE_SECONDS`
  - that the console is read-only and limited to 30 requests a minute
  - that the usage-counter and faucet limits now count per visitor behind the proxy (before, all visitors shared one bucket)
- [X] T036 [P] Update `docs/ARCHITECTURE.md`: NodeApi now serves two static pages and a public `/api/status` and `/openapi/v1.json`; the wallet doesn't depend on them
- [X] T037 Run `dotnet build src/src.sln` and `dotnet test tests/DigiByte.NodeApi.Tests`; all green (constitution merge gate, SC-007)
- [ ] T038 Run [quickstart.md](quickstart.md) §1–§3 against a local NodeApi in the in-app browser, including 375 px width, dark mode, keyboard-only use and DevTools storage/network checks. Measure and write into the PR description: the time from opening `/` to the first status shown (SC-001, must be under 5 s; measure with a DevTools Performance recording) and the time to complete an "address balance" request starting from a fresh `/console` (SC-003, must be under 1 minute)
- [X] T039 Check the oracle stale default against real mainnet `getoracleprice.age_seconds` values; if 1800 s is wrong, adjust the default in `NodeStatusService.cs` and in `research.md` R9. *Done 2026-12-07: mainnet sends `last_update_time` and `is_stale`, not `age_seconds`; the age is now worked out from the time and the node's `is_stale` is honoured (R9). 1800 s kept.*
- [ ] T040 Open the PR (title `feat(nodeapi): status page and read-only test console`). Flag it **security-relevant** for the new page CSP, `ConsoleGuard`, `X-Visitor-IP` trust and the Caddyfile changes (constitution), and link the spec.
- [ ] T041 After deploy, run quickstart §4 behind `nodeapi.dgbwallet.app`: the offline page appears when NodeApi is stopped, two networks get separate budgets, no key appears in the Railway logs, and the wallet works as before

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: none.
- **Foundational (Phase 2)**: after Setup; **blocks all stories** (page serving, headers, CSS, test host).
- **US1 (Phase 3)**: after Foundational. Independent of US2/US3.
- **US2 (Phase 4)**: after Foundational. Independent of US1 (it links to `/`, but the link isn't needed to test it).
- **US3 (Phase 5)**: after US2, since it extends `console.html`, `console.js` and `ConsoleGuardTests.cs`.
- **Polish (Phase 6)**: after the stories you're shipping.

### Within each story

Tests → records/catalogue → service/middleware → Program wiring → page markup → page script.

### Task-level dependencies worth noting

- T005 → T006 (Program uses the middleware)
- T010 → T011 → T012 → T013
- T014 → T015
- T021 → T022 → T023; T021 → T025
- T016 → T024 (both edit `docker/node-proxy/Caddyfile`)
- T029 → T030 → T033 → T034
- T006, T013, T023 and T025 all edit `Program.cs`: do them one after another, never in parallel.

---

## Parallel Example: User Story 1

```text
# Tests together:
T008 NodeStatusServiceTests.cs
T009 StatusEndpointTests.cs
# Then, in parallel with the service work:
T010 NodeStatusSnapshot.cs   |   T014 wwwroot/index.html
```

## Parallel Example: User Story 2

```text
# Tests together:
T017 ConsoleRouteCatalogTests.cs   T018 ConsoleGuardTests.cs
T019 VisitorAddressTests.cs      T020 OpenApiConsoleExtensionsTests.cs
# Independent files together:
T021 ConsoleRouteCatalog.cs   T029 console.html
T026 / T027 / T028 route summaries (three disjoint file sets)
```

---

## Implementation Strategy

### MVP first (User Story 1 only)

1. Phase 1 + Phase 2.
2. Phase 3 (US1): the status page and `/api/status`.
3. **Stop and validate** with quickstart §2. This alone answers "is the node up and caught up?" and can be deployed.

### Incremental delivery

1. Setup + Foundational → pages served safely.
2. US1 → deploy (MVP).
3. US2 → deploy together with the Caddyfile change (T024), so the per-visitor limit works behind the proxy.
4. US3 → deploy.
5. Polish → docs, the full quickstart and the PR flag.

---

## Notes

- `[P]` = different files and no dependency on an unfinished task.
- Never let a task add a way past `WriteKeyAuthMiddleware` / `OperatorRouteGate`; `ConsoleGuard` may only refuse more (FR-015).
- Commit after each task or logical group, using Conventional Commits; don't push without the user's go-ahead.
