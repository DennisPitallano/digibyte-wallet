# Research: Preview Lock Periods Without Enough DGB

**Feature**: [spec.md](spec.md) | **Plan**: [plan.md](plan.md) | **Date**: 2026-12-15

No question was left open in Technical Context. The decisions below come from reading the code each requirement touches.

## R1. What lets the Amount step go on

- **Finding**: `DigiDollarMintViewModel.AmountCanContinue` allows Next only when the quote is covered, or a longer lock is (`CoveringTier()`). `PickCoveringTierIfShort` then picks the shortest covered lock. With no covered lock it leaves the tier alone.
- **Decision**: `AmountCanContinue` becomes "in range, not quoting, a quote exists, and (not a trial, or the trial is covered)". `PickCoveringTierIfShort` is unchanged, which already gives FR-006: no covered lock, no change.
- **Rationale**: one condition, already drafted in the working tree, and already guarded downstream: the Lock step's button is `Quote is null || !Quote.FundsCover || Quoting`, the Review step's slide is `!q.FundsCover`, and `MintAsync` picks coins against the real total. Nothing can be sent short (FR-005, SC-003).
- **Alternatives considered**: a separate "preview mode" flag on the view model. Rejected: the quote already says everything the screen needs.

## R2. Reaching Review by its address while short

- **Finding**: `OnParametersSetAsync` lets `?step=review` through whenever the amount is in range. Review's slide is disabled when `!q.FundsCover`, so nothing can be sent, but a short person could land on Review.
- **Decision**: keep it as it is (spec edge case: "nothing can be sent, as today"). No new redirect.
- **Alternatives considered**: send `step=review` back to Lock while short. Rejected as a change outside the spec's scope; it can be added later if wanted.

## R3. The button label "See lock periods"

- **Decision**: a view-model property `AmountIsPreviewOnly` = not a trial, a quote exists, it isn't covered, and `CoveringTier()` is null. The page shows `dd.mint.amount.seeLocks` ("See lock periods") when it's true, else `dd.mint.next`. It follows every quote because both come from the same quote (FR-001a).
- **Rationale**: testable without rendering, and one place says what "no lock covered" means.

## R4. Shortfall wording on the Lock step (FR-007)

- **Finding**: the Lock step shows the same notice as Amount. `dd.mint.err.longerLock` ends "You choose the lock on the next step", which is wrong on the Lock step. `dd.mint.err.insufficientDgb` ("You need {0} more for this.") reads fine on both steps.
- **Decision**: add `dd.mint.err.longerLockHere` (no "next step" sentence) and use it in `NoticeView` when `step == MintStep.Lock`. English and Spanish.
- **Shortfall figure (FR-004, FR-008)**: already there. The Lock step's notice carries `Quote.ShortfallSats`, which is total minus available, fee included, for the picked lock only. The tiles keep "More DGB". No new figure is needed.

## R5. The guide's texts and the Help answer (FR-010)

- **Finding**: three guide keys and one Help key say something this feature changes:
  - `dd.guide.q.short.body` says the Lock **and Review** steps show the figures. Review stays closed when short.
  - `dd.guide.mint.amount.caption` doesn't say you can go on without enough DGB, nor (after FR-011) that the amount can be changed.
  - `dd.guide.mint.lock.caption` doesn't mention "More DGB".
  - `help.digidollar.2.a` ("How do I mint DigiDollar?") lists the steps but not the preview.
- **Decision**: reword all four in `en.json` and `es.json` (the only locales). The spec's FR-010 now names the Help answer too.

## R6. Typing an amount in the mint demonstration (FR-011, FR-012)

- **Finding**: `DdGuideMintDemo` animates "$100" (`TypedAmount`) and shows the presets as inert `<span>`s. `DemoMintDisplay` takes only a worked example and a culture (an isolation test checks this) and already has `AtTier`. The guide's calculator already has an amount field and presets to copy.
- **Decision**:
  - Add `DemoMintDisplay.AtAmount(long cents)`, which keeps the tier, health and sample price. No new constructor parameter, so the isolation test still holds.
  - In the demo, the Amount step gets a real `<input>` and preset buttons. Focusing, typing or tapping pauses the player. Before the person touches it, the typing animation runs as today (US4 scenario 5). Afterwards the field shows their amount.
  - Out of range or empty: the range shows in red and the figures keep the last valid amount.
  - The vault door on the sealing screen takes the amount's look (`DdVaultText.Tier`), as the real Sealing screen does (spec 040 FR-006).
- **Blocking the move past Amount**: `DemoPlayer` gets an optional `CanLeave` check (a `Func<bool>`). While it is false on the current step, Next is disabled, the auto-advance timer stops at the end of the step, and jumping to a later step dot does nothing. Back, Replay and earlier steps still work.
- **Replay and lock picks keep the amount**: the amount lives on the component (`demo`), not in the player, so Replay (which only resets the player) keeps it. `AtTier` already keeps the amount.
- **Alternatives considered**: a new demo script with an input step. Rejected: the timing in spec 040 FR-007a stays the same, and the amount step already exists.

## R7. Carrying the demo amount into the real mint (FR-013)

- **Finding**: "Mint for real" goes to `/digidollar/mint?step=amount`. With a locked wallet, `AuthGuard` sends the person to `/unlock?returnUrl=…`, keeping the query (`UnlockGate.UnlockUrlFor` → `SafeReturnPath`). With no wallet it goes to welcome, which has no return path.
- **Decision**:
  - When the person changed the amount, "Mint for real" goes to `/digidollar/mint?step=amount&amount=<dollars>`, whole dollars, invariant culture.
  - The Mint page reads `amount` only when it starts a fresh mint (not a trial, not resuming sealing). It ignores the value unless it is from $100 to $100,000, then fills the field and quotes as for typing.
  - Only the amount is carried; the lock is not.
  - Through unlock it survives as is. Through welcome it doesn't, and the spec's FR-013 now says so (a new wallet has no DGB to mint with yet).
- **Safety**: the value is a number the page re-checks. It never skips a step, and a mint still needs the slide on Review (constitution I and II untouched).

## R8. Tests (constitution III)

Everything below goes in `tests/DigiByte.Wallet.Tests`, which already holds the mint view model's and the guide's tests.

- **`MintPricingTests`**: no lock covered can go on (already drafted); every tile is short; `AmountIsPreviewOnly` is true then and false when a longer lock is covered; a trial short can't go on; Review's slide stays off (`FundsCover` false).
- **`MintViewModelTests`**: the Lock-step notice uses the "here" wording.
- **`GuideMathTests` or a new `GuideDemoAmountTests`**: `AtAmount` keeps the tier and recomputes; `CanLeave` blocks Next, the timer and later jumps; Replay keeps the amount.
- **Mint page amount query**: a small parser (`DigiDollarMintRoutes.AmountFromQuery`) with tests for out-of-range, non-numeric and decimal values.
- **`GuideIsolationTests`**: unchanged and must still pass.
