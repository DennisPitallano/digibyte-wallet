using System.Text.Json;
using DigiByte.NodeApi.Coins;
using DigiByte.NodeApi.RpcClient;

namespace DigiByte.NodeApi.Endpoints;

public static class AddressEndpoints
{
    public static RouteGroupBuilder MapAddressEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/{address}/balance", GetBalance).WithName("GetAddressBalance").WithSummary("Balance of any address, from the UTXO set");
        group.MapGet("/{address}/utxos", GetUtxos).WithName("GetAddressUtxos").WithSummary("Unspent outputs of any address");
        group.MapGet("/{address}/validate", ValidateAddress).WithName("ValidateAddress").WithSummary("Check whether an address is valid on this network");
        group.MapPost("/utxos", GetBatchUtxos).WithName("GetBatchUtxos").WithSummary("Unspent outputs for up to 100 addresses");
        group.MapPost("/balances", GetBatchBalances).WithName("GetBatchBalances").WithSummary("Balances for up to 100 addresses");
        return group;
    }

    // ==================== From the coin index (scantxoutset only to seed an address, or as the fallback) ====================

    /// <summary>The index's answer, or null when it can't give one (the endpoint then scans as before).</summary>
    private static async Task<CoinAnswer?> FromIndexAsync(CoinIndex index, ILogger<CoinIndex> logger, string[] addresses, CancellationToken ct)
    {
        try { return await index.GetAsync(addresses, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Coin index failed; scanning the UTXO set instead.");
            return null;
        }
    }

    private static object Utxo((string Address, IndexedCoin Coin) item, int tip, bool withDesc) => withDesc
        ? new
        {
            txid = item.Coin.Txid, vout = item.Coin.Vout, amount = item.Coin.Sats / 100_000_000m, amountSatoshis = item.Coin.Sats,
            height = item.Coin.Height, confirmations = item.Coin.Height > 0 ? tip - item.Coin.Height + 1 : 0,
            scriptPubKey = item.Coin.ScriptHex, desc = $"addr({item.Address})",
        }
        : new
        {
            txid = item.Coin.Txid, vout = item.Coin.Vout, amount = item.Coin.Sats / 100_000_000m, amountSatoshis = item.Coin.Sats,
            height = item.Coin.Height, confirmations = item.Coin.Height > 0 ? tip - item.Coin.Height + 1 : 0,
            scriptPubKey = item.Coin.ScriptHex,
        };

    private static async Task<IResult> GetBalance(DigiByteRpcClient rpc, CoinIndex index, ILogger<CoinIndex> logger, string address, CancellationToken ct)
    {
        if (await FromIndexAsync(index, logger, [address], ct) is not { } answer) return await ScanBalance(rpc, address);
        var sats = answer.Coins.Sum(c => c.Coin.Sats);
        return Results.Ok(new { address, balanceSatoshis = sats, balanceDgb = sats / 100_000_000m });
    }

    private static async Task<IResult> GetUtxos(DigiByteRpcClient rpc, CoinIndex index, ILogger<CoinIndex> logger, string address, CancellationToken ct)
    {
        if (await FromIndexAsync(index, logger, [address], ct) is not { } answer) return await ScanUtxos(rpc, address);
        var utxos = answer.Coins.Select(c => Utxo(c, answer.Height, withDesc: false)).ToList();
        return Results.Ok(new { address, utxos, count = utxos.Count });
    }

    private static async Task<IResult> GetBatchUtxos(DigiByteRpcClient rpc, CoinIndex index, ILogger<CoinIndex> logger, string[] addresses, CancellationToken ct)
    {
        if (addresses.Length == 0)
            return Results.BadRequest(new { error = "No addresses provided" });
        if (addresses.Length > 100)
            return Results.BadRequest(new { error = "Maximum 100 addresses per request" });
        if (await FromIndexAsync(index, logger, addresses, ct) is not { } answer) return await ScanBatchUtxos(rpc, addresses);
        var utxos = answer.Coins.Select(c => Utxo(c, answer.Height, withDesc: true)).ToList();
        return Results.Ok(new { utxos, count = utxos.Count });
    }

    private static async Task<IResult> GetBatchBalances(DigiByteRpcClient rpc, CoinIndex index, ILogger<CoinIndex> logger, string[] addresses, CancellationToken ct)
    {
        if (addresses.Length == 0)
            return Results.BadRequest(new { error = "No addresses provided" });
        if (addresses.Length > 100)
            return Results.BadRequest(new { error = "Maximum 100 addresses per request" });
        if (await FromIndexAsync(index, logger, addresses, ct) is not { } answer) return await ScanBatchBalances(rpc, addresses);
        var sats = answer.Coins.Sum(c => c.Coin.Sats);
        return Results.Ok(new { balanceSatoshis = sats, balanceDgb = sats / 100_000_000m, addressCount = addresses.Length });
    }

    // ==================== scantxoutset (the fallback) ====================

    private static async Task<IResult> ScanBalance(DigiByteRpcClient rpc, string address)
    {
        // Use scantxoutset to get balance for an arbitrary address (not in wallet)
        var result = await rpc.CallAsync<JsonElement>("scantxoutset", "start",
            new object[] { new { desc = $"addr({address})" } });

        var totalAmount = result.TryGetProperty("total_amount", out var amt)
            ? amt.GetDecimal()
            : 0m;

        return Results.Ok(new
        {
            address,
            balanceSatoshis = (long)(totalAmount * 100_000_000m),
            balanceDgb = totalAmount,
        });
    }

    private static async Task<IResult> ScanUtxos(DigiByteRpcClient rpc, string address)
    {
        var currentHeight = await rpc.CallAsync<int>("getblockcount");
        var result = await rpc.CallAsync<JsonElement>("scantxoutset", "start",
            new object[] { new { desc = $"addr({address})" } });

        var utxos = new List<object>();
        if (result.TryGetProperty("unspents", out var unspents))
        {
            foreach (var u in unspents.EnumerateArray())
            {
                var height = u.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
                utxos.Add(new
                {
                    txid = u.GetProperty("txid").GetString(),
                    vout = u.GetProperty("vout").GetInt32(),
                    amount = u.GetProperty("amount").GetDecimal(),
                    amountSatoshis = (long)(u.GetProperty("amount").GetDecimal() * 100_000_000m),
                    height,
                    confirmations = height > 0 ? currentHeight - height + 1 : 0,
                    scriptPubKey = u.TryGetProperty("scriptPubKey", out var s) ? s.GetString() : null,
                });
            }
        }

        return Results.Ok(new { address, utxos, count = utxos.Count });
    }

    private static async Task<IResult> ValidateAddress(DigiByteRpcClient rpc, string address)
    {
        var result = await rpc.CallAsync<JsonElement>("validateaddress", address);
        return Results.Ok(result);
    }

    private static async Task<IResult> ScanBatchUtxos(DigiByteRpcClient rpc, string[] addresses)
    {
        var currentHeight = await rpc.CallAsync<int>("getblockcount");
        var descriptors = addresses.Select(a => (object)new { desc = $"addr({a})" }).ToArray();
        var result = await rpc.CallAsync<JsonElement>("scantxoutset", "start", (object)descriptors);

        var utxos = new List<object>();
        if (result.TryGetProperty("unspents", out var unspents))
        {
            foreach (var u in unspents.EnumerateArray())
            {
                var height = u.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
                utxos.Add(new
                {
                    txid = u.GetProperty("txid").GetString(),
                    vout = u.GetProperty("vout").GetInt32(),
                    amount = u.GetProperty("amount").GetDecimal(),
                    amountSatoshis = (long)(u.GetProperty("amount").GetDecimal() * 100_000_000m),
                    height,
                    confirmations = height > 0 ? currentHeight - height + 1 : 0,
                    scriptPubKey = u.TryGetProperty("scriptPubKey", out var s) ? s.GetString() : null,
                    desc = u.TryGetProperty("desc", out var d) ? d.GetString() : null,
                });
            }
        }

        return Results.Ok(new { utxos, count = utxos.Count });
    }

    private static async Task<IResult> ScanBatchBalances(DigiByteRpcClient rpc, string[] addresses)
    {
        var descriptors = addresses.Select(a => (object)new { desc = $"addr({a})" }).ToArray();
        var result = await rpc.CallAsync<JsonElement>("scantxoutset", "start", (object)descriptors);

        var totalAmount = result.TryGetProperty("total_amount", out var amt)
            ? amt.GetDecimal()
            : 0m;

        return Results.Ok(new
        {
            balanceSatoshis = (long)(totalAmount * 100_000_000m),
            balanceDgb = totalAmount,
            addressCount = addresses.Length,
        });
    }
}
