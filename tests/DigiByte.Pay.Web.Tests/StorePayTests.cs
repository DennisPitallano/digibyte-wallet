using System.Net;
using System.Text;
using DigiByte.Pay.Web.Components.Pages;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Pay.Web.Tests;

/// <summary>specs/045 T014: the store pay page a shopper reaches by scanning a storefront sign.</summary>
public class StorePayTests : BunitContext
{
    private const string Page = "{\"storeName\":\"Corner Cafe\",\"network\":\"mainnet\",\"available\":true,\"currency\":\"PHP\",\"rateAvailable\":true}";

    private readonly Api api = new();

    public StorePayTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLogging();
        Services.AddSingleton(new PayApiUrl("http://pay-api.test"));
        Services.AddSingleton<IHttpClientFactory>(new Factory(api));
        Services.AddScoped<ToastService>();
        Services.AddScoped<LiveAnnouncer>();
        AddBunitPersistentComponentState();
    }

    private IRenderedComponent<StorePay> Show()
    {
        var cut = Render<StorePay>(p => p.Add(x => x.StoreId, "sto_abc"));
        cut.WaitForAssertion(() => Assert.DoesNotContain("aria-busy", cut.Markup));
        return cut;
    }

    private static void Submit(IRenderedComponent<StorePay> cut, string amount, string note = "")
    {
        cut.Find("#store-amount").Input(amount);
        cut.Find("#store-note").Input(note);
        cut.Find("form").Submit();
    }

    [Fact]
    public void It_asks_for_an_amount_in_the_stores_currency()
    {
        var cut = Show();

        Assert.Contains("Corner Cafe", cut.Markup);
        Assert.Contains("PHP", cut.Markup);
        Assert.Equal("decimal", cut.Find("#store-amount").GetAttribute("inputmode"));
        Assert.Equal("60", cut.Find("#store-note").GetAttribute("maxlength"));
    }

    [Fact]
    public void Continuing_opens_the_checkout()
    {
        api.Checkout = () => Api.Json(HttpStatusCode.Created, "{\"sessionId\":\"ses_new\"}");
        var cut = Show();

        Submit(cut, "150", "Table 4");

        cut.WaitForAssertion(() => Assert.EndsWith("/pay/ses_new", Services.GetRequiredService<NavigationManager>().Uri));
        Assert.Equal("{\"amount\":\"150\",\"unit\":\"PHP\",\"note\":\"Table 4\"}", api.LastBody);
    }

    [Theory]
    [InlineData(429, "too_many_requests", "Wait a minute")]
    [InlineData(503, "busy", "Try again in a few minutes")]
    [InlineData(400, "invalid_amount", "Enter an amount")]
    [InlineData(400, "out_of_range", "too small or too large")]
    [InlineData(500, "whatever", "Something went wrong")]
    public void A_refusal_is_explained_beside_the_field_and_keeps_what_was_typed(int status, string error, string says)
    {
        api.Checkout = () => Api.Json((HttpStatusCode)status, $"{{\"error\":\"{error}\"}}");
        var cut = Show();

        Submit(cut, "150", "Table 4");

        cut.WaitForAssertion(() => Assert.Contains(says, cut.Find("[role=alert]").TextContent));
        Assert.Equal("150", cut.Find("#store-amount").GetAttribute("value"));
        Assert.Equal("Table 4", cut.Find("#store-note").GetAttribute("value"));
    }

    [Fact]
    public void An_empty_amount_is_not_sent()
    {
        var cut = Show();

        Submit(cut, "  ");

        cut.WaitForAssertion(() => Assert.Contains("Enter an amount", cut.Find("[role=alert]").TextContent));
        Assert.Null(api.LastBody);
    }

    [Fact]
    public void With_no_rate_the_amount_is_in_dgb()
    {
        api.PageBody = Page.Replace("\"rateAvailable\":true", "\"rateAvailable\":false");
        api.Checkout = () => Api.Json(HttpStatusCode.Created, "{\"sessionId\":\"ses_new\"}");
        var cut = Show();

        Submit(cut, "100");

        cut.WaitForAssertion(() => Assert.Contains("\"unit\":\"DGB\"", api.LastBody));
    }

    [Fact]
    public void A_page_that_is_off_says_so()
    {
        api.PageBody = Page.Replace("\"available\":true", "\"available\":false");

        var cut = Show();

        Assert.Contains("isn't taking payments here right now", cut.Markup.Replace("&#x27;", "'"));
        Assert.Empty(cut.FindAll("form"));
    }

    [Fact]
    public void An_unknown_store_is_not_found()
    {
        api.PageStatus = HttpStatusCode.NotFound;

        var cut = Show();

        Assert.Contains("We can't find this shop", cut.Find("h1").TextContent);
        Assert.Contains("don't send money", cut.Find("main").TextContent);
        Assert.Empty(cut.FindAll("form"));
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = new Uri("http://pay-api.test") };
    }

    private sealed class Api : HttpMessageHandler
    {
        public string PageBody { get; set; } = Page;
        public HttpStatusCode PageStatus { get; set; } = HttpStatusCode.OK;
        public Func<HttpResponseMessage> Checkout { get; set; } = () => Json(HttpStatusCode.ServiceUnavailable, "{}");
        public string? LastBody { get; private set; }

        public static HttpResponseMessage Json(HttpStatusCode status, string body) =>
            new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Get) return Json(PageStatus, PageBody);
            LastBody = await request.Content!.ReadAsStringAsync(ct);
            return Checkout();
        }
    }
}
