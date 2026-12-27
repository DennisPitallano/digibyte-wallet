using System.Net;
using DigiByte.Crypto.Networks;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services;
using Microsoft.EntityFrameworkCore;
using NBitcoin;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;
using static DigiByte.Pay.Api.Tests.StorefrontCalls;
using static DigiByte.Pay.Api.Tests.StorefrontTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>Stores that use one DigiByte key at the same time share its addresses and never get the same one.</summary>
public class SharedXpubTests
{
    private sealed record Shop(HttpClient Client, string Key, string StoreId)
    {
        public async Task<string> Pay()
        {
            var response = await Create(Client, Key, new { storeId = StoreId, amount = 1m });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await Json(response)).GetProperty("address").GetString()!;
        }

        public async Task Receive(string key) =>
            Assert.Equal(HttpStatusCode.OK, (await PatchStore(Client, Key, StoreId, new { addressOrXpub = key })).StatusCode);

        public async Task<string> Donation() => (await Json(await Client.SendAsync(
            PayFactory.Authed(HttpMethod.Get, $"/v1/pay/stores/{StoreId}/donation-address", Key)))).GetProperty("address").GetString()!;
    }

    private static async Task<Shop> NewShop(PayFactory factory, string? xpub = null)
    {
        var client = factory.CreateClient();
        var (key, storeId) = await factory.RegisterMerchant(client);
        var shop = new Shop(client, key, storeId);
        if (xpub is not null) await shop.Receive(xpub);
        return shop;
    }

    private static async Task<Shop> SecondStore(Shop first, string xpub)
    {
        var response = await first.Client.SendAsync(PayFactory.Authed(HttpMethod.Post, "/v1/pay/stores", first.Key, new { name = "Second", network = "mainnet" }));
        var second = first with { StoreId = (await Json(response)).GetProperty("id").GetString()! };
        await second.Receive(xpub);
        return second;
    }

    /// <summary>What a database from before the shared counter holds: a number per store and nothing about the key.</summary>
    private static Task AsBefore(PayFactory factory, params (Shop Shop, int Next)[] stores) => factory.WithDb(async db =>
    {
        await db.DgbKeySequences.ExecuteDeleteAsync();
        foreach (var (shop, next) in stores)
            await db.Stores.Where(s => s.Id == shop.StoreId).ExecuteUpdateAsync(set => set
                .SetProperty(s => s.NextAddressIndex, next).SetProperty(s => s.DgbKeyId, (string?)null));
    });

    private static Task<int> CounterOf(PayFactory factory, string xpub) => Read(factory, db => DgbKeySequences.StartIndexAsync(db, xpub, "mainnet"));

    private static async Task<T> Read<T>(PayFactory factory, Func<DigiPayDbContext, Task<T>> read)
    {
        T value = default!;
        await factory.WithDb(async db => value = await read(db));
        return value;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_stores_with_one_key_never_get_the_same_address(bool sameMerchant)
    {
        using var factory = new PayFactory();
        var xpub = NewXpub();
        var a = await NewShop(factory, xpub);
        var b = sameMerchant ? await SecondStore(a, xpub) : await NewShop(factory, xpub);

        string[] given = [await a.Pay(), await b.Pay(), await b.Pay(), await a.Pay()];

        Assert.Equal(Enumerable.Range(0, 4).Select(i => AddressAt(xpub, i)), given);
    }

    [Fact]
    public async Task The_same_key_with_another_prefix_shares_the_counter()
    {
        using var factory = new PayFactory();
        var xpub = NewXpub();
        var a = await NewShop(factory, xpub);
        var b = await NewShop(factory, xpub);
        // Refused when entered today, but stores saved before the strict check can hold a tpub on mainnet.
        var tpub = ExtPubKey.Parse(xpub, DigiByteNetwork.Mainnet).ToString(DigiByteNetwork.Testnet);
        Assert.NotEqual(xpub, tpub);
        await factory.WithDb(db => db.Stores.Where(s => s.Id == b.StoreId).ExecuteUpdateAsync(set => set
            .SetProperty(s => s.Xpub, $" {tpub} ").SetProperty(s => s.DgbKeyId, (string?)null)));

        string[] given = [await a.Pay(), await b.Pay(), await a.Pay()];

        Assert.Equal(Enumerable.Range(0, 3).Select(i => AddressAt(xpub, i)), given);
    }

    [Fact]
    public async Task Payments_at_the_same_moment_in_several_stores_all_differ()
    {
        using var factory = new PayFactory();
        var xpub = NewXpub();
        var a = await NewShop(factory, xpub);
        Shop[] shops = [a, await SecondStore(a, xpub), await NewShop(factory, xpub)];

        var given = await Task.WhenAll(Enumerable.Range(0, 24).Select(i => shops[i % 3].Pay()));

        Assert.Equal(Enumerable.Range(0, 24).Select(i => AddressAt(xpub, i)).Order(), given.Order());
        Assert.Equal(24, await CounterOf(factory, xpub));
    }

    [Theory]
    [InlineData(5, 9, null, 9)]
    [InlineData(5, 9, 12, 12)]
    [InlineData(5, 9, 7, 9)]
    public async Task Existing_stores_go_on_after_the_highest_number_used(int first, int second, int? remembered, int expected)
    {
        using var factory = new PayFactory();
        var xpub = NewXpub();
        var a = await NewShop(factory, xpub);
        var b = await NewShop(factory, xpub);
        await AsBefore(factory, (a, first), (b, second));
        if (remembered is { } next)
            await factory.WithDb(async db =>
            {
                db.DgbKeySequences.Add(new DgbKeySequence { Id = DgbKeySequences.IdOf(xpub, "mainnet")!, NextIndex = next });
                await db.SaveChangesAsync();
            });

        // Twice, as every start of the API does.
        await factory.WithDb(db => DgbKeySequences.FillAsync(db));
        await factory.WithDb(db => DgbKeySequences.FillAsync(db));

        Assert.Equal(expected, await CounterOf(factory, xpub));
        Assert.Equal(AddressAt(xpub, expected), await a.Pay());
        Assert.Equal(AddressAt(xpub, expected + 1), await b.Pay());
    }

    /// <summary>A database file from before the key id existed. (Always SQLite: the settings here win over a test Postgres.)</summary>
    [Fact]
    public async Task Starting_on_an_older_database_moves_its_stores_over()
    {
        var path = Path.Combine(Path.GetTempPath(), $"digipay-test-{Guid.NewGuid():N}.db");
        PayFactory OnFile() => PayFactory.Create(settings: new Dictionary<string, string?> { ["DigiPay:DbPath"] = path, ["DigiPay:ConnectionString"] = "" });
        try
        {
            var xpub = NewXpub();
            Shop a, b;
            using (var before = OnFile())
            {
                a = await NewShop(before, xpub);
                b = await NewShop(before, xpub);
                await AsBefore(before, (a, 5), (b, 9));
                await before.WithDb(async db =>
                {
                    await db.Database.ExecuteSqlRawAsync("DROP INDEX \"IX_Stores_DgbKeyId\"");
                    await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Stores\" DROP COLUMN \"DgbKeyId\"");
                });
            }
            using var after = OnFile();
            var client = after.CreateClient();
            Assert.Equal(9, await CounterOf(after, xpub));
            Assert.Equal(DgbKeySequences.IdOf(xpub, "mainnet"), (await after.LoadStore(a.StoreId))!.DgbKeyId);
            Assert.Equal(AddressAt(xpub, 9), await (a with { Client = client }).Pay());
            Assert.Equal(AddressAt(xpub, 10), await (b with { Client = client }).Pay());
        }
        finally { File.Delete(path); }
    }

    /// <summary>While a new version starts, the old one still takes payments and counts in the store row only.</summary>
    [Fact]
    public async Task Addresses_the_old_version_gives_out_after_the_fill_are_not_given_out_again()
    {
        using var factory = new PayFactory();
        var xpub = NewXpub();
        var a = await NewShop(factory, xpub);
        var b = await NewShop(factory, xpub);
        await AsBefore(factory, (a, 2), (b, 3));
        await factory.WithDb(db => DgbKeySequences.FillAsync(db));
        await factory.WithDb(db => db.Stores.Where(s => s.Id == b.StoreId).ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAddressIndex, 6)));

        Assert.Equal(AddressAt(xpub, 6), await a.Pay());
        // Going back to the old version: each store's own number is past what that store gave out.
        Assert.Equal(7, (await factory.LoadStore(a.StoreId))!.NextAddressIndex);
    }

    [Fact]
    public async Task A_store_that_was_never_filled_does_not_start_over()
    {
        using var factory = new PayFactory();
        var xpub = NewXpub();
        var a = await NewShop(factory, xpub);
        await AsBefore(factory, (a, 4));

        Assert.Equal(AddressAt(xpub, 4), await a.Pay());
        Assert.Equal(DgbKeySequences.IdOf(xpub, "mainnet"), (await factory.LoadStore(a.StoreId))!.DgbKeyId);
    }

    [Fact]
    public async Task A_payment_that_read_the_old_key_leaves_the_new_keys_number_alone()
    {
        using var factory = new PayFactory();
        var (oldKey, newKey) = (NewXpub(), NewXpub());
        var a = await NewShop(factory, oldKey);
        for (var i = 0; i < 3; i++) await a.Pay();
        await factory.WithDb(async db =>
        {
            var read = await db.Stores.AsNoTracking().SingleAsync(s => s.Id == a.StoreId);
            await a.Receive(newKey);
            Assert.Equal(AddressAt(oldKey, 3), (await new StoreAddressAllocator(db).AllocateAsync(read)).Address);
        });

        Assert.Equal(AddressAt(newKey, 0), await a.Pay());
        await a.Receive(oldKey);
        Assert.Equal(AddressAt(oldKey, 4), await a.Pay());
    }

    [Fact]
    public async Task A_deleted_store_gives_out_nothing()
    {
        using var factory = new PayFactory();
        var a = await NewShop(factory, NewXpub());
        await factory.WithDb(async db =>
        {
            var read = await db.Stores.AsNoTracking().SingleAsync(s => s.Id == a.StoreId);
            await db.Stores.Where(s => s.Id == a.StoreId).ExecuteDeleteAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => new StoreAddressAllocator(db).AllocateAsync(read));
        });
    }

    [Fact]
    public async Task A_donation_address_shown_by_one_store_is_not_a_payment_address_in_another()
    {
        using var factory = new PayFactory();
        var xpub = NewXpub();
        var a = await NewShop(factory, xpub);
        var b = await NewShop(factory, xpub);

        Assert.Equal(AddressAt(xpub, 0), await a.Donation());
        Assert.Equal(AddressAt(xpub, 1), await b.Pay());
        Assert.Equal(AddressAt(xpub, 0), await a.Donation());
        Assert.Equal(AddressAt(xpub, 2), await a.Pay());
    }

    [Fact]
    public async Task Stores_with_a_single_address_keep_it_and_have_no_counter()
    {
        using var factory = new PayFactory();
        var a = await NewShop(factory);
        var address = (await factory.LoadStore(a.StoreId))!.ReceiveAddress;
        await factory.WithDb(db => DgbKeySequences.FillAsync(db));

        Assert.Equal(address, await a.Pay());
        Assert.Equal(address, await a.Pay());

        var store = (await factory.LoadStore(a.StoreId))!;
        Assert.Equal((0, null), (store.NextAddressIndex, store.DgbKeyId));
        Assert.False(await Read(factory, db => db.DgbKeySequences.AnyAsync()));
    }

    /// <summary>Two stores that gave out the same addresses before the counter was shared: a pay page must not do it again.</summary>
    [Fact]
    public async Task A_pay_page_does_not_reuse_an_address_another_store_gave_out()
    {
        using var factory = PageFactory();
        var (client, _, storeId, xpub) = await XpubStore(factory);
        var b = await NewShop(factory, xpub);
        await Seed(factory, storeId, xpub, StorefrontCheckoutService.UnusedRun);
        await Seed(factory, b.StoreId, xpub, 1); // index 0, the one that would be used again first

        var session = await Load(factory, await NewCheckout(client, storeId));

        Assert.Equal(AddressAt(xpub, 1), session.Address);
    }
}
