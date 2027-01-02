using System.Text.RegularExpressions;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using DigiByte.Pay.Web.Components.Pages;
using DigiByte.Pay.Web.Components.Shared;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigiByte.Pay.Web.Tests;

/// <summary>Stands in for the Pay API's public map routes.</summary>
public sealed class MapApi : HttpMessageHandler, IHttpClientFactory
{
    public const string List = """{"builtAt":"2026-12-01T00:00:00Z","stores":1200,"countries":31,"items":[]}""";

    public bool Open { get; set; } = true;
    public bool Broken { get; set; }
    public HttpStatusCode? Refuse { get; set; }
    public (HttpStatusCode Status, string Body)? Suggested { get; set; }
    public List<string> Reports { get; } = [];
    public List<(string Path, HttpRequestHeaders Headers)> Asked { get; } = [];
    public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new("http://pay-api.test") };
    public int Count(string path) { lock (Asked) return Asked.Count(a => a.Path == MapData.ApiPath + path); }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.PathAndQuery;
        lock (Asked) Asked.Add((path, request.Headers));
        if (Broken) throw new HttpRequestException("secret-host refused the connection");
        if (Refuse is { } status) return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("Npgsql: secret detail") });
        HttpResponseMessage Json(string text, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        if (path.EndsWith("/status")) return Task.FromResult(Json(Open ? """{"open":true}""" : """{"open":false}"""));
        if (!Open && !path.EndsWith("/suggestions") && !path.Contains("/places") && request.Headers.Authorization?.Parameter != "dps_operator") return Task.FromResult(Json("""{"error":"map_closed"}""", HttpStatusCode.NotFound));
        if (path.EndsWith("/reports"))
        {
            lock (Reports) Reports.Add($"{request.Method} {request.Content!.ReadAsStringAsync(ct).Result}");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created));
        }
        if (path.EndsWith("/suggestions"))
        {
            lock (Reports) Reports.Add($"{request.Method} {request.Content!.ReadAsStringAsync(ct).Result}");
            return Task.FromResult(Suggested is { } answered ? Json(answered.Body, answered.Status) : new HttpResponseMessage(HttpStatusCode.Created));
        }
        if (!path.EndsWith("/listings")) return Task.FromResult(Json("""{"ok":true}"""));
        var etag = new EntityTagHeaderValue("\"v1\"");
        var answer = request.Headers.IfNoneMatch.Contains(etag) ? new(HttpStatusCode.NotModified) : Json(List);
        answer.Headers.ETag = etag;
        return Task.FromResult(answer);
    }
}

