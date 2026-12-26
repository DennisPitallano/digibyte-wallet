using System.Net;
using System.Text.Json;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Tests;

/// <summary>What operators see and do (specs/048 contracts/api.md, "Operator").</summary>
public class MapOperatorEndpointTests
{
    private const string Page = "/v1/pay/operator/map";
    private static int Count(JsonElement queue, string name) => queue.GetProperty("counts").GetProperty(name).GetInt32();

    [Fact]
    public async Task Everyone_else_gets_the_same_404_as_for_an_unknown_address()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        var row = await host.Row(shop);
        var op = await host.Operator();
        await host.Factory.WithDb(async db =>
        {
            var key = await db.ApiKeys.FirstAsync(k => k.MerchantId == shop.Id);
            (key.Kind, key.StoreId) = (ApiKeyKind.Pos, shop.StoreId);
            await db.SaveChangesAsync();
        });

        var unknown = await host.Send(HttpMethod.Get, "/v1/pay/nothing-here", null);
        foreach (var token in new[] { null, op.ApiKey, shop.Token, shop.ApiKey, "dps_made_up" })
            foreach (var (method, url, body) in new (HttpMethod, string, object?)[]
            {
                (HttpMethod.Get, Page, null),
                (HttpMethod.Post, $"{Page}/listings/{row.Id}/hide", new { version = row.Version, reason = "x" }),
                (HttpMethod.Post, $"{Page}/listings/{row.Id}/hide", "not an object"),
                (HttpMethod.Post, $"{Page}/listings/{row.Id}/hide", null),
                (HttpMethod.Post, $"{Page}/listings/lst_none/restore", new { }),
                (HttpMethod.Put, $"{Page}/open", new { open = true }),
                (HttpMethod.Put, $"{Page}/open", "junk"),
            })
            {
                var answer = await host.Send(method, url, token, body);
                Assert.Equal((unknown.Status, unknown.Text), (answer.Status, answer.Text));
            }
        Assert.Equal(row.Version, (await host.Row(shop)).Version);
        await host.Factory.WithDb(async db => { Assert.False(await MapVisibility.IsOpenAsync(db)); Assert.Empty(await db.MapOperatorActions.ToListAsync()); });
    }

    [Fact]
    public async Task New_listings_wait_oldest_first_and_only_a_new_name_or_place_brings_one_back()
    {
        await using var host = new MapTestHost();
        var first = await host.Merchant();
        var second = await host.Merchant();
        await host.Put(first, MapTestHost.Listing(change: l => l["name"] = "First"));
        await host.Put(second, MapTestHost.Listing(change: l => l["name"] = "Second"));
        await host.Put(first, MapTestHost.Listing(change: l => { l["name"] = "First"; l["description"] = "Edited later"; }));

        var queue = await host.Queue();
        Assert.Equal(["First", "Second"], queue.GetProperty("toLookOver").EnumerateArray().Select(i => i.GetProperty("name").GetString()!));
        Assert.Equal((2, 0), (Count(queue, "toLookOver"), Count(queue, "hidden")));

        Assert.Equal(HttpStatusCode.OK, (await host.Act(first, "reviewed")).Status);
        Assert.Equal(1, Count(await host.Queue(), "toLookOver"));
        Assert.True(await host.IsPublic(first));

        async Task Change(string field, object? value, int waiting)
        {
            await host.Put(first, MapTestHost.Listing(change: l => { l["name"] = "First"; l[field] = value; }));
            Assert.Equal(waiting, Count(await host.Queue(), "toLookOver"));
            await host.Put(first, MapTestHost.Listing(change: l => l["name"] = "First"));
            await host.Act(first, "reviewed");
        }
        await Change("description", "Other", 1);
        await Change("phone", "123", 1);
        await Change("name", "Renamed", 2);
        await Change("address", "Elsewhere 1", 2);
        await Change("lat", 48.1, 2);
        await Change("approximate", true, 2);
        await Change("country", "AT", 2);
    }

    [Fact]
    public async Task An_action_on_an_older_version_is_refused_with_the_current_one()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        var seen = (await host.Row(shop)).Version;
        await host.Put(shop, MapTestHost.Listing(change: l => l["name"] = "Changed since"));

        foreach (var action in new[] { "reviewed", "hide" })
        {
            var answer = await host.Act(shop, action, "Reason", seen);
            Assert.Equal((HttpStatusCode.Conflict, "changed"), (answer.Status, answer.Body.GetProperty("error").GetString()));
            Assert.Equal("Changed since", answer.Body.GetProperty("current").GetProperty("name").GetString());
        }
        var row = await host.Row(shop);
        Assert.Equal(HttpStatusCode.Conflict, (await host.Send(HttpMethod.Post, $"{Page}/listings/{row.Id}/reviewed", (await host.Operator()).Token, new { })).Status);
        await host.Factory.WithDb(async db => Assert.Empty(await db.MapOperatorActions.ToListAsync()));
        Assert.True(await host.IsPublic(shop));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("long")]
    public async Task Hiding_needs_a_reason(string? reason)
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        var answer = await host.Act(shop, "hide", reason == "long" ? new string('x', 281) : reason);
        Assert.Equal((HttpStatusCode.BadRequest, "reason"), (answer.Status, answer.Body.GetProperty("field").GetString()));
        Assert.True(await host.IsPublic(shop));
    }

    [Fact]
    public async Task Every_action_is_recorded_with_who_when_and_why()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        await host.Act(shop, "reviewed");
        await host.Act(shop, "hide", "Closed for good");
        await host.Act(shop, "restore", "Open again");
        var op = await host.Operator();
        await host.Send(HttpMethod.Put, $"{Page}/open", op.Token, new { open = true });
        await host.Send(HttpMethod.Put, $"{Page}/open", op.Token, new { open = true });
        await host.Send(HttpMethod.Put, $"{Page}/open", op.Token, new { open = false });

        var id = (await host.Row(shop)).Id;
        await host.Factory.WithDb(async db =>
        {
            var actions = await db.MapOperatorActions.OrderBy(a => a.CreatedAt).ToListAsync();
            Assert.Equal(["reviewed", "hide", "restore", "open_map", "close_map"], actions.Select(a => a.Action));
            Assert.Equal([null, "Closed for good", "Open again", null, null], actions.Select(a => a.Reason));
            Assert.Equal([id, id, id, null, null], actions.Select(a => a.TargetId));
            Assert.Equal([shop.Id, shop.Id, shop.Id, null, null], actions.Select(a => a.TargetMerchantId));
            Assert.All(actions, a => Assert.Equal(op.Id, a.OperatorMerchantId));
            // Merchants can read their own audit log; operators' actions are not in it.
            Assert.DoesNotContain(await db.AuditEvents.ToListAsync(), a => a.Summary?.Contains("Closed for good") == true);
        });
    }

    [Fact]
    public async Task Opening_and_closing_changes_what_the_public_may_see()
    {
        await using var host = new MapTestHost();
        var op = await host.Operator();
        Assert.False((await host.Queue()).GetProperty("open").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Send(HttpMethod.Put, $"{Page}/open", op.Token, new { })).Status);
        await host.Send(HttpMethod.Put, $"{Page}/open", op.Token, new { open = true });
        Assert.True((await host.Queue()).GetProperty("open").GetBoolean());
        await host.Send(HttpMethod.Put, $"{Page}/open", op.Token, new { open = false });
        await host.Factory.WithDb(async db => Assert.False(await MapVisibility.IsOpenAsync(db)));
    }

    [Fact]
    public async Task Other_listings_of_an_account_with_a_hidden_one_are_flagged_even_after_its_store_is_gone()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        var innocent = await host.Merchant();
        var created = await host.Send(HttpMethod.Post, "/v1/pay/stores", shop.Token, new { name = "Second" });
        var second = shop with { StoreId = created.Body.GetProperty("id").GetString()! };
        await host.Factory.WithDb(async db =>
        {
            (await db.Stores.FirstAsync(s => s.Id == second.StoreId)).ReceiveAddress = PayFactory.NewAddress();
            await db.SaveChangesAsync();
        });
        foreach (var who in new[] { shop, second, innocent }) await host.Put(who, MapTestHost.Listing());

        async Task<Dictionary<string, bool>> Flags() => (await host.Queue()).GetProperty("toLookOver").EnumerateArray()
            .ToDictionary(i => i.GetProperty("id").GetString()!, i => i.GetProperty("accountHasHidden").GetBoolean());
        var (secondId, innocentId) = ((await host.Row(second)).Id, (await host.Row(innocent)).Id);
        Assert.DoesNotContain(true, (await Flags()).Values);

        await host.Act(shop, "hide", "Fake");
        Assert.True((await Flags())[secondId]);
        Assert.False((await Flags())[innocentId]);
        Assert.False((await host.Queue()).GetProperty("hidden")[0].GetProperty("accountHasHidden").GetBoolean());

        await host.Send(HttpMethod.Delete, $"/v1/pay/stores/{shop.StoreId}", shop.Token);
        Assert.True((await Flags())[secondId]);
        Assert.False((await Flags())[innocentId]);
    }

    [Fact]
    public async Task Items_say_nothing_about_the_account_or_how_it_is_paid()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        var text = (await host.Queue()).GetRawText();
        var address = (await host.Factory.LoadStore(shop.StoreId))!.ReceiveAddress!;
        foreach (var secret in new[] { shop.Id, shop.StoreId, address }) Assert.DoesNotContain(secret, text);
    }
}
