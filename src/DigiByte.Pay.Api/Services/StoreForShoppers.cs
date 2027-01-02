using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services;

/// <summary>Who a shopper pays, as the checkout and the receipt say it.</summary>
public static class StoreForShoppers
{
    /// <summary>What the first store of a new account is called until its merchant names it.</summary>
    public const string UnnamedStore = "Default Store";

    /// <summary>The store's name. A store nobody has named yet says nothing to a shopper, so then it is the account's.</summary>
    public static string? NameOf(PayStore? store, PayMerchant? merchant) =>
        store is null || string.IsNullOrWhiteSpace(store.Name) || (store.Name == UnnamedStore && merchant is not null) ? merchant?.DisplayName : store.Name;

    /// <summary>The path of the store's logo on this API, only while everyone can see that logo on the merchant map.</summary>
    public static async Task<string?> LogoAsync(DigiPayDbContext db, string? storeId, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(storeId)) return null;
        var listings = MapVisibility.Listings(db).Where(l => l.StoreId == storeId);
        var id = await db.MapPictures.AsNoTracking()
            .Where(p => p.Kind == MapPicture.Logo && p.ApprovedAt != null && listings.Any(l => l.Id == p.ListingId))
            .Select(p => p.Id).FirstOrDefaultAsync(ct);
        return id is null ? null : $"/v1/pay/public/map/pictures/{id}";
    }
}
