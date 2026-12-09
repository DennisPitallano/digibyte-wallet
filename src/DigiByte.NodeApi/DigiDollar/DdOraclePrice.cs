using System.Buffers.Binary;
using NBitcoin;

namespace DigiByte.NodeApi.DigiDollar;

/// <summary>An oracle price a block carries: DGB/USD in micro-USD (1,000,000 = $1.00), with the bundle's epoch and time.</summary>
public sealed record DdBlockPrice(long MicroUsd, uint Epoch, long Time);

/// <summary>
/// Reads the oracle price out of a block's coinbase. Miners put the signed oracle bundle in a coinbase output:
/// <c>OP_RETURN 0xbf &lt;version&gt; &lt;payload&gt;</c>. Version 3, the one on mainnet since DigiDollar began, has the
/// payload <c>[n][n-byte signer bitmap][epoch u32][price µUSD u64][time u64][signature]</c>, little-endian. Only the price
/// is used here, for what a vault was worth when it was minted or redeemed; the node checks the signatures.
/// </summary>
public static class DdOraclePrice
{
    private const byte OracleMarker = 0xbf;
    private const byte Version3 = 0x03;

    /// <summary>The price in the coinbase of <paramref name="block"/>, or null when it carries none this reader knows.</summary>
    public static DdBlockPrice? FromBlock(ChainBlock block, Network network)
    {
        if (block.Txs.Count == 0) return null;
        Transaction coinbase;
        try { coinbase = Transaction.Parse(block.Txs[0].Hex, network); }
        catch (FormatException) { return null; }
        if (!coinbase.IsCoinBase) return null;
        foreach (var output in coinbase.Outputs)
            if (FromScript(output.ScriptPubKey) is { } price) return price;
        return null;
    }

    /// <summary>The price in one output script, or null when it is not an oracle bundle this reader knows.</summary>
    public static DdBlockPrice? FromScript(Script script)
    {
        List<Op> ops;
        try { ops = script.ToOps().ToList(); }
        catch (Exception) { return null; }
        if (ops.Count < 4 || ops[0].Code != OpcodeType.OP_RETURN || (byte)ops[1].Code != OracleMarker) return null;
        if (ops[2].PushData is not [Version3] || ops[3].PushData is not { } payload) return null;
        return FromPayloadV3(payload);
    }

    private static DdBlockPrice? FromPayloadV3(byte[] p)
    {
        if (p.Length < 1) return null;
        var at = 1 + p[0]; // past the signer bitmap
        if (p.Length < at + 20) return null;
        var epoch = BinaryPrimitives.ReadUInt32LittleEndian(p.AsSpan(at));
        var micro = BinaryPrimitives.ReadInt64LittleEndian(p.AsSpan(at + 4));
        var time = BinaryPrimitives.ReadInt64LittleEndian(p.AsSpan(at + 12));
        // A price of zero, or one of a million dollars a DGB or more, is not a reading.
        return micro is > 0 and < 1_000_000_000_000 ? new DdBlockPrice(micro, epoch, time) : null;
    }
}
