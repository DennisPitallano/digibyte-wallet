using DigiByte.Wallet.Models;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests;

/// <summary>Spec 044: which payments count as DGB on its way, and which arrived since Receive opened.</summary>
public class DdArrivalTests
{
    private const long Dgb = 100_000_000;

    private static TransactionRecord Tx(string id, TransactionDirection dir, long sats, int confirmations) => new()
    {
        TxId = id,
        Direction = dir,
        AmountSatoshis = sats,
        FeeSatoshis = 0,
        Timestamp = DateTime.UtcNow,
        Confirmations = confirmations,
    };

    [Fact]
    public void Incoming_CountsOnlyReceivedWithoutAConfirmation()
    {
        var txs = new[]
        {
            Tx("a", TransactionDirection.Received, 5 * Dgb, 0),
            Tx("b", TransactionDirection.Received, 7 * Dgb, 0),
            Tx("c", TransactionDirection.Received, 100 * Dgb, 1), // confirmed: already in the balance
            Tx("d", TransactionDirection.Sent, 50 * Dgb, 0),      // a send never counts
        };
        Assert.Equal(12 * Dgb, DdArrival.IncomingUnconfirmedSats(txs));
    }

    [Fact]
    public void Incoming_NoneIsZero() => Assert.Equal(0, DdArrival.IncomingUnconfirmedSats([]));

    [Fact]
    public void Incoming_IsNeverNegative() =>
        Assert.Equal(0, DdArrival.IncomingUnconfirmedSats([Tx("a", TransactionDirection.Received, -3 * Dgb, 0)]));

    [Fact]
    public void ArrivedSince_SumsNewIncoming_AndSaysWhenOneIsUnconfirmed()
    {
        var baseline = new HashSet<string> { "old" };
        var txs = new[]
        {
            Tx("old", TransactionDirection.Received, 99 * Dgb, 0),
            Tx("new1", TransactionDirection.Received, 4 * Dgb, 2),
            Tx("new2", TransactionDirection.Received, 6 * Dgb, 0),
            Tx("send", TransactionDirection.Sent, 30 * Dgb, 0),
        };
        Assert.Equal(new DdArrived(10 * Dgb, AnyUnconfirmed: true), DdArrival.ArrivedSince(baseline, txs));
    }

    [Fact]
    public void ArrivedSince_AllConfirmed_IsNotWaiting()
    {
        var txs = new[] { Tx("new", TransactionDirection.Received, 4 * Dgb, 1) };
        Assert.Equal(new DdArrived(4 * Dgb, AnyUnconfirmed: false), DdArrival.ArrivedSince(new HashSet<string>(), txs));
    }

    [Fact]
    public void ArrivedSince_NothingNew_IsZero()
    {
        var txs = new[] { Tx("old", TransactionDirection.Received, 4 * Dgb, 0) };
        Assert.Equal(new DdArrived(0, AnyUnconfirmed: false), DdArrival.ArrivedSince(new HashSet<string> { "old" }, txs));
    }

    [Fact]
    public void IncomingIds_AreTheReceivedOnes() =>
        Assert.Equal(["a"], DdArrival.IncomingIds([Tx("a", TransactionDirection.Received, 1, 0), Tx("b", TransactionDirection.Sent, 1, 0)]));
}
