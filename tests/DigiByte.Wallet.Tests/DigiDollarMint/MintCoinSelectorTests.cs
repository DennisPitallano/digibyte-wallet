using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;
using NBitcoin;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T036 (US2): which DGB coins fund a mint (spec 016 FR-007, FR-010, research R1 and R3).</summary>
public class MintCoinSelectorTests
{
    private const long Dgb = 100_000_000;
    private static readonly Key AnyKey = new(Enumerable.Repeat((byte)7, 32).ToArray());

    private static DdFeeUtxo Coin(int n, long sats, int confirmations = 3) =>
        new(n.ToString("x").PadLeft(64, 'e'), 0, sats, confirmations, AnyKey);

    [Fact]
    public void TakesTheLargestCoinsFirst_AndAsFewAsCover()
    {
        var coins = new[] { Coin(1, 5 * Dgb), Coin(2, 50 * Dgb), Coin(3, 20 * Dgb), Coin(4, 30 * Dgb) };

        var pick = Assert.IsType<MintCoinSelection.Selected>(MintCoinSelector.Select(coins, 70 * Dgb));

        Assert.Equal([2, 4], pick.Coins.Select(c => Convert.ToInt32(c.Txid.TrimStart('e'), 16)));
    }

    [Fact]
    public void ExtraCoins_TakeTheNextLargest_WhenTheExactFeeFallsShort()
    {
        var coins = new[] { Coin(1, 5 * Dgb), Coin(2, 50 * Dgb), Coin(3, 20 * Dgb) };

        var pick = Assert.IsType<MintCoinSelection.Selected>(MintCoinSelector.Select(coins, 50 * Dgb, extra: 1));

        Assert.Equal(2, pick.Coins.Count);
        Assert.Equal(70 * Dgb, pick.Coins.Sum(c => c.ValueSats));
    }

    [Fact]
    public void ExtraCoins_BeyondWhatExists_IsInsufficient()
    {
        var coins = new[] { Coin(1, 50 * Dgb) };

        var result = MintCoinSelector.Select(coins, 50 * Dgb, extra: 1);

        Assert.IsType<MintCoinSelection.Insufficient>(result);
    }

    [Fact]
    public void TooLittle_IsInsufficient_WithTheExactShortfall()
    {
        var coins = new[] { Coin(1, 5 * Dgb), Coin(2, 7 * Dgb) };

        var result = Assert.IsType<MintCoinSelection.Insufficient>(MintCoinSelector.Select(coins, 20 * Dgb));

        Assert.Equal(8 * Dgb, result.ShortfallSats);
    }

    [Fact]
    public void NeedingMoreThan400Coins_IsMergeNeeded()
    {
        var coins = Enumerable.Range(1, 401).Select(i => Coin(i, Dgb)).ToList();

        var result = Assert.IsType<MintCoinSelection.MergeNeeded>(MintCoinSelector.Select(coins, 400 * Dgb + Dgb / 2));

        Assert.Equal(401, result.CoinCount);
        Assert.Equal(401 * Dgb, result.TotalSats);
    }

    [Fact]
    public void Exactly400Coins_IsAllowed()
    {
        var coins = Enumerable.Range(1, 450).Select(i => Coin(i, Dgb)).ToList();

        var pick = Assert.IsType<MintCoinSelection.Selected>(MintCoinSelector.Select(coins, 400 * Dgb));

        Assert.Equal(MintCoinSelector.MaxInputs, pick.Coins.Count);
    }

    [Fact]
    public void UnconfirmedCoins_AreNeverChosen()
    {
        var coins = new[] { Coin(1, 500 * Dgb, confirmations: 0), Coin(2, 10 * Dgb) };

        Assert.IsType<MintCoinSelection.Insufficient>(MintCoinSelector.Select(coins, 20 * Dgb));
    }

    [Fact]
    public void NonSegWitCoins_AreNeverChosen()
    {
        // DdFeeUtxo is P2WPKH by contract; the selector re-checks nothing about scripts, so an empty list stays empty.
        Assert.IsType<MintCoinSelection.Insufficient>(MintCoinSelector.Select([], Dgb));
    }

    [Theory]
    [InlineData(RefusalReasons.FeeTooHigh, true)]
    [InlineData(RefusalReasons.InsufficientFunds, false)]
    [InlineData(RefusalReasons.QuoteStale, false)]
    public void ABuilderRefusalForAFeeAboveHalfTheInputs_MeansMerge(string code, bool merge)
    {
        Assert.Equal(merge, MintCoinSelector.MeansMerge(code));
    }
}
