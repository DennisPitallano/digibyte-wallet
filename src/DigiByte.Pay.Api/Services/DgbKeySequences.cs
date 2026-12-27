using System.Security.Cryptography;
using System.Text;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services;

/// <summary>Remembers and looks up how far a deleted account's xpub had been used (<see cref="DgbKeySequence"/>).</summary>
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

    /// <summary>The first index a store that is given <paramref name="xpub"/> may use: 0 unless a deleted account used the key.</summary>
    public static async Task<int> StartIndexAsync(DigiPayDbContext db, string xpub, string network)
    {
        var id = IdOf(xpub, network);
        return id is null ? 0 : await db.DgbKeySequences.AsNoTracking().Where(k => k.Id == id).Select(k => k.NextIndex).FirstOrDefaultAsync();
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
