using System.Net;
using System.Text.Json;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Pay.Api.Tests;

/// <summary>A logo and photo sent with "Add your business" (specs/048 FR-044): seen by visitors only with a place an operator approved.</summary>
public class MapPlacePictureTests : IAsyncLifetime
{
    private const string Public = "/v1/pay/public/map", Operator = "/v1/pay/operator/map";
    private static readonly byte[] Logo = MapPictureTests.Jpeg(extra: [0xFF, 0xFE, 0, 6, .. "home"u8]), Photo = MapPictureTests.Jpeg(800, 450);
    private readonly MapTestHost host = new();
    private string op = "";

    public async Task InitializeAsync()
    {
        op = (await host.Operator()).Token;
        await Open(true);
    }

    public async Task DisposeAsync() => await host.DisposeAsync();

    private Task Open(bool open) => host.Send(HttpMethod.Put, $"{Operator}/open", op, new { open });

    private async Task<(HttpStatusCode Status, JsonElement Body, string Text)> Suggest(byte[]? logo, byte[]? photo)
    {
        var town = (await host.Send(HttpMethod.Get, $"{Public}/places?q=Berlin", null)).Body.EnumerateArray().First(t => t.GetProperty("cc").GetString() == "DE");
        return await host.Send(HttpMethod.Post, $"{Public}/suggestions", null, new
        {
            name = "Blue Note Records", category = "shopping", address = "Example Street 5", dgb = true, proofUrl = "https://example.org/we-take-dgb", logo, photo, sameAsChecked = true,
            town = new { name = "Berlin", cc = "DE", lat = town.GetProperty("lat").GetDouble(), lon = town.GetProperty("lon").GetDouble() },
        });
    }

    private async Task<List<MapPlacePicture>> Stored()
    {
        List<MapPlacePicture> all = [];
        await host.Factory.WithDb(async db => all = await db.MapPlacePictures.AsNoTracking().OrderBy(p => p.Kind).ToListAsync());
        return all;
    }

    /// <summary>The place as the operator has it, which is waiting.</summary>
    private async Task<JsonElement> Waiting() => (await host.Queue()).GetProperty("suggestions")[0];

    private Task<(HttpStatusCode Status, JsonElement Body, string Text)> Act(JsonElement place, string action, string? reason = null) =>
        host.Send(HttpMethod.Post, $"{Operator}/places/{place.GetProperty("id").GetString()}/{action}", op, new { version = place.GetProperty("version").GetGuid(), lat = 52.52, lon = 13.41, reason });

    private async Task<HttpStatusCode> Ask(string id, string? token = null) => (await host.Send(HttpMethod.Get, $"{Public}/pictures/{id}", token)).Status;

