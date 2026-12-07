using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using static DigiByte.Wallet.Tests.DigiDollarMint.VaultTrackerTests;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T052 (US4): what happens to a mint that isn't mined (spec 016 FR-020–FR-022, research R6).</summary>
public class MintAttemptWatcherTests
{
    private static async Task<MintAttempt> AttemptAsync(MintTestEnv env) => Assert.Single((await env.SavedAsync()).MintAttempts);

    [Fact]
    public async Task PastTheWindow_AndNotListed_IsExpiredWindowPassed_AndItsCoinsAreReleased()
    {
        var (env, a) = await MintedAsync();
        env.Api.Statuses.Remove(a.Txid);
        env.Api.Height = a.LastMinableHeight + 1;

        await env.Service.RefreshVaultsAsync();

        var after = await AttemptAsync(env);
        Assert.Equal(MintAttemptState.Expired, after.State);
        Assert.Equal(MintExpiredReason.WindowPassed, after.ExpiredReason);
        Assert.Empty((await env.SavedAsync()).MintReservedOutpoints());
    }

    [Fact]
    public async Task InsideTheWindow_AndGoneFromTheMempool_IsRebroadcastOnce_AndStaysReserved()
    {
        var (env, a) = await MintedAsync();
        env.Api.Statuses.Remove(a.Txid);
        var broadcasts = env.Api.Broadcasts.Count;

        await env.Service.RefreshVaultsAsync();
        await env.Service.RefreshVaultsAsync();

        Assert.Equal(broadcasts + 1, env.Api.Broadcasts.Count);
        Assert.Equal(a.RawTxHex, env.Api.Broadcasts[^1]);
        var after = await AttemptAsync(env);
        Assert.True(after.Rebroadcasted);
        Assert.Equal(MintAttemptState.Pending, after.State);
        Assert.Equal(a.SpentCoins, (await env.SavedAsync()).MintReservedOutpoints());
    }

    [Fact]
    public async Task StillInTheMempool_IsLeftAlone()
    {
        var (env, a) = await MintedAsync();
        var broadcasts = env.Api.Broadcasts.Count;

        await env.Service.RefreshVaultsAsync();

        Assert.Equal(broadcasts, env.Api.Broadcasts.Count);
        Assert.Equal(MintAttemptState.Pending, (await AttemptAsync(env)).State);
    }

    [Theory]
    [MemberData(nameof(QuoteTests.Causes), MemberType = typeof(QuoteTests))]
    public async Task PastTheWindow_ButTheReadFails_TheCoinsStayReserved(MintUnavailable cause)
    {
        var (env, a) = await MintedAsync();
        env.Api.Statuses.Remove(a.Txid);
        env.Api.Height = a.LastMinableHeight + 50;
        env.Api.ReadsDown = cause;

        await env.Service.RefreshVaultsAsync();

        Assert.Equal(MintAttemptState.Pending, (await AttemptAsync(env)).State);
        Assert.Equal(a.SpentCoins, (await env.SavedAsync()).MintReservedOutpoints());
    }

    [Fact]
    public async Task PastTheWindow_ButTheStatusReadFails_TheCoinsStayReserved()
    {
        var (env, a) = await MintedAsync();
        env.Api.Height = a.LastMinableHeight + 50;
        env.Api.StatusDown = true;

        await env.Service.RefreshVaultsAsync();

        Assert.Equal(MintAttemptState.Pending, (await AttemptAsync(env)).State);
    }

    [Fact]
    public async Task ACoinSpentByAnotherTransaction_IsExpiredDoubleSpent_WithNoRebroadcast()
    {
        var (env, a) = await MintedAsync();
        env.Api.Statuses.Remove(a.Txid);
        env.Fees.Utxos.RemoveAll(u => a.SpentCoins.Contains(new DdOutpoint(u.Txid, (int)u.Vout)));
        var broadcasts = env.Api.Broadcasts.Count;

        await env.Service.RefreshVaultsAsync();

        var after = await AttemptAsync(env);
        Assert.Equal(MintAttemptState.Expired, after.State);
        Assert.Equal(MintExpiredReason.DoubleSpent, after.ExpiredReason);
        Assert.Equal(broadcasts, env.Api.Broadcasts.Count);
    }

    [Fact]
    public async Task MinedAtItsLastMinableHeight_IsMined_NeverExpired()
    {
        var (env, a) = await MintedAsync();
        env.Api.Height = a.LastMinableHeight + 30;
        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "open", a.LastMinableHeight)];

        var list = await env.Service.RefreshVaultsAsync();

        Assert.Equal(MintAttemptState.Mined, (await AttemptAsync(env)).State);
        Assert.Equal(VaultState.Open, Assert.Single(list.Vaults).State);
        Assert.Empty((await env.SavedAsync()).MintReservedOutpoints());
    }

    [Fact]
    public async Task AReorg_PutsAMinedMintBackToPending_AndWatchesItAgain()
    {
        var (env, a) = await MintedAsync();
        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "open", 1001)];
        await env.Service.RefreshVaultsAsync();
        Assert.Equal(MintAttemptState.Mined, (await AttemptAsync(env)).State);

        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "pending", null)];
        var list = await env.Service.RefreshVaultsAsync();

        Assert.Equal(MintAttemptState.Pending, (await AttemptAsync(env)).State);
        Assert.Equal(VaultState.Pending, Assert.Single(list.Vaults).State);
        Assert.Equal(a.SpentCoins, (await env.SavedAsync()).MintReservedOutpoints());
    }

    [Fact]
    public async Task AnExpiredAttempt_StaysInTheListWithItsReason_AndTheNextMintUsesANewOwnerKey()
    {
        var (env, a) = await MintedAsync();
        env.Api.Statuses.Remove(a.Txid);
        env.Api.Height = a.LastMinableHeight + 1;
        await env.Service.RefreshVaultsAsync();

        var list = await env.Service.GetVaultsAsync();
        var next = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(await env.QuoteAsync())).Attempt;

        var expired = Assert.Single(list.Vaults);
        Assert.Equal(VaultState.Expired, expired.State);
        Assert.Equal(MintExpiredReason.WindowPassed, expired.ExpiredReason);
        Assert.NotEqual(a.OwnerIndex, next.OwnerIndex);
        Assert.NotEqual(a.OwnerKeyHex, next.OwnerKeyHex);
    }
}
