using System.Globalization;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services.DigiDollarMint;

namespace DigiByte.Web.Services;

/// <summary>Which redeem figures moved when the node's requirement changed between review and confirm (spec 016 FR-046).</summary>
[Flags]
public enum RedeemChange
{
    None = 0,
    Burn = 1,
    Fee = 2,
    Collateral = 4,
    DdChange = 8,
}

/// <summary>
/// Redeem one vault (spec 016 US10): prepare, review, confirm, and the plain-language answer for anything that stops it.
/// A changed requirement returns to the review with the moved figures flagged; the user slides again.
/// </summary>
public sealed class DigiDollarRedeemViewModel(IDigiDollarMintService mint)
{
    public event Action? Changed;

    public VaultKey? Vault { get; private set; }

    public PreparedRedeem? Prepared { get; private set; }

    public RedeemChange ChangedFigures { get; private set; }

    public bool Preparing { get; private set; }

    public bool Sending { get; private set; }

    public DdNotice? Notice { get; private set; }

    /// <summary>DigiDollar short of the requirement, when that is why the redeem cannot go ahead.</summary>
    public long? ShortfallCents { get; private set; }

    public PendingRedeem? Sent { get; private set; }

    public CultureInfo Culture { get; set; } = CultureInfo.InvariantCulture;

    public async Task PrepareAsync(VaultKey vault, CancellationToken ct = default)
    {
        Vault = vault;
        Prepared = null;
        Sent = null;
        ChangedFigures = RedeemChange.None;
        ShortfallCents = null;
        Notice = null;
        Preparing = true;
        Changed?.Invoke();
        try
        {
            switch (await mint.PrepareRedeemAsync(vault, ct))
            {
                case RedeemPrepResult.Prepared p:
                    Prepared = p.Redeem;
                    break;
                case RedeemPrepResult.Refused r:
                    if (r.Refusal.Reason == MintRefusalReason.InsufficientDd) ShortfallCents = r.Refusal.ShortfallCents;
                    Notice = DdMintNotices.For(r.Refusal, Dgb, Usd);
                    break;
                case RedeemPrepResult.Unavailable u:
                    Notice = DdMintNotices.ForRedeem(u.Cause);
                    break;
            }
        }
        finally
        {
            Preparing = false;
            Changed?.Invoke();
        }
    }

    /// <summary>Sign and send. True when it went out; a changed requirement leaves the new figures on review.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        if (Prepared is not { } prepared || Sending) return false;
        Sending = true;
        Notice = null;
        Changed?.Invoke();
        try
        {
            switch (await mint.RedeemAsync(prepared, ct))
            {
                case RedeemResult.Sent s:
                    Sent = s.Redeem;
                    ChangedFigures = RedeemChange.None;
                    return true;
                case RedeemResult.RequirementChanged c:
                    ChangedFigures = Diff(prepared, c.Redeem);
                    Prepared = c.Redeem;
                    Notice = new DdNotice("dd.redeem.changed", DdNextAction.None);
                    return false;
                case RedeemResult.Rejected:
                    Notice = new DdNotice("dd.redeem.err.rejected", DdNextAction.None);
                    return false;
                case RedeemResult.Refused r:
                    if (r.Refusal.Reason == MintRefusalReason.InsufficientDd) ShortfallCents = r.Refusal.ShortfallCents;
                    Notice = DdMintNotices.For(r.Refusal, Dgb, Usd);
                    return false;
                case RedeemResult.Unavailable u:
                    Notice = DdMintNotices.ForRedeem(u.Cause);
                    return false;
                default:
                    return false;
            }
        }
        finally
        {
            Sending = false;
            Changed?.Invoke();
        }
    }

    public static RedeemChange Diff(PreparedRedeem before, PreparedRedeem after) =>
        (before.BurnCents != after.BurnCents ? RedeemChange.Burn : 0)
        | (before.FeeSats != after.FeeSats ? RedeemChange.Fee : 0)
        | (before.CollateralReturnSats != after.CollateralReturnSats ? RedeemChange.Collateral : 0)
        | (before.DdChangeCents != after.DdChangeCents ? RedeemChange.DdChange : 0);

    /// <summary>The extra DigiDollar an emergency redeem takes over the principal, and that as a percentage of it.</summary>
    public static (long ExtraCents, decimal Percent) EmergencyExtra(PreparedRedeem p, long principalCents)
    {
        var extra = Math.Max(0, p.RequiredBurnCents - principalCents);
        return (extra, principalCents == 0 ? 0 : Math.Round(extra * 100m / principalCents, 1));
    }

    public string Dgb(long sats) => (sats / 100_000_000m).ToString("#,##0.##", Culture) + " DGB";

    public string Usd(long cents) => "$" + (cents / 100m).ToString("#,##0.00", Culture);
}
