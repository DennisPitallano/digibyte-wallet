using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DigiByte.NodeApi.Tests;

/// <summary>
/// A stand-in DigiByte node for tests: answers JSON-RPC with canned results per method and counts every call,
/// so a test can prove a refused request never reached the node (specs/038, research R10).
/// Unknown methods answer RPC error -32601.
/// </summary>
public sealed class StubRpcServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    public ConcurrentDictionary<string, int> Calls { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Canned results by method. Set a value to a <see cref="StubRpcError"/> to answer with an RPC error.</summary>
    public ConcurrentDictionary<string, object?> Results { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int Port { get; private set; }

    public int CallsTo(string method) => Calls.GetValueOrDefault(method);
    public int TotalCalls => Calls.Values.Sum();

    private StubRpcServer(WebApplication app) => _app = app;

    public static async Task<StubRpcServer> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        var stub = new StubRpcServer(app);
        stub.UseHealthyDefaults();

        // Wallet-scoped calls go to /wallet/{name}; the stub answers them from the same table.
        // The answer is executed here: a lambda returning Task<IResult> would bind as a RequestDelegate and drop it.
        app.MapPost("/wallet/{name}", async (HttpContext http) => await (await Answer(stub, http)).ExecuteAsync(http));
        app.MapPost("/", async (HttpContext http) => await (await Answer(stub, http)).ExecuteAsync(http));

        await app.StartAsync();
        var url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        stub.Port = new Uri(url).Port;
        return stub;
    }

    private static async Task<IResult> Answer(StubRpcServer stub, HttpContext http)
    {
        {
            using var doc = await JsonDocument.ParseAsync(http.Request.Body);
            var method = doc.RootElement.GetProperty("method").GetString() ?? "";
            stub.Calls.AddOrUpdate(method, 1, (_, n) => n + 1);

            if (!stub.Results.TryGetValue(method, out var result))
                return Microsoft.AspNetCore.Http.Results.Json(new { result = (object?)null, error = new { code = -32601, message = "Method not found" }, id = "1" });
            if (result is StubRpcError err)
                return Microsoft.AspNetCore.Http.Results.Json(new { result = (object?)null, error = new { code = err.Code, message = err.Message }, id = "1" });
            if (result is StubRpcHang hang)
            {
                await Task.Delay(hang.For);
                return Microsoft.AspNetCore.Http.Results.Json(new { result = (object?)null, error = new { code = -1, message = "hung" }, id = "1" });
            }
            return Microsoft.AspNetCore.Http.Results.Json(new { result, error = (object?)null, id = "1" });
        }
    }

