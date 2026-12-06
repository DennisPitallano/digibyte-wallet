# Quickstart: validating the status page & console

These are run and check steps that prove the feature works. Contracts: [status-endpoint.md](contracts/status-endpoint.md), [console-guard.md](contracts/console-guard.md). Entities: [data-model.md](data-model.md).

## Prerequisites

- .NET 10 SDK.
- A reachable DigiByte node (testnet is fine) with RPC credentials, or none at all for the "unreachable" checks.
- For checks done as Production: set `NODEAPI_WRITE_KEY` to a throwaway test value of your own.

## 1. Automated tests

```powershell
dotnet test tests/DigiByte.NodeApi.Tests --filter "FullyQualifiedName~Status|FullyQualifiedName~Console|FullyQualifiedName~VisitorAddress|FullyQualifiedName~OpenApi"
```

Expected: all pass, including:
- every `/api` route is classified in `ConsoleRouteCatalog`, and its OpenAPI operation has `x-nodeapi-access`, `x-nodeapi-effect` and a summary (SC-004);
- 100 concurrent `/api/status` calls → exactly one health RPC within 5 s (SC-008);
- a console-marked `POST /api/util/stop` **with** a valid key → 403 (FR-016);
- the 31st console request in a minute → 429; an unmarked request from the same client → passes (SC-009);
- `X-Visitor-IP` is used only from a tailnet or loopback peer, and ignored from any other peer (R6);
- every gated and wallet-scoped route, sent from the console without a key, is refused and never reaches the node (SC-005);
- the first `/api/status` request after startup answers within 10 s (contract S6);
- `/` responses carry the CSP header (FR-018).

Then run the whole NodeApi suite to confirm existing endpoints are unchanged (FR-020, SC-007):

```powershell
dotnet test tests/DigiByte.NodeApi.Tests
```

## 2. Run locally

```powershell
dotnet run --project src/DigiByte.NodeApi --environment Production
```

Open `http://localhost:5260/` in the in-app browser.

| Check | Expected | Spec |
|-------|----------|------|
| Open `/` fresh and time it to the first status shown | Under 5 s; record the time | SC-001 |
| Node running and current | "Healthy", height, headers, lag ≤ 3, peers, version, network, txindex, build, time since last block, mempool count | Story 1 #1, FR-002 |
| Node catching up | "Syncing" with blocks behind and %; values change without a reload | Story 1 #2 |
| Stop the DigiByte node while the page is open | "Unreachable: node not answering" within 30 s; last values greyed out with their time | Story 1 #3, FR-004, SC-002 |
| Stop NodeApi while the page is open | "Unreachable: Node API not reachable" | FR-004, research R6a |
| Start it again | Recovers by itself | FR-004 |
| `DIGIDOLLAR_ENABLED=false` | "DigiDollar off", no error | Story 1 #5 |
| DigiDollar on | Oracle price and age; "stale" when the age exceeds `NODEAPI_ORACLE_STALE_SECONDS` | Story 1 #6 |
| Pause / resume / refresh now | Work as labelled | FR-003 |
| DevTools → Network | Only same-origin requests; no fonts, scripts or analytics from elsewhere | FR-018 |
| Phone width (375 px) and dark mode | Readable, nothing cut off | FR-019 |
| Language | All text in English; no language switch | FR-019a |
| Keyboard only | Every control can be reached and used | FR-019b |

## 3. Console

Open `http://localhost:5260/console`.

| Check | Expected | Spec |
|-------|----------|------|
| Endpoint list | Grouped by area; each shows method, path, summary, parameters, and access (public / operator / wallet-scoped) | FR-006 |
| Blockchain → height → Send | Status 200, time in ms, and the same height as the status page | Story 2 independent test |
| Address balance with a known address, timed from a fresh `/console` | Balance shown, formatted, in under 1 minute; record the time | SC-003 |
| Send with a required field empty | Field highlighted; nothing sent | FR-009 |
| Invalid address | 400 with the API's error, marked as an error | Story 2 #4 |
| Copy as command | Ready-to-run command, with `<OPERATOR_KEY>` in place of the key | FR-011 |
| Network → peers, no key | Shown as locked; sending it shows the API's 401/503 | Story 3 #1 |
| Enter the test key, peers again | Peer list shown | Story 3 #2 |
| Util → stop (or Wallet → send) with the key | No send button; "read-only console" label; copy-as-command still offered | Story 3 #4, FR-016 |
| Reload the tab | Key field empty; history empty | FR-014, R7 |
| DevTools → Application → Storage | No key in local or session storage, nor in cookies | SC-006 |
| Send 31 requests in a minute | 31st refused, with the seconds to wait | FR-022 |

## 4. Behind the home proxy (after deploy)

1. Open `https://nodeapi.dgbwallet.app/` and `/console`. Same checks as sections 2–3, with read requests only.
2. Stop NodeApi on the home machine, then open `/` and `/console` fresh: the "Node API offline" page appears for both. `/api/health` still gives Caddy's plain 502, as before (research R6a).
3. From two different networks (for example phone data and home Wi-Fi), send console requests. Each has its own 30-a-minute budget (R6).
4. Look at the node-proxy logs in Railway: no `X-NodeApi-Key` value appears (SC-006).
5. Use the wallet at the same time. Balance, history and send behave as before (SC-007).
