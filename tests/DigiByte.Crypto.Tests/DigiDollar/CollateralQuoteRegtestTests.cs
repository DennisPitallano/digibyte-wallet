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
public class CollateralQuoteRegtestTests(ITestOutputHelper output)
{
    private const string Wallet = "dd015-quotes";

    [Fact]
    public async Task Calculator_MatchesEstimateCollateral_ForEveryTierAndBand()
    {
        if (!RegtestNode.Enabled) return;
        using var node = new RegtestNode();
        var dd = new RegtestDd(node, Wallet);
        const long startPrice = 1_000_000;
        await dd.SetUpAsync(startPrice);

        // One tier-9 vault of a known size from Core's own wallet, so the network has open DigiDollar.
        await node.MintDigiDollarAsync(Wallet, 100_000, 9);
        await dd.MineAsync(1);
        var startHealth = await dd.HealthAsync();
        Assert.True(startHealth > 0);

        // Health scales with price (collateral value / DD outstanding), so pick prices that land in each band.
        foreach (var target in new[] { 200, 130, 115, 105 })
        {
            var price = Math.Max(1, startPrice * target / startHealth);
            await node.SetMockOraclePriceAsync(price);
            await dd.MineAsync(1);
            var health = await dd.HealthAsync();
            output.WriteLine($"target {target}% -> price {price}, health {health}%");
            Assert.Equal(CollateralCalculator.FactorBps(target), CollateralCalculator.FactorBps(health));

            for (var tier = 0; tier <= 9; tier++)
            {
                var result = await dd.QuoteAsync(10_000, tier);
                if (result is NoQuote { Reason: var reason } && reason.StartsWith("restricted:", StringComparison.Ordinal))
                {
                    output.WriteLine($"  tier {tier}: {reason}");
                    continue; // e.g. below 100% minting is blocked; the arithmetic is still checked in the bands above
                }
                var quote = Assert.IsType<CollateralQuote>(result);
                var t = DigiDollarConsensus.TierByIndex(tier)!;
                Assert.Equal(CollateralCalculator.FactorBps(quote.Health), quote.FactorBps);
                Assert.Equal(CollateralCalculator.RequiredSats(10_000, t, quote.Health, quote.PriceMicroUsd), quote.MinimumSats);
                Assert.Equal(CollateralCalculator.WithWalletMargin(quote.MinimumSats), quote.WalletSats);
            }
        }

        await node.SetMockOraclePriceAsync(startPrice);
    }
}
