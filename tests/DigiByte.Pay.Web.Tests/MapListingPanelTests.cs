using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using AngleSharp.Dom;
using DigiByte.Pay.Web.Components.Pages.Merchant;
using DigiByte.Pay.Web.Components.Shared;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace DigiByte.Pay.Web.Tests;

/// <summary>specs/048 T022: the dashboard's Merchant map section.</summary>
public class MapListingPanelTests : BunitContext
{
    private readonly List<(string Method, string Path, JsonObject? Body)> sent = [];
    private readonly BunitJSModuleInterop picker;
    private readonly BunitJSModuleInterop card;
    private JsonObject state = State();
    private (HttpStatusCode Status, string Body)? putAnswer;

    public MapListingPanelTests()
    {
        // A busy machine can take longer than the usual second.
        DefaultWaitTimeout = TimeSpan.FromSeconds(10);
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLogging();
        Services.AddScoped<ToastService>();
        Services.AddScoped<LiveAnnouncer>();
        picker = JSInterop.SetupModule("/js/map/pin-picker.js");
        picker.Mode = JSRuntimeMode.Loose;
        card = JSInterop.SetupModule("/js/map/card.js");
        card.Mode = JSRuntimeMode.Loose;
    }

    private static JsonObject State(string name = "draft", bool filled = false, bool open = false, string[]? blockers = null, bool lookup = false,
        string? reason = null, bool asked = false, bool approximate = false, bool confirmDue = false) => new()
        {
            ["state"] = name, ["hiddenReason"] = reason, ["reviewRequested"] = asked, ["mapOpen"] = open, ["addressLookup"] = lookup,
            ["blockers"] = new JsonArray((blockers ?? []).Select(b => (JsonNode)b).ToArray()), ["dgb"] = true, ["dd"] = false, ["confirmDue"] = confirmDue,
            ["listing"] = filled
                ? new JsonObject { ["name"] = "Corner Cafe", ["category"] = "food", ["address"] = "Street 1", ["country"] = "DE", ["lat"] = 52.5, ["lon"] = 13.4, ["approximate"] = approximate }
                : new JsonObject { ["name"] = "Corner Cafe", ["approximate"] = false },
        };

    private async Task<HttpResponseMessage> Answer(HttpMethod method, string path, object? body)
    {
        await Task.Yield();
        var json = body is null ? null : System.Text.Json.JsonSerializer.SerializeToNode(body, System.Text.Json.JsonSerializerOptions.Web)!.AsObject();
        lock (sent) sent.Add((method.Method, path, json));
        HttpResponseMessage Ok(string text, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        if (path.EndsWith("/near")) return Ok("""{"country":"DE","timeZone":"Europe/Berlin","timeZones":["Europe/Berlin","Europe/Busingen"],"area":"Near Berlin","areaLat":52.505,"areaLon":13.405}""");
        if (path.EndsWith("/find-town")) return Ok("""[{"name":"Munich","region":"Bavaria","cc":"DE","lat":48.1,"lon":11.6,"isCountry":false}]""");
        if (path.EndsWith("/find-address")) return Ok("""[{"label":"Street 1, Berlin","lat":52.51,"lon":13.41,"country":"DE","tz":"Europe/Berlin"}]""");
        if (method == HttpMethod.Put && putAnswer is { } answer) return Ok(answer.Body, answer.Status);
        return Ok(state.ToJsonString());
    }

    private IRenderedComponent<MapListingPanel> Show(JsonObject? loaded = null)
    {
        state = loaded ?? state;
        var cut = Render<MapListingPanel>(p => p.Add(x => x.StoreId, "sto_1").Add(x => x.StoreName, "Corner Cafe").Add(x => x.Send, Answer));
        // Loaded, with the questions it asks by itself answered, so that clicks aren't queued behind them.
        var pinned = state["listing"]!["lat"] is not null;
        cut.WaitForAssertion(() => Assert.Contains(pinned ? "Near Berlin" : "No pin yet", cut.Find("[data-pin-place]").TextContent));
        cut.WaitForAssertion(() => Assert.Contains("can't show the map", cut.Markup));
        return cut;
    }

    private static IElement Button(IRenderedComponent<MapListingPanel> cut, string text) => cut.FindAll("button").Single(b => b.TextContent.Trim() == text);
    private JsonObject LastPut { get { lock (sent) return sent.Last(s => s.Method == "PUT").Body!; } }
    private bool Sent(string method) { lock (sent) return sent.Any(s => s.Method == method); }

    [Fact]
    public void A_picture_is_saved_at_once_and_what_was_typed_stays()
    {
        var maker = JSInterop.SetupModule("/js/map/picture-maker.js");
        maker.Setup<IJSStreamReference>("make", _ => true).SetResult(new Made([1, 2, 3]));
        var cut = Show(State("published", filled: true, open: true));
        cut.Find("#map-name").Input("Typed just now");
        state["logo"] = new JsonObject { ["jpeg"] = "AQID", ["waiting"] = true };
        cut.Find("#map-logo").Change("");

        cut.WaitForAssertion(() => Assert.Equal("data:image/jpeg;base64,AQID", cut.Find("[data-picture=logo] img").GetAttribute("src")));
        Assert.Contains("Waiting for DigiPay", cut.Find("[data-picture=logo] [data-picture-state]").TextContent);
        Assert.Equal("Typed just now", cut.Find("#map-name").GetAttribute("value"));
        lock (sent) Assert.Contains(sent, s => s.Method == "PUT" && s.Path.EndsWith("/map-listing/pictures/logo") && s.Body!["jpeg"]!.GetValue<string>() == "AQID");

        state["logo"] = null;
        cut.Find("[data-picture=logo] [data-picture-remove]").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-picture=logo] img")));
        lock (sent) Assert.Contains(sent, s => s.Method == "DELETE" && s.Path.EndsWith("/pictures/logo"));
    }

