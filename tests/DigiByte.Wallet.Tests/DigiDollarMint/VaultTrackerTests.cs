using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T042 (US3): the vault list (spec 016 FR-015–FR-018, data-model.md "Vault", research R7).</summary>
public class VaultTrackerTests
{
    internal static NodeVault Node(MintAttempt a, string state, int? mintHeight, int blocksToUnlock = 100,
        string? redeemTxid = null, int? redeemHeight = null, string? pendingRedeem = null) =>
        new(a.Txid, 0, a.CollateralSats, a.AmountCents, a.Tier, a.UnlockHeight, mintHeight, state, blocksToUnlock,
            redeemTxid, redeemHeight, pendingRedeem);

    internal static async Task<(MintTestEnv Env, MintAttempt Attempt)> MintedAsync(int tier = 0)
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        env.Fees.Add(2, MintTestEnv.Whale);
        var a = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(await env.QuoteAsync(10_000, tier))).Attempt;
        env.Api.Statuses[a.Txid] = new DdTxStatusResult(DdTxState.Mempool, 0);
        return (env, a);
    }

    [Fact]
    public async Task Refresh_AsksForEveryHandedOutOwnerKey_InBatchesOfAtMost200()
    {
        var env = new MintTestEnv();
        await env.ChangeStateAsync(s => s with
        {
            Addresses = Enumerable.Range(0, 250).Select(i => new DigiDollarAddress
            {
                WalletId = "w1", Address = "TD" + i, Chain = Crypto.KeyGeneration.DigiDollarChain.Receive, Index = i,
                Role = i % 2 == 0 ? DigiDollarAddressRole.Owner : DigiDollarAddressRole.Receive, CreatedAt = MintTestEnv.Start,
            }).ToList(),
        });

        await env.Service.RefreshVaultsAsync();

        var asked = env.Api.OwnerKeysAsked.ToList();
        Assert.Equal(125, asked.Count);
        Assert.Contains(env.OwnerKeyHex(0), asked);
        Assert.Contains(env.OwnerKeyHex(248), asked);
        Assert.DoesNotContain(env.OwnerKeyHex(1), asked); // a receive address is not asked about
        // The fake sees the client's interface; the client splits past 200 (NodeApiReadsTests). One call here.
        Assert.Single(env.Api.VaultCalls);
    }

    [Theory]
    [InlineData("pending", null, VaultState.Pending)]
    [InlineData("open", 1001, VaultState.Open)]
    [InlineData("unlockable", 1001, VaultState.Unlockable)]
    [InlineData("redeemed", 1001, VaultState.Redeemed)]
    [InlineData("expired", null, VaultState.Expired)]
    public async Task EachNodeState_MapsToItsVaultState(string nodeState, int? mintHeight, VaultState expected)
    {
        var (env, a) = await MintedAsync();
        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, nodeState, mintHeight, redeemTxid: nodeState == "redeemed" ? new string('9', 64) : null)];

        var list = await env.Service.RefreshVaultsAsync();

        Assert.Equal(expected, Assert.Single(list.Vaults).State);
    }

    [Fact]
    public async Task UnlockableWithAPendingRedeem_IsRedeemPending_FromTheNodeOrLocally()
    {
        var (env, a) = await MintedAsync();
        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "unlockable", 1001, 0, pendingRedeem: new string('7', 64))];
        Assert.Equal(VaultState.RedeemPending, Assert.Single((await env.Service.RefreshVaultsAsync()).Vaults).State);

        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "unlockable", 1001, 0)];
        await env.ChangeStateAsync(s => s with
        {
            PendingRedeems =
            [
                new PendingRedeem
                {
                    Txid = new string('7', 64), RawTxHex = "00", Vault = new VaultKey(a.Txid, 0), BurnCents = 10_000,
                    ReservedDdInputs = [], ReservedFeeInputs = [], BroadcastHeight = 1000,
                },
            ],
        });
        env.Api.Statuses[new string('7', 64)] = new DdTxStatusResult(DdTxState.Mempool, 0);
        Assert.Equal(VaultState.RedeemPending, Assert.Single((await env.Service.RefreshVaultsAsync()).Vaults).State);
    }

    [Fact]
    public async Task AnUnlockableVault_ShowsZeroBlocksLeft_AndFullProgress()
    {
        var (env, a) = await MintedAsync();
        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "unlockable", 1001, blocksToUnlock: -3)];

        var v = Assert.Single((await env.Service.RefreshVaultsAsync()).Vaults);

        Assert.Equal(0, v.BlocksToUnlock);
        Assert.Equal(100, v.ProgressPercent);
    }

    [Fact]
    public async Task AnOpenVault_HasEveryField_AndItsProgress()
    {
        var (env, a) = await MintedAsync();
        env.Api.Height = 1001 + 85; // a quarter of the way from mint (1001) to unlock (1340)
        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "open", 1001, blocksToUnlock: 254)];

        var list = await env.Service.RefreshVaultsAsync();

        var v = Assert.Single(list.Vaults);
        Assert.Equal(a.Txid, v.MintTxid);
        Assert.Equal(0, v.CollateralVout);
        Assert.Equal(a.CollateralSats, v.CollateralSats);
        Assert.Equal(10_000, v.PrincipalCents);
        Assert.Equal(a.UnlockHeight, v.UnlockHeight);
        Assert.Equal(254, v.BlocksToUnlock);
        Assert.Equal(1001, v.MintHeight);
        Assert.Equal(a.OwnerKeyHex, v.OwnerKeyHex);
        Assert.Equal(0, v.OwnerIndex);
        Assert.Equal(25, v.ProgressPercent);
        Assert.False(list.Stale);
        Assert.Equal(1086, list.Height);
        Assert.Equal(MintTestEnv.Start, list.LastConfirmedAt);
    }

    [Theory]
    [InlineData(null, 1340, 1100, 0)]
    [InlineData(1000, 1340, 900, 0)]
    [InlineData(1000, 1340, 1170, 50)]
    [InlineData(1000, 1340, 2000, 100)]
    [InlineData(1000, 1000, 1000, 100)]
    public void Progress_ClampsTo0Through100(int? mint, int unlock, int tip, int expected)
    {
        Assert.Equal(expected, VaultTracker.Progress(mint, unlock, tip));
    }

    [Fact]
    public async Task AnAttemptTheNodeDoesNotListYet_IsPending()
    {
        var (env, a) = await MintedAsync();

        var v = Assert.Single((await env.Service.RefreshVaultsAsync()).Vaults);

        Assert.Equal(VaultState.Pending, v.State);
        Assert.Equal(a.Txid, v.MintTxid);
    }

    [Fact]
    public async Task AReminderTurnedOff_CanBeTurnedBackOn_FromTheVaultPage()
    {
        var (env, a) = await MintedAsync();
        var key = new VaultKey(a.Txid, MintAttempt.CollateralVout);

        Assert.True(await env.Service.IsReminderOnAsync(key)); // on by default, also with nothing saved
        await env.Service.SetReminderAsync(key, false);
        Assert.False(await env.Service.IsReminderOnAsync(key));
        await env.Service.SetReminderAsync(key, true);
        Assert.True(await env.Service.IsReminderOnAsync(key));
        Assert.True(await env.Service.IsReminderOnAsync(new VaultKey("ab", 0))); // a vault never set: on
    }

    [Fact]
    public async Task AnAttemptGonePastItsWindow_IsExpired_AfterASuccessfulRead()
    {
        var (env, a) = await MintedAsync();
        env.Api.Statuses.Remove(a.Txid);
        env.Api.Height = a.LastMinableHeight + 1;

        var v = Assert.Single((await env.Service.RefreshVaultsAsync()).Vaults);

        Assert.Equal(VaultState.Expired, v.State);
        Assert.Equal(MintExpiredReason.WindowPassed, v.ExpiredReason);
        Assert.Equal(a.CreatedAt, v.AttemptedAt); // "Didn't go through" says when it was tried
    }

    [Theory]
    [MemberData(nameof(QuoteTests.Causes), MemberType = typeof(QuoteTests))]
    public async Task AFailedRead_KeepsTheLastList_MarksItStale_AndKeepsWhenItWasLastConfirmed(MintUnavailable cause)
    {
        var (env, a) = await MintedAsync();
        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "open", 1001)];
        await env.Service.RefreshVaultsAsync();
        env.Clock = MintTestEnv.Start.AddMinutes(10);
        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "unlockable", 1001)];
        env.Api.ReadsDown = cause;

        var list = await env.Service.RefreshVaultsAsync();

        Assert.True(list.Stale);
        Assert.Equal(cause, list.StaleCause);
        Assert.Equal(MintTestEnv.Start, list.LastConfirmedAt);
        Assert.Equal(VaultState.Open, Assert.Single(list.Vaults).State); // the last good list, not a partial new one
        var cached = await env.Service.GetVaultsAsync();
        Assert.True(cached.Stale);
    }

    [Fact]
    public async Task ARedeemedVault_ShowsItsRedeemTxidAndHeight()
    {
        var (env, a) = await MintedAsync();
        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "redeemed", 1001, 0, new string('9', 64), 1400)];

        var v = Assert.Single((await env.Service.RefreshVaultsAsync()).Vaults);

        Assert.Equal(VaultState.Redeemed, v.State);
        Assert.Equal(new string('9', 64), v.RedeemTxid);
        Assert.Equal(1400, v.RedeemHeight);
    }

    [Fact]
    public async Task GetVaults_MakesNoNetworkCall_AndShowsANewMintStraightAway()
    {
        var (env, a) = await MintedAsync();
        var before = env.Api.MintReadCalls;

        var list = await env.Service.GetVaultsAsync();

        Assert.Equal(before, env.Api.MintReadCalls);
        Assert.Equal(a.Txid, Assert.Single(list.Vaults).MintTxid);
        Assert.Equal(VaultState.Pending, list.Vaults[0].State);
    }

    [Fact]
    public async Task ALockedOrUnsupportedWallet_HasAnEmptyList_AndNoCall()
    {
        var env = new MintTestEnv(new FakeSessionProvider());

        Assert.Empty((await env.Service.RefreshVaultsAsync()).Vaults);
        Assert.Equal(0, env.Api.MintReadCalls);
    }
}
