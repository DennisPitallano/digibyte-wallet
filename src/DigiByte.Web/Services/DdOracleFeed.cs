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

    /// <summary>
    /// The network health with the node's signed price in place of digibyte.io's, when the node has one: one price on every
    /// screen, the checked one first. The protection flags (emergency redemption, volatility freeze) stay digibyte.io's; the
    /// node's stats don't carry them. Unchanged when there is no reading or the health isn't available.
    /// </summary>
    public NetworkHealth? Prefer(NetworkHealth? health)
    {
        if (health is not { Available: true } || Status is not { PriceMicroUsd: > 0 } s) return health;
        return health with
        {
            OraclePriceMicroUsd = s.PriceMicroUsd,
            OracleHeight = s.CandidateHeight is int next ? next - 1 : health.OracleHeight, // signed for the next block
            OracleUpdatedAt = ReadAt,
            OracleReportedStale = !s.NextBlockReady, // the last signed price while the next block waits for one
            MintingRestricted = s.MintingRestricted,
            OracleLoading = false,
            OracleFromNode = true,
        };
    }

    /// <summary>The feed as the hub's status says it; null before the first reading (or with no node).</summary>
    public DdPriceState? PriceState => Status switch
    {
        null => null,
        { NextBlockReady: false } => DdPriceState.Waiting,
        { MintingRestricted: true } => DdPriceState.Paused,
        _ => DdPriceState.Ready,
    };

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
