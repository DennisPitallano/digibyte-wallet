using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>Hand-built DigiDollar mints and redeems for reader tests. Keys are generated per test; none are stored.</summary>
internal static class SyntheticDd
{
    public static Network Net => DigiByteNetworkSet.Instance.Regtest;

    public static uint256 RandomTxid() => new(RandomUtils.GetBytes(32));

    public static byte[] NewOwner(out Key key)
    {
        key = new Key();
        return key.PubKey.TaprootInternalKey.ToBytes();
    }

    public static byte[] Tweak(byte[] owner) => new TaprootInternalPubKey(owner).GetTaprootFullPubKey().OutputKey.ToBytes();

    /// <summary>Core's mint data output, with an optional list of extra raw pushes appended.</summary>
    public static Script MintData(long cents, long unlock, long tier, byte[] owner, byte[]? marker = null, long type = 1, params byte[][] extra)
    {
        var s = new List<byte> { 0x6a };
        DigiDollarScripts.AppendDataPush(s, marker ?? "DD"u8.ToArray());
        DigiDollarScripts.AppendScriptNumPush(s, type);
        DigiDollarScripts.AppendScriptNumPush(s, cents);
        DigiDollarScripts.AppendScriptNumPush(s, unlock);
        DigiDollarScripts.AppendScriptNumPush(s, tier);
        DigiDollarScripts.AppendDataPush(s, owner);
        foreach (var e in extra) DigiDollarScripts.AppendDataPush(s, e);
        return new Script(s.ToArray());
    }

    public static Script RedeemData(long change)
    {
        var s = new List<byte> { 0x6a };
        DigiDollarScripts.AppendDataPush(s, "DD"u8.ToArray());
        DigiDollarScripts.AppendScriptNumPush(s, 3);
        DigiDollarScripts.AppendScriptNumPush(s, change);
        return new Script(s.ToArray());
    }

    public static Script ChangeScript() => new Key().PubKey.WitHash.ScriptPubKey;

    /// <summary>A well-formed mint: collateral, DD output, data output, change (or the order given).</summary>
    public static Transaction Mint(long cents, int tier, int unlock, byte[] owner, long collateralSats = 1_000_000_000,
        bool changeFirst = false)
    {
        var tx = Net.CreateTransaction();
        tx.Version = DigiDollarScripts.MakeVersion(DigiDollarTxType.Mint);
        tx.Inputs.Add(new OutPoint(RandomTxid(), 0));
        var change = new TxOut(Money.Satoshis(50_000_000), ChangeScript());
        if (changeFirst) tx.Outputs.Add(change);
        tx.Outputs.Add(new TxOut(Money.Satoshis(collateralSats), CollateralScript.For(unlock, cents, owner).ScriptPubKey));
        tx.Outputs.Add(new TxOut(Money.Zero, DigiDollarScripts.CreateOutputScript(Tweak(owner))));
        tx.Outputs.Add(new TxOut(Money.Zero, MintData(cents, unlock, tier, owner)));
        if (!changeFirst) tx.Outputs.Add(change);
        return tx;
    }

    /// <summary>A redeem of <paramref name="collateral"/>: inputs collateral, DD inputs, a fee input; outputs collateral
    /// return, optional DD change + data, fee change.</summary>
    public static Transaction Redeem(OutPoint collateral, long collateralSats, int unlock, IReadOnlyList<OutPoint> ddInputs, long change,
        byte[]? changeKey = null)
    {
        var tx = Net.CreateTransaction();
        tx.Version = DigiDollarScripts.MakeVersion(DigiDollarTxType.Redeem);
        tx.LockTime = new LockTime(unlock);
        tx.Inputs.Add(new TxIn(collateral) { Sequence = 0xFFFFFFFE });
        foreach (var d in ddInputs) tx.Inputs.Add(new TxIn(d) { Sequence = 0xFFFFFFFE });
        tx.Inputs.Add(new TxIn(new OutPoint(RandomTxid(), 1)) { Sequence = 0xFFFFFFFF });
        tx.Outputs.Add(new TxOut(Money.Satoshis(collateralSats), ChangeScript()));
        if (change > 0)
        {
            tx.Outputs.Add(new TxOut(Money.Zero, DigiDollarScripts.CreateOutputScript(changeKey ?? Tweak(NewOwner(out _)))));
            tx.Outputs.Add(new TxOut(Money.Zero, RedeemData(change)));
        }
        tx.Outputs.Add(new TxOut(Money.Satoshis(5_000_000), ChangeScript()));
        return tx;
    }
}