/// <summary>specs/048 T041: the public map page as it arrives, its links, and its data routes.</summary>
public class MerchantMapTests : BunitContext
{
    private readonly MapApi api = new();

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Passed;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Passed.Ticks;
    }

    public static MapData Map(MapApi api, TimeProvider? clock = null, IConfiguration? configuration = null) =>
        new(api, configuration ?? new ConfigurationBuilder().Build(), NullLogger<MapData>.Instance, clock);

    private void AddServices()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IHttpClientFactory>(api);
        Services.AddSingleton(Map(api));
        Services.AddHttpContextAccessor();
        Services.AddScoped<ToastService>();
        Services.AddScoped<LiveAnnouncer>();
    }

    private sealed class Site(MapApi api) : WebApplicationFactory<PayApiUrl>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting(VisitorHeaders.ConfigKey, "shared-key");
            builder.ConfigureServices(services => services.AddSingleton<IHttpClientFactory>(api));
        }
    }

    private static HttpClient Browser(Site site) => site.CreateClient(new() { AllowAutoRedirect = false });

    // ----- "Add your business" -----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_business_can_be_added_whether_or_not_the_map_is_open(bool open)
    {
        api.Open = open;
        await using var site = new Site(api);
        var browser = Browser(site);
        var html = await browser.GetStringAsync("/add-your-business");
        Assert.Contains("Add your business to the map", html);
        Assert.Contains("Name of your business", html);
        Assert.Equal(!open, html.Contains("The map hasn&#x27;t opened yet") || html.Contains("The map hasn't opened yet"));
        // Only the buttons wait for the script, and the map's own styles are there at once.
        Assert.Matches("<button type=\"submit\"[^>]* disabled", html);
        Assert.DoesNotContain("<fieldset", html);
        Assert.Matches("<script type=\"module\" src=\"js/map/add-business[^\"]*\">", html);
        // The page stays as it arrived, or what was typed early would be lost; only the menu is live. Its title is in the page already.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<!--Blazor:\\{\"type\":\"server\""));
        Assert.Contains("<title>Add your business", html);
        Assert.Matches("<link rel=\"stylesheet\" href=\"css/digipay-map[^\"]*\" />", html);
        if (!open) Assert.DoesNotContain("href=\"/map\"", html);
        Assert.Contains("/add-your-business", await browser.GetStringAsync("/"));

        using var sent = await browser.PostAsync("/map/data/suggestions", new StringContent("""{"name":"Blue Note"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Created, sent.StatusCode);
    }

    [Fact]
    public async Task The_form_shows_the_same_signs_as_the_pins()
    {
        await using var site = new Site(api);
        var browser = Browser(site);
        var (html, script) = (await browser.GetStringAsync("/add-your-business"), await browser.GetStringAsync("/js/map/card.js"));
        var signs = System.Text.RegularExpressions.Regex.Matches(html, "value=\"([a-z]+)\"[^>]*data-suggest-category[^>]*><svg[^>]*><path d=\"([^\"]+)\"");
        Assert.Equal(7, signs.Count);
        Assert.All(signs, s => Assert.Contains($"{s.Groups[1].Value}: '{s.Groups[2].Value}'", script));
    }

    // ----- The page -----

    [Fact]
    public async Task The_open_map_arrives_as_full_html_with_its_counts_and_menu_link()
    {
        await using var site = new Site(api);
        var html = await Browser(site).GetStringAsync("/map");
        Assert.Contains("1,200 places in 31 countries", html);
        Assert.Contains("Places that take DigiByte", html);
        Assert.Contains("data-map-state=\"loading\"", html);
        Assert.Contains("href=\"/map\"", html);
        Assert.DoesNotContain("noindex", html);
        Assert.Contains("href=\"/map\"", await Browser(site).GetStringAsync("/"));
    }

    [Theory]
    [InlineData("/", "share-digipay")]
    [InlineData("/docs", "share-digipay")]
    [InlineData("/privacy", "share-digipay")]
    [InlineData("/map", "share-map")]
    public async Task A_shared_link_shows_a_title_and_a_picture(string address, string picture)
    {
        await using var site = new Site(api);
        var client = Browser(site);
        var html = await client.GetStringAsync(address);
        Assert.Contains("property=\"og:title\"", html);
        Assert.Contains("name=\"twitter:card\" content=\"summary_large_image\"", html);
        // Other sites need the whole address of the picture, and it must exist.
        Assert.Contains($"property=\"og:image\" content=\"http://localhost/images/{picture}.jpg\"", html);
        var image = await client.GetAsync($"/images/{picture}.jpg");
        Assert.Equal("image/jpeg", image.Content.Headers.ContentType?.MediaType);
        // It would replace the shared address, and with it the view after "#".
        Assert.DoesNotContain("og:url", html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task While_closed_or_unknown_the_page_says_so_and_nothing_links_to_it(bool broken)
    {
        (api.Open, api.Broken) = (broken, broken);
        await using var site = new Site(api);
        var html = await Browser(site).GetStringAsync("/map");
        Assert.Contains("data-map-state=\"closed\"", html);
        Assert.Contains("The merchant map isn't available.", html);
        Assert.Contains("noindex", html);
        Assert.DoesNotContain("places in", html);
        Assert.DoesNotContain("href=\"/map\"", html);
        Assert.DoesNotContain("href=\"/map\"", await Browser(site).GetStringAsync("/"));
        Assert.Equal(0, api.Count("/listings"));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/map")]
    public async Task A_shared_links_position_is_taken_out_before_blazor_can_send_it(string page)
    {
        // Both are deferred, so they run in this order (specs/048 FR-009). On every page: Back can lead to the map from anywhere.
        await using var site = new Site(api);
        var html = await Browser(site).GetStringAsync(page);
        var ours = Regex.Match(html, """<script src="js/map/link[^"]*" defer""");
        var blazor = Regex.Match(html, """<script src="_framework/blazor\.web[^"]*" defer""");
        Assert.True(ours.Success && blazor.Success);
        Assert.True(ours.Index < blazor.Index);
    }

    [Theory]
    [InlineData(1, 1, "1 place in 1 country")]
    [InlineData(2, 1, "2 places in 1 country")]
    [InlineData(12345, 20, "12,345 places in 20 countries")]
    public void Counts_read_well(int stores, int countries, string expected) => Assert.Equal(expected, MerchantMap.CountText(stores, countries));

    [Fact]
    public void The_menu_marks_the_map_and_drops_it_when_it_closes()
    {
        AddServices();
        var cut = Render<SiteNav>();
        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll("nav.dp-sitenav a"), a => a.GetAttribute("href") == "/map"));
        Assert.Equal("/map", SiteNav.ActiveHref("/map"));
    }

    // ----- What Pay.Web keeps -----

    [Fact]
    public async Task Status_and_list_are_read_once_a_minute()
    {
        var clock = new Clock();
        var map = Map(api, clock);
        for (var i = 0; i < 3; i++)
        {
            Assert.True(await map.IsOpenAsync());
            Assert.Equal(1200, (await map.GetListAsync(null, default)).List!.Stores);
        }
        Assert.Equal((1, 1), (api.Count("/status"), api.Count("/listings")));

        api.Open = false;
        clock.Passed = TimeSpan.FromSeconds(61);
        Assert.False(await map.IsOpenAsync());
        Assert.Equal((null, HttpStatusCode.NotFound), await map.GetListAsync(null, default));

        api.Open = true;
        clock.Passed = TimeSpan.FromSeconds(122);
        Assert.True(await map.IsOpenAsync());
        Assert.NotNull((await map.GetListAsync(null, default)).List);
        Assert.Contains(api.Asked, a => a.Headers.IfNoneMatch.Any());
    }

    [Fact]
    public async Task An_unreachable_api_means_closed_not_an_error()
    {
        api.Broken = true;
        var map = Map(api);
        Assert.False(await map.IsOpenAsync());
        Assert.Equal((null, HttpStatusCode.BadGateway), await map.GetListAsync(null, default));
    }

    // ----- The data routes -----

    [Fact]
    public async Task The_list_is_shared_compressed_and_kept_for_a_minute()
    {
        await using var site = new Site(api);
        using var ask = new HttpRequestMessage(HttpMethod.Get, "/map/data/listings");
        ask.Headers.AcceptEncoding.ParseAdd("gzip, br");
        ask.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.9");
        using var first = await Browser(site).SendAsync(ask);
        Assert.Equal("br", Assert.Single(first.Content.Headers.ContentEncoding));
        Assert.Equal((true, TimeSpan.FromMinutes(1)), (first.Headers.CacheControl!.Public, first.Headers.CacheControl.MaxAge));
        Assert.Equal(MapApi.List, await Browser(site).GetStringAsync("/map/data/listings"));

        using var again = new HttpRequestMessage(HttpMethod.Get, "/map/data/listings");
        again.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        Assert.Equal(HttpStatusCode.NotModified, (await Browser(site).SendAsync(again)).StatusCode);

        var (_, headers) = Assert.Single(api.Asked, a => a.Path.EndsWith("/listings"));
        Assert.Equal(("203.0.113.9", "shared-key"), (headers.GetValues("X-DigiPay-Client-Address").Single(), headers.GetValues("X-DigiPay-Client-Key").Single()));
    }

    [Fact]
    public async Task Cards_and_towns_are_passed_on_for_the_visitor()
    {
        await using var site = new Site(api);
        async Task<HttpResponseMessage> Ask(HttpMethod method, string url, object? body = null)
        {
            var request = new HttpRequestMessage(method, url) { Content = body is null ? null : System.Net.Http.Json.JsonContent.Create(body) };
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.9");
            return await Browser(site).SendAsync(request);
        }
        foreach (var other in new[] { "lst_a%2F..%2Fx", "%2e%2e", "lst_a%3Fq=1" })
            Assert.Equal(HttpStatusCode.NotFound, (await Ask(HttpMethod.Get, $"/map/data/listings/{other}")).StatusCode);
        foreach (var q in new[] { null, "", new string('a', 61) })
            Assert.Equal(HttpStatusCode.BadRequest, (await Ask(HttpMethod.Post, "/map/data/places", new { q })).StatusCode);
        Assert.Empty(api.Asked);
        Assert.True((await Ask(HttpMethod.Get, "/map/data/listings/lst_a1")).IsSuccessStatusCode);
        var towns = await Ask(HttpMethod.Post, "/map/data/places", new { q = "São Paulo&x=1" });
        Assert.True(towns.IsSuccessStatusCode);
        Assert.True(towns.Headers.CacheControl!.NoStore);
        Assert.Contains(api.Asked, a => a.Path == $"{MapData.ApiPath}/listings/lst_a1");
        Assert.Contains(api.Asked, a => a.Path == $"{MapData.ApiPath}/places?q=S%C3%A3o%20Paulo%26x%3D1");
        Assert.All(api.Asked, a => Assert.Equal("203.0.113.9", a.Headers.GetValues("X-DigiPay-Client-Address").Single()));
    }

    [Fact]
    public async Task A_report_is_passed_on_as_it_is_for_the_visitor()
    {
        await using var site = new Site(api);
        async Task<HttpResponseMessage> Send(string json, string type = "application/json")
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/map/data/reports") { Content = new StringContent(json, Encoding.UTF8, type) };
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.9");
            return await Browser(site).SendAsync(request);
        }
        var answer = await Send("""{"targetId":"lst_a1","reason":"closed","note":"<b>Shut</b>","visitor":"me"}""");
        Assert.Equal((HttpStatusCode.Created, "", true), (answer.StatusCode, await answer.Content.ReadAsStringAsync(), answer.Headers.CacheControl!.NoStore));
        Assert.Equal("POST {\"targetId\":\"lst_a1\",\"reason\":\"closed\",\"note\":\"<b>Shut</b>\"}", System.Text.RegularExpressions.Regex.Unescape(Assert.Single(api.Reports)));
        var (_, headers) = Assert.Single(api.Asked, a => a.Path.EndsWith("/reports"));
        Assert.Equal(("203.0.113.9", "shared-key"), (headers.GetValues("X-DigiPay-Client-Address").Single(), headers.GetValues("X-DigiPay-Client-Key").Single()));

        // Another site's form can't send one: a browser asks before it lets a page send JSON elsewhere.
        Assert.False((await Send("""{"targetId":"lst_a1","reason":"closed"}""", "text/plain")).IsSuccessStatusCode);
        Assert.Single(api.Reports);

        foreach (var (refused, shown) in new[] { (HttpStatusCode.NotFound, 404), (HttpStatusCode.TooManyRequests, 429), (HttpStatusCode.BadRequest, 400), (HttpStatusCode.ServiceUnavailable, 502) })
        {
            api.Refuse = refused;
            var no = await Send("""{"targetId":"lst_a1","reason":"closed"}""");
            Assert.Equal(shown, (int)no.StatusCode);
            Assert.DoesNotContain("secret", await no.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task A_suggestion_is_passed_on_and_says_which_field_or_place_it_is_about()
    {
        await using var site = new Site(api);
        async Task<(int Status, string Text)> Send(string json, string type = "application/json")
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/map/data/suggestions") { Content = new StringContent(json, Encoding.UTF8, type) };
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.9");
            using var answer = await Browser(site).SendAsync(request);
            if (type == "application/json") Assert.True(answer.Headers.CacheControl!.NoStore);
            return ((int)answer.StatusCode, await answer.Content.ReadAsStringAsync());
        }
        const string body = """{"name":"Shop","category":"food","address":"Street 1","town":{"name":"Berlin","cc":"DE","lat":52.5,"lon":13.4},"dgb":true,"dd":false,"proofUrl":"https://example.org/","website":null,"sameAsChecked":false,"pin":{"lat":52.51,"lon":13.41},"logo":"/9j/","photo":null}""";
        Assert.Equal((201, ""), await Send(body));
        Assert.Equal($"POST {body}", Assert.Single(api.Reports));
        var (_, headers) = Assert.Single(api.Asked, a => a.Path.EndsWith("/suggestions"));
        Assert.Equal(("203.0.113.9", "shared-key"), (headers.GetValues("X-DigiPay-Client-Address").Single(), headers.GetValues("X-DigiPay-Client-Key").Single()));
        Assert.NotEqual(201, (await Send(body, "text/plain")).Status);
        Assert.Single(api.Reports);

        foreach (var (status, text) in new[] { (HttpStatusCode.BadRequest, """{"error":"proof_required","field":"proofUrl"}"""), (HttpStatusCode.Conflict, """{"error":"maybe_same","match":{"id":"lst_a"}}""") })
        {
            api.Suggested = (status, text);
            Assert.Equal(((int)status, text), await Send(body));
        }
        foreach (var (refused, shown) in new[] { (HttpStatusCode.NotFound, 404), (HttpStatusCode.TooManyRequests, 429), (HttpStatusCode.ServiceUnavailable, 502), (HttpStatusCode.InternalServerError, 502), (HttpStatusCode.BadRequest, 400) })
        {
            api.Refuse = refused;
            var (status, text) = await Send(body);
            Assert.Equal(shown, status);
            Assert.DoesNotContain("secret", text);
        }
    }

    [Fact]
    public async Task An_operators_answers_are_never_kept_or_given_to_others()
    {
        api.Open = false;
        await using var site = new Site(api);
        async Task<HttpResponseMessage> Ask(string? token)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/map/data/listings");
            if (token is not null) request.Headers.Authorization = new("Bearer", token);
            return await Browser(site).SendAsync(request);
        }
        var seen = await Ask("dps_operator");
        Assert.Equal(MapApi.List, await seen.Content.ReadAsStringAsync());
        Assert.True(seen.Headers.CacheControl!.NoStore);
        foreach (var token in new[] { null, "dps_someone" })
        {
            var refused = await Ask(token);
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            Assert.True(refused.Headers.CacheControl!.NoStore);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.Unauthorized, HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests)]
    [InlineData(null, HttpStatusCode.BadGateway)]
    public async Task What_went_wrong_at_the_api_stays_there(HttpStatusCode? api, HttpStatusCode shown)
    {
        (this.api.Refuse, this.api.Broken) = (api, api is null);
        await using var site = new Site(this.api);
        foreach (var url in new[] { "/map/data/listings", "/map/data/listings/lst_a" })
        {
            var answer = await Browser(site).GetAsync(url);
            Assert.Equal(shown, answer.StatusCode);
            Assert.DoesNotContain("secret", await answer.Content.ReadAsStringAsync());
        }
    }
}
