using DigiByte.Wallet.Models;

namespace DigiByte.Web.Services;

/// <summary>What the screen offers next to a message (spec 016 FR-044).</summary>
public enum DdNextAction
{
    None,

    /// <summary>Get a new quote and stay on Review.</summary>
    FreshPrice,

    /// <summary>Merge small coins on the Consolidate screen.</summary>
    Consolidate,

    /// <summary>Nothing to do but wait for the node; offer a retry.</summary>
    WaitForNode,

    /// <summary>Receive more DGB.</summary>
    GetMoreDgb,

    /// <summary>Go back and change the amount or the tier.</summary>
    ChangeAmount,

    /// <summary>The DGB covers this amount with a longer lock (<c>DigiDollarMintViewModel.CoveringTier</c>): offer to switch to it.</summary>
    UseLongerLock,
}

/// <summary>A message for the mint and redeem screens: a locale key, its arguments and the next action.</summary>
public sealed record DdNotice(string Key, object[] Args, DdNextAction Action)
{
    public DdNotice(string key, DdNextAction action = DdNextAction.None) : this(key, [], action) { }
}

/// <summary>Maps the mint service's answers to plain words and the next action (spec 016 FR-044). Pure, so it is tested alone.</summary>
public static class DdMintNotices
{
    public static DdNotice For(MintUnavailable cause) => cause.Kind switch
    {
        MintUnavailableKind.IndexBehind when cause.LagBlocks is int lag => new("dd.mint.err.indexBehind", [lag], DdNextAction.WaitForNode),
        MintUnavailableKind.IndexBehind => new("dd.mint.err.indexBehindNoLag", DdNextAction.WaitForNode),
        MintUnavailableKind.NodeSyncing => new("dd.mint.err.syncing", DdNextAction.WaitForNode),
        MintUnavailableKind.DigiDollarDisabled => new("dd.mint.err.disabled", DdNextAction.WaitForNode),
        MintUnavailableKind.NoNodeForNetwork => new("dd.mint.err.noNode", DdNextAction.None),
        MintUnavailableKind.OracleWaiting => new("dd.mint.err.oracleWaiting", DdNextAction.WaitForNode),
        _ => new("dd.mint.err.unreachable", DdNextAction.WaitForNode),
    };

    /// <summary>
    /// <see cref="For(MintUnavailable)"/> for the redeem screen: the same causes, worded for a redeem, so a node problem there
    /// never says that minting waits.
    /// </summary>
    public static DdNotice ForRedeem(MintUnavailable cause) => cause.Kind switch
    {
        MintUnavailableKind.IndexBehind when cause.LagBlocks is int lag => new("dd.redeem.err.indexBehind", [lag], DdNextAction.WaitForNode),
        MintUnavailableKind.IndexBehind => new("dd.redeem.err.indexBehindNoLag", DdNextAction.WaitForNode),
        MintUnavailableKind.NodeSyncing => new("dd.redeem.err.syncing", DdNextAction.WaitForNode),
        MintUnavailableKind.DigiDollarDisabled => new("dd.mint.err.disabled", DdNextAction.WaitForNode),
        MintUnavailableKind.NoNodeForNetwork => new("dd.redeem.err.noNode", DdNextAction.None),
        MintUnavailableKind.OracleWaiting => new("dd.redeem.err.oracleWaiting", DdNextAction.WaitForNode),
        _ => new("dd.redeem.err.unreachable", DdNextAction.WaitForNode),
    };

    /// <summary>
    /// Why a vault list is out of date, as one sentence the stale notes start with (FR-018): a node catching up or syncing is
    /// not "can't be reached". No cause read as unreachable.
    /// </summary>
    public static DdNotice StaleCause(MintUnavailable? cause) => cause?.Kind switch
    {
        MintUnavailableKind.IndexBehind when cause.LagBlocks is int lag => new("dd.stale.indexBehind", [lag], DdNextAction.WaitForNode),
        MintUnavailableKind.IndexBehind => new("dd.stale.indexBehindNoLag", DdNextAction.WaitForNode),
        MintUnavailableKind.NodeSyncing => new("dd.stale.syncing", DdNextAction.WaitForNode),
        MintUnavailableKind.DigiDollarDisabled => new("dd.stale.disabled", DdNextAction.WaitForNode),
        MintUnavailableKind.NoNodeForNetwork => new("dd.stale.noNode", DdNextAction.None),
        MintUnavailableKind.OracleWaiting => new("dd.stale.oracleWaiting", DdNextAction.WaitForNode),
        _ => new("dd.stale.unreachable", DdNextAction.WaitForNode),
    };

