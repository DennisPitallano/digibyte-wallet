using System.Net.Http.Json;
using System.Text.Json;
using DigiByte.Pay.Api.Auth;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Tests;

/// <summary>The audit log records the merchant's address: never Pay.Web's or the proxy's, and never one just claimed.</summary>
public class AuditAddressTests
{
    private const string Key = "test-trusted-key";
    private const string Merchant = "203.0.113.9";
    private const string PayWeb = "198.51.100.7"; // the caller's address as the proxy in front of the API appends it
    private const string Claimed = "192.0.2.66";

    private static PayFactory Factory(string? key = Key) =>
        PayFactory.Create(settings: new Dictionary<string, string?> { [TrustedClient.ConfigKey] = key ?? "" });

    /// <summary>A dashboard session for the merchant who owns <paramref name="storeId"/>.</summary>
    private static async Task<string> SignIn(PayFactory factory, string storeId)
    {
        var (prefix, secret, hash) = MerchantAuthenticator.GenerateSessionToken();
        await factory.WithDb(async db =>
        {
            var merchantId = (await db.Stores.FirstAsync(s => s.Id == storeId)).MerchantId;
            db.MerchantSessions.Add(new MerchantSession
            {
                Id = "mse_test", MerchantId = merchantId, TokenPrefix = prefix, TokenHash = hash,
                ExpiresAt = DateTime.UtcNow.AddDays(1),
            });
            await db.SaveChangesAsync();
        });
        return $"{prefix}_{secret}";
    }

    /// <summary>Renames the store as <paramref name="token"/> and returns the address logged for it.</summary>
    private static async Task<string?> LoggedAddress(PayFactory factory, HttpClient client, string token, string storeId,
        string? forwardedFor, string? visitor = null, string? key = null)
    {
        using var request = PayFactory.Authed(HttpMethod.Patch, $"/v1/pay/stores/{storeId}", token, new { name = "Renamed" });
        return await Send(factory, client, request, "store.update", forwardedFor, visitor, key);
    }

    private static async Task<string?> Send(PayFactory factory, HttpClient client, HttpRequestMessage request, string action,
        string? forwardedFor, string? visitor, string? key)
    {
        if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
        if (visitor is not null) request.Headers.Add(TrustedClient.AddressHeader, visitor);
        if (key is not null) request.Headers.Add(TrustedClient.KeyHeader, key);
        var response = await client.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        AuditEvent? entry = null;
        await factory.WithDb(async db => entry = await db.AuditEvents.SingleAsync(a => a.Action == action));
        return entry!.ActorIp;
    }

    [Fact]
    public async Task A_direct_api_call_logs_the_address_the_proxy_saw()
    {
        using var factory = Factory();
        var client = factory.CreateClient();
        var (apiKey, storeId) = await factory.RegisterMerchant(client);

        Assert.Equal(Merchant, await LoggedAddress(factory, client, apiKey, storeId, $"{Claimed}, {Merchant}"));
    }

    [Fact]
    public async Task The_audit_list_can_show_one_kind()
    {
        using var factory = Factory();
        var client = factory.CreateClient();
        var (apiKey, storeId) = await factory.RegisterMerchant(client);
        await factory.WithDb(async db =>
        {
            var merchantId = (await db.Stores.FirstAsync(s => s.Id == storeId)).MerchantId;
            db.AuditEvents.RemoveRange(db.AuditEvents);
            foreach (var action in new[] { "session.refund", "store.update", "key.create", "map.publish" })
                db.AuditEvents.Add(new AuditEvent { Id = $"aud_{action}", MerchantId = merchantId, ActorType = "Session", Action = action, TargetType = "x", TargetId = "x" });
            await db.SaveChangesAsync();
        });

        async Task<string[]> Actions(string query)
        {
            using var response = await client.SendAsync(PayFactory.Authed(HttpMethod.Get, $"/v1/pay/me/audit{query}", apiKey));
            using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return body.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("action").GetString()!).Order().ToArray();
        }

        Assert.Equal(["session.refund"], await Actions("?kind=payments"));
        Assert.Equal(["store.update"], await Actions("?kind=stores"));
        Assert.Equal(["key.create"], await Actions("?kind=keys"));
        Assert.Equal(["map.publish"], await Actions("?kind=map"));
        Assert.Equal(4, (await Actions("?kind=nonsense")).Length);
        Assert.Equal(4, (await Actions("")).Length);
    }

    [Fact]
    public async Task A_dashboard_call_with_the_key_logs_the_visitor()
    {
        using var factory = Factory();
        var client = factory.CreateClient();
        var (_, storeId) = await factory.RegisterMerchant(client);
        var session = await SignIn(factory, storeId);

        Assert.Equal(Merchant, await LoggedAddress(factory, client, session, storeId, PayWeb, Merchant, Key));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("guess")]
    public async Task A_forged_visitor_on_an_api_call_is_ignored(string? sentKey)
    {
        using var factory = Factory();
        var client = factory.CreateClient();
        var (apiKey, storeId) = await factory.RegisterMerchant(client);

        Assert.Equal(Merchant, await LoggedAddress(factory, client, apiKey, storeId, Merchant, Claimed, sentKey));
    }

    [Theory]
    [InlineData(Key, null, null)]       // Pay.Web named nobody
    [InlineData(Key, Claimed, null)]    // forged, no key
    [InlineData(Key, Claimed, "guess")] // forged, wrong key
    [InlineData(null, Claimed, "")]     // no key configured
    [InlineData(Key, "not-an-ip", Key)]
    public async Task A_dashboard_call_without_a_trusted_visitor_logs_no_address(string? configured, string? visitor, string? sentKey)
    {
        using var factory = Factory(configured);
        var client = factory.CreateClient();
        var (_, storeId) = await factory.RegisterMerchant(client);
        var session = await SignIn(factory, storeId);

        Assert.Null(await LoggedAddress(factory, client, session, storeId, PayWeb, visitor, sentKey));
    }

    [Theory]
    [InlineData(Merchant, Key, Merchant)]
    [InlineData(null, null, null)]
    public async Task A_pos_tablet_logs_the_visitor_or_nothing(string? visitor, string? sentKey, string? expected)
    {
        using var factory = Factory();
        var client = factory.CreateClient();
        var (apiKey, storeId) = await factory.RegisterMerchant(client);
        var tablet = await StorefrontTestKit.PosKey(client, apiKey, storeId);
        var sale = await client.SendAsync(PayFactory.Authed(HttpMethod.Post, "/v1/pay/sessions", tablet, new { amount = 2m }));
        var id = (await sale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        using var cancel = PayFactory.Authed(HttpMethod.Post, $"/v1/pay/sessions/{id}/void", tablet, new { note = "left" });
        Assert.Equal(expected, await Send(factory, client, cancel, "session.void", PayWeb, visitor, sentKey));
    }
}
