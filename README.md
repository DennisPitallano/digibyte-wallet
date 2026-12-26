# DigiByte Wallet + DigiPay

This monorepo hosts two complementary products for the DigiByte ecosystem, plus first-party client SDKs:

| Product | URL | What it is |
|---|---|---|
| **DigiByte Wallet** | [dgbwallet.app](https://dgbwallet.app) | Self-custodial Blazor WASM PWA wallet. All crypto operations happen in-browser; keys never leave the device. |
| **DigiPay** | [pay.dgbwallet.app](https://pay.dgbwallet.app) | Non-custodial payment gateway for merchants. Derives a fresh address per invoice from your xpub, watches the chain, signs webhooks on state changes. |
| **DigiPay SDKs** | [npm](https://www.npmjs.com/package/@dgbwallet/digipay) · [PyPI](https://pypi.org/project/digipay/) · [NuGet](https://www.nuget.org/packages/DigiPay/) | Official client libraries for Node, Python, and .NET. Zero runtime dependencies; identical surface across languages. |
| **WooCommerce plugin** | [`samples/woocommerce-plugin/`](samples/woocommerce-plugin) | Drop-in WordPress plugin: hosted-checkout MVP, WC Blocks integration, fiat-priced orders, HMAC-signed webhooks with replay protection, auto-redirect back to the WC thank-you page. See the [customer-flow walkthrough](samples/woocommerce-plugin/docs/customer-flow.md) for screenshots. |
| **Sample mini-stores** | [`samples/`](samples) | Single-file end-to-end integrations (~120–150 lines each) for Node + Express, Python + Flask, ASP.NET Core. |

## DigiByte Wallet

A self-custodial DigiByte (DGB) wallet built as a Progressive Web App (PWA) with Blazor WebAssembly (.NET 10). All cryptographic operations happen in the browser — private keys never leave your device.

## Features

- **Self-custodial** — Keys encrypted in browser IndexedDB with AES-256-GCM, never sent to any server
- **BIP39/BIP84 HD wallet** — 24-word mnemonic, derivation path `m/84'/20'/0'/change/index` (native SegWit)
- **WIF private key import** — Single-key import with auto network detection (mainnet/testnet/regtest)
- **Send & Receive** — Real transaction building, signing, and broadcasting via NBitcoin
- **Configurable fee rates** — Low/Normal/Fast fee presets with sat/vB control
- **Paste / Scan** — Self-hosted jsQR. On a computer it opens a paste panel: paste a copied code, paste a screenshot or drop a picture of a QR code, or read one from another tab (screen share); on a phone it opens the camera. Reads addresses, `digibyte:` URIs, payment links, WIF keys, Digi-ID URIs and multisig codes. Pictures and screen frames never leave the browser
- **Contacts** — Save addresses with names, QR scan, send with one tap
- **Payment Requests & payment links** — Generate BIP21 URIs with amount/label/message and QR codes, plus a web payment link (`/pay#digibyte:…`) that opens Send for wallet users or a read-only payment page for anyone else; the payment details stay after the `#` and never reach the server
- **Paid-aware requests** — The Request tab opens on a keypad (DGB or your own currency, with a note), shows a receipt that turns **Paid!** when the payment arrives, and keeps every request under **Your requests** with Open, Paid and Expired filters
- **Seasonal themes** — Nine seasons through the year (Winter Holidays, New Year, DigiByte's birthday, Lunar New Year, Valentine's, Easter, Halloween, Diwali, Thanksgiving), each with its own colours, scenery, a costumed Baku and a costumed DigiByte logo; decided on the device, calm on sensitive screens, and switched off in Settings
- **DigiDollar hub** — Overview (your DigiDollar, Send and Receive, the network's price and health) and Activity with filters; watch vaults minted in DigiByte Core, read-only, from Core's public keys. mint DigiDollar from the wallet's own DGB and redeem it when the lock ends, with a step-by-step guide whose demos play the real screens
- **Digi-ID** — Passwordless authentication protocol (`digiid://` URI signing)
- **Light & Dark Mode** — Official DigiByte branding with theme toggle
- **Multi-network** — Mainnet, Testnet, and Regtest support
- **Multi-currency** — About 80 display currencies grouped by region, with proper symbols and decimals; CoinGecko pricing, or the USD price times an exchange rate where CoinGecko has no quote
- **English and Español** — Settings → Language switches at once without a reload; number and date style follow the wallet's language
- **CSV export** — DGB and DigiDollar history to a spreadsheet, with each day's price and value in your currency, built on the device
- **OTP-style PIN** — 6-digit PIN with individual digit boxes, shake animation on error
- **PIN lockout** — Brute-force protection with exponential backoff after 3 failed attempts
- **Global error boundary** — Crash recovery with user-friendly error screen
- **Multi-explorer fallback** — Esplora → Own node → Error/Mock with Polly resilience (retry, circuit breaker, timeout)
- **Server-side price proxy** — CoinGecko API proxied through DigiByte.Api (avoids CORS/rate-limit), cached 60s
- **Two-tier caching** — In-memory (MemoryCacheService with TTL + dedup) + IndexedDB persistent cache
- **CSP compliant** — All assets self-hosted (Tailwind CSS, Inter font, jsQR), strict Content Security Policy
- **Node API** — 87 RPC methods wrapped as REST endpoints with Scalar docs, plus a public status page, read-only test console and DigiDollar vault list at https://nodeapi.dgbwallet.app
- **Docker** — Regtest (instant mining), Testnet, and Mainnet pruned node configs
- **M-of-N multisig wallets** — Create multisig wallets, co-signer management, PSBT signing workflow, real-time signing rooms, 2 to 20 recipients per proposal, import via redeem script
- **Remittance** — Fee comparison with traditional services
- **Analytics** — Market data, network stats, 7-day price chart from CoinGecko
- **PWA** — Installable with a native install banner and an "Install app" entry in Settings (Android, iOS and desktop), offline-capable with service worker (network-first API, cache-first assets)
- **Railway deployment** — Dockerized API + Blazor WASM with Nginx, ForwardedHeaders, config-driven CORS

DigiPay merchants can print a **Storefront QR** sign that shoppers scan to pay. They can also write their store's pay page link to an NFC tag (Chrome on Android) that opens the page when tapped; it isn't contactless card payment. Wallet users can make a personal tag the same way from **Receive**, for a tip jar or business card: everyone who taps it sees the same address. The wallet's scanner can read these tags too, with **Tap a tag** (Chrome on Android). See the [roadmap](docs/ROADMAP.md#nfc-tags-specs047).

## Architecture

```
digibyte-wallet/
├── src/
│   ├── DigiByte.Crypto/          # BIP39, BIP84, HD keys, tx building, Digi-ID
│   ├── DigiByte.Wallet/          # Wallet service, encryption, contacts, storage
│   ├── DigiByte.Web/             # Blazor WASM PWA (the wallet UI)
│   ├── DigiByte.Api/             # Backend API: CoinGecko price proxy, P2P marketplace, SignalR
│   ├── DigiByte.NodeApi/         # Node RPC wrapper (87 methods + Scalar)
│   ├── DigiByte.Pay.Api/         # DigiPay REST API + webhook dispatcher + retrier
│   ├── DigiByte.Pay.Web/         # DigiPay merchant dashboard + hosted checkout (Blazor SSR)
│   └── DigiByte.P2P.Shared/      # Shared models for P2P exchange
├── sdk/
│   ├── node/                     # @dgbwallet/digipay (npm) — TS, ESM+CJS, zero deps
│   ├── python/                   # digipay (PyPI) — 3.10+, stdlib only
│   └── dotnet/                   # DigiPay (NuGet) — net8.0 + net9.0, SourceLink
├── tests/
│   ├── DigiByte.Crypto.Tests/    # xUnit — crypto, HD keys, addresses
│   ├── DigiByte.Wallet.Tests/    # xUnit — wallet service
│   ├── DigiByte.Api.Tests/       # xUnit — API endpoints
│   └── DigiByte.NodeApi.Tests/   # xUnit — Node API endpoints
├── docker/
│   ├── api/                  # DigiByte.Api Docker image (multi-stage .NET 10)
│   ├── web/                  # Blazor WASM + Nginx Docker image
│   ├── digibyted/                # DigiByte Core Docker image (multi-network)
│   └── node-api/                 # Node API Docker image
├── docs/
│   ├── ARCHITECTURE.md           # Detailed architecture & design decisions
│   ├── PROCESS_FLOWS.md          # Per-page technical flows
│   ├── ROADMAP.md                # Development roadmap & status
│   └── media/                    # Video tutorials (install, recover, send, multisig)
├── docker-compose.yml            # Regtest (instant mining, local dev)
├── docker-compose.testnet.yml    # Testnet (real network)
└── docker-compose.mainnet.yml    # Mainnet pruned (production)
```

## Tech Stack

| Layer | Technology |
|-------|-----------|
| Frontend | Blazor WebAssembly PWA (.NET 10) |
| Crypto | NBitcoin (HD keys, tx building, signing) |
| CSS | Tailwind CSS v3 (self-hosted, purged ~37KB) |
| Storage | Browser IndexedDB (AES-256-GCM encrypted) |
| Node API | .NET 10 Minimal API + Scalar |
| Blockchain | DigiByte Core v8.26.2 (Docker) |
| Real-time | SignalR (P2P trade chat) |
| Testing | xUnit + coverlet |
| Deployment | Docker Compose / Railway |

---

## Quick Start

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Docker](https://docs.docker.com/get-docker/) (for the DGB node)
- A modern browser (Chrome, Edge, Firefox, Safari)

### 1. Run the wallet UI only (no node)

```bash
cd src
dotnet run --project DigiByte.Web/DigiByte.Web.csproj
# Open http://localhost:5251
```

The wallet connects to a public Esplora explorer (digiexplorer.info) for blockchain data. No local node required for basic mainnet usage.

### 2. Run with Docker — Regtest (recommended for development)

```bash
# Start regtest node + Node API
docker compose up -d

# Wait for healthy
docker compose ps

# Create a node wallet and mine 101 blocks to fund it
curl -X POST http://localhost:5260/api/wallet/create \
  -H "Content-Type: application/json" -d '{"name":"faucet"}'

ADDR=$(curl -s http://localhost:5260/api/wallet/newaddress \
  | grep -o '"address":"[^"]*"' | cut -d'"' -f4)

curl -X POST "http://localhost:5260/api/mining/generate/101" \
  -H "Content-Type: application/json" -d "{\"address\":\"$ADDR\"}"

# Use the faucet to send coins to your wallet address
curl -X POST http://localhost:5260/api/faucet/send \
  -H "Content-Type: application/json" \
  -d '{"address":"YOUR_WALLET_ADDRESS","amount":50}'
```

Then run the wallet UI pointing at the local node:

```bash
dotnet run --project src/DigiByte.Web/DigiByte.Web.csproj
# Open http://localhost:5251
# Go to Settings → Network → Regtest
```

Interactive Node API docs: http://localhost:5260/scalar/v1

### 3. Run with Docker — Testnet

```bash
docker compose -f docker-compose.testnet.yml up -d
# Settings → Network → Testnet
# Get testnet coins from a faucet
```

> **Note:** Testnet initial sync takes several hours.

### 4. Run with Docker — Mainnet (production)

```bash
# ⚠️ Change the RPC password first!
# Edit docker/digibyted/digibyte-mainnet.conf: rpcpassword=YOUR_SECURE_PASSWORD
# Edit docker-compose.mainnet.yml: DigiByteNode__RpcPassword=YOUR_SECURE_PASSWORD

docker compose -f docker-compose.mainnet.yml up -d
```

> **Note:** Mainnet uses a pruned node (`prune=550`). Initial sync takes several hours. Disk usage stabilizes at ~2 GB after pruning completes.

---

## Configuration Reference

### Docker Compose Files

| File | Network | Ports | Pruning | `txindex` | Use Case |
|------|---------|-------|---------|-----------|----------|
| `docker-compose.yml` | Regtest | 18444 (P2P), 18443 (RPC), 5260 (API) | Off | Yes | Local development, instant mining |
| `docker-compose.testnet.yml` | Testnet | 12025 (P2P), 14023 (RPC), 5260 (API) | Off | Yes | Integration testing |
| `docker-compose.mainnet.yml` | Mainnet | 12024 (P2P), 14022 (RPC), 5260 (API) | `prune=550` | No | Production |

### DigiByte Node Configs (`docker/digibyted/`)

| Config File | Network | Key Settings |
|-------------|---------|-------------|
| `digibyte.conf` | Regtest | `regtest=1`, instant mining, no auth required |
| `digibyte-testnet.conf` | Testnet | `testnet=1`, real peers, full blockchain |
| `digibyte-mainnet.conf` | Mainnet | `prune=550`, `dbcache=256`, `maxmempool=50`, `maxconnections=24` |

### Node API Settings (`src/DigiByte.NodeApi/appsettings.json`)

```json
{
  "DigiByteNode": {
    "Host": "127.0.0.1",
    "MainnetPort": 14022,
    "TestnetPort": 14023,
    "RpcUser": "dgbrpc",
    "RpcPassword": "changeme",
    "IsTestnet": true,
    "FaucetEnabled": true,
    "FaucetMaxAmount": 100,
    "FaucetCooldownMinutes": 60
  }
}
```

Override any setting via environment variables in Docker Compose:
```yaml
environment:
  - DigiByteNode__Host=digibyted
  - DigiByteNode__RpcPassword=your_password
  - DigiByteNode__IsTestnet=false
  - DigiByteNode__FaucetEnabled=false
```

### Blockchain Explorer Backends (configured in `src/DigiByte.Web/Program.cs`)

| Priority | Backend | Type | Base URL | Notes |
|----------|---------|------|----------|-------|
| 1 | Esplora | Esplora REST | `digiexplorer.info` | Primary public explorer |
| Last | Own node | RPC via Node API | Configurable | Pruned node, `scantxoutset` for reads |

**Read operations** (balance, UTXOs, history, fees): Explorers in order → Own node → Mock (dev only)
**Write operations** (broadcast tx): Own node first → Explorers in order → Error

Failed explorers enter a 2-minute cooldown before retrying.

### Railway Deployment (`railway.toml`)

Four services for production:
1. `digibyte-api` — Backend API (CoinGecko price proxy, P2P, SignalR) — `docker/api/Dockerfile`
2. `digibyte-web` — Blazor WASM served by Nginx — `docker/web/Dockerfile`
3. `digibyte-node-api` — REST wrapper for RPC — `docker/node-api/Dockerfile`
4. `digibyted` — Pruned mainnet node — `docker/digibyted/Dockerfile`

#### Railway Environment Variables

| Service | Variable | Example |
|---------|----------|---------|
| `digibyte-api` | `ClientOrigin` | `https://dgbwallet.app` |
| `digibyte-api` | `PORT` | Auto-set by Railway |
| `digibyte-web` | (none) | Config baked into `wwwroot/appsettings.json` |

---

## Pages

| Route | Page | Description |
|-------|------|-------------|
| `/welcome` | Welcome | Onboarding splash — Create or Recover wallet |
| `/create-wallet` | CreateWallet | 3-step flow: Generate mnemonic → Verify 3 words → Set PIN |
| `/recover-wallet` | RecoverWallet | Import via 24-word seed phrase or WIF private key with QR scan |
| `/unlock` | Unlock | PIN entry, forgot PIN (seed reset), delete wallet |
| `/` | Home | Dashboard — balance, fiat conversion, quick contacts, tx list, pull-to-refresh |
| `/send` | Send | Recipient (address/contact/QR), amount (DGB↔fiat toggle), fee selector, review modal |
| `/receive` | Receive | Address + QR code (address first on wide screens), Legacy/SegWit toggle, copy/share, copy payment link, generate new address |
| `/contacts` | Contacts | CRUD contacts, search, QR scan address, send to contact |
| `/payments` | Payments | Create BIP21 payment requests with QR, copy/share payment link or URI |
| `/pay` | Pay | Opens a payment link: hands it to Send in memory (unlock first if needed), or shows a read-only payment page when no wallet is on the device |
| `/identity` | Identity | Digi-ID passwordless auth — scan/paste `digiid://` URI, approve domain, sign challenge |
| `/p2p` | P2P Marketplace | Coming soon — buy/sell orders, escrow, trade chat |
| `/remittance` | Remittance | Send by username, fee comparison vs traditional services |
| `/multisig` | MultisigWallets | Multisig wallet list — balance, status and backup marks per wallet; create or import |
| `/multisig/create` | MultisigCreate | 3-step wizard: set threshold, add co-signers, confirm |
| `/multisig/import` | MultisigImport | Import existing multisig via redeem script |
| `/multisig/{id}` | MultisigDetail | Multisig wallet detail — balance, address, co-signers |
| `/multisig/{id}/send` | MultisigSend | Create PSBT spending transaction from multisig |
| `/multisig/{id}/pending` | MultisigPending | Pending multisig payments, grouped by what needs you; add a co-signer's proposal |
| `/multisig/{id}/pending/{pendingId}` | MultisigPendingDetail | One pending payment: review, sign, broadcast, sign together online, share, add a signed copy, cancel |
| `/help` | Help | Help center — 12 searchable tutorial sections, report issue, suggest feature |
| `/help/multisig` | MultisigGuide | Comprehensive multisig guide — visual flows, scenarios, walkthroughs, technical details |
| `/settings` | Settings | Theme, language, network, currency, display mode, backup seed, delete wallet |
| `/backup-seed` | BackupSeed | PIN-protected seed phrase viewer |
| `/about` | About | Version, credits, GitHub contributors, tech stack |
| `/analytics` | Analytics | DGB price, market cap, volume, block height, 7-day chart |
| `/roadmap` | Roadmap | Visual development timeline with status indicators |
| `/deployment` | DeploymentInfo | Infrastructure status and cost breakdown |

### Navigation Structure

```
Bottom Navigation (5 tabs):
  Wallet (/)  |  Pay (/payments)  |  P2P (/p2p)  |  ID (/identity)  |  Settings (/settings)

Pages WITHOUT bottom nav:
  /welcome, /create-wallet, /recover-wallet, /unlock, /about, /roadmap, /analytics, /deployment, /help, /help/multisig
```

---

## Node API

The Node API wraps 87 DigiByte Core RPC methods into REST endpoints:

| Group | Endpoints | Examples |
|-------|-----------|---------|
| Blockchain | 9 | `/api/blockchain/info`, `/api/blockchain/height`, `/api/blockchain/block/{hash}` |
| Address | 3 | `/api/address/{addr}/balance`, `/api/address/{addr}/utxos` |
| Transaction | 7 | `/api/tx/{txid}`, `/api/tx/broadcast`, `/api/tx/decode` |
| Wallet | 17 | `/api/wallet/balance`, `/api/wallet/send`, `/api/wallet/newaddress` |
| Network | 9 | `/api/network/info`, `/api/network/fee/{blocks}`, `/api/network/mempool` |
| Faucet | 3 | `/api/faucet/send` (regtest/testnet only), `/api/faucet/balance` |
| Mining | 4 | `/api/mining/generate/{n}`, `/api/mining/difficulty` |
| Keys | 7 | `/api/keys/dump/{addr}`, `/api/keys/import/privkey` |
| PSBT | 4 | `/api/psbt/create`, `/api/psbt/finalize` |
| Descriptors | 3 | `/api/descriptor/derive`, `/api/descriptor/scan` |
| Utility | 9 | `/api/util/verify`, `/api/util/uptime` |

Interactive docs: http://localhost:5260/scalar/v1

---

## Wallet Flow (High Level)

```
1. Create/Recover → Generate 24-word mnemonic or import WIF key
2. Set PIN        → 6-digit PIN encrypts seed with AES-256-GCM (PBKDF2 key derivation)
3. Receive        → Generate SegWit (dgb1...) or Legacy (D...) addresses from HD path
4. Send           → Build + sign transaction client-side with NBitcoin, broadcast to network
5. Track          → Transaction history from explorers + local IndexedDB tracking
```

### Security Model

- **Seed/keys encrypted at rest** in IndexedDB with AES-256-GCM
- **PIN-derived encryption key** via PBKDF2
- **Transaction signing is local** — only signed raw transactions leave the browser
- **AuthGuard component** protects all authenticated pages — redirects to `/unlock` or `/welcome`
- **Digi-ID** uses dedicated derivation path `m/13'/siteIndex'/0'/0`

---

## Testing

```bash
# Run all tests
dotnet test

# Run specific project tests
dotnet test tests/DigiByte.Crypto.Tests/
dotnet test tests/DigiByte.Wallet.Tests/

# Build only (no tests)
dotnet build
```

Test projects use **xUnit** with **coverlet** for code coverage.

### Manual Testing (Regtest)

1. Start Docker regtest: `docker compose up -d`
2. Run the wallet: `dotnet run --project src/DigiByte.Web/DigiByte.Web.csproj`
3. Create a wallet in the UI → Settings → Network → Regtest
4. Copy your wallet address from the Receive page
5. Use the faucet to get coins:
   ```bash
   curl -X POST http://localhost:5260/api/faucet/send \
     -H "Content-Type: application/json" \
     -d '{"address":"YOUR_ADDRESS","amount":50}'
   ```
6. Send a transaction from the Send page
7. Check the Node API docs at http://localhost:5260/scalar/v1

---

## Video Tutorials

| How to Install the PWA | How to Recover / Import Wallet | How to Send DigiByte |
|:-:|:-:|:-:|
| ![Install PWA](docs/media/how-to-install-pwa.gif) | ![Recover Wallet](docs/media/how-to-recover-import--existing-wallet.gif) | ![Send DigiByte](docs/media/how-to-send-digibyte.gif) |
| [📥 Full Video](https://github.com/DennisPitallano/digibyte-wallet/releases/download/video-tutorials/how-to-install-pwa.mp4) | [📥 Full Video](https://github.com/DennisPitallano/digibyte-wallet/releases/download/video-tutorials/how-to-recover-import--existing-wallet.mp4) | [📥 Full Video](https://github.com/DennisPitallano/digibyte-wallet/releases/download/video-tutorials/how-to-send-digibyte.mp4) |

| How to Create a Multisig Wallet in Real-Time |
|:-:|
| ![Create Multisig](docs/media/create-multi-sigg.gif) |
| [📥 Full Video](https://github.com/DennisPitallano/digibyte-wallet/releases/download/video-tutorials/create-multi-sigg.mp4) |

---

## DigiPay SDKs

Accept DGB payments in your app without hand-rolling the REST + HMAC dance. All three libraries ship with identical surface, zero runtime dependencies, and a single `DigiPayError` type that preserves the HTTP status for typed error handling.

```bash
npm install @dgbwallet/digipay          # Node 18+, ESM + CJS
pip install digipay                      # Python 3.10+
dotnet add package DigiPay               # net8.0 + net9.0 (compatible with net10)
```

Quick usage (Node — Python / .NET are identical shape):

```ts
import { DigiPay, verifyWebhook } from '@dgbwallet/digipay';

const dp = new DigiPay({ apiKey: process.env.DIGIPAY_KEY });
const session = await dp.sessions.create({ amount: 5, label: 'Order #1234' });
console.log(session.checkoutUrl);

// …and in your webhook handler:
const event = verifyWebhook({ rawBody, signature, secret });
```

Full docs + quickstarts for each language: [**pay.dgbwallet.app/sdks**](https://pay.dgbwallet.app/sdks).

Source lives in [`sdk/node`](sdk/node), [`sdk/python`](sdk/python), [`sdk/dotnet`](sdk/dotnet). Releases are tag-triggered (`sdk-{node,python,dotnet}-v*`) — see [`sdk/RELEASING.md`](sdk/RELEASING.md).

## Documentation

- [Architecture](docs/ARCHITECTURE.md) — Design decisions, project structure, blockchain service chain, Docker/deployment
- [Security & Threat Model](docs/SECURITY.md) — Cryptographic primitives, threat matrix, OWASP mapping, attack surface analysis
- [Protocol Compliance](docs/COMPLIANCE.md) — BIP compliance matrix, network parameters, address formats, regulatory considerations
- [Process Flows](docs/PROCESS_FLOWS.md) — Per-page technical flows, user flows, backend operation matrix
- [Roadmap](docs/ROADMAP.md) — Development phases, completed features, planned work
- [Releasing the SDKs](sdk/RELEASING.md) — How to cut a new version on npm / PyPI / NuGet
- [Sponsors](docs/SPONSORS.md) — How to get listed on the Sponsors page, and how it works
- [Contributing](CONTRIBUTING.md) — How to contribute
- [Changelog](CHANGELOG.md) — Release history
- [Code of Conduct](CODE_OF_CONDUCT.md)

## License

MIT
