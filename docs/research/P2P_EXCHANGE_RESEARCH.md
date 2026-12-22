# P2P Exchange — Market Research

_Research date: 2026-11-30. Goal: let users buy and sell DGB for their local or preferred currency, from inside the wallet._

This is research, not a spec. It looks at how today's P2P markets work, what of that fits a self-custodial DigiByte wallet, and what blocks us. When a direction is chosen, it becomes a `specs/0xx-*` feature.

---

## 1. What we already have

| Piece | Where | State |
|---|---|---|
| Order, trade, reputation, review and dispute models | `src/DigiByte.P2P.Shared/Models/` (`P2POrder`, `Trade`, `UserReputation`, `TradeReview`, `Dispute`, `ChatMessage`) | Models only |
| REST endpoints `/orders`, `/trades`, `/users/{id}/reputation` | `src/DigiByte.Api/Endpoints/P2PEndpoints.cs` | Placeholders (return empty / echo) |
| Real-time trade chat | `src/DigiByte.Api/Hubs/TradeChatHub.cs` | Skeleton, no auth (`SenderId = Guid.Empty`) |
| M-of-N multisig, PSBT signing, online signing rooms | specs 007, 016–029 | **Shipped** — this is the escrow engine |
| Fiat prices (USD, EUR, GBP, PHP, JPY) | CoinGecko feed | Shipped — usable as the price index |
| Digi-ID (sign-in by signing a challenge) | `DigiByte.Crypto/DigiId`, `DigiIdEndpoints.cs` | Shipped — usable as account-less trader identity |
| Roadmap entry "Phase 3 — P2P Exchange" | `docs/ROADMAP.md` | Order book, trade flow, chat, reputation, EF Core + PostgreSQL |

The hard part of a non-custodial P2P exchange is the escrow, and we already have it: a 2-of-3 multisig address plus PSBTs signed in the browser is how Hodl Hodl and LocalCoinSwap escrow Bitcoin.

---

## 2. How the market does it

### 2.1 Custodial P2P (Binance P2P, Bybit, OKX, KuCoin, BingX)

- A **maker** posts an ad: buy or sell, asset, fiat currency, price (fixed or floating vs. an index), min/max amount, accepted payment methods, terms, and a payment time limit.
- A **taker** picks an ad. The seller's coins are **moved into the exchange's escrow** (an internal balance lock).
- Buyer pays fiat **outside the platform** (bank transfer, e-wallet), presses "I've paid". Seller checks their bank and presses "release".
- If they disagree, either side opens an **appeal**; support staff review chat, screenshots and video, then release or refund. Binance asks parties to try chat first, then appeal. BingX added a 30-minute wait before an appeal can start (April 2026).
- Trust tools: KYC on everyone, verified "merchants" with deposits, completion rate, average release time, trade count, name-must-match rules for payments, limits for new accounts.

**Works because** the exchange holds the coins and knows who everyone is. **Doesn't fit us**: we never hold user coins (Constitution I).

### 2.2 Non-custodial with a platform arbitrator — Hodl Hodl, LocalCoinSwap

- **Hodl Hodl**: a fresh **2-of-3 multisig per trade** — keys held by buyer, seller, and Hodl Hodl. The seller funds it. A normal trade releases with two of the three keys without the platform; the platform key only matters in a dispute, where it signs with the winner. Moved from 2-of-2 to 2-of-3 in 2018 so the platform no longer sits in every release. Fee about 1.5% (0.75% each side), no KYC.
- **LocalCoinSwap**: on-chain scripts for BTC, smart contracts for ETH/ERC-20s; the platform is only the dispute arbitrator; escrow scripts published on GitHub. They had to **delist coins** in 2023 because building non-custodial escrow per chain was hard — a reminder that being a single-chain (DGB) wallet is an advantage here.

**Closest match to our stack.** Our multisig + PSBT + signing rooms do exactly this.

### 2.3 Non-custodial, no arbitrator key — Bisq

- Bisq 1: seller's coins **plus a security deposit from each trader** go into a **2-of-2 multisig**. Whoever cheats loses their deposit, which keeps both sides honest. Disputes go to mediators, then arbitrators paid through the Bisq DAO, with a time-locked fallback payout.
- Bisq 2 "MuSig" (Taproot, one on-chain tx per trade) is planned but **not released as of Nov 2026**. Bisq 1 had a **trade-protocol exploit on 2026-05-01**; their post-mortem notes some validation was trimmed in the MuSig design. Lesson: escrow protocol bugs are the main risk; every wallet must re-check every transaction it signs (our multisig code already does).
- Bisq Easy (Bisq 2) drops deposits for small trades and relies on seller reputation.

