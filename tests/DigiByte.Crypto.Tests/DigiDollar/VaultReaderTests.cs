using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>Spec 015 T012 and T013: the vault reader's happy paths and every malformed case (FR-011, FR-015).</summary>
public class VaultReaderTests
{
    private static readonly DigiDollarNetwork Main = DigiDollarConsensus.Mainnet;
    private static readonly DigiDollarNetwork Reg = DigiDollarConsensus.Regtest;

    private const string RealMintHex =
        "70070001000101d522d076ac2683d75bfb3aed766293950f4a2c2a4aaeda0ccfc007202b63de6e0000000000ffffffff04d4a931fd4928000022512009efac6fac6b48fe75e969d2bdb99c7e2a5d39c3714b4a25c29ef2fb3acb94ab0000000000000000225120d1242ac5231ddc645ed750bb5f086661a59c54f3362b03254106469e62adb06f0000000000000000326a02444401010350c30004e06f94010104207a1ec77082468ddd221e6ba5e5bcd4591d33cbfb98552039b0f48eb1fc38bc68ec2658043c080000160014b8adadceed895da7ac32e073293aa5577a77d4d20247304402207ece91ee831791f74ec5f5decb1a2a5a283a465d3809f61300d2c7b043ef106402200c4b71367ae497c0857bef5e8c0ab54c1819cfbc4cb1bbc980060629773f40370121033a0b8654273468abe2b88316074cc130048670d0924d2ab867d0c05bf7c6c0bb00000000";

    private static string Reason(ReadResult r) => Assert.IsType<ReadResult.Invalid>(r).Reason;

    // ---------- happy paths (T012) ----------

    [Fact]
    public void RealMainnetMint_DecodesToItsFacts()
    {
        var tx = Transaction.Parse(RealMintHex, DigiByteNetworkSet.Instance.Mainnet);
        var facts = Assert.IsType<ReadResult.Mint>(VaultReader.Read(tx, Main)).Facts;

        Assert.Equal(uint256.Parse("c59a6716028c720666e7c07c0de63bcca4388f1051013e7e7eb7635e4a6cf011"), facts.MintTxid);
        Assert.Equal(new OutPoint(facts.MintTxid, 0), facts.CollateralOutpoint);
        Assert.Equal(44_298_245_614_036, facts.CollateralSats);
        Assert.Equal(50_000, facts.PrincipalCents);
        Assert.Equal(4, facts.Tier);
        Assert.Equal(26_505_184, facts.UnlockHeight);
        Assert.Equal("7a1ec77082468ddd221e6ba5e5bcd4591d33cbfb98552039b0f48eb1fc38bc68", facts.OwnerKeyHex);
        Assert.Equal(new DdOutputRef(1, "d1242ac5231ddc645ed750bb5f086661a59c54f3362b03254106469e62adb06f", 50_000), facts.DdOutput);
        Assert.Same(Main, facts.Network);
    }

    [Fact]
    public void SyntheticMint_WithChangeBeforeCollateral_IsStillRead()
    {
        var owner = SyntheticDd.NewOwner(out _);
        var tx = SyntheticDd.Mint(10_000, 0, 1_340, owner, changeFirst: true);
        var facts = Assert.IsType<ReadResult.Mint>(VaultReader.Read(tx, Reg)).Facts;
        Assert.Equal(1u, facts.CollateralOutpoint.N);
        Assert.Equal(2, facts.DdOutput.Vout);
        Assert.Equal(0, facts.Tier);
    }

    [Fact]
    public void FullRedeem_HasNoDataOutput_SoChangeIsZero()
    {
        var collateral = new OutPoint(SyntheticDd.RandomTxid(), 0);
        var dd = new OutPoint(SyntheticDd.RandomTxid(), 1);
        var tx = SyntheticDd.Redeem(collateral, 2_000_000_000, 1_340, [dd], change: 0);

        var facts = Assert.IsType<ReadResult.Redeem>(VaultReader.Read(tx, Reg, o => o == dd ? 10_000 : null)).Facts;
        Assert.Equal(collateral, facts.ClosedOutpoint);
        Assert.Equal(0, facts.DdChangeCents);
        Assert.Equal(10_000, facts.DdBurnedCents);
        Assert.Equal(2_000_000_000, facts.CollateralReturnSats);
        Assert.Equal(1_340u, facts.LockTime);
        Assert.Equal(tx.GetHash(), facts.RedeemTxid);
    }

    [Fact]
    public void RedeemWithChange_ReadsTheChange_AndBurnIsInputsMinusChange()
    {
        var collateral = new OutPoint(SyntheticDd.RandomTxid(), 0);
        var dd1 = new OutPoint(SyntheticDd.RandomTxid(), 1);
        var dd2 = new OutPoint(SyntheticDd.RandomTxid(), 1);
        var tx = SyntheticDd.Redeem(collateral, 2_000_000_000, 1_340, [dd1, dd2], change: 2_500);
        var cents = new Dictionary<OutPoint, long> { [dd1] = 10_000, [dd2] = 5_000 };

        var facts = Assert.IsType<ReadResult.Redeem>(VaultReader.Read(tx, Reg, o => cents.TryGetValue(o, out var c) ? c : null)).Facts;
        Assert.Equal(2_500, facts.DdChangeCents);
        Assert.Equal(12_500, facts.DdBurnedCents);
    }

