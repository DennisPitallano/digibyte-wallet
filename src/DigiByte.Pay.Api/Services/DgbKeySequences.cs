using System.Security.Cryptography;
using System.Text;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services;

/// <summary>Counts how far each xpub has been used, for all stores that use it (<see cref="DgbKeySequence"/>).</summary>
public static class DgbKeySequences
{
    /// <summary>The key's id, or null when it can't be read.</summary>
    public static string? IdOf(string xpub, string network)
    {
        var key = HdKeyDerivation.ParseXpub(xpub, MerchantAddressService.ResolveNetwork(network));
        if (key is null) return null;
        var text = $"{network.ToLowerInvariant()}:{key.PubKey.ToHex()}:{Convert.ToHexString(key.ChainCode)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    /// <summary>The first index a store that is given <paramref name="xpub"/> may use: 0 unless a store used the key before.</summary>
    public static async Task<int> StartIndexAsync(DigiPayDbContext db, string xpub, string network)
    {
        var id = IdOf(xpub, network);
        return id is null ? 0 : await db.DgbKeySequences.AsNoTracking().Where(k => k.Id == id).Select(k => k.NextIndex).FirstOrDefaultAsync();
    }

    /// <summary>
    /// Remembers the saved key of a store that is about to lose it. Runs inside the caller's transaction and locks the store
    /// first, so a payment being created at the same time has either been counted or waits until the change is saved.
    /// </summary>
    public static async Task RetireAsync(DigiPayDbContext db, string storeId, CancellationToken ct = default)
    {
        await db.Stores.Where(s => s.Id == storeId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAddressIndex, s => s.NextAddressIndex), ct);
        await RememberAsync(db, await db.Stores.AsNoTracking().Where(s => s.Id == storeId).ToListAsync(ct), ct);
    }

    /// <summary>
    /// Takes the key's next index with one atomic statement, which also creates a missing counter. It never goes below what
    /// a store with this key counted for itself: during a deployment the previous version still takes payments, and it
    /// only knows the number in the store row.
    /// </summary>
    public static async Task<int> TakeAsync(DigiPayDbContext db, string keyId, CancellationToken ct = default) =>
        (await db.Database.SqlQuery<int>($"""
            INSERT INTO "DgbKeySequences" ("Id", "NextIndex")
            VALUES ({keyId}, 1 + COALESCE((SELECT MAX("NextAddressIndex") FROM "Stores" WHERE "DgbKeyId" = {keyId}), 0))
            ON CONFLICT ("Id") DO UPDATE SET "NextIndex" = CASE
                WHEN "DgbKeySequences"."NextIndex" >= excluded."NextIndex" THEN "DgbKeySequences"."NextIndex" + 1
                ELSE excluded."NextIndex" END
            RETURNING "NextIndex" - 1 AS "Value"
            """).ToListAsync(ct)).Single();

    /// <summary>
    /// Gives every xpub store its key id and raises each key's counter to the highest number among its stores. The id is a
    /// hash a migration can't compute, so this runs at every start. That also covers stores a previous version saved.
    /// </summary>
    public static async Task FillAsync(DigiPayDbContext db, CancellationToken ct = default)
    {
        var stores = await db.Stores.AsNoTracking().Where(s => s.Xpub != null && s.Xpub != "").ToListAsync(ct);
        foreach (var store in stores)
        {
            var id = IdOf(store.Xpub!, store.Network);
            if (id is null || id == store.DgbKeyId) continue;
            await db.Stores.Where(s => s.Id == store.Id && s.Xpub == store.Xpub && s.Network == store.Network)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.DgbKeyId, id), ct);
        }
        await RememberAsync(db, stores, ct);
    }

    /// <summary>Keeps payments off index 0, which is about to be shown as the donation address.</summary>
    public static async Task ReserveFirstAsync(DigiPayDbContext db, PayStore store, CancellationToken ct = default)
    {
        if (IdOf(store.Xpub!, store.Network) is { } id) await RaiseAsync(db, id, 1, ct);
        await db.Stores.Where(s => s.Id == store.Id && s.NextAddressIndex == 0)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAddressIndex, 1), ct);
    }

    /// <summary>Keeps the highest index for each key. Runs inside the caller's transaction.</summary>
    public static async Task RememberAsync(DigiPayDbContext db, IEnumerable<PayStore> stores, CancellationToken ct)
    {
        var used = stores.Where(s => !string.IsNullOrEmpty(s.Xpub) && s.NextAddressIndex > 0)
            .Select(s => (Id: IdOf(s.Xpub!, s.Network), s.NextAddressIndex))
            .Where(x => x.Id is not null)
            .GroupBy(x => x.Id!, x => x.NextAddressIndex)
            .OrderBy(k => k.Key, StringComparer.Ordinal); // the same order everywhere, so two callers can't block each other
        foreach (var key in used) await RaiseAsync(db, key.Key, key.Max(), ct);
    }

    /// <summary>One statement, so that two callers with the same key can't lower or lose the number.</summary>
    private static Task RaiseAsync(DigiPayDbContext db, string keyId, int next, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO "DgbKeySequences" ("Id", "NextIndex") VALUES ({keyId}, {next})
            ON CONFLICT ("Id") DO UPDATE SET "NextIndex" = excluded."NextIndex"
            WHERE excluded."NextIndex" > "DgbKeySequences"."NextIndex"
            """, ct);
}
