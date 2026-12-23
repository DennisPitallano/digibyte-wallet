using Microsoft.EntityFrameworkCore;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;
using static DigiByte.Pay.Api.Tests.StorefrontTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>specs/045 T006: payments on one xpub store never share an address, however many are created at once.</summary>
public class StoreAddressAllocatorTests
{
    [Fact]
    public async Task Concurrent_sessions_get_different_addresses()
    {
        using var factory = new PayFactory();
        var (client, key, storeId, _) = await XpubStore(factory, pageOn: false);

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Create(client, key, new { storeId, amount = 1m })));

        var addresses = new List<string>();
        foreach (var response in responses)
        {
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            addresses.Add((await Json(response)).GetProperty("address").GetString()!);
        }
        Assert.Equal(20, addresses.Distinct().Count());
        Assert.Equal(20, (await factory.LoadStore(storeId))!.NextAddressIndex);
        await factory.WithDb(async db =>
            Assert.Equal(Enumerable.Range(0, 20), await db.Sessions.Select(s => s.AddressIndex).OrderBy(i => i).ToListAsync()));
    }
}
