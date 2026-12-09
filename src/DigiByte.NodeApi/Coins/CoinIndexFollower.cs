using System.Text.Json;
using DigiByte.NodeApi.RpcClient;

namespace DigiByte.NodeApi.Coins;

/// <summary>
/// Applies new blocks to the <see cref="CoinIndex"/> between requests, so a request only catches up the block or two since
/// the last pass. Idle while nothing is tracked (a pass is then two cheap reads).
/// </summary>
public sealed class CoinIndexFollower(CoinIndex index, ILogger<CoinIndexFollower> logger) : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await Task.Delay(Every, stoppingToken); }
            catch (OperationCanceledException) { break; }
            if (index.TrackedCount == 0) continue;
            try { await index.FollowAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Coin index pass failed; the next request catches up."); }
        }
    }
}

/// <summary><c>scantxoutset</c> over <c>addr(...)</c> descriptors, as a <see cref="CoinScan"/>.</summary>
public static class CoinScanRpc
{
    public static async Task<CoinScan> ScanAsync(DigiByteRpcClient rpc, IReadOnlyList<string> addresses)
    {
        var descriptors = addresses.Select(a => (object)new { desc = $"addr({a})" }).ToArray();
        var result = await rpc.CallAsync<JsonElement>("scantxoutset", "start", (object)descriptors);
        return Parse(result);
    }

    public static CoinScan Parse(JsonElement result)
    {
        var height = result.TryGetProperty("height", out var h) && h.ValueKind == JsonValueKind.Number ? h.GetInt32() : -1;
        var best = result.TryGetProperty("bestblock", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
        var coins = new List<IndexedCoin>();
        if (result.TryGetProperty("unspents", out var unspents))
        {
            foreach (var u in unspents.EnumerateArray())
            {
                var amount = u.GetProperty("amount").GetDecimal();
                coins.Add(new IndexedCoin(
                    u.GetProperty("txid").GetString()!,
                    u.GetProperty("vout").GetInt32(),
                    (long)Math.Round(amount * 100_000_000m),
                    u.TryGetProperty("height", out var uh) ? uh.GetInt32() : 0,
                    u.TryGetProperty("scriptPubKey", out var s) ? s.GetString() ?? "" : ""));
            }
        }
        return new CoinScan(height, best, coins);
    }
}
