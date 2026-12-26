using DigiByte.Crypto.Addresses;
using DigiByte.Wallet.Services;

namespace DigiByte.Web.Services;

/// <summary>What the scan panel does with a value it was given.</summary>
public enum HandOffOutcome
{
    /// <summary>Nothing usable: empty, or only white space and quotes.</summary>
    Nothing,
    /// <summary>More than <see cref="PastedCode.MaxLength"/> characters; kept in the field to be corrected.</summary>
    TooLong,
    /// <summary>A recovery phrase or private key in the menu's panel: cleared at once and never used (FR-027).</summary>
    SecretCleared,
    /// <summary>Text the menu cannot open: kept in the field with a message (User Story 1, scenario 6).</summary>
    Unknown,
    /// <summary>Hand <see cref="HandOffDecision.Value"/> to the page that opened the panel.</summary>
    HandOver,
    /// <summary>A store's page on the official DigiPay site: show the site and offer to open it (spec 047, FR-024).</summary>
    StoreLink,
    /// <summary>A payment for another DigiByte network: nothing is opened or filled in (spec 047, FR-023).</summary>
    WrongNetwork,
}

/// <summary>
/// What the menu's scanner and Send add to the rules (spec 047). Other pages pass none and behave as before.
/// </summary>
/// <param name="Network">The network the wallet is on now.</param>
/// <param name="DigiPayUrl">The official DigiPay site (<c>MerchantDashboardUrl</c>).</param>
/// <param name="FromTag">The value came from an NFC tag: a stranger may have written it, so nothing but a code the page
/// can use is handed on, and unknown text is not kept.</param>
public sealed record PaymentScan(NBitcoin.Network Network, string? DigiPayUrl, bool FromTag = false);

/// <summary>The panel's decision. <see cref="Value"/> is the text to hand over or keep in the field.</summary>
public sealed record HandOffDecision(HandOffOutcome Outcome, string? Value);

/// <summary>
/// The scan panel's rules (specs/030-desktop-paste-scan), kept out of the component so they can be tested. The same
/// rules apply whether the value was pasted, typed, read from a picture, from the camera or from a shared screen.
/// </summary>
public static class ScanHandOff
{
    /// <param name="raw">The value as it arrived.</param>
    /// <param name="fromMenu">True for the menu's Paste / Scan, which routes the value itself.</param>
    /// <param name="keepOpenIfUnknown">True for typed, pasted and picture values; false for the camera, whose
    /// unknown codes the menu reports as it always has.</param>
    /// <param name="appBaseUri">This wallet's own address, to recognise its payment links.</param>
    /// <param name="digiDollarNetwork">The network, when the menu is in DigiDollar mode: a DigiDollar address for it is
    /// then a code the menu opens (specs/039-digidollar-shell-menu, FR-010). Null everywhere else.</param>
    /// <param name="payments">For the menu and Send: the store link, network and tag rules (specs/047-nfc-tags).</param>
    public static HandOffDecision Decide(string? raw, bool fromMenu, bool keepOpenIfUnknown, string appBaseUri,
        string? digiDollarNetwork = null, PaymentScan? payments = null)
    {
        var value = PastedCode.Clean(raw);
        if (value is null)
            return PastedCode.IsTooLong(raw) ? new(HandOffOutcome.TooLong, raw) : new(HandOffOutcome.Nothing, null);

        var fromTag = payments is { FromTag: true };
        if ((fromMenu || fromTag) && PastedCode.LooksSecret(value)) return new(HandOffOutcome.SecretCleared, null);

        if (payments is not null)
        {
            if (DigiPayStoreLink.TryRead(value, payments.DigiPayUrl, out var store)) return new(HandOffOutcome.StoreLink, store.AbsoluteUri);
            var isPayment = ScanRouter.TryPayment(value, appBaseUri, out var payment);
            if (isPayment && !AddressValidator.IsValid(payment.Address, payments.Network)) return new(HandOffOutcome.WrongNetwork, fromTag ? null : value);
            // Send can use a payment and nothing else; the menu's own check below knows every other code.
            if (fromTag && !fromMenu && !isPayment) return new(HandOffOutcome.Unknown, null);
        }

        if (fromMenu)
        {
            if (keepOpenIfUnknown && ScanRouter.Route(value, appBaseUri).Kind == ScanTarget.Unknown
                && !(digiDollarNetwork is not null && ScanRouter.TryDigiDollarAddress(value, digiDollarNetwork, out _)))
                return new(HandOffOutcome.Unknown, fromTag ? null : value);
            return new(HandOffOutcome.HandOver, value);
        }

        // On a page's own scan button, this wallet's payment link becomes the digibyte: request it carries, without
        // its note, so every page that reads requests accepts it and no note reaches Send's on-chain memo (FR-011a).
        if (ScanRouter.TryOwnPaymentLink(value, appBaseUri, out var link))
            return new(HandOffOutcome.HandOver, link.ToBip21(includeNote: false));

        return new(HandOffOutcome.HandOver, value);
    }

    /// <summary>
    /// The message for a code nothing opens, and its argument. In DigiDollar mode it names DigiDollar addresses too, and a
    /// DigiDollar address for another network says so instead of "can't open" (specs/039-digidollar-shell-menu).
    /// </summary>
    public static (string Key, string? Arg) UnknownMessage(string? value, string? digiDollarNetwork)
    {
        if (digiDollarNetwork is null) return ("scan.unknown", null);
        var text = ScanRouter.DigiDollarAddressText(value);
        return DigiByte.Crypto.Addresses.DigiDollarAddressValidator.DetectNetwork(text) is { } network
               && !network.Equals(digiDollarNetwork, StringComparison.OrdinalIgnoreCase)
            ? ("scan.dd_other_network", digiDollarNetwork)
            : ("scan.unknown_dd", null);
    }
}
