using DigiByte.Wallet.Services;

namespace DigiByte.Pay.Api.Services;

/// <summary>
/// Decides which DGB transaction on an address pays which session. A store in fixed-address mode reuses one address for
/// every session, so an output to the address alone says nothing about which session it pays.
/// </summary>
public static class DgbPaymentMatcher
{
    // Below this ratio of the expected amount we treat the payment as underpaid
    // rather than accepting it. 1% rounding slack to allow for fiat→DGB rounding.
    public const decimal UnderpayTolerance = 0.99m;

    /// <summary>A block's timestamp is set by its miner, so it can read slightly earlier than our clock.</summary>
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);

    /// <summary>A session waiting for a transaction.</summary>
    /// <param name="NeedsFullAmount">True when it already holds a partial payment, so only a full one may replace it.</param>
    public sealed record Claimant(string SessionId, long AmountSatoshis, DateTime CreatedAt, DateTime ExpiresAt, bool NeedsFullAmount);

    public static long PaidTo(TransactionInfo tx, string address) =>
        tx.Outputs.Where(o => o.Address == address).Sum(o => o.AmountSatoshis);

    /// <summary>
    /// False when the transaction is older than the session. An unconfirmed transaction has no time of its own (the
    /// explorer client reports "now"), so it always passes.
    /// </summary>
    public static bool MadeSince(TransactionInfo tx, DateTime createdAt) =>
        tx.Confirmations == 0 || tx.Timestamp >= createdAt - ClockSkew;

    public static long Minimum(long amountSatoshis) => (long)Math.Floor(amountSatoshis * UnderpayTolerance);

    public static bool IsAmount(long paid, long due) => paid >= Minimum(due) && paid <= due + (due - Minimum(due));

    /// <summary>
    /// Gives each transaction to at most one session and each session at most one transaction. A matching amount wins over
    /// an overpayment, which wins over a partial payment; a session still open when the money was sent wins over an expired
    /// one; then the oldest session takes the oldest transaction. The result is the same whichever session asks.
    /// </summary>
    /// <param name="taken">Transactions already recorded on a session.</param>
    public static Dictionary<string, TransactionInfo> Assign(
        string address, IEnumerable<Claimant> claimants, IEnumerable<TransactionInfo> txs, IReadOnlySet<string> taken)
    {
        var free = txs
            .Where(t => !taken.Contains(t.TxId) && PaidTo(t, address) > 0)
            .OrderByDescending(t => t.Confirmations).ThenBy(t => t.Timestamp).ThenBy(t => t.TxId, StringComparer.Ordinal)
            .ToList();
        var waiting = claimants.OrderBy(c => c.CreatedAt).ThenBy(c => c.SessionId, StringComparer.Ordinal).ToList();
        var result = new Dictionary<string, TransactionInfo>();

        Func<long, Claimant, bool>[] fits =
        [
            (paid, c) => IsAmount(paid, c.AmountSatoshis),
            (paid, c) => paid >= Minimum(c.AmountSatoshis),
            (_, c) => !c.NeedsFullAmount,
        ];
        foreach (var fit in fits)
        foreach (var open in new[] { true, false })
        foreach (var tx in free.ToList())
        {
            var paid = PaidTo(tx, address);
            var winner = waiting.FirstOrDefault(c =>
                (tx.Timestamp <= c.ExpiresAt) == open && MadeSince(tx, c.CreatedAt) && fit(paid, c));
            if (winner is null) continue;
            result[winner.SessionId] = tx;
            waiting.Remove(winner);
            free.Remove(tx);
        }
        return result;
    }
}
