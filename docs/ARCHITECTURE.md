# Architecture

## Overview

The DigiByte Wallet is a self-custodial Progressive Web App (PWA) built with Blazor WebAssembly. All cryptographic operations happen in the browser — private keys never leave the user's device.

```
┌─────────────────────────────────────────────────────┐
│                   User's Browser                     │
│  ┌───────────────────────────────────────────────┐  │
│  │           Blazor WASM PWA (DigiByte.Web)       │  │
│  │  ┌─────────┐ ┌──────────┐ ┌────────────────┐ │  │
│  │  │   UI    │ │  Wallet  │ │    Crypto      │ │  │
│  │  │ (Razor) │ │ Service  │ │ (NBitcoin)     │ │  │
│  │  └────┬────┘ └────┬─────┘ └───────┬────────┘ │  │
│  │       │           │               │           │  │
│  │  ┌────┴───────────┴───────────────┴────────┐  │  │
│  │  │        IndexedDB (AES-256-GCM)          │  │  │
│  │  │     Encrypted seeds, contacts, txs       │  │  │
│  │  └─────────────────────────────────────────┘  │  │
│  └───────────────────────────────────────────────┘  │
│                        │                             │
│                        │ HTTP (signed txs only)      │
└────────────────────────┼─────────────────────────────┘
                         │
          ┌──────────────┴──────────────────────────────────────┐
          │                             │                       │
    ┌─────┴──────┐     ┌────────────────┴──────────┐    ┌───────┴───────┐
    │  Blockbook  │     │     Esplora Explorer      │    │   NOWNodes    │
    │ (Primary)   │     │  digiexplorer.info         │    │  Blockbook    │
    │ Free, has   │     │  (Fallback #2)             │    │ (Fallback #3) │
    │ scriptPubKey│     └──────────────────────────┘    └───────────────┘
    └─────────────┘
          │ (all explorers failed)
    ┌─────┴──────┐
    │  Node API  │
    │ (Railway)  │
    │ Port 5260  │
    └─────┬──────┘
          │
    ┌─────┴──────┐
    │ digibyted  │
    │ (pruned)   │
    │ RPC 14022  │
    └────────────┘
```

## Projects

| Project | Type | Purpose |
|---------|------|---------|
| `DigiByte.Server.Shared` | Class Library | Outbound-request guard for the two public APIs only (`DigiByte.Api`, `DigiByte.Pay.Api`): URL and resolved-address checks, no redirects, capped reads, client address for rate limits. References no other project. |
| `DigiByte.Crypto` | Class Library | BIP39/BIP84, HD keys, tx building, Digi-ID, WIF import, multisig (redeem scripts, PSBT), PSBT review and signing (`Psbt/`: `PsbtDocument`, `PsbtAnalyzer`, `PsbtSigner`) |
| `DigiByte.Wallet` | Class Library | Wallet service, encryption, contacts, storage abstractions, multisig wallet management |
| `DigiByte.Web` | Blazor WASM PWA | The wallet UI — all pages, components, JS interop |
| `DigiByte.UI` | Razor Class Library (static assets only) | The shared style layer: `css/ui.css` (tokens and component classes), the two self-hosted fonts and the Baku poses DigiPay uses. Referenced by `DigiByte.Web` and `DigiByte.Pay.Web`, which copy it in at build time and serve it from their own origin at `_content/DigiByte.UI/...`. References no other project. See `docs/UI_STYLE.md`. |
| `DigiByte.Api` | Web API | P2P marketplace backend (future) |
| `DigiByte.NodeApi` | Web API | Wraps digibyted RPC methods into REST + Scalar docs; serves a status page and read-only test console |
| `DigiByte.P2P.Shared` | Class Library | Shared models for P2P exchange |

## Key Design Decisions

### Self-Custodial
- Private keys are generated and stored entirely in the browser
- Seeds encrypted with AES-256-GCM, key derived from user's PIN via PBKDF2
- The Node API only receives signed transactions — never sees private keys

### Cascading Blockchain Service
```
FallbackBlockchainService
  ├── Explorer List (tried in order, 2-min cooldown on failure)
  │     └── BlockchainApiService   (digiexplorer.info — Esplora)
  ├── NodeApiBlockchainService     (own pruned node — last resort for reads)
  └── MockBlockchainService        (demo data — development only)
```

**Reads** (balance, UTXOs, tx history, fees): Esplora first → Own Node → Mock (dev) / Error (prod)
**Writes** (broadcast tx): Own Node first → Esplora → Error

That is the order with node use switched off (the default). With node use on (`WALLET_NODE_ENABLED`, specs/005-wallet-own-node-source) a `NodeSourceMonitor` decides, from the node API's `/api/health` plus a height cross-check against an explorer, whether the node is `Active`:

- **Node not active** (starting, syncing, unavailable, stabilizing): explorers only, for reads and sends; the node is not even a last resort, because a syncing node answers address lookups with incomplete data.
- **Node active**, by route class: **fast** routes (transaction lookup, fee, height) and **broadcast** try the node first and fall back to an explorer per request; **address** routes (balance, spendable outputs) stay explorer-first with the node as their fallback (the node answers them by scanning, about 14 s); **history** is explorers only (the node cannot list full history).
- Promotion needs the node to stay ready for a stable period (default 2 minutes); demotion is immediate on a not-ready check, or after three failed node reads in a row.
- In this mode the node client runs in strict mode (a failed request is an error, never a zero), a source switch clears cached answers, and the UI shows a data-source dot with a plain-language detail, plus a banner only on real degradation.

### Balance and history read path (specs/023-faster-balance-history)

A seed wallet watches about 80 addresses. The read path keeps the number of explorer requests per refresh low:

