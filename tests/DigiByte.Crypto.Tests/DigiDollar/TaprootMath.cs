using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using NBitcoin;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>
/// BIP340/341 tagged hashes and the output-key tweak, written out by hand (BigInteger curve arithmetic) so the tests
/// don't rely on NBitcoin's tree code to check itself.
/// </summary>
internal static class TaprootMath
{
    private static readonly BigInteger P = BigInteger.Parse(
        "0FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFEFFFFFC2F", NumberStyles.HexNumber);

    public static byte[] TaggedHash(string tag, params byte[][] parts)
    {
        var tagHash = SHA256.HashData(Encoding.ASCII.GetBytes(tag));
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(tagHash);
        sha.AppendData(tagHash);
        foreach (var p in parts) sha.AppendData(p);
        return sha.GetHashAndReset();
    }

    public static byte[] LeafHash(byte[] script, byte leafVersion = 0xc0)
    {
        if (script.Length >= 0xfd) throw new NotSupportedException("short scripts only");
        return TaggedHash("TapLeaf", [leafVersion, (byte)script.Length], script);
    }

    public static byte[] BranchHash(byte[] a, byte[] b)
    {
        var (lo, hi) = Compare(a, b) <= 0 ? (a, b) : (b, a);
        return TaggedHash("TapBranch", lo, hi);
    }

    /// <summary>Q = lift_x(P) + H_TapTweak(P || root)·G, as x-only bytes.</summary>
    public static byte[] TweakedOutputKey(byte[] internalXOnly, byte[] merkleRoot)
    {
        var tweak = TaggedHash("TapTweak", internalXOnly, merkleRoot);
        var p = Decompress(new PubKey([0x02, .. internalXOnly]));
        var tG = Decompress(new Key(tweak).PubKey);
        var lambda = Mod((tG.Y - p.Y) * BigInteger.ModPow(Mod(tG.X - p.X), P - 2, P));
        var rx = Mod(lambda * lambda - p.X - tG.X);
        var x = rx.ToByteArray(isUnsigned: true, isBigEndian: true);
        var xb = new byte[32];
        x.CopyTo(xb, 32 - x.Length);
        return xb;
    }

    private static (BigInteger X, BigInteger Y) Decompress(PubKey key)
    {
        var bytes = key.Decompress().ToBytes();
        return (new BigInteger(bytes.AsSpan(1, 32), isUnsigned: true, isBigEndian: true),
                new BigInteger(bytes.AsSpan(33, 32), isUnsigned: true, isBigEndian: true));
    }

    private static BigInteger Mod(BigInteger v)
    {
        var r = v % P;
        return r < 0 ? r + P : r;
    }

    private static int Compare(byte[] a, byte[] b)
    {
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            if (a[i] != b[i]) return a[i].CompareTo(b[i]);
        return a.Length.CompareTo(b.Length);
    }
}
