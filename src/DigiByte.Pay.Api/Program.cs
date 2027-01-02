using DigiByte.Server.Shared;
using DigiByte.Pay.Api.Auth;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Endpoints;
using DigiByte.Pay.Api.Hubs;
using DigiByte.Pay.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Railway sets PORT; mirror the wallet's convention.
var port = Environment.GetEnvironmentVariable("PORT");
if (port is not null)
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

// OpenAPI — customise document info + register a Bearer security scheme
// so Scalar shows a proper title/description and an Authorize button that
// injects Authorization: Bearer {prefix}_{secret} on every authenticated
// endpoint. The sandbox and public groups opt out via a per-operation
// transformer so their lock icons don't show up.
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info = new OpenApiInfo
        {
            Title = "DigiPay API",
            Version = "v1",
            Description =
                "REST API for DigiByte payments. Merchants register once, create checkout sessions " +
                "per customer, and receive webhook notifications when payment state changes.\n\n" +
                "**Auth.** Every endpoint outside `public/*` and `test/*` expects " +
                "`Authorization: Bearer {prefix}_{secret}` where `{prefix}` is `dgp_` (long-lived " +
                "API key) or `dps_` (browser session token). Only SHA-256 hashes are stored " +
                "server-side — secrets are shown once on creation.",
            Contact = new OpenApiContact
            {
                Name = "DigiByte Pay",
                Url = new Uri("https://pay.dgbwallet.app"),
            },
            License = new OpenApiLicense
            {
                Name = "MIT",
                Url = new Uri("https://github.com/DennisPitallano/digibyte-wallet/blob/main/LICENSE"),
            },
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "dgp_… or dps_…",
            Description = "API key (dgp_…) for server-side integrations, or session token (dps_…) minted by Digi-ID sign-in.",
        };

        // Apply Bearer as the default requirement; public/sandbox endpoints
        // clear it below in the operation transformer.
        document.Security ??= new List<OpenApiSecurityRequirement>();
        document.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", document, null)] = new List<string>(),
        });
        return Task.CompletedTask;
    });
    options.AddOperationTransformer((operation, context, _) =>
    {
        var path = context.Description.RelativePath ?? string.Empty;
        var isUnauth = path.StartsWith("v1/pay/public", StringComparison.Ordinal)
            || path.StartsWith("v1/pay/test", StringComparison.Ordinal)
            || path == "v1/pay/merchants";

        // These endpoints are documented as unauthenticated — Register (self-
        // serve account creation), Public stats, and the Sandbox.
        if (isUnauth)
        {
            operation.Security = new List<OpenApiSecurityRequirement>();
        }

        // Canonical error responses. Every endpoint can 400 on malformed input;
        // authenticated endpoints can also 401 (bad key) and 404 (resource
        // belongs to a different merchant → we return 404 over 403 to avoid
        // leaking existence). Spelled out here so Scalar shows them without
        // having to decorate every individual endpoint.
        operation.Responses ??= new OpenApiResponses();
        if (!operation.Responses.ContainsKey("400"))
            operation.Responses["400"] = new OpenApiResponse { Description = "Bad request — validation failed or malformed input." };
        if (!isUnauth)
        {
            if (!operation.Responses.ContainsKey("401"))
                operation.Responses["401"] = new OpenApiResponse { Description = "Missing or invalid Bearer token." };
            if (!operation.Responses.ContainsKey("404"))
                operation.Responses["404"] = new OpenApiResponse { Description = "Resource not found (or not owned by the authenticated merchant)." };
        }
        // Sandbox is rate-limited per IP; call that out in the doc.
        if (path.StartsWith("v1/pay/test", StringComparison.Ordinal)
            && !operation.Responses.ContainsKey("429"))
        {
            operation.Responses["429"] = new OpenApiResponse { Description = "Rate limit exceeded — sandbox is capped at 20 requests/minute per IP." };
        }
        return Task.CompletedTask;
    });
});
// Every DateTime goes out as UTC with a "Z" (SQLite returns values without a kind; see UtcDateTimeConverter).
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new DigiByte.Pay.Api.UtcDateTimeConverter()));
builder.Services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new DigiByte.Pay.Api.UtcDateTimeConverter()));
builder.Services.AddMemoryCache();

