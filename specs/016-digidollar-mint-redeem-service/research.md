# Research: DigiDollar mint and redeem, wallet service and screens

Decisions made before design. Each one names what was chosen, why, and what else was looked at. Sources are the spec, spec 015's format record (`docs/research/digidollar-mint-redeem-format.md`), the wallet code as of 2026-12-07, and DigiByte Core v9.26.7.

## R1. Fragmented coins: Core's input cap

- **Decision**: A mint may use at most **400** funding coins. When the coins needed to cover collateral plus fee exceed 400, or the builder refuses for size or a fee above half the inputs, the service returns `MergeNeeded(coinCount, totalSats)` and sends nothing (FR-010).
- **Rationale**: Core v9.26.7 defines `static const size_t MAX_TX_INPUTS = 400;` in `src/digidollar/txbuilder.cpp` ("to stay under MAX_STANDARD_TX_WEIGHT", 400,000 weight units). Its `SelectCoins` stops at 400 inputs. `BuildMintTransaction` then says "Too many small UTXOs - please consolidate your wallet first" when more than 400 candidate coins exist, and the `mintdigidollar` RPC merges them (target collateral + 0.2 DGB) and answers `consolidation_pending`. We match the limit, but per the clarification the merge itself is left to the existing Consolidate tool.
- **Alternatives**: A lower cap of our own (for example 100) would refuse mints Core accepts. A size estimate alone duplicates what the cap and the builder's fee check already give. Core's merge code (`wallet/digidollarmintconsolidation`) was not read; it isn't needed, because we don't merge.

## R2. Owner keys and the 20-key gap

- **Decision**: `OwnerKeyAllocator` takes the next index on the external DigiDollar chain (`m/86'/20'/0'/0/i`, `m/86'/1'/0'/0/i` on testnet26). It skips any index already handed out as a receive address, used on chain, or reported by `vaults/by-owner`. It refuses when 20 consecutive indexes past the last used one are unused. "Used" means a payment received at the address, or a mined vault owned by the key. The index is saved (`NextReceiveIndex` advanced) **before** signing, so a crash never reuses it.
- **Rationale**: Owner keys and receive addresses share one chain, so one counter keeps a restore simple: one gap scan finds both. The existing DD restore scan already uses a gap of 20 (`DigiDollarService.GapLimit`).
- **Alternatives**: A separate owner chain or counter (rejected in clarification 4: vaults could fall outside a normal restore). Saving after broadcast (rejected: a crash between broadcast and save would reuse a key).

## R3. Coin selection for mint and redeem fees

- **Decision**: Coins come from `IDdFeeSource.GetFeeUtxosAsync` (P2WPKH, with keys), filtered to `Confirmations ≥ 1` and to coins not reserved by a pending DGB send, DD send, mint attempt or redeem. They are sorted by value, largest first, and taken until collateral + the floor fee are covered. The builder computes the exact fee, and if it falls short the service takes one more coin and retries (at most the 400 cap). Mint change goes to `GetDgbChangeScriptAsync` (P2WPKH, never Taproot: Core refuses Taproot mint change), and `MarkDgbChangeUsedAsync` is called after broadcast.
- **Rationale**: This matches Core's largest-first selection (`txbuilder.cpp:418`). Requiring confirmed coins keeps a mint from depending on a parent that might miss the 100-block window.
- **Alternatives**: Branch-and-bound or smallest-first. Neither matches Core, and the fee is the 0.1 DGB floor anyway, so optimising the coin count gains nothing.

## R4. Where the redeem's collateral goes

- **Decision**: Add `IDdFeeSource.GetFreshInternalScriptsAsync(int count)`, which returns fresh, distinct internal-chain (change) P2WPKH scripts of the wallet: one for the collateral and one for fee change. `WalletService` implements it by advancing its change index, so these addresses never touch the receive-address limit (clarification 3).
- **Rationale**: Today's `GetDgbChangeScriptAsync` returns one change script until it's marked used. A redeem needs two distinct outputs before broadcast.
- **Alternatives**: Collateral and fee change to the same script (an address-reuse privacy cost, and `DUST_THRESHOLD` handling gets muddled). A receive address (rejected in clarification).

## R5. Quote freshness and build height

- **Decision**: The build height is the current tip from the node API (`NetworkHealth.NodeHeight`, read again at confirm). The service refuses when `buildHeight > quote.Height + 4` (`CollateralQuote.MaxAgeBlocks`), and the builder enforces the same rule. The ring on the Review screen counts 60 seconds (4 × 15 s) from the moment the quote arrived, and it **also** flips to "Get a fresh price" as soon as a background tip check (every 15 s on the Review step) shows the height past `UsableUntilHeight`. The block count is the truth; the clock is only the display.
- **Rationale**: Blocks don't arrive exactly every 15 seconds; a clock alone could let a stale quote through or expire a good one.
- **Alternatives**: Clock only (wrong under variable block times). Polling the tip every second (needless load on the home node).

## R6. Mint attempts: window, rebroadcast, release

- **Decision**: A mint attempt stores `LastMinableHeight = unlockHeight − tierLockBlocks` (the build height + 100). On each vault refresh, `MintAttemptWatcher`:
  - marks it mined when `vaults/by-owner` lists it with a mint height;
  - rebroadcasts once if the node no longer reports it as pending and the tip is still at or below `LastMinableHeight`;
  - marks it **expired (double-spent)** if any of its coins has been spent by another transaction;
  - marks it **expired (window passed)** once the tip is past `LastMinableHeight` and a successful read shows it not mined.

  Release happens only on a successful read (FR-020).
