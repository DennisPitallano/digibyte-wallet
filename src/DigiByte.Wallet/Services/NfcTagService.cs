using System.Text.Json;
using DigiByte.Crypto.Addresses;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Storage;
using NBitcoin;

namespace DigiByte.Wallet.Services;

/// <summary>
/// The address behind a personal NFC tag (specs/047, FR-016 to FR-016b). A new tag gets an address of its own; until it
/// is finished it is kept as the wallet's one draft, so trying again never uses up another address.
/// </summary>
public class NfcTagService(ISecureStorage storage, IRequestAddressSource addresses, AddressLabelService labels)
{
    public static string DraftKey(string walletId) => $"nfc-tag-draft:{walletId}";

    /// <summary>The unfinished tag, to fill the form again, or null.</summary>
    public async Task<NfcTag?> GetDraftAsync(string walletId, Network network) =>
        await LoadAsync(walletId, network) is { } draft ? new NfcTag(draft.Address, draft.AmountDgb, draft.Name) : null;

    /// <summary>
    /// The tag to write: the unfinished one with these details, or a new one on its own address, saved and labelled
    /// before it is returned. A single-address wallet uses that address, only with <paramref name="agreedToShareAddress"/>.
    /// </summary>
    /// <param name="defaultLabel">The address's label for a tag name, in the wallet's language.</param>
    /// <exception cref="ReceiveAddressException">No address can be given out; for a single-address wallet, not agreed yet.</exception>
    public async Task<NfcTag> PrepareAsync(string walletId, Network network, decimal? amountDgb, string? name,
        Func<string?, string> defaultLabel, bool agreedToShareAddress = false)
    {
        name = Checked(amountDgb, name);
        var draft = await LoadAsync(walletId, network);
        var previousLabel = draft is null ? null : defaultLabel(draft.Name);

        if (draft is null)
        {
            try
            {
                var (index, address) = await addresses.HandOutRequestAddressAsync();
                draft = new NfcTagDraft { Address = address, AddressIndex = index };
            }
            catch (ReceiveAddressException ex) when (ex.Reason == ReceiveAddressFailure.SingleAddress && agreedToShareAddress)
            {
                draft = new NfcTagDraft { Address = await addresses.GetReceivingAddressAsync() };
            }
        }
        else if (draft.AddressIndex is null && !agreedToShareAddress)
            throw new ReceiveAddressException(ReceiveAddressFailure.SingleAddress, "This wallet has a single address.");

        draft.AmountDgb = amountDgb;
        draft.Name = name;
        await storage.SetAsync(DraftKey(walletId), JsonSerializer.Serialize(draft));

        // Our own default text follows the tag's name; a name the person chose stays.
        if (previousLabel is not null && await labels.GetLabelAsync(walletId, draft.Address) == previousLabel)
            await labels.SetLabelAsync(walletId, draft.Address, defaultLabel(name));
        await labels.MarkPurposeAsync(walletId, draft.Address, AddressLabel.NfcTag, defaultLabel(name));
        return new NfcTag(draft.Address, amountDgb, name);
    }

    /// <summary>The same address again, for a tag that was lost or replaced. Uses no address and keeps no draft.</summary>
    public async Task<NfcTag> ReplaceAsync(string walletId, Network network, string address, decimal? amountDgb, string? name)
    {
        name = Checked(amountDgb, name);
        if (!await IsTagAddressAsync(walletId, address) || !AddressValidator.IsValid(address, network))
            throw new InvalidOperationException("Not a tag's address.");
        return new NfcTag(address, amountDgb, name);
    }

    public async Task<bool> IsTagAddressAsync(string walletId, string address) =>
        (await labels.GetAllAsync(walletId)).TryGetValue(address, out var label) && label.Purpose == AddressLabel.NfcTag;

    /// <summary>The tag was written and checked, or its link copied: the next tag gets a new address.</summary>
    public async Task CompleteAsync(string walletId, string address)
    {
        if (await ReadAsync(walletId) is { } draft && draft.Address == address)
            await storage.RemoveAsync(DraftKey(walletId));
    }

    private static string? Checked(decimal? amountDgb, string? name)
    {
        if (amountDgb is { } amount && !NfcTagLink.IsValidAmount(amount)) throw new ArgumentException("Not an amount a tag can ask for.", nameof(amountDgb));
        name = NfcTagLink.CleanName(name);
        if (!NfcTagLink.IsValidName(name)) throw new ArgumentException("The name is too long for a tag.", nameof(name));
        return name;
    }

    private async Task<NfcTagDraft?> LoadAsync(string walletId, Network network) =>
        await ReadAsync(walletId) is { } draft && AddressValidator.IsValid(draft.Address, network) ? draft : null;

    private async Task<NfcTagDraft?> ReadAsync(string walletId)
    {
        if (await storage.GetAsync(DraftKey(walletId)) is not { } json) return null;
        try { return JsonSerializer.Deserialize<NfcTagDraft>(json); }
        catch (JsonException) { return null; }
    }
}