- **Shared reads.** `FallbackBlockchainService` caches each finished read (30 s for balance and history, 15 s for the tip) and lets concurrent identical reads share one request. `InvalidateCache()` (after every send) also drops reads still in flight, through a generation number, so nothing from before a send is stored after it. History is cached per address (`txs:{address}`) whatever page size a caller asks for. `BlockchainApiService` shares one tip height for 10 s across every caller, and pages an address's history past Esplora's 25-transaction page (up to 2,000).
- **Change-only sync** (`WalletHistorySync`, on by default). Each refresh reads one summary per watched address (`GET /address/{a}`: confirmed and pending counts and amounts), computes the balance and the net pending amount from them, and fetches history pages only for addresses whose summary changed, stopping at a transaction already saved. Summaries read in the last 30 s are reused (address discovery seeds them), and a failed summary fails the balance read. Results are merged by txid into a saved, explorer-shaped history, and confirmations are recomputed from each transaction's block and one tip read. Saved data lives in `ISecureStorage` under `addr_summary_{walletId}_{network}` and `chain_history_{walletId}_{network}`, the same storage and protection as the Home cache, and is removed with the wallet.
- **Full re-read once per unlock.** After the first change-only history result, a background task re-reads every used address in full, two requests at a time, giving way to the user's own refreshes. It corrects what summaries can't show (a transaction moved by a reorganisation) and completes a busy address's history, then replaces the saved history in one write. It is skipped when every address was already read in full in this session, cancelled on lock or wallet switch, and retried a minute after a failure.
- **Source order for history.** (1) The SPV gateway's one-pass wallet history (`IWalletHistorySource`, each raw transaction parsed once) while the gateway answers history; (2) change-only sync while an explorer can give summaries (never on regtest, and never while the gateway is first); (3) every address in full, as before. Balance follows (2) then (3); a gateway-first wallet's balance comes from the gateway as before.
- **Tiered refresh** (specs/024-tiered-refresh, on by default with change-only sync). `HotAddressSelector` picks the addresses that can change from data already in memory: those with funds or pending activity, the receive address on show and the 3 handed out before it (SegWit and, when watched, legacy), the next change address, the inputs of a pending send, and addresses with activity in the last 7 days. An automatic refresh reuses a hot summary for 30 s and a cold one for 5 minutes, and reads a share of the oldest cold ones in proportion to the time since the last refresh, so none waits longer than 5 minutes and they never fall due together. Unlock, a send, Home's refresh button and pull, and Activity's pull to refresh (`WalletService.RequestFullCheck()`) read every address. Wallets with fewer than 10 watched addresses aren't tiered. Home's wallet info panel shows "Fully checked N min ago".
- **Send coin reads.** `SendCoinPlanner` lets send, batch send and consolidate read coins only from addresses whose summary (read within 5 minutes) shows funds or pending activity, still fresh; if those can't cover the amount plus 0.01 DGB, the rest are read before "insufficient funds". Without such summaries every address is read, as before.
- **Switches and benchmark.** `/dev/node` has "Change-only history sync" (`dev:history-change-only`) and "Tiered refresh" (`dev:tiered-refresh`) switches and a wallet refresh benchmark that shows time and explorer requests by kind, quiet refreshes with tiering on and off, and how many addresses a send would read, counted by `RequestCountingHandler` on the explorer `HttpClient` in memory only. The switches are for developers, testing and benchmarks: a saved value counts only while the developer view is on (`HistorySyncOptions.FromStorage`); otherwise both are on.
- **Instant pages.** `WalletSnapshotCache` (Web) holds the figures Home has always saved (`cache:balance:{id}`, `cache:transactions:{id}`, `cache:lastFetch:{id}`, the shared `cache:dgbPrice`). Transactions, Receive and Send show them at once and refresh in the background; a refresh that can't reach the chain keeps them with "Last updated". Home's main figure is the confirmed balance, with a separate "Pending ±X DGB" line; Send offers `AvailableDgb` = confirmed + min(0, pending). The coins for a send are always read fresh.

### Paste, drop and payment links (specs/030-desktop-paste-scan)

Desktop users rarely hold a code up to a camera: it is on the same screen or already copied.

- **Rules in `DigiByte.Wallet`** (tested): `PastedCode` (cleaning pasted text, spotting a recovery phrase or private key), `ScanInputMode` (paste or camera first, from device facts and the remembered choice), `PaymentLink` (making and checking `{base}pay#digibyte:…` links).
- **Browser glue** (`wwwroot/js/qrscanner.js`): device facts without prompts, clipboard reading, paste and drop listeners, QR reading from pictures and from screen-share frames. Picture bytes and frames never reach .NET or the network.
- **Routing**: `ScanRouter` also recognises this wallet's own payment link (same scheme, host and port, path `/pay`); a look-alike site's link goes nowhere.
- **`/pay` page and `PaymentHandoff`**: the payment stays after `#`, so the host only ever sees `GET /pay`. With a wallet, the page hands the payment to Send in memory (`PaymentHandoff`, one-shot, like `ProposalHandoff`); without one it shows a read-only page that cannot move funds.
- **Installed app**: `manifest.webmanifest` registers `web+digibyte` → `/pay#%s` next to `web+digiid`. If a browser refuses a placeholder after `#`, the handler is removed rather than moved into the query.

### Personal NFC tags (specs/047-nfc-tags)

Receive can put this wallet's payment link on a tag. It uses the same browser code as DigiPay's storefront tags (`digiNfc`), so writing needs Chrome on Android; elsewhere the person copies the link for a tag-writing app.

- **What a tag holds**: one `{base}pay#digibyte:…` link with an address, an optional fixed DGB amount and an optional public name (`NfcTagLink`). No message, price lock or return address. The payment details are after `#`, so the web host never gets them.
- **Its own address**: `NfcTagService` hands one out as a request does, so Receive's address doesn't move, and marks it with `AddressLabel.Purpose = "nfc-tag"`. One draft per wallet (`nfc-tag-draft:{walletId}`) keeps that address until a tag has been checked or the link copied. A single-key wallet uses its only address, after a warning.
- **Order**: `NfcTagSheet` prepares the address before it shows **Write**, because Chrome starts NFC only during the person's own tap.
- **Privacy**: everyone who taps a tag sees the same address and can look up its payments.
- **After a restore**: payments still arrive, since the address is within the normal search, but the label is gone, so **Write tag again** isn't offered.

### Tapping a tag, store links and other networks in the scanner (specs/047-nfc-tags)

Only the menu's scanner (also Home's) and Send turn these on (`QrScannerModal.PaymentScan`). The other scan buttons behave as before. The rules are in `ScanHandOff` and tested; `ScanRouter` is unchanged.

- **Tap a tag** shows only where the browser can read tags (Chrome on Android), and permission is asked only once it is chosen. A tag is untrusted: its text is never shown or put in the field, a recovery phrase or private key is refused, and Send takes nothing but a payment.
- **Store link** (security-relevant): `DigiPayStoreLink` accepts exactly `{MerchantDashboardUrl}/pay/store/{id}`, from any route. The panel names the site and opens it in a new tab, without access back, only after the person agrees. Every other web link still goes nowhere.
- **Another DigiByte network**: a payment for one is refused from every route and nothing is filled in. Older-style addresses are identical on testnet and regtest, so those two can't be told apart.

### First-receive flow (specs/025-first-receive-flow)

A new user's first session is built around getting a first payment.

- **State per wallet** (`FirstReceiveRule`, `FirstReceiveStore` in `DigiByte.Wallet`): one stored value, `empty`, `history` or `celebrated`. A wallet created on the device is `empty` from the start. Any other wallet is decided by history: saved history with a transaction means `history`; a complete load with nothing in it, after address discovery has finished, means `empty`. Only an `empty` wallet can celebrate, once.
- **What a load proves** (`WalletService.LoadTransactionHistoryAsync`): each call returns its own `Complete` and `AddressesSettled`. A failed summary read is incomplete even though the per-address fallback answers, because that reader returns nothing for an address it cannot reach. The shared `LastHistoryIncomplete` is set from the same result for older callers.
- **Coordinator** (`FirstReceiveCoordinator` in `DigiByte.Web`): Home, Receive and Activity report every history load to it. It keeps the pending celebration in memory and marks the wallet `celebrated` when the overlay is actually on screen, so a celebration that could not be shown is offered again.
- **Shared refresh** (`RefreshPacer`, `AutoRefreshLoop`): Home's poller pacing, used by Home and by Receive, which now checks while open. `NewArrivals` and `IncomingPaymentAnnouncer` are Home's "payment received" notice, one instance per page.
- **First-session marker**: a per-device flag set the first time any wallet shows a transaction. Until then the install banner (outside the setup pages) and the sponsors strip are hidden.

