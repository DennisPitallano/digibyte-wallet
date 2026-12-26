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

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            lock (Sent) Sent.Add($"{request.Method} {request.RequestUri!.AbsolutePath} {body}".Trim());
            if (request.Method != HttpMethod.Get) return new(ActionStatus) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            var queue = $$"""{"open":false,"counts":{"toLookOver":1,"hidden":1},"toLookOver":[{{Item("lst_a", "\"accountHasHidden\":true")}}],"hidden":[{{Item("lst_b", "\"hiddenAt\":\"2026-12-02T10:00:00Z\",\"hiddenReason\":\"Fake\",\"reviewRequestedAt\":\"2026-12-03T10:00:00Z\",\"accountHasHidden\":false")}}]}""";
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
    }
}
