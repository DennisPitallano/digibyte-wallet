using DigiByte.Wallet.Services;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarGuide;

/// <summary>Spec 040 T008: which real actions the guide offers (data-model "GuideAvailability"; FR-003a, FR-012, FR-012a).</summary>
public class GuideAvailabilityTests
{
    private static GuideAvailability Eval(bool view = true, bool mint = true, string? network = "mainnet", bool unlocked = false,
        DdWalletKind kind = DdWalletKind.None) =>
        DigiDollarGuideAvailability.Evaluate(new DigiDollarFeatureFlag(view, SendEnabled: true, MintEnabled: mint), network, unlocked, kind);

    [Fact]
    public void Off_WhenTheViewSwitchIsOff() =>
        Assert.Equal(GuideAvailability.Off, Eval(view: false, unlocked: true, kind: DdWalletKind.Seed));

    [Theory]
    [InlineData("regtest")]
    [InlineData(null)]
    [InlineData("signet")]
    public void Off_OnAnUnsupportedNetwork(string? network) =>
        Assert.Equal(GuideAvailability.Off, Eval(network: network));

    [Theory]
    [InlineData("mainnet")]
    [InlineData("testnet")]
    public void Available_OnMainnetAndTestnet(string network) =>
        Assert.Equal(GuideAvailability.Available, Eval(network: network));

    [Fact]
    public void MintPaused_WhenTheReleaseSwitchIsOff()
    {
        Assert.Equal(GuideAvailability.MintPaused, Eval(mint: false));
        Assert.Equal(GuideAvailability.MintPaused, Eval(mint: false, unlocked: true, kind: DdWalletKind.Seed));
    }

    [Theory]
    [InlineData(DdWalletKind.PrivateKey)]
    [InlineData(DdWalletKind.WatchOnly)]
    [InlineData(DdWalletKind.Multisig)]
    public void NeedsSeedWallet_ForAnUnlockedWalletWithoutARecoveryPhrase(DdWalletKind kind) =>
        Assert.Equal(GuideAvailability.NeedsSeedWallet, Eval(unlocked: true, kind: kind));

    [Fact]
    public void Available_WithNoWallet_ALockedWallet_OrAnUnlockedSeedWallet()
    {
        Assert.Equal(GuideAvailability.Available, Eval(unlocked: false, kind: DdWalletKind.None));
        Assert.Equal(GuideAvailability.Available, Eval(unlocked: false, kind: DdWalletKind.PrivateKey)); // locked: kind not known yet
        Assert.Equal(GuideAvailability.Available, Eval(unlocked: true, kind: DdWalletKind.Seed));
    }
}
