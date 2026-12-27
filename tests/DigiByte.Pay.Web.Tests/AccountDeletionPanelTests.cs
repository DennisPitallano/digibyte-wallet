using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using DigiByte.Pay.Web.Components.Pages;
using DigiByte.Pay.Web.Components.Shared;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Pay.Web.Tests;

/// <summary>"Delete account" in the dashboard's settings.</summary>
public class AccountDeletionPanelTests : BunitContext
{
    private readonly Api api = new();

    public AccountDeletionPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLogging();
        Services.AddSingleton<IHttpClientFactory>(api);
        Services.AddScoped<LiveAnnouncer>();
    }

    private IRenderedComponent<AccountDeletionPanel> Opened()
    {
        var cut = Render<AccountDeletionPanel>(p => p.Add(x => x.Token, "dps_test"));
        cut.Find("[data-delete-account] button").Click();
        cut.WaitForAssertion(() => cut.Find("[role=dialog]"));
        return cut;
    }

    private static AngleSharp.Dom.IElement Confirm(IRenderedComponent<AccountDeletionPanel> cut) => cut.Find(".ui-dialog-actions .btn-danger");
    private static AngleSharp.Dom.IElement Button(IRenderedComponent<AccountDeletionPanel> cut, string text) =>
        cut.FindAll("button").Single(b => b.TextContent.Trim() == text);

    [Fact]
    public void It_deletes_only_after_the_name_is_typed_then_signs_out()
    {
        var cut = Opened();
        Assert.Contains("can't be undone", cut.Find("[role=dialog]").TextContent);
        Assert.Contains("2 stores", cut.Find("[role=dialog]").TextContent);
        Assert.True(Confirm(cut).HasAttribute("disabled"));

        cut.Find("#delete-confirm").Input("Corner");
        Assert.True(Confirm(cut).HasAttribute("disabled"));
        cut.Find("#delete-confirm").Input(" corner cafe ");
        Assert.False(Confirm(cut).HasAttribute("disabled"));
        Assert.DoesNotContain(api.Requests, r => r.StartsWith("POST"));

        Confirm(cut).Click();
        cut.WaitForAssertion(() => Assert.EndsWith("/merchant/deleted", Services.GetRequiredService<NavigationManager>().Uri));
        Assert.Equal("corner cafe", api.Confirm);
        Assert.Equal("Bearer dps_test", api.Authorization);
        Assert.Contains(JSInterop.Invocations, i => i.Identifier == "localStorage.removeItem" && Equals(i.Arguments[0], "digipay-token"));
    }

    [Fact]
    public void Payments_in_progress_are_listed_and_stop_it()
    {
        api.OpenCount = 7;
        var cut = Opened();

        Assert.Contains("7 payments are still in progress", cut.Find("[data-open-payments]").TextContent);
        Assert.Equal("/merchant/sessions/ses_1", cut.Find("[data-open-payments] a").GetAttribute("href"));
        Assert.Empty(cut.FindAll("#delete-confirm"));
        Assert.True(Confirm(cut).HasAttribute("disabled"));
    }

    [Fact]
    public void A_payment_that_starts_while_the_dialog_is_open_is_shown()
    {
        var cut = Opened();
        cut.Find("#delete-confirm").Input("Corner Cafe");
        api.Answer = HttpStatusCode.Conflict;
        api.OpenCount = 1;

        Confirm(cut).Click();

        cut.WaitForAssertion(() => Assert.Contains("1 payment is still in progress", cut.Find("[data-open-payments]").TextContent));
        Assert.Contains("nothing was deleted", cut.Find("[role=alert]").TextContent);
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "localStorage.removeItem");
    }

    [Fact]
    public void A_failure_keeps_the_merchant_signed_in_and_says_so()
    {
        var cut = Opened();
        cut.Find("#delete-confirm").Input("Corner Cafe");
        api.Answer = HttpStatusCode.InternalServerError;

        Confirm(cut).Click();

        cut.WaitForAssertion(() => Assert.Contains("couldn't do that right now", cut.Find("[role=alert]").TextContent));
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "localStorage.removeItem");
    }

    [Fact]
    public void Late_payments_are_a_warning_only()
    {
        api.Watched = 3;
        var cut = Opened();
        Assert.Contains("3 finished payments", cut.Find("[data-watched-payments]").TextContent);
        Assert.NotNull(cut.Find("#delete-confirm"));
    }

    [Fact]
    public void The_download_holds_every_payment_with_one_header()
    {
        api.Payments = 20_001;
        var cut = Opened();
        Button(cut, "Download payments (CSV)").Click();

        cut.WaitForAssertion(() => Assert.Contains(JSInterop.Invocations, i => i.Identifier == "digipayDownloadBlob"));
        var file = Encoding.UTF8.GetString(Convert.FromBase64String((string)JSInterop.Invocations["digipayDownloadBlob"].Single().Arguments[2]!));
        Assert.Equal("id\nrow0\nrow10000\nrow20000\n", file);
    }

    [Fact]
    public void The_page_afterwards_says_what_happened()
    {
        var cut = Render<AccountDeleted>();
        Assert.Contains("Your account is deleted", cut.Find("h1").TextContent);
        Assert.Contains("new, empty account", cut.Find("main").TextContent);
    }

    private sealed class Api : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Requests { get; } = [];
        public int OpenCount { get; set; }
        public int Watched { get; set; }
        public int Payments { get; set; } = 12;
        public HttpStatusCode Answer { get; set; } = HttpStatusCode.NoContent;
        public string? Confirm { get; private set; }
        public string? Authorization { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://pay-api.test") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            lock (Requests) Requests.Add($"{request.Method} {path}");
            if (path == "/v1/pay/me/deletion")
            {
                var open = string.Join(",", Enumerable.Range(1, Math.Min(OpenCount, 5)).Select(i =>
                    $$"""{"id":"ses_{{i}}","storeId":"sto_1","storeName":"Main","label":null,"status":"pending"}"""));
                return Text($$"""{"confirmText":"Corner Cafe","storeCount":2,"paymentCount":{{Payments}},"openCount":{{OpenCount}},"open":[{{open}}],"watchedCount":{{Watched}}}""");
            }
            if (path == "/v1/pay/sessions")
                return Text($"id\nrow{System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["skip"]}\n", "text/csv");
            Assert.Equal("/v1/pay/me/delete", path);
            Confirm = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!["confirm"]!.GetValue<string>();
            Authorization = request.Headers.GetValues("Authorization").Single();
            return new HttpResponseMessage(Answer);
        }

        private static HttpResponseMessage Text(string body, string type = "application/json") =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, type) };
    }
}
