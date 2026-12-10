using System.Reflection;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;
using NBitcoin;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T038 (US2): building, signing and broadcasting a mint (spec 016 FR-007–FR-014).</summary>
public class MintTests
{
    private static Transaction Parse(string hex) => Transaction.Parse(hex, DigiByteNetwork.Testnet);

    [Fact]
    public async Task AUsableQuote_IsBuiltSignedBroadcast_AndRecordedWithEveryField()
    {
        var env = new MintTestEnv();
        var coin = env.Fees.Add(1, 3 * MintTestEnv.Whale); // $250 in tier 0 locks ≈360,715 DGB
        var quote = await env.QuoteAsync(25_000, 0);
        env.Api.Height = 1002; // two blocks later: still usable

        var minted = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(quote));

        var raw = Assert.Single(env.Api.Broadcasts);
        var tx = Parse(raw);
        var a = minted.Attempt;
        Assert.Equal(tx.GetHash().ToString(), a.Txid);
        Assert.Equal(raw, a.RawTxHex);
        Assert.Equal(25_000, a.AmountCents);
        Assert.Equal(0, a.Tier);
        Assert.Equal(quote.CollateralSats, a.CollateralSats);
        Assert.Equal(1002, a.BuildHeight);
        Assert.Equal(1002 + 240 + 100, a.UnlockHeight);
        Assert.Equal(1002 + 100, a.LastMinableHeight);
        Assert.Equal(1, a.OwnerCoinType);
        Assert.Equal(MintAttemptState.Pending, a.State);
        Assert.False(a.Rebroadcasted);
        Assert.Equal(MintTestEnv.Start, a.CreatedAt);
        Assert.Equal([new DdOutpoint(coin.Txid, 0)], a.SpentCoins);

        Assert.Equal(quote.CollateralSats, tx.Outputs[0].Value.Satoshi);
        Assert.Equal(CollateralScript.For(a.UnlockHeight, 25_000, Convert.FromHexString(a.OwnerKeyHex)).ScriptPubKey, tx.Outputs[0].ScriptPubKey);
        Assert.Equal(MintAttempt.CollateralVout, 0);
        Assert.All(tx.Inputs, i => Assert.NotEmpty(i.WitScript.Pushes)); // signed

