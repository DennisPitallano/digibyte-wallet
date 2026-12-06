using System.Net;

namespace DigiByte.NodeApi.Middleware;

/// <summary>
/// Uses the visitor's address that the node-proxy passes in <c>X-Visitor-IP</c> (specs/038, research R6).
///
/// Behind the proxy every request reaches NodeApi from the proxy's tailnet address, so without this every visitor
/// would share one rate-limit bucket. Caddy works out the real client through Railway's edge (<c>trusted_proxies</c>)
/// and sends it as <c>X-Visitor-IP {client_ip}</c>, replacing anything the visitor sent.
///
/// The header is believed only when the connection itself comes from the Tailscale range (100.64.0.0/10) or loopback,
/// so a device on the home network cannot fake an address. Used only to key rate limits; never for authorization,
/// and never logged.
/// </summary>
public class VisitorAddress
{
    public const string HeaderName = "X-Visitor-IP";

    private static readonly IPNetwork Tailnet = IPNetwork.Parse("100.64.0.0/10");

    private readonly RequestDelegate _next;

    public VisitorAddress(RequestDelegate next) => _next = next;

    public static bool IsTrustedPeer(IPAddress? peer)
    {
        if (peer is null) return false;
        if (peer.IsIPv4MappedToIPv6) peer = peer.MapToIPv4();
        return IPAddress.IsLoopback(peer) || Tailnet.Contains(peer);
    }

    public Task InvokeAsync(HttpContext context)
    {
        if (IsTrustedPeer(context.Connection.RemoteIpAddress)
            && context.Request.Headers[HeaderName].ToString() is { Length: > 0 } value
            && IPAddress.TryParse(value.Trim(), out var visitor))
        {
            context.Connection.RemoteIpAddress = visitor;
        }
        return _next(context);
    }
}
