# Research: Node API Status Page & Test Console

**Feature**: [spec.md](spec.md) · **Date**: 2026-12-06

Each decision below resolves an open point from the plan's Technical Context. Code references are as of commit `00a9b80`.

## R1. Where the pages live and how they are served

- **Decision**: Static files (`index.html`, `console.html`, one CSS file, two small JS files) in a new `src/DigiByte.NodeApi/wwwroot/`, served by NodeApi itself with `UseDefaultFiles()` + `UseStaticFiles()`. `/` serves the status page; `/console` serves the console. No front-end framework and no build step.
- **Rationale**: FR-017 needs the pages on the public deployment, and the spec's Assumptions put them on the API's own address. NodeApi already ships as one container (`docker/node-api/Dockerfile`, `dotnet publish` copies `wwwroot`), so nothing new is deployed. Two small pages don't justify Blazor or a JS toolchain. Plain files also make FR-018 (no third-party resources) easy to check.
- **Alternatives considered**: A Blazor page in `DigiByte.Web` (rejected: it ties the node page to the wallet, and FR-013 wants requests to go to the address the page came from). A separate container (rejected: one more thing to deploy behind the home proxy). Turning on the existing Scalar reference in production (rejected: it loads scripts from a CDN, which FR-018 forbids, and it can send any request, which breaks FR-016).

## R2. Data for the status page: one shared reading

- **Decision**: A new public endpoint `GET /api/status`, backed by a singleton `NodeStatusService`. The service holds the last snapshot and refreshes it at most once every 5 seconds. Only one refresh runs at a time (a `SemaphoreSlim` gate); callers that arrive mid-refresh get the previous snapshot plus a `refreshing` flag. When there is no previous snapshot yet (first request after startup), the caller waits for that first refresh up to 10 s; if it hasn't finished, the answer is 503 with `state: unreachable`, every figure `available: false` and `refreshing: true`. The snapshot combines:
  - `NodeHealthService.GetAsync()` (already used by `/api/health`): state, version, blocks, headers, lag, peers, txindex.
  - `getbestblockhash` → `getblockheader` → `time`, for time since the last block.
  - `getmempoolinfo` → `size`, for the mempool count.
  - When DigiDollar is on: `getoracleprice` (`price_usd`, `age_seconds`), `getdigidollardeploymentinfo` (`enabled`), and `DdIndexStatus.TipHeight` against the node height (index caught up).
