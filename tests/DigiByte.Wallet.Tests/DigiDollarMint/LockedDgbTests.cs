using DigiByte.Crypto.DigiDollar;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;
using NBitcoin;
using static DigiByte.Wallet.Tests.ChangeAddressTests;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T044 (US3): DGB locked in vaults is never spendable DGB, and the totals count Open and Unlockable only (FR-019).</summary>
public class LockedDgbTests
{
    [Fact]
    public async Task ACollateralOutput_NeverCountsInTheWalletsBalanceOrCoins()
    {
        // The collateral is a P2TR script output the wallet's P2WPKH addresses never own. Even if the chain reports it,
        // the wallet only asks about its own addresses.
        var env = new Env();
        var service = await env.CreateFundedAsync();
        var owner = new Key().PubKey.TaprootInternalKey.ToBytes();
        var collateral = CollateralScript.For(5000, 10_000, owner).ScriptPubKey.GetDestinationAddress(ChangeAddressTests.Network)!.ToString();
        env.Chain.Credit(collateral, 5_000 * OneDgb);

        var balance = await service.GetBalanceAsync();
        var coins = await ((IDdFeeSource)service).GetFeeUtxosAsync(default);

        Assert.Equal(1000 * OneDgb, balance.ConfirmedSatoshis + balance.UnconfirmedSatoshis);
        Assert.Equal(1000 * OneDgb, coins.Sum(c => c.ValueSats));
    }

    [Fact]
    public async Task AMintsCollateral_IsNotOfferedToTheNextQuote()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        var first = await env.QuoteAsync();
        await env.Service.MintAsync(first);

        var next = await env.QuoteAsync();

        Assert.False(next.FundsCover); // the only coin is held by the pending mint
    }

    [Fact]
    public async Task Totals_SumOpenAndUnlockableVaultsOnly()
    {
        var env = new MintTestEnv();
        Vault V(int n, VaultState state, long sats, long cents) => new()
        {
            MintTxid = n.ToString("x").PadLeft(64, 'a'), CollateralVout = 0, State = state, CollateralSats = sats, PrincipalCents = cents,
            Tier = 0, UnlockHeight = 2000, MintHeight = 900, OwnerKeyHex = new string('c', 64), OwnerIndex = n, OwnerCoinType = 1,
        };
        await env.ChangeStateAsync(s => s with
        {
            VaultCache = new VaultCache(
            [
                V(1, VaultState.Open, 100, 10), V(2, VaultState.Unlockable, 200, 20), V(3, VaultState.Pending, 400, 40),
                V(4, VaultState.RedeemPending, 800, 80), V(5, VaultState.Redeemed, 1600, 160), V(6, VaultState.Expired, 3200, 320),
            ], 1000, MintTestEnv.Start),
        });

        await env.Service.GetVaultsAsync();

        Assert.Equal(new MintTotals(300, 30), env.Service.GetTotals());
    }
}
