using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;
using static DigiByte.Pay.Api.Tests.StorefrontCalls;
using static DigiByte.Pay.Api.Tests.StorefrontTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>
/// Storefront checkouts stop offering DigiDollar when the store's DD key has a long run of unpaid addresses, so strangers
/// can't push later DD payments past where the merchant's wallet looks (specs/045 research R6).
/// </summary>
public class StorefrontDigiDollarCutoffTests
{
    private static PayFactory Factory() =>
        PageFactory(new Dictionary<string, string?> { [DigiByte.Pay.Api.Services.DdSurfacesGate.ConfigKey] = "true" });

    private static async Task<(HttpClient Client, string StoreId)> Store(PayFactory factory)
    {
        var (client, key, storeId) = await DdStore(factory);
        (await PatchStore(client, key, storeId, new { addressOrXpub = NewXpub(), payPageEnabled = true })).EnsureSuccessStatusCode();
        return (client, storeId);
    }

    /// <summary>Makes the store's DD key look as if it had handed out <paramref name="next"/> addresses.</summary>
    private static Task GivenOut(PayFactory factory, string storeId, int next, int? paidIndex = null) => factory.WithDb(async db =>
    {
        var store = await db.Stores.FirstAsync(s => s.Id == storeId);
        var sequence = await db.DdKeySequences.FirstOrDefaultAsync(k => k.Id == store.DdKeyId);
        if (sequence is null)
            db.DdKeySequences.Add(sequence = new DdKeySequence { Id = store.DdKeyId!, Network = "mainnet" });
        sequence.NextIndex = next;
        if (paidIndex is { } index)
            db.DdAddresses.Add(new DdAddress
            {
                Address = "DDpaid", DdKeyId = store.DdKeyId!, Index = index, Kind = DdAddress.KindPayment,
                StoreId = store.Id, FirstPaidAt = DateTime.UtcNow,
            });
        await db.SaveChangesAsync();
    });

    [Theory]
    [InlineData(399, null, true)]
    [InlineData(400, null, false)]
    [InlineData(650, null, false)]
    [InlineData(650, 300, true)] // 349 unpaid since the last paid one
    public async Task Digidollar_is_offered_only_while_the_unpaid_run_is_under_400(int next, int? paidIndex, bool offered)
    {
        using var factory = Factory();
        var (client, storeId) = await Store(factory);
        await GivenOut(factory, storeId, next, paidIndex);

        var session = await Load(factory, await NewCheckout(client, storeId));

        Assert.Equal(offered, session.BuyerChoice);
        Assert.Equal("DGB", session.Currency);
    }
}
