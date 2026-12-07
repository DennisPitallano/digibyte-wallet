using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using NBitcoin;
using static DigiByte.Crypto.Tests.DigiDollar.BuilderTestKit;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>Spec 015 T025: the redeem builder's layout and every refusal (SC-002, SC-003).</summary>
public class RedeemBuilderTests
{
    private static string Refusal(BuildResult r) => Assert.IsType<BuildResult.Refused>(r).Reason;

    private static void AssertCoreLayout(BuildResult.Built built, VaultFacts vault, int ddCount)
    {
        var tx = built.Unsigned;
        Assert.Equal(0x03000770u, tx.Version);
        Assert.Equal((uint)vault.UnlockHeight, (uint)tx.LockTime);
        Assert.Equal(vault.CollateralOutpoint, tx.Inputs[0].PrevOut);
        for (var i = 0; i < tx.Inputs.Count; i++)
            Assert.Equal(i <= ddCount ? 0xFFFFFFFEu : 0xFFFFFFFFu, (uint)tx.Inputs[i].Sequence);
        Assert.Equal(vault.CollateralSats, tx.Outputs[0].Value.Satoshi);
        Assert.Contains(tx.Outputs, o => o.Value > Money.Zero);
        var feeIn = built.SpentOutputs.Skip(1 + ddCount).Sum(o => o.Value.Satoshi);
        Assert.True(tx.Outputs.Sum(o => o.Value.Satoshi) <= vault.CollateralSats + feeIn);
        Assert.Equal(vault.CollateralSats + feeIn, tx.Outputs.Sum(o => o.Value.Satoshi) + built.FeeSats);
    }

    [Fact]
    public void GoldenRedeems_MatchTheirLayout()
    {
        foreach (var v in GoldenVectors.All.Where(v => v.IsRedeem))
        {
            var net = DigiByteNetworkSet.Instance.GetNetwork(v.Network == "mainnet" ? ChainName.Mainnet : v.Network == "testnet" ? ChainName.Testnet : ChainName.Regtest);
            var real = Transaction.Parse(v.Hex, net);
            Assert.Equal(v.Kind != "redeem-full", real.Outputs.Any(o => DigiDollarScripts.IsDdDataOutput(o.ScriptPubKey)) || v.Kind == "redeem-err");
        }
    }

