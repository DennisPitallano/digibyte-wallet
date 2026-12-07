using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.Crypto.DigiDollar;

/// <summary>
/// The P2TR collateral output of a DigiDollar mint (spec 015, research R2; Core <c>src/digidollar/scripts.cpp</c> @ v9.26.7).
///
/// Internal key: the NUMS point (no key-path spend). Two leaves at depth 1, leaf version 0xC0, added Normal first:
/// <list type="bullet">
/// <item>Normal: <c>&lt;unlock&gt; CLTV DROP OP_DIGIDOLLAR CScriptNum(cents) OP_DDVERIFY &lt;owner32&gt; CHECKSIG</c></item>
/// <item>ERR: <c>&lt;unlock&gt; CLTV DROP CScriptNum(100) OP_CHECKCOLLATERAL NOT VERIFY OP_DIGIDOLLAR CScriptNum(cents) OP_DDVERIFY &lt;owner32&gt; CHECKSIG</c></item>
/// </list>
/// The unlock height is pushed as Core's <c>push_int64</c>; the cents and 100 are always data pushes (<c>CScriptNum</c>).
/// The owner key is the UNTWEAKED x-only key. Built only through <see cref="For"/>, so every instance is consistent.
/// </summary>
public sealed class CollateralScript
{
    /// <summary>Core's NUMS x-only internal key for DigiDollar collateral.</summary>
    public const string NumsInternalKeyHex = "50929b74c1a04954b78b4b6035e97a5e078a5a0f28ec96d547bfee9ace803ac0";

    internal const byte OpDigiDollar = 0xbb;
    internal const byte OpDdVerify = 0xbc;
    internal const byte OpCheckCollateral = 0xbe;
    private const byte OpCheckLockTimeVerify = 0xb1;
    private const byte OpDrop = 0x75;
    private const byte OpNot = 0x91;
    private const byte OpVerify = 0x69;
    private const byte OpCheckSig = 0xac;

    private static readonly TaprootInternalPubKey NumsKey = new(Convert.FromHexString(NumsInternalKeyHex));

    private readonly byte[] _ownerKey;
    private readonly byte[] _normalControlBlock;

    private CollateralScript(int unlockHeight, long principalCents, byte[] ownerKey)
    {
        UnlockHeight = unlockHeight;
        PrincipalCents = principalCents;
        _ownerKey = ownerKey;

        NormalLeaf = new TapScript(new Script(BuildNormalLeaf(unlockHeight, principalCents, ownerKey)), TapLeafVersion.C0);
        ErrLeaf = new TapScript(new Script(BuildErrLeaf(unlockHeight, principalCents, ownerKey)), TapLeafVersion.C0);

        var builder = new TaprootBuilder();
        builder.AddLeaf(1, NormalLeaf);
        builder.AddLeaf(1, ErrLeaf);
        SpendInfo = builder.Finalize(NumsKey);

        ScriptPubKey = SpendInfo.OutputPubKey.OutputKey.ScriptPubKey;
        _normalControlBlock = SpendInfo.GetControlBlock(NormalLeaf).ToBytes();
    }

    public int UnlockHeight { get; }

    public long PrincipalCents { get; }

    /// <summary>The untweaked 32-byte x-only owner key.</summary>
    public ReadOnlySpan<byte> OwnerKey => _ownerKey;

    public string OwnerKeyHex => Convert.ToHexStringLower(_ownerKey);

    public TapScript NormalLeaf { get; }

    public TapScript ErrLeaf { get; }

    public TaprootSpendInfo SpendInfo { get; }

    /// <summary>The P2TR output script <c>OP_1 &lt;output key&gt;</c>.</summary>
    public Script ScriptPubKey { get; }

    /// <summary>The BIP341 control block for spending through the Normal leaf.</summary>
    public byte[] NormalControlBlock => (byte[])_normalControlBlock.Clone();

    /// <summary>
    /// Builds the collateral script. Throws <see cref="ArgumentException"/> for a non-positive principal, a negative unlock
    /// height or an owner key that isn't a valid x-only point (Core returns an empty script in those cases).
    /// </summary>
    public static CollateralScript For(int unlockHeight, long principalCents, ReadOnlySpan<byte> ownerXOnly)
    {
        if (principalCents <= 0) throw new ArgumentOutOfRangeException(nameof(principalCents), "The principal must be positive.");
        if (unlockHeight < 0) throw new ArgumentOutOfRangeException(nameof(unlockHeight), "The unlock height must not be negative.");
        if (!IsValidXOnly(ownerXOnly)) throw new ArgumentException("The owner key is not a valid 32-byte x-only public key.", nameof(ownerXOnly));
        return new CollateralScript(unlockHeight, principalCents, ownerXOnly.ToArray());
    }

    /// <summary>True when <paramref name="key"/> is 32 bytes and a point on the curve.</summary>
    public static bool IsValidXOnly(ReadOnlySpan<byte> key) =>
        key.Length == 32 && TaprootInternalPubKey.TryCreate(key.ToArray(), out _);

    internal static byte[] BuildNormalLeaf(long unlockHeight, long cents, ReadOnlySpan<byte> owner)
    {
        var s = new List<byte>();
        DigiDollarScripts.AppendInt64(s, unlockHeight);
        s.Add(OpCheckLockTimeVerify);
        s.Add(OpDrop);
        AppendTail(s, cents, owner);
        return s.ToArray();
    }

    internal static byte[] BuildErrLeaf(long unlockHeight, long cents, ReadOnlySpan<byte> owner)
    {
        var s = new List<byte>();
        DigiDollarScripts.AppendInt64(s, unlockHeight);
        s.Add(OpCheckLockTimeVerify);
        s.Add(OpDrop);
        DigiDollarScripts.AppendScriptNumPush(s, 100);
        s.Add(OpCheckCollateral);
        s.Add(OpNot);
        s.Add(OpVerify);
        AppendTail(s, cents, owner);
        return s.ToArray();
    }

    private static void AppendTail(List<byte> s, long cents, ReadOnlySpan<byte> owner)
    {
        s.Add(OpDigiDollar);
        DigiDollarScripts.AppendScriptNumPush(s, cents);
        s.Add(OpDdVerify);
        DigiDollarScripts.AppendDataPush(s, owner);
        s.Add(OpCheckSig);
    }
}