        var saved = await env.SavedAsync();
        var stored = Assert.Single(saved.MintAttempts);
        Assert.Equal(a with { SpentCoins = [] }, stored with { SpentCoins = [] });
        Assert.Equal(a.SpentCoins, stored.SpentCoins);
        Assert.Contains(new DdOutpoint(coin.Txid, 0), saved.MintReservedOutpoints());
        Assert.Equal(1, env.Fees.ChangeMarkedUsed);
    }

    [Fact]
    public async Task TheFee_IsCorePolicyFee_TheFloor_AndChangeGoesToTheNonTaprootChangeScript()
    {
        var env = new MintTestEnv();
        var coin = env.Fees.Add(1, MintTestEnv.Whale);
        var quote = await env.QuoteAsync();

        var a = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(quote)).Attempt;

        var tx = Parse(env.Api.Broadcasts[0]);
        Assert.Equal(DigiDollarConsensus.MinDdTxFee, a.FeeSats);
        var change = tx.Outputs.Single(o => o.ScriptPubKey == env.Fees.ChangeScript);
        Assert.False(change.ScriptPubKey.IsScriptType(ScriptType.Taproot));
        Assert.Equal(coin.ValueSats - quote.CollateralSats - a.FeeSats, change.Value.Satoshi);
    }

    [Fact]
    public async Task ChangeUnder1000Sats_GoesToTheFee_AndTheActualFeeIsReported()
    {
        var env = new MintTestEnv();
        var quote = await env.QuoteAsync();
        env.Fees.Add(1, quote.CollateralSats + DigiDollarConsensus.MinDdTxFee + 999);

        var a = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(quote)).Attempt;

        var tx = Parse(env.Api.Broadcasts[0]);
        Assert.DoesNotContain(tx.Outputs, o => o.ScriptPubKey == env.Fees.ChangeScript);
        Assert.Equal(DigiDollarConsensus.MinDdTxFee + 999, a.FeeSats);
        Assert.Equal(0, env.Fees.ChangeMarkedUsed); // no change output: the change address stays fresh
    }

    [Fact]
    public async Task ATipMoreThan4BlocksPastTheQuote_IsQuoteExpired_AndNothingIsBuilt()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        var quote = await env.QuoteAsync();
        env.Api.Height = 1005;

        Assert.IsType<MintResult.QuoteExpired>(await env.Service.MintAsync(quote));

        Assert.Empty(env.Api.Broadcasts);
        Assert.Empty((await env.SavedAsync()).Addresses); // no owner key handed out
    }

    [Fact]
    public async Task ABroadcastReject_IsRejected_WithTheNodesReason_NoAttemptNoReservation_ButTheIndexAdvanced()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        env.Api.BroadcastError = "insufficient-collateral";

        var result = await env.Service.MintAsync(await env.QuoteAsync());

        Assert.Equal("insufficient-collateral", Assert.IsType<MintResult.Rejected>(result).NodeReason);
        var saved = await env.SavedAsync();
        Assert.Empty(saved.MintAttempts);
        Assert.Empty(saved.MintReservedOutpoints());
        Assert.Equal(1, saved.Account.NextReceiveIndex);
        Assert.Equal(0, env.Fees.ChangeMarkedUsed);
    }

    [Fact]
    public async Task TooManySmallCoins_IsMergeNeeded_AndSendsNothing()
    {
        var env = new MintTestEnv();
        var quote = await env.QuoteAsync();
        var each = (quote.CollateralSats + DigiDollarConsensus.MinDdTxFee) / 400 - 1; // 400 coins fall just short
        for (var i = 0; i < 230; i++) env.Fees.Add(i, each);
        // FakeDdFeeSource keys repeat past 255; add the rest with distinct txids.
        for (var i = 0; i < 230; i++)
            env.Fees.Utxos.Add(env.Fees.Utxos[i] with { Txid = i.ToString("x").PadLeft(64, '9') });

        var result = await env.Service.MintAsync(quote);

        var merge = Assert.IsType<MintResult.MergeNeeded>(result);
        Assert.Equal(460, merge.CoinCount);
        Assert.Empty(env.Api.Broadcasts);
    }

    [Fact]
    public async Task NotEnoughDgb_IsRefused_WithTheShortfall()
    {
        var env = new MintTestEnv();
        var quote = await env.QuoteAsync();
        env.Fees.Add(1, quote.TotalSats - 5);

        var result = await env.Service.MintAsync(quote);

        var refusal = Assert.IsType<MintResult.Refused>(result).Refusal;
        Assert.Equal(MintRefusalReason.InsufficientDgb, refusal.Reason);
        Assert.Equal(5, refusal.ShortfallSats);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(DdWalletKind.Multisig)]
    [InlineData(DdWalletKind.WatchOnly)]
    public async Task AMultisigWatchOnlyOrLockedWallet_IsRefused(DdWalletKind? kind)
    {
        var quoting = new MintTestEnv();
        quoting.Fees.Add(1, MintTestEnv.Whale);
        var quote = await quoting.QuoteAsync();
        var env = new MintTestEnv(kind is { } k ? FakeSessionProvider.Kind(k) : new FakeSessionProvider());

        var result = await env.Service.MintAsync(quote);

        Assert.Equal(MintRefusalReason.WalletNotSupported, Assert.IsType<MintResult.Refused>(result).Refusal.Reason);
        Assert.Empty(env.Api.Broadcasts);
    }

    [Fact]
    public async Task AnUnreachableNode_IsUnavailable_BeforeAnythingIsSaved()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        var quote = await env.QuoteAsync();
        env.Api.Down = true;

        Assert.IsType<MintResult.Unavailable>(await env.Service.MintAsync(quote));
        Assert.Empty((await env.SavedAsync()).Addresses);
    }

    private static NodeVault OtherDevicesVault(int n) =>
        new($"{n:x4}".PadLeft(64, '6'), 0, 1_000_000_000, 10_000, 0, 2000, 900, "open", 100, null, null, null);

    [Fact]
    public async Task AnOwnerKeyAnotherDeviceMintedWith_IsSkipped_AndRecordedAsAnOwnerKey()
    {
        // Another device on this seed minted with indexes 0 and 1 since this one last looked.
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        env.Api.VaultsByKey[env.OwnerKeyHex(0)] = [OtherDevicesVault(0)];
        env.Api.VaultsByKey[env.OwnerKeyHex(1)] = [OtherDevicesVault(1)];

        var minted = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(await env.QuoteAsync()));

        Assert.Equal(2, minted.Attempt.OwnerIndex);
        Assert.Equal(env.OwnerKeyHex(2), minted.Attempt.OwnerKeyHex);
        Assert.Equal([env.OwnerKeyHex(0), env.OwnerKeyHex(1), env.OwnerKeyHex(2)], env.Api.OwnerKeysAsked);
        var saved = await env.SavedAsync();
        Assert.All(new[] { 0, 1, 2 }, i => Assert.Contains(saved.Addresses,
            a => a.Index == i && a.CoinType is null && a.Role == DigiDollarAddressRole.Owner));
        Assert.Equal(1, saved.Account.HighestUsedReceiveIndex);
        Assert.Equal(3, saved.Account.NextReceiveIndex);
    }

    [Fact]
    public async Task AFreeOwnerKey_CostsOneRead()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);

        var minted = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(await env.QuoteAsync()));

        Assert.Equal(0, minted.Attempt.OwnerIndex);
        Assert.Equal([env.OwnerKeyHex(0)], env.Api.OwnerKeysAsked);
    }

    [Fact]
    public async Task ALongRunOfTakenOwnerKeys_NeverHitsTheGap_BecauseEachCountsAsUsed()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        for (var i = 0; i < OwnerKeyAllocator.Gap; i++) env.Api.VaultsByKey[env.OwnerKeyHex(i)] = [OtherDevicesVault(i)];

        var minted = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(await env.QuoteAsync()));

        Assert.Equal(OwnerKeyAllocator.Gap, minted.Attempt.OwnerIndex);
    }

    [Fact]
    public async Task ANodeThatSaysEveryOwnerKeyIsTaken_IsRefusedAtTheGap_AndSendsNothing()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        for (var i = 0; i <= 2 * OwnerKeyAllocator.Gap + 1; i++) env.Api.VaultsByKey[env.OwnerKeyHex(i)] = [OtherDevicesVault(i)];

        var refused = Assert.IsType<MintResult.Refused>(await env.Service.MintAsync(await env.QuoteAsync()));

        Assert.Equal(MintRefusalReason.OwnerKeyGap, refused.Refusal.Reason);
        Assert.Empty(env.Api.Broadcasts);
    }

    [Fact]
    public async Task AnOwnerKeyCheckTheNodeCannotAnswer_IsUnavailable_AndChoosesNoKey()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        var quote = await env.QuoteAsync();
        env.Api.VaultReadsDown = MintUnavailable.Unreachable; // the estimate still answers; the by-owner read does not

        var down = Assert.IsType<MintResult.Unavailable>(await env.Service.MintAsync(quote));

        Assert.Equal(MintUnavailable.Unreachable, down.Cause);
        Assert.Empty(env.Api.Broadcasts);
        Assert.Empty((await env.SavedAsync()).Addresses);
    }

    [Fact]
    public async Task ACoinHeldByAPendingAttempt_IsNotUsedTwice()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        env.Fees.Add(2, MintTestEnv.Whale);
        var first = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(await env.QuoteAsync())).Attempt;

        var second = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(await env.QuoteAsync())).Attempt;

        Assert.Empty(first.SpentCoins.Intersect(second.SpentCoins));
    }

    [Fact]
    public void NoPublicCall_TakesAFeeARateOrADestination()
    {
        var forbidden = new[] { "fee", "rate", "address", "destination", "script" };
        var parameters = typeof(IDigiDollarMintService).GetMethods()
            .Concat(typeof(DigiDollarMintService).GetMethods(BindingFlags.Public | BindingFlags.Instance))
            .SelectMany(m => m.GetParameters());

        Assert.DoesNotContain(parameters, p => forbidden.Any(f => p.Name!.Contains(f, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task TheSavedState_HoldsNoPrivateKey()
    {
        var env = new MintTestEnv();
        var coin = env.Fees.Add(1, MintTestEnv.Whale);
        await env.Service.MintAsync(await env.QuoteAsync());

        var raw = await env.Storage.GetAsync("dd.state.w1");
        var plain = System.Text.Encoding.UTF8.GetString((await new TestAesCrypto().DecryptAsync(Convert.FromBase64String(raw!), env.Secret))!);

        Assert.DoesNotContain(Convert.ToHexString(coin.PrivateKey.ToBytes()), plain, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(coin.PrivateKey.GetWif(DigiByteNetwork.Testnet).ToString(), plain);
    }
}
