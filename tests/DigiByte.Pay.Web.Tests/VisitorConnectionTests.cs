using System.Net;
using System.Text;
using DigiByte.Pay.Web.Components.Shared;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Pay.Web.Tests;

/// <summary>Signed-in calls name the visitor, so the API's audit log records the merchant's address, not this server's.</summary>
public class VisitorConnectionTests : BunitContext
{
    /// <summary>The proxy's X-Forwarded-For for a browser at <paramref name="address"/>, which claimed to be another.</summary>
    private static DefaultHttpContext RequestFrom(string address)
    {
        var http = new DefaultHttpContext();
        http.Request.Headers["X-Forwarded-For"] = $"198.51.100.1, {address}";
        return http;
    }

    internal static VisitorConnection ConnectedFrom(string address)
    {
        var connection = new VisitorConnection(new HttpContextAccessor { HttpContext = RequestFrom(address) });
        connection.OnConnectionUpAsync(null!, default).GetAwaiter().GetResult();
        return connection;
    }

    internal static (string? Address, string? Key) Sent(HttpRequestMessage request) =>
        (Header(request, "X-DigiPay-Client-Address"), Header(request, "X-DigiPay-Client-Key"));

    private static string? Header(HttpRequestMessage request, string name) =>
        request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    [Fact]
    public async Task The_address_outlives_the_request_and_follows_a_reconnect()
    {
        var accessor = new HttpContextAccessor { HttpContext = RequestFrom("203.0.113.9") };
        var connection = new VisitorConnection(accessor);
        await connection.OnConnectionUpAsync(null!, default);
        accessor.HttpContext = null;
        Assert.Equal("203.0.113.9", connection.Address);

        accessor.HttpContext = RequestFrom("203.0.113.77"); // the phone moved from Wi-Fi to mobile data
        await connection.OnConnectionUpAsync(null!, default);
        Assert.Equal("203.0.113.77", connection.Address);
    }

    private void Use(IHttpClientFactory api)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLogging();
        Services.AddSingleton(api);
        Services.AddScoped<ToastService>();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [VisitorHeaders.ConfigKey] = "k1" }).Build());
        Services.AddScoped(_ => ConnectedFrom("203.0.113.9"));
    }

    [Fact]
    public void Checking_a_DigiDollar_key_names_the_visitor()
    {
        var api = new Api("{}");
        Use(api);
        var cut = Render<DdKeyCard>(p => p.Add(x => x.Token, "dps_test").Add(x => x.StoreId, "sto_1").Add(x => x.Network, "mainnet"));
        cut.Find("#dd-key-input").Input("xpub6Example");
        cut.Find("[data-dd-key-check]").Click();

        cut.WaitForAssertion(() => Assert.NotNull(api.Last));
        Assert.Equal(("203.0.113.9", "k1"), Sent(api.Last!));
    }

    [Fact]
    public void The_audit_log_says_when_an_address_is_unknown()
    {
        Use(new Api("""
            {"items":[
              {"id":"a1","action":"store.update","actorType":"Session","actorId":"dps_a","actorIp":"203.0.113.9","targetType":"Store","targetId":"sto_1","createdAt":"2026-12-27T10:00:00Z"},
              {"id":"a2","action":"store.update","actorType":"Session","actorId":"dps_a","actorIp":null,"targetType":"Store","targetId":"sto_1","createdAt":"2026-12-27T09:00:00Z"},
              {"id":"a3","action":"session.late_reconciled","actorType":"System","actorId":null,"actorIp":null,"targetType":"Session","targetId":"ses_1","createdAt":"2026-12-27T08:00:00Z"}
            ],"nextCursor":null}
            """));
        var cut = Render<AuditPanel>(p => p.Add(x => x.Token, "dps_test"));

        cut.WaitForAssertion(() => Assert.Equal(["203.0.113.9", "Unknown", "—"],
            cut.FindAll("td[data-label=IP]").Select(td => td.TextContent.Trim())));
    }

    private sealed class Api(string body) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpRequestMessage? Last { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://pay-api.test") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