    [Fact]
    public async Task Pictures_wait_with_their_place_and_become_public_with_it()
    {
        Assert.Equal(HttpStatusCode.Created, (await Suggest(Logo, Photo)).Status);
        var stored = await Stored();
        Assert.Equal(["logo", "photo"], stored.Select(p => p.Kind));
        Assert.Equal(MapPictureRules.Clean(Logo, "logo"), stored[0].Jpeg);
        Assert.NotEqual(Logo, stored[0].Jpeg);

        var place = await Waiting();
        var listed = place.GetProperty("pictures").EnumerateArray().Select(p => (p.GetProperty("id").GetString(), p.GetProperty("waiting").GetBoolean())).ToHashSet();
        Assert.Equal(stored.Select(p => ((string?)p.Id, true)).ToHashSet(), listed);
        foreach (var picture in stored)
        {
            foreach (var token in new[] { null, op }) Assert.Equal(HttpStatusCode.NotFound, await Ask(picture.Id, token));
            Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Get, $"{Operator}/pictures/{picture.Id}", null)).Status);
            Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, $"{Operator}/pictures/{picture.Id}", op)).Status);
        }

        var approved = (await Act(place, "approve")).Body;
        Assert.All(approved.GetProperty("pictures").EnumerateArray(), p => Assert.False(p.GetProperty("waiting").GetBoolean()));
        var card = (await host.Send(HttpMethod.Get, $"{Public}/listings/{place.GetProperty("id").GetString()}", null)).Body;
        Assert.Equal((stored[0].Id, stored[1].Id), (card.GetProperty("logo").GetString(), card.GetProperty("photo").GetString()));
        await using (var scope = host.Factory.Services.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            var list = await services.GetRequiredService<MapSnapshot>().BuildAsync(services.GetRequiredService<DigiPayDbContext>(), services.GetRequiredService<Services.DdSurfacesGate>(), false, default);
            Assert.Equal(stored[0].Id, JsonDocument.Parse(list.Json).RootElement.GetProperty("items")[0].GetProperty("logo").GetString());
        }
        using (var answer = await host.Client.GetAsync($"{Public}/pictures/{stored[0].Id}"))
            Assert.Equal(stored[0].Jpeg, await answer.Content.ReadAsByteArrayAsync());

        // Closing the map hides them too.
        await Open(false);
        Assert.Equal(HttpStatusCode.NotFound, await Ask(stored[0].Id));
        Assert.Equal(HttpStatusCode.OK, await Ask(stored[0].Id, op));
    }

    [Fact]
    public async Task An_operator_can_take_only_the_pictures_off()
    {
        await Suggest(Logo, null);
        var place = await Waiting();
        var (status, without, _) = await Act(place, "remove-pictures");
        Assert.Equal((HttpStatusCode.OK, 0, "waiting"), (status, without.GetProperty("pictures").GetArrayLength(), without.GetProperty("status").GetString()));
        Assert.Empty(await Stored());
        Assert.Equal(HttpStatusCode.Conflict, (await Act(without, "remove-pictures")).Status);
        // What was looked at before no longer counts.
        Assert.Equal(HttpStatusCode.Conflict, (await Act(place, "approve")).Status);
        Assert.Equal(HttpStatusCode.OK, (await Act(without, "approve")).Status);
    }

    [Theory]
    [InlineData(false, "reject")]
    [InlineData(true, "remove")]
    public async Task Pictures_go_with_their_place(bool approve, string action)
    {
        await Suggest(Logo, Photo);
        var place = await Waiting();
        if (approve) place = (await Act(place, "approve")).Body;
        Assert.Equal(2, (await Stored()).Count);
        Assert.Equal(HttpStatusCode.OK, (await Act(place, action, "Not theirs")).Status);
        Assert.Empty(await Stored());
    }

    [Fact]
    public async Task What_isnt_a_picture_is_refused_and_nothing_is_stored()
    {
        foreach (var (logo, photo, field) in new[] { ("<svg onload=alert(1)>"u8.ToArray(), Photo, "logo"), (Logo, Logo, "photo"), ([], null, "logo") })
        {
            var (status, body, _) = await Suggest(logo, photo);
            Assert.Equal((HttpStatusCode.BadRequest, field), (status, body.GetProperty("field").GetString()));
        }
        Assert.Empty(await Stored());
        await host.Factory.WithDb(async db => Assert.Empty(await db.MapPlaces.ToListAsync()));
    }

    /// <summary>Random content can't get shorter on the way: the largest pictures DigiPay takes must fit in a request.</summary>
    [Fact]
    public async Task The_largest_pictures_fit()
    {
        static byte[] Fill(byte[] jpeg, int size) => [.. jpeg[..^2], .. Enumerable.Repeat((byte)0x3E, size - jpeg.Length), 0xFF, 0xD9];
        Assert.Equal(HttpStatusCode.Created, (await Suggest(Fill(MapPictureTests.Jpeg(), 40_000), Fill(Photo, 120_000))).Status);
        Assert.Equal([40_000, 120_000], (await Stored()).Select(p => p.Jpeg.Length + 18));
    }
}
