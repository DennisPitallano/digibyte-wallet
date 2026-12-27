using System.Net;
using System.Security.Cryptography;
using System.Text;
using DigiByte.Server.Shared;

namespace DigiByte.Pay.Api.Auth;

/// <summary>
/// The address a per-client rate limit counts against, and the one the audit log records.
/// Pay.Web (Blazor Server) calls this API from its own server, so
/// without help every merchant signing in through it looks like one client and shares one allowance. When
/// <c>DigiPay:TrustedClientKey</c> is set on both apps, Pay.Web sends the visitor's address in
/// <see cref="AddressHeader"/> together with the key in <see cref="KeyHeader"/>; only then is that address used. A
/// missing or wrong key falls back to the caller's own address (<see cref="ClientAddress"/>), so nobody else can pick
/// the bucket they are counted in.
/// </summary>
public static class TrustedClient
{
    public const string AddressHeader = "X-DigiPay-Client-Address";
    public const string KeyHeader = "X-DigiPay-Client-Key";
    public const string ConfigKey = "DigiPay:TrustedClientKey";

    public static string AddressOf(HttpContext ctx) =>
        VisitorOf(ctx) is { } visitor ? "visitor:" + visitor : ClientAddress.Of(ctx);

    /// <summary>The visitor Pay.Web named, or null when it named none or the key is missing or wrong.</summary>
    public static IPAddress? VisitorOf(HttpContext ctx) =>
        SentByPayWeb(ctx) && IPAddress.TryParse(ctx.Request.Headers[AddressHeader].ToString().Trim(), out var visitor)
            ? visitor
            : null;

    /// <summary>
    /// The address to write in the audit log as the merchant's, or null when it isn't known. Dashboard sessions and POS
    /// tablet keys (<paramref name="usedThroughPayWeb"/>) are used through Pay.Web, so without a visitor named by it the
    /// caller's address is only that server's and is not recorded. Any other API key is called from the merchant's side.
    /// </summary>
    public static string? AuditAddressOf(HttpContext ctx, bool usedThroughPayWeb)
    {
        if (VisitorOf(ctx) is { } visitor) return visitor.ToString();
        if (usedThroughPayWeb || SentByPayWeb(ctx)) return null;
        return IPAddress.TryParse(ClientAddress.Of(ctx), out var caller) ? caller.ToString() : null;
    }

    private static bool SentByPayWeb(HttpContext ctx)
    {
        var configured = ctx.RequestServices.GetService<IConfiguration>()?[ConfigKey];
        return !string.IsNullOrEmpty(configured)
            && ctx.Request.Headers.TryGetValue(KeyHeader, out var sentKey)
            && KeyMatches(configured, sentKey.ToString());
    }

    private static bool KeyMatches(string expected, string sent) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)),
            SHA256.HashData(Encoding.UTF8.GetBytes(sent)));
}
