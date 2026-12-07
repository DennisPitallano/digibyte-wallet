using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Networks;
using NBitcoin;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>Spec 015 T022: Core's fee estimate (research R6).</summary>
public class DigiDollarFeeEstimatorTests
{
    private const string RealMintHex =
        "70070001000101d522d076ac2683d75bfb3aed766293950f4a2c2a4aaeda0ccfc007202b63de6e0000000000ffffffff04d4a931fd4928000022512009efac6fac6b48fe75e969d2bdb99c7e2a5d39c3714b4a25c29ef2fb3acb94ab0000000000000000225120d1242ac5231ddc645ed750bb5f086661a59c54f3362b03254106469e62adb06f0000000000000000326a02444401010350c30004e06f94010104207a1ec77082468ddd221e6ba5e5bcd4591d33cbfb98552039b0f48eb1fc38bc68ec2658043c080000160014b8adadceed895da7ac32e073293aa5577a77d4d20247304402207ece91ee831791f74ec5f5decb1a2a5a283a465d3809f61300d2c7b043ef106402200c4b71367ae497c0857bef5e8c0ab54c1819cfbc4cb1bbc980060629773f40370121033a0b8654273468abe2b88316074cc130048670d0924d2ab867d0c05bf7c6c0bb00000000";

    [Fact]
    public void RealMintSkeleton_HandComputed()
    {
        // Unsigned size 227 bytes (4 + 1 + 41 + 1 + 43 + 43 + 59 + 31 + 4) with one input:
        // vsize0 = (227×3 + 227 + 110) / 4 = 254; vsize = 254 + 88 = 342; fee = 342 × 35,000,000 / 1000 = 11,970,000.
        var tx = Transaction.Parse(RealMintHex, DigiByteNetworkSet.Instance.Mainnet);
        Assert.Equal(342, DigiDollarFeeEstimator.EstimateVSize(tx));
        Assert.Equal(11_970_000, DigiDollarFeeEstimator.CalculatedFee(tx));
        Assert.Equal(11_970_000, DigiDollarFeeEstimator.Fee(tx));
        // At the Qt wallet's mint rate it's 342 × 500,000 / 1000 = 171,000, so the mint pays the 0.1 DGB floor, as it did on chain.
        Assert.Equal(171_000, DigiDollarFeeEstimator.CalculatedFee(tx, DigiDollarConsensus.QtMintFeeRate));
        Assert.Equal(10_000_000, DigiDollarFeeEstimator.MintFee(tx));
    }

    [Fact]
    public void MintFee_PassesTheFloorOnlyAbove20000VBytes()
    {
        // 30 inputs and 30 outputs: about 1,900 vB, still the floor at 500,000 sat/kB.
        var tx = DigiByteNetworkSet.Instance.Regtest.CreateTransaction();
        for (uint i = 0; i < 30; i++) tx.Inputs.Add(new OutPoint(uint256.One, i));
        for (var i = 0; i < 30; i++) tx.Outputs.Add(new TxOut(Money.Coins(1), new Key().PubKey.WitHash.ScriptPubKey));
        Assert.Equal(10_000_000, DigiDollarFeeEstimator.MintFee(tx));
        Assert.True(DigiDollarFeeEstimator.Fee(tx) > 10_000_000);

        // Past 20,000 vB the rate takes over.
        for (uint i = 30; i < 400; i++) tx.Inputs.Add(new OutPoint(uint256.One, i));
        var vsize = DigiDollarFeeEstimator.EstimateVSize(tx);
        Assert.True(vsize > 20_000);
        Assert.Equal(vsize * 500_000 / 1000, DigiDollarFeeEstimator.MintFee(tx));
    }

    [Fact]
    public void SmallTransaction_GetsTheFloor()
    {
        // 1 input, 1 P2WPKH output: base 82; vsize0 = (82×4 + 110)/4 = 109; vsize = 109 + 38 = 147; fee 5,145,000 → floor.
        var tx = DigiByteNetworkSet.Instance.Regtest.CreateTransaction();
        tx.Inputs.Add(new OutPoint(uint256.One, 0));
        tx.Outputs.Add(new TxOut(Money.Coins(1), new Key().PubKey.WitHash.ScriptPubKey));
        Assert.Equal(82, tx.GetSerializedSize());
        Assert.Equal(147, DigiDollarFeeEstimator.EstimateVSize(tx));
        Assert.Equal(5_145_000, DigiDollarFeeEstimator.CalculatedFee(tx));
        Assert.Equal(10_000_000, DigiDollarFeeEstimator.Fee(tx));
    }

