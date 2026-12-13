using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarGuide;

/// <summary>Spec 040 T005: the guide's address (contracts/guide-routes.md): what it opens at, where Back goes, and the links in.</summary>
public class GuideRoutesTests
{
    [Theory]
    [InlineData("basics", GuideChapter.Basics)]
    [InlineData("mint", GuideChapter.Mint)]
    [InlineData("numbers", GuideChapter.Numbers)]
    [InlineData("vault", GuideChapter.Vault)]
    [InlineData("redeem", GuideChapter.Redeem)]
    [InlineData("questions", GuideChapter.Questions)]
    public void Parse_MapsEveryChapter(string ch, GuideChapter expected)
    {
        Assert.Equal(expected, DigiDollarGuideRoutes.Parse("?ch=" + ch).Chapter);
        Assert.Equal(expected, DigiDollarGuideRoutes.Parse("ch=" + ch).Chapter);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("?")]
    [InlineData("?ch=wallet")]
    [InlineData("?ch=<script>")]
    [InlineData("?step=review")]
    public void Parse_UnknownOrMissing_OpensAtTheTop(string? query)
    {
        var link = DigiDollarGuideRoutes.Parse(query);
        Assert.Null(link.Chapter);
        Assert.Null(link.Step);
        Assert.Null(link.ReturnPath);
        Assert.False(link.Emergency);
    }

    [Theory]
    [InlineData("mint", "review", "review")]
    [InlineData("mint", "sealing", "sealing")]
    [InlineData("mint", "ready", null)]
    [InlineData("redeem", "opening", "opening")]
    [InlineData("redeem", "amount", null)]
    [InlineData("numbers", "tiers", "tiers")]
    [InlineData("numbers", "review", null)]
    [InlineData("basics", "review", null)]
    [InlineData("vault", "formula", null)]
    public void Parse_KeepsAStepOnlyWhenItBelongsToTheChapter(string ch, string step, string? expected) =>
        Assert.Equal(expected, DigiDollarGuideRoutes.Parse($"?ch={ch}&step={step}").Step);

    [Fact]
    public void Parse_AcceptsEmergency()
    {
        Assert.True(DigiDollarGuideRoutes.Parse("?ch=redeem&emergency=1").Emergency);
        Assert.False(DigiDollarGuideRoutes.Parse("?ch=redeem&emergency=yes").Emergency);
    }

    [Theory]
    [InlineData("//evil")]
    [InlineData("https://x")]
    [InlineData("\\\\server")]
    [InlineData("/unlock")]
    [InlineData("/welcome")]
    [InlineData("digidollar")]
    public void Parse_DropsAnUnsafeReturnPath(string from) =>
        Assert.Null(DigiDollarGuideRoutes.Parse("?from=" + Uri.EscapeDataString(from)).ReturnPath);

    [Fact]
    public void Parse_KeepsASafeReturnPath_WithItsQuery()
    {
        var link = DigiDollarGuideRoutes.Parse("?ch=mint&from=" + Uri.EscapeDataString("/digidollar/mint?trial=1&step=amount"));
        Assert.Equal("/digidollar/mint?trial=1&step=amount", link.ReturnPath);
    }

    [Theory]
    [InlineData(MintStep.Amount, false, "/help/digidollar?ch=numbers&step=formula&from=%2Fdigidollar%2Fmint%3Fstep%3Damount")]
    [InlineData(MintStep.Lock, false, "/help/digidollar?ch=numbers&step=tiers&from=%2Fdigidollar%2Fmint%3Fstep%3Dlock")]
    [InlineData(MintStep.Review, false, "/help/digidollar?ch=mint&step=review&from=%2Fdigidollar%2Fmint%3Fstep%3Dreview")]
    [InlineData(MintStep.Amount, true, "/help/digidollar?ch=numbers&step=formula&from=%2Fdigidollar%2Fmint%3Ftrial%3D1%26step%3Damount")]
    [InlineData(MintStep.Review, true, "/help/digidollar?ch=mint&step=review&from=%2Fdigidollar%2Fmint%3Ftrial%3D1%26step%3Dreview")]
    public void ForMintStep_MatchesTheEntryPointsTable(MintStep step, bool trial, string expected) =>
        Assert.Equal(expected, DigiDollarGuideRoutes.ForMintStep(step, trial));

