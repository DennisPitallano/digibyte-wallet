using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.Networks;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>Spec 015 T005: the tier table and network parameters match DigiByte Core v9.26.7 (research R3).</summary>
public class DigiDollarConsensusTests
{
    public static TheoryData<int, int, int> Tiers => new()
    {
        { 0, 240, 1000 }, { 1, 172_800, 500 }, { 2, 518_400, 400 }, { 3, 1_036_800, 350 }, { 4, 2_102_400, 300 },
        { 5, 4_204_800, 275 }, { 6, 6_307_200, 250 }, { 7, 10_512_000, 225 }, { 8, 14_716_800, 212 }, { 9, 21_024_000, 200 },
    };

    [Theory]
    [MemberData(nameof(Tiers))]
    public void EveryTier_MapsIndexToLockBlocksToRatio(int index, int lockBlocks, int ratio)
    {
        var byIndex = DigiDollarConsensus.TierByIndex(index);
        var byBlocks = DigiDollarConsensus.TierByLockBlocks(lockBlocks);
        Assert.NotNull(byIndex);
        Assert.Equal(byIndex, byBlocks);
        Assert.Equal(new LockTier(index, lockBlocks, ratio), byIndex);
    }

    [Fact]
    public void ThereAreExactlyTenTiers() => Assert.Equal(10, DigiDollarConsensus.AllTiers.Count);

    [Theory]
    [InlineData(-1)]
    [InlineData(10)]
    [InlineData(int.MaxValue)]
    public void UnknownIndex_IsNull(int index) => Assert.Null(DigiDollarConsensus.TierByIndex(index));

    [Theory]
    [InlineData(0)]
    [InlineData(241)]
    [InlineData(2_102_401)]
    public void UnknownLockBlocks_IsNull(int blocks) => Assert.Null(DigiDollarConsensus.TierByLockBlocks(blocks));

    [Fact]
    public void UnlockHeight_IsBuildPlusLockPlus100_AndLastMintableIsUnlockMinusLock()
    {
        var tier0 = DigiDollarConsensus.TierByIndex(0)!;
        Assert.Equal(1_000 + 240 + 100, DigiDollarConsensus.UnlockHeight(1_000, tier0));
        Assert.Equal(1_100, DigiDollarConsensus.LastMintableHeight(1_340, tier0));
    }

    [Fact]
    public void TheRealMainnetMint_WasStillMintableWhenMined()
    {
        // c59a6716...f011: tier 4, unlock 26,505,184, mined at 24,402,725.
        var tier4 = DigiDollarConsensus.TierByIndex(4)!;
        Assert.Equal(24_402_784, DigiDollarConsensus.LastMintableHeight(26_505_184, tier4));
        Assert.True(24_402_725 <= DigiDollarConsensus.LastMintableHeight(26_505_184, tier4));
        Assert.Equal(26_505_184, DigiDollarConsensus.UnlockHeight(24_402_684, tier4));
    }

    [Fact]
    public void NetworkParameters_MatchCore()
    {
        var main = DigiDollarConsensus.For(DigiByteNetworkSet.Instance.Mainnet);
        var test = DigiDollarConsensus.For(DigiByteNetworkSet.Instance.Testnet);
        var reg = DigiDollarConsensus.For(DigiByteNetworkSet.Instance.Regtest);

        foreach (var n in new[] { main, test, reg })
        {
            Assert.Equal(100, n.MinOutputCents);
            Assert.Equal(10_000, n.MinMintCents);
            Assert.Equal(10_000_000, n.MaxMintCents);
            Assert.Equal(100, n.ConfirmationBufferBlocks);
        }
        Assert.Equal(20, main.DdCoinType);
        Assert.Equal(1, test.DdCoinType);
        Assert.Equal(1, reg.DdCoinType);
        Assert.Equal("mainnet", main.Name);
        Assert.Equal("testnet", test.Name);
        Assert.Equal("regtest", reg.Name);
    }

    [Fact]
    public void For_RefusesANonDigiByteNetwork() =>
        Assert.Throws<ArgumentException>(() => DigiDollarConsensus.For(NBitcoin.Network.Main));

    [Fact]
    public void Constants_MatchCore()
    {
        Assert.Equal(10_000_000, DigiDollarConsensus.MinDdTxFee);
        Assert.Equal(35_000_000, DigiDollarConsensus.MinDdFeeRate);
        Assert.Equal(1_000, DigiDollarConsensus.DustThreshold);
        Assert.Equal(546, DigiDollarConsensus.CollateralDust);
        Assert.Equal(0.5m, DigiDollarConsensus.MaxFeeRatio);
        Assert.Equal(100, DigiDollarConsensus.MintLockConfirmationBufferBlocks);
    }
}