    [Fact]
    public void Redeem_WithoutTheCallback_LeavesBurnedNull()
    {
        var tx = SyntheticDd.Redeem(new OutPoint(SyntheticDd.RandomTxid(), 0), 1, 1_340, [new OutPoint(SyntheticDd.RandomTxid(), 1)], 0);
        Assert.Null(Assert.IsType<ReadResult.Redeem>(VaultReader.Read(tx, Reg)).Facts.DdBurnedCents);
    }

    [Fact]
    public void Transfer_AndPlainDgb_AreNeither()
    {
        var transfer = SyntheticDd.Net.CreateTransaction();
        transfer.Version = DigiDollarScripts.MakeVersion(DigiDollarTxType.Transfer);
        transfer.Inputs.Add(new OutPoint(SyntheticDd.RandomTxid(), 0));
        transfer.Outputs.Add(new TxOut(Money.Zero, DigiDollarScripts.CreateOutputScript(SyntheticDd.Tweak(SyntheticDd.NewOwner(out _)))));
        transfer.Outputs.Add(new TxOut(Money.Zero, DigiDollarScripts.BuildOpReturn(DigiDollarTxType.Transfer, [500])));
        Assert.IsType<ReadResult.Neither>(VaultReader.Read(transfer, Reg));

        var plain = SyntheticDd.Net.CreateTransaction();
        plain.Inputs.Add(new OutPoint(SyntheticDd.RandomTxid(), 0));
        plain.Outputs.Add(new TxOut(Money.Coins(1), SyntheticDd.ChangeScript()));
        Assert.IsType<ReadResult.Neither>(VaultReader.Read(plain, Reg));
    }

    // ---------- malformed inputs (T013) ----------

    private static Transaction MintWithData(Script data, byte[] owner, long cents = 10_000, int unlock = 1_340)
    {
        var tx = SyntheticDd.Mint(cents, 0, unlock, owner);
        tx.Outputs[2].ScriptPubKey = data;
        return tx;
    }

    [Fact]
    public void TruncatedDataOutput_IsTruncated()
    {
        var owner = SyntheticDd.NewOwner(out _);
        var full = SyntheticDd.MintData(10_000, 1_340, 0, owner).ToBytes();
        var cut = full[..^20]; // the owner push is cut short
        Assert.Equal(InvalidReasons.Truncated, Reason(VaultReader.Read(MintWithData(new Script(cut), owner), Reg)));

        var noOwner = new List<byte> { 0x6a, 0x02, (byte)'D', (byte)'D', 0x01, 0x01, 0x02, 0x10, 0x27 };
        Assert.Equal(InvalidReasons.Truncated, Reason(VaultReader.Read(MintWithData(new Script(noOwner.ToArray()), owner), Reg)));
    }

    [Fact]
    public void WrongMarker_IsBadMarker()
    {
        var owner = SyntheticDd.NewOwner(out _);
        var data = SyntheticDd.MintData(10_000, 1_340, 0, owner, marker: "DX"u8.ToArray());
        Assert.Equal(InvalidReasons.BadMarker, Reason(VaultReader.Read(MintWithData(data, owner), Reg)));

        var wrongType = SyntheticDd.MintData(10_000, 1_340, 0, owner, type: 2);
        Assert.Equal(InvalidReasons.BadMarker, Reason(VaultReader.Read(MintWithData(wrongType, owner), Reg)));
    }

    [Fact]
    public void UnknownTier_IsUnknownTier()
    {
        var owner = SyntheticDd.NewOwner(out _);
        var data = SyntheticDd.MintData(10_000, 1_340, 10, owner);
        Assert.Equal(InvalidReasons.UnknownTier, Reason(VaultReader.Read(MintWithData(data, owner), Reg)));
    }

    [Fact]
    public void CollateralNotMatchingPayload_IsScriptPayloadMismatch()
    {
        var owner = SyntheticDd.NewOwner(out _);
        // The payload says 20,000 cents but the collateral commits to 10,000.
        var data = SyntheticDd.MintData(20_000, 1_340, 0, owner);
        Assert.Equal(InvalidReasons.ScriptPayloadMismatch, Reason(VaultReader.Read(MintWithData(data, owner), Reg)));

        // The collateral appears twice.
        var twice = SyntheticDd.Mint(10_000, 0, 1_340, owner);
        twice.Outputs.Add(new TxOut(Money.Coins(1), twice.Outputs[0].ScriptPubKey));
        Assert.Equal(InvalidReasons.ScriptPayloadMismatch, Reason(VaultReader.Read(twice, Reg)));
    }