- Each part is fetched separately, so one failing call marks only that figure as unavailable (FR-002a). Only a health result of `unhealthy` turns the whole snapshot to Unreachable.
- **Rationale**: FR-021 and SC-008 say 100 viewers must cost the node the same as one, which means caching on the server. Browser caching alone wouldn't do it. A dedicated endpoint also keeps FR-005 easy to check: the page only shows what this one response carries, and the response leaves out the wallet name, fee reserve and peer details.
- **Alternatives considered**: Having the page call `/api/health`, `/api/network/mempool`, `/api/digidollar/health` and `/api/digidollar/oracle/price` itself (rejected: four uncached calls per viewer every 15 seconds, which fails SC-008; also, `/api/digidollar/health` calls the node wallet's `getbalance` on every request). Adding caching to `/api/health` (rejected: FR-020 forbids changing existing endpoints, and the health check depends on that endpoint being fresh).

## R3. Endpoint list for the console

- **Decision**: Serve the ASP.NET OpenAPI document in every environment at `/openapi/v1.json` (today it's only served in Development). Add an OpenAPI **operation transformer** that puts three extensions on each operation:
  - `x-nodeapi-access`: `public`, `operator` (from `OperatorRouteGate.IsGated`) or `wallet-scoped` (from `WalletScopedRoutes.IsWalletScoped`).
  - `x-nodeapi-effect`: `read` or `change` (from the new `ConsoleRouteCatalog`, R4).
  - `x-nodeapi-example`: an example body for POST reads, where one is defined.
  The console builds its list from this document. Short summaries are added with `.WithSummary(...)` on the route maps (today no route has one).
- **Rationale**: FR-007 wants the list to come from the API's own description, so new routes show up automatically (SC-004). The OpenAPI generator already reads route parameters and types. The extensions keep the protection rules in one place, the existing middleware lists, so the console and the server can't disagree. The document only describes routes that are already public in the open-source repository; it carries no secrets.
- **Alternatives considered**: A hand-written JSON catalogue (rejected: it drifts from the real routes, failing FR-007). A custom catalogue built from `EndpointDataSource` (rejected: it would redo the parameter and type work the OpenAPI package already does).

## R4. Keeping the console read-only (FR-016)

- **Decision**: A new static `ConsoleRouteCatalog` classifies every mapped route as `Read` or `Change`, by method and template, the same way `WalletScopedRoutes` does. Two consequences:
  1. The **HTTP method does not decide this**. `GET /api/wallet/newaddress` changes the wallet; `POST /api/address/balances`, `/api/tx/decode`, `/api/tx/testmempool`, `/api/util/verify`, `/api/descriptor/info|derive` and the DigiDollar `addresses/utxos|history` and `address/validate` routes only read. `POST /api/tx/broadcast` counts as `Change`. So does `GET /api/keys/dump/{address}`: it changes nothing, but it reveals a private key, so the console never sends it.
  2. A unit test enumerates `EndpointDataSource` and **fails if any route is not classified**. A route that hasn't been classified is treated as `Change` (fail closed).
- **Enforcement is server-side too**: console requests carry the header `X-NodeApi-Console: 1` (R5). A new `ConsoleGuard` middleware answers `403 {"error":"read-only console"}` to any console-marked request on a `Change` route, before it reaches the operator gate. The browser hiding the send button is only a convenience.
- **Rationale**: The spec rules out sending changes "with or without the operator key". Hiding the button on the client is not enough, because the operator key in the tab would make such a request succeed. The server-side refusal covers that.
- **Alternatives considered**: Classifying by HTTP method (rejected: gets the cases above wrong). Leaving change routes out of the OpenAPI document (rejected: FR-016 wants them listed for reference, and the wallet's own clients aren't affected either way).

## R5. Telling console traffic apart and limiting it (FR-022)

- **Decision**: The console marks every request with the header `X-NodeApi-Console: 1`. `ConsoleGuard` applies a per-client fixed-window limit of 30 requests a minute **only to requests carrying that header**, reusing the existing `MetricsRateLimiter` class (a second instance, `limit: 30`). Past the limit it answers `429` with `Retry-After` and `{"error":"console rate limit","retryAfterSeconds":n}`. Requests without the header go through untouched, so the wallet and DigiPay are never affected (SC-009, FR-020). `/api/status` isn't limited: it's cheap thanks to the shared reading.
- **Rationale**: This is the smallest change that keeps existing endpoints exactly as they are. Someone who leaves off the header is just calling the API directly, which they can already do; the limit protects the node from the console form, as the clarification asked.
- **Alternatives considered**: Sending console requests through a server-side `/console/proxy` endpoint (rejected: more code and a second request path for every call, with the same result). Limiting all public endpoints (rejected in clarification Q4).

## R6. The real client address behind the proxy

- **Finding**: Requests reach NodeApi from the node-proxy over the tailnet, so `Connection.RemoteIpAddress` is the proxy's tailnet address for every visitor. `MetricsRateLimiter` therefore already lumps all visitors into one bucket in production. `X-Forwarded-For` can't fix this as it stands:
  - Caddy's default `reverse_proxy` replaces the header with its own peer address (Railway's edge) unless `trusted_proxies` is set.
  - With `trusted_proxies`, Caddy keeps Railway's value and **appends** its peer (Railway's edge, a private address). ASP.NET's forwarded-headers middleware reads from the right, so trusting only the tailnet range would stop at that edge address: everyone shares one bucket again. Trusting all private ranges would fix that, but it would also let any device on the home LAN fake an address.
- **Decision**:
  1. In `docker/node-proxy/Caddyfile`, set `trusted_proxies static private_ranges` in the global `servers` options, so Caddy's `{client_ip}` is the real visitor. Then send it on with `header_up X-Visitor-IP {client_ip}`. `header_up` replaces any `X-Visitor-IP` the visitor sent.
  2. In NodeApi, a small `VisitorAddress` middleware placed first in the pipeline. When the connection comes from 100.64.0.0/10 (Tailscale) or loopback **and** `X-Visitor-IP` parses as an IP, it sets `Connection.RemoteIpAddress` to that value. Otherwise it changes nothing. ASP.NET's `UseForwardedHeaders` isn't used.
  3. Tests: a trusted peer with `X-Visitor-IP: 203.0.113.7` → keyed on 203.0.113.7; an untrusted peer with the same header → ignored; a trusted peer with a garbage value → ignored.
- **Rationale**: Caddy already does the work of finding the real client through Railway's edge. One explicit header from one trusted hop is simpler to reason about and to test than a multi-hop `X-Forwarded-For` chain.
- **Side effect**: The metrics limiter and the faucet (which reads `RemoteIpAddress`) start counting per visitor as intended. That fixes an existing gap and changes nothing for well-behaved clients. It's noted in the plan as known scope.

## R6a. When the home machine is off

