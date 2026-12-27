using System.Net;
using System.Text;
using DigiByte.Pay.Web.Components.Pages;
using DigiByte.Pay.Web.Components.Shared;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Pay.Web.Tests;

/// <summary>specs/048 T033: the operators' page of the merchant map.</summary>
public class MapOperatorPageTests : BunitContext
{
    private sealed class Api : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Sent { get; } = [];
        public HttpStatusCode QueueStatus { get; set; } = HttpStatusCode.OK;
        public HttpStatusCode ActionStatus { get; set; } = HttpStatusCode.OK;
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new("http://pay-api.test") };

        private static string Item(string id, string more) =>
            $$"""{"id":"{{id}}","version":"7d3c1d0e-0000-4000-8000-000000000001","name":"Shop {{id}}","cat":"food","cc":"DE","approx":false,"address":"Street 1","lat":52.5,"lon":13.4,"dgb":true,"dd":false,"publishedAt":"2026-12-01T10:00:00Z",{{more}}}""";

        public string? ApproveAnswer { get; set; }

        private static string Place(string id, string status, string pin, string more = "") =>
            $$"""{"id":"{{id}}","version":"7d3c1d0e-0000-4000-8000-000000000002","kind":"place","name":"Place {{id}}","cat":"shopping","website":null,"cc":"DE","address":"Street 5, Berlin","town":"Berlin","townLat":52.52,"townLon":13.41,{{pin}}"dgb":true,"dd":false,"proofUrl":"https://example.org/proof","status":"{{status}}","createdAt":"2026-12-01T10:00:00Z","checkedAt":{{(status == "approved" ? "\"2026-05-01T10:00:00Z\"" : "null")}},"onMap":true,"similar":[{{more}}]}""";

        private const string Pinned = "\"lat\":52.5,\"lon\":13.4,";

        private static string Report(string id, string reason, int count, string notes, string onMap) =>
            $$"""{"id":"{{id}}","reason":"{{reason}}","count":{{count}},"notes":[{{notes}}],"createdAt":"2026-12-01T10:00:00Z","lastReportedAt":"2026-12-02T10:00:00Z","listing":{{Item("lst_a", $"\"accountHasHidden\":false,\"onMap\":{onMap}")}}}""";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            lock (Sent) Sent.Add($"{request.Method} {request.RequestUri!.AbsolutePath} {body}".Trim());
            if (request.RequestUri.AbsolutePath.EndsWith("/approve") && ApproveAnswer is { } answer) return new(HttpStatusCode.Conflict) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
            if (request.RequestUri.AbsolutePath.EndsWith("/find-address")) return new(HttpStatusCode.OK) { Content = new StringContent("""[{"label":"Street 5, Berlin","lat":52.51,"lon":13.42}]""", Encoding.UTF8, "application/json") };
            if (request.Method != HttpMethod.Get) return new(ActionStatus) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            var suggestions = Place("plc_a", "waiting", "\"lat\":null,\"lon\":null,", """{"id":"plc_x","kind":"place","name":"<b>Old</b>","address":"Street 5","state":"removed","reason":"The owner asked"}""");
            var queue = $$"""{"open":false,"addressLookup":true,"suggestions":[{{suggestions}}],"dueCheck":[{{Place("plc_b", "approved", Pinned)}}],"counts":{"suggestions":1,"dueCheck":1,"reports":4,"toLookOver":1,"hidden":1},"reports":[{"id":"rpt_p","reason":"owner_removal","count":1,"notes":[],"createdAt":"2026-12-01T10:00:00Z","lastReportedAt":"2026-12-02T10:00:00Z","listing":null,"place":{{Place("plc_r", "approved", Pinned)}}},{{Report("rpt_a", "abusive", 7, "\"<b>Fake</b>\",\"Really\"", "true")}},{{Report("rpt_b", "closed", 1, "", "false")}},{"id":"rpt_c","reason":"closed","count":1,"notes":[],"createdAt":"2026-12-01T10:00:00Z","lastReportedAt":"2026-12-02T10:00:00Z","listing":null}],"toLookOver":[{{Item("lst_a", $"\"accountHasHidden\":true,\"onMap\":true,\"replaces\":{Place("plc_same", "approved", Pinned)}")}}],"hidden":[{{Item("lst_b", "\"hiddenAt\":\"2026-12-02T10:00:00Z\",\"hiddenReason\":\"Fake\",\"reviewRequestedAt\":\"2026-12-03T10:00:00Z\",\"accountHasHidden\":false")}}]}""";
            return new(QueueStatus) { Content = new StringContent(QueueStatus == HttpStatusCode.OK ? queue : "", Encoding.UTF8, "application/json") };
        }
    }

    private readonly Api api = new();

    private IRenderedComponent<MapOperator> Show(string? token = "dps_x")
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string?>("localStorage.getItem", "digipay-token").SetResult(token);
        Services.AddLogging();
        Services.AddScoped<ToastService>();
        Services.AddScoped<LiveAnnouncer>();
        Services.AddSingleton<IHttpClientFactory>(api);
        return Render<MapOperator>();
    }

    private bool Sent(string start) { lock (api.Sent) return api.Sent.Any(s => s.StartsWith(start)); }

    [Theory]
    [InlineData("dps_x", HttpStatusCode.NotFound)]
    [InlineData("dps_x", HttpStatusCode.Unauthorized)]
    [InlineData(null, HttpStatusCode.OK)]
    public void Everyone_else_sees_the_normal_not_found_page(string? token, HttpStatusCode status)
    {
        api.QueueStatus = status;
        var cut = Show(token);
        cut.WaitForAssertion(() => Assert.Contains("Page not found", cut.Markup));
        Assert.DoesNotContain("map", cut.Find("main").TextContent, StringComparison.OrdinalIgnoreCase);
        if (token is null) Assert.Empty(api.Sent);
    }

    [Theory]
    [InlineData("published", true)]
    [InlineData("hidden", true)]
    [InlineData("published", false)]
    public void An_operator_is_warned_when_a_place_may_give_away_a_private_address(string state, bool approx) =>
        Assert.Equal(approx, new DigiByte.Pay.Web.Components.Shared.MapPlaceReview.MatchDto("lst_a", "Home Bakery", "Berlin", state, null, approx).Text.Contains("reject this"));

    [Fact]
    public void A_listing_is_marked_or_hidden_with_a_reason()
    {
        var cut = Show();
        cut.WaitForElement("[data-map-item=lst_a]");
        Assert.NotEmpty(cut.FindAll("[data-account-hidden]"));
        cut.Find("[data-reviewed]").Click();
        cut.WaitForAssertion(() => Assert.True(Sent("POST /v1/pay/operator/map/listings/lst_a/reviewed {\"version\":\"7d3c1d0e")));

        cut.Find("[data-hide]").Click();
        AngleSharp.Dom.IElement Confirm() => cut.FindAll(".ui-dialog button").Single(b => b.TextContent.Trim() == "Hide");
        Assert.True(Confirm().HasAttribute("disabled"));
        cut.Find("#map-reason").Input("Not a shop");
        Confirm().Click();
        cut.WaitForAssertion(() => { lock (api.Sent) Assert.Contains(api.Sent, s => s.Contains("/hide") && s.Contains("Not a shop")); });
    }

    [Fact]
    public void A_hidden_one_shows_why_and_can_be_shown_again_or_kept_hidden()
    {
        var cut = Show();
        cut.WaitForElement("[data-tab=hidden]").Click();
        Assert.Contains("Fake", cut.Find("[data-map-item=lst_b]").TextContent);
        Assert.NotEmpty(cut.FindAll("[data-keep-hidden]"));
        cut.Find("[data-restore]").Click();
        cut.WaitForAssertion(() => Assert.True(Sent("POST /v1/pay/operator/map/listings/lst_b/restore")));
    }

    [Fact]
    public void A_listing_that_changed_is_loaded_again()
    {
        api.ActionStatus = HttpStatusCode.Conflict;
        var cut = Show();
        cut.WaitForElement("[data-reviewed]").Click();
        cut.WaitForAssertion(() => { lock (api.Sent) Assert.Equal(2, api.Sent.Count(s => s.StartsWith("GET"))); });
        Assert.Contains(Services.GetRequiredService<ToastService>().Items, t => t.Text.Contains("changed in the meantime"));
    }

    [Fact]
    public void Reports_show_why_how_often_and_the_notes_as_text()
    {
        var cut = Show();
        cut.WaitForElement("[data-tab=reports]").Click();
        Assert.Contains("(4)", cut.Find("[data-tab=reports]").TextContent);
        var first = cut.Find("[data-report=rpt_a]");
        Assert.Contains("Fake or offensive", first.TextContent);
        Assert.Contains("Reported 7 times", first.TextContent);
        Assert.Equal(["<b>Fake</b>", "Really"], first.QuerySelectorAll("li").Select(l => l.TextContent));
        // The same listing twice, each with its own report and card.
        Assert.Equal(2, cut.FindAll("[data-map-item=lst_a]").Count);
        Assert.Contains("isn't on the map now", cut.Find("[data-report=rpt_b]").TextContent);
        Assert.DoesNotContain("isn't on the map now", first.TextContent);
    }

    [Fact]
    public void A_report_is_closed_with_the_count_that_was_seen()
    {
        var cut = Show();
        cut.WaitForElement("[data-tab=reports]").Click();
        cut.Find("[data-map-item=lst_a] [data-resolve]").Click();
        cut.WaitForAssertion(() => Assert.True(Sent("POST /v1/pay/operator/map/reports/rpt_a/resolve {\"count\":7}")));

        api.ActionStatus = HttpStatusCode.Conflict;
        cut.WaitForAssertion(() => Assert.False(cut.Find("[data-resolve]").HasAttribute("disabled")));
        cut.Find("[data-resolve]").Click();
        cut.WaitForAssertion(() => Assert.Contains(Services.GetRequiredService<ToastService>().Items, t => t.Text.Contains("reported it again")));
    }

    [Fact]
    public void A_reported_listing_can_be_hidden_on_the_spot()
    {
        var cut = Show();
        cut.WaitForElement("[data-tab=reports]").Click();
        cut.Find("[data-hide]").Click();
        cut.Find("#map-reason").Input("Fake");
        cut.FindAll(".ui-dialog button").Single(b => b.TextContent.Trim() == "Hide").Click();
        cut.WaitForAssertion(() => Assert.True(Sent("POST /v1/pay/operator/map/listings/lst_a/hide")));
        Assert.Equal("true", cut.Find("[data-tab=reports]").GetAttribute("aria-pressed"));
    }

    [Fact]
    public void A_suggestion_shows_its_proof_and_what_is_similar_and_needs_a_pin()
    {
        var cut = Show();
        cut.WaitForElement("[data-tab=suggestions]").Click();
        var proof = cut.Find("[data-map-item=plc_a] [data-proof]");
        Assert.Equal(("https://example.org/proof", "_blank", "noopener noreferrer", "no-referrer"),
            (proof.GetAttribute("href"), proof.GetAttribute("target"), proof.GetAttribute("rel"), proof.GetAttribute("referrerpolicy")));
        Assert.Contains("<b>Old</b>, Street 5: removed earlier. Reason: The owner asked", cut.Find("[data-similar]").TextContent);

        cut.Find("[data-review]").Click();
        Assert.True(cut.Find("[data-approve]").HasAttribute("disabled"));
        cut.Find("[data-find-address]").Click();
        cut.WaitForElement(".map-results button").Click();
        cut.Find("#map-place-name").Input("Blue Note");
        api.ApproveAnswer = """{"error":"maybe_same","matches":[{"id":"lst_z","kind":"store","name":"Blue Note","address":"Street 5","state":"published","reason":null}]}""";
        cut.WaitForAssertion(() => Assert.False(cut.Find("[data-approve]").HasAttribute("disabled")));
        cut.Find("[data-place-review]").Submit();
        cut.WaitForAssertion(() => Assert.Contains("a DigiPay store on the map", cut.Find("[data-place-same]").TextContent));
        api.ApproveAnswer = null;
        cut.Find("[data-approve-anyway]").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-place-review]")));
        lock (api.Sent)
        {
            var approvals = api.Sent.Where(s => s.StartsWith("POST /v1/pay/operator/map/places/plc_a/approve")).ToList();
            Assert.Equal(2, approvals.Count);
            Assert.Contains("\"name\":\"Blue Note\"", approvals[0]);
            Assert.Contains("\"lat\":52.51,\"lon\":13.42,\"sameAsChecked\":false", approvals[0]);
            Assert.Contains("\"sameAsChecked\":true", approvals[1]);
        }
    }

    [Theory]
    [InlineData("suggestions", "plc_a", "[data-reject]", "Reject", "reject")]
    [InlineData("due", "plc_b", "[data-remove-place]", "Remove", "remove")]
    [InlineData("reports", "plc_r", "[data-remove-place]", "Remove", "remove")]
    public void Rejecting_and_removing_ask_for_a_reason(string tab, string id, string button, string label, string action)
    {
        var cut = Show();
        cut.WaitForElement($"[data-tab={tab}]").Click();
        cut.Find($"[data-map-item={id}] {button}").Click();
        AngleSharp.Dom.IElement Confirm() => cut.FindAll(".ui-dialog button").Single(b => b.TextContent.Trim() == label);
        Assert.True(Confirm().HasAttribute("disabled"));
        cut.Find("#map-place-reason").Input("Not open to the public");
        Confirm().Click();
        cut.WaitForAssertion(() => { lock (api.Sent) Assert.Contains(api.Sent, s => s.StartsWith($"POST /v1/pay/operator/map/places/{id}/{action}") && s.Contains("Not open to the public")); });
    }

    [Fact]
    public void A_place_is_checked_again_and_a_named_one_replaced()
    {
        var cut = Show();
        Assert.Contains("Place plc_same", cut.WaitForElement("[data-replaces=plc_same]").TextContent);
        cut.Find("[data-replace]").Click();
        cut.WaitForAssertion(() => Assert.True(Sent("POST /v1/pay/operator/map/listings/lst_a/replace-place {\"version\":\"7d3c1d0e")));
        cut.WaitForAssertion(() => Assert.False(cut.Find("[data-replace]").HasAttribute("disabled")));
        cut.Find("[data-tab=due]").Click();
        cut.Find("[data-recheck]").Click();
        cut.WaitForAssertion(() => Assert.True(Sent("POST /v1/pay/operator/map/places/plc_b/recheck {\"version\":\"7d3c1d0e")));
    }

    [Fact]
    public void Opening_the_map_asks_first()
    {
        var cut = Show();
        cut.WaitForElement("[data-switch-map]").Click();
        Assert.False(Sent("PUT"));
        cut.FindAll(".ui-dialog button").Single(b => b.TextContent.Trim() == "Open the map").Click();
        cut.WaitForAssertion(() => Assert.True(Sent("PUT /v1/pay/operator/map/open {\"open\":true}")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_operators_get_the_link_in_the_dashboard(bool isOperator)
    {
        Show();
        var shell = Render<DashboardShell>(p => p.Add(x => x.AccountName, "Shop").Add(x => x.IsMapOperator, isOperator));
        Assert.Equal(isOperator, shell.FindAll("a[href='/operator/map']").Count > 0);
        Assert.Empty(shell.FindAll("[data-map-waiting]"));
    }

    [Theory]
    [InlineData(12, "12 waiting")]
    [InlineData(250, "99+ waiting")]
    public void The_dashboard_says_how_much_waits_for_an_operator(int waiting, string shown)
    {
        Show();
        var shell = Render<DashboardShell>(p => p.Add(x => x.AccountName, "Shop").Add(x => x.IsMapOperator, true).Add(x => x.MapWaiting, waiting));
        Assert.All(shell.FindAll("[data-map-waiting]"), badge => Assert.Equal(shown, badge.TextContent));
        Assert.NotEmpty(shell.FindAll("[data-map-waiting]"));
    }
}
