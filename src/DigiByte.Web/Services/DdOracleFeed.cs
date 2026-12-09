using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;

namespace DigiByte.Web.Services;

/// <summary>
/// The network's DigiDollar price feed, read once and shared by the Mint and Redeem screens and the hub (one per app). Reads
/// don't overlap: a read asked for while one runs gets that one. A backend with no node (an explorer, or a network without
/// a node API) clears the status rather than leave another network's.
/// </summary>
public sealed class DdOracleFeed(IDigiDollarNodeApi api, Func<DateTimeOffset>? now = null)
{
    private readonly Func<DateTimeOffset> _now = now ?? (() => DateTimeOffset.UtcNow);
    private Task? _reading;

    public event Action? Changed;

    /// <summary>The last reading; null until read, or when there is no node to read from.</summary>
    public DdOracleStatus? Status { get; private set; }

    /// <summary>When <see cref="Status"/> was read.</summary>
    public DateTimeOffset? ReadAt { get; private set; }

    public bool Loading { get; private set; }

    /// <summary>The next block has no signed price yet: mints can't be priced (redeems wait too).</summary>
    public bool Waiting => Status is { NextBlockReady: false };

    /// <summary>Read now (or join the read already running).</summary>
    public Task RefreshAsync(CancellationToken ct = default)
    {
        if (_reading is { IsCompleted: false } running) return running;
        // Kept only while it runs: a read that finished at once (a quick or cached answer) must not be handed out again.
        var read = ReadAsync(ct);
        _reading = read.IsCompleted ? null : read;
        return read;
    }

    /// <summary>Read unless the last reading is younger than <paramref name="maxAge"/>.</summary>
    public Task RefreshIfStaleAsync(TimeSpan maxAge, CancellationToken ct = default) =>
        ReadAt is { } at && _now() - at < maxAge ? Task.CompletedTask : RefreshAsync(ct);

    private async Task ReadAsync(CancellationToken ct)
    {
        Loading = true;
        Changed?.Invoke();
        try
        {
            var read = await api.GetOracleStatusAsync(ct);
            if (read.Value is { } status)
            {
                Status = status;
                ReadAt = _now();
            }
            else if (read.Unavailable is { Kind: MintUnavailableKind.NoNodeForNetwork })
            {
                Status = null; // no node for this network: never show another network's feed
                ReadAt = _now();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch { /* keep the last reading */ }
        finally
        {
            Loading = false;
            _reading = null;
            Changed?.Invoke();
        }
    }
}