    [Theory, InlineData("too_large", "larger than 30 MB"), InlineData("unreadable", "can't be read as a picture")]
    public void A_file_that_cant_be_used_says_why_and_nothing_is_sent(string problem, string says)
    {
        JSInterop.SetupModule("/js/map/picture-maker.js").Setup<IJSStreamReference>("make", _ => true).SetException(new JSException(problem));
        var cut = Show(State(filled: true));
        cut.Find("#map-photo").Change("");
        cut.WaitForAssertion(() => Assert.Contains(says, cut.Find("[data-picture=photo] [role=alert]").TextContent));
        Assert.False(Sent("PUT"));
        Assert.False(cut.Find("[data-picture=photo] [data-picture-pick]").HasAttribute("disabled"));
    }

    [Fact]
    public void The_merchant_reads_why_pictures_were_taken_off()
    {
        var refused = State("published", filled: true, open: true);
        refused["picturesRefused"] = "Shows a <b>face</b>";
        Assert.Contains("Shows a <b>face</b>", Show(refused).Find("[data-pictures-refused]").TextContent);
    }

    private sealed class Made(byte[] bytes) : IJSStreamReference
    {
        public long Length => bytes.Length;
        public ValueTask<Stream> OpenReadStreamAsync(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new(new MemoryStream(bytes));
        public ValueTask DisposeAsync() => default;
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }

    [Fact]
    public void Use_my_location_places_the_pin_and_says_how_sure_it_is()
    {
        var here = picker.Setup<MapListingPanel.Here?>("locate");
        var cut = Show();
        Assert.Empty(cut.FindAll("[data-street-view]"));
        cut.Find("[data-pin-here]").Click();
        here.SetResult(new(52.51234567, 13.41, 1840));
        cut.WaitForAssertion(() => Assert.Contains("off by about 1.8 km", cut.Find("[data-here-note]").TextContent));
        Assert.Equal("52.51235", cut.Find("#map-lat").GetAttribute("value"));
        cut.WaitForAssertion(() => Assert.Contains("Near Berlin", cut.Find("[data-pin-place]").TextContent));
    }

    [Fact]
    public void Without_a_location_the_pin_stays_as_it_was()
    {
        picker.Setup<MapListingPanel.Here?>("locate").SetResult(null);
        var cut = Show(State(filled: true));
        cut.Find("[data-pin-here]").Click();
        cut.WaitForAssertion(() => Assert.Contains("isn't available", cut.Find("[data-here-note]").TextContent));
        Assert.Equal("52.5", cut.Find("#map-lat").GetAttribute("value"));
    }

    [Fact]
    public void Street_View_is_a_plain_link_to_the_spot() =>
        Assert.Equal("https://www.google.com/maps/@?api=1&map_action=pano&viewpoint=52.5%2C-13.41", MapListingPanel.StreetView(52.5, -13.41));

