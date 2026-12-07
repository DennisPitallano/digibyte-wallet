using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T037 (US2): the vault owner key and the 20-key gap (spec 016 FR-012, research R2).</summary>
public class OwnerKeyAllocatorTests
{
    private static DigiDollarState State(int nextReceive = 0, int highestUsed = -1) => new()
    {
        Account = new DigiDollarAccount("w1", DdNetwork.Testnet, nextReceive, 0, true, null, MintTestEnv.Start, highestUsed),
    };

    private static DigiDollarAddress Receive(int index, DigiDollarAddressRole role = DigiDollarAddressRole.Receive) => new()
    {
        WalletId = "w1", Address = "TD" + index, Chain = DigiDollarChain.Receive, Index = index, Role = role, CreatedAt = MintTestEnv.Start,
    };

    private static MintAttempt Attempt(int index, MintAttemptState state) => new()
    {
        Txid = index.ToString("x").PadLeft(64, 'b'), RawTxHex = "00", OwnerIndex = index, OwnerCoinType = 1,
        OwnerKeyHex = new string('c', 64), AmountCents = 10_000, Tier = 0, CollateralSats = 1, FeeSats = 1, BuildHeight = 1,
        UnlockHeight = 341, LastMinableHeight = 101, SpentCoins = [], State = state, CreatedAt = MintTestEnv.Start,
    };

    private static Vault MinedVault(int ownerIndex) => new()
    {
        MintTxid = ownerIndex.ToString("x").PadLeft(64, 'd'), CollateralVout = 0, State = VaultState.Open, CollateralSats = 1,
        PrincipalCents = 10_000, Tier = 0, UnlockHeight = 2000, MintHeight = 900, OwnerKeyHex = new string('c', 64),
        OwnerIndex = ownerIndex, OwnerCoinType = 1,
    };

    [Fact]
    public void AFreshWallet_GetsIndex0()
    {
        Assert.Equal(0, OwnerKeyAllocator.NextIndex(State(), 1));
    }

    [Fact]
    public void SkipsIndexesHandedOutAsReceiveAddresses_OwnerKeys_Attempts_AndVaults()
    {
        var state = State(nextReceive: 0, highestUsed: 4) with
        {
            Addresses = [Receive(0), Receive(1), Receive(2, DigiDollarAddressRole.Owner)],
            MintAttempts = [Attempt(3, MintAttemptState.Expired)],
            VaultCache = new VaultCache([MinedVault(4)], 950, null),
        };

        Assert.Equal(5, OwnerKeyAllocator.NextIndex(state, 1));
    }

    [Fact]
    public void ACoreMainnetPathAddress_DoesNotTakeAnIndexOnTheOwnPath()
    {
        var core = Receive(0) with { CoinType = DigiDollarKeyDerivation.CoreMainnetCoinType };

        Assert.Equal(0, OwnerKeyAllocator.NextIndex(State() with { Addresses = [core] }, 20));
    }

    [Fact]
    public void TwentyUnusedIndexesPastTheLastUsed_IsAGap()
    {
        // Index 4 used on chain; 5..24 handed out but unused (receive, DigiPay or owner keys alike): 25 would make 21.
        var state = State(nextReceive: 25, highestUsed: 4);

        Assert.Null(OwnerKeyAllocator.NextIndex(state, 1));
        Assert.Equal(24, OwnerKeyAllocator.NextIndex(State(nextReceive: 24, highestUsed: 4), 1));
    }

    [Fact]
    public void ExpiredAndRejectedOwnerKeys_CountAsUnused()
    {
        var state = State(nextReceive: 0) with
        {
            MintAttempts = Enumerable.Range(0, 20).Select(i => Attempt(i, MintAttemptState.Expired)).ToList(),
        };

        Assert.Null(OwnerKeyAllocator.NextIndex(state, 1));
    }

