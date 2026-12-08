using DigiByte.Wallet.Models;
using DigiByte.Web.Services;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T023 (US7): when minting and the Vaults tab show (spec 016 FR-033, FR-034).</summary>
public class MintSwitchTests
{
    private static DigiDollarMintSwitch Switch(MintTestEnv env, bool release) =>
        new(new DigiDollarFeatureFlag(true, true, true, release), env.Service);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task MintIsOn_WhenTheReleaseSettingOrTheLabsFlagSaysSo(bool release, bool labs, bool expected)
    {
        var env = new MintTestEnv();
        await env.Service.SetLabsMintEnabledAsync(labs);
        var s = Switch(env, release);

        await s.RefreshAsync();

        Assert.Equal(expected, s.IsMintOn);
        Assert.Equal(expected, s.ShowVaults); // no vaults yet
    }

    [Fact]
    public async Task WithMintingOff_TheVaultsTabStillShows_ForAWalletWithAMintAttempt()
    {
        var (env, _) = await VaultTrackerTests.MintedAsync();
        var s = Switch(env, release: false);

        await s.RefreshAsync();

        Assert.False(s.IsMintOn);
        Assert.True(s.ShowVaults);
    }

    [Fact]
    public async Task WithMintingOff_TheVaultsTabStillShows_ForAWalletWithAVault()
    {
        var env = new MintTestEnv();
        await env.ChangeStateAsync(st => st with
        {
            VaultCache = new VaultCache(
            [
                new Vault
                {
                    MintTxid = new string('a', 64), CollateralVout = 0, State = VaultState.Open, CollateralSats = 1, PrincipalCents = 10_000,
                    Tier = 0, UnlockHeight = 2000, MintHeight = 900, OwnerKeyHex = new string('c', 64), OwnerIndex = 0, OwnerCoinType = 1,
                },
            ], 1000, MintTestEnv.Start),
        });
        var s = Switch(env, release: false);

        await s.RefreshAsync();

        Assert.True(s.ShowVaults);
    }

    [Fact]
    public async Task TurningTheLabsFlagOn_RaisesChanged()
    {
        var env = new MintTestEnv();
        var s = Switch(env, release: false);
        await s.RefreshAsync();
        var raised = 0;
        s.Changed += () => raised++;

        await s.SetLabsAsync(true);

        Assert.True(s.IsMintOn);
        Assert.True(raised >= 1);
        Assert.True((await env.SavedAsync()).LabsMintEnabled);
    }

    /// <summary>The hub waits for the first read, so Mint and the Vaults tab draw once; the first read raises Changed even when both stay off.</summary>
    [Fact]
    public async Task TheFirstReadMakesTheSwitchKnown()
    {
        var env = new MintTestEnv();
        var s = Switch(env, release: false);
        var raised = 0;
        s.Changed += () => raised++;
        Assert.False(s.Known);

        await s.RefreshAsync();
        Assert.True(s.Known);
        Assert.Equal(1, raised);

        await s.RefreshAsync(); // nothing changed: no event
        Assert.Equal(1, raised);
    }

    /// <summary>"DigiDollar after" on a redeem takes off what other redeems still waiting for a block burn.</summary>
    [Fact]
    public async Task PendingRedeemBurnsAddUp()
    {
        var env = new MintTestEnv();
        Assert.Equal(0, await env.Service.GetPendingRedeemBurnCentsAsync());
        PendingRedeem P(char id, long cents) => new()
        {
            Txid = new string(id, 64), RawTxHex = "00", Vault = new VaultKey(new string(id, 64), 0), BurnCents = cents,
            ReservedDdInputs = [], ReservedFeeInputs = [], BroadcastHeight = 1000,
        };
        await env.ChangeStateAsync(st => st with { PendingRedeems = [P('a', 10_000), P('b', 10_527)] });

        Assert.Equal(20_527, await env.Service.GetPendingRedeemBurnCentsAsync());
    }

    /// <summary>
    /// A vault refresh holds the store's gate over its network reads. Pages opened meanwhile (Mint from the hub) read the saved
    /// state without waiting for it; only a wallet with nothing saved yet goes through the gate.
    /// </summary>
    [Fact]
    public async Task SavedReadsDoNotWaitForTheGate()
    {
        var (env, _) = await VaultTrackerTests.MintedAsync();
        await env.Service.SetLabsMintEnabledAsync(true);
        var s = Switch(env, release: false);

        await env.Store.Gate.WaitAsync(); // a refresh in flight
        try
        {
            var reads = Task.WhenAll(
                s.RefreshAsync(),
                env.Service.GetVaultsAsync(),
                env.Service.GetLatestMintAttemptAsync(),
                env.Service.GetPendingRedeemBurnCentsAsync());
            Assert.Same(reads, await Task.WhenAny(reads, Task.Delay(TimeSpan.FromSeconds(5))));
            Assert.True(s.IsMintOn);
            Assert.True(s.ShowVaults);
        }
        finally { env.Store.Gate.Release(); }
    }
}
