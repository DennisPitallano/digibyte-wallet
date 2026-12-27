# Roadmap

## Completed

### Phase 1 — Wallet Core
- [x] BIP39/BIP84 HD wallet (24-word mnemonic, native SegWit)
- [x] AES-256-GCM encrypted seed storage (PBKDF2 key derivation)
- [x] Send/Receive with QR codes
- [x] Real transaction signing + broadcasting (NBitcoin)
- [x] WIF private key import (auto network detection)
- [x] Multi-network (Mainnet, Testnet, Regtest)
- [x] Light/Dark theme with DigiByte branding

### Phase 2 — Features
- [x] Contact book with CRUD, QR scan, format badges
- [x] Payment requests (BIP21 URIs with QR)
- [x] Requests that know when they're paid: keypad in DGB or your currency, a Paid! moment, Your requests with filters (specs/036)
- [x] Digi-ID passwordless authentication
- [x] Configurable fee rates (Low/Normal/Fast presets, sat/vB control)
- [x] Fiat/DGB amount toggle with CoinGecko pricing
- [x] Multi-currency fiat — USD ($), EUR (€), GBP (£), PHP (₱), JPY (¥)
- [x] Remittances with fee comparison

### Phase 4 — Infrastructure
- [x] Node API (87 RPC methods + Scalar docs)
- [x] Docker regtest (instant mining, local dev)
- [x] Docker testnet (real network)
- [x] Docker mainnet pruned (`prune=550`, tuned for Railway)
- [x] Multi-explorer fallback (Esplora → Own node)
- [x] Polly resilience — per-client retry, circuit breaker, timeout
- [x] Two-tier caching — MemoryCacheService (TTL + dedup) + IndexedDB persistent
- [x] Production log suppression (HTTP/Polly → Warning; Dev → Information)
- [x] Railway deployment config (`railway.toml` with 4 services)
- [x] Dockerfiles for API (multi-stage .NET 10) and Web (Blazor WASM + Nginx)
- [x] CoinGecko price proxy (server-side, IMemoryCache 60s TTL)
- [x] ForwardedHeaders for Railway reverse proxy
- [x] Config-driven CORS (comma-separated origins)
- [x] Toast notifications

### Phase 5 — Multisig
- [x] M-of-N multisig wallet creation (configurable thresholds)
- [x] Co-signer management (public key import, BIP67 sorted keys)
- [x] P2SH-P2WSH and P2WSH multisig address derivation
- [x] PSBT signing workflow (create, sign, combine, finalize, broadcast)
- [x] Sign PSBTs made elsewhere (Advanced mode): review, sign this wallet's inputs, export, broadcast when complete
- [ ] Verify other participants' amounts in shared PSBTs (PSBT signing, Story 4)
- [x] Import multisig wallet via redeem script (watch-only or signing)
- [x] Pay several recipients (2 to 20) from one shared-wallet proposal; co-signers see and sign every line at once (specs/029)
- [x] Pick your own wallets and saved contacts on a shared wallet's Send
- [x] 6 multisig UI pages (list, create wizard, import, detail, send, pending)
- [x] 52 unit tests (MultisigService, MultisigWalletService, MultisigModels)

### Security & Stability
- [x] PIN lockout — exponential backoff after 3 failed attempts
- [x] Global error boundary — styled crash recovery screen
- [x] Content Security Policy — all assets self-hosted (Tailwind, Inter font, jsQR)
- [x] MemoryCacheService TryGet fix for value types
- [x] CoinGecko price — throw on failure for proper fallback chain
- [x] Currency cache invalidation on fiat change
- [x] IndexedDB zero-guards (no storing/loading 0 prices)

### UX Polish
- [x] Self-hosted Tailwind CSS v3 (purged ~37KB)
- [x] Self-hosted Inter font (woff2)
- [x] Self-hosted jsQR (CSP compliant)
- [x] DigiByte favicon and app icons (SVG + PNG)
- [x] OTP-style PIN input with auto-focus + shake animation
- [x] QR code scanner (camera-based + file upload)
- [x] Paste / Scan on desktop: paste codes or screenshots, drop pictures, read a QR code from another tab (specs/030)
- [x] Payment links (`/pay#digibyte:…`) that open Send for wallet users and a read-only payment page for anyone else
- [x] Seasonal themes: nine seasons with scenery, a costumed Baku and logo, holiday moments, and a Settings switch (specs/037)
- [x] Recovery phrase input — masked textarea, word-by-word mode, BIP39 auto-suggest, multi-separator paste
- [x] Loading skeletons (balance, price, transactions)
- [x] Send page form disabled during loading
- [x] Real-time amount warnings (exceeds balance, below minimum)
- [x] Send page immediate loader on Review/Send buttons
- [x] Send success animation
- [x] Transaction detail modal with explorer link
- [x] Address format labels (Legacy/SegWit/P2SH)
- [x] Forgot PIN recovery + Delete wallet + close button
- [x] Pull-to-refresh on Home dashboard
- [x] Onboarding walkthrough (5-step carousel)
- [x] Offline banner
- [x] PWA install banner (native beforeinstallprompt, session-scoped)
- [x] Settings → "Install app" entry for Android (native prompt), iOS (Add to Home Screen steps) and desktop
- [x] Donation balance display on Deployment page with USD conversion
- [x] Donation address copy-to-clipboard button
- [x] Cached donation data (5-min TTL) + refresh buttons
- [x] Donation history page (`/donations`) with per-tx USD values
- [x] Version and tagline on Unlock/CreateWallet pages
- [x] Developer tools guard (Development only)
- [x] Config-driven network defaults (mainnet prod, testnet dev)