    [Fact]
    public void SignedAndUnsignedCopies_GiveTheSameEstimate()
    {
        var tx = Transaction.Parse(RealMintHex, DigiByteNetworkSet.Instance.Mainnet);
        var stripped = tx.Clone();
        foreach (var i in stripped.Inputs) i.WitScript = WitScript.Empty;
        Assert.Equal(DigiDollarFeeEstimator.EstimateVSize(stripped), DigiDollarFeeEstimator.EstimateVSize(tx));
    }

    [Fact]
    public void GoldenVectors_WithTheDefaultRate_MatchTheirFee()
    {
        foreach (var v in GoldenVectors.All.Where(v => v.FeeRateIsDefault == true))
        {
            var tx = Transaction.Parse(v.Hex, DigiByteNetworkSet.Instance.GetNetwork(v.Network == "mainnet" ? ChainName.Mainnet : v.Network == "testnet" ? ChainName.Testnet : ChainName.Regtest));
            // Core prices a redeem before it adds the fee change output, so measure it without that output.
            var outputsBeforeFeeChange = v.Kind == "redeem-full" ? 1 : 3;
            if (v.IsRedeem && tx.Outputs.Count > outputsBeforeFeeChange) tx.Outputs.RemoveAt(tx.Outputs.Count - 1);
            var estimate = v.IsMint ? DigiDollarFeeEstimator.MintFee(tx) : DigiDollarFeeEstimator.Fee(tx);
            Assert.True(v.FeeSats == estimate, $"{v.Id}: fee {v.FeeSats}, estimate {estimate}");
        }
    }
}

/// <summary>Spec 015 T023: the emergency burn (research R5, SC-006).</summary>
public class EmergencyBurnCalculatorTests
{
    [Theory]
    [InlineData(100, 10_000)]
    [InlineData(250, 10_000)]
    [InlineData(99, 9_500)]
    [InlineData(95, 9_500)]
    [InlineData(94, 9_000)]
    [InlineData(90, 9_000)]
    [InlineData(89, 8_500)]
    [InlineData(85, 8_500)]
    [InlineData(84, 8_000)]
    [InlineData(1, 8_000)]
    [InlineData(0, 8_000)]
    public void RatioBps_Bands(int health, int bps) => Assert.Equal(bps, EmergencyBurnCalculator.RatioBps(health));

    [Fact]
    public void Required_ForEveryHealthBelow100_IsTheCeilingDivision_AndNeverAbove125Percent()
    {
        foreach (var p in new long[] { 100, 10_000, 50_000, 10_000_000 })
        {
            for (var h = 1; h <= 99; h++)
            {
                var bps = EmergencyBurnCalculator.RatioBps(h);
                var expected = (p * 10_000 + bps - 1) / bps;
                var got = EmergencyBurnCalculator.Required(p, h);
                Assert.Equal(expected, got);
                Assert.True(got * 4 <= p * 5, $"p={p} h={h}: {got} is above 125%");
                Assert.True(got >= p);
            }
            Assert.Equal(p, EmergencyBurnCalculator.Required(p, 100));
            Assert.Equal(p, EmergencyBurnCalculator.Required(p, 180));
        }
    }

    [Fact]
    public void KnownValues()
    {
        Assert.Equal(58_824, EmergencyBurnCalculator.Required(50_000, 87));   // ceil(50000 / 0.85)
        Assert.Equal(12_500, EmergencyBurnCalculator.Required(10_000, 50));
        Assert.Equal(10_527, EmergencyBurnCalculator.Required(10_000, 97));   // ceil(10000 / 0.95) = 10526.3 → 10527
        Assert.Equal(12_500, EmergencyBurnCalculator.Cap(10_000));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void NonPositivePrincipal_IsZero(long p) => Assert.Equal(0, EmergencyBurnCalculator.Required(p, 50));
}

/// <summary>Spec 015 T049: Core's collateral arithmetic and the quote check (research R3).</summary>
public class CollateralCalculatorTests
{
    [Theory]
    [InlineData(0, 20_000)]
    [InlineData(109, 20_000)]
    [InlineData(110, 15_000)]
    [InlineData(119, 15_000)]
    [InlineData(120, 12_500)]
    [InlineData(149, 12_500)]
    [InlineData(150, 10_000)]
    [InlineData(30_000, 10_000)]
    public void FactorBps_Edges(int health, int bps) => Assert.Equal(bps, CollateralCalculator.FactorBps(health));

