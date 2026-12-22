using System.Net;
using DigiByte.Pay.Api.Data;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;
using static DigiByte.Pay.Api.Tests.StorefrontCalls;
using static DigiByte.Pay.Api.Tests.StorefrontTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>specs/045 T010: the two public store pay page endpoints (contracts/api.md).</summary>
public class StorefrontEndpointTests
{
    private static async Task<string?> Error(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        return (await Json(response)).GetProperty("error").GetString();
    }

    [Fact]
    public async Task The_page_returns_only_what_a_shopper_needs()
    {
        using var factory = PageFactory();
        var (client, _, storeId, _) = await XpubStore(factory);

        var page = await Json(await Page(client, storeId));

        Assert.Equal(["available", "currency", "network", "rateAvailable", "storeName"],
            page.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.True(page.GetProperty("available").GetBoolean());
        Assert.Equal("USD", page.GetProperty("currency").GetString());
        Assert.True(page.GetProperty("rateAvailable").GetBoolean());
        Assert.Equal("Test Shop", page.GetProperty("storeName").GetString());
    }

    [Theory]
    [InlineData("PHP", "PHP")]
    [InlineData("DGB", "DGB")]
    public async Task The_page_uses_the_stores_currency(string saved, string shown)
    {
        using var factory = PageFactory();
        var (client, key, storeId, _) = await XpubStore(factory);
        (await PatchStore(client, key, storeId, new { defaultCurrency = saved })).EnsureSuccessStatusCode();

        Assert.Equal(shown, (await Json(await Page(client, storeId))).GetProperty("currency").GetString());
    }

    [Fact]
    public async Task A_page_that_is_off_says_so_and_takes_nothing()
    {
        using var factory = PageFactory();
        var (client, _, storeId, _) = await XpubStore(factory, pageOn: false);

        Assert.False((await Json(await Page(client, storeId))).GetProperty("available").GetBoolean());
        Assert.Equal("pay_page_off", await Error(await Checkout(client, storeId, null), HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task An_unknown_store_is_not_found()
    {
        using var factory = PageFactory();
        var client = factory.CreateClient();

        Assert.Equal("not_found", await Error(await Page(client, "sto_nothing"), HttpStatusCode.NotFound));
        Assert.Equal("not_found", await Error(await Checkout(client, "sto_nothing", null), HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task A_checkout_is_an_ordinary_payment_priced_by_the_server()
    {
        using var factory = PageFactory();
        var (client, _, storeId, xpub) = await XpubStore(factory);

        var response = await Checkout(client, storeId, new { amount = "25.00", unit = "USD", note = "  Table\t4 \u0007 " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await Json(response)).GetProperty("sessionId").GetString()!;
        var s = await Load(factory, id);
        Assert.Equal(AddressAt(xpub, 0), s.Address);
        Assert.Equal(2500L * 100_000_000, s.AmountSatoshis); // $25 at $0.01 a DGB
        Assert.Equal("USD", s.FiatCurrency);
        Assert.Equal(25m, s.FiatAmount);
        Assert.Equal(0.01m, s.DgbPriceAtCreation);
        Assert.Equal("Table4", s.ShopperNote!.Replace(" ", ""));
        Assert.DoesNotContain(s.ShopperNote!, char.IsControl);
        Assert.Equal("storefront", s.Source);
        Assert.Equal("DGB", s.Currency);
        Assert.InRange((s.ExpiresAt - s.CreatedAt).TotalMinutes, 9.9, 10.1);
    }

    [Fact]
    public async Task A_digidollar_store_offers_the_choice_without_making_a_dd_address()
    {
        using var factory = PageFactory(new Dictionary<string, string?> { [DigiByte.Pay.Api.Services.DdSurfacesGate.ConfigKey] = "true" });
        var (client, key, storeId) = await DdStore(factory);
        (await PatchStore(client, key, storeId, new { addressOrXpub = NewXpub(), payPageEnabled = true, defaultCurrency = "DD" }))
            .EnsureSuccessStatusCode();

        var s = await Load(factory, await NewCheckout(client, storeId));

        Assert.True(s.BuyerChoice);
        Assert.Equal("DGB", s.Currency);
        Assert.Equal(0, await DdAddressCount(factory));
        await factory.WithDb(async db => Assert.Equal(["DGB"], await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .ToArrayAsync(db.SessionOptions.Where(o => o.SessionId == s.Id).Select(o => o.Currency))));
    }

    [Theory]
    [InlineData("", "USD", null, "invalid_amount")]
    [InlineData("abc", "USD", null, "invalid_amount")]
    [InlineData("-5", "USD", null, "invalid_amount")]
    [InlineData("0", "USD", null, "invalid_amount")]
    [InlineData("1,000", "USD", null, "invalid_amount")]
    [InlineData("1.005", "USD", null, "invalid_amount")]
    [InlineData("0.0005", "USD", null, "invalid_amount")]
    [InlineData("10000.01", "USD", null, "out_of_range")]
    [InlineData("10", "PHP", null, "invalid_unit")]
    [InlineData("10", "DGB", null, "invalid_unit")]
    [InlineData("10", "USD", "1234567890123456789012345678901234567890123456789012345678901", "invalid_note")]
    public async Task Bad_input_is_refused(string amount, string unit, string? note, string error)
    {
        using var factory = PageFactory();
        var (client, _, storeId, _) = await XpubStore(factory);

        Assert.Equal(error, await Error(await Checkout(client, storeId, new { amount, unit, note }), HttpStatusCode.BadRequest));
    }

    [Theory]
    [InlineData("0.1", null)]
    [InlineData("0.09999999", "out_of_range")]
    [InlineData("1000000", null)] // $10,000 at $0.01
    [InlineData("1000001", "out_of_range")]
    public async Task A_dgb_store_takes_dgb_within_bounds(string amount, string? error)
    {
        using var factory = PageFactory();
        var (client, key, storeId, _) = await XpubStore(factory);
        (await PatchStore(client, key, storeId, new { defaultCurrency = "DGB" })).EnsureSuccessStatusCode();

        var response = await Checkout(client, storeId, new { amount, unit = "DGB" });

        if (error is null) Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        else Assert.Equal(error, await Error(response, HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task With_no_rate_only_dgb_is_taken()
    {
        using var factory = PageFactory();
        factory.Rates.Down = true;
        var (client, _, storeId, _) = await XpubStore(factory);

        Assert.False((await Json(await Page(client, storeId))).GetProperty("rateAvailable").GetBoolean());
        Assert.Equal("no_rate", await Error(await Checkout(client, storeId, null), HttpStatusCode.ServiceUnavailable));
        Assert.Equal("out_of_range",
            await Error(await Checkout(client, storeId, new { amount = "10000001", unit = "DGB" }), HttpStatusCode.BadRequest));
        var s = await Load(factory, await NewCheckout(client, storeId, body: new { amount = "10000000", unit = "DGB" }));
        Assert.Null(s.FiatCurrency);
    }
}
