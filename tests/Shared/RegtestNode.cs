using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DigiByte.Tests.Shared;

/// <summary>
/// JSON-RPC client for the regtest node in <c>docker-compose.yml</c> (spec 015, T003). Linked as source into both the
/// Crypto and NodeApi test projects so there is one copy and neither test project references the other.
///
/// Opt-in: <see cref="Enabled"/> is true only when <c>DD_REGTEST=1</c>. Tests using it carry
/// <c>[Trait("Category", "DdRegtest")]</c> and return early when it is off. <c>DD_REGTEST_RPC</c> overrides the address
/// (default <c>http://127.0.0.1:18443</c>). The credentials are the throwaway regtest ones already in
/// <c>docker-compose.yml</c>; they open nothing outside a local regtest container.
/// </summary>
public sealed class RegtestNode : IDisposable
{
    private const string RegtestUser = "dgbrpc";
    private const string RegtestPassword = "changeme";

    private readonly HttpClient _http;
    private readonly string _url;

    public RegtestNode(string? url = null)
    {
        // A URL may carry its own user:password (the opt-in testnet26 test reads it from DD_TESTNET_RPC); otherwise the
        // throwaway regtest credentials apply. The credentials are never logged.
        var uri = new Uri((url ?? DefaultUrl).TrimEnd('/'));
        var userInfo = string.IsNullOrEmpty(uri.UserInfo) ? $"{RegtestUser}:{RegtestPassword}" : Uri.UnescapeDataString(uri.UserInfo);
        _url = new UriBuilder(uri) { UserName = "", Password = "" }.Uri.ToString().TrimEnd('/');
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(userInfo)));
    }

    /// <summary>True when <c>DD_REGTEST=1</c>.</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("DD_REGTEST") == "1";

    public static string DefaultUrl => Environment.GetEnvironmentVariable("DD_REGTEST_RPC") ?? "http://127.0.0.1:18443";

    /// <summary>Calls <paramref name="method"/>, against <paramref name="wallet"/> when given. Throws <see cref="RegtestRpcException"/> on an RPC error.</summary>
    public async Task<JsonNode?> CallAsync(string method, string? wallet = null, params object?[] args)
    {
        var body = new JsonObject
        {
            ["jsonrpc"] = "1.0",
            ["id"] = "dd015",
            ["method"] = method,
            ["params"] = JsonSerializer.SerializeToNode(args),
        };
        var url = wallet is null ? _url : $"{_url}/wallet/{wallet}";
        using var response = await _http.PostAsync(url, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        if (json["error"] is JsonNode error && error.GetValueKind() != JsonValueKind.Null)
            throw new RegtestRpcException(method, error["code"]?.GetValue<int>() ?? 0, error["message"]?.GetValue<string>() ?? error.ToJsonString());
        return json["result"];
    }

    public async Task<string[]> GenerateToAddressAsync(int blocks, string address) =>
        (await CallAsync("generatetoaddress", null, blocks, address))!.AsArray().Select(n => n!.GetValue<string>()).ToArray();

    public async Task<int> GetBlockCountAsync() => (await CallAsync("getblockcount"))!.GetValue<int>();

    public async Task<string> SendRawTransactionAsync(string hex) => (await CallAsync("sendrawtransaction", null, hex))!.GetValue<string>();

    /// <summary>Returns the first entry of <c>testmempoolaccept</c>: <c>allowed</c> and, when rejected, <c>reject-reason</c>.</summary>
    public async Task<(bool Allowed, string? RejectReason)> TestMempoolAcceptAsync(string hex)
    {
        var result = (await CallAsync("testmempoolaccept", null, new object?[] { new[] { hex } }))!.AsArray()[0]!;
        return (result["allowed"]!.GetValue<bool>(), result["reject-reason"]?.GetValue<string>());
    }

    public async Task<JsonNode> GetRawTransactionAsync(string txid, bool verbose = true) =>
        (await CallAsync("getrawtransaction", null, txid, verbose))!;

    public async Task<string> GetBlockHashAsync(int height) => (await CallAsync("getblockhash", null, height))!.GetValue<string>();

    public Task InvalidateBlockAsync(string hash) => CallAsync("invalidateblock", null, hash);

    public Task ReconsiderBlockAsync(string hash) => CallAsync("reconsiderblock", null, hash);

    public Task EnableMockOracleAsync(bool enable = true) => CallAsync("enablemockoracle", null, enable);

    /// <summary>Sets the mock oracle price in micro-USD per DGB.</summary>
    public Task SetMockOraclePriceAsync(long priceMicroUsd) => CallAsync("setmockoracleprice", null, priceMicroUsd);

    public async Task<JsonNode> EstimateCollateralAsync(long cents, int lockTier) =>
        (await CallAsync("estimatecollateral", null, cents, lockTier))!;

    public async Task<JsonNode> GetProtectionStatusAsync() => (await CallAsync("getprotectionstatus"))!;

    /// <summary>Creates (or loads) a descriptor wallet on the node; no error if it already exists or is loaded.</summary>
    public async Task EnsureWalletAsync(string name)
    {
        try { await CallAsync("createwallet", null, name); }
        catch (RegtestRpcException)
        {
            try { await CallAsync("loadwallet", null, name); }
            catch (RegtestRpcException) { /* already loaded */ }
        }
    }

    /// <summary>The node wallet's own mint, for setup vaults that don't need this project's builders.</summary>
    public async Task<JsonNode> MintDigiDollarAsync(string wallet, long cents, int lockTier) =>
        (await CallAsync("mintdigidollar", wallet, cents, lockTier))!;

    public async Task<string> GetNewAddressAsync(string wallet, string type = "bech32") =>
        (await CallAsync("getnewaddress", wallet, "", type))!.GetValue<string>();

    public void Dispose() => _http.Dispose();
}

/// <summary>An error answer from the regtest node; <see cref="RpcMessage"/> holds Core's reject reason.</summary>
public sealed class RegtestRpcException(string method, int code, string message)
    : Exception($"{method}: {message} ({code})")
{
    public int Code { get; } = code;

    public string RpcMessage { get; } = message;
}
