using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DigiByte.Pay.Api.Auth;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DigiByte.Pay.Api.Tests;

public sealed record MapAccount(string Id, string ApiKey, string StoreId, string Token);

/// <summary>An API with one operator and helpers for the merchant map tests (specs/048).</summary>
public sealed class MapTestHost : IAsyncDisposable
{
    public PayFactory Factory { get; }
    public HttpClient Client { get; }
    private readonly string _operatorDigiId = PayFactory.NewAddress();
    private MapAccount? _operator;

    public MapTestHost(IDictionary<string, string?>? settings = null)
    {
        var all = new Dictionary<string, string?>(settings ?? new Dictionary<string, string?>()) { [OperatorGate.SettingName] = _operatorDigiId };
        Factory = PayFactory.Create(settings: all);
        Client = Factory.CreateClient();
    }

    public async Task<MapAccount> Operator() => _operator ??= await SignedIn(Factory, Client, _operatorDigiId);
    public Task<MapAccount> Merchant() => SignedIn(Factory, Client, PayFactory.NewAddress());

    public static async Task<MapAccount> SignedIn(PayFactory factory, HttpClient client, string? digiId, DateTime? expires = null)
    {
        var (apiKey, storeId) = await factory.RegisterMerchant(client);
        var (prefix, secret, hash) = MerchantAuthenticator.GenerateSessionToken();
        var id = "";
        await factory.WithDb(async db =>
        {
            id = (await db.Stores.FirstAsync(s => s.Id == storeId)).MerchantId;
            (await db.Merchants.FirstAsync(m => m.Id == id)).DigiIdAddress = digiId;
            db.MerchantSessions.Add(new MerchantSession
            {
                Id = $"sess_{Guid.NewGuid():N}"[..21], MerchantId = id, TokenPrefix = prefix, TokenHash = hash,
                ExpiresAt = expires ?? DateTime.UtcNow.AddDays(1),
            });
            await db.SaveChangesAsync();
        });
        return new(id, apiKey, storeId, $"{prefix}_{secret}");
    }

    /// <summary>A complete listing in Berlin; <paramref name="change"/> alters fields before it is sent.</summary>
    public static Dictionary<string, object?> Listing(bool publish = true, Action<Dictionary<string, object?>>? change = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["name"] = "Corner Cafe", ["category"] = "food", ["address"] = "Teststrasse 12, Berlin", ["country"] = "DE",
            ["lat"] = 52.52437, ["lon"] = 13.41053, ["approximate"] = false, ["publish"] = publish,
        };
        change?.Invoke(body);
        return body;
    }

    public async Task<(HttpStatusCode Status, JsonElement Body, string Text)> Send(HttpMethod method, string url, string? token, object? body = null)
    {
        using var request = token is null ? new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) } : PayFactory.Authed(method, url, token, body);
        using var response = await Client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.StartsWith('{') || text.StartsWith('[') ? JsonDocument.Parse(text).RootElement : default, text);
    }

    public Task<(HttpStatusCode Status, JsonElement Body, string Text)> Put(MapAccount who, object body) => Send(HttpMethod.Put, Url(who), who.Token, body);
    public Task<(HttpStatusCode Status, JsonElement Body, string Text)> Get(MapAccount who) => Send(HttpMethod.Get, Url(who), who.Token);
    public static string Url(MapAccount who, string rest = "") => $"/v1/pay/stores/{who.StoreId}/map-listing{rest}";

    public async Task<JsonElement> Queue() => (await Send(HttpMethod.Get, "/v1/pay/operator/map", (await Operator()).Token)).Body;

    /// <summary>Acts as the operator on the listing as it stands now.</summary>
    public async Task<(HttpStatusCode Status, JsonElement Body, string Text)> Act(MapAccount owner, string action, string? reason = null, Guid? version = null)
    {
        var row = await Row(owner);
        return await Send(HttpMethod.Post, $"/v1/pay/operator/map/listings/{row.Id}/{action}", (await Operator()).Token, new { version = version ?? row.Version, reason });
    }

    public async Task<MapListing> Row(MapAccount owner)
    {
        MapListing? row = null;
        await Factory.WithDb(async db => row = await db.MapListings.AsNoTracking().SingleAsync(l => l.StoreId == owner.StoreId));
        return row!;
    }

    /// <summary>What the public would get with the map open.</summary>
    public async Task<bool> IsPublic(MapAccount owner)
    {
        var found = false;
        await Factory.WithDb(async db => found = await MapVisibility.Listings(db, asOperator: true).AnyAsync(l => l.StoreId == owner.StoreId));
        return found;
    }

    public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
}

/// <summary>A clock a test sets by hand.</summary>
public sealed class TestClock(DateTime now) : TimeProvider
{
    public DateTime Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
}

/// <summary>Everything that is logged, at every level.</summary>
public sealed class LogLines : ILoggerProvider, ILogger
{
    public readonly System.Collections.Concurrent.ConcurrentQueue<string> Written = new();
    public ILogger CreateLogger(string category) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel level) => true;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format) => Written.Enqueue(format(state, ex));
    public void Dispose() { }
}
