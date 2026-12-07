using DigiByte.Crypto.DigiDollar;
using NBitcoin;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>Spec 015 T006: the collateral P2TR matches Core's scripts.cpp and the real mainnet mint byte for byte.</summary>
public class CollateralScriptTests
{
    // The real mainnet mint c59a6716...f011 (block 24,402,725), facts from its data output.
    internal const string OwnerHex = "7a1ec77082468ddd221e6ba5e5bcd4591d33cbfb98552039b0f48eb1fc38bc68";
    internal const int Unlock = 26_505_184;
    internal const long Cents = 50_000;
    private const string RealCollateralSpk = "512009efac6fac6b48fe75e969d2bdb99c7e2a5d39c3714b4a25c29ef2fb3acb94ab";
    private const string RealDdOutputSpk = "5120d1242ac5231ddc645ed750bb5f086661a59c54f3362b03254106469e62adb06f";

    private static byte[] Owner => Convert.FromHexString(OwnerHex);

    private static string Hex(byte[] b) => Convert.ToHexStringLower(b);

    [Fact]
    public void RealMainnetMint_CollateralScriptMatchesByteForByte()
    {
        var c = CollateralScript.For(Unlock, Cents, Owner);
        Assert.Equal(RealCollateralSpk, Hex(c.ScriptPubKey.ToBytes()));
    }

    [Fact]
    public void RealMainnetMint_DdOutputIsTheOwnerKeyTweakedWithNoTree()
    {
        var tweaked = new TaprootInternalPubKey(Owner).GetTaprootFullPubKey().OutputKey.ToBytes();
        Assert.Equal(RealDdOutputSpk, "5120" + Hex(tweaked));
    }

    [Fact]
    public void NormalLeaf_EqualsTheTemplate()
    {
        var c = CollateralScript.For(Unlock, Cents, Owner);
        // <e06f9401> CLTV DROP OP_DIGIDOLLAR <50c300> OP_DDVERIFY <owner32> CHECKSIG
        var expected = "04e06f9401" + "b1" + "75" + "bb" + "0350c300" + "bc" + "20" + OwnerHex + "ac";
        Assert.Equal(expected, Hex(c.NormalLeaf.Script.ToBytes()));
        Assert.Equal(TapLeafVersion.C0, c.NormalLeaf.Version);
    }

    [Fact]
    public void ErrLeaf_EqualsTheTemplate()
    {
        var c = CollateralScript.For(Unlock, Cents, Owner);
        // <h> CLTV DROP <64> OP_CHECKCOLLATERAL NOT VERIFY OP_DIGIDOLLAR <cents> OP_DDVERIFY <owner32> CHECKSIG
        var expected = "04e06f9401" + "b1" + "75" + "0164" + "be" + "91" + "69" + "bb" + "0350c300" + "bc" + "20" + OwnerHex + "ac";
        Assert.Equal(expected, Hex(c.ErrLeaf.Script.ToBytes()));
        Assert.Equal(TapLeafVersion.C0, c.ErrLeaf.Version);
    }

    [Theory]
    [InlineData(1, 100, "51", "0164")]          // small heights use OP_N (push_int64); cents are always a data push
    [InlineData(16, 127, "60", "017f")]
    [InlineData(17, 128, "0111", "028000")]     // 128 needs a sign byte: minimal encoding
    [InlineData(340, 10_000, "025401", "021027")]
    public void Numbers_AreMinimallyEncoded(int unlock, long cents, string heightPush, string centsPush)
    {
        var c = CollateralScript.For(unlock, cents, Owner);
        var leaf = Hex(c.NormalLeaf.Script.ToBytes());
        Assert.StartsWith(heightPush + "b175bb" + centsPush + "bc", leaf);
    }

    [Fact]
    public void InternalKey_IsNums()
    {
        var c = CollateralScript.For(Unlock, Cents, Owner);
        Assert.Equal(CollateralScript.NumsInternalKeyHex, Hex(c.SpendInfo.InternalPubKey.ToBytes()));
        Assert.Equal("50929b74c1a04954b78b4b6035e97a5e078a5a0f28ec96d547bfee9ace803ac0", CollateralScript.NumsInternalKeyHex);
    }

    [Fact]
    public void OutputKey_EqualsAHandComputedBip341Tree()
    {
        var c = CollateralScript.For(Unlock, Cents, Owner);
        var normal = TaprootMath.LeafHash(c.NormalLeaf.Script.ToBytes());
        var err = TaprootMath.LeafHash(c.ErrLeaf.Script.ToBytes());
        var root = TaprootMath.BranchHash(normal, err);
        var q = TaprootMath.TweakedOutputKey(Convert.FromHexString(CollateralScript.NumsInternalKeyHex), root);
        Assert.Equal("5120" + Hex(q), Hex(c.ScriptPubKey.ToBytes()));
        Assert.Equal(Hex(normal), Hex(c.NormalLeaf.LeafHash.ToBytes()));
    }

    [Fact]
    public void NormalControlBlock_VerifiesAgainstTheOutputKey()
    {
        var c = CollateralScript.For(Unlock, Cents, Owner);
        var cb = c.NormalControlBlock;
        Assert.Equal(1 + 32 + 32, cb.Length);
        Assert.Equal(0xc0, cb[0] & 0xfe);
        Assert.Equal(CollateralScript.NumsInternalKeyHex, Hex(cb[1..33]));

        // The sibling is the ERR leaf, and the root it implies gives the output key.
        var normal = TaprootMath.LeafHash(c.NormalLeaf.Script.ToBytes());
        Assert.Equal(Hex(TaprootMath.LeafHash(c.ErrLeaf.Script.ToBytes())), Hex(cb[33..]));
        var root = TaprootMath.BranchHash(normal, cb[33..]);
        var q = TaprootMath.TweakedOutputKey(cb[1..33], root);
        Assert.Equal(Hex(c.ScriptPubKey.ToBytes()[2..]), Hex(q));

        // And NBitcoin's own check (which also checks the parity bit) agrees.
        var control = ControlBlock.FromSlice(cb);
        Assert.True(control.VerifyTaprootCommitment(c.SpendInfo.OutputPubKey, c.NormalLeaf));
    }

    [Theory]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff")]
    [InlineData("7a1ec77082468ddd221e6ba5e5bcd4591d33cbfb98552039b0f48eb1fc38bc")]
    [InlineData("")]
    public void InvalidOwnerKey_IsRefused(string hex) =>
        Assert.Throws<ArgumentException>(() => CollateralScript.For(Unlock, Cents, Convert.FromHexString(hex)));

    [Fact]
    public void NonPositivePrincipal_OrNegativeHeight_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CollateralScript.For(Unlock, 0, Owner));
        Assert.Throws<ArgumentOutOfRangeException>(() => CollateralScript.For(-1, Cents, Owner));
    }

    [Fact]
    public void DifferentFacts_GiveDifferentScripts()
    {
        var a = CollateralScript.For(Unlock, Cents, Owner).ScriptPubKey;
        Assert.NotEqual(a, CollateralScript.For(Unlock + 1, Cents, Owner).ScriptPubKey);
        Assert.NotEqual(a, CollateralScript.For(Unlock, Cents + 1, Owner).ScriptPubKey);
    }
}
