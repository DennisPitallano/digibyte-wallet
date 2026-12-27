using System.Net;

namespace DigiByte.Pay.Api.Tests;

/// <summary>Hidden stays hidden until an operator restores it (specs/048 FR-026).</summary>
public class MapHiddenListingTests
{
    [Fact]
    public async Task Nothing_a_merchant_does_makes_a_hidden_listing_public()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        Assert.Equal(HttpStatusCode.OK, (await host.Act(shop, "hide", "Not a real shop")).Status);

        async Task StillHidden(string after)
        {
            Assert.False(await host.IsPublic(shop), after);
            Assert.Equal("hidden", (await host.Get(shop)).Body.GetProperty("state").GetString());
        }
        await StillHidden("hide");
        Assert.Equal("Not a real shop", (await host.Get(shop)).Body.GetProperty("hiddenReason").GetString());

        Assert.Equal(HttpStatusCode.OK, (await host.Put(shop, MapTestHost.Listing(publish: false, l => l["name"] = "Corrected"))).Status);
        await StillHidden("edit");
        var publish = await host.Put(shop, MapTestHost.Listing());
        Assert.Equal((HttpStatusCode.Conflict, "hidden"), (publish.Status, publish.Body.GetProperty("error").GetString()));
        Assert.Equal("Corrected", (await host.Row(shop)).Name);
        await host.Send(HttpMethod.Post, MapTestHost.Url(shop, "/confirm"), shop.Token);
        await StillHidden("confirm");
        await host.Send(HttpMethod.Delete, MapTestHost.Url(shop), shop.Token);
        await StillHidden("remove");
        await host.Put(shop, MapTestHost.Listing(publish: false));
        await StillHidden("recreate");
        Assert.Equal(HttpStatusCode.Conflict, (await host.Put(shop, MapTestHost.Listing())).Status);

        // Its content was removed, so restoring gives a draft; publishing works again.
        Assert.Equal(HttpStatusCode.OK, (await host.Act(shop, "restore")).Status);
        Assert.Equal("draft", (await host.Get(shop)).Body.GetProperty("state").GetString());
        Assert.False(await host.IsPublic(shop));
        await host.Put(shop, MapTestHost.Listing());
        Assert.True(await host.IsPublic(shop));
    }

    [Fact]
    public async Task Restoring_an_edited_listing_makes_it_public_again()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        await host.Act(shop, "hide", "Wrong name");
        await host.Put(shop, MapTestHost.Listing(publish: false, l => l["name"] = "Right name"));
        await host.Act(shop, "restore");
        Assert.True(await host.IsPublic(shop));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await host.Get(shop)).Body.GetProperty("hiddenReason").ValueKind);
        Assert.Equal(0, (await host.Queue()).GetProperty("counts").GetProperty("toLookOver").GetInt32());
    }

    [Fact]
    public async Task A_merchant_can_ask_again_after_each_answer()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        async Task<(HttpStatusCode, bool)> Ask()
        {
            var (status, body, _) = await host.Send(HttpMethod.Post, MapTestHost.Url(shop, "/request-review"), shop.Token);
            return (status, status == HttpStatusCode.OK && body.GetProperty("reviewRequested").GetBoolean());
        }

        Assert.Equal(HttpStatusCode.Conflict, (await Ask()).Item1);
        await host.Act(shop, "hide", "First reason");
        Assert.Equal((HttpStatusCode.OK, true), await Ask());
        var before = await host.Row(shop);
        Assert.Equal((HttpStatusCode.OK, true), await Ask());
        Assert.Equal((before.Version, before.ReviewRequestedAt), ((await host.Row(shop)).Version, (await host.Row(shop)).ReviewRequestedAt));

        // Keeping it hidden is an answer, with a new reason.
        await host.Act(shop, "hide", "Second reason");
        var state = (await host.Get(shop)).Body;
        Assert.Equal(("Second reason", false), (state.GetProperty("hiddenReason").GetString(), state.GetProperty("reviewRequested").GetBoolean()));
        Assert.Equal((HttpStatusCode.OK, true), await Ask());
        await host.Act(shop, "restore");
        Assert.False((await host.Get(shop)).Body.GetProperty("reviewRequested").GetBoolean());
    }
}
