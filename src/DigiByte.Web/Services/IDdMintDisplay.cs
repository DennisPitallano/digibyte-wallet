using System.Globalization;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Wallet.Models;

namespace DigiByte.Web.Services;

/// <summary>
/// What the mint display components read (spec 040 contracts/mint-display.md): <c>DdTierPicker</c>, <c>DdQuoteRing</c> and
/// <c>DdMintPricing</c>. The real <see cref="DigiDollarMintViewModel"/> implements it unchanged; the guide's
/// <see cref="DemoMintDisplay"/> implements it with sample data and no services, so the demonstration shows the real screens.
/// </summary>
public interface IDdMintDisplay
{
    bool Trial { get; }

    /// <summary>Confirmed DGB free to mint with; always null in a demonstration (it never shows the person's balance).</summary>
    long? AvailableSats { get; }

    MintQuote? Quote { get; }

    TimeSpan QuoteLeft { get; }

    bool QuoteExpired { get; }

    bool WatchingOracle { get; }

    CultureInfo Culture { get; }

    /// <summary>True for the guide's sample: the pricing shows "Sample price" instead of the live oracle card.</summary>
    bool IsDemo { get; }

    long? EstimateCollateralSats(LockTier tier);

    bool EstimateShort(LockTier tier);

    /// <summary>How close the DGB is to a tile it doesn't cover (spec 043); always null in a demonstration.</summary>
    DdCoverShare? CoverShare(LockTier tier);

    /// <summary>A short tile the DGB on its way would cover: "Arriving" (spec 044 FR-004a); always false in a demonstration.</summary>
    bool ArrivingCovers(LockTier tier);

    string Dgb(long sats);
}
