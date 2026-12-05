using System.Net;
using DigiByte.NodeApi.Middleware;
using Microsoft.AspNetCore.Http;

namespace DigiByte.NodeApi.Tests;

/// <summary>specs/038 T019: the visitor's address from the node-proxy is believed only from the tailnet or loopback.</summary>
public class VisitorAddressTests
{
    private static async Task<IPAddress?> RunAsync(string peer, string? header)
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        if (header is not null) ctx.Request.Headers[VisitorAddress.HeaderName] = header;
        IPAddress? seen = null;
        await new VisitorAddress(c => { seen = c.Connection.RemoteIpAddress; return Task.CompletedTask; }).InvokeAsync(ctx);
        return seen;
    }

    [Theory]
    [InlineData("100.64.0.1")]
    [InlineData("100.101.102.103")]
    [InlineData("100.127.255.254")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:100.80.1.2")]
    public async Task FromTheTailnetOrLoopback_TheHeaderIsUsed(string peer)
    {
        Assert.Equal(IPAddress.Parse("198.51.100.7"), await RunAsync(peer, "198.51.100.7"));
    }

    [Theory]
    [InlineData("192.168.1.20")]
    [InlineData("10.0.0.5")]
    [InlineData("100.128.0.1")]
    [InlineData("203.0.113.9")]
    public async Task FromAnyoneElse_TheHeaderIsIgnored(string peer)
    {
        Assert.Equal(IPAddress.Parse(peer), await RunAsync(peer, "198.51.100.7"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-address")]
    [InlineData("198.51.100.7, 203.0.113.1")]
    public async Task ABadHeader_LeavesThePeerAddress(string header)
    {
        Assert.Equal(IPAddress.Parse("100.64.0.1"), await RunAsync("100.64.0.1", header));
    }

    [Fact]
    public async Task NoHeader_LeavesThePeerAddress()
    {
        Assert.Equal(IPAddress.Parse("100.64.0.1"), await RunAsync("100.64.0.1", null));
    }

    [Fact]
    public async Task IPv6Visitors_AreAccepted()
    {
        Assert.Equal(IPAddress.Parse("2001:db8::1"), await RunAsync("100.64.0.1", "2001:db8::1"));
    }
}