// Rate limiter — layered policies keyed to the threat model:
//   sandbox       (20/min  per IP)    — unauthenticated demo/test endpoints, prevents
//                                       DB-growth drive-bys from the public embed.
//   auth          (10/min  per IP)    — Digi-ID challenge/verify; slow online guessing.
//   register      ( 5/hour per client)    — self-serve merchant signup; caps account spam.
//   claim         (20/min  per IP)    — POS pair-code claim; 6-char codes expire in 5min
//                                       but we still want to blunt sustained guessing.
//   authenticated (120/min per token) — merchant-authed endpoints. Partitioned by the
//                                       Bearer token's non-secret prefix so a single
//                                       leaked key can't be used to hammer the API
//                                       without throttling. Allows enough headroom for
//                                       a busy POS / dashboard session (multiple polls
//                                       per second on session detail).
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    static System.Threading.RateLimiting.RateLimitPartition<string> PerIp(
        HttpContext ctx, int permit, TimeSpan window)
    {
        var key = DigiByte.Pay.Api.Auth.TrustedClient.AddressOf(ctx);
        return System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            key,
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = permit,
                Window = window,
                QueueLimit = 0,
            });
    }
    static System.Threading.RateLimiting.RateLimitPartition<string> PerToken(
        HttpContext ctx, int permit, TimeSpan window)
    {
        // Partition by the *prefix* portion of the Bearer token (e.g. "dgp_abcdef1234"),
        // never the full secret. Falls back to per-IP when no Authorization header is
        // present so unauthenticated callers still get a reasonable cap.
        var auth = ctx.Request.Headers.Authorization.ToString();
        string key;
        if (!string.IsNullOrWhiteSpace(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var token = auth["Bearer ".Length..].Trim();
            var firstUs = token.IndexOf('_');
            var secondUs = firstUs >= 0 ? token.IndexOf('_', firstUs + 1) : -1;
            key = secondUs > 0 ? "token:" + token[..secondUs] : "token:" + token;
        }
        else
        {
            key = "ip:" + DigiByte.Server.Shared.ClientAddress.Of(ctx);
        }
        return System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            key,
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = permit,
                Window = window,
                QueueLimit = 0,
            });
    }
    options.AddPolicy("sandbox",       ctx => PerIp(ctx, 20, TimeSpan.FromMinutes(1)));
    options.AddPolicy("auth",          ctx => PerIp(ctx, 10, TimeSpan.FromMinutes(1)));
    // The sign-in page asks "signed yet?" every second while it waits. Counting those under "auth" ran out of the 10 a
    // minute after a few seconds, so an approved sign-in sat unanswered until the minute reset (30 s or more). And
    // Pay.Web asks from its own server, so every merchant signing in shared one budget. The nonce is an unguessable
    // one-time secret, so each challenge gets its own allowance instead; creating challenges stays under "auth".
    options.AddPolicy("auth-poll",     ctx => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        "poll:" + ctx.Request.Path.Value,
        _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // 5 merchant registrations per hour per client (specs/008-security-hardening, T030); RateLimits:RegisterPerHour lets tests widen it.
    options.AddPolicy("register",      ctx => PerIp(ctx, ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue("RateLimits:RegisterPerHour", 5), TimeSpan.FromHours(1)));
    options.AddPolicy("claim",         ctx => PerIp(ctx, 20, TimeSpan.FromMinutes(1)));
    // Anonymous checkout and tip-page calls that may create a DD address or read donation options (specs/033).
    options.AddPolicy("checkout-option", ctx => PerIp(ctx, 30, TimeSpan.FromMinutes(1)));
    // The public merchant map (specs/048). Pay.Web keeps the list for a minute, so visitors mostly count for opened cards.
    options.AddPolicy(MapPublicEndpoints.ReadLimit,   ctx => PerIp(ctx, 120, TimeSpan.FromMinutes(1)));
    // A list can show many logos at once.
    options.AddPolicy(MapPublicEndpoints.PictureLimit, ctx => PerIp(ctx, 600, TimeSpan.FromMinutes(1)));
    options.AddPolicy(MapPublicEndpoints.SearchLimit, ctx => PerIp(ctx, 60, TimeSpan.FromMinutes(1)));
    options.AddPolicy("authenticated", ctx => PerToken(ctx, 120, TimeSpan.FromMinutes(1)));
});

