using System.Text.Json;
using DigiByte.Wallet.Models;
using Microsoft.Extensions.Caching.Memory;

namespace DigiByte.Api.Endpoints;

public static class PriceEndpoints
{
    public const string RateLimitPolicy = "price";

    /// <summary>
    /// Lets browsers and any shared cache reuse a successful answer for <paramref name="seconds"/> (the server itself caches for 60 s),
    /// so a wallet that reloads the page does not download the same payload again. Failures are never marked cacheable.
    /// </summary>
    private static RouteHandlerBuilder CachedFor(this RouteHandlerBuilder route, int seconds) =>
        route.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            if (result is not IStatusCodeHttpResult { StatusCode: >= 400 })
                context.HttpContext.Response.Headers.CacheControl = $"public, max-age={seconds}";
            return result;
        });

    public static RouteGroupBuilder MapPriceEndpoints(this RouteGroupBuilder group)
    {
        // GET /api/price/range?currency=usd&asset=dgb&from=2026-10-31&to=2026-12-01 — daily prices for a CSV export (spec 031)
        group.MapGet("/range", PriceRangeEndpoint.HandleAsync).RequireRateLimiting(PriceRangeEndpoint.RateLimitPolicy);

        // GET /api/price/simple?currency=usd
        group.MapGet("/simple", async (
            string? currency,
            IHttpClientFactory httpFactory,
            IMemoryCache cache) =>
        {
            currency = (currency ?? "usd").Trim().ToLowerInvariant();
            // Only wallet currencies: the value goes into the CoinGecko URL and into a cache key, so it must not be free text.
            if (FiatCurrencies.Find(currency) is null)
                return Results.BadRequest(new { error = "Unknown currency." });
            var cacheKey = $"price:simple:{currency}";

            if (cache.TryGetValue(cacheKey, out JsonElement cached))
                return Results.Json(cached);

            var http = httpFactory.CreateClient("CoinGeckoProxy");
            var url = $"https://api.coingecko.com/api/v3/simple/price?ids=digibyte&vs_currencies={currency}";
            var response = await http.GetAsync(url);

            if (!response.IsSuccessStatusCode)
                return Results.StatusCode((int)response.StatusCode);

            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            cache.Set(cacheKey, json, TimeSpan.FromSeconds(60));
            return Results.Json(json);
        }).RequireRateLimiting(RateLimitPolicy).CachedFor(60);

        // GET /api/price/coin — full coin data with sparkline
        group.MapGet("/coin", async (
            IHttpClientFactory httpFactory,
            IMemoryCache cache) =>
        {
            const string cacheKey = "price:coin";

            if (cache.TryGetValue(cacheKey, out JsonElement cached))
                return Results.Json(cached);

            var http = httpFactory.CreateClient("CoinGeckoProxy");
            var url = "https://api.coingecko.com/api/v3/coins/digibyte?localization=false&tickers=false&community_data=false&developer_data=false&sparkline=true";
            var response = await http.GetAsync(url);

            if (!response.IsSuccessStatusCode)
                return Results.StatusCode((int)response.StatusCode);

            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            cache.Set(cacheKey, json, TimeSpan.FromSeconds(60));
            return Results.Json(json);
        }).RequireRateLimiting(RateLimitPolicy).CachedFor(60);

        // GET /api/price/fx — USD exchange rates, for display currencies CoinGecko does not price DGB in
        group.MapGet("/fx", async (
            IHttpClientFactory httpFactory,
            IMemoryCache cache) =>
        {
            const string cacheKey = "price:fx";

            if (cache.TryGetValue(cacheKey, out JsonElement cached))
                return Results.Json(new { @base = "USD", rates = cached });

            var http = httpFactory.CreateClient("CoinGeckoProxy");
            var response = await http.GetAsync("https://open.er-api.com/v6/latest/USD");

            if (!response.IsSuccessStatusCode)
                return Results.StatusCode((int)response.StatusCode);

            var json = await response.Content.ReadFromJsonAsync<JsonElement>();
            if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("rates", out var rates) || rates.ValueKind != JsonValueKind.Object)
                return Results.StatusCode(StatusCodes.Status502BadGateway);

            var copy = rates.Clone();
            cache.Set(cacheKey, copy, TimeSpan.FromHours(6));
            return Results.Json(new { @base = "USD", rates = copy });
        }).RequireRateLimiting(RateLimitPolicy).CachedFor(300);

        return group;
    }
}
