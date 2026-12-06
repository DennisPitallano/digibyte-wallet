# Contract: console requests (`X-NodeApi-Console`)

The console marks every request it sends with:

```http
X-NodeApi-Console: 1
```

plus `X-NodeApi-Key: <key>` only when the operator has entered one.

`ConsoleGuard` middleware runs **before** `WriteKeyAuthMiddleware` and `OperatorRouteGate`, and acts **only** on requests that carry `X-NodeApi-Console`. Requests without the header are passed on untouched (FR-020, SC-009).

## Rules, in order

| # | Condition | Response | Spec |
|---|-----------|----------|------|
| G1 | Client is over 30 console requests in the current minute | `429`, `Retry-After: <s>`, `{"error":"console rate limit","retryAfterSeconds":<s>}` | FR-022 |
| G2 | Route is classified `Change`, or not classified at all | `403 {"error":"read-only console"}`, even with a valid operator key | FR-016 |
| G3 | Otherwise | Passed on; the existing key gates then apply exactly as today (401 / 503 for missing or wrong key) | FR-015 |

- The client address is `X-Visitor-IP`, which the node-proxy sets from Caddy's `{client_ip}`. NodeApi trusts it only when the connection comes from 100.64.0.0/10 or loopback; otherwise it uses the connection address (research R6). The address is used only as an in-memory key for the window.
- G1 counts every console-marked request, refused ones included, so retrying a refused request can't get around the limit.
- `/api/status`, `/openapi/v1.json` and the static pages never carry the header. They aren't counted.
- CORS: no change. The pages are served from the same address, so their requests are same-origin.

# Contract: `GET /openapi/v1.json`

Served in every environment (it used to be Development only). It's the standard ASP.NET OpenAPI 3.1 document, plus these extensions on every operation:

| Extension | Values | Source |
|-----------|--------|--------|
| `x-nodeapi-access` | `public` \| `operator` \| `wallet-scoped` | `OperatorRouteGate.IsGated`, `WalletScopedRoutes.IsWalletScoped` |
| `x-nodeapi-effect` | `read` \| `change` | `ConsoleRouteCatalog` |
| `x-nodeapi-example` | JSON (POST reads only) | `ConsoleRouteCatalog` |

Every operation has a `summary`, used as the console's one-line description, and a tag, used as the console's area. A test fails if any `/api` operation is missing either extension or the summary (SC-004).

# Contract: pages

| Path | Serves |
|------|--------|
| `/` | Status page (`wwwroot/index.html`) |
| `/console` | Test console (`wwwroot/console.html`) |
| `/assets/*` | `app.css`, `status.js`, `console.js` |

Headers on these responses (research R8):

```http
Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'
X-Content-Type-Options: nosniff
Referrer-Policy: no-referrer
```

Development keeps Scalar at `/scalar`, unchanged.

# Contract: node-proxy offline page

When the node-proxy can't reach NodeApi (Caddy upstream error 502 or 504):

| Path | Response |
|------|----------|
| `/`, `/index.html`, `/console`, `/console.html` | `503`, `Content-Type: text/html`, `Retry-After: 30`, a small built-in page with no scripts: "Node API offline: the home node can't be reached right now." |
| anything else | unchanged: Caddy's current 502, empty body |

An already-open status page reads a 502 or 504 from `/api/status`, or no response, as "Node API not reachable", and a 503 from NodeApi as "node not answering" (research R6a).
