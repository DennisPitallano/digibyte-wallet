using System.Net.Http.Json;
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