### 2.4 Lightning / Nostr — RoboSats, Mostro, Peach

- **RoboSats**: Lightning hold invoices as escrow, fidelity bonds, ~0.2% fees, Tor only. Small amounts.
- **Mostro**: Lightning + Nostr, no central server.
- **Peach** (mobile, 2-of-2): since **2026-09-01 escrow is paused while it answers a Swiss regulatory review**, so the seller alone holds the coins; also not targeting EU users after MiCA from 2026-07-01.

DigiByte has no Lightning network in practical use, so the hold-invoice model doesn't carry over. Nostr as a decentralised order book is an option for later.

### 2.5 The P2P shutdowns

LocalBitcoins (Feb 2023), Paxful (Apr 2023) and LocalMonero (2023) all closed. The stated reasons were money, staff and a co-founder lawsuit; commentators blamed regulation (Paxful was under NYDFS KYC/AML orders before closing). The pure-play P2P business is fragile. Peach's 2026 escrow pause shows the pressure hasn't gone away.

### 2.6 DGB-specific facts

- **No confirmed DGB P2P market on a major exchange.** Binance lists DGB for spot trading (DGB/BTC, DGB/USDT…) and its marketing page mentions P2P, but I found no announcement listing DGB on Binance P2P. Today people buy USDT P2P, then swap.
- **Card on-ramps that sell DGB exist**: Changelly sells DGB with card, bank transfer, Apple/Google Pay in 90+ currencies, routed through MoonPay, Simplex and others; the DigiByte Foundation once had a MoonPay widget. Transak and Guardarian: not confirmed.
- **DGB's 15-second blocks** are a real advantage: escrow funding is confirmed in minutes, not the ~30–60 minutes Bitcoin P2P users wait.

---

## 3. Fee and model comparison

| Platform | Escrow | Who can move coins alone | Dispute | Fee | KYC |
|---|---|---|---|---|---|
| Binance P2P | Platform-held balance | Platform | Support staff | 0% takers, maker fees vary | Yes |
| Hodl Hodl | 2-of-3 multisig per trade | No one | Platform key signs with winner | ~1.5% | No |
| LocalCoinSwap | Script / smart contract | No one | Platform arbitrator | Varies | Optional |
| Bisq 1 | 2-of-2 multisig + both-side deposits | No one | Mediator → DAO arbitrator | ~0.15–1% | No |
| RoboSats | Lightning hold invoice + bonds | Coordinator (briefly) | Coordinator | ~0.2% | No |
| Peach | 2-of-2 (paused since 2026-09-01) | Seller (now) | Peach | ~2% buyer | No |

Third-party fee figures are from comparison sites and may be out of date.

---

## 4. Options for this wallet

### Option A — "Buy / Sell" via on-ramp partners (fast, low risk)

A Buy/Sell screen that opens a partner (Changelly / MoonPay / similar) with **the user's own receive address** filled in, and a Sell flow where the user sends DGB to the partner. We never touch fiat or coins.

- ✅ Done in weeks; works in many countries on day one; no order book to fill.
- ✅ Keeps us a software provider. `COMPLIANCE.md` "no fiat on/off-ramp" wording needs updating to "links to third-party providers".
- ❌ Not P2P; partner does KYC; card fees ~3–5%; DGB coverage per country varies; sends the user's address to a third party (needs a disclosure in `SELF_CUSTODY.md`).

### Option B — Non-custodial P2P marketplace with 2-of-3 escrow (the real feature)

Hodl Hodl model on DigiByte, built on what we shipped:

```
Maker posts ad ──► Taker opens trade ──► 2-of-3 P2WSH escrow (buyer, seller, arbitrator)
                                              │ seller funds it (~1–2 min to confirm on DGB)
                                              ▼
                     Buyer pays fiat off-platform within the timer, taps "I've paid"
                                              ▼
                 Seller sees money in their account ──► buyer + seller sign release PSBT ──► buyer
                                              │
                 Disagreement ──► dispute ──► arbitrator reviews chat + evidence ──► signs with the winner
```

What to borrow from each player:

| From | Borrow |
|---|---|
| Binance | Ad fields (fixed or floating price vs. index, min/max, methods, time limit, terms); "I've paid / Release" two-button flow; completion rate and average release time on every ad; payment name must match trader; limits that grow with completed trades |
| Hodl Hodl | Fresh 2-of-3 per trade; arbitrator key unused in normal trades |
| Bisq | Optional security deposit from both sides for larger trades; every wallet independently checks every PSBT before signing |
| RoboSats | Pseudonymous identity per trader; small fees |

