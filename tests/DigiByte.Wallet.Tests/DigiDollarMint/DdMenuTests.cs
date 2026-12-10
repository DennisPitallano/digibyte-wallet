using DigiByte.Web.Services;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>
/// What the DigiDollar menu carries (spec 039): the scanned recipient handed to DigiDollar Send, in memory and once.
/// </summary>
public class DdMenuTests
{
    [Fact]
    public void The_handoff_gives_the_address_once()
    {
        var handoff = new DdRecipientHandoff();
        handoff.Set("dd-address");

        Assert.Equal("dd-address", handoff.Take());
        Assert.Null(handoff.Take());
    }

    [Fact]
    public void A_newer_scan_replaces_the_one_waiting()
    {
        var handoff = new DdRecipientHandoff();
        handoff.Set("first");
        handoff.Set("second");

        Assert.Equal("second", handoff.Take());
    }

    [Fact]
    public void An_empty_handoff_gives_nothing()
    {
        Assert.Null(new DdRecipientHandoff().Take());
    }
}
