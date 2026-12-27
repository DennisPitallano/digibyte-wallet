using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Tests;

/// <summary>The one rule that decides what the public sees on the map, and the tables behind it (specs/048 data-model).</summary>
public class MapVisibilityTests
{
    private static readonly DateTime Now = new(2027, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private static MapListing Listing(string storeId, Action<MapListing>? change = null)
    {
        var listing = new MapListing { Id = $"lst_{Guid.NewGuid():N}"[..20], StoreId = storeId, MerchantId = "mer_x", Name = "Shop", Country = "DE", PublishedAt = Now };
        change?.Invoke(listing);
        return listing;
    }

    private static MapPlace Place(string status, DateTime? checkedAt) => new()
    {
        Id = $"plc_{Guid.NewGuid():N}"[..20], Name = "Cafe", Category = "food", Country = "DE", Address = "Street 1", Town = "Ulm",
        ProofUrl = "https://example.org", AcceptsDgb = true, Status = status, CheckedAt = checkedAt, Lat = 48.4, Lon = 10,
    };

    [Fact]
    public async Task Nothing_is_public_until_the_map_is_open_except_to_an_operator()
    {
        await using var factory = new PayFactory();
        var (_, storeId) = await factory.RegisterMerchant(factory.CreateClient());
        await factory.WithDb(async db =>
        {
            db.AddRange(Listing(storeId), Place(MapPlaceStatus.Approved, Now));
            await db.SaveChangesAsync();

            Assert.False(await MapVisibility.IsOpenAsync(db));
            Assert.Empty(await MapVisibility.Listings(db).ToListAsync());
            Assert.Empty(await MapVisibility.Places(db, Now).ToListAsync());
            Assert.Single(await MapVisibility.Listings(db, asOperator: true).ToListAsync());
            Assert.Single(await MapVisibility.Places(db, Now, asOperator: true).ToListAsync());

            var settings = new MapSettings { IsOpen = true };
            db.Add(settings);
            await db.SaveChangesAsync();
            Assert.True(await MapVisibility.IsOpenAsync(db));
            Assert.Single(await MapVisibility.Listings(db).ToListAsync());
            Assert.Single(await MapVisibility.Places(db, Now).ToListAsync());

            settings.IsOpen = false;
            await db.SaveChangesAsync();
            Assert.False(await MapVisibility.IsOpenAsync(db));
            Assert.Empty(await MapVisibility.Listings(db).ToListAsync());
        });
    }

    [Fact]
    public async Task Drafts_and_hidden_or_lapsed_listings_are_never_public()
    {
        await using var factory = new PayFactory();
        var (_, storeId) = await factory.RegisterMerchant(factory.CreateClient());
        await factory.WithDb(async db =>
        {
            db.Add(new MapSettings { IsOpen = true });
            var listing = Listing(storeId);
            db.Add(listing);
            await db.SaveChangesAsync();
            Assert.Single(await MapVisibility.Listings(db).ToListAsync());

            foreach (var (hide, show) in new (Action, Action)[]
            {
                (() => listing.PublishedAt = null, () => listing.PublishedAt = Now),
                (() => listing.HiddenAt = Now, () => listing.HiddenAt = null),
                (() => listing.LapsedAt = Now, () => listing.LapsedAt = null),
            })
            {
                hide();
                await db.SaveChangesAsync();
                Assert.Empty(await MapVisibility.Listings(db).ToListAsync());
                Assert.Empty(await MapVisibility.Listings(db, asOperator: true).ToListAsync());
                show();
                await db.SaveChangesAsync();
                Assert.Single(await MapVisibility.Listings(db).ToListAsync());
            }
        });
    }

    [Theory]
    [InlineData("sto_a", "mainnet", "xpub", null, true)]
    [InlineData("sto_a", "mainnet", null, "D123", true)]
    [InlineData("sto_a", "mainnet", null, null, false)]
    [InlineData("sto_a", "mainnet", "", "", false)]
    [InlineData("sto_a", "testnet", "xpub", null, false)]
    [InlineData("sto_demo_a", "mainnet", "xpub", null, false)]
    public async Task Only_a_mainnet_store_that_can_be_paid_is_public(string id, string network, string? xpub, string? address, bool expected)
    {
        var store = new PayStore { Id = id, MerchantId = "mer_x", Name = "Shop", Network = network, Xpub = xpub, ReceiveAddress = address };
        Assert.Equal(expected, MapVisibility.CanBePublic(store));

        await using var factory = new PayFactory();
        await factory.WithDb(async db =>
        {
            db.AddRange(store, Listing(id), new MapSettings { IsOpen = true });
            await db.SaveChangesAsync();
            Assert.Equal(expected, await MapVisibility.Listings(db).AnyAsync());
        });
    }

    [Fact]
    public async Task Places_need_approval_and_a_recent_check()
    {
        await using var factory = new PayFactory();
        await factory.WithDb(async db =>
        {
            db.AddRange(new MapSettings { IsOpen = true },
                Place(MapPlaceStatus.Waiting, Now), Place(MapPlaceStatus.Rejected, Now), Place(MapPlaceStatus.Removed, Now),
                Place(MapPlaceStatus.Replaced, Now), Place(MapPlaceStatus.Approved, null),
                Place(MapPlaceStatus.Approved, Now.AddDays(-30).AddMonths(-6).AddDays(-2)));
            await db.SaveChangesAsync();
            Assert.Empty(await MapVisibility.Places(db, Now).ToListAsync());

            db.Add(Place(MapPlaceStatus.Approved, Now.AddMonths(-6).AddDays(-28)));
            await db.SaveChangesAsync();
            Assert.Single(await MapVisibility.Places(db, Now).ToListAsync());
        });
    }

    [Fact]
    public async Task Deleting_a_store_deletes_its_listing()
    {
        await using var factory = new PayFactory();
        var (_, storeId) = await factory.RegisterMerchant(factory.CreateClient());
        await factory.WithDb(async db =>
        {
            db.Add(Listing(storeId, l => l.Address = "Private road 1"));
            await db.SaveChangesAsync();
        });
        await factory.WithDb(async db =>
        {
            db.Remove(await db.Stores.FirstAsync(s => s.Id == storeId));
            await db.SaveChangesAsync();
            Assert.Empty(await db.MapListings.ToListAsync());
        });
    }

    [Fact]
    public async Task One_listing_per_store_and_one_open_report_per_reason()
    {
        await using var factory = new PayFactory();
        var (_, storeId) = await factory.RegisterMerchant(factory.CreateClient());
        MapReport Report(DateTime? resolved = null) => new() { Id = $"rpt_{Guid.NewGuid():N}"[..20], TargetId = "lst_a", Reason = "closed", ResolvedAt = resolved };
        await factory.WithDb(async db =>
        {
            db.AddRange(Listing(storeId), Report(Now), Report(Now), Report());
            await db.SaveChangesAsync();
        });
        await factory.WithDb(async db =>
        {
            db.Add(Report());
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        });
        await factory.WithDb(async db =>
        {
            db.Add(Listing(storeId));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        });
    }

    [Fact]
    public async Task An_older_development_database_gets_the_new_tables()
    {
        var file = Path.Combine(Path.GetTempPath(), $"digipay-old-{Guid.NewGuid():N}.db");
        try
        {
            var options = new DbContextOptionsBuilder<DigiPayDbContext>().UseSqlite($"Data Source={file};Pooling=False").Options;
            await using (var db = new DigiPayDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                foreach (var table in new[] { "MapListings", "MapPlaces", "MapReports", "MapOperatorActions", "MapSettings" })
                    await db.Database.ExecuteSqlRawAsync($"DROP TABLE \"{table}\"");

                await MapSqliteTables.CreateMissingAsync(db);
                await MapSqliteTables.CreateMissingAsync(db); // a second start changes nothing

                db.AddRange(new MapSettings { IsOpen = true }, Place(MapPlaceStatus.Approved, Now), new MapReport { Id = "rpt_1", TargetId = "a", Reason = "closed" });
                await db.SaveChangesAsync();
                db.Add(new MapReport { Id = "rpt_2", TargetId = "a", Reason = "closed" });
                await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            }
        }
        finally { SqliteConnection.ClearAllPools(); File.Delete(file); }
    }
}