// Database provider:
//   - DigiPay:ConnectionString (Postgres)  — production / deploy target
//   - DigiPay:DbPath (SQLite file)         — dev convenience when Postgres
//     isn't available locally
// Provider chosen by whether the value looks like a connection string.
var pgConnectionString = builder.Configuration["DigiPay:ConnectionString"]
    ?? Environment.GetEnvironmentVariable("DATABASE_URL");
builder.Services.AddDbContext<DigiPayDbContext>(opt =>
{
    if (!string.IsNullOrWhiteSpace(pgConnectionString))
    {
        opt.UseNpgsql(NormalisePostgresUrl(pgConnectionString));
    }
    else
    {
        var sqlitePath = builder.Configuration["DigiPay:DbPath"] ?? "digipay.db";
        // No pooling: when several requests open a connection at once, the driver's pool can give one connection to two of
        // them (SqliteConnectionInternal.Activate against ReclaimLeakedConnections), which fails with SQLite error 5.
        opt.UseSqlite($"Data Source={sqlitePath};Pooling=False");
    }
});

// Railway & many PaaS expose Postgres as a URL (postgres://user:pass@host:port/db)
// but Npgsql expects key=value form. Translate on the fly when needed.
static string NormalisePostgresUrl(string value)
{
    if (!value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
        && !value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        return value;
    var uri = new Uri(value);
    var userInfo = uri.UserInfo.Split(':', 2);
    var db = uri.AbsolutePath.TrimStart('/');
    var sslMode = uri.Query.Contains("sslmode=", StringComparison.OrdinalIgnoreCase) ? "" : "SSL Mode=Require;Trust Server Certificate=true;";
    return $"Host={uri.Host};Port={(uri.Port > 0 ? uri.Port : 5432)};Database={db};Username={Uri.UnescapeDataString(userInfo[0])};Password={Uri.UnescapeDataString(userInfo.Length > 1 ? userInfo[1] : "")};{sslMode}";
}

builder.Services.AddHttpClient("DigiPayChain", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd("DigiPay/0.1");
    client.Timeout = TimeSpan.FromSeconds(15);
});
// Webhook receivers are merchant-supplied URLs: no redirects, no private/loopback/metadata addresses (checked on the connected socket),
// allowed ports only (specs/008-security-hardening, DGB-03). Outbound:AllowLoopback is a development-only switch and defaults to false.
builder.Services.Configure<DigiByte.Server.Shared.OutboundOptions>(builder.Configuration.GetSection(DigiByte.Server.Shared.OutboundOptions.SectionName));
builder.Services.AddGuardedHttpClient("DigiPayWebhook", DigiByte.Server.Shared.OutboundUrlPolicy.Webhook(builder.Configuration.GetValue<bool>("Outbound:AllowLoopback")));

// DigiDollar on the public explorer (specs/035): DD arrivals, confirmations and health. No node.
builder.Services.AddHttpClient(DdChainProvider.HttpClientName, client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd("DigiPay/0.1");
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddSingleton<IDdChainProvider, DdChainProvider>();

builder.Services.AddSingleton<CheckoutNotifier>();
builder.Services.AddSingleton<DdSurfacesGate>();
// Public merchant map (specs/048).
builder.Services.AddSingleton<OperatorGate>();
builder.Services.AddSingleton<DigiByte.Pay.Api.Services.Map.PlaceIndex>();
builder.Services.AddSingleton<DigiByte.Pay.Api.Services.Map.AddressLookup>();
builder.Services.AddSingleton<DigiByte.Pay.Api.Services.Map.MapSnapshot>();
builder.Services.AddSingleton<DigiByte.Pay.Api.Services.Map.MapReportIntake>();
builder.Services.AddSingleton<DigiByte.Pay.Api.Services.Map.MapSuggestionIntake>();
// No logging: request addresses hold what the merchant typed.
builder.Services.AddHttpClient(DigiByte.Pay.Api.Services.Map.AddressLookup.HttpClientName, client =>
{
    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", DigiByte.Pay.Api.Services.Map.AddressLookup.UserAgent);
    client.Timeout = TimeSpan.FromSeconds(8);
    client.MaxResponseContentBufferSize = 512 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false }).RemoveAllLoggers();
builder.Services.AddSingleton<DdAvailability>();
builder.Services.AddSingleton<IChainServiceProvider, ChainServiceProvider>();
builder.Services.AddScoped<SessionOptionService>();
builder.Services.AddScoped<DdAddressAllocator>();
builder.Services.AddScoped<StoreAddressAllocator>();
builder.Services.AddSingleton(_ => new StorefrontLimiter());
builder.Services.AddScoped<StorefrontCheckoutService>();
builder.Services.AddScoped<AccountDeletion>();
builder.Services.AddSingleton<AccountDeletionFollowUp>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AccountDeletionFollowUp>());
builder.Services.AddSingleton<DgbPriceService>();
builder.Services.AddSingleton<AuthChallengeStore>();
builder.Services.AddScoped<WebhookDispatcher>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<AuditLogger>();
builder.Services.AddHostedService<InvoiceMonitor>();
builder.Services.AddHostedService<DemoDataJanitor>();
builder.Services.AddHostedService<WebhookRetrier>();
builder.Services.AddHostedService<DigiByte.Pay.Api.Services.Map.MapDailyJob>();