    [Fact]
    public void AMinedVault_CountsAsUsed_AndMovesTheGap()
    {
        var withPendingOnly = State(nextReceive: 0) with
        {
            MintAttempts = Enumerable.Range(0, 20).Select(i => Attempt(i, i == 19 ? MintAttemptState.Pending : MintAttemptState.Expired)).ToList(),
        };
        Assert.Null(OwnerKeyAllocator.NextIndex(withPendingOnly, 1)); // pending is not used yet

        var mined = withPendingOnly with
        {
            MintAttempts = withPendingOnly.MintAttempts.Select(a => a.OwnerIndex == 19 ? a with { State = MintAttemptState.Mined } : a).ToList(),
        };
        Assert.Equal(20, OwnerKeyAllocator.NextIndex(mined, 1));
        Assert.Equal(0, OwnerKeyAllocator.NextIndex(State() with { VaultCache = new VaultCache([MinedVault(19)], 950, null) }, 1));
        Assert.Equal(19, OwnerKeyAllocator.LastUsedIndex(State() with { VaultCache = new VaultCache([MinedVault(19)], 950, null) }, 1));
    }

    [Fact]
    public void AnotherCoinType_IsNotCounted()
    {
        var state = State() with { MintAttempts = [Attempt(0, MintAttemptState.Mined) with { OwnerCoinType = 0 }] };

        Assert.Equal(-1, OwnerKeyAllocator.LastUsedIndex(state, 1));
    }

    // ---------- through the service ----------

    [Theory]
    [InlineData("mainnet", "m/86'/20'/0'/0/0")]
    [InlineData("testnet", "m/86'/1'/0'/0/0")]
    public async Task TheMint_UsesTheNextExternalDigiDollarKey(string network, string path)
    {
        var env = new MintTestEnv(network: network);
        env.Fees.Add(1, MintTestEnv.Whale);

        var minted = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(await env.QuoteAsync()));

        Assert.Equal(0, minted.Attempt.OwnerIndex);
        Assert.Equal(env.OwnerKeyHex(0), minted.Attempt.OwnerKeyHex);
        Assert.Equal(path, env.Hd.Derive(DigiDollarChain.Receive, 0).Path);
        var saved = await env.SavedAsync();
        Assert.Equal(1, saved.Account.NextReceiveIndex);
        var owner = Assert.Single(saved.Addresses);
        Assert.Equal(DigiDollarAddressRole.Owner, owner.Role);
        Assert.Equal(env.Hd.GetAddress(env.Hd.Derive(DigiDollarChain.Receive, 0)), owner.Address);
    }

    [Fact]
    public async Task TheOwnerAddress_IsHiddenFromTheReceiveList_AndNeverHandedOutToReceive()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        await env.Service.MintAsync(await env.QuoteAsync());

        var next = await env.DdService.NewReceiveAddressAsync();
        var list = await env.DdService.GetReceiveAddressesAsync();

        Assert.Equal(1, next.Index);
        Assert.DoesNotContain(list, a => a.Index == 0);
    }

    [Fact]
    public async Task TheIndexIsSavedBeforeSigning_SoACrashBeforeTheBroadcastNeverReusesIt()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        env.Api.BroadcastDown = true; // stands in for a crash after the save and before the broadcast

        Assert.IsType<MintResult.Unavailable>(await env.Service.MintAsync(await env.QuoteAsync()));
        env.Api.BroadcastDown = false;
        var minted = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(await env.QuoteAsync()));

        Assert.Equal(1, minted.Attempt.OwnerIndex);
    }

    [Fact]
    public async Task ARejectedMintsKey_IsNeverReused()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        env.Api.BroadcastError = "insufficient-collateral";
        Assert.IsType<MintResult.Rejected>(await env.Service.MintAsync(await env.QuoteAsync()));
        env.Api.BroadcastError = null;

        var minted = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(await env.QuoteAsync()));

        Assert.Equal(1, minted.Attempt.OwnerIndex);
    }

    [Fact]
    public async Task AtTheGap_TheMintIsRefused_AndNothingIsSigned()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        await env.ChangeStateAsync(s => s with { Account = s.Account with { NextReceiveIndex = 20 } });

        var result = await env.Service.MintAsync(await env.QuoteAsync());

        Assert.Equal(MintRefusalReason.OwnerKeyGap, Assert.IsType<MintResult.Refused>(result).Refusal.Reason);
        Assert.Empty(env.Api.Broadcasts);
    }
}