- **Rationale**: This follows the existing DD send's single rebroadcast (`PendingDdSend.Rebroadcasted`) and spec 015's index states. "Not mined" can only be trusted from a read that succeeded.
- **Alternatives**: Release on a timer (rejected by FR-020). Rebroadcasting until the window ends (repeated relays of a transaction the node already dropped add nothing).

## R7. Vault list: merge and restore

- **Decision**: `VaultTracker` keys vaults by `(mintTxid, collateralVout)`. Node answers win for state. Local attempts fill in pending vaults the node hasn't seen and expired vaults the node can't know about. The cache holds the last good list with `LastConfirmedAt`; a failed read sets `Stale` and its cause. Restore asks `vaults/by-owner` for external keys on coin type 20 (and 0 on mainnet; 1 on testnet26) in batches of 200. It goes from index 0 to the highest used index + 20, and extends while any batch finds a vault.
- **Rationale**: This matches spec 015's restore rule and the existing DD scan's coin types.
- **Alternatives**: Asking per vault (more calls). Reading the vault list only from local state (misses vaults after a restore or from another device).

## R8. Redeem: requirement checks and "requirement changed"

- **Decision**: `RedeemPlanner.PrepareAsync` reads `redeem-needs` and refuses when `canRedeem` is false. It checks `requiredBurnCents` with `EmergencyBurnCalculator.Required(principal, health)` and the node's `errRatioBps` (refusing on mismatch). It selects DD inputs largest first, preferring a set with zero change or change ≥ 100 ¢; when none exists it burns the remainder and reports the extra. At confirm, if the tip is more than 4 blocks past the prepared height, it reads `redeem-needs` again. A broadcast reject of `redemption-err-active` or `bad-collateral-release-partial-burn` releases the reservations and returns `RequirementChanged(newBurn)`.
- **Rationale**: Consensus checks the burn as at least the requirement at the mining block's health (format record section 8). Core's wallet can't make an emergency redeem on regtest, so the builder and the node's figures are the only path.
- **Alternatives**: Rebuilding automatically with the larger burn (rejected: the user must see and confirm a larger burn, FR-028).

## R9. The minting switch and the labs gesture

- **Decision**: `DigiDollarFeatureFlag` gains `MintEnabled` (`DigiDollar:MintEnabled`, default `false`). `DigiDollarMintSwitch.IsOn(wallet)` = `MintEnabled || state.LabsMintEnabled`. The labs sheet opens after **seven taps on the version badge in Settings within 3 seconds**, the convention people know from Android's developer options. The sheet has one toggle, "DigiDollar minting (beta)", with a warning that minting locks real DGB, and needs a slide to turn on. The flag is stored in that wallet's `DigiDollarState`. Vaults and Redeem show whenever the wallet has any vault or attempt, whatever the switch says.
- **Rationale**: This follows the existing `DigiDollar:*` switches in `appsettings.json` (public, non-secret). Seven taps is hard to hit by accident and needs no new UI surface.
- **Alternatives**: A long-press (easy to trigger by accident on mobile). A URL parameter (shareable, so it would leak to regular users).

## R10. The vault door: CSS, not images or WebGL

- **Decision**: `DdVaultDoor` is pure HTML and CSS: an SVG progress ring, a conic-gradient frame, a radial-gradient door, eight bolt circles placed by inline percentages, a three-spoke wheel, and the self-hosted DigiDollar logo in the hub. The states are classes, one per vault state in the data model (`is-confirming` for Pending, `is-locked` for Open, `is-ready` for Unlockable, `is-opening` for RedeemPending, `is-redeemed` for Redeemed, `is-expired` for Expired), plus `is-closing` for the sealing screen's animation, and the keyframes (`dd-close`, `dd-turn`, `dd-open`, `dd-wiggle`, `dd-spin`) live in the wallet's `app.css`. Everything is disabled under `prefers-reduced-motion`. The design canvas's `Vault.dc.html` is the visual reference.
- **Rationale**: No new asset or origin (strict CSP). It scales from 64 px cards to the 230 px hero, themes through CSS variables, and the prototype already proved the look.
- **Alternatives**: Lottie or a video (new dependency, heavier, hard to theme). WebGL (overkill, battery cost, accessibility).

## R11. Unlock reminders

- **Decision**: A reminder is a `(mintTxid, vout, enabled, shownAt)` record in `DigiDollarState`. When a vault turns unlockable on refresh and its reminder is enabled and not yet shown, the hub and the wallet's Home show a card ("Your $250 vault is ready to redeem"), which is marked shown once dismissed or acted on. There are no device notifications: the wallet has no push channel today.
- **Rationale**: FR-047 allows device notifications only where they already exist. In-app cards need no new permission.
- **Alternatives**: A calendar (.ics) download (extra step, and it leaks the unlock date into another app). Web Push (needs a server and a permission prompt, out of scope).

## R12. Tests and CI

- **Decision**: Every service class is tested with stubs (`DdTestDoubles` gains the three reads). The regtest class `MintRedeemRegtestTests` (`[Trait("Category", "DdRegtest")]`, gated by `DD_REGTEST=1`) runs against the `docker-compose.yml` regtest node plus a node API container. It mints in tiers 0–9, redeems at health 299% and 4% (mock oracle), and checks expiry by not mining for 101 blocks. The `digidollar-regtest` job's path filter gains the wallet mint folders. UI: browser preview checks per screen (themes, widths, languages, reduced motion) and a moderated test for SC-010.
- **Rationale**: Constitution III (test-first, negative paths) and spec 015's CI pattern.
- **Alternatives**: Component tests with bUnit (not in the repo today; adding it is a separate decision). Running the regtest class on every pull request (slow; the path filter keeps it to relevant changes).
