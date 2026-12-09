namespace DigiByte.Wallet.Models;

// The node API read models of spec 016 (contracts/node-api-client.md): what the three mint and redeem reads return, and why a
// read could not be answered. Kept in the Models namespace so the client, the explorer backend and the mint service share them.

/// <summary>Why a mint, redeem or vault call could not be answered (FR-030, contracts/node-api-client.md).</summary>
public enum MintUnavailableKind
{
    /// <summary><c>503 indexer_behind</c>: the node API's DigiDollar index is catching up (<see cref="MintUnavailable.LagBlocks"/>).</summary>
    IndexBehind,

    /// <summary><c>503 node_not_synced</c>.</summary>
    NodeSyncing,

    /// <summary><c>503 digidollar_disabled</c> (or the older <c>digidollar_not_enabled</c>).</summary>
    DigiDollarDisabled,

    /// <summary>Timeout, connection failure, any other 5xx, <c>502 node_error</c>, a broken circuit or an unreadable answer.</summary>
    Unreachable,

    /// <summary>The active network has no node API that serves the vault reads (an explorer backend, or none configured).</summary>
    NoNodeForNetwork,

    /// <summary>
    /// <c>503</c> naming the oracle: the node is up, but DigiByte Core has no valid signed oracle price for the next block yet,
    /// so it prices nothing ("Waiting for a valid signed oracle quote for the next block"). Clears when the oracles sign a price.
    /// </summary>
    OracleWaiting,
}

/// <summary>An unavailability cause. <see cref="LagBlocks"/> is set only for <see cref="MintUnavailableKind.IndexBehind"/>.</summary>
public sealed record MintUnavailable(MintUnavailableKind Kind, int? LagBlocks = null)
{
    public static MintUnavailable IndexBehind(int? lag) => new(MintUnavailableKind.IndexBehind, lag);

    public static readonly MintUnavailable NodeSyncing = new(MintUnavailableKind.NodeSyncing);

    public static readonly MintUnavailable DigiDollarDisabled = new(MintUnavailableKind.DigiDollarDisabled);

    public static readonly MintUnavailable Unreachable = new(MintUnavailableKind.Unreachable);

    public static readonly MintUnavailable NoNodeForNetwork = new(MintUnavailableKind.NoNodeForNetwork);

    public static readonly MintUnavailable OracleWaiting = new(MintUnavailableKind.OracleWaiting);
}

/// <summary>
/// The answer of one node API read: a <see cref="Value"/>, or an <see cref="Unavailable"/> cause, or a <see cref="Problem"/>
/// the read itself reports (<c>missing_field</c> for an estimate, <c>vault_not_found</c> for redeem-needs). Never a guess.
/// </summary>
public sealed record DdRead<T>(T? Value, MintUnavailable? Unavailable = null, string? Problem = null) where T : class
{
    public bool IsOk => Value is not null && Unavailable is null && Problem is null;

    public static DdRead<T> Of(T value) => new(value);

    public static DdRead<T> Down(MintUnavailable cause) => new(null, cause);

    public static DdRead<T> Fail(string problem) => new(null, null, problem);
}

/// <summary>One vault as <c>POST /api/digidollar/vaults/by-owner</c> reports it (spec 015 contracts/vaults-by-owner.md).</summary>
public sealed record NodeVault(
    string MintTxid,
    int CollateralVout,
    long CollateralSats,
    long PrincipalCents,
    int Tier,
    int UnlockHeight,
    int? MintHeight,
    /// <summary><c>pending</c>, <c>open</c>, <c>unlockable</c>, <c>expired</c> or <c>redeemed</c>.</summary>
    string State,
    int BlocksToUnlock,
    string? RedeemTxid,
    int? RedeemHeight,
    string? PendingRedeemTxid,
    /// <summary>The mint block's time; null while unmined, or from a node API that doesn't give it.</summary>
    DateTimeOffset? MintTime = null,
    /// <summary>The oracle DGB price at the mint block, micro-USD (1,000,000 = $1.00); null when unknown.</summary>
    long? MintPriceMicroUsd = null,
    DateTimeOffset? RedeemTime = null,
    /// <summary>The oracle DGB price at the redeem block, micro-USD; null until redeemed, or when unknown.</summary>
    long? RedeemPriceMicroUsd = null);

/// <summary>The by-owner answer: the tip it was computed at and every key asked for (a key with no vaults has an empty list).</summary>
public sealed record VaultsByOwner(int Height, IReadOnlyDictionary<string, IReadOnlyList<NodeVault>> Vaults);

/// <summary>What one vault's redeem needs now (spec 015 contracts/vault-redeem-needs.md).</summary>
public sealed record RedeemNeeds(
    int Height,
    string MintTxid,
    int CollateralVout,
    long PrincipalCents,
    int UnlockHeight,
    int BlocksToUnlock,
    bool CanRedeem,
    /// <summary>When <see cref="CanRedeem"/> is false: <c>not_unlocked</c>, <c>redeemed</c>, <c>redeem_pending</c>,
    /// <c>not_mined</c> or <c>err_unavailable</c>.</summary>
    string? Reason,
    int? Health,
    bool ErrActive,
    int? ErrRatioBps,
    long? RequiredBurnCents,
    long? RequiredBurnPer10000);
