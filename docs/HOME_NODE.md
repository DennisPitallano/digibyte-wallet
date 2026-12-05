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
   | `UPSTREAM` | `100.x.y.z:5260`, your machine's tailnet IP. For several nodes, list them space separated in order of preference (see "Adding another node") |
   | `TS_HOSTNAME` | optional; default `railway-node-proxy` |

3. **Attach the domain.** Add the custom domain `nodeapi.dgbwallet.app` (port 8080) to this service. The wallet's `NodeApiUrl` (`src/DigiByte.Web/wwwroot/appsettings.json`) and the `connect-src` in `index.html` point at it. If the wallet's own-node source is used, set `WALLET_NODE_API_URL=https://nodeapi.dgbwallet.app` on the web service too.

   `node.dgbwallet.app` was the original name. Its certificate stayed stuck at "validating challenges" after the domain had pointed at a deleted service, so the wallet moved to `nodeapi`. `node` is still allowed in `connect-src` and can stay attached.
4. **Set the health check.** Use the path `/api/health`. Railway's check (`Host: healthcheck.railway.app`) is answered by Caddy itself, so a deploy goes live even while the home machines are off.

## 4. Check

- `https://nodeapi.dgbwallet.app/api/health` returns `"network":"mainnet"`, from the first node that answers (`"status":"syncing"` until it catches up).
- The live wallet loads balances and history.
- `node-proxy` shows as connected in the Tailscale admin console.
- Other routes go only to a node reporting `"status":"ok"`. With none synced (or all off) they answer 503 within about 2 seconds, and the wallet falls back to its other sources.

## Adding another node

Each extra node is a Windows machine with DigiByte Core on mainnet (a full node: no pruning), its own NodeApi and Tailscale. The proxy sends wallet traffic to the first node in `UPSTREAM` whose health says `"status":"ok"`, checks every 15 seconds, and moves on when a node stops answering or falls behind.

**On the node machine (one script)**

1. Build the package on a machine with the .NET SDK:
   ```powershell
   dotnet publish src/DigiByte.NodeApi -c Release -r win-x64 --self-contained true -o artifacts/nodeapi-win-x64
   Copy-Item scripts/home-node/Setup-HomeNode.ps1 artifacts/nodeapi-win-x64
   Compress-Archive -Path artifacts/nodeapi-win-x64/* -DestinationPath artifacts/nodeapi-win-x64.zip -Force
   ```
2. Copy `nodeapi-win-x64.zip` to the node machine, extract it, and run from that folder in an **elevated** PowerShell:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\Setup-HomeNode.ps1
   ```
   `Setup-HomeNode.ps1` does the following:
   - **Node config:** finds `digibyte.conf` in any user profile (or takes `-ConfPath`), backs it up, and adds whatever is missing of `server=1`, `txindex=1`, `rpcuser`, a generated `rpcpassword`, `rpcbind=127.0.0.1` and `rpcallowip=127.0.0.1`. If it changed anything, it waits while you restart DigiByte Core. It never turns pruning off by itself (that needs a full re-download with `-reindex`): with `prune` set, it stops and explains.
   - **RPC check:** checks the node's RPC on 127.0.0.1 (mainnet, not pruned).
   - **Tailscale:** installs it with winget if missing, signs in (a browser opens; use the same account as the other nodes) and turns on **Run unattended**.
   - **NodeApi:** installs it to `C:\DigiByteNodeApi`, with settings readable by SYSTEM and Administrators only, and a scheduled task "DigiByte NodeApi" that starts it at boot as SYSTEM and restarts it on failure. It allows TCP 5260 from `100.64.0.0/10` only. Logs are in `C:\DigiByteNodeApi\data\nodeapi.log`.
   - **Output:** prints the exact lines for the next two steps.

   It is safe to re-run: it keeps the settings, data and RPC credentials, and updates the program. Use `-SkipTailscale` once Tailscale is set up.

**Then, from any browser**

3. **Access rule** (Tailscale admin console → Access controls → JSON editor). Add the node's tailnet IP to the proxy's grant, as the script prints it:
   ```jsonc
   {"src": ["tag:node-proxy"], "dst": ["100.64.145.94", "<new node IP>"], "ip": ["tcp:5260"]},
   ```
4. **Proxy.** Set `UPSTREAM` on the Railway service to every node, preferred first, e.g. `100.a.b.c:5260 100.64.145.94:5260`, and redeploy. The deploy log lists each node's probe: `HTTP/1.1 200 OK`, `Server: Kestrel` and its `"status"`.

## Files

- `docker/node-proxy/Dockerfile`: Caddy image plus the Tailscale binaries.
- `docker/node-proxy/entrypoint.sh`: starts tailscaled in userspace mode (Railway has no TUN device) with a SOCKS5 proxy (1055) and an HTTP proxy (1056), logs in, probes each node in `UPSTREAM` through the tailnet, writes one local Caddy listener per node (`127.0.0.1:15001`, `15002`, ...) to `/etc/caddy/nodes.caddy`, then runs Caddy.
- `docker/node-proxy/Caddyfile`: plain HTTP on `$PORT` (Railway terminates TLS). Railway's health check and `/proxy-health` get a 200 from Caddy itself. `/api/health` goes to the first node that answers. Every other route goes only to nodes whose health reports `"status":"ok"`. Each local listener forwards over SOCKS5 to its node. Why it is built this way: tailscaled's HTTP proxy routes by the `Host` header (it sent requests to Railway's edge, which answered 301, and with several nodes to the wrong node), and Caddy's active health checks break when combined with a SOCKS proxy, so the checks only ever talk to the local listeners.
- `scripts/home-node/Setup-HomeNode.ps1`: sets up a Windows full node machine as an extra node in one run: node config, Tailscale and NodeApi (see "Adding another node").
