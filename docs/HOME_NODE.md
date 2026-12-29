# Home Node Runbook (nodeapi.dgbwallet.app → your own machine)

Serve the wallet's node API from a DigiByte node on your own machine, while the public hostname `nodeapi.dgbwallet.app` stays on Railway.

```
wallet ──HTTPS──► nodeapi.dgbwallet.app  (Railway: node-proxy = Caddy + Tailscale)
                        │  private tailnet (WireGuard)
                        ▼
                  your machine: NodeApi :5260 ──RPC (localhost only)──► digibyted
```

The home machine opens **no ports** to the internet, and its IP stays hidden. Only the Railway proxy is public, and it can reach only NodeApi. The RPC port (14022) is never exposed.

Never paste secret values (auth keys, RPC password, write key) into the repo, chat or logs.

## 1. Home machine

1. **Run a mainnet node and NodeApi.** The production wallet expects **mainnet**. The default dev stack (`docker compose up`) is regtest, so don't expose that one. Either:
   - `docker compose -f docker-compose.mainnet.yml up -d` (see the README for its settings), or
   - DigiByte Core directly, with `server=1`, `rpcbind=127.0.0.1`, `rpcallowip=127.0.0.1` and a strong `rpcpassword`, plus NodeApi using `DIGIBYTE_TESTNET=false`, `ASPNETCORE_ENVIRONMENT=Production`, `NODEAPI_WALLET_ORIGINS`, `NODEAPI_WRITE_KEY` and the faucet turned off.

   Wait for the node to sync fully before switching traffic. To check, `http://localhost:5260/api/health` should show `"network":"mainnet"` and `lag` near 0.
2. **Install and sign in to Tailscale.** Run `winget install Tailscale.Tailscale`, then sign in from the tray icon. Note the machine's tailnet IPv4 address with `tailscale ip -4`; it looks like `100.x.y.z`.
3. **Allow NodeApi only from the tailnet.** Run this in an elevated PowerShell:
   ```powershell
   New-NetFirewallRule -DisplayName "NodeApi from tailnet" -Direction Inbound -Protocol TCP -LocalPort 5260 -RemoteAddress 100.64.0.0/10 -Action Allow
   ```
4. **Keep the machine available.** Turn off sleep, and make the node, NodeApi and Tailscale start at boot. The wallet is down whenever this machine is.

## 2. Tailscale admin console

1. **Lock the proxy down with an ACL.** Edit the access controls so the proxy reaches only NodeApi:
   ```jsonc
   "tagOwners": { "tag:node-proxy": ["autogroup:admin"] },
   "grants": [
     { "src": ["tag:node-proxy"], "dst": ["<your-machine-name>"], "ip": ["tcp:5260"] }
   ]
   ```
   Keep your own existing rules alongside this one.
2. **Create an auth key.** Under Settings → Keys, generate one that is **reusable**, **ephemeral** and tagged `tag:node-proxy`. Ephemeral means each redeploy's old proxy node removes itself. Auth keys expire, so set a reminder to rotate it.

## 3. Railway

