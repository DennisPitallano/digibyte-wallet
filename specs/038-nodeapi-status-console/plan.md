# Implementation Plan: Node API Status Page & Test Console

**Branch**: `feature/038-nodeapi-status-console` (to be created from `main`) | **Date**: 2026-12-06 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/038-nodeapi-status-console/spec.md`

## Summary

NodeApi serves two plain, self-hosted pages from its own address: a status page at `/` and a read-only test console at `/console`.

- **Status page**: reads a new public `GET /api/status`, served from one shared reading of the node that's refreshed at most every 5 s. It covers health, sync, peers, version, time since the last block, mempool count, and DigiDollar state with the oracle price and its age.
- **Console**: builds its endpoint list from the OpenAPI document, which is now served in every environment and tagged with each route's access level and read/change effect.
- **Server-side guard**: a new `ConsoleGuard` acts only on console-marked requests. It refuses any route that changes state, even with the operator key, and limits console traffic to 30 requests a minute per visitor. The wallet's own requests aren't touched.
- **Real client address**: the per-visitor limit needs the visitor's real address, so the node-proxy (Caddy) and NodeApi are set up to pass it through from trusted hops only.

## Technical Context

**Language/Version**: C# / .NET 10 (`net10.0`) for the server; plain HTML, CSS and ES2020 JavaScript modules for the pages (no framework, no build step).

**Primary Dependencies**:
- Existing: ASP.NET Core minimal APIs, `Microsoft.AspNetCore.OpenApi` 10.0.11.
- None new. Scalar stays Development-only.

**Storage**: None new. The snapshot cache and rate-limit windows live in memory. The browser keeps history and the key in tab memory only.

**Testing**: xUnit in `tests/DigiByte.NodeApi.Tests`, with a real `WebApplication` on a random port (the existing `MetricsEndpointsTests` pattern). In-browser checks per [quickstart.md](quickstart.md).

**Target Platform**: The NodeApi Linux container on the operator's home machine, reached through the Railway node-proxy (Caddy + Tailscale), plus local `dotnet run`. Pages target current evergreen browsers on desktop and mobile.

**Project Type**: Web service (an existing ASP.NET minimal API) with static pages.

**Performance Goals**:
- At most 1 status reading every 5 s, whatever the number of viewers (SC-008).
- `/api/status` answers in under 10 s even when the node hangs.
- The page paints a status within 5 s of opening (SC-001).

**Constraints**:
- No third-party resources (FR-018, strict CSP).
- No change to existing endpoints' paths, responses or protection (FR-020).
- The key is never persisted (FR-014).
- The console can't change state (FR-016).

**Scale/Scope**: One operator plus a handful of occasional visitors, about 100 routes in the catalogue, 2 pages.

## Constitution Check

*GATE: checked before Phase 0, re-checked after Phase 1.*

| Principle / rule | Assessment | Result |
|------------------|------------|--------|
| I. Self-custody | Touches no user keys or seeds. The operator key is the server's own access key, held in tab memory only. | ✅ Pass |
| II. In-browser cryptography / server roles | NodeApi stays a public-chain relay. The pages read from it; it's never part of a signing flow. The console can't broadcast or sign (`tx/broadcast` and `wallet/sign` are classified `Change`). | ✅ Pass |
| III. Test-first for Crypto & Wallet | No change to `DigiByte.Crypto` or `DigiByte.Wallet`. Tests are still added for the new middleware and service (research R10). | ✅ N/A (tests still included) |
| IV. Boundary discipline | All code is inside `DigiByte.NodeApi` (+ Caddyfile). No new project references. The wallet doesn't depend on the pages. | ✅ Pass |
| V. Resilience | The wallet's core flows don't use `/api/status`, `/console` or `ConsoleGuard` (unmarked requests skip it). The pages define their own degraded state (Unreachable, stale, per-figure unavailable). | ✅ Pass |
| Content Security Policy | The pages ship a CSP of `'self'` only. The wallet's CSP is untouched. | ✅ Pass. **Flag as security-relevant in the PR** (new CSP) |
| Secret hygiene | The key isn't logged (Caddy already drops request headers; NodeApi doesn't log headers) and isn't persisted on the client. | ✅ Pass |
| Auth boundary | No new way past the key gates. `ConsoleGuard` only refuses more. `X-Visitor-IP` is trusted only from the tailnet range and loopback (research R6). | ✅ Pass. **Flag as security-relevant in the PR** (auth-adjacent middleware, forwarded headers) |
| Documentation | Update `docs/HOME_NODE.md` (pages, the Caddy `trusted_proxies` / `X-Visitor-IP` / offline-page changes, `NODEAPI_ORACLE_STALE_SECONDS`) and `docs/ARCHITECTURE.md` (NodeApi now serves pages). | Planned |
| Branching | Implement on `feature/038-nodeapi-status-console` from `main`. The current checkout is `fix/digidollar-rescan`, which isn't merged yet. | Planned |

**Post-design re-check** (updated after `/speckit-analyze`: research R6 now uses one `X-Visitor-IP` header instead of `X-Forwarded-For`, and R6a adds the offline page in Caddy): Phase 1 brought in nothing new. The one finding beyond the spec is research R6: the per-visitor metrics limit already lumps all visitors together behind the proxy, and the forwarded-headers fix corrects that as a side effect. It's recorded here as known scope, not scope creep. ✅ Gate passes.

## Project Structure

### Documentation (this feature)

```text
specs/038-nodeapi-status-console/
├── spec.md
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/
│   ├── status-endpoint.md   # GET /api/status
│   └── console-guard.md     # X-NodeApi-Console rules, /openapi/v1.json extensions, page headers
├── checklists/requirements.md
└── tasks.md             # /speckit-tasks (not created here)
```

### Source Code (repository root)

```text
src/DigiByte.NodeApi/
├── Program.cs                         # + VisitorAddress, static files, page headers, OpenAPI in all envs,
│                                      #   ConsoleGuard before the key gates, /api/status
├── Services/
│   └── NodeStatusService.cs           # NEW: shared 5 s snapshot, single-flight refresh, partial failures
├── Endpoints/
│   ├── StatusEndpoints.cs             # NEW: GET /api/status
│   └── *.cs                           # + .WithSummary(...) on every route
├── Console/
│   ├── ConsoleRouteCatalog.cs         # NEW: Read/Change classification + example bodies
│   ├── ConsoleGuard.cs                # NEW: middleware, read-only refusal + 30/min limit for X-NodeApi-Console
│   └── NodeApiOperationTransformer.cs # NEW: x-nodeapi-access / -effect / -example on OpenAPI operations
├── Middleware/
│   ├── PageSecurityHeaders.cs         # NEW: CSP etc. on / , /console, /assets/*
│   └── VisitorAddress.cs              # NEW: X-Visitor-IP from a trusted hop → RemoteIpAddress
└── wwwroot/                           # NEW
    ├── index.html                     # status page
    ├── console.html                   # test console
    └── assets/
        ├── app.css                    # light/dark, mobile-first
        ├── status.js
        └── console.js

