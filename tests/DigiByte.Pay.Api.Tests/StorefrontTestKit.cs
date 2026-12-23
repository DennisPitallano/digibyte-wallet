using System.Net.Http.Json;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;
using DigiByte.Crypto.Networks;
using NBitcoin;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>Shared set-up for the storefront QR tests (specs/045).</summary>
internal static class StorefrontTestKit
{
    public static string NewXpub() =>
        new Mnemonic(Wordlist.English, WordCount.Twelve).DeriveExtKey().Neuter().ToString(DigiByteNetwork.Mainnet);

    public static Task<HttpResponseMessage> PatchStore(HttpClient client, string key, string storeId, object body) =>
        client.SendAsync(PayFactory.Authed(HttpMethod.Patch, $"/v1/pay/stores/{storeId}", key, body));

    /// <summary>A merchant whose mainnet store receives on a new xpub, with the pay page on unless told otherwise.</summary>
    public static async Task<(HttpClient Client, string Key, string StoreId, string Xpub)> XpubStore(PayFactory factory, bool pageOn = true)
    {
        var client = factory.CreateClient();
        var (key, storeId) = await factory.RegisterMerchant(client);
        var xpub = NewXpub();
        (await PatchStore(client, key, storeId, new { addressOrXpub = xpub })).EnsureSuccessStatusCode();
        if (pageOn) (await PatchStore(client, key, storeId, new { payPageEnabled = true })).EnsureSuccessStatusCode();
        return (client, key, storeId, xpub);
    }

    public static async Task<string> PosKey(HttpClient client, string merchantKey, string storeId)
    {
        var pairing = await client.SendAsync(PayFactory.Authed(HttpMethod.Post, "/v1/pay/pos/pairings", merchantKey, new { storeId }));
        var code = (await Json(pairing)).GetProperty("code").GetString();
        var claim = await client.PostAsJsonAsync("/v1/pay/pos/claim", new { code });
        return (await Json(claim)).GetProperty("apiKey").GetString()!;
    }
}

internal static class StorefrontCalls
{
    public const string ClientKey = "test-client-key";

    /// <summary>A factory whose limiter can tell visitors apart, as Pay.Web's requests are (TrustedClient).</summary>
    public static PayFactory PageFactory(IDictionary<string, string?>? more = null)
    {
        var settings = new Dictionary<string, string?> { [DigiByte.Pay.Api.Auth.TrustedClient.ConfigKey] = ClientKey };
        foreach (var (key, value) in more ?? new Dictionary<string, string?>()) settings[key] = value;
        return PayFactory.Create(settings: settings);
    }

    public static Task<HttpResponseMessage> Page(HttpClient client, string storeId) =>
        client.GetAsync($"/v1/pay/public/stores/{storeId}/pay-page");

    public static Task<HttpResponseMessage> Checkout(HttpClient client, string storeId, object? body, int visitor = 1)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/v1/pay/public/stores/{storeId}/checkouts")
        {
            Content = JsonContent.Create(body ?? new { amount = "10", unit = "USD" }),
        };
        request.Headers.Add(DigiByte.Pay.Api.Auth.TrustedClient.KeyHeader, ClientKey);
        request.Headers.Add(DigiByte.Pay.Api.Auth.TrustedClient.AddressHeader, $"203.0.113.{visitor}");
        return client.SendAsync(request);
    }

    public static async Task<string> NewCheckout(HttpClient client, string storeId, int visitor = 1, object? body = null)
    {
        var response = await Checkout(client, storeId, body, visitor);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await BuyerChoiceTestKit.Json(response)).GetProperty("sessionId").GetString()!;
    }

    public static string AddressAt(string xpub, int index) =>
        DigiByte.Pay.Api.Services.MerchantAddressService.DeriveAddress(xpub, "mainnet", index);

    /// <summary>
    /// Puts payments straight into the database, at the next indexes of the store's xpub, as if they had been created
    /// and left unpaid (or whatever <paramref name="change"/> makes of them). Oldest index expires first.
    /// </summary>
    public static async Task<List<PaySession>> Seed(PayFactory factory, string storeId, string xpub, int count,
        Action<PaySession, int>? change = null, string? source = "storefront")
    {
        var added = new List<PaySession>();
        await factory.WithDb(async db =>
        {
            var store = await db.Stores.FirstAsync(s => s.Id == storeId);
            for (var i = 0; i < count; i++)
            {
                var index = store.NextAddressIndex++;
                var session = new PaySession
                {
                    Id = $"ses_seed{Guid.NewGuid():N}"[..20],
                    MerchantId = store.MerchantId,
                    StoreId = store.Id,
                    AddressIndex = index,
                    Address = AddressAt(xpub, index),
                    AmountSatoshis = 100_000_000,
                    Status = PaySessionStatus.Expired,
                    CreatedAt = DateTime.UtcNow.AddHours(-2).AddSeconds(index),
                    ExpiresAt = DateTime.UtcNow.AddHours(-1).AddSeconds(index),
                    Source = source,
                };
                change?.Invoke(session, i);
                db.Sessions.Add(session);
                added.Add(session);
            }
            await db.SaveChangesAsync();
        });
        return added;
    }
}
