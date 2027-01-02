using System.Net;
using System.Text;
using Bunit;
using DigiByte.Pay.Web.Components.Shared;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigiByte.Pay.Web.Tests;

/// <summary>"Tell me when I'm paid": only new payments are announced, each once, and nothing is asked while it is off.</summary>
public class PaidAlertsTests : BunitContext
{
    private readonly Api api = new();
    private readonly BunitJSModuleInterop module;
    private readonly PaidAlerts alerts;

    public PaidAlertsTests()
    {
        JSInterop.Setup<string?>("localStorage.getItem", "digipay-token").SetResult("dps_test");
        module = JSInterop.SetupModule("/js/paid-alerts.js");
        module.Mode = JSRuntimeMode.Loose;
        module.Setup<string>("permission").SetResult("granted");
        module.Setup<bool>("announce", _ => true).SetResult(false);
        alerts = new PaidAlerts(api, JSInterop.JSRuntime, new ToastService(), NullLogger<PaidAlerts>.Instance);
    }

    [Fact]
    public async Task Off_asks_nothing()
    {
        module.Setup<bool>("isOn").SetResult(false);
        await alerts.EnterAsync();
        Assert.False(alerts.On);
        Assert.Equal(0, api.Asked);
    }

    [Fact]
    public async Task What_was_paid_before_is_no_news_and_each_payment_is_told_once()
    {
        module.Setup<bool>("isOn").SetResult(true);
        api.Paid.Add("ses_old");
        await alerts.EnterAsync();
        Assert.Empty(module.Invocations["announce"]);

        api.Paid.Insert(0, "ses_new");
        await alerts.CheckAsync();
        await alerts.CheckAsync();

        var told = Assert.Single(module.Invocations["announce"]);
        Assert.Equal(["€3.50 received · Coffee", 1, "/merchant/sessions/ses_new"], told.Arguments);

        // With no dashboard page open nothing is asked any more.
        alerts.Leave();
        var asked = api.Asked;
        await alerts.CheckAsync();
        Assert.Equal(asked, api.Asked);
        await alerts.DisposeAsync();
    }

    [Theory]
    [InlineData("DD", 1250L, null, "12.50 DD received")]
    [InlineData("DGB", null, null, "1,234.5 DGB received")]
    public void Amounts_read_in_the_currency_of_the_payment(string currency, long? cents, string? label, string expected) =>
        Assert.Equal(expected, PaidAlerts.Describe([new("ses_1", 123_450_000_000, Label: label, Currency: currency, AmountCentsDd: cents)]));

    private sealed class Api : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Paid { get; } = [];
        public int Asked { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://pay-api.test") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked++;
            var rows = Paid.Select(id => $$"""{"id":"{{id}}","amountSatoshis":100000000,"fiatCurrency":"EUR","fiatAmount":3.5,"label":"Coffee"}""");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"sessions":[{{string.Join(",", rows)}}]}""", Encoding.UTF8, "application/json") });
        }
    }
}
