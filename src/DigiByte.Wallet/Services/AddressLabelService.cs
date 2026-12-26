using System.Text.Json;
using DigiByte.Wallet.Storage;

namespace DigiByte.Wallet.Services;

/// <summary>
/// Manages user-defined labels for wallet addresses and external addresses.
/// Stored per-wallet in IndexedDB.
/// </summary>
public class AddressLabelService
{
    private readonly ISecureStorage _storage;
    private readonly Func<string, string> _nameForPurpose;
    private Dictionary<string, AddressLabel>? _cache;
    private string? _cachedWalletId;

    /// <param name="nameForPurpose">The name an address with a purpose gets when its own is cleared, in the wallet's language.</param>
    public AddressLabelService(ISecureStorage storage, Func<string, string>? nameForPurpose = null)
    {
        _storage = storage;
        _nameForPurpose = nameForPurpose ?? (_ => "NFC tag");
    }

    public static string StorageKey(string walletId) => $"address-labels:{walletId}";

    public async Task<Dictionary<string, AddressLabel>> GetAllAsync(string walletId)
    {
        if (_cache != null && _cachedWalletId == walletId) return _cache;
        var json = await _storage.GetAsync(StorageKey(walletId));
        _cache = json != null
            ? JsonSerializer.Deserialize<Dictionary<string, AddressLabel>>(json) ?? new()
            : new();
        _cachedWalletId = walletId;
        return _cache;
    }

    public async Task<string?> GetLabelAsync(string walletId, string address)
    {
        var labels = await GetAllAsync(walletId);
        return labels.TryGetValue(address, out var label) ? label.Label : null;
    }

    /// <summary>
    /// Names an address; an empty name removes it. An address with a purpose goes back to that purpose's name instead, so the
    /// wallet still knows it is a tag's (specs/047).
    /// </summary>
    public async Task SetLabelAsync(string walletId, string address, string label)
    {
        var labels = await GetAllAsync(walletId);
        if (string.IsNullOrWhiteSpace(label) && labels.GetValueOrDefault(address)?.Purpose is { } purpose)
            label = _nameForPurpose(purpose);
        if (string.IsNullOrWhiteSpace(label))
        {
            labels.Remove(address);
        }
        else
        {
            labels[address] = new AddressLabel
            {
                Label = label.Trim(),
                UpdatedAt = DateTime.UtcNow,
                Purpose = labels.GetValueOrDefault(address)?.Purpose,
            };
        }
        await SaveAsync(walletId, labels);
    }

    /// <summary>
    /// Records what the wallet uses an address for (specs/047). A name it already has is kept; without one it gets
    /// <paramref name="defaultLabel"/>. Clearing the name later keeps the purpose.
    /// </summary>
    public async Task MarkPurposeAsync(string walletId, string address, string purpose, string defaultLabel)
    {
        var labels = await GetAllAsync(walletId);
        if (labels.TryGetValue(address, out var existing))
        {
            if (existing.Purpose == purpose) return;
            existing.Purpose = purpose;
        }
        else
        {
            labels[address] = new AddressLabel { Label = defaultLabel, Purpose = purpose };
        }
        await SaveAsync(walletId, labels);
    }

    /// <summary>The same as an empty name in <see cref="SetLabelAsync"/>.</summary>
    public Task RemoveLabelAsync(string walletId, string address) => SetLabelAsync(walletId, address, "");

    public async Task<List<(string Address, string Label)>> SearchAsync(string walletId, string query)
    {
        var labels = await GetAllAsync(walletId);
        if (string.IsNullOrWhiteSpace(query))
            return labels.Select(kvp => (kvp.Key, kvp.Value.Label)).ToList();

        var q = query.ToLower();
        return labels
            .Where(kvp => kvp.Value.Label.ToLower().Contains(q) || kvp.Key.ToLower().Contains(q))
            .Select(kvp => (kvp.Key, kvp.Value.Label))
            .ToList();
    }

    private async Task SaveAsync(string walletId, Dictionary<string, AddressLabel> labels)
    {
        _cache = labels;
        _cachedWalletId = walletId;
        var json = JsonSerializer.Serialize(labels);
        await _storage.SetAsync(StorageKey(walletId), json);
    }
}

public class AddressLabel
{
    public required string Label { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>What the wallet uses the address for, or null: <see cref="NfcTag"/>. The text can be renamed or translated, so it can't tell.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Purpose { get; set; }

    /// <summary>The address of a personal NFC tag (specs/047).</summary>
    public const string NfcTag = "nfc-tag";
}
