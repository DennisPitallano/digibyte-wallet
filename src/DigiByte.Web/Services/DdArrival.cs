using DigiByte.Wallet.Models;

namespace DigiByte.Web.Services;

/// <summary>DGB that arrived since Receive opened (spec 044): how much, and whether any of it still waits for a confirmation.</summary>
public readonly record struct DdArrived(long Sats, bool AnyUnconfirmed);

/// <summary>Where the Mint screen and its notice stand while DGB is on its way (spec 044 research R4).</summary>
public enum DdArrivalState
{
    /// <summary>Nothing on its way, or the quote covers: spec 043's notice.</summary>
    None,

    /// <summary>Confirmed plus arriving DGB covers the picked lock: "has arrived and is waiting for a confirmation".</summary>
    Covers,

    /// <summary>Arriving DGB helps but is not enough: the rest is still missing.</summary>
    Partly,
}

/// <summary>
/// Which payments count as DGB on its way (spec 044 research R1, R2). Read from the wallet's history, not its balance: the balance's
/// pending figure is a net that an unconfirmed send pulls down, and one read path leaves it at 0.
/// </summary>
public static class DdArrival
{
    /// <summary>Received payments with no confirmation yet, summed. Sends and confirmed payments don't count; never below 0.</summary>
    public static long IncomingUnconfirmedSats(IEnumerable<TransactionRecord> transactions) =>
        Math.Max(0, transactions
            .Where(t => t.Direction == TransactionDirection.Received && t.Confirmations == 0)
            .Sum(t => Math.Max(0, t.AmountSatoshis)));

    /// <summary>The ids of the received payments: what Receive already had when it opened.</summary>
    public static IReadOnlyList<string> IncomingIds(IEnumerable<TransactionRecord> transactions) =>
        transactions.Where(t => t.Direction == TransactionDirection.Received).Select(t => t.TxId).ToList();

    /// <summary>Received payments not in <paramref name="baseline"/>: how much, and whether any has no confirmation yet.</summary>
    public static DdArrived ArrivedSince(IReadOnlySet<string> baseline, IEnumerable<TransactionRecord> transactions)
    {
        long sats = 0;
        var waiting = false;
        foreach (var t in transactions)
        {
            if (t.Direction != TransactionDirection.Received || baseline.Contains(t.TxId)) continue;
            sats += Math.Max(0, t.AmountSatoshis);
            waiting |= t.Confirmations == 0;
        }
        return new DdArrived(sats, sats > 0 && waiting);
    }
}