    [Fact]
    public void EffectiveRatio_IsTheCeiling_ForAllTiersAndBands()
    {
        foreach (var tier in DigiDollarConsensus.AllTiers)
        {
            foreach (var health in new[] { 100, 115, 130, 200 })
            {
                var bps = CollateralCalculator.FactorBps(health);
                var expected = (tier.RatioPercent * bps + 9_999) / 10_000;
                Assert.Equal(expected, CollateralCalculator.EffectiveRatio(tier, health));
            }
        }
        // 212% × 1.25 = 265; 275% × 1.25 = 343.75 → 344; 225 × 1.5 = 337.5 → 338.
        Assert.Equal(265, CollateralCalculator.EffectiveRatio(DigiDollarConsensus.TierByIndex(8)!, 130));
        Assert.Equal(344, CollateralCalculator.EffectiveRatio(DigiDollarConsensus.TierByIndex(5)!, 130));
        Assert.Equal(338, CollateralCalculator.EffectiveRatio(DigiDollarConsensus.TierByIndex(7)!, 115));
        Assert.Equal(0, CollateralCalculator.EffectiveRatio(DigiDollarConsensus.TierByIndex(7)!, -1));
    }

    [Fact]
    public void RequiredSats_HandWorked()
    {
        var tier4 = DigiDollarConsensus.TierByIndex(4)!;
        // Here tier 4 at health 200 (ratio 300): 10000 × 1e8 × 300 × 100 / 6310 = 4,754,358,161,648.18 → 4,754,358,161,649.
        Assert.Equal(4_754_358_161_649, CollateralCalculator.RequiredSats(10_000, tier4, 200, 6_310));
        // Even division has no rounding: 10000 × 1e8 × 300 × 100 / 10000 = 3e12.
        Assert.Equal(3_000_000_000_000, CollateralCalculator.RequiredSats(10_000, tier4, 200, 10_000));
        // The real mainnet mint: $500 tier 4 with 44,298,245,614,036 sats; at ratio 300 that implies a price just above 3,386.
        Assert.True(CollateralCalculator.RequiredSats(50_000, tier4, 200, 3_387) <= 44_298_245_614_036);
    }

    [Fact]
    public void RequiredSats_FailsClosed()
    {
        var tier0 = DigiDollarConsensus.TierByIndex(0)!;
        Assert.Equal(0, CollateralCalculator.RequiredSats(0, tier0, 200, 6_310));
        Assert.Equal(0, CollateralCalculator.RequiredSats(10_000, tier0, 200, 0));
        Assert.Equal(0, CollateralCalculator.RequiredSats(10_000_000, tier0, 50, 1)); // above MAX_MONEY
    }

    [Fact]
    public void WithWalletMargin_Floors()
    {
        Assert.Equal(101, CollateralCalculator.WithWalletMargin(100));
        Assert.Equal(99, CollateralCalculator.WithWalletMargin(99));     // 99 × 101 / 100 = 99.99 → 99
        Assert.Equal(4_801_901_743_265, CollateralCalculator.WithWalletMargin(4_754_358_161_649));
        Assert.Equal(0, CollateralCalculator.WithWalletMargin(0));
    }

    internal static CollateralEstimate GoodEstimate(long cents = 10_000, int tier = 0, int health = 200, long price = 6_310, int height = 1_000)
    {
        var t = DigiDollarConsensus.TierByIndex(tier)!;
        var required = CollateralCalculator.RequiredSats(cents, t, health, price);
        return new CollateralEstimate(cents, tier, price, health, CollateralCalculator.FactorBps(health),
            CollateralCalculator.EffectiveRatio(t, health), required, CollateralCalculator.WithWalletMargin(required), false, null, height);
    }

    [Fact]
    public void CheckQuote_AcceptsAConsistentEstimate()
    {
        var q = Assert.IsType<CollateralQuote>(CollateralCalculator.CheckQuote(GoodEstimate()));
        Assert.Equal(1_004, q.UsableUntilHeight);
    }

