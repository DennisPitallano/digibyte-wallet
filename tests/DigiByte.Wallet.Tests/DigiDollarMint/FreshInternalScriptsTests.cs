using DigiByte.Wallet.Services;
using NBitcoin;
using static DigiByte.Wallet.Tests.ChangeAddressTests;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T010: fresh internal-chain scripts for a mint's change and a redeem's returned collateral (spec 016 FR-008, FR-026).</summary>
public class FreshInternalScriptsTests
{
    [Fact]
    public async Task TwoScripts_AreDistinctP2wpkhOnTheChangeChain_AndAdvanceOnlyTheChangeIndex()
    {
        var env = new Env();
        var service = env.NewService();
        await service.CreateWalletAsync("Test", env.Words, Pin);
        var change = service.ActiveWallet!.NextChangeIndex;
        var receive = service.ActiveWallet!.NextReceivingIndex;

        var scripts = await ((IDdFeeSource)service).GetFreshInternalScriptsAsync(2, default);

        Assert.Equal(2, scripts.Count);
        Assert.NotEqual(scripts[0], scripts[1]);
        Assert.All(scripts, s => Assert.True(PayToWitPubKeyHashTemplate.Instance.CheckScriptPubKey(s)));
        Assert.Equal(env.Hd.DeriveChangeAddress(change, ScriptPubKeyType.Segwit).ScriptPubKey, scripts[0]);
        Assert.Equal(env.Hd.DeriveChangeAddress(change + 1, ScriptPubKeyType.Segwit).ScriptPubKey, scripts[1]);
        Assert.Equal(change + 2, service.ActiveWallet!.NextChangeIndex);
        Assert.Equal(receive, service.ActiveWallet!.NextReceivingIndex);
    }

    [Fact]
    public async Task ASecondCall_ReturnsNewScripts_AndTheIndexSurvivesAReload()
    {
        var env = new Env();
        var service = env.NewService();
        await service.CreateWalletAsync("Test", env.Words, Pin);
        var source = (IDdFeeSource)service;

        var first = await source.GetFreshInternalScriptsAsync(2, default);
        var second = await source.GetFreshInternalScriptsAsync(2, default);

        Assert.Empty(first.Intersect(second));
        var reloaded = await env.ReloadAsync(service.ActiveWallet!.Id);
        Assert.True(reloaded.ActiveWallet!.NextChangeIndex >= service.ActiveWallet!.NextChangeIndex);
    }

    [Fact]
    public async Task ACountBelowOne_IsRefused()
    {
        var env = new Env();
        var service = env.NewService();
        await service.CreateWalletAsync("Test", env.Words, Pin);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => ((IDdFeeSource)service).GetFreshInternalScriptsAsync(0, default));
    }
}
