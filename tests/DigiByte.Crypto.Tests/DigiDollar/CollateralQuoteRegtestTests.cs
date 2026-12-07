using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Tests.Shared;
using Xunit.Abstractions;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>
/// Spec 015 T053 (FR-021, SC-006): <see cref="CollateralCalculator"/> agrees with a real node's <c>estimatecollateral</c> to the
/// satoshi for all 10 tiers in all 4 health bands. The open DigiDollar comes from the node wallet's own <c>mintdigidollar</c>,
/// so this suite doesn't depend on the builders. Opt-in with <c>DD_REGTEST=1</c>; runs in the <c>digidollar-regtest</c> job.
/// </summary>
[Trait("Category", "DdRegtest")]
[Collection(RegtestCollection.Name)]
public class CollateralQuoteRegtestTests(ITestOutputHelper output)
{
    private const string Wallet = "dd015-quotes";

    [Fact]
    public async Task Calculator_MatchesEstimateCollateral_ForEveryTierAndBand()
    {
        if (!RegtestNode.Enabled) return;
        using var node = new RegtestNode();
        var dd = new RegtestDd(node, Wallet);
        await dd.SetUpAsync();

        // One tier-9 vault of a known size from Core's own wallet, so the network has open DigiDollar.
        await node.MintDigiDollarAsync(Wallet, 100_000, 9);
        await dd.MineAsync(1);

        // Health scales with price (collateral value / DD outstanding), so steer the price into each band. Below about 80%
        // of the base price regtest's legacy freeze restricts minting (see RegtestDd.BasePrice), but Core still reports
        // its figures, so the arithmetic is checked on the raw estimate whether or not minting is restricted.
        var price = RegtestDd.BasePrice;
        foreach (var target in new[] { 200, 130, 115, 105 })
        {
            var health = await dd.HealthAsync();
            for (var step = 0; step < 6 && CollateralCalculator.FactorBps(health) != CollateralCalculator.FactorBps(target); step++)
            {
                price = Math.Max(1, price * target / Math.Max(1, health));
                await node.SetMockOraclePriceAsync(price);
                await dd.MineAsync(1);
                health = await dd.HealthAsync();
            }
            output.WriteLine($"target {target}% -> price {price}, health {health}%");
            Assert.Equal(CollateralCalculator.FactorBps(target), CollateralCalculator.FactorBps(health));

            for (var tier = 0; tier <= 9; tier++)
            {
                var e = await dd.EstimateAsync(10_000, tier);
                var t = DigiDollarConsensus.TierByIndex(tier)!;
                if (e.Restricted) output.WriteLine($"  tier {tier}: restricted ({e.Reason}); figures still checked");
                Assert.Equal(CollateralCalculator.FactorBps(e.Health), e.FactorBps);
                Assert.Equal(CollateralCalculator.EffectiveRatio(t, e.Health), e.EffectiveRatio);
                Assert.Equal(CollateralCalculator.RequiredSats(10_000, t, e.Health, e.PriceMicroUsd), e.MinimumSats);
                Assert.Equal(CollateralCalculator.WithWalletMargin(e.MinimumSats), e.WalletSats);
                if (!e.Restricted)
                    Assert.IsType<CollateralQuote>(CollateralCalculator.CheckQuote(e));
            }
        }

        await node.SetMockOraclePriceAsync(RegtestDd.BasePrice);
    }
}
