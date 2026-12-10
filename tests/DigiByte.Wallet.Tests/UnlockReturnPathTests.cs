using DigiByte.Web.Services;

namespace DigiByte.Wallet.Tests;

/// <summary>
/// A locked wallet sends a deep link or a reload to /unlock with the page that was asked for in ?returnUrl=, and the
/// unlock goes back there. Only a local, base-relative path may be returned to, so the parameter can't redirect
/// off the site, and never to the unlock or onboarding pages.
/// </summary>
public class UnlockReturnPathTests
{
    [Theory]
    [InlineData("/digidollar/activity")]
    [InlineData("/digidollar/vaults/0f1e2d3c4b5a69788796a5b4c3d2e1f00f1e2d3c4b5a69788796a5b4c3d2e1f0/0")]
    [InlineData("/identity?uri=digiid%3A%2F%2Fexample.com%2Fcallback%3Fx%3D1")]
    [InlineData("/send#amount")]
    [InlineData("/settings/wallets")]
    [InlineData("/recovery")]
    [InlineData("/unlocked-things")]
    public void SafeReturnPath_AcceptsLocalPages(string target)
    {
        Assert.Equal(target, UnlockGate.SafeReturnPath(target));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("https://evil.example/")]
    [InlineData("http://evil.example/send")]
    [InlineData("//evil.example/send")]
    [InlineData(@"/\evil.example")]
    [InlineData(@"\\evil.example")]
    [InlineData(@"/send\..\x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript:alert(1)")]
    [InlineData("digidollar/activity")]
    [InlineData(" /send")]
    [InlineData("/send\r\nSet-Cookie: x")]
    [InlineData("/\t/evil.example")]
    [InlineData("/unlock")]
    [InlineData("/unlock?returnUrl=%2Fsend")]
    [InlineData("/UNLOCK/")]
    [InlineData("/welcome")]
    [InlineData("/create-wallet")]
    [InlineData("/recover-wallet?step=2")]
    [InlineData("/import-xpub")]
    public void SafeReturnPath_RejectsEverythingElse(string? target)
    {
        Assert.Null(UnlockGate.SafeReturnPath(target));
    }

    [Fact]
    public void SafeReturnPath_RejectsVeryLongTargets()
    {
        Assert.Null(UnlockGate.SafeReturnPath("/" + new string('a', 2048)));
    }

    [Theory]
    [InlineData("digidollar/activity", "/unlock?returnUrl=%2Fdigidollar%2Factivity")]
    [InlineData("/digidollar/activity", "/unlock?returnUrl=%2Fdigidollar%2Factivity")]
    [InlineData("digidollar/vaults/abc/0", "/unlock?returnUrl=%2Fdigidollar%2Fvaults%2Fabc%2F0")]
    [InlineData("identity?uri=a%26b", "/unlock?returnUrl=%2Fidentity%3Furi%3Da%2526b")]
    [InlineData("", "/unlock")]
    [InlineData(null, "/unlock")]
    [InlineData("unlock?returnUrl=%2Fsend", "/unlock")]
    [InlineData("welcome", "/unlock")]
    [InlineData("/evil.example", "/unlock?returnUrl=%2Fevil.example")]
    public void UnlockUrlFor_CarriesTheCurrentPage(string? relativePath, string expected)
    {
        Assert.Equal(expected, UnlockGate.UnlockUrlFor(relativePath));
    }

    [Fact]
    public void UnlockUrlFor_RoundTripsThroughTheQueryString()
    {
        const string here = "identity?uri=digiid%3A%2F%2Fsite%2Fcb%3Fx%3D1%26nonce%3Dab";
        var url = UnlockGate.UnlockUrlFor(here);
        var query = System.Web.HttpUtility.ParseQueryString(new Uri("https://wallet.local" + url).Query);
        Assert.Equal("/" + here, UnlockGate.SafeReturnPath(query["returnUrl"]));
    }
}
