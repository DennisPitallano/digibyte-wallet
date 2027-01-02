using System.Net;
using System.Text.Json;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;
using static DigiByte.Pay.Api.Tests.StorefrontTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>PATCH /v1/pay/stores/{id} posItems: what a store sells often, the same on all its tablets.</summary>
public class PosItemsTests
{
    private static Task<HttpResponseMessage> Save(HttpClient client, string key, string store, object items) =>
        client.SendAsync(PayFactory.Authed(HttpMethod.Patch, $"/v1/pay/stores/{store}", key, new { posItems = items }));

    private static async Task<string> Items(HttpClient client, string key, string store)
    {
        var response = await client.SendAsync(PayFactory.Authed(HttpMethod.Get, $"/v1/pay/stores/{store}", key));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Json(response)).GetProperty("posItems").GetRawText();
    }

    [Fact]
    public async Task Items_are_cleaned_kept_and_read_by_a_tablet_that_cant_change_them()
    {
        using var factory = new PayFactory();
        var client = factory.CreateClient();
        var (key, store) = await factory.RegisterMerchant(client);
        Assert.Equal("{}", await Items(client, key, store));

        var saved = await Save(client, key, store, new { eur = new[] { new { name = " Coffee ", price = 3.504m } }, JPY = new[] { new { name = "Tea", price = 350.4m } }, USD = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        const string expected = """{"EUR":[{"name":"Coffee","price":3.50}],"JPY":[{"name":"Tea","price":350}]}""";
        Assert.Equal(expected, await Items(client, key, store));

        var tablet = await PosKey(client, key, store);
        Assert.Equal(expected, await Items(client, tablet, store));
        var me = await client.SendAsync(PayFactory.Authed(HttpMethod.Get, "/v1/pay/me", tablet));
        Assert.Equal(expected, (await Json(me)).GetProperty("stores")[0].GetProperty("posItems").GetRawText());
        Assert.Equal(HttpStatusCode.Forbidden, (await Save(client, tablet, store, new { })).StatusCode);

        // Another change leaves them; {} clears them.
        await client.SendAsync(PayFactory.Authed(HttpMethod.Patch, $"/v1/pay/stores/{store}", key, new { name = "Renamed" }));
        Assert.Equal(expected, await Items(client, key, store));
        await Save(client, key, store, new { });
        Assert.Equal("{}", await Items(client, key, store));
    }

    [Theory]
    [InlineData("""{"XYZ":[{"name":"Tea","price":1}]}""")]
    [InlineData("""{"EUR":[{"name":"","price":1}]}""")]
    [InlineData("""{"EUR":[{"name":"A name that is much too long","price":1}]}""")]
    [InlineData("""{"EUR":[{"name":"Tea","price":0}]}""")]
    [InlineData("""{"EUR":[{"name":"Tea","price":-2}]}""")]
    [InlineData("""{"EUR":[{"name":"Tea","price":0.001}]}""")]
    [InlineData("""{"EUR":[{"name":"Tea","price":1},{"name":"tea","price":2}]}""")]
    [InlineData("""{"EUR":[{"name":"Tea","price":1}],"eur":[{"name":"Tea","price":1}]}""")]
    public async Task Bad_items_are_refused_and_change_nothing(string items)
    {
        using var factory = new PayFactory();
        var client = factory.CreateClient();
        var (key, store) = await factory.RegisterMerchant(client);
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(client, key, store, JsonSerializer.Deserialize<JsonElement>(items))).StatusCode);
        Assert.Equal("{}", await Items(client, key, store));
    }

    [Fact]
    public async Task A_currency_holds_twelve()
    {
        using var factory = new PayFactory();
        var client = factory.CreateClient();
        var (key, store) = await factory.RegisterMerchant(client);
        object Many(int n) => new { EUR = Enumerable.Range(1, n).Select(i => new { name = $"Item {i}", price = i }) };
        Assert.Equal(HttpStatusCode.OK, (await Save(client, key, store, Many(12))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(client, key, store, Many(13))).StatusCode);
    }
}
