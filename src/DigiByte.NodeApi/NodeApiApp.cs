using DigiByte.NodeApi.Console;
using DigiByte.NodeApi.DigiDollar;
using DigiByte.NodeApi.Endpoints;
using DigiByte.NodeApi.Metrics;
using DigiByte.NodeApi.Middleware;
using DigiByte.NodeApi.RpcClient;
using DigiByte.NodeApi.Services;
using DigiByte.Wallet.Services;
using Microsoft.AspNetCore.Rewrite;
using Scalar.AspNetCore;

namespace DigiByte.NodeApi;

/// <summary>
/// Builds the NodeApi app: services, middleware order and routes. <c>Program.cs</c> calls it, and so do the tests,
/// so they run the same pipeline as production. Deployment settings come from configuration, which includes
/// environment variables (for example <c>DIGIBYTE_RPC_USER</c>, <c>NODEAPI_WRITE_KEY</c>).
/// </summary>
public static class NodeApiApp
{
    public static WebApplication Build(WebApplicationBuilder builder)
    {
        string? Setting(string name) => builder.Configuration[name] is { Length: > 0 } v ? v : null;

        // Railway sets PORT env var — bind to it for cloud deployment
        if (Setting("PORT") is { } port)
            builder.WebHost.UseUrls($"http://0.0.0.0:{port}");

        // Configuration — appsettings.json with env var overrides (12-factor)
        var nodeConfig = builder.Configuration.GetSection("DigiByteNode").Get<NodeConfig>() ?? new NodeConfig();
        if (Setting("DIGIBYTE_RPC_USER") is { } rpcUser) nodeConfig.RpcUser = rpcUser;
        if (Setting("DIGIBYTE_RPC_PASSWORD") is { } rpcPass) nodeConfig.RpcPassword = rpcPass;
        if (Setting("DIGIBYTE_HOST") is { } host) nodeConfig.Host = host;
        if (Setting("DIGIBYTE_TESTNET") is { } testnet)
            nodeConfig.IsTestnet = testnet.Equals("true", StringComparison.OrdinalIgnoreCase);

        if (NodeConfigValidator.Validate(nodeConfig, builder.Environment.IsProduction()) is { } configError)
            throw new InvalidOperationException(configError);

        builder.Services.AddSingleton(nodeConfig);

        // DigiDollar configuration + env var overrides
        var ddConfig = builder.Configuration.GetSection("DigiDollar").Get<DigiDollarConfig>() ?? new DigiDollarConfig();
        if (Setting("DIGIDOLLAR_ENABLED") is { } ddEnabled)
            ddConfig.Enabled = ddEnabled.Equals("true", StringComparison.OrdinalIgnoreCase);
        if (Setting("DIGIDOLLAR_WALLET") is { } ddWallet) ddConfig.WalletName = ddWallet;
        if (Setting("NODEAPI_WRITE_KEY") is { } writeKey) ddConfig.WriteKey = writeKey;
        if (Setting("NODEAPI_WALLET_ORIGINS") is { } walletOrigins)
            ddConfig.WalletOrigins = walletOrigins.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (Setting("NODEAPI_METRICS_DB") is { } metricsDb) ddConfig.MetricsDbPath = metricsDb;
        if (Setting("DIGIDOLLAR_INDEX_DB") is { } ddIndexDb) ddConfig.IndexDbPath = ddIndexDb;
        builder.Services.AddSingleton(ddConfig);

        // DigiDollar output index (wallet-facing, address-scoped reads): SQLite store + mempool overlay + RPC chain source.
        // Only the indexer service touches the store, and only when DigiDollar is enabled.
        var ddNetwork = nodeConfig.IsTestnet ? DigiByte.Crypto.Networks.DigiByteNetwork.Testnet : DigiByte.Crypto.Networks.DigiByteNetwork.Mainnet;
        builder.Services.AddSingleton<IDdChainSource, RpcDdChainSource>();
        builder.Services.AddSingleton<DdIndexStatus>();
        builder.Services.AddSingleton(new DdMempoolOverlay(ddNetwork));
        builder.Services.AddSingleton(sp =>
        {
            var cfg = sp.GetRequiredService<DigiDollarConfig>();
            if (!cfg.Enabled) return DdIndexStore.InMemory();
            var dir = Path.GetDirectoryName(Path.GetFullPath(cfg.IndexDbPath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            return new DdIndexStore($"Data Source={cfg.IndexDbPath}");
        });
        builder.Services.AddSingleton<IDdIndex, DdIndex>();
        builder.Services.AddHostedService<DdOutputIndexerService>();

        // Coin listings for /api/address: tracked addresses are kept current block by block, so a request doesn't walk
        // the whole UTXO set (scantxoutset) every time. Testnet nodes also take regtest addresses.
        builder.Services.AddSingleton(sp => new DigiByte.NodeApi.Coins.CoinIndex(
            sp.GetRequiredService<IDdChainSource>(),
            (addresses, ct) => DigiByte.NodeApi.Coins.CoinScanRpc.ScanAsync(sp.GetRequiredService<DigiByteRpcClient>(), addresses),
            nodeConfig.IsTestnet
                ? [DigiByte.Crypto.Networks.DigiByteNetwork.Testnet, DigiByte.Crypto.Networks.DigiByteNetwork.Regtest]
                : [DigiByte.Crypto.Networks.DigiByteNetwork.Mainnet],
            logger: sp.GetRequiredService<ILogger<DigiByte.NodeApi.Coins.CoinIndex>>()));
        builder.Services.AddHostedService<DigiByte.NodeApi.Coins.CoinIndexFollower>();

        // Anonymous aggregate usage counters (research R17): per-day counts only, no identifiers.
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<MetricsRateLimiter>();
        builder.Services.AddSingleton(sp =>
        {
            var cfg = sp.GetRequiredService<DigiDollarConfig>();
            var dir = Path.GetDirectoryName(Path.GetFullPath(cfg.MetricsDbPath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            return new MetricsStore($"Data Source={cfg.MetricsDbPath}");
        });

        // RPC client
        builder.Services.AddHttpClient<DigiByteRpcClient>();
        builder.Services.AddSingleton<DigiByteRpcClient>();

        // Health model for /api/health. DGB_RECOMMENDED_VERSION (optional) is the node version this deployment expects.
        var recommendedVersion = Setting("DGB_RECOMMENDED_VERSION");
        builder.Services.AddSingleton(sp =>
        {
            var rpc = sp.GetRequiredService<DigiByteRpcClient>();
            return new NodeHealthService(
                method => rpc.CallAsync<System.Text.Json.JsonElement>(method),
                recommendedVersion);
        });

        // Shared status reading for the status page (specs/038, research R2). NODEAPI_ORACLE_STALE_SECONDS: default 1800.
        var oracleStaleSeconds = int.TryParse(Setting("NODEAPI_ORACLE_STALE_SECONDS"), out var stale) && stale > 0
            ? stale
            : NodeStatusService.DefaultOracleStaleSeconds;
        builder.Services.AddSingleton(sp =>
        {
            var rpc = sp.GetRequiredService<DigiByteRpcClient>();
            var health = sp.GetRequiredService<NodeHealthService>();
            return new NodeStatusService(
                (method, args) => rpc.CallAsync<System.Text.Json.JsonElement>(method, args),
                health.GetAsync,
                sp.GetRequiredService<NodeConfig>().IsTestnet,
                sp.GetRequiredService<DigiDollarConfig>().Enabled,
                sp.GetRequiredService<DdIndexStatus>(),
                sp.GetRequiredService<TimeProvider>(),
                oracleStaleSeconds,
                // The last reading from before a restart, next to the metrics database (on the data volume in Docker).
                store: new LastStatusStore(
                    Path.Combine(Path.GetDirectoryName(Path.GetFullPath(sp.GetRequiredService<DigiDollarConfig>().MetricsDbPath)) ?? ".", "last-status.json"),
                    sp.GetRequiredService<ILogger<LastStatusStore>>()));
        });

        // The last day of that reading for the status page's small lines, one point every 5 minutes, next to the metrics database.
        builder.Services.AddSingleton(sp => new StatusHistory(
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(sp.GetRequiredService<DigiDollarConfig>().MetricsDbPath)) ?? ".", "status-history.json"),
            sp.GetRequiredService<ILogger<StatusHistory>>()));
        builder.Services.AddHostedService<StatusHistoryRecorder>();

        // Smaller pages and public readings on the wire (see CompressedPaths).
        builder.Services.AddResponseCompression(o =>
        {
            o.EnableForHttps = true;
            o.MimeTypes = CompressedPaths.MimeTypes;
        });
        builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Optimal);
        builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Optimal);

        // Console traffic limit (specs/038, FR-022): its own window, separate from the usage counters'.
        builder.Services.AddSingleton(new ConsoleRateLimiter(new MetricsRateLimiter(ConsoleGuard.RequestsPerMinute)));

        // IBlockchainService implementation via RPC
        builder.Services.AddSingleton<NodeBlockchainService>();
        builder.Services.AddSingleton<IBlockchainService>(sp => sp.GetRequiredService<NodeBlockchainService>());

        // DigiDollar fee reserve monitor (BackgroundService — no-ops when DD disabled)
        builder.Services.AddHostedService<DdFeeReserveMonitor>();

        // OpenAPI: served in every environment for the test console, with access/effect tags per operation (specs/038, R3).
        builder.Services.AddOpenApi(o => o.AddOperationTransformer<NodeApiOperationTransformer>());

        // CORS
        builder.Services.AddCors(options =>
        {
            options.AddPolicy("AllowAll", policy =>
                policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
            // Wallet-scoped DigiDollar routes (DigiPay only, server to server): no origin is allowed, so a
            // browser on any origin (including the wallet's) cannot read or call them cross-origin.
            options.AddPolicy("DdWalletScoped", policy => policy.SetIsOriginAllowed(_ => false));
            // Usage counters answer the wallet's own origin only (configured via DigiDollar:WalletOrigins / NODEAPI_WALLET_ORIGINS).
            options.AddMetricsCorsPolicy(ddConfig.WalletOrigins);
        });

        var app = builder.Build();

        // The visitor's address, as the node-proxy saw it, when the request came over the tailnet (specs/038, R6).
        app.UseMiddleware<VisitorAddress>();

        // Before anything that writes an answer, and only for the paths it lists.
        app.UseWhen(http => HttpMethods.IsGet(http.Request.Method) && CompressedPaths.Match(http.Request.Path), branch => branch.UseResponseCompression());

        app.MapOpenApi();
        if (app.Environment.IsDevelopment())
        {
            app.MapScalarApiReference(options =>
            {
                options.Title = "DigiByte Node API";
                options.Theme = ScalarTheme.BluePlanet;
                options.DefaultHttpClient = new(ScalarTarget.CSharp, ScalarClient.HttpClient);
                options.Favicon = "https://dgbwallet.app/favicon.svg";
            });
        }

        // Status page (/), vaults (/vaults) and test console (/console): self-hosted static files with a strict CSP (specs/038, R1, R8).
        app.UseMiddleware<NotFoundPage>();
        app.UseMiddleware<PageSecurityHeaders>();
        app.UseRewriter(new RewriteOptions()
            .AddRewrite("^console/?$", "console.html", skipRemainingRules: true)
            .AddRewrite("^vaults/?$", "vaults.html", skipRemainingRules: true)
            .AddRewrite(PageSecurityHeaders.VaultPagePattern, "vaults.html", skipRemainingRules: true));
        app.UseDefaultFiles();
        app.UseStaticFiles();

        app.UseCors("AllowAll");

        // Console requests (X-NodeApi-Console): 30 a minute per visitor, and nothing that changes state (specs/038, FR-016, FR-022).
        // Runs before the key gates so a valid key can never make the console change anything.
        app.UseMiddleware<ConsoleGuard>();

        // Guard wallet-scoped DigiDollar routes (GET and POST) with X-NodeApi-Key; fails closed if unset (outside Development).
        app.UseMiddleware<WriteKeyAuthMiddleware>();

        // Node-control, key, wallet, mining and other costly routes need the same key outside Development (see OperatorRouteGate).
        app.UseMiddleware<OperatorRouteGate>();

        // Global RPC error handler
        app.Use(async (context, next) =>
        {
            try
            {
                await next();
            }
            catch (RpcException ex)
            {
                context.Response.StatusCode = ex.Code == -1 ? 503 : 400;
                await context.Response.WriteAsJsonAsync(new { error = ex.Message, code = ex.Code });
            }
        });

        // ===== Tier 1 Endpoints =====
        app.MapGroup("/api/blockchain").MapBlockchainEndpoints().WithTags("Blockchain");
        app.MapGroup("/api/address").MapAddressEndpoints().WithTags("Address");
        app.MapGroup("/api/tx").MapTransactionEndpoints().WithTags("Transaction");
        app.MapGroup("/api/wallet").MapWalletEndpoints().WithTags("Wallet");
        app.MapGroup("/api/network").MapNetworkEndpoints().WithTags("Network");
        app.MapGroup("/api/faucet").MapFaucetEndpoints().WithTags("Faucet");

        // ===== Tier 2 Endpoints =====
        app.MapGroup("/api/mining").MapMiningEndpoints().WithTags("Mining");
        app.MapGroup("/api/keys").MapKeyEndpoints().WithTags("Key Management");
        app.MapGroup("/api/psbt").MapPsbtEndpoints().WithTags("PSBT");
        app.MapGroup("/api/descriptor").MapDescriptorEndpoints().WithTags("Descriptors");
        app.MapGroup("/api/util").MapUtilityEndpoints().WithTags("Utility");

        // ===== Anonymous usage counters (SC-005) =====
        app.MapGroup("/api/metrics").MapMetricsEndpoints().WithTags("Metrics");

        // ===== DigiDollar Endpoints (feature-flagged via DigiDollarConfig.Enabled) =====
        app.MapGroup("/api/digidollar").MapDigiDollarEndpoints().WithTags("DigiDollar");

        // Health check (contract: specs/004-railway-digibyte-node/contracts/nodeapi-health.md).
        // 200 while the node is starting, syncing or ok; 503 only when the node cannot be reached.
        app.MapGet("/api/health", async (NodeHealthService health) =>
        {
            var h = await health.GetAsync();
            return Results.Json(new
            {
                status = h.Status,
                network = nodeConfig.IsTestnet ? "testnet" : "mainnet",
                nodeVersion = h.NodeVersion,
                blocks = h.Blocks,
                headers = h.Headers,
                lag = h.Lag,
                peers = h.Peers,
                txindex = h.Txindex,
                recommendedVersion = h.RecommendedVersion,
                versionOk = h.VersionOk,
                timestamp = DateTime.UtcNow,
                commit = BuildInfo.Commit,
            }, statusCode: h.HttpStatus);
        }).WithName("HealthCheck").WithTags("System").WithSummary("Node health for platform checks and the wallet");

        // Shared status reading for the status page (contract: specs/038-nodeapi-status-console/contracts/status-endpoint.md).
        app.MapGroup("/api").MapStatusEndpoints();

        return app;
    }
}
