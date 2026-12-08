using System.Text.RegularExpressions;
using NBitcoin;
using NBitcoin.DataEncoders;

namespace DigiByte.Wallet.Services.DigiDollarMint;

/// <summary>
/// A DigiByte Core account the wallet watches for vaults: the public key of one Taproot descriptor from Core's
/// <c>listdescriptors</c>, and the branches (<c>/0/*</c>, <c>/1/*</c>) seen for it. Public data only: it can find vaults, never
/// spend them.
/// </summary>
/// <param name="Id">The key's BIP32 fingerprint in hex: how the wallet names it ("Core key 1a2b3c4d").</param>
/// <param name="ExtPubKey">The extended public key exactly as Core printed it.</param>
/// <param name="Branches">The non-hardened step before <c>/*</c> in each descriptor of this key, ascending.</param>
public sealed record CoreWatch(string Id, string ExtPubKey, IReadOnlyList<int> Branches, DateTimeOffset AddedAt);

public enum CoreDescriptorProblem
{
    /// <summary>No descriptor in the text.</summary>
    NoneFound,

    /// <summary>Descriptors, but no Taproot one with a ranged public key: DigiDollar vaults are owned by Core's <c>tr()</c> keys.</summary>
    NoTaproot,

    /// <summary>The text holds a private extended key (<c>listdescriptors true</c>). Nothing from it is kept.</summary>
    PrivateKey,

    /// <summary>Every Taproot key is marked for the other network (an <c>xpub</c> on testnet, a <c>tpub</c> on mainnet).</summary>
    WrongNetwork,

    /// <summary>
    /// Core's answer from an older (legacy, non-descriptor) wallet: "listdescriptors is not available for non-descriptor wallets".
    /// Such a wallet has no Taproot keys, so it owns no vault.
    /// </summary>
    LegacyWallet,
}

/// <summary>What pasted text gave: the accounts to watch, or why there are none.</summary>
/// <param name="SkippedOtherNetwork">Taproot keys left out because they are marked for the other network (a mixed paste).</param>
public sealed record CoreDescriptorRead(IReadOnlyList<CoreWatch> Watches, CoreDescriptorProblem? Problem, int SkippedOtherNetwork = 0)
{
    public static CoreDescriptorRead Refused(CoreDescriptorProblem p) => new([], p);
}

/// <summary>
/// Reads DigiByte Core's <c>listdescriptors</c> output (the whole JSON, or single descriptors) for the Taproot keys whose
/// vaults the wallet can show watch-only, and derives their owner keys. Pure: no I/O.
/// </summary>
public static partial class CoreDescriptors
{
    // A BIP32 key serialized: 4 version bytes, depth, parent fingerprint, child number, chain code, then 33 key bytes. A private
    // key's key data starts with 0x00, a public key's with 0x02 or 0x03, whatever version prefix the chain gives it.
    private const int SerializedLength = 78;
    private const int KeyDataAt = 45;

    // The BIP32 public version prefixes DigiByte Core shares with Bitcoin: xpub on mainnet, tpub on testnet and regtest. A key
    // with any other prefix is read as it is: only a known prefix of the other network is refused.
    private const uint MainnetPublic = 0x0488B21E;
    private const uint TestnetPublic = 0x043587CF;

    [GeneratedRegex(@"[1-9A-HJ-NP-Za-km-z]{100,120}")]
    private static partial Regex Base58Token();

    [GeneratedRegex(@"\b(?:tr|wpkh|pkh|sh|wsh|combo|addr|raw|multi|sortedmulti)\(")]
    private static partial Regex AnyDescriptor();

    // tr( [origin] key /steps /* ) — no script tree; Core's keypool descriptors have none.
    [GeneratedRegex(@"\btr\((?:\[[0-9A-Fa-f]{8}(?:/\d+['hH]?)*\])?(?<key>[1-9A-HJ-NP-Za-km-z]{100,120})(?<steps>(?:/\d+['hH]?)*)/\*\)")]
    private static partial Regex RangedTaproot();