docker/node-proxy/Caddyfile            # + trusted_proxies, header_up X-Visitor-IP, offline page for / and /console

tests/DigiByte.NodeApi.Tests/
├── NodeStatusServiceTests.cs          # NEW
├── StatusEndpointTests.cs             # NEW
├── ConsoleRouteCatalogTests.cs        # NEW (completeness over EndpointDataSource)
├── ConsoleGuardTests.cs               # NEW
├── VisitorAddressTests.cs             # NEW
├── OpenApiConsoleExtensionsTests.cs   # NEW
└── PagesTests.cs                      # NEW (served, CSP present, no external URLs in the files)

docs/HOME_NODE.md, docs/ARCHITECTURE.md   # updated
```

**Structure Decision**: Everything lives in the existing `DigiByte.NodeApi` project and its test project, plus one line block in the node-proxy Caddyfile. The new `Console/` folder groups the console-specific server code next to the existing `Middleware/` and `Metrics/` folders. The pages are static files under `wwwroot/`, published by the existing Dockerfile with no changes to it.

## Delivery order

Matches the spec's priorities; each slice can ship on its own:

1. **P1, status page**: `NodeStatusService`, `/api/status`, `index.html` + `status.js`, page headers, the Caddy offline page, tests.
2. **P2, public console**: OpenAPI in all environments with the transformer, `ConsoleRouteCatalog`, `ConsoleGuard` (read-only + limit), VisitorAddress + Caddyfile, `console.html` + `console.js`, tests.
3. **P3, operator key**: the key field, locked/unlocked display, forget-key, placeholders in history and copied commands.

## Complexity Tracking

No constitution violations, so nothing to justify.
