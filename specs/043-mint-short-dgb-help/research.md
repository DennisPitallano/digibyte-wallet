# Research: Help for Minting Without Enough DGB

Code read on `feat/mint-lock-preview` (spec 042) on 2026-12-16.

## R1. The share on each tile

**Today**: `DdTierPicker` marks a tile short with `EstimateShort(tier)` (estimate + fee > DGB available) or, on the picked tile, `Quote.FundsCover == false`, and writes "More DGB" (`dd.mint.amount.needsMoreShort`) in `.dd-term-fit.is-short`.

**Decision**: a static `DigiDollarMintViewModel.CoverShare(long availableSats, long needSats)` returns a small value: `Zero` (nothing available), `UnderOne` (below 1%), or `Percent(n)` with n = ⌊available × 100 / need⌋ clamped to 1–99. The instance `CoverShare(LockTier)` uses the picked tile's quote (`CollateralSats + FeeSats`) when it is that tier's quote, else `EstimateCollateralSats(tier) + base fee`; it returns null when the tile is covered (same test as today, so FR-002 holds), when DGB available or the estimate is unknown, or for the trial. It joins `IDdMintDisplay`; `DemoMintDisplay` returns null (no balance), so the demo keeps today's look.

**Rationale**: one rule, testable without rendering; the picker only formats. Clamping to 99 covers a picked tile whose quote says not covered even though available ≥ need (the quote counts its own margin).

**Alternatives**: computing in the razor (untestable, no bUnit); a progress bar (rejected in clarify).

## R2. Receive taking an amount

**Today**: `Receive.razor` (`/receive`) has no query parameters. Its request panel (`showRequest`, `requestAmountText`, `requestAmount`, `RequestDecimals = 8`, `RequestMax = 21,000,000,000`) builds the payment link and QR code from a typed amount; nothing is saved.

**Decision**: a new `ReceiveRoutes.FromQuery(amount, mint, tier, trial)` parses `?amount=` as invariant DGB (digits, optional point, ≤ 8 decimals, > 0, ≤ `RequestMax`, ≤ 24 characters) and the mint context (R3). On a valid amount Receive opens the panel and sets the amount exactly as `PickRequestAmount` does, showing it in the wallet's culture. Invalid values are ignored (FR-005). The "from mint" line and "Back to mint" show only when the mint details are valid too; an amount alone just fills in the panel, so a shared link can't make Receive claim a mint needs DGB (FR-007, analysis U1). A locked wallet goes through `UnlockGate`, which carries the base-relative address with its query and back, so the amount and mint details survive unlocking; watch-only wallets get the same Receive page. The query stays in the address: a reload is the same "opened from Mint" visit, and opening Receive any other way has no query (FR-007).

The Mint notice's `GetMoreDgb` link becomes `DigiDollarMintRoutes.ReceiveFor(...)` with `ReceiveShortfallSats` = ⌈`Quote.ShortfallSats` × 1.02⌉ rounded up to whole DGB, only when the quote is short with `ShortfallSats > 0`; otherwise `/receive` as today (FR-006). Above the Receive request maximum (21,000,000,000 DGB) `ReceiveFor` gives plain `/receive`. It is always the quote's lock, i.e. the picked one (clarify). The trial uses the same link.

**Alternatives**: the web payment link's `#` fragment (spec 030) — that is the sender's page, not Receive; a stored hand-off (rejected: FR-007 says nothing saved).

## R3. Back to mint

**Today**: `DigiDollarMintViewModel` is scoped, so amount and lock survive leaving and coming back in one app session, but a reload, a wallet lock or opening the app from a share loses them. `?amount=` is only read into the Amount step (spec 042 `GuideAmountToFill`).