Fit with existing code:

- **Identity**: Digi-ID sign-in, a dedicated derivation path per wallet → a stable trader key with no email/password. `Guid UserId` in the models becomes a public-key hash.
- **Escrow**: reuse multisig address creation and PSBT signing (specs 016–029); the trade room is a signing room with two required signers.
- **Chat**: `TradeChatHub`, but **end-to-end encrypted** with a new chat key per trade (ECDH). See "Trade chat" below.
- **Price**: floating ads use the CoinGecko feed we already have.
- **Payment methods**: list per currency, from config. Start with the currencies the wallet already shows — e.g. PHP: GCash, Maya, InstaPay bank transfer; USD: Zelle, ACH; EUR: SEPA. **Block chargeback-able methods** (PayPal goods/services, credit cards) — that's the #1 scam on every P2P market.
- **Storage**: roadmap already plans EF Core + PostgreSQL for orders, trades, reputation.

Trade edge cases that need a spec answer:

| Case | Proposal |
|---|---|
| Buyer never pays | Timer expires → seller and arbitrator sign a refund. (A buyer-pre-signed, time-locked refund is possible but opens a race against a buyer who did pay — needs careful design.) |
| Buyer paid, seller won't release | Buyer opens dispute before the timer ends; arbitrator signs release with buyer |
| Arbitrator disappears | Buyer + seller can always settle without it; for a stuck dispute, a long CSV time-locked path back to the seller (document the trade-off) |
| Fake payment screenshot | UI copy on the Release button: "Only release after the money shows in your own account" (Binance's rule) |
| Third-party / triangulation payment | Payer name must match the trader's stated name; arbitrator refunds to sender |
| Fee | Free at launch, or a small fee output in the release transaction |

### Trade chat

_Added 2026-12-22. A proposed design, not yet tested in code._

Run chat on our own relay inside the P2P service. Payment details (bank account, GCash number) are the most sensitive data in the system, so the server should store only encrypted text.

**Keys.** The chat page is on `p2p.dgbwallet.app`, but wallet keys stay in the wallet (§6), so the P2P page needs a key of its own:

1. The P2P page generates a **new chat key for each trade**, in the browser. It can't move money and isn't derived from the recovery phrase.
2. **The wallet signs the chat public key** with the trader's identity, bound to the trade ID. The other side checks the signature, so the server can't quietly swap the key. This is new wallet work.
3. Messages are encrypted with a key shared between the two chat keys (ECDH).
4. Every message is **signed by its sender and chained** to the one before (sequence number and previous hash), so it can't be forged and gaps show up.

**Disputes.** Either trader can give the arbitrator that trade's decryption key, encrypted to the arbitrator. The arbitrator reads the whole stored thread, not selected screenshots, and no other trade.

**Retention.** Delete stored messages a set time after the trade closes (period to be decided, with legal input).

**Limits to accept:**

| Limit | Effect |
|---|---|
| Chat key lives in one browser | Clearing it or switching device loses older messages for that trader. Version one needs a way to make a new key and have the wallet sign it. |
| We serve the page's code | A tampered or hacked server could capture messages. Don't tell users we can never read them. |
| No forward secrecy within a trade | A stolen chat key exposes that one trade. |

**Not chosen for trade chat:**

- **Nostr private messages (NIP-17):** public relays don't give the delivery, history and per-trade dispute access a trade needs. Still a candidate for general person-to-person chat, or for Option C.
- **XMTP:** identities are Ethereum-style or passkeys, an awkward fit for DGB.
- **On-chain `OP_RETURN`:** about 80 bytes per message, a fee each time, and public and permanent even when encrypted.

**Existing code.** `TradeChatHub` has no authentication and is still mapped in `DigiByte.Api/Program.cs`. Unmap it until trading is built.

### Option C — Fully decentralised (Bisq / Nostr style)

No operator order book or arbitrator: ads on Nostr relays, 2-of-2 + deposits, community mediators. Strongest legal position, but slowest to build, hardest UX, and DGB liquidity is too thin to survive without a curated launch. Keep as a long-term direction.

---

## 5. Blockers to settle first

1. **Constitution.** Principle I forbids features that need the operator to "hold, escrow, or recover user keys"; Principle II says our servers must never be a required participant in signing. An arbitrator key we operate is not a user key and isn't needed in normal trades, but it **is** a required signer in disputes. Like spec 017's co-signer relay, this needs a **constitutional amendment** that defines an "escrow arbitrator" role (can't move coins alone, no key/seed custody, logs nothing sensitive, offline path where possible) before design starts. Alternative: let traders pick community arbitrators so the project holds no key. The same amendment should cover **stored encrypted trade chat** (§4): the current relay role only allows session data held in memory.
2. **Legal.** `COMPLIANCE.md` says we're outside FinCEN MSB rules and MiCA because we offer no exchange. Running an order book and arbitrator as an identifiable operator weakens that: MiCA has applied fully since 2026-07-01 and a non-custodial service run by a company can still be a CASP; US sources disagree on whether a P2P marketplace is an MSB. Peach paused escrow under Swiss review this year. **Get counsel before Option B ships**, and decide which countries to serve. _(Not legal advice.)_
3. **Liquidity.** P2P lives or dies on enough ads. For one coin it's harder: launch in one or two currencies (PHP and USD fit our users), recruit a few community "merchants" who keep standing buy and sell ads, and show "no ads yet — get notified" instead of an empty list.
4. **Arbitration operations.** Someone has to read disputes within hours, in the traders' language. Budget people, not just code.

---

## 6. Where it lives: separate app (like DigiPay) or inside the wallet?

**Recommendation: a separate app, `p2p.dgbwallet.app` + `api.p2p.dgbwallet.app`, built the way DigiPay is (`DigiByte.Pay.Web` / `DigiByte.Pay.Api`, Postgres, Digi-ID sign-in, own Railway services). The wallet keeps every key and does only the money steps.**

### Why separate

| Reason | Detail |
|---|---|
| Keeps the wallet's legal position | `dgbwallet.app` stays a static host for a self-custodial wallet ("no exchange"). The order book, disputes and any fees live on another service that can have its own operator, terms, country limits — or be shut down — without touching the wallet. Peach and Paxful show why that matters. |
| Keeps the wallet's audit clean | WalletScrutiny reviews `dgbwallet.app` as a static asset host. A marketplace backend with a database and staff would muddy that. |
| Constitution | Principle II: relays "MUST NOT be a dependency of any core wallet flow". A separate service makes that true by construction: if P2P is down, balance/send/receive don't notice. |
| Content-security policy | The wallet only talks to origins listed in `index.html`. One new origin (`api.p2p.dgbwallet.app`) is a small reviewed change; the marketplace code itself never ships in the wallet bundle. |
| Own pace | Marketplace UI changes weekly (ads, filters, payment methods, dispute tools); wallet releases are deliberate. Separate deploys keep them apart. |
| Proven pattern | DigiPay already has the template: Blazor web + minimal API + EF Core/Postgres + Digi-ID login against its own domain. The P2P scaffolding in `DigiByte.Api` (`P2PEndpoints`, `TradeChatHub`) moves into a new `DigiByte.P2P.Api`; `DigiByte.P2P.Shared` stays the shared contract. |

### The one big difference from DigiPay: signing

DigiPay only needs an **xpub** from the wallet (watch-only, can't spend). P2P escrow needs the trader to **sign**: fund the escrow, sign the release or refund. That must stay in the wallet (Constitution I/II). So the P2P app is the marketplace and the wallet is the signer:

| Step | Happens in |
|---|---|
| Browse ads, post ads, chat, ratings, disputes | `p2p.dgbwallet.app` |
| Sign in | Digi-ID from the wallet (same as DigiPay) — the signed key is the trader identity, no email/password |
| Give an escrow public key | Wallet, from a dedicated P2P derivation path, one key per trade |
| Vouch for the chat key | Wallet signs the P2P page's per-trade chat key (§4, "Trade chat") |
| Seller funds escrow | Wallet — an ordinary `digibyte:` payment to the escrow address (already supported) |
| Release / refund | Wallet — PSBT signing (spec 007) / signing room (spec 017); the wallet checks outputs and amounts itself |
| Arbitrator signature | P2P service (needs the amendment in §5) |

### Costs to accept

- **App switching.** The seller has to hop to the wallet to fund and release. Mitigate with deep links both ways (`p2p.dgbwallet.app → dgbwallet.app/sign?…&return=…`) and a P2P card in the wallet that lists open trades needing a signature (like multisig Pending).
- **New wallet work** (small, but real): P2P trade-key derivation and handover; recognising a P2P release PSBT and showing it in plain words ("Release 5,000 DGB to buyer @kitsune for trade #A12"); the deep-link return.
- **One more service to run**: web + API + Postgres on Railway, plus the arbitration staff.

### Not recommended

- **Marketplace inside the wallet**: blurs the "no exchange" position and puts a database-backed product into the audited wallet.
- **P2P app with its own keys** (a second wallet on `p2p.`): duplicates seed handling and in-browser crypto on another origin, a second recovery phrase for users, and a much bigger audit surface.

---

## 7. Recommendation

1. **Now — Option A.** Ship a Buy/Sell screen with on-ramp partners delivering straight to the user's address. It meets "buy and sell DGB for local currency" quickly, at near-zero custody or legal risk. Update `COMPLIANCE.md` and `SELF_CUSTODY.md` to disclose the partner.
2. **In parallel — prepare Option B.** Draft the constitution amendment (escrow arbitrator role) and get legal input. Then spec the P2P marketplace (`/speckit-specify`) as a separate app on `p2p.dgbwallet.app` (§6) with 2-of-3 escrow signed in the wallet, Digi-ID identity, encrypted chat, and one or two launch currencies. Most of the escrow engine is already shipped.
3. **Later — Option C** pieces (Nostr ads, community arbitrators) if legal pressure grows or the community wants it.

---

## Sources

- Binance: [P2P appeals process](https://www.binance.com/en/blog/c2c/421499824684901493), [How to appeal P2P orders](https://www.binance.com/en/support/faq/detail/ed6efa0d16054aaa82f701fd7f0c7288), [P2P user transaction policy](https://www.binance.com/en/support/faq/360041066751), [How to buy DigiByte](https://binance.com/en/how-to-buy/DigiByte), [DGB spot listing (2020)](https://crypto.news/binance-listing-digibyte-dgb/)
- BingX: [appeal rule change, 2026](https://bingxservice.zendesk.com/hc/en-001/articles/15792801692175)
- Bybit: [P2P appeal handling rules](https://bybit.nl/nl-NL/help-center/article/P2P-Appeal-Handling-Rules)
- Bisq: [Trade protocols](https://bisq.network/blog/trade-protocols/), [Security incident post-mortem](https://bisq.network/blog/security-incident-post-mortem/), [Where Bisq stands after the incident](https://bisq.network/blog/where-bisq-stands-after-security-incident/), [Bisq MuSig docs](https://bisq-network.github.io/bisq-musig), [bitcoin.com Bisq review](https://www.bitcoin.com/exchanges/reviews/bisq/)
- Hodl Hodl: [ForkLog — 2-of-3 multisig](https://forklog.com/en/p2p-exchange-hodl-hodl-enables-2-out-of-3-multisig-contracts/), [Unchained — multisig escrow](https://www.unchained.com/blog/bitcoin-multisig-escrow)
- LocalCoinSwap: [Non-custodial Bitcoin escrow](https://blog.localcoinswap.com/non-custodial-bitcoin-escrow), [FAQ](https://blog.localcoinswap.com/localcoinswap-non-custodial-p2p-marketplace-faq), [GitHub](https://www.github.com/LocalCoinSwap/LocalCoinSwap), [GNCrypto review 2026](https://www.gncrypto.news/news/localcoinswap-p2p-review/)
- Peach / RoboSats / Mostro: [bitcoin.com Peach review](https://www.bitcoin.com/exchanges/reviews/peach-bitcoin/), [Spark P2P comparison](https://www.spark.money/tools/bitcoin-p2p-exchange-comparison), [Spark escrow comparison](https://www.spark.money/tools/bitcoin-escrow-service-comparison), [Bitcoin Magazine — P2P exchanges](https://bitcoinmagazine.com/guides/best-p2p-decentralised-exchanges)
- Shutdowns: [The Block — Paxful shuts down](https://www.theblock.co/news/ecosystems/2023-04-04-bitcoin-paxful-shut-down-224844), [Kitco — Paxful](https://www.kitco.com/news/article/2023-04-05/p2p-crypto-marketplace-paxful-suspends-operations-blames-regulators-and), [Cointelegraph — P2P legal landscape](https://cointelegraph.com/news/peer-to-peer-crypto-exchanges-struggle-to-navigate-shifting-legal-landscape)
- Regulation: [Infinilex — non-custodial wallets and licensing](https://infinilex.io/insights/non-custodial-wallet-custody-licensing/), [Wikipedia — MiCA](https://en.wikipedia.org/wiki/Markets_in_Crypto-Assets), [AlphaPoint — P2P compliance](https://alphapoint.com/blog/p2p-cryptocurrency-exchange-compliance), [RegPulse — exchange compliance 2026](https://www.regpulse.io/blog/crypto-exchange-compliance)
- On-ramps: [Changelly — buy DGB](https://changelly.com/buy/dgb), [crypto.news — DigiByte Foundation MoonPay widget](https://crypto.news/buy-dgb-digibyte-foundation-website-36-fiat-currencies-applepay-credit-debit-card-sepa/)