    [Fact]
    public void The_section_has_its_own_address() => Assert.Equal("map", DashboardSections.ForSlug("map")?.Key);

    [Fact]
    public void A_merchant_says_a_community_place_is_theirs_and_can_take_it_back()
    {
        JsonObject With(bool chosen)
        {
            var with = State("published", filled: true, open: true);
            with["samePlaces"] = new JsonArray(new JsonObject { ["id"] = "plc_a", ["name"] = "<b>Cafe</b>", ["address"] = "Street 1", ["chosen"] = chosen });
            return with;
        }
        var cut = Show(With(false));
        Assert.Contains("<b>Cafe</b>, Street 1", cut.Find("[data-same=plc_a]").TextContent);
        cut.Find("#map-name").Input("Being typed");
        state = With(true);
        cut.Find("[data-same=plc_a] button").Click();
        cut.WaitForAssertion(() => Assert.Contains("Waiting for DigiPay", cut.Find("[data-same=plc_a]").TextContent));
        Assert.Equal("Being typed", cut.Find("#map-name").GetAttribute("value"));
        state = With(false);
        cut.Find("[data-same=plc_a] button").Click();
        cut.WaitForAssertion(() => Assert.DoesNotContain("Waiting", cut.Find("[data-same=plc_a]").TextContent));
        lock (sent)
        {
            var asked = sent.Where(s => s.Path.EndsWith("/map-listing/same-place")).Select(s => (string?)s.Body!["placeId"]);
            Assert.Equal(["plc_a", null], asked);
        }
    }

    [Fact]
    public void Nothing_is_asked_when_no_community_place_is_near() => Assert.Empty(Show(State("published", filled: true, open: true)).FindAll("[data-map-same]"));

    [Fact]
    public void The_preview_is_there_from_the_start_and_only_the_button_publishes()
    {
        var cut = Show(State(filled: true));
        Assert.Contains("Everyone will be able to see this", cut.Markup);
        cut.WaitForAssertion(() => Assert.NotEmpty(card.Invocations["show"]));
        // Enter in a field.
        cut.Find("form").Submit();
        Assert.False(Sent("PUT"));
        cut.Find("[data-publish]").Click();
        cut.WaitForAssertion(() => Assert.True((bool)LastPut["publish"]!));
        Assert.Equal("Street 1", (string?)LastPut["address"]);
    }

    [Fact]
    public void What_publishing_still_needs_is_said()
    {
        var cut = Show();
        Assert.Equal("Still needed: the address, the pin, a category.", cut.Find("[data-map-missing]").TextContent);
        Assert.True(cut.Find("[data-publish]").HasAttribute("disabled"));
        Assert.False(cut.Find("[data-save]").HasAttribute("disabled"));
        cut.Find("#map-category input[value=food]").Change("food");
        cut.Find("#map-name").Input("C");
        cut.Find("[data-approximate]").Click();
        Assert.Equal("Still needed: the pin, a name.", cut.Find("[data-map-missing]").TextContent);
        Assert.Empty(Show(State(filled: true)).FindAll("[data-map-missing]"));
    }

    [Fact]
    public void Unsaved_changes_are_said_until_they_are_saved()
    {
        var cut = Show(State("published", filled: true, open: true));
        Assert.Equal("On the map", cut.Find("[data-map-state]").TextContent);
        string Unsaved() => cut.Find("[data-map-unsaved]").TextContent;
        Assert.Equal("", Unsaved());
        var was = cut.Find("#map-name").GetAttribute("value");
        cut.Find("#map-name").Input("Another name");
        Assert.Equal("Unsaved changes", Unsaved());
        cut.Find("#map-name").Input(was);
        Assert.Equal("", Unsaved());
        cut.Find("#map-has-hours").Change(true);
        Assert.Equal("Unsaved changes", Unsaved());
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Equal("", Unsaved()));
    }

    [Fact]
    public void Saving_a_draft_does_not_publish_it()
    {
        var cut = Show(State(filled: true));
        cut.Find("[data-save]").Click();
        cut.WaitForAssertion(() => Assert.False((bool)LastPut["publish"]!));
    }