// CORS scoped to the Pay.Web origin (and whatever else gets added via ClientOrigin).
builder.Services.AddCors(options =>
{
    options.AddPolicy("PayWebClient", policy =>
    {
        var origins = (builder.Configuration.GetValue<string>("ClientOrigin") ?? "http://localhost:5252")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        policy.WithOrigins(origins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<DigiPayDbContext>();

    // Schema strategy:
    //   Postgres (prod) → EF migrations. On first run against an existing DB
    //     that was created via EnsureCreated (before migrations were added),
    //     we baseline by inserting the InitialCreate row into the migrations
    //     history so Migrate() skips tables that already exist.
    //   SQLite (dev fallback) → EnsureCreated. Migrations are Npgsql-scoped;
    //     SQLite devs just get the current model every run.
    if (db.Database.IsNpgsql())
    {
        // Baseline: if the Sessions table exists but __EFMigrationsHistory is
        // empty (or missing), this DB came from EnsureCreated. Stamp the
        // initial migration as applied so Migrate() treats it as a no-op.
        try
        {
            var sessionsExists = (await db.Database
                .SqlQueryRaw<bool>("SELECT EXISTS (SELECT 1 FROM pg_tables WHERE tablename = 'Sessions') AS \"Value\"")
                .ToListAsync()).FirstOrDefault();
            if (sessionsExists)
            {
                var applied = await db.Database.GetAppliedMigrationsAsync();
                if (!applied.Any())
                {
                    var initial = (await db.Database.GetPendingMigrationsAsync()).FirstOrDefault();
                    if (initial is not null)
                    {
                        await db.Database.ExecuteSqlRawAsync(
                            "CREATE TABLE IF NOT EXISTS \"__EFMigrationsHistory\" (\"MigrationId\" VARCHAR(150) PRIMARY KEY, \"ProductVersion\" VARCHAR(32) NOT NULL)");
                        await db.Database.ExecuteSqlRawAsync(
                            "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({0}, {1}) ON CONFLICT DO NOTHING",
                            initial, "10.0.5");
                    }
                }
            }
        }
        catch
        {
            // Baseline is best-effort; if it fails Migrate() will surface a
            // clear error on the next line.
        }
        await db.Database.MigrateAsync();
    }
    else
    {
        db.Database.EnsureCreated();
    }

    // Legacy schema shims — safety net for dev DBs that were created before
    // the corresponding column was added AND haven't been dropped. On a DB
    // created from migrations these are all no-ops. Remove once no dev has
    // a pre-migration DB lying around.
    foreach (var col in new[]
    {
        "ALTER TABLE \"WebhookDeliveries\" ADD COLUMN \"NextRetryAt\" TIMESTAMP NULL",
        "ALTER TABLE \"Sessions\" ADD COLUMN \"Source\" VARCHAR(32) NULL",
        "ALTER TABLE \"Sessions\" ADD COLUMN \"ShopperNote\" VARCHAR(60) NULL",
        "ALTER TABLE \"Stores\" ADD COLUMN \"PayPageEnabled\" INTEGER NOT NULL DEFAULT 0",
        "ALTER TABLE \"Stores\" ADD COLUMN \"PosItems\" TEXT NULL",
        "ALTER TABLE \"Sessions\" ADD COLUMN \"RefundTxid\" VARCHAR(128) NULL",
        "ALTER TABLE \"Sessions\" ADD COLUMN \"RefundedAt\" TIMESTAMP NULL",
        "ALTER TABLE \"Sessions\" ADD COLUMN \"RefundNote\" VARCHAR(512) NULL",
    })
    {
        try { await db.Database.ExecuteSqlRawAsync(col); } catch { }
    }

    // SQLite (EnsureCreated) dev DBs made before the AddApiKeyKindAndSimulatedSessions
    // migration: add the columns, and run the one-off API key
    // backfill only when the Kind column was really just added (Postgres runs the
    // same backfill inside the migration).
    if (!db.Database.IsNpgsql())
    {
        var kindAdded = false;
        try
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"ApiKeys\" ADD COLUMN \"Kind\" VARCHAR(16) NOT NULL DEFAULT 'merchant'");
            kindAdded = true;
        }
        catch { }
        try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"ApiKeys\" ADD COLUMN \"StoreId\" VARCHAR(32) NULL"); } catch { }
        try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Sessions\" ADD COLUMN \"Simulated\" INTEGER NOT NULL DEFAULT 0"); } catch { }
        if (kindAdded) await db.Database.ExecuteSqlRawAsync(DigiByte.Pay.Api.Data.ApiKeyKindBackfill.Sql);

        // ...and before AddPosPairings: the table that holds open POS pairing codes.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "PosPairings" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_PosPairings" PRIMARY KEY,
                "CodeHash" TEXT NOT NULL,
                "MerchantId" TEXT NOT NULL,
                "StoreId" TEXT NOT NULL,
                "StoreName" TEXT NOT NULL,
                "MerchantName" TEXT NOT NULL,
                "DeviceLabel" TEXT NOT NULL,
                "KeyPrefix" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                "ExpiresAt" TEXT NOT NULL
            )
            """);
        await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_PosPairings_CodeHash\" ON \"PosPairings\" (\"CodeHash\")");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_PosPairings_ExpiresAt\" ON \"PosPairings\" (\"ExpiresAt\")");

        // ...and before AddStoreDefaultCurrency: the store's default currency (null = not set).
        try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Stores\" ADD COLUMN \"DefaultCurrency\" VARCHAR(8) NULL"); } catch { }

        // ...and before AddDdEverywhere (specs/033): buyer choice, extra payments, DD donations, the one-time notice.
        foreach (var col in new[]
        {
            "ALTER TABLE \"Sessions\" ADD COLUMN \"BuyerChoice\" INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE \"Sessions\" ADD COLUMN \"LockedAt\" TEXT NULL",
            "ALTER TABLE \"Sessions\" ADD COLUMN \"ExtraCurrency\" VARCHAR(8) NULL",
            "ALTER TABLE \"Sessions\" ADD COLUMN \"ExtraAmount\" INTEGER NULL",
            "ALTER TABLE \"Sessions\" ADD COLUMN \"ExtraTxid\" VARCHAR(128) NULL",
            "ALTER TABLE \"Sessions\" ADD COLUMN \"ExtraSeenAt\" TEXT NULL",
            "ALTER TABLE \"Stores\" ADD COLUMN \"BuyerChoiceEnabled\" INTEGER NOT NULL DEFAULT 1",
            "ALTER TABLE \"Stores\" ADD COLUMN \"DdDonationAddress\" VARCHAR(120) NULL",
            "ALTER TABLE \"Merchants\" ADD COLUMN \"DdChoiceNoticePending\" INTEGER NOT NULL DEFAULT 0",
        })
        {
            try { await db.Database.ExecuteSqlRawAsync(col); } catch { }
        }
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "PaySessionOptions" (
                "SessionId" TEXT NOT NULL,
                "Currency" TEXT NOT NULL,
                "Address" TEXT NOT NULL,
                "AmountSatoshis" INTEGER NOT NULL,
                "AmountCentsDd" INTEGER NULL,
                "UsdRate" TEXT NULL,
                "RateAt" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "PK_PaySessionOptions" PRIMARY KEY ("SessionId", "Currency"),
                CONSTRAINT "FK_PaySessionOptions_Sessions_SessionId" FOREIGN KEY ("SessionId") REFERENCES "Sessions" ("Id") ON DELETE CASCADE
            )
            """);
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_PaySessionOptions_Address\" ON \"PaySessionOptions\" (\"Address\")");

        // ...and before AddMapPictures (specs/048): the logos and photos on the merchant map.
        try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"MapListings\" ADD COLUMN \"PicturesRefused\" VARCHAR(280) NULL"); } catch { }
        try
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "MapPictures" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_MapPictures" PRIMARY KEY,
                    "ListingId" TEXT NOT NULL,
                    "Kind" TEXT NOT NULL,
                    "Jpeg" BLOB NOT NULL,
                    "CreatedAt" TEXT NOT NULL,
                    "ApprovedAt" TEXT NULL,
                    CONSTRAINT "FK_MapPictures_MapListings_ListingId" FOREIGN KEY ("ListingId") REFERENCES "MapListings" ("Id") ON DELETE CASCADE
                )
                """);
            await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_MapPictures_ListingId_Kind\" ON \"MapPictures\" (\"ListingId\", \"Kind\")");
        }
        catch { }

        // ...and before AddMapPlacePictures (specs/048): pictures sent with "Add your business".
        try
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "MapPlacePictures" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_MapPlacePictures" PRIMARY KEY,
                    "PlaceId" TEXT NOT NULL,
                    "Kind" TEXT NOT NULL,
                    "Jpeg" BLOB NOT NULL,
                    CONSTRAINT "FK_MapPlacePictures_MapPlaces_PlaceId" FOREIGN KEY ("PlaceId") REFERENCES "MapPlaces" ("Id") ON DELETE CASCADE
                )
                """);
            await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_MapPlacePictures_PlaceId_Kind\" ON \"MapPlacePictures\" (\"PlaceId\", \"Kind\")");
        }
        catch { }

        // ...and before AddDdMerchantKeys (specs/035): the store's DD key and the shared address sequences. A dev DB from
        // the unreleased spec 034 branch has a DdAddresses table of another shape; drop it (it held nothing real).
        foreach (var col in new[]
        {
            "ALTER TABLE \"Stores\" ADD COLUMN \"DdAccountKey\" VARCHAR(200) NULL",
            "ALTER TABLE \"Stores\" ADD COLUMN \"DdKeyId\" VARCHAR(64) NULL",
            "ALTER TABLE \"Stores\" ADD COLUMN \"DdAccountKeySetAt\" TEXT NULL",
        })
        {
            try { await db.Database.ExecuteSqlRawAsync(col); } catch { }
        }
        try { await db.Database.ExecuteSqlRawAsync("SELECT \"DdKeyId\" FROM \"DdAddresses\" LIMIT 0"); }
        catch { try { await db.Database.ExecuteSqlRawAsync("DROP TABLE \"DdAddresses\""); } catch { } }
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "DdKeySequences" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_DdKeySequences" PRIMARY KEY,
                "Network" TEXT NOT NULL,
                "NextIndex" INTEGER NOT NULL,
                "CreatedAt" TEXT NOT NULL
            )
            """);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "DdAddresses" (
                "Address" TEXT NOT NULL CONSTRAINT "PK_DdAddresses" PRIMARY KEY,
                "DdKeyId" TEXT NOT NULL,
                "Index" INTEGER NOT NULL,
                "Kind" TEXT NOT NULL,
                "StoreId" TEXT NOT NULL,
                "SessionId" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                "FirstPaidAt" TEXT NULL,
                CONSTRAINT "FK_DdAddresses_DdKeySequences_DdKeyId" FOREIGN KEY ("DdKeyId") REFERENCES "DdKeySequences" ("Id") ON DELETE RESTRICT
            )
            """);
        await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_DdAddresses_DdKeyId_Index\" ON \"DdAddresses\" (\"DdKeyId\", \"Index\")");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_DdAddresses_SessionId\" ON \"DdAddresses\" (\"SessionId\")");
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_Stores_DdKeyId\" ON \"Stores\" (\"DdKeyId\")");

        // ...and before AddStorefront (specs/045). The columns are added with the older ones below.
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE INDEX IF NOT EXISTS \"IX_Sessions_StoreId_Source_Status_ExpiresAt\" ON \"Sessions\" (\"StoreId\", \"Source\", \"Status\", \"ExpiresAt\")");
        }
        catch { /* a very old dev DB gets the columns from the loop below; the index follows on the next start */ }

        // ...and before AddAccountDeletion.
        try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"DdKeySequences\" ADD COLUMN \"LastPaidIndex\" INTEGER NULL"); } catch { }
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE IF NOT EXISTS \"DgbKeySequences\" (\"Id\" TEXT NOT NULL CONSTRAINT \"PK_DgbKeySequences\" PRIMARY KEY, \"NextIndex\" INTEGER NOT NULL)");

        // ...and before AddSharedDgbKeyCounter.
        try { await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Stores\" ADD COLUMN \"DgbKeyId\" VARCHAR(64) NULL"); } catch { }
        await db.Database.ExecuteSqlRawAsync("CREATE INDEX IF NOT EXISTS \"IX_Stores_DgbKeyId\" ON \"Stores\" (\"DgbKeyId\")");

        // ...and before AddMerchantMap (specs/048).
        await DigiByte.Pay.Api.Services.Map.MapSqliteTables.CreateMissingAsync(db);
    }

    // Backfill: legacy merchants had their API key on PayMerchant.ApiKeyPrefix/Hash.
    // Seed a PayApiKey row for any merchant that doesn't yet have one, so existing
    // SDK integrations keep working after the auth lookup moved to PayApiKeys.
    // Skips placeholder rows created by post-refactor Digi-ID sign-ins (prefix like
    // "legacy_unused_*") — those merchants deliberately have no API key yet.
    var backfillNeeded = await db.Merchants
        .Where(m => !m.ApiKeyPrefix.StartsWith("legacy_unused_"))
        .Where(m => !db.ApiKeys.Any(k => k.Prefix == m.ApiKeyPrefix))
        .ToListAsync();
    foreach (var m in backfillNeeded)
    {
        db.ApiKeys.Add(new DigiByte.Pay.Api.Data.PayApiKey
        {
            Id = $"key_bfill{m.Id[^10..]}",
            MerchantId = m.Id,
            Prefix = m.ApiKeyPrefix,
            Hash = m.ApiKeyHash,
            Label = "Initial key (backfilled)",
        });
    }
    if (backfillNeeded.Count > 0) await db.SaveChangesAsync();

    await DgbKeySequences.FillAsync(db);
}

