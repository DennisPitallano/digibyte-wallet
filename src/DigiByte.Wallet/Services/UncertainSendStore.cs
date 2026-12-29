using System.Text.Json;
using DigiByte.Wallet.Storage;
using NBitcoin;

namespace DigiByte.Wallet.Services;

/// <summary>
/// A signed payment that may or may not have gone out: its broadcast ended without a clear answer
/// (<see cref="BroadcastFailure.Unknown"/>), or the app was closed while it was being sent. Kept so it can be looked up and handed
/// to the network again: the same bytes are the same payment, so that can never pay twice.
/// </summary>
/// <param name="Network">The network it was signed for (<see cref="NBitcoin.Network.Name"/>): it is only shown and sent there.</param>
public sealed record UncertainSend(string TxId, byte[] RawTransaction, string Address, int Recipients, long AmountSatoshis,
    long FeeSatoshis, string? Memo, string Network, DateTime StartedUtc)
{
    public decimal AmountDgb => AmountSatoshis / 100_000_000m;
}

/// <summary>What a look at an <see cref="UncertainSend"/> found out.</summary>
public enum UncertainSendState
{
    /// <summary>Still not known; it may go through.</summary>
    Unclear,

    /// <summary>The network has it.</summary>
    Sent,

    /// <summary>A coin it needs went to another transaction that is well confirmed, so it can't go through any more.</summary>
    CoinSpent,

    /// <summary>
    /// It is over a day old, no source has it, and every server that answered refuses it now. That makes it very unlikely to go
    /// through, but proves nothing.
    /// </summary>
    Refused,
}

/// <param name="OtherTxId">The transaction that spent its coin, for <see cref="UncertainSendState.CoinSpent"/>.</param>
/// <param name="Reason">The network's reason, for <see cref="UncertainSendState.Refused"/>.</param>
public sealed record UncertainSendCheck(UncertainSendState State, string? OtherTxId = null, string? Reason = null)
{
    public bool CanForget => State is UncertainSendState.CoinSpent or UncertainSendState.Refused;
}

/// <summary>
/// Saves payments that may have gone out, one entry each, next to the wallet's other payment records and protected the same way.
/// One entry each, so a damaged one can't hide the others and two open tabs can't overwrite each other. No member throws: a payment
/// must never fail because of this record.
/// </summary>
public sealed class UncertainSendStore(ISecureStorage storage)
{
    private const string Prefix = "uncertain_send_";

    /// <summary>How long one storage call may hold up a payment.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>What the keys of all of a wallet's entries start with.</summary>
    public static string KeyPrefix(string walletId) => $"{Prefix}{walletId}_";

    public Task<bool> SaveAsync(string walletId, UncertainSend send) =>
        TryAsync("save", () => storage.SetAsync(KeyPrefix(walletId) + send.TxId, JsonSerializer.Serialize(send)));

    public Task<bool> RemoveAsync(string walletId, string txId) =>
        TryAsync("remove", () => storage.RemoveAsync(KeyPrefix(walletId) + txId));

    /// <summary>The wallet's saved payments. Entries that can't be read are passed over and left where they are.</summary>
    public async Task<List<UncertainSend>> LoadAsync(string walletId)
    {
        var found = new List<UncertainSend>();
        await TryAsync("read", async () =>
        {
            foreach (var key in await storage.GetKeysWithPrefixAsync(KeyPrefix(walletId)))
                if (Read(await storage.GetAsync(key)) is { } send && key == KeyPrefix(walletId) + send.TxId)
                    found.Add(send);
        });
        return [.. found]; // a copy: a read that was given up on may still add to the first
    }

    private static UncertainSend? Read(string? json)
    {
        try
        {
            var send = json is null ? null : JsonSerializer.Deserialize<UncertainSend>(json);
            // The bytes must be the payment the entry names: they are what gets handed to the network again.
            return send is { RawTransaction: not null, Address: not null, Network: not null }
                && Transaction.Load(send.RawTransaction, DigiByte.Crypto.Networks.DigiByteNetwork.Mainnet).GetHash().ToString() == send.TxId
                ? send : null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Wallet] A saved unclear payment can't be read: {ex.GetType().Name}");
            return null;
        }
    }

    private async Task<bool> TryAsync(string what, Func<Task> action)
    {
        try
        {
            await action().WaitAsync(Patience);
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Wallet] Could not {what} an unclear payment: {ex.GetType().Name}");
            return false;
        }
    }
}
