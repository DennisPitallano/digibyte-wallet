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

## Files

- `docker/node-proxy/Dockerfile`: Caddy image plus the Tailscale binaries.
- `docker/node-proxy/entrypoint.sh`: starts tailscaled in userspace mode (Railway has no TUN device), logs in, logs a startup probe of the home NodeApi through the tailnet (expect `HTTP/1.1 200` and `Server: Kestrel`), then runs Caddy.
- `docker/node-proxy/Caddyfile`: plain HTTP on `$PORT` (Railway terminates TLS). Railway's health check (`Host: healthcheck.railway.app`) and `/proxy-health` get a 200 from Caddy itself. Everything else goes to `$UPSTREAM` through tailscaled's outbound proxy (`network_proxy`), with `Host` rewritten to the upstream address: tailscaled connects to whatever the `Host` header names, and the public hostname would loop back to Railway's edge (HTTP 301).
