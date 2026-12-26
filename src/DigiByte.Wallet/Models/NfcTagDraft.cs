namespace DigiByte.Wallet.Models;

/// <summary>
/// A personal NFC tag that was started and not finished (specs/047, data-model.md). At most one per wallet, so that
/// trying again uses the same address.
/// </summary>
public sealed class NfcTagDraft
{
    public required string Address { get; set; }
    /// <summary>Missing for a single-address wallet.</summary>
    public int? AddressIndex { get; set; }
    public decimal? AmountDgb { get; set; }
    public string? Name { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
