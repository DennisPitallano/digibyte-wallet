using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.NodeApi.Tests;

/// <summary>
/// Spec 015: hand-built testnet mints and redeems shaped like Core's, for the vault index and handler tests. Owner keys
/// are made from fixed public seeds or generated per test; nothing here can sign for real funds.
/// </summary>
internal static class DdVaultTestTx
{
    public static Network Net => DigiByteNetwork.Testnet;

    public static DigiDollarNetwork DdNet => DigiDollarConsensus.For(Net);

    public static byte[] Owner(int seed) => DdTestTx.Key(seed);

    public static string OwnerHex(int seed) => Convert.ToHexStringLower(Owner(seed));

    public static byte[] Tweak(byte[] owner) => new TaprootInternalPubKey(owner).GetTaprootFullPubKey().OutputKey.ToBytes();

    /// <summary>An unlock height that lets a mint of <paramref name="tier"/> be mined up to <paramref name="lastMintable"/>.</summary>
    public static int UnlockFor(int tier, int lastMintable) => lastMintable + DigiDollarConsensus.TierByIndex(tier)!.LockBlocks;

    /// <summary>Minimal CScriptNum bytes of a non-negative number (Core's encoding).</summary>
    private static byte[] ScriptNum(long v)
    {
        var bytes = new List<byte>();
        while (v > 0) { bytes.Add((byte)(v & 0xff)); v >>= 8; }
        if (bytes.Count > 0 && (bytes[^1] & 0x80) != 0) bytes.Add(0);
        return bytes.ToArray();
    }

    /// <summary>A plain data push (never OP_1..OP_16, which Core's builder doesn't write here); empty is OP_0.</summary>
    private static void Push(List<byte> s, byte[] data)
    {
        if (data.Length == 0) { s.Add(0x00); return; }
        s.Add((byte)data.Length); // every push here is under 76 bytes
        s.AddRange(data);
    }

    public static Script MintData(long cents, int unlock, int tier, byte[] owner)
    {
        var s = new List<byte> { 0x6a };
        Push(s, "DD"u8.ToArray());
        Push(s, ScriptNum(1));
        Push(s, ScriptNum(cents));
        Push(s, ScriptNum(unlock));
        Push(s, ScriptNum(tier));
        Push(s, owner);
        return new Script(s.ToArray());
    }

    public static Script RedeemData(long change)
    {
        var s = new List<byte> { 0x6a };
        Push(s, "DD"u8.ToArray());
        Push(s, ScriptNum(3));
        Push(s, ScriptNum(change));
        return new Script(s.ToArray());
    }

    public static Transaction Mint(byte[] owner, long cents, int tier, int unlock, long collateralSats = 2_000_000_000, int salt = 0)
    {
        var tx = Net.CreateTransaction();
        tx.Version = DigiDollarScripts.MakeVersion(DigiDollarTxType.Mint);
        tx.Inputs.Add(new OutPoint(uint256.Parse(DdTestTx.Txid(0x5000 + salt)), 0));
        tx.Outputs.Add(new TxOut(Money.Satoshis(collateralSats), CollateralScript.For(unlock, cents, owner).ScriptPubKey));
        tx.Outputs.Add(new TxOut(Money.Zero, DigiDollarScripts.CreateOutputScript(Tweak(owner))));
        tx.Outputs.Add(new TxOut(Money.Zero, MintData(cents, unlock, tier, owner)));
        tx.Outputs.Add(new TxOut(Money.Satoshis(50_000_000), new Key().PubKey.WitHash.ScriptPubKey));
        return tx;
    }

    /// <summary>A redeem of a mint: collateral, the DD inputs, a fee input; collateral return, optional DD change and data, fee change.</summary>
    public static Transaction Redeem(Transaction mint, IReadOnlyList<OutPoint> ddInputs, long change = 0)
    {
        var facts = Facts(mint);
        var tx = Net.CreateTransaction();
        tx.Version = DigiDollarScripts.MakeVersion(DigiDollarTxType.Redeem);
        tx.LockTime = new LockTime(facts.UnlockHeight);
        tx.Inputs.Add(new TxIn(facts.CollateralOutpoint) { Sequence = 0xFFFFFFFE });
        foreach (var d in ddInputs) tx.Inputs.Add(new TxIn(d) { Sequence = 0xFFFFFFFE });
        tx.Inputs.Add(new TxIn(new OutPoint(uint256.Parse(DdTestTx.Txid(0x6000)), 1)));
        tx.Outputs.Add(new TxOut(Money.Satoshis(facts.CollateralSats), new Key().PubKey.WitHash.ScriptPubKey));
        if (change > 0)
        {
            tx.Outputs.Add(new TxOut(Money.Zero, DigiDollarScripts.CreateOutputScript(Tweak(Convert.FromHexString(facts.OwnerKeyHex)))));
            tx.Outputs.Add(new TxOut(Money.Zero, RedeemData(change)));
        }
        tx.Outputs.Add(new TxOut(Money.Satoshis(4_000_000), new Key().PubKey.WitHash.ScriptPubKey));
        return tx;
    }

    public static OutPoint DdOutput(Transaction mint) => new(mint.GetHash(), (uint)Facts(mint).DdOutput.Vout);

    public static VaultFacts Facts(Transaction mint) =>
        Assert.IsType<ReadResult.Mint>(VaultReader.Read(mint, DdNet)).Facts;

    public static RedeemFacts RedeemFacts(Transaction redeem) =>
        Assert.IsType<ReadResult.Redeem>(VaultReader.Read(redeem, DdNet)).Facts;
}