    [Fact]
    public void FullRedeem_HasNoDdChange()
    {
        var vault = Vault(out _);
        var req = Redeem(vault, out _, out _);
        var built = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(req));
        AssertCoreLayout(built, vault, 1);
        Assert.Equal(2, built.Unsigned.Outputs.Count);
        Assert.DoesNotContain(built.Unsigned.Outputs, o => DigiDollarScripts.IsDdDataOutput(o.ScriptPubKey));
        Assert.Equal(0, built.DdChangeCents);
        // Core computes the fee before adding the fee change output.
        var skeleton = built.Unsigned.Clone();
        skeleton.Outputs.RemoveAt(1);
        Assert.Equal(DigiDollarFeeEstimator.Fee(skeleton), built.FeeSats);
        Assert.Equal(50_000_000 - built.FeeSats, built.DgbChangeSats);
        Assert.Equal(req.CollateralDestination.ScriptPubKey, built.Unsigned.Outputs[0].ScriptPubKey);
        Assert.Equal(req.ChangeAddress!.ScriptPubKey, built.Unsigned.Outputs[1].ScriptPubKey);
    }

    [Fact]
    public void RedeemWithChange_AddsDdOutputThenData()
    {
        var vault = Vault(out var owner);
        var req = Redeem(vault, out _, out _, ddCents: [6_000, 6_000]);
        var built = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(req));
        AssertCoreLayout(built, vault, 2);
        var tx = built.Unsigned;
        Assert.Equal(4, tx.Outputs.Count);
        Assert.Equal(Money.Zero, tx.Outputs[1].Value);
        Assert.Equal(DigiDollarScripts.CreateOutputScript(owner.PubKey.TaprootInternalKey.GetTaprootFullPubKey().OutputKey.ToBytes()),
            tx.Outputs[1].ScriptPubKey);
        Assert.Equal("6a024444010302d007", tx.Outputs[2].ScriptPubKey.ToHex());
        Assert.Equal(2_000, built.DdChangeCents);
    }

    [Fact]
    public void EmergencyRedeem_BurnsTheErrAmount()
    {
        var vault = Vault(out _);
        var req = Redeem(vault, out _, out _, ddCents: [12_500], health: 50);
        Assert.Equal(12_500, req.RequiredBurnCents);
        var built = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(req));
        Assert.Equal(0, built.DdChangeCents);
    }

    [Fact]
    public void FeeChangeBelowDust_GoesToTheFee()
    {
        var vault = Vault(out _);
        var probe = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(Redeem(vault, out _, out _)));
        var skeleton = probe.Unsigned.Clone();
        skeleton.Outputs.RemoveAt(1);
        var fee = DigiDollarFeeEstimator.Fee(skeleton);
        var built = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(Redeem(vault, out _, out _, feeSats: fee + 999)));
        Assert.Single(built.Unsigned.Outputs);
        Assert.Equal(fee + 999, built.FeeSats);
        Assert.Null(built.DgbChangeSats);
    }

    [Fact]
    public void NotUnlocked()
    {
        var vault = Vault(out _);
        Assert.Equal(RefusalReasons.NotUnlocked, Refusal(RedeemBuilder.Build(Redeem(vault, out _, out _, buildHeight: vault.UnlockHeight - 1))));
    }

    [Fact]
    public void BurnMismatch_AndAboveCap()
    {
        var vault = Vault(out _);
        Assert.Equal(RefusalReasons.BurnMismatch, Refusal(RedeemBuilder.Build(Redeem(vault, out _, out _, health: 87, burn: 10_000))));
        Assert.Equal(RefusalReasons.BurnMismatch, Refusal(RedeemBuilder.Build(Redeem(vault, out _, out _, ddCents: [20_000], health: 50, burn: 12_499))));
        Assert.Equal(RefusalReasons.BurnAboveCap, Refusal(RedeemBuilder.Build(Redeem(vault, out _, out _, ddCents: [20_000], health: 50, burn: 12_501))));
    }

    [Fact]
    public void DdInputsShort_AndChangeBelowMinimum()
    {
        var vault = Vault(out _);
        Assert.Equal(RefusalReasons.DdInputsShort, Refusal(RedeemBuilder.Build(Redeem(vault, out _, out _, ddCents: [9_999]))));
        Assert.Equal(RefusalReasons.DdChangeBelowMinimum, Refusal(RedeemBuilder.Build(Redeem(vault, out _, out _, ddCents: [10_099]))));
        Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(Redeem(vault, out _, out _, ddCents: [10_100])));
    }

    [Fact]
    public void AnExtraBurnBelow100Cents_BurnsTheRemainder_AndAnythingElseIsRefused()
    {
        var vault = Vault(out _);
        var req = Redeem(vault, out _, out _, ddCents: [10_099]);

        var built = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(req with { ExtraBurnCents = 99 }));

        Assert.Equal(0, built.DdChangeCents);
        Assert.DoesNotContain(built.Unsigned.Outputs, o => DigiDollarScripts.IsDdDataOutput(o.ScriptPubKey));
        Assert.Equal(RefusalReasons.BurnMismatch, Refusal(RedeemBuilder.Build(req with { ExtraBurnCents = 100 })));
        Assert.Equal(RefusalReasons.BurnMismatch, Refusal(RedeemBuilder.Build(req with { ExtraBurnCents = -1 })));
        Assert.Equal(RefusalReasons.DdChangeBelowMinimum, Refusal(RedeemBuilder.Build(req with { ExtraBurnCents = 98 })));
    }

    [Fact]
    public void InsufficientFeeInputs()
    {
        var vault = Vault(out _);
        Assert.Equal(RefusalReasons.InsufficientFeeInputs, Refusal(RedeemBuilder.Build(Redeem(vault, out _, out _, feeSats: 9_999_999))));
        var req = Redeem(vault, out _, out _);
        Assert.Equal(RefusalReasons.InsufficientFeeInputs, Refusal(RedeemBuilder.Build(req with { FeeCoins = [] })));
    }

    [Fact]
    public void NoChangeAddress_WrongNetwork_Multisig()
    {
        var vault = Vault(out _);
        var req = Redeem(vault, out _, out _);
        Assert.Equal(RefusalReasons.NoChangeAddress, Refusal(RedeemBuilder.Build(req with { ChangeAddress = null })));
        Assert.Equal(RefusalReasons.WrongNetwork, Refusal(RedeemBuilder.Build(req with { ChangeAddress = ChangeAddress(DigiDollarConsensus.Mainnet) })));
        Assert.Equal(RefusalReasons.WrongNetwork, Refusal(RedeemBuilder.Build(req with { CollateralDestination = ChangeAddress(DigiDollarConsensus.Mainnet) })));
        Assert.Equal(RefusalReasons.WrongNetwork, Refusal(RedeemBuilder.Build(req with { Network = DigiDollarConsensus.Testnet })));

        var multisig = PayToMultiSigTemplate.Instance.GenerateScriptPubKey(2, new Key().PubKey, new Key().PubKey).WitHash.ScriptPubKey;
        var badFee = new CoinInput(new OutPoint(SyntheticDd.RandomTxid(), 0), 50_000_000, multisig);
        Assert.Equal(RefusalReasons.MultisigNotSupported, Refusal(RedeemBuilder.Build(req with { FeeCoins = [badFee] })));
    }

    [Fact]
    public void DuplicateInputs_AreRefused()
    {
        var vault = Vault(out _);
        var req = Redeem(vault, out _, out _);
        Assert.Equal(RefusalReasons.DuplicateInput, Refusal(RedeemBuilder.Build(req with { DdInputs = [req.DdInputs[0], req.DdInputs[0]] })));
    }
}
