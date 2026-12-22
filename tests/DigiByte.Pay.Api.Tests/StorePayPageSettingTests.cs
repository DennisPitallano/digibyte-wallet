using System.Net;
using Microsoft.EntityFrameworkCore;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;
using static DigiByte.Pay.Api.Tests.StorefrontTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>specs/045 T008: the store pay page is off until the merchant turns it on, and needs an xpub.</summary>
public class StorePayPageSettingTests
{
    private static async Task<bool> PageOn(HttpClient client, string key, string storeId) =>
        (await Json(await client.SendAsync(PayFactory.Authed(HttpMethod.Get, $"/v1/pay/stores/{storeId}", key))))
            .GetProperty("payPageEnabled").GetBoolean();

    [Fact]
    public async Task It_is_off_until_turned_on_and_every_store_read_says_so()
    {
        using var factory = new PayFactory();
        var (client, key, storeId, _) = await XpubStore(factory, pageOn: false);
        Assert.False(await PageOn(client, key, storeId));

        var response = await PatchStore(client, key, storeId, new { payPageEnabled = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await Json(response)).GetProperty("payPageEnabled").GetBoolean());
        Assert.True(await PageOn(client, key, storeId));
        var me = await Json(await client.SendAsync(PayFactory.Authed(HttpMethod.Get, "/v1/pay/me", key)));
        Assert.True(me.GetProperty("stores")[0].GetProperty("payPageEnabled").GetBoolean());
    }

    [Fact]
    public async Task Turning_it_on_without_an_xpub_is_refused()
    {
        using var factory = new PayFactory();
        var client = factory.CreateClient();
        var (key, storeId) = await factory.RegisterMerchant(client); // a fixed-address store

        var response = await PatchStore(client, key, storeId, new { payPageEnabled = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("pay_page_needs_xpub", (await Json(response)).GetProperty("error").GetString());
        Assert.False((await factory.LoadStore(storeId))!.PayPageEnabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Leaving_the_xpub_turns_it_off(bool toAddress)
    {
        using var factory = new PayFactory();
        var (client, key, storeId, _) = await XpubStore(factory);

        (await PatchStore(client, key, storeId, new { addressOrXpub = toAddress ? PayFactory.NewAddress() : "" })).EnsureSuccessStatusCode();

        Assert.False((await factory.LoadStore(storeId))!.PayPageEnabled);
    }

    [Fact]
    public async Task A_new_xpub_keeps_it_on()
    {
        using var factory = new PayFactory();
        var (client, key, storeId, _) = await XpubStore(factory);

        (await PatchStore(client, key, storeId, new { addressOrXpub = NewXpub() })).EnsureSuccessStatusCode();

        Assert.True((await factory.LoadStore(storeId))!.PayPageEnabled);
    }

    [Fact]
    public async Task A_tablet_key_cannot_change_it()
    {
        using var factory = new PayFactory();
        var (client, key, storeId, _) = await XpubStore(factory, pageOn: false);
        var tablet = await PosKey(client, key, storeId);

        var response = await PatchStore(client, tablet, storeId, new { payPageEnabled = true });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False((await factory.LoadStore(storeId))!.PayPageEnabled);
    }

    [Fact]
    public async Task A_change_is_written_to_the_audit_log()
    {
        using var factory = new PayFactory();
        var (_, _, storeId, _) = await XpubStore(factory);

        await factory.WithDb(async db =>
        {
            var entries = await db.AuditEvents.Where(a => a.TargetId == storeId && a.Action == "store.update").ToListAsync();
            Assert.Contains(entries, a => a.Summary!.Contains("pay_page"));
        });
    }
}