1. **Create the service.** Add a new service `node-proxy` from this repo, with build context = repo root and Dockerfile `docker/node-proxy/Dockerfile`. One way to point Railway at that Dockerfile is the variable `RAILWAY_DOCKERFILE_PATH=docker/node-proxy/Dockerfile`.
2. **Set its variables:**

   | Name | Value |
   |---|---|
   | `TS_AUTHKEY` | the auth key from step 2 (secret) |
   | `UPSTREAM` | `100.x.y.z:5260` (your machine's tailnet IP) |
   | `TS_HOSTNAME` | optional; default `railway-node-proxy` |

3. **Attach the domain.** Add the custom domain `nodeapi.dgbwallet.app` (port 8080) to this service. The wallet's `NodeApiUrl` (`src/DigiByte.Web/wwwroot/appsettings.json`) and the `connect-src` in `index.html` point at it. If the wallet's own-node source is used, set `WALLET_NODE_API_URL=https://nodeapi.dgbwallet.app` on the web service too.

   `node.dgbwallet.app` was the original name. Its certificate stayed stuck at "validating challenges" after the domain had pointed at a deleted service, so the wallet moved to `nodeapi`. `node` is still allowed in `connect-src` and can stay attached.
4. **Set the health check.** Use the path `/api/health`. The proxy passes it through, so the check also confirms your machine is reachable.

## 4. Check

- `https://nodeapi.dgbwallet.app/api/health` returns `"status":"ok"` and `"network":"mainnet"`.
- The live wallet loads balances and history.
- `node-proxy` shows as connected in the Tailscale admin console.
- If the home machine is off, the proxy answers 502 within about 5 seconds instead of hanging.
- `https://nodeapi.dgbwallet.app/` shows the status page and `/console` the test console (see below).

## Status page and test console

NodeApi serves two pages of its own (spec 038), open to everyone:

- **`/`**: the node's state (ok, syncing, starting or not answering), height, peers, version, last-block age, mempool size and, when DigiDollar is on, the oracle price and its age. It reads `GET /api/status`, a single shared reading refreshed at most every 5 seconds however many people have the page open. Its small lines come from `GET /api/status/history`: peers, waiting transactions and the DGB price over the last 24 hours, one reading every 5 minutes, kept in `status-history.json` next to the metrics database.
- **`/console`**: lists every route from `/openapi/v1.json` and lets you send read requests and see the answer. It is **read-only**: routes that change anything (sends, mints, imports, new addresses, stop, rescan, key dumps) are listed but can't be sent. Operator-only reads work once you paste the operator key into the page; the key stays in the page's memory only and is never stored or put in a copied command. Console requests are limited to **30 a minute per visitor**; the wallet's own traffic is not affected.

Setting:

| Variable | Default | Meaning |
|----------|---------|---------|
| `NODEAPI_ORACLE_STALE_SECONDS` | `1800` | Oracle price older than this shows as stale on the status page. |

### Why the Caddyfile changed

- **`trusted_proxies static private_ranges`** and **`header_up X-Visitor-IP {client_ip}`**: requests reach NodeApi from the proxy's tailnet address, so without this every visitor looked like one client. Caddy works out the real visitor through Railway's edge and sends it in `X-Visitor-IP`, replacing anything the visitor sent. NodeApi believes that header only from the tailnet (100.64.0.0/10) or loopback.
- As a result the **usage-counter and faucet limits now count per visitor** too. Before, all visitors behind the proxy shared one bucket.
- **Offline page**: when the home machine doesn't answer (502/504), the page addresses (`/`, `/index.html`, `/console`, `/console.html`) get a small "node is offline" page with status 503 and `Retry-After: 30`. API addresses still get the plain 502, so the wallet's error handling is unchanged.

## DigiDollar vault reads (spec 015)

NodeApi indexes DigiDollar vaults (mints and their redeems) next to the DigiDollar outputs, and serves two public reads. They aren't announced to integrators yet; the wallet doesn't call them until spec 016.

- `POST /api/digidollar/vaults/by-owner` with `{ "ownerKeys": ["<64 hex>", ...] }` (1–200 keys): each key's vaults and their state (`pending`, `open`, `unlockable`, `expired`, `redeemed`). Keys only ever travel in the body, and request bodies aren't logged.
- `GET /api/digidollar/vaults/{mintTxid}/{collateralVout}/redeem-needs`: whether the vault can be redeemed now, the blocks left to unlock, and the burn it needs, worked out from the node's own `getprotectionstatus` (health and `err_ratio_bps`).
- `GET /api/digidollar/vaults?state=&page=&pageSize=` (added with spec 016): every mined vault on chain, newest mint first, 25 a page by default and at most 100. `state` is `open`, `unlockable` or `redeemed` (`locked` and `ready` also work). The answer carries the tip `height`, the `total`, and per-state `totals` (count, DigiDollar minted, DGB locked). Each vault has its outpoint, amounts, tier, lock, heights, state and redeem txid. **No owner keys**, so the list can't be used to group vaults by owner. Unmined mints stay with `by-owner`. `sort` is `newest` (default), `largest` or `unlocking` (soonest unlock first), and `q` finds a vault by its mint txid: at least its first 8 hex digits, or `txid:vout`. The status page's **Vaults** tab (`/vaults`) draws it.
- `GET /api/digidollar/vaults/summary`: what the vaults still holding DGB add up to: the DigiDollar they issued and the DGB behind it (`outstanding`), what is `ready` now, how much unlocks within 7, 30 and 90 days (`unlocking`, each window including the shorter ones), and the split `byLevel` (bronze, silver, gold, obsidian) and `byLock` (every lock tier). Aggregates only, no outpoints.
- `GET /api/digidollar/vaults/{mintTxid}/{collateralVout}`: one mined vault, as the list gives it, or `404 vault_not_found`. The page `/vaults/{mintTxid}/{vout}` draws it.
- `GET /api/digidollar/vaults` also takes `sort` (`newest`, `largest`, `unlocking`), `q` (a mint txid, or at least its first 8 digits), `level` (`bronze`, `silver`, `gold`, `obsidian`) and `lock` (a lock tier, 0 to 9). `GET /api/digidollar/vaults/{mintTxid}/{collateralVout}/neighbours` takes the same filters and gives the vault's `place` in that list, with the outpoints `before` and `after` it.
- All of them answer `503 indexer_behind` while the index is more than 6 blocks behind, `503 node_not_synced` while the node's headers are more than 6 blocks ahead of its tip, and `503 digidollar_disabled` when DigiDollar is off.
- `GET /api/digidollar/collateral/estimate` now adds the `height` it read before asking Core, which the wallet needs to tell how old a quote is.

**Deploying it rebuilds the index.** The index format moves to version 3, so the first start clears it and rebuilds from the DigiDollar activation height. That takes about 1.5 hours, and every DigiDollar read (balances and history too) answers `indexer_behind` until it reaches the tip. Do it at a quiet time:

1. Roll **only** the NodeApi container: `docker compose -p dgb-mainnet --env-file .env.mainnet.local -f docker-compose.mainnet.yml -f docker-compose.mainnet.local.yml up -d --no-deps --build node-api`.
2. Leave the node itself running. If it ever has to stop, use `docker stop -t 1800 <node container>`: a shorter timeout can kill it mid-flush and lose days of validation.
3. Watch `GET /api/digidollar/health` until the index lag is back under 6 blocks.

## Files

- `docker/node-proxy/Dockerfile`: Caddy image plus the Tailscale binaries.
- `docker/node-proxy/entrypoint.sh`: starts tailscaled in userspace mode (Railway has no TUN device), logs in, logs a startup probe of the home NodeApi through the tailnet (expect `HTTP/1.1 200` and `Server: Kestrel`), then runs Caddy.
- `docker/node-proxy/Caddyfile`: plain HTTP on `$PORT` (Railway terminates TLS). Railway's health check (`Host: healthcheck.railway.app`) and `/proxy-health` get a 200 from Caddy itself. Everything else goes to `$UPSTREAM` through tailscaled's outbound proxy (`network_proxy`), with `Host` rewritten to the upstream address: tailscaled connects to whatever the `Host` header names, and the public hostname would loop back to Railway's edge (HTTP 301).