- **Finding**: The pages are served by NodeApi on the home machine. When that machine is off, Caddy can't reach it and answers 502 for every path, so the pages can't load fresh.
- **Decision**:
  - In the Caddyfile, a `handle_errors 502 504` block answers **only** the page addresses (`/`, `/index.html`, `/console`, `/console.html`) with a small built-in HTML page: "Node API offline: the home node can't be reached right now", no scripts, with a `Retry-After`. Every other path keeps its current empty 502, so the wallet and DigiPay see no change.
  - The status page, when already open, tells the failures apart: a 503 from `/api/status` means "node not answering"; a 502 or 504, or no response at all, means "Node API not reachable".
- **Rationale**: This is the only way to say something useful on a fresh load while the home machine is off, without moving the pages off the home machine.

## R7. The operator key in the browser (FR-014, SC-006)

- **Decision**: The key lives in a JS variable in the console page's module scope only. There's no `localStorage`, no `sessionStorage` and no cookie; reloading or closing the tab forgets it. The input is `type="password"` with `autocomplete="off"`. A "forget key" button clears the variable and the field. History entries and "copy as command" put `<OPERATOR_KEY>` in place of the key.
- **Rationale**: "This tab only" with nothing left behind means memory only. `sessionStorage` would survive a reload, and that counts as leftover storage under SC-006.
- **Server side**: Caddy already drops request headers from its log (Caddyfile `request>headers delete`). NodeApi doesn't log request headers. Nothing to change; the quickstart checks it.

## R8. Page security headers (FR-018)

- **Decision**: Responses for `/`, `/console` and the static assets get:
  - `Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'`
  - `X-Content-Type-Options: nosniff`
  - `Referrer-Policy: no-referrer`
- **Rationale**: These enforce "no third-party resources" (FR-018) and same-address requests (FR-013) in the browser itself, and they block clickjacking of the key field. API responses keep their current headers (FR-020).

## R9. Refresh, stale data and the build

- **Decision**: The page polls `/api/status` every 15 seconds (FR-003), with pause, resume and refresh-now controls. It never starts a new request while one is in flight. On a failed fetch, a 503, or `state: unreachable`, it shows Unreachable with the last snapshot greyed out and its time (FR-004). It names the cause: a 503 means "node not answering"; a 502 or 504, or no response, means "Node API not reachable" (R6a). Worst case, a change shows within 30 s: a 15 s poll, plus a reading up to 5 s old, plus the 10 s time limit (SC-002). The build comes from `BuildInfo.Commit`, already shown in `/api/health`.
- **Oracle "stale"**: `DdHealthMapper.MapOracle` has no staleness rule; it only turns the price age into a height. So the snapshot marks the price stale when `age_seconds` exceeds a threshold: 1800 s (30 minutes) by default, overridable with the env var `NODEAPI_ORACLE_STALE_SECONDS`. The default is a guess at "a few missed oracle rounds". Check it against real `age_seconds` values on mainnet during implementation.
- **Checked on mainnet (2026-12-07)**: DigiByte Core's `getoracleprice` has no `age_seconds`. It sends `last_update_time` (unix seconds), `last_update_height`, `validity_blocks` (20) and its own `is_stale`. The age is now now − `last_update_time` (0 if in the future; `age_seconds` is still used if a node sends it), in `DdHealthMapper.ReadOracleAge`, shared by the status page and `/api/digidollar/health`. The price is stale when the node says `is_stale: true` or the age is over the threshold; with no time, the node's `is_stale` alone decides. The 1800 s default stays: the node's own rule (20 blocks, about 5 minutes) is stricter and already counts.

## R10. Testing approach

- **Server**: xUnit tests in `tests/DigiByte.NodeApi.Tests`, starting a real `WebApplication` on a random port, as `MetricsEndpointsTests` already does. The existing endpoints call `DigiByteRpcClient` directly, so the test host points it at a small stub JSON-RPC server inside the test that answers canned results and counts calls per method. `NodeStatusService` additionally takes a delegate so its own tests need no server. Tests cover:
  - `NodeStatusService`: single refresh under concurrent callers, partial failure, unreachable.
  - `/api/status`: response shape, and no wallet name, peers or reserve in it.
  - `ConsoleRouteCatalog`: completeness test over `EndpointDataSource`.
  - `ConsoleGuard`: read-only refusal with and without a key (the stub shows the RPC was never called), the 30-a-minute limit, and no effect on unmarked requests.
  - SC-005: a loop over every `OperatorRouteGate.GatedPrefixes` entry and every `WalletScopedTemplates` route, sent with the console header and no key, expecting 401, 403 or 503 and no RPC call.
  - `VisitorAddress` trust (R6).
  - OpenAPI extensions present on every operation.
  - Static pages served with the CSP header.
- **Browser**: manual and automated steps in [quickstart.md](quickstart.md), using the in-app browser against a local NodeApi.
- **Constitution III**: The feature touches only `DigiByte.NodeApi`, not `DigiByte.Crypto` or `DigiByte.Wallet`, so the test-first gate doesn't apply. The middleware tests above still go in the same change.
