# Contract: `DigiDollarGuideMath` (spec 040)

`DigiByte.Web.Services.DigiDollarGuideMath` is a pure static class. It does no I/O, reads no clock and takes no service dependencies. It composes the consensus code in `DigiByte.Crypto.DigiDollar` and copies none of its arithmetic.

## Constants

```text
long   SamplePriceMicroUsd      // set at release (research R8); > 0
int    SampleTipHeight          // a plausible mainnet height, used for unlock-height examples
int    DefaultHealth = 150
long   DefaultAmountCents = 10_000
int    DefaultTier = 4
double SecondsPerBlock = 15
```

## API

```text
MintWorkedExample   Mint(long amountCents, int tier, int health, long priceMicroUsd)
RedeemWorkedExample Redeem(long principalCents, int health)
IReadOnlyList<(int FromHealth, int ToHealth, int FactorBps)>  HealthFactorBands()   // 150+, 120–149, 110–119, <110
IReadOnlyList<(int FromHealth, int ToHealth, int RatioBps)>   EmergencyBands()      // 100+, 95–99, 90–94, 85–89, <85
IReadOnlyList<LockTier>  StandardTiers()       // tiers 1–9, in order
LockTier                 TrialTier()           // tier 0
MintQuote                ToSampleQuote(MintWorkedExample ex)   // for DemoMintDisplay
PreparedRedeem           ToSampleRedeem(RedeemWorkedExample ex, MintWorkedExample mint)
```

The output records are listed field by field in [../data-model.md](../data-model.md). Each `Mint` result is either `Valid` with every line, or `Invalid` with a reason key: `amount_range`, `tier`, `health`, `price`.

## Invariants (each one is a test in `GuideMathTests`)

1. For every tier 0–9, every health band edge (80, 99, 100, 109, 110, 119, 120, 149, 150, 200) and three prices:
   - `Mint(...).MinimumSats == CollateralCalculator.RequiredSats(...)`;
   - `.WalletSats == CollateralCalculator.WithWalletMargin(MinimumSats)`;
   - `.EffectiveRatioPercent == CollateralCalculator.EffectiveRatio(...)`.
2. `TotalSats == WalletSats + DigiDollarConsensus.MinDdTxFee`.
3. `UnlockHeight == DigiDollarConsensus.UnlockHeight(SampleTipHeight, tier)`.
4. `Redeem(p, h).RequiredBurnCents == EmergencyBurnCalculator.Required(p, h)` for every health 0–200; it is never above `Cap(p)`.
5. `Redeem(10_000, 80).RequiredBurnCents == 12_500`, `Redeem(10_000, 97) == 10_527`, `Redeem(10_000, 100) == 10_000`.
6. `Mint` with an amount outside 10,000–10,000,000, a tier outside 0–9, or health outside 0–30,000 returns `Invalid` and no figures.
7. `HealthFactorBands()` and `EmergencyBands()` agree with `FactorBps`/`RatioBps` at every listed edge.
8. `StandardTiers()` equals `DigiDollarConsensus.AllTiers` without tier 0, with ratios 500, 400, 350, 300, 275, 250, 225, 212, 200.
9. The worked example at the defaults and `SamplePriceMicroUsd` equals `CollateralCalculator` output, so updating the sample price cannot break agreement (FR-016a, FR-018).
10. `ToSampleQuote` gives `FundsCover = true`, `AvailableSats = 0`, `ShortfallSats = 0`. `ToSampleRedeem` gives empty input lists. Neither refers to a real vault or address.
