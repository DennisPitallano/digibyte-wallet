using System.Globalization;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Wallet.Models;

namespace DigiByte.Web.Services;

/// <summary>
/// The guide's sample mint for the real mint display components (spec 040 data-model "DemoMintDisplay"). Its only inputs are a
/// worked example and a culture: it holds no service, reads no wallet and never shows the person's balance. The quote never
/// expires; the player runs its ring down during the Review step.
/// </summary>
public sealed class DemoMintDisplay : IDdMintDisplay
{
    private readonly MintWorkedExample _example;

    public DemoMintDisplay(MintWorkedExample example, CultureInfo culture)
    {
        _example = example;
        Culture = culture;
        Quote = example.IsValid ? DigiDollarGuideMath.ToSampleQuote(example) : null;
        QuoteLeft = DigiDollarMintViewModel.QuoteLife;
    }

    public MintWorkedExample Example => _example;

    public bool Trial => false;

    public long? AvailableSats => null;

    public MintQuote? Quote { get; }

    /// <summary>Set by the demonstration as its Review step plays.</summary>
    public TimeSpan QuoteLeft { get; set; }

    public bool QuoteExpired => false;

    public bool WatchingOracle => false;

    public CultureInfo Culture { get; }

    public bool IsDemo => true;

    public long? EstimateCollateralSats(LockTier tier)
    {
        var ex = DigiDollarGuideMath.Mint(_example.AmountCents, tier.Index, _example.Health, _example.PriceMicroUsd);
        return ex.IsValid ? ex.WalletSats : null;
    }

    public bool EstimateShort(LockTier tier) => false;

    public DdCoverShare? CoverShare(LockTier tier) => null; // no balance, so no shares (spec 040 FR-008)

    public bool ArrivingCovers(LockTier tier) => false; // no wallet, so nothing on its way

    public string Dgb(long sats) => (sats / 100_000_000m).ToString("#,##0.##", Culture) + " DGB";

    /// <summary>The same sample at another lock period (the Lock step's tile picks, FR-009).</summary>
    public DemoMintDisplay AtTier(int tier) =>
        new(DigiDollarGuideMath.Mint(_example.AmountCents, tier, _example.Health, _example.PriceMicroUsd), Culture);

    /// <summary>The same sample at an amount the person typed (spec 042 FR-011): the lock, health and sample price are kept.</summary>
    public DemoMintDisplay AtAmount(long amountCents) =>
        new(DigiDollarGuideMath.Mint(amountCents, _example.Tier, _example.Health, _example.PriceMicroUsd), Culture);
}
