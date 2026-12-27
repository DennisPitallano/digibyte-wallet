using System.Diagnostics;
using System.Net;
using System.Text;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DigiByte.Pay.Api.Tests;

/// <summary>Finding a typed address with OpenStreetMap (specs/048 research R5 and its usage policy).</summary>
public class MapAddressLookupTests
{
    private const string Berlin = """[{"lat":"52.52437","lon":"13.41053","display_name":"Teststrasse 12, Berlin"},{"lat":"95","lon":"0","display_name":"Nowhere"}]""";

    private sealed class FakeServer : HttpMessageHandler, IHttpClientFactory
    {
        public List<(string Url, string Headers, long At)> Asked { get; } = [];
        public Func<HttpResponseMessage> Answer { get; set; } = () => new(HttpStatusCode.OK) { Content = new StringContent(Berlin, Encoding.UTF8, "application/json") };
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Asked) Asked.Add((request.RequestUri!.AbsoluteUri, request.Headers.ToString(), Stopwatch.GetTimestamp()));
            return Task.FromResult(Answer());
        }
    }

    private sealed class MovableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeLog : ILogger<AddressLookup>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format) => Lines.Add(format(state, ex) + ex);
    }

    private static readonly PlaceIndex Places = new();
    private readonly FakeServer _server = new();
    private readonly MovableClock _clock = new();
    private readonly FakeLog _log = new();

    private AddressLookup Lookup(string? url = "https://nominatim.example/") => new(_server,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [AddressLookup.SettingName] = url }).Build(), Places, _log, _clock);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("http://nominatim.example/")]
    [InlineData("file:///etc/passwd")]
    public async Task It_is_off_without_a_secure_server_address(string? url)
    {
        var lookup = Lookup(url);
        Assert.False(lookup.IsOn);
        Assert.Equal(AddressLookupStatus.Unavailable, (await lookup.FindAsync("mer_a", "Teststrasse", default)).Status);
        Assert.Empty(_server.Asked);
    }

    [Fact]
    public async Task Only_the_typed_text_is_sent_and_the_answer_gets_country_and_time_zone()
    {
        var (status, found) = await Lookup().FindAsync("mer_secret", " Teststraße 12 & Co ", default);
        Assert.Equal(AddressLookupStatus.Ok, status);
        var place = Assert.Single(found);
        Assert.Equal(("Teststrasse 12, Berlin", "DE", "Europe/Berlin"), (place.Label, place.Country, place.Tz));

        var asked = Assert.Single(_server.Asked);
        Assert.Equal("https://nominatim.example/search?format=jsonv2&limit=5&q=Teststra%C3%9Fe%2012%20%26%20Co", asked.Url);
        Assert.DoesNotContain("mer_secret", asked.Url + asked.Headers);
    }

    [Fact]
    public async Task Requests_are_a_second_apart_for_everyone_together_and_answers_are_kept_30_days()
    {
        var lookup = Lookup();
        await Task.WhenAll(lookup.FindAsync("mer_a", "one street", default), lookup.FindAsync("mer_b", "two street", default), lookup.FindAsync("mer_c", "One  Street", default));
        Assert.Equal(2, _server.Asked.Count);
        Assert.True(Stopwatch.GetElapsedTime(_server.Asked[0].At, _server.Asked[1].At) >= TimeSpan.FromMilliseconds(990));

        _clock.Now += TimeSpan.FromDays(29);
        await lookup.FindAsync("mer_d", "ONE street", default);
        Assert.Equal(2, _server.Asked.Count);
        _clock.Now += TimeSpan.FromDays(2);
        await lookup.FindAsync("mer_d", "one street", default);
        Assert.Equal(3, _server.Asked.Count);
    }

    [Fact]
    public async Task An_account_gets_ten_a_minute()
    {
        var lookup = Lookup();
        for (var i = 0; i < 10; i++) Assert.Equal(AddressLookupStatus.Ok, (await lookup.FindAsync("mer_a", "same street", default)).Status);
        Assert.Equal(AddressLookupStatus.TooMany, (await lookup.FindAsync("mer_a", "same street", default)).Status);
        Assert.Equal(AddressLookupStatus.Ok, (await lookup.FindAsync("mer_b", "same street", default)).Status);
        _clock.Now += TimeSpan.FromSeconds(61);
        Assert.Equal(AddressLookupStatus.Ok, (await lookup.FindAsync("mer_a", "same street", default)).Status);
    }

    [Fact]
    public async Task A_failure_is_answered_not_kept_and_logged_without_the_address()
    {
        var lookup = Lookup();
        foreach (var bad in new Func<HttpResponseMessage>[]
        {
            () => new(HttpStatusCode.TooManyRequests), () => new(HttpStatusCode.OK) { Content = new StringContent("<html>") },
            () => new(HttpStatusCode.OK) { Content = new StringContent("""[{"lat":1}]""") }, () => throw new HttpRequestException("no route to Secret Street"),
        })
        {
            _server.Answer = bad;
            Assert.Equal(AddressLookupStatus.Unavailable, (await lookup.FindAsync("mer_a", "Secret Street", default)).Status);
        }
        Assert.Equal(4, _log.Lines.Count);
        Assert.DoesNotContain(_log.Lines, l => l.Contains("Secret", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_route_answers_503_while_it_is_off_and_identifies_digipay_when_on()
    {
        await using (var off = new MapTestHost())
        {
            var shop = await off.Merchant();
            Assert.False((await off.Get(shop)).Body.GetProperty("addressLookup").GetBoolean());
            var answer = await off.Send(HttpMethod.Post, "/v1/pay/map/find-address", shop.Token, new { q = "Teststrasse 12" });
            Assert.Equal((HttpStatusCode.ServiceUnavailable, "lookup_unavailable"), (answer.Status, answer.Body.GetProperty("error").GetString()));
            Assert.Equal(HttpStatusCode.BadRequest, (await off.Send(HttpMethod.Post, "/v1/pay/map/find-address", shop.Token, new { q = "ab" })).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await off.Send(HttpMethod.Post, "/v1/pay/map/find-address", null, new { q = "Teststrasse 12" })).Status);
        }

        await using var host = new MapTestHost(new Dictionary<string, string?> { [AddressLookup.SettingName] = "https://nominatim.example" });
        using var on = host.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddHttpClient(AddressLookup.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _server)));
        var merchant = await host.Merchant();
        using var response = await on.CreateClient().SendAsync(PayFactory.Authed(HttpMethod.Post, "/v1/pay/map/find-address", merchant.Token, new { q = "Teststrasse 12" }));
        Assert.Contains("Teststrasse 12, Berlin", await response.Content.ReadAsStringAsync());
        Assert.Contains(AddressLookup.UserAgent, Assert.Single(_server.Asked).Headers);
    }
}
