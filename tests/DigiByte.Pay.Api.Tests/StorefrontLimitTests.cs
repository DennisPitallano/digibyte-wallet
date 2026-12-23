using System.Net;
using DigiByte.Pay.Api.Data;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;
using static DigiByte.Pay.Api.Tests.StorefrontCalls;
using static DigiByte.Pay.Api.Tests.StorefrontTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>specs/045 T011: limits, the open cap and which address a storefront checkout may use again.</summary>
public class StorefrontLimitTests
{
    private static async Task<PaySession> Next(PayFactory factory, HttpClient client, string storeId) =>
        await Load(factory, await NewCheckout(client, storeId));

    [Fact]
    public async Task A_visitor_gets_five_a_minute_and_refused_input_does_not_count()
    {
        using var factory = PageFactory();
        var (client, _, storeId, _) = await XpubStore(factory);
        for (var i = 0; i < 6; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await Checkout(client, storeId, new { amount = "no", unit = "USD" })).StatusCode);
        for (var i = 0; i < 5; i++) await NewCheckout(client, storeId);

        var sixth = await Checkout(client, storeId, null);

        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        Assert.Equal("too_many_requests", (await Json(sixth)).GetProperty("error").GetString());
        Assert.True(sixth.Headers.RetryAfter!.Delta > TimeSpan.Zero);
        await NewCheckout(client, storeId, visitor: 2);
    }

    [Fact]
    public async Task At_most_fifteen_are_open_and_a_store_gets_twenty_a_minute()
    {
        using var factory = PageFactory();
        var (client, _, storeId, _) = await XpubStore(factory);
        var ids = new List<string>();
        for (var i = 0; i < 15; i++) ids.Add(await NewCheckout(client, storeId, visitor: 1 + i / 5));

        var busy = await Checkout(client, storeId, null, visitor: 9);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, busy.StatusCode);
        Assert.Equal("busy", (await Json(busy)).GetProperty("error").GetString());
        Assert.NotNull(busy.Headers.RetryAfter);

        // Paid ones are no longer open: five more fit, then the store's 20 a minute are used up.
        await factory.WithDb(async db =>
        {
            foreach (var s in db.Sessions.ToList().Take(10)) s.Status = PaySessionStatus.Voided;
            await db.SaveChangesAsync();
        });
        for (var i = 0; i < 4; i++) await NewCheckout(client, storeId, visitor: 20 + i);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Checkout(client, storeId, null, visitor: 30)).StatusCode);
    }

    [Fact]
    public async Task With_fifteen_unused_addresses_the_oldest_expired_one_is_used_again()
    {
        using var factory = PageFactory();
        var (client, _, storeId, xpub) = await XpubStore(factory);
        var old = await Seed(factory, storeId, xpub, 15);

        var s = await Next(factory, client, storeId);

        Assert.Equal(old[0].Address, s.Address);
        Assert.Equal(old[0].AddressIndex, s.AddressIndex);
        Assert.Equal(15, (await factory.LoadStore(storeId))!.NextAddressIndex);
        // Now open, so the next one takes the second oldest.
        Assert.Equal(old[1].Address, (await Next(factory, client, storeId)).Address);
    }

    [Fact]
    public async Task With_fourteen_a_new_address_is_taken()
    {
        using var factory = PageFactory();
        var (client, _, storeId, xpub) = await XpubStore(factory);
        await Seed(factory, storeId, xpub, 14);

        Assert.Equal(AddressAt(xpub, 14), (await Next(factory, client, storeId)).Address);
    }

    [Theory]
    [InlineData("pos")]
    [InlineData(null)]
    public async Task Tablet_and_api_payments_are_never_counted_or_reused(string? source)
    {
        using var factory = PageFactory();
        var (client, _, storeId, xpub) = await XpubStore(factory);
        await Seed(factory, storeId, xpub, 20, source: source);

        Assert.Equal(AddressAt(xpub, 20), (await Next(factory, client, storeId)).Address);
    }

    [Fact]
    public async Task Addresses_of_an_earlier_xpub_are_left_alone()
    {
        using var factory = PageFactory();
        var (client, key, storeId, xpub) = await XpubStore(factory);
        await Seed(factory, storeId, xpub, 15);
        var next = NewXpub();
        (await PatchStore(client, key, storeId, new { addressOrXpub = next })).EnsureSuccessStatusCode();

        Assert.Equal(AddressAt(next, 0), (await Next(factory, client, storeId)).Address);
    }

    [Fact]
    public async Task An_address_below_the_last_paid_one_does_not_count()
    {
        using var factory = PageFactory();
        var (client, _, storeId, xpub) = await XpubStore(factory);
        await Seed(factory, storeId, xpub, 15);
        await Seed(factory, storeId, xpub, 1, (s, _) => { s.Status = PaySessionStatus.Confirmed; s.PaidTxid = "aa"; }, source: "pos");

        Assert.Equal(AddressAt(xpub, 16), (await Next(factory, client, storeId)).Address);
    }

    [Fact]
    public async Task Voided_unpaid_ones_can_be_used_again_but_never_ones_that_received_dgb()
    {
        using var factory = PageFactory();
        var (client, _, storeId, xpub) = await XpubStore(factory);
        var old = await Seed(factory, storeId, xpub, 16, (s, i) =>
        {
            if (i == 1) s.Status = PaySessionStatus.Voided;
        });
        // The oldest has money on the chain that DigiPay never recorded.
        factory.Chain.Pay(old[0].Address, 5, confirmations: 1);

        Assert.Equal(old[1].Address, (await Next(factory, client, storeId)).Address);
    }

    [Fact]
    public async Task A_digidollar_paid_one_is_used_again_only_after_its_watch_ends()
    {
        using var factory = PageFactory();
        var (client, _, storeId, xpub) = await XpubStore(factory);
        // Paid in DigiDollar: the payment's own address is the DD one; its DGB address is on the DGB option.
        var old = await Seed(factory, storeId, xpub, 15, (s, i) =>
        {
            if (i > 1) return;
            s.Status = PaySessionStatus.Confirmed;
            s.Currency = "DD";
            s.LockedAt = DateTime.UtcNow.AddDays(-5);
            s.PaidTxid = "dd" + i;
            if (i == 1) s.ExpiresAt = DateTime.UtcNow.AddDays(-4);
        });
        await factory.WithDb(async db =>
        {
            foreach (var s in old.Take(2))
            {
                db.SessionOptions.Add(new PaySessionOption { SessionId = s.Id, Currency = "DGB", Address = s.Address, AmountSatoshis = 1 });
                var row = (await db.Sessions.FindAsync(s.Id))!;
                row.Address = TestDdKeys.Address(s.AddressIndex);
                db.Entry(row).Property(x => x.BuyerChoice).CurrentValue = true;
            }
            await db.SaveChangesAsync();
        });

        // Index 0 is still watched (it expired an hour ago), index 1 is not.
        Assert.Equal(old[1].Address, (await Next(factory, client, storeId)).Address);
    }

    [Fact]
    public async Task With_the_explorer_down_nothing_is_used_again()
    {
        using var factory = PageFactory();
        var (client, _, storeId, xpub) = await XpubStore(factory);
        await Seed(factory, storeId, xpub, 15);
        factory.Chain.Down = true;

        Assert.Equal(AddressAt(xpub, 15), (await Next(factory, client, storeId)).Address);
    }

    [Fact]
    public async Task A_slow_explorer_does_not_hold_the_shopper()
    {
        using var factory = PageFactory();
        var (client, _, storeId, xpub) = await XpubStore(factory);
        await Seed(factory, storeId, xpub, 15);
        factory.Chain.Delay = TimeSpan.FromSeconds(60);

        var started = DateTime.UtcNow;
        var s = await Next(factory, client, storeId);

        Assert.Equal(AddressAt(xpub, 15), s.Address);
        Assert.InRange((DateTime.UtcNow - started).TotalSeconds, 0, 15);
    }

    [Fact]
    public async Task At_most_three_addresses_are_checked()
    {
        using var factory = PageFactory();
        var (client, _, storeId, xpub) = await XpubStore(factory);
        var old = await Seed(factory, storeId, xpub, 15);
        foreach (var s in old.Take(3)) factory.Chain.Pay(s.Address, 5, confirmations: 1);

        Assert.Equal(AddressAt(xpub, 15), (await Next(factory, client, storeId)).Address);
    }
}
