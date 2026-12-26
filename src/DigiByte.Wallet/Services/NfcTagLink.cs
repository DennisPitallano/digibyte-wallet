using System.Globalization;
using DigiByte.Wallet.Models;
using NBitcoin;

namespace DigiByte.Wallet.Services;

/// <summary>What a personal NFC tag asks for: one address, with an optional fixed amount and an optional public name.</summary>
public sealed record NfcTag(string Address, decimal? AmountDgb, string? Name);

/// <summary>
/// The link a personal tag holds (specs/047, contracts/tag-content.md): this wallet's payment link, with no message,
/// price lock or return address.
/// </summary>
public static class NfcTagLink
{
    public const int MaxNameLength = 60;
    private const int MaxNameUnits = 256; // what PaymentLink reads back
    private const decimal MaxAmount = 21_000_000_000m;

    /// <summary>The link, or null when it must not be offered: no secure site, or it would not read back the same.</summary>
    public static string? TryCreate(Uri walletBase, Network network, NfcTag tag)
    {
        if (!CanUseSite(walletBase)) return null;
        if (tag.AmountDgb is { } amount && !IsValidAmount(amount)) return null;
        if (!IsValidName(tag.Name)) return null;

        var link = PaymentLink.Create(walletBase, new PaymentRequest { Id = "tag", Address = tag.Address, AmountDgb = tag.AmountDgb, Label = tag.Name });
        return PaymentLink.TryRead(link, walletBase, network, out var read)
            && read == new PaymentLinkData(tag.Address, tag.AmountDgb, tag.Name, null) ? link : null;
    }

    /// <summary>Whether links to this site may go on a tag, the rule nfc.js applies too: https, or localhost while developing.</summary>
    public static bool CanUseSite(Uri walletBase) =>
        walletBase.Scheme == Uri.UriSchemeHttps || (walletBase.Scheme == Uri.UriSchemeHttp && walletBase.Host == "localhost");

    public static bool IsValidAmount(decimal amount) =>
        amount > 0 && amount < MaxAmount && decimal.Round(amount, 8) == amount;

    /// <summary>The name as the tag holds it: trimmed, without control characters; null when nothing is left.</summary>
    public static string? CleanName(string? name)
    {
        var clean = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>Characters as the person sees them: an emoji is one.</summary>
    public static int NameLength(string? name) => name is null ? 0 : new StringInfo(name).LengthInTextElements;

    public static bool IsValidName(string? name) =>
        name is null || (name.Length <= MaxNameUnits && NameLength(name) <= MaxNameLength);
}
