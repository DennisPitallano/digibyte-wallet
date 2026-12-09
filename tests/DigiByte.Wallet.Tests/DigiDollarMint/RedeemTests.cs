using DigiByte.Crypto.DigiDollar;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using NBitcoin;
using static DigiByte.Wallet.Tests.DigiDollarMint.VaultTrackerTests;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T049 (US5): confirming a redeem (spec 016 FR-027, FR-028, US5-2, US5-6, US5-8, SC-008).</summary>
public class RedeemTests
{
    private static Transaction Broadcast(RedeemCase rc) => Transaction.Parse(rc.Env.Api.Broadcasts[^1], rc.Env.Network.Network);

    [Fact]
    public async Task Confirm_BuildsTheNormalLeafRedeem_SignsItAndRecordsThePendingRedeem()
    {
        var rc = await RedeemFixture.UnlockableAsync([12_000]);
        var prepared = await rc.PrepareAsync();

        var sent = Assert.IsType<RedeemResult.Sent>(await rc.Env.Service.RedeemAsync(prepared)).Redeem;

        var tx = Broadcast(rc);
        var a = rc.Attempt;
        Assert.Equal((uint)a.UnlockHeight, (uint)tx.LockTime);
        Assert.Equal(new OutPoint(uint256.Parse(a.Txid), 0), tx.Inputs[0].PrevOut);

        // Input 0: the owner key's signature on the Normal leaf, by script path.
        var collateral = CollateralScript.For(a.UnlockHeight, a.AmountCents, Convert.FromHexString(a.OwnerKeyHex));
        var w = tx.Inputs[0].WitScript;
        Assert.Equal(3, w.PushCount);
        Assert.Equal(collateral.NormalLeaf.Script.ToBytes(), w[1]);
        Assert.Equal(collateral.NormalControlBlock, w[2]);
        var spent = new List<TxOut> { new(Money.Satoshis(a.CollateralSats), collateral.ScriptPubKey) };
        spent.Add(new TxOut(Money.Zero, Script.FromHex(rc.OwnerScriptHex)));
        spent.Add(new TxOut(Money.Satoshis(RedeemFixture.FeeCoinSats), rc.Env.Fees.Utxos[0].PrivateKey.PubKey.WitHash.ScriptPubKey));
        var sighash = tx.GetSignatureHashTaproot(tx.PrecomputeTransactionData(spent.ToArray()),
            new TaprootExecutionData(0, collateral.NormalLeaf.LeafHash) { SigHash = TaprootSigHash.Default });
        Assert.True(TaprootSignature.TryParse(w[0], out var sig));
        Assert.True(new TaprootPubKey(Convert.FromHexString(a.OwnerKeyHex)).VerifySignature(sighash, sig!.SchnorrSignature));
        // The DigiDollar and fee inputs verify by key path.
        var validator = tx.CreateValidator(spent.ToArray());
        Assert.Null(validator.ValidateInput(1).Error);
        Assert.Null(validator.ValidateInput(2).Error);

        // The full collateral to a fresh internal script; the DigiDollar change back to the owner's DigiDollar address.
        Assert.Equal(a.CollateralSats, tx.Outputs[0].Value.Satoshi);
        Assert.Equal(rc.Env.Fees.FreshScripts[0], tx.Outputs[0].ScriptPubKey);
        Assert.Contains(tx.Outputs, o => o.ScriptPubKey.ToHex() == rc.OwnerScriptHex);
        Assert.Equal(prepared.FeeSats, a.CollateralSats + RedeemFixture.FeeCoinSats - tx.Outputs.Sum(o => o.Value.Satoshi));

        // Recorded only now, with its coins held.
        var saved = await rc.Env.SavedAsync();
        var pending = Assert.Single(saved.PendingRedeems);
        Assert.Equal(tx.GetHash().ToString(), pending.Txid);
        Assert.Equal(sent.Txid, pending.Txid);
        Assert.Equal(12_000 - 2_000, pending.BurnCents);
        Assert.Equal([new DdOutpoint(rc.Dd(0, 0).Txid, 1)], pending.ReservedDdInputs);
        Assert.Equal([new DdOutpoint(rc.Env.Fees.Utxos[0].Txid, 0)], pending.ReservedFeeInputs);
        Assert.Contains(new DdOutpoint(rc.Env.Fees.Utxos[0].Txid, 0), saved.MintReservedOutpoints());
        Assert.Equal(VaultState.RedeemPending, Assert.Single((await rc.Env.Service.GetVaultsAsync()).Vaults).State);
    }

    [Fact]
    public async Task Confirm_ReadsTheFiguresOnce_AndSendsWhenTheyStand()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        var prepared = await rc.PrepareAsync();
        var reads = rc.Env.Api.NeedsCalls.Count;
        rc.Env.Api.Height += 5;
        rc.SetNeeds(300);

