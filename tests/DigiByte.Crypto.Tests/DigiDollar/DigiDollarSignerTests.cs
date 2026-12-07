using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using NBitcoin;
using static DigiByte.Crypto.Tests.DigiDollar.BuilderTestKit;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>Spec 015 T026: mint and redeem signing, including the Normal-leaf script path (research R7).</summary>
public class DigiDollarSignerTests
{
    private static void AssertInputVerifies(Transaction tx, IReadOnlyList<TxOut> spent, int i)
    {
        var validator = tx.CreateValidator(spent.ToArray());
        var result = validator.ValidateInput(i);
        Assert.True(result.Error is null, $"input {i}: {result.Error}");
    }

    private static (Transaction Signed, BuildResult.Built Built, VaultFacts Vault, Key Owner) SignedRedeem(long[]? ddCents = null)
    {
        var vault = Vault(out var owner);
        var req = Redeem(vault, out var ddKeys, out var feeKeys, ddCents: ddCents);
        var built = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(req));
        var collateral = CollateralScript.For(vault.UnlockHeight, vault.PrincipalCents, Convert.FromHexString(vault.OwnerKeyHex));
        var signed = DigiDollarSigner.SignRedeem(built.Unsigned, built.SpentOutputs, collateral, owner, ddKeys, feeKeys);
        return (signed, built, vault, owner);
    }

    private static uint256 ScriptPathSighash(Transaction tx, IReadOnlyList<TxOut> spent, CollateralScript c) =>
        tx.GetSignatureHashTaproot(tx.PrecomputeTransactionData(spent.ToArray()),
            new TaprootExecutionData(0, c.NormalLeaf.LeafHash) { SigHash = TaprootSigHash.Default });

    [Fact]
    public void SignMint_P2wpkhAndP2tr_Verify()
    {
        var owner = new Key();
        var (c1, k1) = P2wpkhCoin(1_000_000_000);
        var (c2, k2) = P2trCoin(1_000_000_000);
        var req = new MintRequest(10_000, 0, 1_000, owner.PubKey.TaprootInternalKey.ToBytes(), Quote(10_000, 0, 1_000),
            600_000_000, [c1, c2], ChangeAddress(), Reg);
        var built = Assert.IsType<BuildResult.Built>(MintBuilder.Build(req));

        var signed = DigiDollarSigner.SignMint(built.Unsigned, built.SpentOutputs, [k1, k2]);

        AssertInputVerifies(signed, built.SpentOutputs, 0);
        AssertInputVerifies(signed, built.SpentOutputs, 1);
        Assert.Equal(2, signed.Inputs[0].WitScript.PushCount);
        Assert.Equal(1, signed.Inputs[1].WitScript.PushCount);
        Assert.True(built.Unsigned.Inputs.All(i => i.WitScript == WitScript.Empty), "the unsigned copy was changed");
    }

    [Fact]
    public void SignMint_WrongKey_Throws()
    {
        var req = Mint(out _, out _);
        var built = Assert.IsType<BuildResult.Built>(MintBuilder.Build(req));
        Assert.Throws<ArgumentException>(() => DigiDollarSigner.SignMint(built.Unsigned, built.SpentOutputs, [new Key()]));
    }

    [Fact]
    public void SignRedeem_Input0_IsTheNormalLeafScriptPath_SignedByTheUntweakedOwner()
    {
        var (signed, built, vault, owner) = SignedRedeem();
        var c = CollateralScript.For(vault.UnlockHeight, vault.PrincipalCents, Convert.FromHexString(vault.OwnerKeyHex));
        var w = signed.Inputs[0].WitScript;

        Assert.Equal(3, w.PushCount);
        Assert.Equal(64, w[0].Length); // SIGHASH_DEFAULT: no sighash byte
        Assert.Equal(c.NormalLeaf.Script.ToBytes(), w[1]);
        Assert.Equal(c.NormalControlBlock, w[2]);
        Assert.NotEqual(c.ErrLeaf.Script.ToBytes(), w[1]);

        var sighash = ScriptPathSighash(signed, built.SpentOutputs, c);
        var ownerXOnly = new TaprootPubKey(Convert.FromHexString(vault.OwnerKeyHex));
        Assert.True(TaprootSignature.TryParse(w[0], out var sig));
        Assert.True(ownerXOnly.VerifySignature(sighash, sig!.SchnorrSignature));
    }

    [Fact]
    public void SignRedeem_DdAndFeeInputs_VerifyByKeyPath()
    {
        var (signed, built, _, _) = SignedRedeem(ddCents: [6_000, 6_000]);
        for (var i = 1; i < signed.Inputs.Count; i++)
            AssertInputVerifies(signed, built.SpentOutputs, i);
    }

    [Fact]
    public void TheTweakedOwnerKey_GivesASignatureThatDoesNotVerify()
    {
        var (signed, built, vault, owner) = SignedRedeem();
        var c = CollateralScript.For(vault.UnlockHeight, vault.PrincipalCents, Convert.FromHexString(vault.OwnerKeyHex));
        var sighash = ScriptPathSighash(signed, built.SpentOutputs, c);

        var tweakedSig = owner.CreateTaprootKeyPair().SignTaprootKeySpend(sighash, TaprootSigHash.Default);
        var ownerXOnly = new TaprootPubKey(Convert.FromHexString(vault.OwnerKeyHex));
        Assert.False(ownerXOnly.VerifySignature(sighash, tweakedSig.SchnorrSignature));
    }

    [Fact]
    public void AWrongOwnerKey_IsRefusedBeforeSigning()
    {
        var vault = Vault(out _);
        var req = Redeem(vault, out var ddKeys, out var feeKeys);
        var built = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(req));
        var c = CollateralScript.For(vault.UnlockHeight, vault.PrincipalCents, Convert.FromHexString(vault.OwnerKeyHex));
        Assert.Throws<ArgumentException>(() => DigiDollarSigner.SignRedeem(built.Unsigned, built.SpentOutputs, c, new Key(), ddKeys, feeKeys));
    }

    [Fact]
    public void MissingOrShortSpentOutputs_AreRefused()
    {
        var vault = Vault(out var owner);
        var req = Redeem(vault, out var ddKeys, out var feeKeys);
        var built = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(req));
        var c = CollateralScript.For(vault.UnlockHeight, vault.PrincipalCents, Convert.FromHexString(vault.OwnerKeyHex));
        Assert.Throws<ArgumentException>(() => DigiDollarSigner.SignRedeem(built.Unsigned, built.SpentOutputs.Take(2).ToList(), c, owner, ddKeys, feeKeys));
        Assert.Throws<ArgumentException>(() => DigiDollarSigner.SignRedeem(built.Unsigned, null!, c, owner, ddKeys, feeKeys));
        Assert.Throws<ArgumentException>(() => DigiDollarSigner.SignMint(built.Unsigned, [], [owner]));
    }

    [Fact]
    public void TheErrLeaf_NeverAppears()
    {
        var (signed, _, vault, _) = SignedRedeem(ddCents: [6_000, 6_000]);
        var err = CollateralScript.For(vault.UnlockHeight, vault.PrincipalCents, Convert.FromHexString(vault.OwnerKeyHex)).ErrLeaf.Script.ToBytes();
        foreach (var input in signed.Inputs)
            for (var i = 0; i < input.WitScript.PushCount; i++)
                Assert.NotEqual(err, input.WitScript[i]);
    }
}
