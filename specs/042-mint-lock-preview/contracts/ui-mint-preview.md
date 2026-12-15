# UI contract: Mint screen, preview without enough DGB

## Amount step (`/digidollar/mint?step=amount`)

- **Button**: "See lock periods" (`dd.mint.amount.seeLocks`) when `AmountIsPreviewOnly`, else "Next" (`dd.mint.next`). It is enabled by `AmountCanContinue`. The label changes in place, with no layout jump.
- **Notice**: unchanged. "You need X more for this." with Receive DGB; "lock longer" with "Use N days"; "held DGB" with wait.
- **Accepts `amount=`**: a value from 100 to 100,000 fills the field and quotes, only for a fresh, non-trial mint. Any other value is ignored.

## Lock step (`/digidollar/mint?step=lock`)

- **Tiles**: as today. Each shows its length, ≈DGB, ratio, and "Covered" or "More DGB". The picked tile's figure is exact.
- **Header**: "Lock period" with "Minting $X" (`dd.mint.lock.minting`) beside it, live, since the amount can change on this step (FR-018).
- **Figures row**: DGB, ratio and unlock date for the picked lock. DGB in whole coins from a million up (`FigureDgb`), breaking only before "DGB" (FR-017).
- **Notice for the picked lock**:
  - Short, but a longer lock is covered: `dd.mint.err.longerLockHere` with a "Use N days" button.
  - Short with no lock covered: `dd.mint.err.insufficientDgb` with Receive DGB.
  - In both: a "Change amount" button (`dd.mint.review.changeAmount`, the Review step's text) back to the Amount step with the amount kept, while `Vm.OffersChangeAmount` (FR-014). Not for the trial.
  - In both: what the missing DGB is worth (`dd.mint.err.shortUsd`, from `Vm.ShortfallUsdCents`) (FR-015), and "Mint $X instead" (`dd.mint.lock.mintInstead`) while `Vm.MintInsteadCents` is set: it sets that amount and re-quotes on the Lock step (FR-016).
- **Button to Review**: disabled while `!Quote.FundsCover` (unchanged).

## New and changed strings (en and es)

| Key | English |
|---|---|
| `dd.mint.amount.seeLocks` (new) | See lock periods |
| `dd.mint.err.longerLockHere` (new) | You need {0} more to lock for {1}. Locking for {2} or longer needs less DGB, and yours covers it. |
| `dd.guide.q.short.body` (changed) | Tap See lock periods on the Amount step to compare every lock period: each shows the DGB it locks and whether yours covers it, and the one you pick shows how much more you need (the collateral plus the 0.1 DGB fee). You can mint once a lock period is covered. Lower the amount, pick a longer lock (it needs less DGB), or add DGB. |
| `dd.guide.mint.amount.caption` (changed) | Type how many dollars of DigiDollar to mint, from $100 to $100,000, or tap a preset; try your own amount here. You'll need DGB for the vault (the collateral) plus a 0.1 DGB fee. Without enough DGB you can still go on and compare the lock periods. |
| `dd.guide.mint.lock.caption` (changed) | Pick how long the DGB stays locked. Longer locks need less DGB: 500% of the amount for 30 days, down to 200% for 10 years. Try a tile: the figures follow. In your wallet, a lock period your DGB doesn't cover is marked More DGB, and picking it shows how much more you need. The 1-hour trial (1000%) is a separate first try. |
| `help.digidollar.2.a` (changed) | adds to step 3: "Without enough DGB, tap See lock periods to see what each one needs." |

The Spanish strings say the same. Wording may be polished during implementation, but each must keep the facts above.
