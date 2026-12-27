using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Tests;

/// <summary>SC-005: the exact place of an approximate listing can't be found from anything DigiPay gives out.</summary>
public class MapLocationLeakTests
{
    private const double Lat = 52.51234, Lon = 13.38765;

    [Fact]
    public async Task An_approximate_listings_exact_place_is_in_no_answer_and_no_record()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        // First with its address, then as an area: the earlier address must not linger anywhere.
        await host.Put(shop, MapTestHost.Listing(change: l => (l["address"], l["lat"], l["lon"]) = ("Geheimweg 7, Berlin", Lat, Lon)));
        await host.Put(shop, MapTestHost.Listing(change: l => (l["address"], l["lat"], l["lon"], l["approximate"]) = ("Geheimweg 7, Berlin", Lat, Lon, true)));
        var row = await host.Row(shop);
        Assert.Equal((Lat, Lon), (row.Lat, row.Lon));

        var op = (await host.Operator()).Token;
        var texts = new List<string>();
        async Task Collect(string url, string? token = null)
        {
            var (status, _, text) = await host.Send(HttpMethod.Get, url, token);
            Assert.Equal(HttpStatusCode.OK, status);
            texts.Add(text);
        }
        await Collect("/v1/pay/public/map/listings", op);
        await Collect("/v1/pay/operator/map", op);
        await host.Send(HttpMethod.Put, "/v1/pay/operator/map/open", op, new { open = true });
        await Collect("/v1/pay/public/map/status");
        await Collect("/v1/pay/public/map/listings");
        await Collect($"/v1/pay/public/map/listings/{row.Id}");
        texts.Add((await host.Act(shop, "hide", "Checking")).Text);
        texts.Add((await host.Act(shop, "restore", version: Guid.NewGuid())).Text);
        await Collect("/v1/pay/operator/map", op);
        await host.Factory.WithDb(async db =>
        {
            texts.Add(JsonSerializer.Serialize(await db.AuditEvents.ToListAsync()));
            texts.Add(JsonSerializer.Serialize(await db.MapOperatorActions.ToListAsync()));
        });

        var all = string.Join('\n', texts);
        Assert.Contains(row.Id, all);
        foreach (var secret in new[] { "Geheimweg", "52.5123", "13.3876" }) Assert.DoesNotContain(secret, all);
    }

    [Fact]
    public async Task Publishing_again_from_elsewhere_in_the_area_shows_the_same_point()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Send(HttpMethod.Put, "/v1/pay/operator/map/open", (await host.Operator()).Token, new { open = true });
        var points = new HashSet<(double, double, string?)>();
        (double Lat, double Lon)? centre = null;
        for (var i = 0; i < 5; i++)
        {
            // Small moves around the middle of the cell the first one landed in.
            var (lat, lon) = centre is { } c ? (c.Lat + (i - 2) * 0.001, c.Lon - (i - 2) * 0.001) : (Lat, Lon);
            await host.Put(shop, MapTestHost.Listing(change: l => (l["lat"], l["lon"], l["approximate"]) = (lat, lon, true)));
            var shown = (await host.Send(HttpMethod.Get, $"/v1/pay/public/map/listings/{(await host.Row(shop)).Id}", null)).Body;
            var point = (shown.GetProperty("lat").GetDouble(), shown.GetProperty("lon").GetDouble());
            centre ??= point;
            points.Add((point.Item1, point.Item2, shown.GetProperty("address").GetString()));
            await host.Send(HttpMethod.Delete, MapTestHost.Url(shop), shop.Token);
        }
        Assert.Single(points);
    }
}