    [Fact]
    public void CheckQuote_RefusesEveryInconsistency()
    {
        var good = GoodEstimate();
        string Reason(CollateralEstimate? e) => Assert.IsType<NoQuote>(CollateralCalculator.CheckQuote(e)).Reason;

        Assert.Equal("restricted:minting_paused", Reason(good with { Restricted = true, Reason = "minting_paused" }));
        Assert.Equal("factor_band_mismatch", Reason(good with { FactorBps = 12_500 }));
        Assert.Equal("factor_band_mismatch", Reason(good with { EffectiveRatio = good.EffectiveRatio + 1 }));
        Assert.Equal("minimum_mismatch", Reason(good with { MinimumSats = good.MinimumSats - 1 }));
        Assert.Equal("minimum_mismatch", Reason(good with { MinimumSats = good.MinimumSats + 1 }));
        Assert.Equal("margin_mismatch", Reason(good with { WalletSats = good.WalletSats + 1 }));
        Assert.Equal("missing_field", Reason(good with { Tier = 12 }));
        Assert.Equal("missing_field", Reason(good with { PriceMicroUsd = 0 }));
        Assert.Equal("unavailable", Reason(null));
    }
}

/// <summary>Spec 015 T051: parsing the node's estimate JSON. The sample is shaped like Core v9.26.7's
/// <c>estimatecollateral</c> (field names from <c>src/rpc/digidollar.cpp:4437</c>) plus the node API's <c>height</c>.</summary>
public class CollateralEstimateParserTests
{
    // 10,000 cents, tier 0 (1000%), health 200 (factor 1.0), price 6,310 micro-USD:
    // required = ceil(10000 × 1e8 × 1000 × 100 / 6310) = 15,847,860,538,828 sats; wallet = floor(× 1.01) = 16,006,339,144,216.
    internal const string Sample = """
        {
          "minting_restricted": false,
          "minting_restricted_reason": "none",
          "required_dgb": 158478.60538828,
          "minimum_required_dgb": 158478.60538828,
          "wallet_collateral_dgb": 160063.39144216,
          "collateral_safety_margin_dgb": 1584.78605388,
          "dd_amount": 10000,
          "lock_tier": 0,
          "lock_days": 0,
          "base_ratio": 1000,
          "dca_multiplier": 1.0,
          "effective_ratio": 1000,
          "oracle_price_micro_usd": 6310,
          "oracle_price_usd": 0.00631,
          "system_health": 200,
          "health_tier": "healthy",
          "usd_value": 100.0,
          "height": 5000
        }
        """;

    [Fact]
    public void SampleArithmetic_IsRight()
    {
        var tier0 = DigiDollarConsensus.TierByIndex(0)!;
        Assert.Equal(15_847_860_538_828, CollateralCalculator.RequiredSats(10_000, tier0, 200, 6_310));
        Assert.Equal(16_006_339_144_216, CollateralCalculator.WithWalletMargin(15_847_860_538_828));
    }

    [Fact]
    public void ParsesEveryField_AndTheQuoteChecksOut()
    {
        Assert.True(CollateralEstimateParser.TryParse(Sample, out var e, out var failure));
        Assert.Null(failure);
        Assert.Equal(new CollateralEstimate(10_000, 0, 6_310, 200, 10_000, 1_000, 15_847_860_538_828, 16_006_339_144_216, false, "none", 5_000), e);
        var q = Assert.IsType<CollateralQuote>(CollateralEstimateParser.ParseAndCheck(Sample));
        Assert.Equal(5_004, q.UsableUntilHeight);
    }

    [Theory]
    [InlineData("\"dd_amount\": 10000,", "")]
    [InlineData("\"height\": 5000", "\"height\": \"5000\"")]
    [InlineData("\"system_health\": 200,", "\"system_health\": null,")]
    [InlineData("\"minting_restricted\": false,", "\"minting_restricted\": 0,")]
    [InlineData("\"wallet_collateral_dgb\": 160063.39144216,", "\"wallet_collateral_dgb\": 160063.391442161,")]
    public void AMissingOrWrongTypedField_IsNoQuote(string from, string to)
    {
        var json = Sample.Replace(from, to);
        Assert.NotEqual(Sample, json);
        Assert.False(CollateralEstimateParser.TryParse(json, out var e, out var failure));
        Assert.Null(e);
        Assert.Equal("missing_field", failure!.Reason);
        Assert.Equal("missing_field", Assert.IsType<NoQuote>(CollateralEstimateParser.ParseAndCheck(json)).Reason);
    }

    [Fact]
    public void AnAlteredFigure_IsNoQuote()
    {
        var json = Sample.Replace("\"minimum_required_dgb\": 158478.60538828", "\"minimum_required_dgb\": 158478.60538827");
        Assert.Equal("minimum_mismatch", Assert.IsType<NoQuote>(CollateralEstimateParser.ParseAndCheck(json)).Reason);
        var restricted = Sample.Replace("\"minting_restricted\": false", "\"minting_restricted\": true")
            .Replace("\"minting_restricted_reason\": \"none\"", "\"minting_restricted_reason\": \"oracle_stale\"");
        Assert.Equal("restricted:oracle_stale", Assert.IsType<NoQuote>(CollateralEstimateParser.ParseAndCheck(restricted)).Reason);
        Assert.Equal("missing_field", Assert.IsType<NoQuote>(CollateralEstimateParser.ParseAndCheck("not json")).Reason);
    }
}