### P2P light-client gateway (optional, off by default)

`DigiByte.SpvGateway` is a separate ASP.NET service that depends only on `DigiByte.Crypto` (specs/011-p2p-spv-gateway). It connects to public peers, verifies
headers (linkage, per-algorithm difficulty, proof of work for all five algorithms), indexes the blocks of a 90-day scan window in SQLite, and serves
`/v1/health`, `/v1/headers`, `/v1/scan`, `/v1/utxos`, `/v1/tx`, `/v1/proofs`, `/v1/broadcast` and `/v1/fee`. It keeps nothing about a request.

In the wallet it is one more source in the chain: `P2pGatewayBlockchainService` answers from the wallet's own sync record (`WalletSyncState`), which is
refreshed through `GatewayIncrementalSync` and rebuilt only from transactions whose merkle proofs `GatewayProofChecker` matched to headers the wallet
verified itself (`GatewayHeaderStore`, `GatewayHeaderSync`). `GatewayTipCrossCheck` compares those headers with public explorers. A readiness monitor with
the same rules as the own-node monitor decides when it may be used, and it sits behind the explorers until the wallet checks proof of work itself.
A question it cannot answer correctly throws `GatewayDeclinedException`, so the next source answers and the gateway is not demoted.

### Explorer Backends

| Priority | Name | Type | URL | Notes |
|----------|------|------|-----|-------|
| 1 | esplora | Esplora | digiexplorer.info | Primary public explorer |
| Last | node-api | Own Node RPC | Railway (configurable) | Pruned node, scantxoutset for reads |

Explorers are registered in `DigiByte.Web/Program.cs`. To add or remove backends, edit the `explorers` list.

### Oracle price and status (explorer backend)

The explorer has no oracle data, so with `DigiDollar:Backend=esplora` two small pieces fill the gap (specs/014-digibyte-io-oracle):

- **Relay** (`DigiByte.Api`: `OracleRelay`, `GET /api/oracle`): fetches `getoracleprice` and `getdigidollarstats` from digibyte.io, validates them, keeps one shared answer (one attempt per kind per 30 s, served until 5 minutes after it was fetched) and serves the merged result. 503 when there is nothing usable, 404 when `Oracle__Enabled` is false.
- **Wrapper** (`OracleEnrichedDigiDollarApi` over `EsploraDigiDollarApi`, fed by `OracleDataServiceClient`): `GetHealthAsync` awaits only the explorer, merges the reading the feed already holds into `NetworkHealth` and asks the feed to refresh in the background. The screens re-merge when the feed reports a change. Mainnet only; an unavailable health stays unavailable.

Display only: the oracle never feeds a transaction. The home balance keeps the market price. The wallet only talks to the relay (`DigiDollar:OracleApiUrl`, https or loopback), never to digibyte.io.

### Daily price ranges for CSV export (spec 031)

The CSV export values each transaction at its local day's price. The wallet makes **one** request per export to the price
service, carrying only a currency, an asset (`dgb` or `dd`) and two dates; nothing about the wallet.

