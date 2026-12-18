using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Api.Tests;

/// <summary>The price proxy (simple, coin, fx): only wallet currencies are accepted, answers are cacheable and compressed, failures are not cacheable.</summary>
public class PriceEndpointsTests
{
    private sealed class Upstream : HttpMessageHandler
    {
        public int Calls;
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Body = "{\"digibyte\":{\"usd\":0.01},\"market_data\":{\"padding\":\"" + new string('x', 4000) + "\"}}";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class Factory(Upstream upstream) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.ConfigureServices(services =>
                services.AddHttpClient("CoinGeckoProxy").ConfigurePrimaryHttpMessageHandler(() => upstream));
        }
    }

    [Fact]
    public async Task A_currency_that_is_not_a_wallet_currency_is_refused_without_asking_upstream()
    {
        var upstream = new Upstream();
        using var f = new Factory(upstream);
        using var client = f.CreateClient();

        var response = await client.GetAsync("/api/price/simple?currency=usd%26ids%3Dbitcoin");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, upstream.Calls);
    }

    [Fact]
    public async Task A_good_answer_can_be_cached_for_a_minute()
    {
        using var f = new Factory(new Upstream());
        using var client = f.CreateClient();

        var response = await client.GetAsync("/api/price/simple?currency=usd");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("public, max-age=60", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task A_failed_upstream_is_not_marked_cacheable()
    {
        using var f = new Factory(new Upstream { Status = HttpStatusCode.TooManyRequests });
        using var client = f.CreateClient();

        var response = await client.GetAsync("/api/price/coin");

        Assert.Equal((HttpStatusCode)429, response.StatusCode);
        Assert.Null(response.Headers.CacheControl);
    }

    [Fact]
    public async Task The_coin_answer_is_compressed_when_the_client_accepts_gzip()
    {
        using var f = new Factory(new Upstream());
        using var client = f.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/price/coin");
        request.Headers.AcceptEncoding.ParseAdd("gzip");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("gzip", response.Content.Headers.ContentEncoding);
    }
}
