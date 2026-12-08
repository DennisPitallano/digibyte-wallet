using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace DigiByte.NodeApi.RpcClient;

/// <summary>
/// Generic JSON-RPC 1.0 client for communicating with digibyted.
/// All 87 RPC methods go through CallAsync{T}.
/// </summary>
public class DigiByteRpcClient
{
    private readonly HttpClient _http;
    private readonly NodeConfig _config;
    private readonly ILogger<DigiByteRpcClient> _logger;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public DigiByteRpcClient(HttpClient http, NodeConfig config, ILogger<DigiByteRpcClient> logger)
    {
        _http = http;
        _config = config;
        _logger = logger;

        // Set base address and auth header
        _http.BaseAddress = new Uri(config.RpcUrl);
        var auth = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{config.RpcUser}:{config.RpcPassword}"));
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", auth);
        _http.Timeout = TimeSpan.FromMinutes(5); // Mining can take a while
    }

    /// <summary>
    /// Core runs one <c>scantxoutset</c> at a time and answers a second with "Scan already in progress". Every address read
    /// (balances, UTXOs, descriptors) starts one, so parallel callers would fail: starts wait their turn here, one per process.
    /// Abort and status are never held back, so an abort can still reach a running scan.
    /// </summary>
    private static readonly SemaphoreSlim ScanGate = new(1, 1);

    /// <summary>When a scan started outside this process (another API instance, the CLI) is still running: wait and try again.</summary>
    internal static TimeSpan ScanBusyRetryDelay { get; set; } = TimeSpan.FromMilliseconds(250);

    internal const int ScanBusyRetries = 20;

    /// <summary>
    /// Call any RPC method and deserialize the result. A <c>scantxoutset start</c> waits for any other in this process, and
    /// retries for a few seconds if the node is busy with one started elsewhere.
    /// </summary>
    public async Task<T> CallAsync<T>(string method, params object?[] args)
    {
        if (!IsScanStart(method, args)) return await SendAsync<T>(method, args);

        await ScanGate.WaitAsync();
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                try { return await SendAsync<T>(method, args); }
                catch (RpcException ex) when (attempt < ScanBusyRetries && IsScanBusy(ex))
                {
                    _logger.LogDebug("scantxoutset busy with a scan started elsewhere; retrying ({Attempt})", attempt + 1);
                    await Task.Delay(ScanBusyRetryDelay);
                }
            }
        }
        finally
        {
            ScanGate.Release();
        }
    }

    internal static bool IsScanStart(string method, object?[] args) =>
        method == "scantxoutset" && args.Length > 0 && args[0] is string action && action == "start";

    internal static bool IsScanBusy(RpcException ex) =>
        ex.Message.Contains("Scan already in progress", StringComparison.OrdinalIgnoreCase);

    private async Task<T> SendAsync<T>(string method, object?[] args)
    {
        var request = new RpcRequest
        {
            Method = method,
            Params = args.Where(a => a != null).ToArray()
        };

        var json = JsonSerializer.Serialize(request, JsonOpts);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        _logger.LogDebug("RPC → {Method}({Args})", method, string.Join(", ", args.Select(a => a?.ToString() ?? "null")));

        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsync("", content);
        }
        catch (HttpRequestException ex)
        {
            // The message reaches API clients, so it names no host or port; the details go to the server log.
            _logger.LogWarning(ex, "Cannot connect to DigiByte node at {Url} for {Method}", _config.RpcUrl, method);
            throw new RpcException(-1, "Cannot connect to the DigiByte node");
        }
        catch (TaskCanceledException)
        {
            throw new RpcException(-1, $"RPC request to {method} timed out");
        }

        var responseBody = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode && string.IsNullOrEmpty(responseBody))
        {
            throw new RpcException((int)response.StatusCode,
                $"HTTP {(int)response.StatusCode} from node: {response.ReasonPhrase}");
        }

        var rpcResponse = JsonSerializer.Deserialize<RpcResponse<T>>(responseBody, JsonOpts);

        if (rpcResponse?.Error != null)
        {
            throw new RpcException(rpcResponse.Error.Code, rpcResponse.Error.Message);
        }

        return rpcResponse!.Result!;
    }

    /// <summary>
    /// Call an RPC method that returns no meaningful result (e.g., stop, ping).
    /// </summary>
    public async Task CallVoidAsync(string method, params object?[] args)
    {
        await CallAsync<object?>(method, args);
    }

    /// <summary>
    /// Call an RPC method scoped to a specific loaded wallet on the node.
    /// Required for DigiDollar RPCs (getdigidollaraddress, mintdigidollar, etc.)
    /// which operate on wallet-local state. Routes the POST to /wallet/{walletName}.
    /// </summary>
    public async Task<T> CallWalletAsync<T>(string walletName, string method, params object?[] args)
    {
        if (string.IsNullOrWhiteSpace(walletName))
            throw new ArgumentException("Wallet name is required for wallet-scoped RPC.", nameof(walletName));

        var request = new RpcRequest
        {
            Method = method,
            Params = args.Where(a => a != null).ToArray()
        };

        var json = JsonSerializer.Serialize(request, JsonOpts);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var walletPath = $"wallet/{Uri.EscapeDataString(walletName)}";

        _logger.LogDebug("RPC → [{Wallet}] {Method}({Args})", walletName, method,
            string.Join(", ", args.Select(a => a?.ToString() ?? "null")));

        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsync(walletPath, content);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Cannot connect to DigiByte node at {Url}{Path} for {Method}", _config.RpcUrl, walletPath, method);
            throw new RpcException(-1, "Cannot connect to the DigiByte node");
        }
        catch (TaskCanceledException)
        {
            throw new RpcException(-1, $"RPC request to {method} on wallet '{walletName}' timed out");
        }

        var responseBody = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode && string.IsNullOrEmpty(responseBody))
        {
            throw new RpcException((int)response.StatusCode,
                $"HTTP {(int)response.StatusCode} from node: {response.ReasonPhrase}");
        }

        var rpcResponse = JsonSerializer.Deserialize<RpcResponse<T>>(responseBody, JsonOpts);

        if (rpcResponse?.Error != null)
        {
            throw new RpcException(rpcResponse.Error.Code, rpcResponse.Error.Message);
        }

        return rpcResponse!.Result!;
    }

    /// <summary>
    /// Call an RPC method and return the raw JSON string.
    /// </summary>
    public async Task<string> CallRawAsync(string method, params object?[] args)
    {
        var request = new RpcRequest
        {
            Method = method,
            Params = args.Where(a => a != null).ToArray()
        };

        var json = JsonSerializer.Serialize(request, JsonOpts);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var response = await _http.PostAsync("", content);
        return await response.Content.ReadAsStringAsync();
    }

    /// <summary>
    /// Check if the node is reachable.
    /// </summary>
    public async Task<bool> IsConnectedAsync()
    {
        try
        {
            await CallAsync<int>("getblockcount");
            return true;
        }
        catch
        {
            return false;
        }
    }
}