- **Endpoint** (`DigiByte.Api`: `PriceRangeEndpoint`, `GET /api/price/range?currency=&asset=&from=&to=`): returns one price per
  UTC day with a `basis` of `native`, `convertedFromUsd` (the USD price at that day's USD rate) or `peg` (DigiDollar, 1 DD = 1 USD).
  Rate-limited (30/min per visitor), cached for 1 hour, logs status codes only.
- **Archive** (`PriceArchive`, `src/DigiByte.Api/PriceArchive/*.csv`): read-only data shipped with the service:
  `dgb-daily-{currency}.csv` (DGB price per day) and `usd-fx-{currency}.csv` (units per USD per published day). Archived days
  are served first and win over live values. A day without a published rate uses the latest earlier one up to 7 days old.
- **Live sources** (days after the archive only, called by the price service, never by the wallet): CoinGecko
  `market_chart/range` (its free tier covers the last 365 days), Frankfurter/ECB daily rates, and the free `exchange-api` daily
  snapshots for currencies the ECB doesn't publish.
- **Refresh**: `tools/PriceArchiveImport` seeds the archive (a maintainer, once). `.github/workflows/price-archive-refresh.yml`
  runs monthly, appends new days and opens a pull request for review. It never merges, and it fails when a file falls more
  than 300 days behind.

In the wallet, `TransactionExportService` (`DigiByte.Wallet/Services/Export`) reads the complete history through strict reads
(`WalletService.LoadCompleteHistoryAsync`, `DigiDollarService.LoadCompleteHistoryAsync`). These have no per-address cap and
throw on any failure, and they never use the saved copy Activity shows offline. The service then writes the file on the
device; `ExportCsvSheet` saves or shares it.

### Sponsors (list read from GitHub, submissions as pull requests)

The Sponsors page reads `data/sponsors.json` live from the `sponsors` branch of the project's repository (`raw.githubusercontent.com`, one request per page open, last good copy kept in local storage). The form posts to one endpoint on `DigiByte.Api`, a public-contribution intake relay: it validates with the shared rules in `DigiByte.P2P.Shared`, checks the donation on the public explorers, and opens a pull request through a server-side bot token. A maintainer merges; a workflow on the branch regenerates the list. No database is used and `main` is never touched. See [SPONSORS.md](SPONSORS.md) and `specs/006-sponsors-page/`.

### Docker / Deployment

| Compose File | Network | Pruning | `txindex` | Use |
|---|---|---|---|---|
| `docker-compose.yml` | Regtest | Off | Yes | Local dev (instant mining) |
| `docker-compose.testnet.yml` | Testnet | Off | Yes | Integration testing |
| `docker-compose.mainnet.yml` | **Mainnet** | **`prune=550`** | **No** | **Production (Railway)** |

**Mainnet pruned node:**
- Keeps only ~550 MB of recent blocks (saves 35+ GB disk vs full node)
- Full UTXO set is always maintained (`scantxoutset` works)
- `getrawtransaction` only works for mempool and recent blocks
- Tuned for Railway: `dbcache=256`, `maxmempool=50`, `maxconnections=24`
- RPC password **must** be changed before deploying (`digibyte-mainnet.conf`)

**Railway full node (separate project):** a second, preferred setup runs an unpruned `txindex` node (DigiByte Core v9.26.7, wallet disabled) with its own copy of the node API in a dedicated Railway project. The node's RPC port is only reachable over that project's private network; the node API is the single public surface. Operator-only routes (keys, wallet, mining, node control, block invalidate, costly reads) need `X-NodeApi-Key` outside Development. See [RAILWAY_NODE.md](RAILWAY_NODE.md).

**Node API status page and console (spec 038):** the node API also serves two static pages from its `wwwroot`: a status page at `/` and a read-only test console at `/console`, plus a public `GET /api/status` (one shared reading, refreshed at most every 5 s) and the API description at `/openapi/v1.json` in every environment. The console sends requests with `X-NodeApi-Console`; `ConsoleGuard` limits those to 30 a minute per visitor and refuses any route that changes something, even with the operator key. The wallet and DigiPay don't use any of this and their requests are unaffected. See [HOME_NODE.md](HOME_NODE.md#status-page-and-test-console).

**Railway services (existing project):**
1. `digibyted` — Pruned mainnet node (entrypoint override: `entrypoint-mainnet.sh`)
2. `digibyte-node-api` — REST wrapper for RPC
3. `digibyte-api` — P2P marketplace backend

### Multi-Network Support
- Mainnet: `dgb1...` (SegWit), `D...` (Legacy)
- Testnet: `dgbt1...`, `t...`
- Regtest: `dgbrt1...`
- Network auto-detected from WIF key prefix on import

### Wallet Types
- **HD Wallet**: BIP39 mnemonic, BIP84 derivation `m/84'/20'/0'/change/index` (native SegWit)
- **Private Key Wallet**: Single WIF key import, supports both Legacy and SegWit addresses

### BIP44→BIP84 Migration (Temporary)
Wallets created before the BIP84 fix used `m/44'/20'/...` derivation with SegWit addresses — a non-standard combination. On Home page load, the app scans old BIP44 addresses for stranded UTXOs and shows a migration banner if funds are found. Users can sweep all funds to their current BIP84 address in one transaction. This check auto-expires after **May 10, 2026** to avoid unnecessary API overhead.

## UI Architecture

### Layout
- **MainLayout.razor** — Root wrapper, 480px max-width mobile-first container
- **NavMenu.razor** — Fixed bottom nav (5 tabs: Wallet, Pay, P2P, ID, Settings) with frosted glass
- **AuthGuard.razor** — Protects pages: no wallet → `/welcome`, locked → `/unlock`
- **HiddenNavPaths** — Routes without bottom nav: `/welcome`, `/create-wallet`, `/recover-wallet`, `/unlock`, `/about`, `/roadmap`, `/analytics`, `/deployment`, `/help`, `/help/multisig`, `/pay`
- **OfflineBanner** — Amber banner when offline
- **ToastContainer** — Top-center notifications (success/error/warning/info)

### Shared Components

| Component | Purpose |
|-----------|---------|
| `PinInput` | 6-digit OTP input, auto-focus, paste support, shake on error |
| `QrScannerModal` | The scan panel (spec 030): paste first on desktop (field, clipboard, picture paste, drag-and-drop, upload, scan from screen), camera first on phones; same parameters for every caller, `FromMenu` only for the menu |
| `ToastContainer` | Auto-dismiss notifications via NotificationService |
| `OfflineBanner` | Offline indicator via NetworkStatusService |
| `DigiLogo` | Official DigiByte SVG logo, configurable size |
| `ReceiveEmptyState` | Home's empty state: the receiving address, its QR code, Copy address and a link to Receive (spec 025) |
| `FirstReceiveCelebration` | The one-time first-payment celebration, placed on Home, Receive and Activity (spec 025) |
| `TransactionDetailModal` | Tx detail popup — status, fee, explorer link, add to contacts |
| `BakuMessage` | Baku the mascot: one guide, tip or warning card (pose + text); text-only when Baku is Off or the image fails |
| `BakuWarningDialog` | Guardian confirmation ("Go back" / "I understand, continue"), hosted once in `MainLayout` |

### Services (DI in Program.cs)

| Service | Scope | Purpose |
|---------|-------|---------|
| `WalletService` | Scoped | Wallet CRUD, unlock, sign, balance, send |
| `ContactService` | Scoped | Contact CRUD, search |
| `PaymentRequestService` | Scoped | BIP21 payment request management |
| `MultisigWalletService` | Scoped | Multisig wallet CRUD, PSBT signing workflow, co-signer management |
| `SigningRoomClient` | Scoped | Connection to the online signing-room hub (`/hubs/multisig-signing`); connects only when a room is opened or joined |
| `PsbtSigningService` | Scoped | Loads, reviews, signs and broadcasts PSBTs made elsewhere (`/settings/psbt-sign`). Gathers chain facts and runs the pure `PsbtAnalyzer`; holds no PSBT between calls |
| `IPsbtKeyProvider` | Scoped | Implemented by `WalletService`: the PSBT feature's only route to keys. Gives owned scripts (no key material) and signs chosen inputs on a copy |
| `PsbtConfirmationFlow` | Per sign | Fixed order before signing or broadcasting: acknowledgment, spending limit, warnings, then biometrics or PIN. Stops at the first failure |
| `PinAttemptThrottle` | Per page | Wrong-PIN delay shared by the unlock and PSBT signing pages |
| `FallbackBlockchainService` | Scoped | Cascading blockchain backend orchestration |
| `NodeApiBlockchainService` | Scoped | RPC wrapper for own node |
| `BlockchainApiService` | Scoped | Esplora REST API (digiexplorer.info) |
| `MockBlockchainService` | Scoped | Demo data (development only) |
| `AppState` | Singleton | Theme, network, display mode, currency |
| `ThemeService` | Singleton | Dark/light mode toggle |
| `LocalizationService` | Scoped | English and Spanish; text, number style and the saved choice (see Localization) |
| `NetworkStatusService` | Singleton | Online/offline detection |
| `NotificationService` | Singleton | Toast notification dispatch |
| `NfcTagService` | Scoped | A personal NFC tag's own address, unfinished draft and label (specs/047-nfc-tags) |
| `BakuService` | Scoped | Baku presence mode and dismissed tips (localStorage `dgb-baku-mode`, `dgb-baku-dismissed`); picks the single message to show |

### Animation & UX Patterns
- **Page transitions** — `slide-up`, `fade-in`, `scale-in` keyframe animations
- **Interactive feedback** — `press-effect` (scale 90% on active), group hover
- **Loading** — Skeleton shimmer screens, spinner animations, Virtualize for long lists
- **Pull-to-refresh** — Custom touch handler on Home dashboard

### Baku, the mascot (guide and guardian)

Baku is a static, client-side character; there is no backend and no AI. Spec: `specs/002-baku-mascot-guide/`.

- **Messages**: predefined English messages in `BakuCatalog` (id, severity Info/Tip/Warning/Critical, pose, title, body). Only Info and Tip can be dismissed.
- **One at a time**: `BakuService.Current` shows the highest severity, ties to the most recent request. Warning and Critical are never hidden by presence mode; they fall back to text-only when Baku is Off or the image fails to load.
- **Guardian**: `BakuService.ConfirmAsync` / `ConfirmSendRiskAsync` show `BakuWarningDialog` before the seed phrase is revealed, before a DGB or DigiDollar send to a new address or of 50% or more of the balance, before approving a Digi-ID login to a first-time or insecure (HTTP) site (`DigiIdRiskEvaluator`), and on the P2P page. It never permanently blocks a confirmed action and fails open if it cannot check.
- **Send risk rule**: `DigiByte.Wallet.Services.SendRiskEvaluator` (pure, unit-tested) with `KnownAddressProvider` (saved contacts plus previously-sent addresses, derived from existing history).
- **Poses**: transparent WebP files in `wwwroot/images/mascot/poses/`, cut from the source sheets by `tools/mascot-slice/slice.py`. The full-size source sheets stay in the repo but are excluded from publish output.
- **Privacy and CSP**: only a presence mode and tip ids are stored on the device; assets are self-hosted, so the CSP is unchanged.

### Seasonal themes (specs/037-seasonal-holiday-themes)

The wallet dresses up for nine seasons: Winter Holidays (1–30 Dec), New Year (31 Dec – 2 Jan), DigiByte's birthday (10 Jan), Lunar New Year (15 days, to the Lantern Festival, from a built-in table, 2027–2036), Valentine's (12–14 Feb), Easter (Good Friday to Easter Monday, computed), Halloween (15–31 Oct), Diwali (Dhanteras to Bhai Dooj, from a built-in table, 2026–2035) and US Thanksgiving (Thursday to Sunday, the fourth Thursday of November). Where two overlap, the shorter wins, except that Lunar New Year's Day always shows Lunar New Year. Everything runs on the device; nothing is fetched or sent.

- **Calendar**: `Services/Seasons/SeasonCalendar` (pure, unit-tested) resolves the season from the device's local date. When two overlap, the shorter run wins, then `Season.Order`. Adding a season is one calendar entry, its art folder, its CSS block and its strings; no screen changes.
- **Runtime**: `SeasonalThemeService` (scoped) reads the Settings switch (`localStorage["dgb-seasonal"]`, on unless `"off"`), applies the season through `window.seasonManager.apply` in `wwwroot/js/theme.js`, and re-checks at local midnight and when the app comes back into view. `theme.js` re-applies the last season (`dgb-season-last`) before Blazor starts, so the first paint already wears it. Light, dark and system stay a separate choice.
- **Attributes on `<html>`**: `data-season` (the season id; absent is the everyday look), `data-season-paused` (app hidden), `data-season-still` (low-power device) and `data-season-calm` (a calm screen is open). Reduced motion comes from the CSS media query.
- **CSS contract** (`wwwroot/css/seasons.css`): season rules live only under `html[data-season="…"]` and set tokens: `--season-bg` (the app shell), `--season-card-edge` (a strip on `.season-card`, the Home wallet card), `--season-cta-glow` and `--season-cta-deco` (the seasonal dressing on `.btn-primary` and the Scan disc, over the unchanged brand blue, plus a topper on `::after` such as snow or a spider; removed on calm screens) and `--season-nav-accent` (the nav pill). The backdrop is CSS and inline SVG only (C9 lights on a sagging wire, depth-layered snow, glossy hearts, flapping bats, lanterns); nothing but transform and opacity animates. In winter, snow also lies on the wallet card and the nav bar, and `seasonManager` in `theme.js` adds two visual-only tap touches (snow shaken off a button, a tapped light swinging and flashing down the string). They never change text colour, fonts or opacity, so contrast stays as everyday. Every animation stops under reduced motion, paused and still.
- **Backdrop**: `SeasonalBackdrop` in `MainLayout` draws up to 24 particles in a fixed pattern (snow, hearts, bats) plus winter lights, Lunar lanterns, Diwali diyas or the Halloween moon. It sits behind the page, is `aria-hidden` and never takes a tap; Halloween's moon and bats use a second, front layer (`.season-front`) that still takes no taps. `DigiLogo Seasonal="true"` (the large decorative logos only) swaps in `SeasonCalendar.LogoFor(run)`, a costumed logo framed at 1.5 ring radii so its ring lines up with the SVG's and the costume overflows without moving the layout. `SoundService.FlourishFor` maps a festive receive notice to a short flourish that `sounds.js` plays after the receive chime, only when app sounds are on.
- **Calm screens**: `<CalmScreen />` removes the moving layer while it is mounted: send and sign confirmations, the recovery phrase and xpub export, the quick-unlock sheet, the QR scanner and QR codes being shown. The colours stay. The Unlock page is dressed like any other page; seasonal moments wait until the wallet is unlocked.
- **Baku's costume**: `BakuImage` is the only way to draw Baku. `BakuOutfitResolver` (unit-tested) gives the costumed render (`images/seasons/{id}/baku-{pose}.webp`) for greeting, idea and celebrating while a season is on; guard poses, warnings and every other pose stay everyday. The everyday pose sizes the box and the costume is drawn 120 % tall from the bottom, so nothing moves and hats aren't clipped. A costume that fails to load falls back to everyday. Renders come from `tools/seasonal-art/` (prompts and the import script that keys out the background and aligns them).
- **Seasonal notes**: the service registers runtime Baku messages (`BakuService.Register`): the season's greeting on a funded Home, and from 13 to 24 December one safety tip a day (`CountdownTips`). Both are dismissible tips and re-register when the language changes.
- **Moments**: gift-wrapped payment notices on 24–25 December (`ToastStyle.Gift`) and `Hearts`, `Glitter`, `Envelope` and `Treat` for Valentine's, New Year, Lunar New Year and Halloween, all chosen by `SeasonalThemeService.PaymentToastStyle` for `IncomingPaymentAnnouncer`; New Year fireworks and Lunar New Year firecrackers once a year (`SeasonMomentHost`, which asks `SeasonMoments.Due` which is due, and waits while a calm screen is open, checking again on the next page); the New Year's Eve countdown from 20:00 (`SeasonMoments.NewYearCountdown`, in `SeasonalBanner`); the birthday banner with confetti once a year (`SeasonalBanner`); and the winter snow globe (five taps on Baku on Home or Welcome). One-time moments are remembered in `localStorage["dgb-season-moments"]` (`MomentLedger`, earlier years pruned). Under reduced motion each has a still version.
- **Testing a date**: Debug builds accept `?season-date=2026-12-24` (or `=clear`), kept in `dgb-season-date-override`. Release builds ignore it.

### Localization (specs/028-spanish-language-option)

- **Languages**: English and Spanish. Translations are flat key → text files in `wwwroot/locales/{code}.json`; `LocalizationService.SupportedLocales` lists exactly the languages that have a file. Any text missing from a language shows in English, never as its key.
- **Choosing**: Settings → Language opens `LanguagePickerSheet`. At startup the wallet uses the saved choice (`localStorage["dgb-locale"]`), else the browser's first language if it is offered (not saved), else English. A switch only happens once that language's file has loaded; if it can't load, nothing changes and the sheet says so.
- **Live switch**: `MainLayout` wraps the whole shell in `<CascadingValue Name="Locale">`. Every component that shows translated text declares `[CascadingParameter(Name = "Locale")] public string? Locale` and so re-renders on a switch, keeping what the person typed. No page reload. The page's `lang` attribute follows the language, so screen readers pronounce it correctly.
- **Number and date style follow the wallet language, not the browser**: the service sets the default thread culture (`en-US` or `es`), so `ToString("N8")` and similar follow it everywhere. The web project loads only the `icudt_EFIGS.dat` ICU subset (`BlazorIcuDataFileName`), which has both languages; with Blazor's default per-browser subsets a culture other than the browser's is refused at startup.
- **Machine-read values never use the display style**: payment links, QR codes, navigation query strings, storage and API calls use `InvariantCulture` (`PaymentRequest.ToUri`/`FromUri`, `ScanRouter`, `DonationInfo`). Link amounts accept only digits and one point, so `amount=1,5` is left empty rather than read as 15.
- **Typed amounts**: `DigiByte.Wallet.Services.AmountEntry` (pure, unit-tested) reads Send, Receive and spending-limit amounts the same way in every language: a comma or a point is the decimal mark, more than one mark is refused, and one mark followed by exactly three digits that could be a thousands mark ("1.234") is returned as ambiguous so the screen asks which was meant (`AmountAmbiguityChoice`). Amounts the wallet fills in itself (a link, a scan, Max) are recorded as already settled.
- **Adding a language**: add `wwwroot/locales/{code}.json` with every English key, one line in `SupportedLocales`, and check `BlazorIcuDataFileName` covers it. `LocaleFilesTests` enforce key parity, matching placeholders, that every `L.T("…")` key exists, and that the in-scope screens have no fixed English.
- **Review**: Spanish security and money warnings need a native speaker's approval before release (`specs/028-spanish-language-option/translation-review.md`).

## DigiDollar mint and redeem foundations (specs/015)

The building blocks for minting and redeeming DigiDollar from the wallet's own keys. Nothing user-visible uses them yet; spec 016 adds the screens. The formats, with what's confirmed on chain and what's source only, are in [docs/research/digidollar-mint-redeem-format.md](research/digidollar-mint-redeem-format.md).

- **`DigiByte.Crypto/DigiDollar/`** is pure (no network, clock, randomness or files; `PurityTests` enforces it):
  - `DigiDollarConsensus`: tiers, limits and constants per network, from DigiByte Core v9.26.7.
  - `CollateralScript`: the collateral P2TR (NUMS internal key, Normal and ERR leaves) and its control block.
  - `MintBuilder`, `RedeemBuilder`: unsigned transactions in Core's exact layout, or a refusal with a reason. `DigiDollarSigner` signs them (the collateral through the Normal leaf, everything else key path).
  - `CollateralCalculator`, `EmergencyBurnCalculator`, `DigiDollarFeeEstimator`: Core's arithmetic, used to check the node's figures rather than trust them.
  - `VaultReader`: the **only** decoder of mints and redeems.
- **Node API**: the DigiDollar indexer runs every type 1 and type 3 transaction through the same `VaultReader` into the `dd_vault` table (index version 3), so the index and the wallet can't read a vault differently. The mempool overlay adds pending mints, pending redeems and recently seen mints. `POST /api/digidollar/vaults/by-owner` and `GET /api/digidollar/vaults/{mintTxid}/{vout}/redeem-needs` serve them; states are worked out at read time. `GET /api/digidollar/vaults` (spec 016) lists every mined vault a page at a time with per-state totals and no owner keys, and the status page's `/vaults` tab (`vaults.html`, `assets/vaults.js`, under the same strict CSP as the other pages) draws it.
- **Tests**: golden vectors from real chains (`Vectors/golden-vectors.json`), and opt-in regtest suites (`Category=DdRegtest`) that the `digidollar-regtest` CI job runs against a real Core node.

## DigiDollar mint and redeem service (specs/016)

The screens that mint and redeem DigiDollar on top of the spec 015 building blocks. Minting is on for everyone (`DigiDollar:MintEnabled` true since 2026-12-11); the wallet's labs toggle still turns it on for one wallet in a build with the setting off; a wallet that already has vaults always sees them and can redeem.

- **`DigiDollarMintService`** (`DigiByte.Wallet/Services/DigiDollarMint/`, behind `IDigiDollarMintService`): quote, mint, vault list, redeem and unlock reminders. Keys never leave the browser; it builds and signs with the spec 015 builders and checks the node's figures with the calculators instead of trusting them.
- **Seams**: `IDdSessionProvider` (the unlocked seed wallet), `IDigiDollarNodeApi` (node reads and broadcast), `DigiDollarStore` (the per-wallet list of attempts, vaults, pending redeems and reminders, encrypted like the rest of the wallet), `IDdFeeSource` (the wallet's own SegWit DGB outputs that pay fees) and a clock. Tests replace each of them.
- **Node API reads it uses**: `GET /api/digidollar/collateral/estimate` (the quote), `POST /api/digidollar/vaults/by-owner` (owner keys only ever in the body) and `GET /api/digidollar/vaults/{txid}/{vout}/redeem-needs`. A failed read keeps the last list, marked stale with its cause; node actions are hidden while it is stale.
- **Web layer**: `DigiDollarMintSwitch` (release setting or labs flag, and whether the wallet has vaults), `DigiDollarMintViewModel` and `DigiDollarRedeemViewModel` (the only callers besides the hub and vault pages), `DdReminders` (due unlock reminders; reloads when the vault list changes and refreshes it in the background while a vault is locked), and the `Components/DigiDollar/Dd*` pieces: hub tabs, balance hero, step bar, tier picker, quote ring, vault door, time-lock bar.
- **Vaults minted in DigiByte Core** (FR-051 to FR-053): a Core vault's owner key comes from Core's own seed, so the wallet can only watch it. `CoreDescriptors` reads the Taproot extended public keys from Core's `listdescriptors` output and refuses the whole paste if it holds any private key (key data starting 0x00, whatever the prefix) or only keys of the other network. `DigiDollarMintService.Core` runs the restore's gap search on each branch through the same `vaults/by-owner` read, after the wallet's own refresh, and keeps the result in `CoreWatches` and a separate `CoreVaultCache`: never in the totals, the reminders or redeem, and a failed Core read never marks the wallet's own list stale. Proven on regtest against a vault minted by Core's own wallet (`MintRedeemRegtestTests.G_`).

## Online multisig signing rooms (specs/017-multisig-online-signing)

`DigiByte.Api` hosts `/hubs/multisig-signing` (`MultisigSigningHub`, rules in `Multisig/SigningRoomRegistry`), a
co-signer coordination relay under constitution 1.2.0. Connections are anonymous; a connection sees or changes a room
only after a single-use `CoSignerProof` (signing-room domain) shows it holds one of that room's co-signer keys. Rooms
carry public data only (keys, PSBT, signatures, display names, status), live in memory, end after 15 minutes to 24 hours
(`MultisigSigning:MaxLifetimeMinutes`, default 1440), and are swept every 15 s. Per-connection limits: 5 failed joins per
minute, 10 rooms per hour; negotiate requests are limited to 30 per minute per client address. Logs and metrics
(`DigiByte.Api.SigningRooms`) hold anonymous counts only.

**Deployment constraint:** rooms live in one API instance's memory. Run a single instance, or route
`/hubs/multisig-signing` with sticky sessions so every participant of a room reaches the same instance.

## DigiPay DigiDollar on the merchant's own key (specs/035)

DigiPay takes DigiDollar (DD) the way it takes DGB: straight to the merchant's own wallet. It runs no DigiDollar node and never holds DD or a private key.

- A store keeps the merchant's DigiDollar account public key (`xpub`/`tpub` at `m/86'/coin'/0'`, shown in the DigiByte Wallet under **Settings → DigiDollar key for DigiPay**). `DigiDollarAccountKey` in `DigiByte.Crypto` checks it (network, account depth, never a private key) and derives receive address `0/i` as a BIP86 Taproot output, the same address the wallet derives from the seed. Saving the key needs the first address the merchant checked against the wallet.
- `DdAddressAllocator` gives every DD address (explicit DD payments, the buyer's DD option, the donation address) the next index of the key's shared `DdKeySequences` row, with one atomic `UPDATE … RETURNING`. Stores with the same key share the sequence, and `DdAddresses` (unique key + index) records each address, so none is given out twice.
- `InvoiceMonitor` reads DD arrivals and confirmations from the public Esplora explorer through the wallet's `EsploraDigiDollarApi` (`IDdChainProvider`, one client per network): the total received on the address, and real confirmations of the transaction that completed the amount. Underpaid DD payments stay watched through the 3-day late window.
- `DdAvailability` reports DD available while the explorer answers and DigiDollar is active (cached 30 seconds per network). While it can't be reached, DD payments wait and catch up later, the buyer's DD switch isn't offered, and DGB is unaffected. Creating DD addresses never calls the explorer.
- The wallet's DigiDollar scan can look 500 addresses past the last paid one (`/recovery`, "Look further for DigiDollar"), since DigiPay may give out many unpaid addresses.

## DigiPay DigiByte addresses

- A store with an xpub gets a new address `0/i` for each payment. `StoreAddressAllocator` takes `i` from the key's `DgbKeySequences` row with one atomic statement, so stores that use one key at the same time, of one merchant or several, never get the same address. The row's id is a hash of the network, public key and chain code (`DgbKeySequences.IdOf`), so the prefix the key was pasted with doesn't matter. A counter never goes down. Stores with a single address have no counter.
- `Stores.DgbKeyId` holds that id. A migration can't compute it, so the API fills it at every start (`FillAsync`) and raises each key's counter to the highest `NextAddressIndex` among its stores.
- **During a deployment** the previous version still takes payments after the fill, and counts only in `Stores.NextAddressIndex`. Every allocation therefore also looks at the highest number among the key's stores, and writes the store's own number back. No address given out before the switch is given out again, and going back to the previous version doesn't make a store start over. Only while the previous version is running, and only for stores that share a key, can it still repeat an address the new version gave to another store.
- **Donation address:** always index 0. Asking for it keeps later payments off index 0 in every store with the key. It is the same for all those stores, and if a payment took index 0 before anyone asked, the two share it.
- **The wallet's search limit:** the DigiByte Wallet, like most, stops looking after 20 unused addresses in a row (`WalletService.ReceiveGapLimit`). Unpaid payments use up addresses, and with a shared key those of all its stores add up in one row. A payment behind 20 or more unpaid ones is confirmed by DigiPay, but the wallet may not show it until an earlier address is paid or the merchant searches further under **Recovery** (up to the first 5,000 addresses, `MaxReceiveSearch`). The storefront reuses expired addresses from 15 unused on, but counts each store separately, so two busy pay pages on one key can pass 20 together. A key of its own for each store avoids this.
- **SQLite** (development and tests) runs without connection pooling: when several requests open connections at once, the driver's pool can give one connection to two of them, which fails with "SQLite Error 5: unable to delete/modify collation sequence due to active statements".
- **Tests on Postgres:** set `DIGIPAY_TEST_POSTGRES` to a throwaway local server and run, for example, `dotnet test tests/DigiByte.Pay.Api.Tests --filter "FullyQualifiedName~SharedXpub"`. Each test makes and drops its own database. Some other tests hold SQLite-only SQL.

## DigiPay storefront QR and store pay page (specs/045)

A merchant prints one sign; a shopper scans it, types an amount and gets the normal checkout.

- **Anonymous checkout creation** is the constitution 1.3.0 auth-boundary exception. It is off until the store's owner turns it on (`PayStore.PayPageEnabled`, xpub stores only), limited to 5 tries a minute per visitor and 20 per store with 15 unpaid checkouts open at most (`StorefrontLimiter`), and the server picks the address and rate. It moves no funds and returns only the store name and what is needed to pay.
- `GET /v1/pay/public/stores/{id}/pay-page` and `POST .../checkouts` (`StorefrontCheckoutService`) make a `PaySession` with `Source = "storefront"`, a 10-minute expiry and an optional `ShopperNote` that only the merchant sees.
- **Addresses** come from `StoreAddressAllocator`. Once unused addresses approach the wallet's gap limit, an expired unpaid storefront address is reused after the explorer confirms it never received anything, unless another store gave it out too.
- **Unpaid storefront checkouts** that expired are left out of lists, counts, CSV and analytics, and send no `session.expired` webhook. A late payment brings one back as usual.
- **DigiDollar cutoff:** with 400 or more unpaid DD addresses in a row on the store's key, new storefront checkouts offer DGB only, keeping strangers short of the wallet's 500-address search.
- **The sign** is one SVG sized in millimetres (`StorefrontSheet`), used for the preview, print, Save as PDF and the 300 dpi PNG. Design choices and the logo stay in the merchant's browser (`storefront.js`).
- **NFC tags** (specs/047): `StorefrontNfc` writes the sign's link to a tag, reads it back, and offers to lock it. All browser NFC code is `digiNfc` in `DigiByte.UI/wwwroot/js/nfc.js` (Chrome on Android only; copy the link elsewhere). Chrome starts NFC only during the person's own tap and the dashboard runs on the server, so `digiNfc.bind` handles those buttons in the browser and reports each state to `OnNfcState`. Tags hold only the `https` link, never an address, key or amount.
- With `DigiPay:TrustedClientKey` set to the same value on Pay.Api and Pay.Web, per-visitor limits count the shopper rather than the web server.

## DigiPay privacy page

`Privacy.razor` (`/privacy`, linked in the footer) tells visitors what DigiPay stores, why, for how long and which other services are involved. It describes what the code does, so a change that stores something new, keeps it longer or sends data to another service changes this page and its date too.

## DigiPay merchant map (specs/048)

Merchants list a store on a public world map; operators look listings over afterwards; visitors use it at `/map` once an operator opens it. Running it: `docs/MERCHANT_MAP.md`.

- **Private and public fields** are separate in `MapListing`: `Address`/`Lat`/`Lon` belong to the merchant, `Public*` is what others may get. For "Only the area" the public ones hold the centre of a grid cell about 1 km across (`AreaGrid`) and the town nearest to that centre (`MapArea`), so neither gives the real place away. Operators, audit entries and logs get only the public ones.
- **Who may see what** is one query, `MapVisibility.Listings`: published, not hidden, not lapsed, mainnet and able to receive, and the map open. Everything public must go through it.
- **Hidden is sticky**: only an operator clears `HiddenAt`. Removing a listing empties the row instead of deleting it, and the record of the hiding outlives the store.
- **Operators** are the Digi-ID addresses in `DigiPay:OperatorAddresses`, with a sign-in token, never a key (`OperatorGate`). Everyone else gets the same empty 404 as for an unknown address. Each action and its `MapOperatorAction` are saved together, against the `Version` the operator saw. `MapQueue` defines what waits for them; `GET /v1/pay/me` gives operators its total for the dashboard menu.
- **Places** come from GeoNames data in the API (`PlaceIndex`): town search, country, time zone. The optional address lookup (`AddressLookup`) is off until `DigiPay:AddressLookupUrl` is set.
- **The map** is MapLibre with borders and town names from this site (`wwwroot/js/map/`), loaded only by pages that show it. From zoom 10.5 streets are added (`streets.js`), which the browser gets from OpenFreeMap; nothing is asked of it before, nor for the public page's view after "Near me". Street View is only a link. The preview, the operators' page and the public page draw the same card (`card.js`), which adds everything typed by someone as text.
- **The public page** (`MerchantMap.razor`) draws only the frame and the counts on the server; `map-page.js` does the rest in the browser. The whole list is downloaded once, so moving the map, searching store names and "Near me" send DigiPay nothing. DigiPay learns only the text of a town search and which card is opened. What a link asks for stands after `#`, which browsers don't send.
- **The turning globe, "Surprise me" and the "New" mark** (`js/map/discover.js`) run in the browser alone. The globe turns at most once around, stops at any touch, scroll or key, and never moves with reduced motion.
- **Two copies of the list**: Pay.Api builds it at most once a minute (`MapSnapshot`), Pay.Web keeps it compressed for a minute (`MapData`) and browsers for another, so a removed listing is gone within about three minutes. Cards are read fresh from the database by the API and may be kept by the browser for a minute.
- **A shared link** holds the view after `#`. Browsers don't send that part, but `blazor.web.js` tells the server the whole address when it connects, so `js/map/link.js` (loaded before it on every page) takes the view out first. The map position is never written to the address bar, only into links people share and the browser's own history entry.
- **One short run a day** (`MapDailyJob`, inside Pay.Api) refreshes "Recently paid", takes quiet listings off and deletes old reports. It counts only payments made before today (UTC), so running again after a restart changes nothing and the mark can't show when a payment came in.
- **Community places** (`MapPlace`) are suggested anonymously (`MapSuggestionIntake`: 5 an hour per visitor, 200 waiting) and public only once an operator has set the pin and approved them, and while they were checked in the last 6 months and 30 days. They have no store, so no payment link and no paid mark. DigiPay never opens the proof link, and only operators get it.
- **"Is it the same place?"** (`PlaceMatcher`) compares names loosely, within 15 km of the town when suggested and 200 m of the pin when approved. A store that shows only its area is looked for in the whole area and marked for operators, because approving the same business as a community place would give its private address away. Visitors are asked only about what is public; operators also see hidden, waiting and removed ones. An owner's listing replaces a community place only when an operator agrees (`ReplacesPlaceId`).
- **Reports** are anonymous (constitution 1.4.0): `MapReportIntake` keeps the limit per visitor in memory only, merges reports for the same place and reason into one row and stops at 500 open ones. A report never changes what is shown.
- **Pins** (`pins.js`) are drawn in the browser, one picture per kind and category. Pointing at one with a mouse shows a preview (`preview.js`) from the list already loaded; only opening a card asks the API.
- **"Add your business"** (`/add-your-business`) is the same form as "Suggest it" (`MapSuggestFields`, `suggest-dialog.js`) worded for owners. It works while the map is closed; the API then never says that a similar place is listed.
- **While the map is closed** the API answers 404 to everyone but an operator, except for the town search and new suggestions, and `/map` shows a plain message. The page's script then asks once with the stored sign-in token; Pay.Web passes it on and never keeps or shares what comes back.

## DigiPay account deletion

A merchant deletes their own account in the dashboard under **Settings → Delete account** (`AccountDeletionPanel`), for good.

- **Who**: only a Digi-ID sign-in (`dps_`), never an API key or a till tablet. `GET /v1/pay/me/deletion` says what would go and what stands in the way; `POST /v1/pay/me/delete` needs the account's name (`confirm`).
- **Refused (409) while a payment is in progress**: open for payment, seen, or paid with fewer than 6 confirmations. Sandbox payments don't count. Expired payments still watched for late money are only a warning, since that money reaches the merchant's wallet anyway.
- **What goes** (`AccountDeletion.EraseAsync`, one transaction): every row tied to the merchant or to any store they ever had, so also what an earlier deleted store left behind. A new table that names a merchant, store or payment must be added there; `AccountDeletionTests` fails until it is. A second pass 5 minutes later (`AccountDeletionFollowUp`, in memory) removes what a request or webhook already running wrote after the first.
- **What stays**: the address counters, so no used address is given out again, and `MapOperatorAction` with the random ids of the listing and account and the operator's reason. `DdKeySequence` keeps its next index and the last paid one. `DgbKeySequence` keeps the next index of an xpub under a hash of the key, and a store that is given that xpub later goes on there. It is also kept when only a store is deleted or its xpub is changed, removed or entered again.
- **Coming back** with the same Digi-ID makes a new account with a new id, so operators no longer see that the earlier one had a hidden listing.
- **Afterwards** store signs, payment links and receipts say that DigiPay doesn't have them and warn against paying to a saved code. The API can't tell a deleted account from a wrong link, and the pages say so. A tip link that holds a plain address keeps working: it never needed the account.

## DigiPay audit log addresses

`AuditLogger` records who did what and the merchant's network address (`AuditEvent.ActorIp`). Dashboard and POS pages call Pay.Api from Pay.Web's server, so the socket address alone would be a server's. `TrustedClient.AuditAddressOf` decides what to store:

- **Pay.Web names the visitor** (`X-DigiPay-Client-Address` with the matching `X-DigiPay-Client-Key`): that address. Pay.Web takes it from the page's live connection (`VisitorConnection`, one per circuit, read again after a reconnect) and sends it on signed-in calls that change something (`VisitorHeaders.AddToChange`).
- **A dashboard session or POS tablet key without that:** null, shown as "Unknown". Without `DigiPay:TrustedClientKey` on both apps this is every dashboard and POS entry. The address header without the right key is ignored.
- **Any other API key:** the caller's address as the rate limits read it (`ClientAddress.Of`, the rightmost `X-Forwarded-For` entry). A merchant API key typed into the POS page by hand looks the same as a direct call, so without the trusted key its entries show Pay.Web's address.
- **Background jobs:** null, shown as "—".

Entries written before this rule keep the address they were stored with.

## DigiPay buyer's choice of DGB or DigiDollar (specs/033)

A payment priced in a regular currency can be paid in DGB or DD. It stays one `PaySession` with one `PaySessionOption` row per currency; the session's own `Currency`, `Address` and amounts always describe the currency in effect.

- The DGB option is made with the session. The DD option is made the first time the buyer picks DD (`POST /v1/pay/sessions/{id}/options/dd`, anonymous and rate-limited), with an address from the store's DigiDollar key, and priced once: USD at 1:1, other currencies at the USD rate, rounded up to the cent.
- `InvoiceMonitor` watches every option of an unlocked session (the explorer for both; a DD error never stops DGB). The first funds lock the session to that option by copying it onto the session, so receipts, webhooks, stats and the POS need nothing new.
- After the lock, and through the 3-day late window, funds on the other option are recorded as an extra payment (`session.extra_payment`), which the merchant refunds from their own wallet.
- All of it is off until `DIGIPAY_DD_SURFACES` is on. Set it in production once spec 035 is live there.
