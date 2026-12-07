using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T034 (US1): quoting a mint (spec 016 FR-004–FR-006).</summary>
public class QuoteTests
{
    [Fact]
    public async Task AConsistentEstimate_GivesAQuote_WithTheNodesWalletCollateral_TheFloorFee_AndTheUnlock()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        var expected = MintFixtures.Estimate(10_000, 0, 1000);

        var q = await env.QuoteAsync(10_000, 0);

        Assert.Equal(10_000, q.AmountCents);
        Assert.Equal(0, q.Tier);
        Assert.Equal(expected.WalletSats, q.CollateralSats);
        Assert.Equal(CollateralCalculator.WithWalletMargin(expected.MinimumSats), q.CollateralSats);
        Assert.Equal(10_000_000, q.FeeSats);
        Assert.Equal(q.CollateralSats + q.FeeSats, q.TotalSats);
        Assert.Equal(1000, q.Height);
        Assert.Equal(1004, q.UsableUntilHeight);
        Assert.Equal(1000 + 240 + 100, q.UnlockHeight);
        Assert.Equal(MintTestEnv.Start.AddSeconds(340 * 15), q.UnlockDateEstimate);
        Assert.Equal(MintFixtures.PriceMicroUsd, q.PriceMicroUsd);
        Assert.Equal(300, q.Health);
        Assert.True(q.FundsCover);
        Assert.Equal(0, q.ShortfallSats);
    }

    [Fact]
    public async Task ARestrictedEstimate_IsNoQuote_WithTheNodesReasonUnchanged()
    {
        var env = new MintTestEnv();
        env.Api.EstimateFor = (c, t) => DdRead<CollateralEstimate>.Of(
            MintFixtures.Estimate(c, t, 1000) with { Restricted = true, Reason = "system_health_low" });

        var result = await env.Service.GetQuoteAsync(10_000, 0);

        Assert.Equal("restricted:system_health_low", Assert.IsType<QuoteResult.NoQuote>(result).Reason);
    }

    public static TheoryData<string, Func<CollateralEstimate, CollateralEstimate>> AlteredEstimates => new()
    {
        { "factor_band_mismatch", e => e with { FactorBps = 12_500 } },
        { "minimum_mismatch", e => e with { MinimumSats = e.MinimumSats - 1 } },
        { "margin_mismatch", e => e with { WalletSats = e.WalletSats + 1 } },
        { "quote_mismatch", e => e with { PrincipalCents = e.PrincipalCents + 100 } },
        { "quote_mismatch", e => e with { Tier = 1 } },
    };

    [Theory]
    [MemberData(nameof(AlteredEstimates))]
    public async Task AnEstimateThatFailsALocalCheck_IsNoQuote_NamingTheCheck(string reason, Func<CollateralEstimate, CollateralEstimate> alter)
    {
        var env = new MintTestEnv();
        env.Api.EstimateFor = (c, t) => DdRead<CollateralEstimate>.Of(alter(MintFixtures.Estimate(c, t, 1000)));

        var result = await env.Service.GetQuoteAsync(10_000, 0);

        Assert.Equal(reason, Assert.IsType<QuoteResult.NoQuote>(result).Reason);
    }

    [Fact]
    public async Task AnEstimateWithAMissingField_IsNoQuote()
    {
        var env = new MintTestEnv();
        env.Api.EstimateFor = (_, _) => DdRead<CollateralEstimate>.Fail("missing_field");

        Assert.Equal("missing_field", Assert.IsType<QuoteResult.NoQuote>(await env.Service.GetQuoteAsync(10_000, 0)).Reason);
    }

    public static TheoryData<MintUnavailable> Causes => new()
    {
        MintUnavailable.IndexBehind(12), MintUnavailable.NodeSyncing, MintUnavailable.DigiDollarDisabled,
        MintUnavailable.Unreachable, MintUnavailable.NoNodeForNetwork,
    };

    [Theory]
    [MemberData(nameof(Causes))]
    public async Task EachUnavailableCause_IsUnavailable_WithNoFigure_AndNoCachedQuote(MintUnavailable cause)
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        await env.QuoteAsync(); // a good quote first: it must never be served again
        env.Api.ReadsDown = cause;

        var result = await env.Service.GetQuoteAsync(10_000, 0);

        Assert.Equal(cause, Assert.IsType<QuoteResult.Unavailable>(result).Cause);
    }

    [Theory]
    [InlineData(9_999, 0, MintRefusalReason.AmountOutOfRange)]
    [InlineData(10_000_001, 0, MintRefusalReason.AmountOutOfRange)]
    [InlineData(0, 0, MintRefusalReason.AmountOutOfRange)]
    [InlineData(-5, 0, MintRefusalReason.AmountOutOfRange)]
    [InlineData(10_000, -1, MintRefusalReason.UnknownTier)]
    [InlineData(10_000, 10, MintRefusalReason.UnknownTier)]
    public async Task AnAmountOrTierOutOfRange_IsRefused_BeforeAnyNodeCall(long cents, int tier, MintRefusalReason reason)
    {
        var env = new MintTestEnv();

        var result = await env.Service.GetQuoteAsync(cents, tier);

        Assert.Equal(reason, Assert.IsType<QuoteResult.Refused>(result).Refusal.Reason);
        Assert.Equal(0, env.Api.MintReadCalls);
    }

    /// <summary>DGB that couldn't be read is never a shortfall: the quote says the network can't be reached.</summary>
    [Fact]
    public async Task AFailedDgbRead_IsUnavailable_NotAShortfall()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, long.MaxValue / 4);
        env.Fees.ReadFails = true;

        var result = Assert.IsType<QuoteResult.Unavailable>(await env.Service.GetQuoteAsync(10_000, 9));

        Assert.Equal(MintUnavailableKind.Unreachable, result.Cause.Kind);
    }

    [Fact]
    public async Task TheLimits_AreQuoted()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, long.MaxValue / 4);

        Assert.IsType<QuoteResult.Quoted>(await env.Service.GetQuoteAsync(10_000, 9));
        Assert.IsType<QuoteResult.Quoted>(await env.Service.GetQuoteAsync(10_000_000, 9));
    }

    [Fact]
    public async Task TooLittleConfirmedUnreservedDgb_GivesTheExactShortfall()
    {
        var env = new MintTestEnv();
        var expected = MintFixtures.Estimate(10_000, 0, 1000).WalletSats + 10_000_000;
        env.Fees.Add(1, expected / 2);
        env.Fees.AddUnconfirmed(2, MintTestEnv.Whale); // unconfirmed: does not count
        var held = env.Fees.Add(3, MintTestEnv.Whale);  // reserved by a pending mint: does not count
        await env.ChangeStateAsync(s => s with
        {
            MintAttempts =
            [
                new MintAttempt
                {
                    Txid = new string('b', 64), RawTxHex = "00", OwnerIndex = 0, OwnerCoinType = 1, OwnerKeyHex = new string('c', 64),
                    AmountCents = 10_000, Tier = 0, CollateralSats = 1, FeeSats = 1, BuildHeight = 990, UnlockHeight = 1330,
                    LastMinableHeight = 1090, SpentCoins = [new DdOutpoint(held.Txid, (int)held.Vout)], CreatedAt = MintTestEnv.Start,
                },
            ],
        });

        var q = await env.QuoteAsync();

        Assert.False(q.FundsCover);
        Assert.Equal(expected - expected / 2, q.ShortfallSats);
    }

    [Fact]
    public async Task AllTenTiers_AreOffered_EachWithItsOwnLockAndCollateral()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);

        var quotes = new List<MintQuote>();
        foreach (var tier in DigiDollarConsensus.AllTiers) quotes.Add(await env.QuoteAsync(10_000, tier.Index));

        Assert.Equal(Enumerable.Range(0, 10), quotes.Select(q => q.Tier));
        Assert.Equal(DigiDollarConsensus.AllTiers.Select(t => 1000 + t.LockBlocks + 100), quotes.Select(q => q.UnlockHeight));
        Assert.Equal(DigiDollarConsensus.AllTiers.Select(t => MintFixtures.Estimate(10_000, t.Index, 1000).WalletSats),
            quotes.Select(q => q.CollateralSats));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(DdWalletKind.Multisig)]
    [InlineData(DdWalletKind.WatchOnly)]
    [InlineData(DdWalletKind.PrivateKey)]
    public async Task ALockedMultisigWatchOnlyOrKeyWallet_IsRefused_WithoutANodeCall(DdWalletKind? kind)
    {
        var env = new MintTestEnv(kind is { } k ? FakeSessionProvider.Kind(k) : new FakeSessionProvider());

        var result = await env.Service.GetQuoteAsync(10_000, 0);

        Assert.Equal(MintRefusalReason.WalletNotSupported, Assert.IsType<QuoteResult.Refused>(result).Refusal.Reason);
        Assert.Equal(0, env.Api.MintReadCalls);
    }

    [Fact]
    public async Task ASessionWhoseKeysAreForAnotherNetwork_IsRefused()
    {
        var mainnetKeys = FakeSessionProvider.Fresh(network: "mainnet").Session!;
        var env = new MintTestEnv(new FakeSessionProvider { Session = mainnetKeys with { Network = "testnet" } });

        var result = await env.Service.GetQuoteAsync(10_000, 0);

        Assert.Equal(MintRefusalReason.WalletNotSupported, Assert.IsType<QuoteResult.Refused>(result).Refusal.Reason);
    }
}