    /// <summary>A current mainnet node: 100 blocks, 100 headers, 8 peers, txindex ready, 5 in the mempool.</summary>
    public void UseHealthyDefaults()
    {
        Results["getblockchaininfo"] = new { blocks = 100, headers = 100, initialblockdownload = false, size_on_disk = 48318382080L, pruned = false };
        Results["getnetworkinfo"] = new { connections = 8, subversion = "/DigiByte:9.26.0/" };
        Results["getindexinfo"] = new { txindex = new { synced = true } };
        Results["getbestblockhash"] = "00000000000000000000000000000000000000000000000000000000000000aa";
        Results["getblockheader"] = new { time = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 30 };
        Results["getmempoolinfo"] = new { size = 5 };
        Results["getblockcount"] = 100;
        Results["getconnectioncount"] = 8;
        Results["getpeerinfo"] = new[] { new { addr = "203.0.113.50:12024" } };
        Results["stop"] = "DigiByte server stopping";
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

public sealed record StubRpcError(int Code, string Message);
public sealed record StubRpcHang(TimeSpan For);

/// <summary>
/// The real NodeApi pipeline (<see cref="NodeApiApp.Build"/>) on a random port, pointed at a <see cref="StubRpcServer"/>,
/// serving the real <c>wwwroot</c>. Production by default. Requests may carry <c>X-Test-Peer</c> to choose the
/// connection's peer address (for <c>VisitorAddress</c> tests); without it the peer is loopback.
/// </summary>
public sealed class NodeApiTestHost : IAsyncDisposable
{
    public const string OperatorKey = "test-operator-key";
    public const string TestPeerHeader = "X-Test-Peer";

    public required WebApplication App { get; init; }
    public required HttpClient Http { get; init; }
    public required StubRpcServer Node { get; init; }
    private string? _metricsDb;

    public static string NodeApiProjectDir { get; } = FindProjectDir();

    public static async Task<NodeApiTestHost> StartAsync(
        string? writeKey = OperatorKey,
        string environment = "Production",
        bool digiDollar = false,
        IDictionary<string, string?>? settings = null)
    {
        var node = await StubRpcServer.StartAsync();
        var metricsDb = Path.Combine(Path.GetTempPath(), $"nodeapi-test-metrics-{Guid.NewGuid():N}.db");

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environment,
            ContentRootPath = NodeApiProjectDir,
            WebRootPath = Path.Combine(NodeApiProjectDir, "wwwroot"),
            ApplicationName = typeof(NodeApiApp).Assembly.GetName().Name,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        var config = new Dictionary<string, string?>
        {
            ["PORT"] = null,
            ["DigiByteNode:Host"] = "127.0.0.1",
            ["DigiByteNode:MainnetPort"] = node.Port.ToString(),
            ["DigiByteNode:IsTestnet"] = "false",
            ["DIGIBYTE_HOST"] = "127.0.0.1",
            ["DIGIBYTE_TESTNET"] = "false",
            ["DIGIBYTE_RPC_USER"] = "test-rpc-user",
            ["DIGIBYTE_RPC_PASSWORD"] = "test-rpc-password",
            ["NODEAPI_WRITE_KEY"] = writeKey,
            ["DigiDollar:WriteKey"] = writeKey,
            ["DIGIDOLLAR_ENABLED"] = digiDollar ? "true" : "false",
            ["DIGIDOLLAR_WALLET"] = digiDollar ? "dd-test-wallet-name" : "",
            ["NODEAPI_METRICS_DB"] = metricsDb,
            ["DIGIDOLLAR_INDEX_DB"] = Path.Combine(Path.GetTempPath(), $"nodeapi-test-dd-{Guid.NewGuid():N}.db"),
        };
        if (settings is not null)
            foreach (var (k, v) in settings) config[k] = v;
        builder.Configuration.AddInMemoryCollection(config);
        builder.Services.AddSingleton<IStartupFilter, TestPeerStartupFilter>();

        var app = NodeApiApp.Build(builder);
        await app.StartAsync();

        var url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new NodeApiTestHost
        {
            App = app,
            Http = new HttpClient { BaseAddress = new Uri(url) },
            Node = node,
            _metricsDb = metricsDb,
        };
    }

    public Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, string? body = null, bool console = false, string? key = null,
        string? peer = null, string? visitorIp = null)
    {
        var req = new HttpRequestMessage(method, path);
        if (body is not null) req.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        if (console) req.Headers.Add("X-NodeApi-Console", "1");
        if (key is not null) req.Headers.Add("X-NodeApi-Key", key);
        if (peer is not null) req.Headers.Add(TestPeerHeader, peer);
        if (visitorIp is not null) req.Headers.Add("X-Visitor-IP", visitorIp);
        return Http.SendAsync(req);
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await App.StopAsync();
        await App.DisposeAsync();
        await Node.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (_metricsDb is not null) File.Delete(_metricsDb); } catch (IOException) { }
    }

    private static string FindProjectDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "DigiByte.NodeApi");
            if (File.Exists(Path.Combine(candidate, "DigiByte.NodeApi.csproj"))) return candidate;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Could not find src/DigiByte.NodeApi from the test output folder.");
    }

    /// <summary>Lets a test pick the connection's peer address with X-Test-Peer; runs before the app's own middleware.</summary>
    private sealed class TestPeerStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, nextMw) =>
            {
                if (ctx.Request.Headers[TestPeerHeader].ToString() is { Length: > 0 } peer && IPAddress.TryParse(peer, out var ip))
                    ctx.Connection.RemoteIpAddress = ip;
                return nextMw(ctx);
            });
            next(app);
        };
    }
}