    [Fact]
    public void TwoDataOutputs_IsDuplicate()
    {
        var owner = SyntheticDd.NewOwner(out _);
        var tx = SyntheticDd.Mint(10_000, 0, 1_340, owner);
        tx.Outputs.Add(new TxOut(Money.Zero, tx.Outputs[2].ScriptPubKey));
        Assert.Equal(InvalidReasons.DuplicateDataOutput, Reason(VaultReader.Read(tx, Reg)));

        var redeem = SyntheticDd.Redeem(new OutPoint(SyntheticDd.RandomTxid(), 0), 1, 1_340, [new OutPoint(SyntheticDd.RandomTxid(), 1)], 500);
        redeem.Outputs.Add(new TxOut(Money.Zero, SyntheticDd.RedeemData(500)));
        Assert.Equal(InvalidReasons.DuplicateDataOutput, Reason(VaultReader.Read(redeem, Reg)));
    }

    [Fact]
    public void ExtraPushAfterOwner_IsTrailingBytes()
    {
        var owner = SyntheticDd.NewOwner(out _);
        var data = SyntheticDd.MintData(10_000, 1_340, 0, owner, extra: [0x01]);
        Assert.Equal(InvalidReasons.TrailingBytes, Reason(VaultReader.Read(MintWithData(data, owner), Reg)));
    }

    [Fact]
    public void DdOutputNotToTheTweakedOwner_IsDdOutputMismatch()
    {
        var owner = SyntheticDd.NewOwner(out _);

        var wrongKey = SyntheticDd.Mint(10_000, 0, 1_340, owner);
        wrongKey.Outputs[1].ScriptPubKey = DigiDollarScripts.CreateOutputScript(SyntheticDd.Tweak(SyntheticDd.NewOwner(out _)));
        Assert.Equal(InvalidReasons.DdOutputMismatch, Reason(VaultReader.Read(wrongKey, Reg)));

        // The untweaked owner key is not the DD output's key.
        var untweaked = SyntheticDd.Mint(10_000, 0, 1_340, owner);
        untweaked.Outputs[1].ScriptPubKey = DigiDollarScripts.CreateOutputScript(owner);
        Assert.Equal(InvalidReasons.DdOutputMismatch, Reason(VaultReader.Read(untweaked, Reg)));

        // A second DD output means its amount can't be the principal.
        var two = SyntheticDd.Mint(10_000, 0, 1_340, owner);
        two.Outputs.Add(new TxOut(Money.Zero, two.Outputs[1].ScriptPubKey));
        Assert.Equal(InvalidReasons.DdOutputMismatch, Reason(VaultReader.Read(two, Reg)));

        // A non-zero output to the tweaked key isn't a DD output.
        var valued = SyntheticDd.Mint(10_000, 0, 1_340, owner);
        valued.Outputs[1].Value = Money.Satoshis(1_000);
        Assert.Equal(InvalidReasons.DdOutputMismatch, Reason(VaultReader.Read(valued, Reg)));
    }

    [Fact]
    public void RedeemWithLegacyOpDigiDollarData_IsLegacy()
    {
        var redeem = SyntheticDd.Redeem(new OutPoint(SyntheticDd.RandomTxid(), 0), 1, 1_340, [new OutPoint(SyntheticDd.RandomTxid(), 1)], 0);
        redeem.Outputs.Add(new TxOut(Money.Zero, new Script([0x6a, 0xbb, 0x08, 0x10, 0x27, 0, 0, 0, 0, 0, 0])));
        Assert.Equal(InvalidReasons.LegacyRedeemData, Reason(VaultReader.Read(redeem, Reg)));
    }

    [Fact]
    public void NonMinimalNumber_IsRefused()
    {
        var owner = SyntheticDd.NewOwner(out _);
        var data = new List<byte> { 0x6a, 0x02, (byte)'D', (byte)'D', 0x01, 0x01 };
        data.AddRange(new byte[] { 0x03, 0x10, 0x27, 0x00 }); // 10,000 with a needless zero byte
        data.AddRange(new byte[] { 0x02, 0x3c, 0x05, 0x00, 0x20 });
        data.AddRange(owner);
        Assert.IsType<ReadResult.Invalid>(VaultReader.Read(MintWithData(new Script(data.ToArray()), owner), Reg));
    }

    [Fact]
    public void WrongNetworkParameters_AreRefused()
    {
        var tx = Transaction.Parse(RealMintHex, DigiByteNetworkSet.Instance.Mainnet);
        var forged = Main with { Network = Network.Main };
        Assert.Throws<ArgumentException>(() => VaultReader.Read(tx, forged));
        var copy = Main with { };
        Assert.Throws<ArgumentException>(() => VaultReader.Read(tx, copy));
        Assert.Throws<ArgumentNullException>(() => VaultReader.Read(tx, null!));
    }

    [Fact]
    public void InvalidResults_NeverCarryAVault()
    {
        // Structural: Invalid has only a reason.
        Assert.Single(typeof(ReadResult.Invalid).GetProperties(), p => p.DeclaringType == typeof(ReadResult.Invalid));
    }
}
