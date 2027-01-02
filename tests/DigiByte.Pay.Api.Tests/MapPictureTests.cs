using System.Net;
using System.Text;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Pay.Api.Tests;

/// <summary>A merchant's logo and photo on the map (specs/048 contracts/api.md, "Pictures").</summary>
public class MapPictureTests
{
    private const string Public = "/v1/pay/public/map";

    private static byte[] Part(byte marker, params byte[] content) => [0xFF, marker, (byte)((content.Length + 2) >> 8), (byte)(content.Length + 2), .. content];
    private static byte[] Size(int width, int height) => Part(0xC0, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 3, 1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1);

    /// <summary>The parts of a JPEG, which is all DigiPay looks at. <paramref name="ink"/> tells two of them apart.</summary>
    internal static byte[] Jpeg(int width = 256, int height = 256, byte[]? extra = null, byte ink = 0x12, byte[]? after = null) =>
    [
        0xFF, 0xD8, .. Part(0xE0, [.. "JFIF\0"u8, 1, 1, 0, 0, 1, 0, 1, 0, 0]), .. extra ?? [], .. Part(0xDB, new byte[65]), .. Size(width, height), .. Part(0xC4, new byte[20]),
        .. Part(0xDA, 3, 1, 0, 2, 0x11, 3, 0x11, 0, 63, 0), ink, 0xFF, 0x00, 0x34, 0xFF, 0xD0, 0x56, 0xFF, 0xD9, .. after ?? [],
    ];

    [Fact]
    public void Everything_a_camera_adds_is_left_out_and_the_picture_stays()
    {
        var exif = Part(0xE1, [.. "Exif\0\0GPS 52.5123 13.3876"u8]);
        var note = Part(0xFE, [.. "taken at home"u8]);
        var clean = MapPictureRules.Clean(Jpeg(extra: [.. exif, .. note], after: [.. "<script>hidden</script>"u8]), MapPicture.Logo)!;

        var text = Encoding.Latin1.GetString(clean);
        foreach (var gone in new[] { "Exif", "GPS", "home", "script", "JFIF" }) Assert.DoesNotContain(gone, text);
        Assert.Equal([0xFF, 0xD8, 0xFF, 0xDB], clean[..4]);
        Assert.Equal([0x12, 0xFF, 0x00, 0x34, 0xFF, 0xD0, 0x56, 0xFF, 0xD9], clean[^9..]);
        Assert.Equal(clean, MapPictureRules.Clean(clean, MapPicture.Logo));
    }

    public static TheoryData<string, byte[]?> Refused()
    {
        var whole = Jpeg();
        return new()
        {
            { "logo", null }, { "logo", [] }, { "logo", "<svg onload=alert(1)>"u8.ToArray() }, { "logo", [0x89, .. "PNG\r\n"u8] },
            { "logo", Jpeg(800, 450) }, { "photo", Jpeg() }, { "photo", Jpeg(65535, 65535) },
            { "logo", whole[..^2] }, { "logo", whole[..60] }, { "logo", [0xFF, 0xD8, 0xFF, 0xD9] },
            { "logo", Jpeg(extra: Size(256, 256)) }, { "logo", Jpeg(extra: [0xFF, 0xC3, 0, 2]) }, { "logo", Jpeg(extra: [0xFF, 0xE1, 0, 1]) }, { "logo", Jpeg(extra: [0xFF, 0xE1, 0xFF, 0xFF]) },
            { "logo", Jpeg(extra: [.. Part(0xFE, new byte[40_000])]) }, { "banner", whole },
        };
    }

    [Theory, MemberData(nameof(Refused))]
    public void Anything_else_is_refused(string kind, byte[]? file) => Assert.Null(MapPictureRules.Clean(file, kind));

    private static Task<(HttpStatusCode Status, System.Text.Json.JsonElement Body, string Text)> Add(MapTestHost host, MapAccount shop, string kind, byte[] jpeg) =>
        host.Send(HttpMethod.Put, MapTestHost.Url(shop, $"/pictures/{kind}"), shop.Token, new { jpeg });

