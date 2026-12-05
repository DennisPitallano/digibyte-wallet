using System.Text.Json;
using DigiByte.NodeApi.RpcClient;

namespace DigiByte.NodeApi.Endpoints;

public static class TransactionEndpoints
{
    public static RouteGroupBuilder MapTransactionEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/{txid}", GetTransaction).WithName("GetTransaction").WithSummary("A transaction by id, decoded");
        group.MapGet("/{txid}/raw", GetRawTransaction).WithName("GetRawTransaction").WithSummary("A transaction by id, as hex");
        group.MapPost("/broadcast", BroadcastTransaction).WithName("BroadcastTransaction").WithSummary("Broadcast a signed transaction");
        group.MapPost("/decode", DecodeTransaction).WithName("DecodeTransaction").WithSummary("Decode a raw transaction without sending it");
        group.MapPost("/create", CreateRawTransaction).WithName("CreateRawTransaction").WithSummary("Create an unsigned transaction");
        group.MapPost("/fund", FundRawTransaction).WithName("FundRawTransaction").WithSummary("Add node-wallet inputs to a transaction");
        // Tier 2
        group.MapPost("/testmempool", TestMempoolAccept).WithName("TestMempoolAccept").WithSummary("Check whether the mempool would accept a transaction");
        return group;
    }

    private static async Task<IResult> GetTransaction(DigiByteRpcClient rpc, string txid)
    {
        var tx = await rpc.CallAsync<JsonElement>("getrawtransaction", txid, true);
        return Results.Ok(tx);
    }

    private static async Task<IResult> GetRawTransaction(DigiByteRpcClient rpc, string txid)
    {
        var hex = await rpc.CallAsync<string>("getrawtransaction", txid, false);
        return Results.Ok(new { txid, hex });
    }

    private static async Task<IResult> BroadcastTransaction(DigiByteRpcClient rpc, BroadcastRequest req)
    {
        var txid = await rpc.CallAsync<string>("sendrawtransaction", req.Hex);
        return Results.Ok(new { txid });
    }

    private static async Task<IResult> DecodeTransaction(DigiByteRpcClient rpc, DecodeRequest req)
    {
        var decoded = await rpc.CallAsync<JsonElement>("decoderawtransaction", req.Hex);
        return Results.Ok(decoded);
    }

    private static async Task<IResult> CreateRawTransaction(DigiByteRpcClient rpc, CreateRawTxRequest req)
    {
        var hex = await rpc.CallAsync<string>("createrawtransaction", req.Inputs, req.Outputs);
        return Results.Ok(new { hex });
    }

    private static async Task<IResult> FundRawTransaction(DigiByteRpcClient rpc, FundRawTxRequest req)
    {
        var result = await rpc.CallAsync<JsonElement>("fundrawtransaction", req.Hex);
        return Results.Ok(result);
    }

    private static async Task<IResult> TestMempoolAccept(DigiByteRpcClient rpc, TestMempoolRequest req)
    {
        var result = await rpc.CallAsync<JsonElement>("testmempoolaccept", new[] { req.Hex });
        return Results.Ok(result);
    }

    public record BroadcastRequest(string Hex);
    public record DecodeRequest(string Hex);
    public record CreateRawTxRequest(JsonElement Inputs, JsonElement Outputs);
    public record FundRawTxRequest(string Hex);
    public record TestMempoolRequest(string Hex);
}
