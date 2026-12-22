namespace DigiByte.Pay.Web.Components.Shared.Ui;

/// <summary>
/// Pay.Web calls the API from its own server, so without help every visitor shares one rate limit. With
/// <c>DigiPay:TrustedClientKey</c> set on both apps, requests carry the visitor's address for the API to count instead
/// (the API's <c>TrustedClient</c>).
/// </summary>
public static class VisitorHeaders
{
    public const string ConfigKey = "DigiPay:TrustedClientKey";

    // Behind the hosting proxy the visitor is the rightmost X-Forwarded-For entry (the proxy appends it; anything to its
    // left is what the caller claimed), as the API reads it (DigiByte.Server.Shared ClientAddress). Otherwise the socket.
    public static string? AddressOf(HttpContext context)
    {
        var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();
        var last = forwarded.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        if (last is not null && System.Net.IPAddress.TryParse(last, out var ip)) return ip.ToString();
        return context.Connection.RemoteIpAddress?.ToString();
    }

    public static void Add(HttpRequestMessage request, IConfiguration? config, string? visitorAddress)
    {
        var key = config?[ConfigKey];
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(visitorAddress)) return;
        request.Headers.TryAddWithoutValidation("X-DigiPay-Client-Address", visitorAddress);
        request.Headers.TryAddWithoutValidation("X-DigiPay-Client-Key", key);
    }
}
