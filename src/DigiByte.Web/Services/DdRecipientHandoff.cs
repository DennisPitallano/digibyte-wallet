namespace DigiByte.Web.Services;

/// <summary>
/// Carries a scanned DigiDollar address from the menu's Scan to DigiDollar Send (specs/039-digidollar-shell-menu,
/// FR-010). In memory only and one-shot, like <see cref="PaymentHandoff"/>: the address is never stored and never put
/// in a URL, so a reload of Send starts empty. It holds the address alone; the person enters the amount.
/// </summary>
public sealed class DdRecipientHandoff
{
    private string? _waiting;

    /// <summary>Holds an address for DigiDollar Send, replacing any that was waiting.</summary>
    public void Set(string address) => _waiting = string.IsNullOrWhiteSpace(address) ? null : address;

    /// <summary>Returns the waiting address, or null, and clears it either way.</summary>
    public string? Take()
    {
        var address = _waiting;
        _waiting = null;
        return address;
    }
}