    /// <param name="dgb">Formats satoshis as DGB for the shortfall.</param>
    /// <param name="usd">Formats cents as dollars for the shortfall.</param>
    public static DdNotice For(MintRefusal refusal, Func<long, string> dgb, Func<long, string> usd) => refusal.Reason switch
    {
        MintRefusalReason.InsufficientDgb when refusal.ShortfallSats is long s =>
            new("dd.mint.err.insufficientDgb", [dgb(s)], DdNextAction.GetMoreDgb),
        MintRefusalReason.InsufficientDgb => new("dd.mint.err.insufficientDgbNoAmount", DdNextAction.GetMoreDgb),
        MintRefusalReason.AmountOutOfRange => new("dd.mint.err.amountRange", DdNextAction.ChangeAmount),
        MintRefusalReason.UnknownTier => new("dd.mint.err.tier", DdNextAction.ChangeAmount),
        MintRefusalReason.OwnerKeyGap => new("dd.mint.err.ownerKeyGap", DdNextAction.None),
        MintRefusalReason.WalletNotSupported => new("dd.mint.err.walletNotSupported", DdNextAction.None),
        MintRefusalReason.NotUnlocked => new("dd.redeem.err.notUnlocked", DdNextAction.None),
        MintRefusalReason.Redeemed => new("dd.redeem.err.redeemed", DdNextAction.None),
        MintRefusalReason.RedeemPending => new("dd.redeem.err.pending", DdNextAction.None),
        MintRefusalReason.NotMined => new("dd.redeem.err.notMined", DdNextAction.WaitForNode),
        MintRefusalReason.EmergencyRatioUnavailable => new("dd.redeem.err.ratio", DdNextAction.WaitForNode),
        MintRefusalReason.InsufficientDd when refusal.ShortfallCents is long c =>
            new("dd.redeem.err.insufficientDd", [usd(c)], DdNextAction.None),
        MintRefusalReason.InsufficientDd => new("dd.redeem.err.insufficientDdNoAmount", DdNextAction.None),
        MintRefusalReason.NoFeeCoins => new("dd.redeem.err.noFeeCoins", DdNextAction.GetMoreDgb),
        _ => new("dd.mint.err.refused", DdNextAction.None),
    };

    /// <summary>A mint that did not go out. Null for <see cref="MintResult.Minted"/>.</summary>
    public static DdNotice? For(MintResult result, Func<long, string> dgb, Func<long, string> usd) => result switch
    {
        MintResult.Minted => null,
        MintResult.QuoteExpired => new("dd.mint.err.quoteExpired", DdNextAction.FreshPrice),
        MintResult.MergeNeeded m => new("dd.mint.err.mergeNeeded", [m.CoinCount], DdNextAction.Consolidate),
        MintResult.Rejected => new("dd.mint.err.rejected", DdNextAction.FreshPrice),
        MintResult.Refused r => For(r.Refusal, dgb, usd),
        MintResult.Unavailable u => For(u.Cause),
        _ => new("dd.mint.err.refused", DdNextAction.None),
    };

    /// <summary>A quote that could not be given. Null for <see cref="QuoteResult.Quoted"/>.</summary>
    public static DdNotice? For(QuoteResult result, Func<long, string> dgb, Func<long, string> usd) => result switch
    {
        QuoteResult.Quoted => null,
        QuoteResult.NoQuote => new("dd.mint.err.noQuote", DdNextAction.FreshPrice),
        QuoteResult.Refused r => For(r.Refusal, dgb, usd),
        QuoteResult.Unavailable u => For(u.Cause),
        _ => new("dd.mint.err.refused", DdNextAction.None),
    };
}
