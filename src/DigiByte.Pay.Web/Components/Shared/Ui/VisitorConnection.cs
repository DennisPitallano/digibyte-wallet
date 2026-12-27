using Microsoft.AspNetCore.Components.Server.Circuits;

namespace DigiByte.Pay.Web.Components.Shared.Ui;

/// <summary>
/// The visitor's address on this page's live connection (one per circuit). Later clicks have no request of their own to
/// read it from, so it is taken each time the browser connects: at the start, and again after a dropped connection comes
/// back, which may be from another network.
/// </summary>
public sealed class VisitorConnection(IHttpContextAccessor http) : CircuitHandler
{
    public string? Address { get; private set; }

    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        Address = http.HttpContext is { } context ? VisitorHeaders.AddressOf(context) : null;
        return Task.CompletedTask;
    }
}