// OpenAPI + Scalar reference — exposed in all environments so merchants
// have a live, interactive reference for the REST API at /scalar (and
// the raw OpenAPI doc at /openapi/v1.json).
app.MapOpenApi();
app.MapScalarApiReference(options =>
{
    options.Title = "DigiPay API";
    options.Theme = ScalarTheme.BluePlanet;
    options.DefaultHttpClient = new(ScalarTarget.CSharp, ScalarClient.HttpClient);
    // Public URL of the Pay.Web favicon so the Scalar tab icon matches the
    // rest of the DigiPay surface. Falls back to the relative path if the
    // public URL isn't configured (fine in dev, Railway-internal in prod
    // won't resolve from the browser — but the tab still gets a sensible
    // default from Scalar either way).
    var favicon = app.Configuration["DigiPay:FaviconUrl"]
        ?? "https://pay.dgbwallet.app/favicon.svg";
    options.Favicon = favicon;
});

// Remember the real client address (rightmost X-Forwarded-For entry) before the forwarded-headers middleware rewrites it; rate limits key on it.
app.Use((context, next) => { ClientAddress.Capture(context); return next(context); });

app.UseForwardedHeaders(new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions
{
    ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
        | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto,
});

app.UseCors("PayWebClient");
app.UseRateLimiter();
// POS tablet keys bound to a store get 403 on every endpoint not marked AllowPosKey().
app.UseStoreScopedKeyGuard();