    private static async Task<(string? Logo, string? Photo)> OnMap(MapTestHost host)
    {
        // Made anew, as the shared list is kept for a minute.
        await using var scope = host.Factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var list = await services.GetRequiredService<MapSnapshot>().BuildAsync(services.GetRequiredService<DigiPayDbContext>(), services.GetRequiredService<Services.DdSurfacesGate>(), false, default);
        var item = System.Text.Json.JsonDocument.Parse(list.Json).RootElement.GetProperty("items")[0];
        var card = (await host.Send(HttpMethod.Get, $"{Public}/listings/{item.GetProperty("id").GetString()}", null)).Body;
        foreach (var kind in new[] { "logo", "photo" }) Assert.Equal(item.GetProperty(kind).GetString(), card.GetProperty(kind).GetString());
        return (item.GetProperty("logo").GetString(), item.GetProperty("photo").GetString());
    }

    private static async Task<string> IdOf(MapTestHost host, string kind)
    {
        var id = "";
        await host.Factory.WithDb(async db => id = await db.MapPictures.Where(p => p.Kind == kind).Select(p => p.Id).SingleAsync());
        return id;
    }

    private static async Task<(MapTestHost Host, MapAccount Shop)> Published()
    {
        var host = new MapTestHost();
        await host.Send(HttpMethod.Put, "/v1/pay/operator/map/open", (await host.Operator()).Token, new { open = true });
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        await host.Act(shop, "reviewed");
        return (host, shop);
    }

