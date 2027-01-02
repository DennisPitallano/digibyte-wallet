using System.Net.Http.Json;
using System.Text.Json;
using DigiByte.Pay.Api.Data;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;
using static DigiByte.Pay.Api.Tests.StorefrontCalls;
using static DigiByte.Pay.Api.Tests.StorefrontTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>Finding a payment in the list, and whose name and logo a shopper sees.</summary>
public class SessionSearchTests
{
    private static async Task<JsonElement> Get(HttpClient client, string url, string? key) =>
        await Json(await client.SendAsync(key is null ? new HttpRequestMessage(HttpMethod.Get, url) : PayFactory.Authed(HttpMethod.Get, url, key)));

    private static async Task<string> Create(HttpClient client, string key, object body)
    {
        var request = PayFactory.Authed(HttpMethod.Post, "/v1/pay/sessions", key);
        request.Content = JsonContent.Create(body);
        return (await Json(await client.SendAsync(request))).GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task A_payment_is_found_by_its_label_reference_note_or_amount_in_any_of_its_currencies()
    {
        using var factory = PageFactory();
        var (client, key, storeId, _) = await XpubStore(factory);
        var coffee = await Create(client, key, new { amount = 250, storeId, label = "Coffee and Cake", fiatCurrency = "USD", fiatAmount = 2.50m });
        var invoice = await Create(client, key, new { amount = 1250.5, storeId, label = "Invoice 1042", memo = "Blue door" });

        async Task<string[]> Found(string q) => (await Get(client, $"/v1/pay/sessions?storeId={storeId}&q={Uri.EscapeDataString(q)}", key))
            .GetProperty("sessions").EnumerateArray().Select(s => s.GetProperty("id").GetString()!).ToArray();

        foreach (var q in new[] { "coffee", "  CAKE ", coffee, coffee[^6..], "250", "2.5", "$2.50", "2.50 usd", "250 DGB" }) Assert.Equal([coffee], await Found(q));
        foreach (var q in new[] { "1042", "blue DOOR", "1,250.5", "1250.50" }) Assert.Equal([invoice], await Found(q));
        foreach (var q in new[] { "tea", "%", "2.51", "99999999999999999999999999" }) Assert.Empty(await Found(q));
        Assert.Equal(2, (await Found(" ")).Length);
    }

    [Fact]
    public async Task A_search_never_finds_another_merchants_payment()
    {
        using var factory = PageFactory();
        var (client, key, storeId, _) = await XpubStore(factory);
        await Create(client, key, new { amount = 250, storeId, label = "Coffee" });
        var (otherKey, _) = await factory.RegisterMerchant(client);

        Assert.Equal(0, (await Get(client, "/v1/pay/sessions?q=coffee", otherKey)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Several_statuses_can_be_asked_for_at_once()
    {
        using var factory = PageFactory();
        var (client, key, storeId, _) = await XpubStore(factory);
        var ids = new[] { await Create(client, key, new { amount = 1, storeId }), await Create(client, key, new { amount = 2, storeId }), await Create(client, key, new { amount = 3, storeId }) };
        await factory.WithDb(async db =>
        {
            (await db.Sessions.FindAsync(ids[1]))!.Status = PaySessionStatus.Paid;
            (await db.Sessions.FindAsync(ids[2]))!.Status = PaySessionStatus.Confirmed;
            await db.SaveChangesAsync();
        });

        async Task<int> Total(string status) => (await Get(client, $"/v1/pay/sessions?storeId={storeId}&status={status}", key)).GetProperty("total").GetInt32();
        Assert.Equal(2, await Total("paid,confirmed"));
        Assert.Equal(1, await Total("Pending,nonsense"));
        Assert.Equal(3, await Total("nonsense"));
    }

    [Fact]
    public async Task A_shopper_sees_the_stores_name_and_the_accounts_until_the_store_has_one()
    {
        using var factory = PageFactory();
        var (client, key, storeId, _) = await XpubStore(factory);
        var id = await Create(client, key, new { amount = 1, storeId });
        async Task<string?> Name() => (await Get(client, $"/v1/pay/sessions/{id}", null)).GetProperty("merchantName").GetString();
        async Task Call(string store, string account) => await factory.WithDb(async db =>
        {
            var row = (await db.Stores.FindAsync(storeId))!;
            row.Name = store;
            (await db.Merchants.FindAsync(row.MerchantId))!.DisplayName = account;
            await db.SaveChangesAsync();
        });

        await Call("Corner Cafe", "Ann's businesses");
        Assert.Equal("Corner Cafe", await Name());
        await Call("Default Store", "Ann's businesses");
        Assert.Equal("Ann's businesses", await Name());
    }
}