### Open Source & Documentation
- [x] LICENSE, CONTRIBUTING, CODE_OF_CONDUCT
- [x] GitHub issue/PR templates
- [x] Architecture documentation
- [x] Process flow documentation (per-page technical flows)
- [x] Comprehensive README with configs, run/test instructions
- [x] Video tutorials — Install PWA, Recover/Import Wallet, Send DigiByte (`docs/media/`)
- [x] Help Center (`/help`) — 14 searchable accordion tutorial sections, report issue / suggest feature
- [x] Multisig Guide (`/help/multisig`) — visual flows, real-world scenarios, step-by-step walkthroughs, technical details
- [x] Help links on Welcome, Unlock, CreateWallet, Settings, About pages
- [x] Multisig quick-access from Home page + guide link on MultisigCreate

### DigiDollar mint and redeem (specs/016)
- [x] DigiDollar hub with Overview, Vaults and Activity tabs (shipped to everyone in 0.12.0; Vaults shows once a wallet mints or holds vaults)
- [x] Mint in three steps with a $100 trial vault, vaults drawn as safe doors, vault detail, unlock reminders, redeem with the emergency rule explained
- [x] Watch vaults minted in DigiByte Core from its `listdescriptors` output (read-only; redeemed in Core)
- [ ] Redeem a Core-minted vault from this wallet (would need Core's private key imported; not planned without demand)
- [x] Minting for everyone: `DigiDollar:MintEnabled` turned on 2026-12-11. The release gate (design sign-off per screen in both themes, a moderated test with 5 first-time users, a mint timed on a mid-range phone, a read-only mainnet `vaults/by-owner` check) was not recorded as passed before it went on
- [x] DigiDollar guide at `/help/digidollar` (spec 040): the basics, mint and redeem demos that play the real screens, a calculator for the Review figures, a vault's life, and why vault looks (Bronze to Obsidian) change nothing (spec 041) (0.13.0)
- [x] Help when the DGB is short (specs 042–044): every lock period can be previewed, each tile says how close you are, Receive fills in what's missing, and Mint notices when it arrives (0.13.0)

## In Progress

### Alpha Release Prep
- [x] Spanish: language setting, live switch, core screens translated (specs/028-spanish-language-option) — shipped in 0.10.0
- [ ] Node API OpenAPI/Swagger export
- [ ] API usage examples in docs

## Planned

### Phase 3 — P2P Exchange
- [ ] Order book (buy/sell offers)
- [x] M-of-N multisig wallet support (completed in Phase 5)
- [ ] Trade flow (initiate → pay → release)
- [ ] SignalR real-time chat (TradeChatHub)
- [ ] Reputation system (ratings, badges)
- [ ] EF Core + PostgreSQL

### Multi-Language
- [x] Language setting with English and Spanish; switches without a reload (specs/028-spanish-language-option)
- [x] Settings, onboarding, unlock, Home, Receive, Send and History translated
- [x] Contacts, Digi-ID, DigiDollar, multisig (every page and the signing rooms), Recovery Tools, Manage Wallets, Payments, Help and the version dialog translated
- [x] Baku's messages, the secondary pages (About, Roadmap, Sponsors, Network status and the tools) and the last English on the main screens translated (0.12.0)
- [ ] Messages that come straight from shared services or the server (some error details, the boot repair screen) are still English
- [ ] More languages (each needs a full translation file and a native-speaker review of the warnings)

### UX Enhancements
- [x] Transaction search/filter (date, amount, direction)
- [x] Biometric unlock (WebAuthn PRF fingerprint/face)
- [x] Biometric send confirmation (WebAuthn assertion)
- [x] Batch send UI (TransactionBuilder supports it)
- [ ] Transaction confirmation detail view (inputs/outputs/fee)

### NFC Tags (specs/047)
- [x] Storefront tags: a merchant writes their DigiPay store's pay page link to a tag (0.14.0)
- [x] Personal tags: write a receive or tip link to a tag from Receive (0.14.0)
- [x] Tap a tag in the wallet's scanner (0.14.0)
- [ ] Checks with real phones and tags, which were not recorded as passed before 0.14.0 (specs/047 tasks T019, T035, T045 and T046)

### Merchant Map (specs/048)
- [x] Public world map of places that take DigiByte at `/map` in DigiPay: listings, filters, reports, suggestions and "Surprise me" (built, not released)
- [ ] Checks on a real phone and with a first-time visitor, then opening it to the public (`docs/MERCHANT_MAP.md`)
- [ ] Streets under the pins, once there is money for the hosting (`docs/MERCHANT_MAP.md`, "Streets, for later")

### Advanced Features
- [x] Multiple wallet support (switch between wallets)
- [ ] Address book import/export (CSV)
- [x] Transaction history CSV export (DGB and DigiDollar, daily fiat values; spec 031)
- [ ] DigiAssets (custom token support)
- [x] Watch-only wallets (xpub import)
- [x] Deep address search for payments beyond the 20-address gap (up to 5,000 addresses)
- [x] Spending limits / transaction alerts
- [ ] Hardware wallet support (Ledger/Trezor)

### Technical Debt
- [ ] PWA offline mode improvements (background sync for pending tx)
- [x] Service worker update notification ("Update available" banner)
- [x] Unit tests for WalletService + multisig + biometric + spending limits (233 total)
- [ ] E2E test suite (Playwright)
- [ ] Performance optimization (lazy loading)

### Deployment
- [x] Railway production deployment (API + Web + Nginx)
- [x] Docker production images (multi-stage builds)
- [x] CI/CD pipeline (GitHub Actions): wallet release build and hash manifest on `wallet-v*` tags, SDK and plugin publishing
- [x] Automated testing on PR (wallet, API and DigiPay test jobs; Lighthouse check for DigiPay)