    [Fact]
    public async Task A_picture_is_public_only_after_an_operator_looked_at_it_and_only_with_its_listing()
    {
        var (host, shop) = await Published();
        await using var _ = host;
        var op = (await host.Operator()).Token;

        var state = await Add(host, shop, "logo", Jpeg());
        Assert.Equal(HttpStatusCode.OK, state.Status);
        Assert.True(state.Body.GetProperty("logo").GetProperty("waiting").GetBoolean());
        Assert.Equal(MapPictureRules.Clean(Jpeg(), "logo"), state.Body.GetProperty("logo").GetProperty("jpeg").GetBytesFromBase64());
        var id = await IdOf(host, "logo");

        // Waiting: its merchant and operators only. The listing itself stays on the map.
        Assert.True(await host.IsPublic(shop));
        Assert.Equal((null, null), await OnMap(host));
        foreach (var token in new[] { null, shop.Token, op }) Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Get, $"{Public}/pictures/{id}", token)).Status);
        foreach (var token in new[] { null, shop.Token }) Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Get, $"/v1/pay/operator/map/pictures/{id}", token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, $"/v1/pay/operator/map/pictures/{id}", op)).Status);
        var waiting = (await host.Queue()).GetProperty("toLookOver")[0].GetProperty("pictures")[0];
        Assert.Equal((id, "logo", true), (waiting.GetProperty("id").GetString(), waiting.GetProperty("kind").GetString(), waiting.GetProperty("waiting").GetBoolean()));

        await host.Act(shop, "reviewed");
        Assert.Equal((id, null), await OnMap(host));
        using (var answer = await host.Client.GetAsync($"{Public}/pictures/{id}"))
        {
            Assert.Equal((HttpStatusCode.OK, "image/jpeg"), (answer.StatusCode, answer.Content.Headers.ContentType?.MediaType));
            Assert.Equal("nosniff", answer.Headers.GetValues("X-Content-Type-Options").Single());
            using var again = new HttpRequestMessage(HttpMethod.Get, $"{Public}/pictures/{id}");
            again.Headers.TryAddWithoutValidation("If-None-Match", answer.Headers.ETag!.Tag);
            Assert.Equal(HttpStatusCode.NotModified, (await host.Client.SendAsync(again)).StatusCode);
        }

        // Also for a browser that has a copy.
        await host.Act(shop, "hide", "Checking");
        using var hidden = new HttpRequestMessage(HttpMethod.Get, $"{Public}/pictures/{id}");
        hidden.Headers.TryAddWithoutValidation("If-None-Match", $"\"{id}\"");
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.SendAsync(hidden)).StatusCode);
    }

    [Fact]
    public async Task A_new_picture_waits_again_and_an_operator_cant_approve_one_they_havent_seen()
    {
        var (host, shop) = await Published();
        await using var _ = host;
        await Add(host, shop, "logo", Jpeg());
        await Add(host, shop, "photo", Jpeg(800, 450));
        await host.Act(shop, "reviewed");
        var (logo, photo) = await OnMap(host);
        Assert.NotNull(logo);

        var seen = (await host.Row(shop)).Version;
        await Add(host, shop, "logo", Jpeg(ink: 0x21));
        Assert.Equal((null, photo), await OnMap(host));
        Assert.Equal(HttpStatusCode.Conflict, (await host.Act(shop, "reviewed", version: seen)).Status);
        Assert.Equal((null, photo), await OnMap(host));
        await host.Act(shop, "reviewed");
        Assert.NotEqual(logo, (await OnMap(host)).Logo);
    }

    [Fact]
    public async Task An_operator_takes_pictures_off_with_a_reason_and_the_listing_stays()
    {
        var (host, shop) = await Published();
        await using var _ = host;
        Assert.Equal(HttpStatusCode.Conflict, (await host.Act(shop, "remove-pictures", "None there")).Status);
        await Add(host, shop, "photo", Jpeg(800, 450));
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Act(shop, "remove-pictures")).Status);
        Assert.Equal(HttpStatusCode.OK, (await host.Act(shop, "remove-pictures", "Shows a face")).Status);

        Assert.True(await host.IsPublic(shop));
        var state = (await host.Get(shop)).Body;
        Assert.Equal("Shows a face", state.GetProperty("picturesRefused").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, state.GetProperty("photo").ValueKind);
        await host.Factory.WithDb(async db => Assert.Contains(await db.MapOperatorActions.ToListAsync(), a => a is { Action: "remove-pictures", Reason: "Shows a face" }));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await Add(host, shop, "photo", Jpeg(800, 450))).Body.GetProperty("picturesRefused").ValueKind);
    }

    [Fact]
    public async Task Only_the_store_s_own_merchant_changes_its_pictures_also_before_publishing()
    {
        await using var host = new MapTestHost();
        var (shop, other) = (await host.Merchant(), await host.Merchant());
        var url = MapTestHost.Url(shop, "/pictures/logo");
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Put, url, null, new { jpeg = Jpeg() })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Put, url, other.Token, new { jpeg = Jpeg() })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Add(host, shop, "banner", Jpeg())).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Add(host, shop, "logo", Jpeg(10, 10))).Status);

        // Nothing saved yet: the picture waits with the draft.
        Assert.Equal("draft", (await Add(host, shop, "logo", Jpeg())).Body.GetProperty("state").GetString());
        Assert.False(await host.IsPublic(shop));
        Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Delete, url, other.Token)).Status);
        await host.Put(shop, MapTestHost.Listing());
        Assert.NotEqual(System.Text.Json.JsonValueKind.Null, (await host.Get(shop)).Body.GetProperty("logo").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await host.Send(HttpMethod.Delete, url, shop.Token)).Body.GetProperty("logo").ValueKind);
    }

    [Theory, InlineData("listing"), InlineData("account")]
    public async Task Pictures_go_with_what_they_belong_to(string what)
    {
        var (host, shop) = await Published();
        await using var _ = host;
        await Add(host, shop, "logo", Jpeg());
        if (what == "listing") await host.Send(HttpMethod.Delete, MapTestHost.Url(shop), shop.Token);
        else await host.Factory.WithDb(db => Services.AccountDeletion.EraseAsync(db, shop.Id, [shop.StoreId], default));
        await host.Factory.WithDb(async db => Assert.Empty(await db.MapPictures.ToListAsync()));
    }

    [Fact]
    public async Task A_shopper_sees_the_logo_at_the_checkout_only_while_it_is_on_the_map()
    {
        var (host, shop) = await Published();
        await using var _ = host;
        await host.Factory.WithDb(async db =>
        {
            db.Sessions.Add(new PaySession { Id = "ses_logo", MerchantId = shop.Id, StoreId = shop.StoreId, Address = "dgb1qlogo", AddressIndex = 0, AmountSatoshis = 1, ExpiresAt = DateTime.UtcNow.AddHours(1) });
            await db.SaveChangesAsync();
        });
        async Task<string?> Shown() => (await host.Send(HttpMethod.Get, "/v1/pay/sessions/ses_logo", null)).Body.GetProperty("merchantLogo").GetString();

        await Add(host, shop, "logo", Jpeg());
        Assert.Null(await Shown());
        await host.Act(shop, "reviewed");
        var logo = await Shown();
        Assert.Equal($"/v1/pay/public/map/pictures/{await IdOf(host, "logo")}", logo);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, logo!, null)).Status);

        await host.Act(shop, "hide", "test");
        Assert.Null(await Shown());
    }
}