    [Theory]
    [InlineData("testnet", "test store")]
    [InlineData("no_receive", "nowhere to receive")]
    public void What_is_missing_is_said_and_blocks_publishing(string blocker, string text)
    {
        var cut = Show(State(filled: true, blockers: [blocker]));
        Assert.Contains(text, cut.Find("[data-map-blocked]").TextContent);
        Assert.True(cut.Find("[data-publish]").HasAttribute("disabled"));
        Assert.False(cut.Find("[data-save]").HasAttribute("disabled"));
    }

    [Fact]
    public void A_published_listing_that_isnt_shown_is_not_called_live()
    {
        var cut = Show(State("published", filled: true, open: true, blockers: ["no_receive"]));
        Assert.Contains("isn't shown until then", cut.Find("[data-map-blocked]").TextContent);
        Assert.Empty(cut.FindAll("[data-map-live]"));
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("published")]
    public void A_closed_map_is_said(string name)
    {
        Assert.Contains("will appear when the map opens", Show(State(name, filled: true)).Find("[data-map-closed]").TextContent);
        Assert.Empty(Render<MapListingPanel>(p => p.Add(x => x.StoreId, "x").Add(x => x.StoreName, "x").Add(x => x.Send, (_, _, _) =>
            Task.FromResult(new HttpResponseMessage { Content = new StringContent(State(name, filled: true, open: true).ToJsonString(), Encoding.UTF8, "application/json") })))
            .FindAll("[data-map-closed]"));
    }

    [Fact]
    public void A_hidden_listing_shows_why_and_can_be_corrected_but_not_published()
    {
        var cut = Show(State("hidden", filled: true, reason: "Wrong <b>name</b>"));
        Assert.Contains("Wrong <b>name</b>", cut.Find("[data-map-hidden]").TextContent);
        Assert.Empty(cut.FindAll("[data-publish]"));

        cut.Find("#map-name").Input("Right name");
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Equal(("Right name", false), ((string?)LastPut["name"], (bool)LastPut["publish"]!)));