    [Fact]
    public void ForMintStep_RoundTripsThroughParse()
    {
        var link = DigiDollarGuideRoutes.Parse(new Uri("https://w/" + DigiDollarGuideRoutes.ForMintStep(MintStep.Lock, true)).Query);
        Assert.Equal(GuideChapter.Numbers, link.Chapter);
        Assert.Equal("tiers", link.Step);
        Assert.Equal("/digidollar/mint?trial=1&step=lock", link.ReturnPath);
    }

    [Theory]
    [InlineData(false, "/help/digidollar?ch=redeem&step=review&from=%2Fdigidollar%2Fredeem%2Fabc%3A0")]
    [InlineData(true, "/help/digidollar?ch=redeem&step=review&emergency=1&from=%2Fdigidollar%2Fredeem%2Fabc%3A0")]
    public void ForRedeemReview_MatchesTheEntryPointsTable(bool emergency, string expected) =>
        Assert.Equal(expected, DigiDollarGuideRoutes.ForRedeemReview(emergency, "/digidollar/redeem/abc:0"));

    [Fact]
    public void For_LeavesOutAnUnsafeFrom_AndEmptyParts()
    {
        Assert.Equal("/help/digidollar?ch=mint", DigiDollarGuideRoutes.For(GuideChapter.Mint, from: "//evil"));
        Assert.Equal("/help/digidollar?ch=mint&from=%2Fdigidollar%2Fmint%3Fstep%3Damount",
            DigiDollarGuideRoutes.For(GuideChapter.Mint, from: "/digidollar/mint?step=amount"));
        Assert.Equal("/help/digidollar?from=%2Fdigidollar", DigiDollarGuideRoutes.For(null, from: "/digidollar"));
        Assert.Equal("/help/digidollar", DigiDollarGuideRoutes.For(null));
    }

    [Fact]
    public void AnchorIds_AreTheChapterKeys()
    {
        Assert.Equal("dd-guide-numbers", DigiDollarGuideRoutes.AnchorId(GuideChapter.Numbers));
        Assert.Equal("questions", DigiDollarGuideRoutes.Key(GuideChapter.Questions));
    }
    // Spec 041 FR-006: the vault looks section has its own address, and Back returns to the screen that opened it.

    [Fact]
    public void Vault_HasTheLooksStep() => Assert.Equal(["looks"], DigiDollarGuideRoutes.StepsOf(GuideChapter.Vault));

    [Fact]
    public void Parse_VaultLooks()
    {
        var link = DigiDollarGuideRoutes.Parse("?ch=vault&step=looks");
        Assert.Equal(GuideChapter.Vault, link.Chapter);
        Assert.Equal("looks", link.Step);
    }

    [Fact]
    public void Parse_VaultUnknownStep_IsDropped()
    {
        var link = DigiDollarGuideRoutes.Parse("?ch=vault&step=other");
        Assert.Equal(GuideChapter.Vault, link.Chapter);
        Assert.Null(link.Step);
    }

    [Fact]
    public void ForVaultLooks_WithoutReturn() =>
        Assert.Equal("/help/digidollar?ch=vault&step=looks", DigiDollarGuideRoutes.ForVaultLooks(null));

    [Theory]
    [InlineData("/digidollar/mint?step=amount")]
    [InlineData("/digidollar/mint?trial=1&step=amount")]
    [InlineData("/digidollar/vaults/abc/0")]
    public void ForVaultLooks_KeepsASafeReturn(string from)
    {
        var link = DigiDollarGuideRoutes.Parse(DigiDollarGuideRoutes.ForVaultLooks(from)[DigiDollarGuideRoutes.Path.Length..]);
        Assert.Equal(GuideChapter.Vault, link.Chapter);
        Assert.Equal("looks", link.Step);
        Assert.Equal(from, link.ReturnPath);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("//evil.example")]
    public void ForVaultLooks_DropsAnUnsafeReturn(string from) =>
        Assert.DoesNotContain("from=", DigiDollarGuideRoutes.ForVaultLooks(from));
}