**Decision**: the Receive link carries the mint context: `mint=<dollars>&tier=<1–9>` for a real mint, `trial=1` for the trial. Receive shows "Back to mint" only when the context parses, and builds its target itself: `DigiDollarMintRoutes.LockStep(cents, tier)` = `/digidollar/mint?step=lock&amount=<dollars>&tier=<n>`, or `/digidollar/mint?trial=1&step=amount` for the trial. Mint reads `amount` + `tier` on `step=lock` (new `LockStepFromQuery`, same checks as `AmountFromQuery`, tier 1–9), sets both, quotes afresh (also when a quote is held, so new DGB counts), and drops them from the address as it does for the guide amount. Nothing in the address is used as a URL.

**Alternatives**: browser Back only (rejected in clarify); carrying a return URL (open-redirect risk).

## R4. The 10-year line

**Decision**: `LongestLockNeedSats` = `EstimateCollateralSats(LongestLock) + base fee` (what the 10-year tile shows plus the fee, FR-012) and `ShowsLongestLock` = `!Trial && NoTileCovered && Tier != 9 && LongestLockNeedSats is not null`. `NoTileCovered` is true when every lock tier is short by the tiles' own test (`EstimateShort`, or for the picked tier its quote's `FundsCover == false`), so the line never shows beside a tile reading "Covered" (FR-012). The notice adds a line under the shortfall (and under the dollar line) on both steps: "You'd need {0} at 10 years, {1} more than you have." with `CompactDgb` figures and the exact ones in a visually-hidden span. Hidden whenever 10 years is picked, on either step (US4 scenario 3; FR-011 reworded to match). No button (clarify).

**Note**: not `AmountIsPreviewOnly` (spec 042), which uses `CoveringTier` with its 2% margin: within 2% of the edge a tile can read "Covered" while `CoveringTier` finds none, and the line would contradict the tile (analysis F1). The Amount step's button label keeps 042's rule.

## R5. Pinning the Lock step's Next button

**Today**: `StickyAction` (`Components/Multisig`, spec 026 FR-028) pins a main button above the floating menu at every width, with a `DisabledReason` line. The floating bottom menu becomes a side rail at 1024 px (`app.css`), and `main-with-nav` padding already leaves room for the menu and system bar.

**Decision**: the Lock step's Next uses `StickyAction` with `Class="sticky-action-phone"`; a 1024 px media query sets that class back to `position: static` and drops its background, so wide screens keep today's layout (FR-008). `DisabledReason` = "Needs more DGB for this lock" while `Quote.FundsCover == false` and not quoting (FR-009). Amount and Review are unchanged (clarify). `StickyAction` gains a `Class` parameter only.

**Real-phone check** (FR-010): iOS Safari and Android Chrome, browser and installed app — see quickstart.

## R6. Strings

New keys (en + es, CRLF): `dd.mint.lock.haveShare` ("You have {0}%"), `dd.mint.lock.haveUnderOne` ("You have under 1%"), `dd.mint.lock.haveShareAria` ("you have {0}% of the DGB it needs"), `dd.mint.err.longestLock`, `dd.mint.lock.nextReason`, `receive.fromMint` ("This is what your DigiDollar mint still needs, with a little extra in case the price moves."), `receive.backToMint` ("Back to mint"). Changed: `dd.guide.q.short.body` (FR-016). Spanish keeps the guide's existing terms.

## R7. Tests (Constitution III)

`MintShortHelpTests`: `CoverShare` bounds (0, under 1%, 99 cap, rounding down), covered tiles return null, picked tile uses its quote; `ReceiveShortfallSats` (+2%, whole DGB up, null without a short quote, trial included); `LongestLockNeedSats` equals the 10-year estimate plus fee; `ShowsLongestLock` false when any tile reads "Covered" (also within 2% of the edge, where `AmountIsPreviewOnly` is still true) or 10 years is picked; `ReceiveFor` / `LockStep` / `LockStepFromQuery` round-trip and reject bad tiers and amounts; `ReceiveFor` above the request maximum gives `/receive`. `ReceiveAmountQueryTests`: valid, zero, negative, 9 decimals, above maximum, text, too long; an amount without valid mint details gives no mint context. The razor changes are covered by the quickstart.