// Operational liveness probe. Excluded from the OpenAPI description — not
// something integrators build against.
app.MapGet("/api/health", () => Results.Ok(new
{
    service = "DigiByte.Pay.Api",
    status = "healthy",
    timestamp = DateTime.UtcNow,
    commit = BuildInfo.Commit,
}))
.ExcludeFromDescription();

// The OpenAPI description is the integrator reference surfaced on Scalar.
// Endpoint groups that only make sense to the dashboard or the Digi-ID
// browser flow are hidden so the doc stays focused on server-to-server use.
//
//   PUBLIC in docs (server integrators):
//     /v1/pay/*           — register + sessions (the core flow)
//     /v1/pay/stores/*    — store CRUD + webhook test/replay
//     /v1/pay/public/*    — unauthenticated stats
//     /v1/pay/test/*      — sandbox endpoints so devs can try end-to-end
//
//   HIDDEN from docs (browser/dashboard only):
//     /v1/pay/auth/*      — Digi-ID sign-in flow, only meaningful in-browser
//     /v1/pay/me          — self lookup for the signed-in merchant session
//     /v1/pay/api-keys/*  — managed via the dashboard, not integrators
// Tags drive Scalar's left-side navigation grouping. The default behaviour
// lumps everything under the assembly name — naming each group puts the
// integrator-facing surface into meaningful sections.
app.MapGroup("/v1/pay").MapPaymentsEndpoints(app.Configuration).WithTags("Sessions");
app.MapGroup("/v1/pay/auth").MapAuthEndpoints(app.Configuration).ExcludeFromDescription().RequireRateLimiting("auth");
app.MapGroup("/v1/pay/me").MapMerchantMeEndpoints().ExcludeFromDescription().RequireRateLimiting("authenticated");
app.MapGroup("/v1/pay/stores").MapStoresEndpoints().WithTags("Stores & webhooks").RequireRateLimiting("authenticated");
// Public merchant map (specs/048). Dashboard and operators only, so not in the API description. Operators' routes are opened to
// tablet keys so that OperatorGate answers those too, with the same 404 as anyone else.
app.MapGroup("/v1/pay/stores").MapMapListingEndpoints().ExcludeFromDescription().RequireRateLimiting("authenticated");
app.MapGroup("/v1/pay/map").MapMapLocationEndpoints().ExcludeFromDescription().RequireRateLimiting("authenticated");
app.MapGroup("/v1/pay/operator/map").MapMapOperatorEndpoints().ExcludeFromDescription().AllowPosKey().RequireRateLimiting("authenticated");
app.MapGroup("/v1/pay/public/map").MapMapPublicEndpoints().ExcludeFromDescription().AllowPosKey();
app.MapGroup("/v1/pay/api-keys").MapApiKeysEndpoints().ExcludeFromDescription().RequireRateLimiting("authenticated");
// POS device pairing. /claim is unauthed (it's how a new tablet bootstraps)
// but rate-limited to blunt brute-force on the 6-char pairing code; the
// other routes require a merchant-authed token and are management-only.
app.MapGroup("/v1/pay/pos").MapPosEndpoints().ExcludeFromDescription().RequireRateLimiting("claim");
// Dev-only: lets the POS kiosk exercise its confirmed / expired / underpaid
// result screens without a real chain transaction. Merchant-authed so it
// can only flip the caller's own sessions. Never registered in Production.
if (app.Environment.IsDevelopment())
{
    app.MapGroup("/v1/pay/pos").MapPosDevOnlyEndpoints().ExcludeFromDescription();
    app.MapGroup("/v1/pay/auth").MapDevOnlyAuthEndpoints().ExcludeFromDescription();
}
app.MapGroup("/v1/pay/public").MapPublicEndpoints().WithTags("Public").AllowPosKey();
// Sandbox/demo endpoints. These are unauthenticated on purpose (they back
// the /embed/demo.html harness so visitors can see the checkout flow end-to-end).
// Safety comes from the endpoints themselves: /advance only flips a non-demo
// session for its authenticated owner and only on a testnet/regtest store.
app.MapGroup("/v1/pay/test").MapTestEndpoints().WithTags("Sandbox").RequireRateLimiting("sandbox");
// Local-testing sign-in as a fixed "Dev merchant" (no Digi-ID wallet needed). Only in
// Development AND with DigiPay:DevSignIn=true; never in the OpenAPI description.
if (DevSignInEndpoints.IsEnabled(app.Environment, app.Configuration))
{
    app.MapGroup("/v1/pay/dev").MapDevSignInEndpoints().ExcludeFromDescription().RequireRateLimiting("auth");
}
app.MapHub<CheckoutHub>("/hubs/checkout").AllowPosKey();

app.Run();

// Exposed so the API test project can host the app in-process (tests/DigiByte.Pay.Api.Tests).
public partial class Program { }
