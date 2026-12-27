using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services;

/// <summary>
/// Gives out the next DGB receive address of an xpub store (specs/045 research R2). The index comes from the key's shared
/// <see cref="DgbKeySequence"/> with one atomic statement, as <see cref="DdAddressAllocator"/> does, so neither requests
/// arriving together nor stores with the same key ever share an address. The index is consumed at once: a failed save
/// afterwards leaves a gap, never a reuse.
/// </summary>
public sealed class StoreAddressAllocator(DigiPayDbContext db)
{
    public async Task<(int Index, string Address)> AllocateAsync(PayStore store, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(store.Xpub))
            throw new InvalidOperationException("The store has no xpub.");
        var (xpub, network) = (store.Xpub, store.Network);
        var keyId = DgbKeySequences.IdOf(xpub, network) ?? throw new InvalidOperationException("Invalid xpub.");

        await using var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        // The store first, then the counter: the order every other change uses. A store that is being deleted or given
        // another key makes this wait. It also sets the key id of a store the previous version saved.
        var found = await db.Stores.Where(s => s.Id == store.Id).ExecuteUpdateAsync(set => set
            .SetProperty(s => s.DgbKeyId, s => s.Xpub == xpub && s.Network == network ? keyId : s.DgbKeyId), ct);
        if (found == 0) throw new InvalidOperationException("The store no longer exists.");

        var index = await DgbKeySequences.TakeAsync(db, keyId, ct);

        // Not when the store has another key by now: its number belongs to that one.
        await db.Stores.Where(s => s.Id == store.Id && s.DgbKeyId == keyId && s.NextAddressIndex <= index)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAddressIndex, index + 1), ct);
        if (own is not null) await own.CommitAsync(ct);
        return (index, MerchantAddressService.DeriveAddress(xpub, network, index));
    }
}
