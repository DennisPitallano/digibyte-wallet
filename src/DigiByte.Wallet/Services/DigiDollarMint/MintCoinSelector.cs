using DigiByte.Crypto.DigiDollar.Models;

namespace DigiByte.Wallet.Services.DigiDollarMint;

/// <summary>What <see cref="MintCoinSelector.Select"/> chose.</summary>
public abstract record MintCoinSelection
{
    private MintCoinSelection() { }

    public sealed record Selected(IReadOnlyList<DdFeeUtxo> Coins) : MintCoinSelection;

    /// <summary>The coins don't cover the target; <see cref="ShortfallSats"/> is how much more DGB is needed.</summary>
    public sealed record Insufficient(long ShortfallSats) : MintCoinSelection;

    /// <summary>Covering the target needs more than <see cref="MintCoinSelector.MaxInputs"/> coins (FR-010).</summary>
    public sealed record MergeNeeded(int CoinCount, long TotalSats) : MintCoinSelection;
}

/// <summary>
/// Picks the DGB coins that fund a mint (research R3): confirmed coins only, largest first, as few as cover the target,
/// at most 400 (Core's <c>MAX_TX_INPUTS</c>, research R1). The caller has already removed reserved coins.
/// </summary>
public static class MintCoinSelector
{
    public const int MaxInputs = 400;

    /// <param name="coins">Unreserved P2WPKH coins of the wallet.</param>
    /// <param name="targetSats">Collateral plus the 0.1 DGB floor fee.</param>
    /// <param name="extra">More coins past those that cover the target, when the builder's exact fee fell short.</param>
    public static MintCoinSelection Select(IReadOnlyList<DdFeeUtxo> coins, long targetSats, int extra = 0)
    {
        ArgumentNullException.ThrowIfNull(coins);
        var usable = coins.Where(c => c.Confirmations >= 1 && c.ValueSats > 0)
            .OrderByDescending(c => c.ValueSats).ThenBy(c => c.Txid, StringComparer.Ordinal).ThenBy(c => c.Vout)
            .ToList();

        var picked = new List<DdFeeUtxo>();
        long sum = 0;
        foreach (var coin in usable)
        {
            if (sum >= targetSats) break;
            picked.Add(coin);
            sum += coin.ValueSats;
        }

        if (sum < targetSats)
        {
            return usable.Count > MaxInputs && usable.Sum(c => c.ValueSats) >= targetSats
                ? Merge(usable)
                : new MintCoinSelection.Insufficient(targetSats - sum);
        }

        var more = usable.Skip(picked.Count).Take(extra).ToList();
        if (more.Count < extra) return new MintCoinSelection.Insufficient(1);
        picked.AddRange(more);

        return picked.Count > MaxInputs ? Merge(usable) : new MintCoinSelection.Selected(picked);
    }

    /// <summary>A builder refusal that only merging the coins can fix: a fee above half the inputs.</summary>
    public static bool MeansMerge(string refusalCode) => refusalCode == RefusalReasons.FeeTooHigh;

    private static MintCoinSelection.MergeNeeded Merge(List<DdFeeUtxo> usable) =>
        new(usable.Count, usable.Sum(c => c.ValueSats));
}