        // Asking keeps what was typed since.
        cut.WaitForAssertion(() => Assert.Equal((false, "Corner Cafe"), (cut.Find("[data-save]").HasAttribute("disabled"), cut.Find("#map-name").GetAttribute("value"))));
        cut.Find("#map-name").Input("Typed since");
        state = State("hidden", filled: true, reason: "Wrong name", asked: true);
        Button(cut, "Ask for another look").Click();
        cut.WaitForAssertion(() => Assert.Contains("Waiting for DigiPay", cut.Find("[data-map-hidden]").TextContent));
        Assert.Equal("Typed since", cut.Find("#map-name").GetAttribute("value"));
        Assert.DoesNotContain("Ask for another look", cut.Markup);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"invalid_field","field":"website"}""", "https://")]
    [InlineData(HttpStatusCode.Conflict, """{"error":"changed"}""", "changed somewhere else")]
    [InlineData(HttpStatusCode.InternalServerError, "<html>", "couldn't do that")]
    public void A_refusal_keeps_what_was_typed(HttpStatusCode status, string body, string message)
    {
        putAnswer = (status, body);
        var cut = Show(State("published", filled: true));
        cut.Find("#map-website").Input("example.org");
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Contains(message, cut.Find("[data-map-failure]").TextContent));
        Assert.Equal("example.org", cut.Find("#map-website").GetAttribute("value"));
        Assert.Equal(body.Contains("website") ? "true" : null, cut.Find("#map-website").GetAttribute("aria-invalid"));
    }

    [Fact]
    public void For_an_area_the_address_is_neither_asked_for_nor_sent()
    {
        var cut = Show(State("published", filled: true, lookup: true));
        Assert.NotEmpty(cut.FindAll("[data-find-address]"));
        cut.Find("[data-approximate]").Click();
        Assert.Empty(cut.FindAll("#map-address"));
        Assert.Empty(cut.FindAll("[data-find-address]"));
        Assert.DoesNotContain("openstreetmap.org/?", cut.Markup);
        Assert.Contains("Visitors see: Near Berlin", cut.Find("[data-pin-place]").TextContent);
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Null(LastPut["address"]));
        Assert.True((bool)LastPut["approximate"]!);
    }

    [Fact]
    public void Looking_up_an_address_is_offered_only_when_it_is_on_and_says_where_it_goes()
    {
        Assert.Empty(Show(State(filled: true)).FindAll("[data-find-address]"));
        var cut = Show(State(filled: true, lookup: true));
        Assert.Contains("sends the address to OpenStreetMap", cut.Markup);
        lock (sent) Assert.DoesNotContain(sent, s => s.Path.EndsWith("/find-address"));
        cut.Find("[data-find-address]").Click();
        cut.WaitForElement("[data-map-results] button").Click();
        cut.WaitForAssertion(() => Assert.Equal("52.51", cut.Find("#map-lat").GetAttribute("value")));
    }

    [Fact]
    public async Task Moving_the_pin_fills_in_country_and_time_zone_until_they_are_chosen_by_hand()
    {
        var cut = Show();
        Assert.Contains("No pin yet", cut.Markup);
        await cut.InvokeAsync(() => cut.Instance.OnPinMoved(52.52, 13.41));
        cut.WaitForAssertion(() => Assert.Equal("DE", cut.Find("#map-country").GetAttribute("value")));
        cut.Find("#map-country").Change("PL");
        await cut.InvokeAsync(() => cut.Instance.OnPinMoved(52.53, 13.42));
        cut.WaitForAssertion(() => { lock (sent) Assert.Equal("PL", (string?)sent.Last(s => s.Path.EndsWith("/near")).Body!["country"]); });
        Assert.Equal("PL", cut.Find("#map-country").GetAttribute("value"));
    }

    [Fact]
    public void Hours_are_sent_per_day_and_must_be_filled_in()
    {
        var cut = Show(State("published", filled: true));
        cut.Find("#map-has-hours").Change(true);
        cut.Find("[data-day=mon] button").Click();
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Contains("opening hours", cut.Find("[data-map-failure]").TextContent));
        Assert.False(Sent("PUT"));

        // The browser's script adds the seconds, as here.
        cut.FindAll("[data-day=mon] input[type=time]")[1].Change("12:00:00");
        cut.FindAll("[data-day=mon] input[type=time]")[2].Change("13:00:00");
        cut.FindAll("[data-day=mon] input[type=time]")[3].Change("18:30:00");
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Equal("""["09:00-12:00","13:00-18:30"]""", LastPut["hours"]!["mon"]!.ToJsonString()));
        Assert.Equal("Europe/Berlin", (string?)LastPut["timeZone"]);
        Assert.False(LastPut["hours"]!.AsObject().ContainsKey("sat"));
    }

    [Fact]
    public void Without_a_drawn_map_coordinates_and_towns_still_work()
    {
        // The loose fake answers false to "drawn", like a browser without WebGL.
        var cut = Show();
        cut.WaitForAssertion(() => Assert.Contains("can't show the map", cut.Markup));
        cut.Find("#map-town").Input("munich");
        cut.Find("[data-find-town]").Click();
        cut.WaitForElement("[data-map-results] button").Click();
        cut.WaitForAssertion(() => Assert.Equal("48.1", cut.Find("#map-lat").GetAttribute("value")));
    }

    // ----- Recently paid, confirming and coming back (US4) -----

    [Fact]
    public void The_recently_paid_mark_is_off_and_sent_only_when_turned_on()
    {
        var cut = Show(State("published", filled: true));
        Assert.False(cut.Find("#map-show-paid").HasAttribute("checked"));
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.False((bool)LastPut["showRecentlyPaid"]!));
        Assert.Contains("never see amounts, how many, or when", cut.Markup);

        cut.WaitForAssertion(() => Assert.False(cut.Find("[data-save]").HasAttribute("disabled")));
        cut.Find("#map-show-paid").Change(true);
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.True((bool)LastPut["showRecentlyPaid"]!));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void The_preview_shows_the_mark_only_when_visitors_would_see_it(bool wanted, bool paid, bool shown)
    {
        var loaded = State("published", filled: true);
        (loaded["listing"]!["showRecentlyPaid"], loaded["listing"]!["recentlyPaid"]) = (wanted, paid);
        var cut = Show(loaded);
        cut.WaitForAssertion(() => Assert.NotEmpty(card.Invocations["show"]));
        Assert.Equal(shown, System.Text.Json.JsonSerializer.SerializeToNode(card.Invocations["show"][^1].Arguments[1])!["paid"]!.GetValue<bool>());
    }

    [Fact]
    public void A_live_listing_has_a_link_and_a_window_sign_to_the_map()
    {
        var loaded = State("published", filled: true, open: true);
        loaded["listing"]!["id"] = "lst_a1";
        var cut = Show(loaded);
        // Drawn only when asked for: printing the page prints it as usual until then.
        Assert.Empty(cut.FindAll(".storefront-print"));
        cut.Find("[data-sign-open]").Click();
        Assert.Equal("http://localhost/map#id=lst_a1", cut.Find("[data-qr]").GetAttribute("data-url"));
        var sign = cut.Find(".storefront-print").TextContent;
        Assert.Contains("Find us on the DigiByte map", sign);
        Assert.Contains("Scan to see us on the map", sign);
        // It isn't the sign to pay with.
        Assert.DoesNotContain("amount", sign, StringComparison.OrdinalIgnoreCase);
        cut.Find("[data-sign-format=stickers]").Click();
        Assert.Equal(12, cut.FindAll("[data-qr]").Count);
        Assert.DoesNotContain("pay", cut.Find(".storefront-print").TextContent, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("draft", true)]
    [InlineData("published", false)]
    [InlineData("lapsed", true)]
    public void A_listing_nobody_can_see_has_no_window_sign(string name, bool open)
    {
        var loaded = State(name, filled: true, open: open);
        loaded["listing"]!["id"] = "lst_a1";
        Assert.Empty(Show(loaded).FindAll("[data-map-tell]"));
    }

    [Theory]
    [InlineData("published", true, "[data-map-confirm]", "[data-confirm-listing]")]
    [InlineData("lapsed", false, "[data-map-lapsed]", "[data-put-back]")]
    public void One_click_confirms_a_listing_or_puts_it_back_and_keeps_what_was_typed(string name, bool due, string banner, string button)
    {
        var cut = Show(State(name, filled: true, open: true, confirmDue: due));
        Assert.Equal(name == "lapsed", cut.FindAll("[data-map-live]").Count == 0);
        cut.Find("#map-name").Input("Typed since");
        state = State("published", filled: true, open: true);
        cut.Find(banner).QuerySelector(button)!.Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(banner)));
        lock (sent) Assert.Contains(sent, s => s.Method == "POST" && s.Path == "/v1/pay/stores/sto_1/map-listing/confirm");
        Assert.NotEmpty(cut.FindAll("[data-map-live]"));
        Assert.Equal("Typed since", cut.Find("#map-name").GetAttribute("value"));
    }

    [Fact]
    public void Otherwise_neither_question_is_asked()
    {
        var cut = Show(State("published", filled: true, open: true));
        Assert.Empty(cut.FindAll("[data-map-confirm], [data-map-lapsed]"));
    }

    [Theory]
    [InlineData("lapsed", false, "lapsed")]
    [InlineData("published", true, "confirm")]
    [InlineData("published", false, null)]
    [InlineData("draft", false, null)]
    [InlineData("hidden", false, null)]
    public void The_dashboards_first_page_points_to_it(string name, bool due, string? notice)
    {
        state = State(name, filled: true, confirmDue: due);
        var cut = Render<MapListingNotice>(p => p.Add(x => x.StoreId, "sto_1").Add(x => x.Send, Answer));
        cut.WaitForAssertion(() => { lock (sent) Assert.Contains(sent, s => s.Path == "/v1/pay/stores/sto_1/map-listing"); });
        if (notice is null) { Assert.Equal("", cut.Markup.Trim()); return; }
        cut.WaitForAssertion(() => Assert.Equal("/merchant/map", cut.Find($"[data-map-notice={notice}] a").GetAttribute("href")));
    }

    [Fact]
    public void The_first_page_works_when_that_cannot_be_read()
    {
        foreach (var send in new Func<HttpMethod, string, object?, Task<HttpResponseMessage>>[]
                 {
                     (_, _, _) => throw new HttpRequestException(), (_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)),
                     (_, _, _) => Task.FromResult(new HttpResponseMessage { Content = new StringContent("<html>", Encoding.UTF8, "application/json") }),
                 })
            Assert.Equal("", Render<MapListingNotice>(p => p.Add(x => x.StoreId, "sto_1").Add(x => x.Send, send)).Markup.Trim());
    }

    [Fact]
    public void Taking_it_off_asks_first()
    {
        var cut = Show(State("published", filled: true));
        cut.Find("[data-remove]").Click();
        Assert.False(Sent("DELETE"));
        cut.FindAll(".ui-dialog button").Single(b => b.TextContent.Trim() == "Take off the map").Click();
        cut.WaitForAssertion(() => Assert.True(Sent("DELETE")));
    }
}
