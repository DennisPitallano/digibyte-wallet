using System.Security.Cryptography;
using System.Text;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services;

/// <summary>Remembers and looks up how far an xpub had been used (<see cref="DgbKeySequence"/>).</summary>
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

    /// <summary>Keeps the highest index for each key. Runs inside the caller's transaction.</summary>
    public static async Task RememberAsync(DigiPayDbContext db, IEnumerable<PayStore> stores, CancellationToken ct)
    {
        var used = stores.Where(s => !string.IsNullOrEmpty(s.Xpub) && s.NextAddressIndex > 0)
            .Select(s => (Id: IdOf(s.Xpub!, s.Network), s.NextAddressIndex))
            .Where(x => x.Id is not null)
            .GroupBy(x => x.Id!, x => x.NextAddressIndex);
        foreach (var key in used)
        {
            var next = key.Max();
            // One statement, so that two accounts with the same key deleted together can't lower or lose the number.
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "DgbKeySequences" ("Id", "NextIndex") VALUES ({key.Key}, {next})
                ON CONFLICT ("Id") DO UPDATE SET "NextIndex" = excluded."NextIndex"
                WHERE excluded."NextIndex" > "DgbKeySequences"."NextIndex"
                """, ct);
        }
    }
}
