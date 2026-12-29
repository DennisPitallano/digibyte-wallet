using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.Wallet.Services;

/// <summary>
/// The wallet's coins could not be read, because no source answered. It says nothing about the funds, and nothing was sent.
/// </summary>
public sealed class CoinReadException(Exception? inner = null)
    : Exception("Couldn't read your coins, because no server answered. Your funds are safe and nothing was sent. Check your connection and try again.", inner);

/// <summary>One unspent coin as far as amounts and fees go: no key and no address.</summary>
/// <param name="LegacyKeyBytes">The public key length a legacy (P2PKH) coin reveals when spent; null for native SegWit.</param>
public sealed record SpendableCoin(long Satoshis, bool Confirmed, int? LegacyKeyBytes);

/// <summary>The coins a wallet can spend, read at one moment, and what can be paid with them. Pure: no I/O.</summary>
public sealed class SpendableCoins(IReadOnlyList<SpendableCoin> coins)
{
    public IReadOnlyList<SpendableCoin> Coins { get; } = coins;

    /// <summary>What can be sent at most, and the fee that goes with it.</summary>
    public readonly record struct MaxSend(long AmountSatoshis, long FeeSatoshis)
    {
        public decimal AmountDgb => AmountSatoshis / 100_000_000m;
        public decimal FeeDgb => FeeSatoshis / 100_000_000m;
    }

    /// <summary>
    /// The most one recipient can be sent with the fee paid on top, so sending it leaves nothing behind. Confirmed coins only,
    /// unless a payment of the wallet's own is still waiting: then its change counts too, up to <paramref name="availableSatoshis"/>,
    /// so money that is still coming in is never offered. Zero when the coins don't cover the fee.
    /// </summary>
    /// <param name="destination">The recipient, for the size of the output. Empty or unreadable counts as the largest usual one.</param>
    public MaxSend Max(string? destination, string? memo, int feeRateSatPerVByte, long availableSatoshis)
    {
        var confirmed = Coins.Where(c => c.Confirmed).ToList();
        var confirmedTotal = confirmed.Sum(c => c.Satoshis);
        var outputs = new List<int> { ScriptBytesOf(destination) };
        if (TransactionSize.MemoScript(memo) is { } memoScript) outputs.Add(memoScript.Length);

        if (confirmedTotal >= availableSatoshis || confirmed.Count == Coins.Count)
            return Less(confirmedTotal, Fee(confirmed, outputs, feeRateSatPerVByte));

        var all = Coins.Sum(c => c.Satoshis);
        var total = Math.Min(all, availableSatoshis);
        if (all - total > 0) outputs.Add(TransactionSize.ChangeScriptBytes);
        return Less(total, Fee(Coins, outputs, feeRateSatPerVByte));
    }

    private static MaxSend Less(long total, long fee) => total > fee ? new(total - fee, fee) : new(0, fee);

    private static long Fee(IReadOnlyCollection<SpendableCoin> coins, List<int> outputs, int feeRate) =>
        (long)Math.Max(feeRate, TransactionSize.MinFeeRateSatPerVByte) * TransactionSize.VirtualSize(
            coins.Count(c => c.LegacyKeyBytes is null),
            coins.Where(c => c.LegacyKeyBytes is not null).Select(c => c.LegacyKeyBytes!.Value).ToList(),
            outputs);

    // Script lengths by address format: P2WPKH 22, P2SH 23, P2PKH 25, P2WSH and Taproot 34.
    private static int ScriptBytesOf(string? address)
    {
        var a = address?.Trim() ?? "";
        var separator = a.LastIndexOf('1');
        var bech32 = a.StartsWith("dgb", StringComparison.OrdinalIgnoreCase) && separator > 0;
        return bech32 ? (a.Length - separator - 1 > 50 ? 34 : 22) : 25;
    }
}

/// <summary>What a payment would cost right now, worked out by building it. Nothing is sent.</summary>
/// <param name="FeeSatoshis">The fee of the transaction as built.</param>
/// <param name="Covered">False when the coins don't cover the amounts and the fee.</param>
/// <param name="UsesUnconfirmed">True when it would spend a coin that isn't confirmed yet.</param>
public sealed record SendQuote(long FeeSatoshis, bool Covered, bool UsesUnconfirmed, SpendableCoins Coins)
{
    public decimal FeeDgb => FeeSatoshis / 100_000_000m;
}

/// <summary>
/// A signed payment whose broadcast ended without a clear answer (<see cref="BroadcastFailure.Unknown"/>). Kept in memory so it can be
/// looked up and handed to the network again: the same bytes are the same payment, so that can never pay twice.
/// </summary>
public sealed record UncertainSend(string TxId, byte[] RawTransaction, string Address, int Recipients, long AmountSatoshis,
    long FeeSatoshis, string? Memo)
{
    public decimal AmountDgb => AmountSatoshis / 100_000_000m;
}
