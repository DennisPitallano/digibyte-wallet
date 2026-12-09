using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services.DigiDollarMint;

/// <summary>
/// What a vault's locked DGB was worth at the mint block's oracle price, and what it is worth at the end price: today's for
/// a vault still holding DGB, the redeem block's once redeemed. Only the DGB moves: the DigiDollar it issued stays the same
/// in dollars, so this is the collateral's change, not the owner's profit.
/// </summary>
public sealed record VaultWorth(long AtMintCents, long MintPriceMicroUsd, long? EndCents, long? EndPriceMicroUsd, bool AtRedeem)
{
    /// <summary>Under half a percent either way reads as no change.</summary>
    public const decimal FlatPercent = 0.5m;

    public long? ChangeCents => EndCents - AtMintCents;

    /// <summary>The price's change since the mint, in percent (the DGB is the same amount, so the worth moves with it).</summary>
    public decimal? ChangePercent => EndPriceMicroUsd is long end ? (end - MintPriceMicroUsd) * 100m / MintPriceMicroUsd : null;

    /// <summary>+1 up, −1 down, 0 flat; null without an end price.</summary>
    public int? Direction => ChangePercent is decimal p ? Math.Abs(p) < FlatPercent ? 0 : Math.Sign(p) : null;

    /// <summary>
    /// The worth of <paramref name="v"/>, or null when its mint price is unknown (unmined, or a node API that doesn't give
    /// it). <paramref name="priceNowMicroUsd"/> is today's price; a redeemed vault uses its own redeem price instead.
    /// </summary>
    public static VaultWorth? Of(Vault v, long? priceNowMicroUsd)
    {
        if (v.MintPriceMicroUsd is not (long mint and > 0)) return null;
        var redeemed = v.State == VaultState.Redeemed;
        var end = redeemed ? v.RedeemPriceMicroUsd : priceNowMicroUsd;
        if (end is <= 0) end = null;
        return new VaultWorth(
            DigiDollarFormat.DgbValueCents(v.CollateralSats, mint), mint,
            end is long e ? DigiDollarFormat.DgbValueCents(v.CollateralSats, e) : null, end, redeemed);
    }
}