        Assert.IsType<RedeemResult.Sent>(await rc.Env.Service.RedeemAsync(prepared));
        Assert.Equal(reads + 1, rc.Env.Api.NeedsCalls.Count);
    }

    [Fact]
    public async Task WithinFourBlocks_ABurnThatRose_IsAlsoRequirementChanged_BeforeAnyBroadcast()
    {
        var rc = await RedeemFixture.UnlockableAsync([20_000]);
        var prepared = await rc.PrepareAsync();
        rc.Env.Api.Height += 1;
        rc.SetNeeds(94);
        var broadcasts = rc.Env.Api.Broadcasts.Count;

        var changed = Assert.IsType<RedeemResult.RequirementChanged>(await rc.Env.Service.RedeemAsync(prepared)).Redeem;

        Assert.Equal(EmergencyBurnCalculator.Required(10_000, 94), changed.BurnCents);
        Assert.Equal(broadcasts, rc.Env.Api.Broadcasts.Count);
    }

    [Fact]
    public async Task MoreThanFourBlocksLater_ABurnThatRose_IsRequirementChanged_AndNothingIsSent()
    {
        var rc = await RedeemFixture.UnlockableAsync([20_000]);
        var prepared = await rc.PrepareAsync();
        rc.Env.Api.Height += 5;
        rc.SetNeeds(87);
        var broadcasts = rc.Env.Api.Broadcasts.Count;

        var changed = Assert.IsType<RedeemResult.RequirementChanged>(await rc.Env.Service.RedeemAsync(prepared)).Redeem;

        Assert.Equal(11_765, changed.BurnCents);
        Assert.True(changed.Emergency);
        Assert.Equal(rc.Env.Api.Height, changed.ComputedAtHeight);
        Assert.Equal(broadcasts, rc.Env.Api.Broadcasts.Count);
        Assert.Empty((await rc.Env.SavedAsync()).PendingRedeems);
    }

    [Theory]
    [InlineData("redemption-err-active")]
    [InlineData("bad-collateral-release-partial-burn")]
    public async Task ARejectForTheBurn_HoldsNothing_ReadsTheFiguresAgain_AndReturnsTheNewBurn(string code)
    {
        var rc = await RedeemFixture.UnlockableAsync([20_000]);
        var prepared = await rc.PrepareAsync();
        rc.Env.Api.BroadcastError = code;
        rc.Env.Api.OnBroadcast = () => rc.SetNeeds(87); // health fell between the confirm's read and the block
        var reads = rc.Env.Api.NeedsCalls.Count;

        var changed = Assert.IsType<RedeemResult.RequirementChanged>(await rc.Env.Service.RedeemAsync(prepared)).Redeem;

        Assert.Equal(11_765, changed.BurnCents);
        Assert.Equal(reads + 2, rc.Env.Api.NeedsCalls.Count); // the confirm's read, then the one after the reject
        var saved = await rc.Env.SavedAsync();
        Assert.Empty(saved.PendingRedeems);
        Assert.Empty(saved.MintReservedOutpoints());
        Assert.Empty(rc.Env.Api.Broadcasts.Skip(1)); // the mint's broadcast only: nothing redeemed, nothing resent
    }

    [Fact]
    public async Task AnyOtherReject_IsRejected_AndSavesNothing()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        var prepared = await rc.PrepareAsync();
        rc.Env.Api.BroadcastError = "bad-txns-inputs-missingorspent";

        var r = Assert.IsType<RedeemResult.Rejected>(await rc.Env.Service.RedeemAsync(prepared));

        Assert.Equal("bad-txns-inputs-missingorspent", r.NodeReason);
        Assert.Empty((await rc.Env.SavedAsync()).PendingRedeems);
    }

    [Fact]
    public async Task ABroadcastThatCantReachTheNode_IsUnavailable()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        var prepared = await rc.PrepareAsync();
        rc.Env.Api.BroadcastDown = true;

        var r = Assert.IsType<RedeemResult.Unavailable>(await rc.Env.Service.RedeemAsync(prepared));

        Assert.Equal(MintUnavailable.Unreachable, r.Cause);
    }

    [Fact]
    public async Task ASecondConfirm_OrAPrepareAfterIt_IsRedeemPending()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        var prepared = await rc.PrepareAsync();
        Assert.IsType<RedeemResult.Sent>(await rc.Env.Service.RedeemAsync(prepared));

        var again = Assert.IsType<RedeemResult.Refused>(await rc.Env.Service.RedeemAsync(prepared));
        var prep = Assert.IsType<RedeemPrepResult.Refused>(await rc.Env.Service.PrepareRedeemAsync(rc.Key));

        Assert.Equal(MintRefusalReason.RedeemPending, again.Refusal.Reason);
        Assert.Equal(MintRefusalReason.RedeemPending, prep.Refusal.Reason);
    }

    [Fact]
    public async Task OnceTheNodeShowsTheVaultRedeemed_ThePendingRedeemGoes_AndTheVaultIsRedeemed()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        var sent = Assert.IsType<RedeemResult.Sent>(await rc.Env.Service.RedeemAsync(await rc.PrepareAsync())).Redeem;
        rc.Env.Api.Height += 1;
        rc.Env.Api.VaultsByKey[rc.Attempt.OwnerKeyHex] = [Node(rc.Attempt, "redeemed", 1001, 0, sent.Txid, rc.Env.Api.Height)];

        var list = await rc.Env.Service.RefreshVaultsAsync();

        var v = Assert.Single(list.Vaults);
        Assert.Equal(VaultState.Redeemed, v.State);
        Assert.Equal(sent.Txid, v.RedeemTxid);
        var saved = await rc.Env.SavedAsync();
        Assert.Empty(saved.PendingRedeems);
        Assert.Empty(saved.MintReservedOutpoints());
    }

    [Fact]
    public void TheNodeApiSurface_HasNoCoreWalletOrOperatorRoute()
    {
        // The service reaches the network only through IDigiDollarNodeApi: these reads and one broadcast. No Core wallet RPC
        // or operator route exists for it to call (FR-030).
        var allowed = new HashSet<string>
        {
            "GetHealthAsync", "GetUtxosAsync", "GetHistoryAsync", "GetTxStatusAsync", "BroadcastAsync",
            "GetCollateralEstimateAsync", "GetVaultsByOwnerAsync", "GetRedeemNeedsAsync",
            "GetOracleStatusAsync", // public chain stats (getdigidollarstats): the price feed shown on the mint screen
        };
        Assert.All(typeof(IDigiDollarNodeApi).GetMethods(), m => Assert.Contains(m.Name, allowed));
    }
}