    /// <summary>
    /// The accounts in <paramref name="text"/>, grouped by key. Any private key refuses the whole text; so do keys that are all
    /// marked for the other network than <paramref name="mainnet"/> (null: any network).
    /// </summary>
    public static CoreDescriptorRead Read(string? text, DateTimeOffset now, bool? mainnet = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return CoreDescriptorRead.Refused(CoreDescriptorProblem.NoneFound);

        foreach (Match m in Base58Token().Matches(text))
            if (Decode(m.Value) is { } bytes && bytes[KeyDataAt] == 0x00)
                return CoreDescriptorRead.Refused(CoreDescriptorProblem.PrivateKey);

        var byKey = new Dictionary<string, SortedSet<int>>(StringComparer.Ordinal);
        foreach (Match m in RangedTaproot().Matches(text))
        {
            var key = m.Groups["key"].Value;
            if (Decode(key) is null) continue;
            var steps = m.Groups["steps"].Value.Split('/', StringSplitOptions.RemoveEmptyEntries);
            // Core's keypool form is one plain step (the branch) before /*; anything else is not where Core keeps owner keys.
            if (steps.Length != 1 || !int.TryParse(steps[0], out var branch) || branch < 0) continue;
            if (!byKey.TryGetValue(key, out var branches)) byKey[key] = branches = [];
            branches.Add(branch);
        }

        if (byKey.Count == 0)
            return CoreDescriptorRead.Refused(
                text.Contains("non-descriptor wallet", StringComparison.OrdinalIgnoreCase) ? CoreDescriptorProblem.LegacyWallet
                : AnyDescriptor().IsMatch(text) ? CoreDescriptorProblem.NoTaproot
                : CoreDescriptorProblem.NoneFound);

        var skipped = 0;
        if (mainnet is bool main)
        {
            var other = main ? TestnetPublic : MainnetPublic;
            var forOther = byKey.Keys.Where(k => Version(k) == other).ToHashSet();
            if (forOther.Count == byKey.Count) return CoreDescriptorRead.Refused(CoreDescriptorProblem.WrongNetwork);
            foreach (var k in forOther) byKey.Remove(k);
            skipped = forOther.Count;
        }

        var watches = byKey.Select(kv => new CoreWatch(Fingerprint(kv.Key), kv.Key, kv.Value.ToList(), now)).ToList();
        return new CoreDescriptorRead(watches, null, skipped);
    }

    /// <summary>Adds <paramref name="added"/> to <paramref name="current"/>: a key already watched gains any new branch.</summary>
    public static List<CoreWatch> Merge(IEnumerable<CoreWatch> current, IEnumerable<CoreWatch> added)
    {
        var list = current.ToList();
        foreach (var w in added)
        {
            var at = list.FindIndex(x => x.ExtPubKey == w.ExtPubKey);
            if (at < 0) list.Add(w);
            else list[at] = list[at] with { Branches = list[at].Branches.Union(w.Branches).Order().ToList() };
        }
        return list;
    }

    /// <summary>The x-only owner key (lowercase hex) at <c>/branch/index</c> under the account: what the node indexes vaults by.</summary>
    public static string OwnerKeyHex(ExtPubKey account, int branch, int index) =>
        Convert.ToHexString(account.Derive((uint)branch).Derive((uint)index).PubKey.TaprootInternalKey.ToBytes()).ToLowerInvariant();

    /// <summary>The public key of a watched account.</summary>
    public static ExtPubKey Account(CoreWatch w) =>
        new(Decode(w.ExtPubKey) is { } b ? b[4..] : throw new FormatException("Not an extended public key."));

    private static uint Version(string key) => Decode(key) is { } b ? (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]) : 0;

    private static string Fingerprint(string key) =>
        Convert.ToHexString(new ExtPubKey(Decode(key)![4..]).PubKey.GetHDFingerPrint().ToBytes()).ToLowerInvariant();

    /// <summary>The 78 serialized bytes, or null when the token is not a checksummed BIP32 key.</summary>
    private static byte[]? Decode(string token)
    {
        try
        {
            var bytes = Encoders.Base58Check.DecodeData(token);
            if (bytes.Length != SerializedLength) return null;
            var lead = bytes[KeyDataAt];
            return lead is 0x00 or 0x02 or 0x03 ? bytes : null;
        }
        catch (FormatException) { return null; }
    }
}
