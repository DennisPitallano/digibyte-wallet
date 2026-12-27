using System.Net;
using System.Text.Json;
using DigiByte.Crypto.Networks;
using DigiByte.Pay.Api.Auth;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services;
using Microsoft.EntityFrameworkCore;
using NBitcoin;

namespace DigiByte.Pay.Api.Tests;

/// <summary>A merchant deleting their own account: who may, what stops it, what goes and what stays.</summary>
public class AccountDeletionTests
{
    private const string Url = "/v1/pay/me/delete";

    private static string Xpub(string words = TestDdKeys.Words) => new Mnemonic(words, Wordlist.English).DeriveExtKey()
        .Derive(new KeyPath("m/84'/20'/0'")).Neuter().ToString(DigiByteNetwork.Mainnet);

    private static PaySession Payment(MapAccount who, PaySessionStatus status, Action<PaySession>? change = null)
    {
        var s = new PaySession
        {
            Id = $"ses_{Guid.NewGuid():N}"[..20], MerchantId = who.Id, StoreId = who.StoreId, AddressIndex = 0,
            Address = PayFactory.NewAddress(), AmountSatoshis = 100, ExpiresAt = DateTime.UtcNow.AddMinutes(30), Status = status,
        };
        change?.Invoke(s);
        return s;
    }

    private static Task<(HttpStatusCode Status, JsonElement Body, string Text)> Delete(MapTestHost host, MapAccount who, string confirm = "Test Shop") =>
        host.Send(HttpMethod.Post, Url, who.Token, new { confirm });

    /// <summary>One row of every kind for <paramref name="who"/>, among them leftovers of a store deleted earlier.</summary>
    private static async Task Fill(MapTestHost host, MapAccount who, string ddWords)
    {
        await TestDdKeys.GiveKey(host.Client, who.ApiKey, who.StoreId, ddWords);
        Assert.Equal(HttpStatusCode.OK, (await host.Put(who, MapTestHost.Listing())).Status);
        var listing = (await host.Row(who)).Id;
        var tag = who.Id[^8..];
        await host.Factory.WithDb(async db =>
        {
            var paid = Payment(who, PaySessionStatus.Confirmed);
            db.Sessions.Add(paid);
            db.Sessions.Add(Payment(who, PaySessionStatus.Expired, s => s.ExpiresAt = DateTime.UtcNow.AddHours(-1)));
            db.SessionOptions.Add(new PaySessionOption { SessionId = paid.Id, Currency = "DGB", Address = paid.Address, AmountSatoshis = 100 });
            db.IdempotencyRecords.Add(new IdempotencyRecord { Id = $"idem_{tag}", MerchantId = who.Id, Key = "k", SessionId = paid.Id });
            db.WebhookDeliveries.Add(new WebhookDelivery { Id = $"wdel_{tag}", StoreId = who.StoreId, SessionId = paid.Id, EventName = "session.paid", Url = "https://shop.example" });
            db.WebhookDeliveries.Add(new WebhookDelivery { Id = $"wdel_old{tag}", StoreId = $"sto_old{tag}", EventName = "webhook.test", Url = "https://shop.example" });
            db.AuditEvents.Add(new AuditEvent { Id = $"aud_{tag}", MerchantId = who.Id, ActorType = "session", Action = "store.delete", TargetType = "Store", TargetId = $"sto_old{tag}" });
            db.PosPairings.Add(new PayPosPairing
            {
                Id = $"pair_{tag}", CodeHash = $"hash{tag}", MerchantId = who.Id, StoreId = who.StoreId, StoreName = "s", MerchantName = "m",
                DeviceLabel = "Till", KeyPrefix = $"dgp_{tag}", ExpiresAt = DateTime.UtcNow.AddMinutes(5),
            });
            db.DdAddresses.Add(new DdAddress
            {
                Address = TestDdKeys.Address(6, words: ddWords), DdKeyId = TestDdKeys.KeyId(words: ddWords), Index = 6, Kind = DdAddress.KindPayment,
                StoreId = who.StoreId, SessionId = paid.Id, FirstPaidAt = DateTime.UtcNow,
            });
            (await db.DdKeySequences.FirstAsync(k => k.Id == TestDdKeys.KeyId("mainnet", ddWords))).NextIndex = 9;
            db.MapReports.Add(new MapReport { Id = $"rpt_{tag}", TargetId = listing, Reason = "closed" });
            db.MapOperatorActions.Add(new MapOperatorAction { Id = $"act_{tag}", OperatorMerchantId = "mer_op", Action = "hide", TargetId = listing, TargetMerchantId = who.Id, Reason = "fake" });
            await db.SaveChangesAsync();
        });
    }

    /// <summary>Rows per table that belong to the merchant, found through every column that can name them.</summary>
    private static async Task<Dictionary<string, int>> Rows(MapTestHost host, MapAccount who, string listing)
    {
        var tag = who.Id[^8..];
        string[] stores = [who.StoreId, $"sto_old{tag}"];
        var found = new Dictionary<string, int>();
        await host.Factory.WithDb(async db =>
        {
            found["merchants"] = await db.Merchants.CountAsync(m => m.Id == who.Id);
            found["stores"] = await db.Stores.CountAsync(s => s.MerchantId == who.Id);
            found["sessions"] = await db.Sessions.CountAsync(s => s.MerchantId == who.Id);
            found["options"] = await db.SessionOptions.CountAsync(o => db.Sessions.Any(s => s.Id == o.SessionId && s.MerchantId == who.Id));
            found["idempotency"] = await db.IdempotencyRecords.CountAsync(r => r.MerchantId == who.Id);
            found["deliveries"] = await db.WebhookDeliveries.CountAsync(d => stores.Contains(d.StoreId));
            found["audit"] = await db.AuditEvents.CountAsync(a => a.MerchantId == who.Id);
            found["pairings"] = await db.PosPairings.CountAsync(p => p.MerchantId == who.Id);
            found["keys"] = await db.ApiKeys.CountAsync(k => k.MerchantId == who.Id);
            found["signins"] = await db.MerchantSessions.CountAsync(s => s.MerchantId == who.Id);
            found["dd"] = await db.DdAddresses.CountAsync(a => stores.Contains(a.StoreId));
            found["listings"] = await db.MapListings.CountAsync(l => l.MerchantId == who.Id);
            found["reports"] = await db.MapReports.CountAsync(r => r.TargetId == listing);
        });
        return found;
    }

    [Fact]
    public async Task Everything_of_the_merchant_goes_and_nothing_of_anyone_else()
    {
        await using var host = new MapTestHost();
        var leaving = await host.Merchant();
        var staying = await host.Merchant();
        await Fill(host, leaving, TestDdKeys.Words);
        await Fill(host, staying, TestDdKeys.OtherWords);
        var (leavingListing, stayingListing) = ((await host.Row(leaving)).Id, (await host.Row(staying)).Id);
        var before = await Rows(host, staying, stayingListing);
        Assert.All(before, kv => Assert.True(kv.Value > 0, kv.Key));
        Assert.All(await Rows(host, leaving, leavingListing), kv => Assert.True(kv.Value > 0, kv.Key));

        Assert.Equal(HttpStatusCode.NoContent, (await Delete(host, leaving)).Status);

        Assert.All(await Rows(host, leaving, leavingListing), kv => Assert.True(kv.Value == 0, kv.Key));
        Assert.Equal(before, await Rows(host, staying, stayingListing));
        await host.Factory.WithDb(async db =>
        {
            Assert.Equal(0, await db.SessionOptions.CountAsync(o => !db.Sessions.Any(s => s.Id == o.SessionId)));
            Assert.Equal("fake", (await db.MapOperatorActions.SingleAsync(a => a.TargetMerchantId == leaving.Id)).Reason);
        });
        // The sign-in and the API key are dead at once.
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/v1/pay/me", leaving.Token)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Get, "/v1/pay/me", leaving.ApiKey)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Get, $"/v1/pay/public/stores/{leaving.StoreId}/pay-page", null)).Status);
    }

    /// <summary>A new table that names a merchant, store or payment must be added to the deletion, and then here.</summary>
    [Fact]
    public async Task Every_table_that_names_a_merchant_store_or_payment_is_known_to_the_deletion()
    {
        await using var host = new MapTestHost();
        await host.Factory.WithDb(db =>
        {
            string[] names = ["MerchantId", "StoreId", "SessionId", "TargetMerchantId", "OperatorMerchantId"];
            var tables = db.Model.GetEntityTypes().Where(e => e.GetProperties().Any(p => names.Contains(p.Name))).Select(e => e.ClrType.Name).Order();
            Assert.Equal(["AuditEvent", "DdAddress", "IdempotencyRecord", "MapListing", "MapOperatorAction", "MerchantSession", "PayApiKey",
                "PayPosPairing", "PaySession", "PaySessionOption", "PayStore", "WebhookDelivery"], tables);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Only_a_digi_id_sign_in_may_ask_or_delete()
    {
        await using var host = new MapTestHost();
        var who = await host.Merchant();
        var (prefix, secret, hash) = MerchantAuthenticator.GenerateApiKey();
        var (oldPrefix, oldSecret, oldHash) = MerchantAuthenticator.GenerateApiKey();
        await host.Factory.WithDb(async db =>
        {
            db.ApiKeys.Add(new PayApiKey { Id = "key_till", MerchantId = who.Id, Prefix = prefix, Hash = hash, Kind = ApiKeyKind.Pos, StoreId = who.StoreId });
            db.ApiKeys.Add(new PayApiKey { Id = "key_oldtill", MerchantId = who.Id, Prefix = oldPrefix, Hash = oldHash, Kind = ApiKeyKind.Pos });
            await db.SaveChangesAsync();
        });
        foreach (var key in new[] { who.ApiKey, $"{prefix}_{secret}", $"{oldPrefix}_{oldSecret}" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Post, Url, key, new { confirm = "Test Shop" })).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Get, "/v1/pay/me/deletion", key)).Status);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Post, Url, null, new { confirm = "Test Shop" })).Status);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, "/v1/pay/me", who.Token)).Status);
    }

    [Theory]
    [InlineData("Test Shop", "", false)]
    [InlineData("Test Shop", "Other Shop", false)]
    [InlineData("Test Shop", " test shop ", true)]
    // The name a new account gets ends in a character that few keyboards have.
    [InlineData("Merchant DJ7w9qXY…", "Merchant DJ7w9qXY", true)]
    [InlineData("…", "delete", true)]
    public async Task The_account_name_must_be_typed(string name, string typed, bool deletes)
    {
        await using var host = new MapTestHost();
        var who = await host.Merchant();
        await host.Factory.WithDb(db => db.Merchants.Where(m => m.Id == who.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.DisplayName, name)));

        Assert.Equal(deletes ? HttpStatusCode.NoContent : HttpStatusCode.BadRequest, (await Delete(host, who, typed)).Status);

        await host.Factory.WithDb(async db => Assert.Equal(!deletes, await db.Merchants.AnyAsync(m => m.Id == who.Id)));
    }

    [Theory]
    [InlineData(PaySessionStatus.Pending, 30, false, true)]
    [InlineData(PaySessionStatus.Pending, -1, false, false)]
    [InlineData(PaySessionStatus.Seen, -60, false, true)]
    [InlineData(PaySessionStatus.Paid, -60, false, true)]
    [InlineData(PaySessionStatus.Paid, -60, true, false)]
    [InlineData(PaySessionStatus.Confirmed, -60, false, false)]
    [InlineData(PaySessionStatus.Expired, -60, false, false)]
    [InlineData(PaySessionStatus.Underpaid, -60, false, false)]
    public async Task Payments_in_progress_stop_it(PaySessionStatus status, int minutesLeft, bool simulated, bool stops)
    {
        await using var host = new MapTestHost();
        var who = await host.Merchant();
        var payment = Payment(who, status, s => { s.ExpiresAt = DateTime.UtcNow.AddMinutes(minutesLeft); s.Simulated = simulated; });
        await host.Factory.WithDb(async db => { db.Sessions.Add(payment); await db.SaveChangesAsync(); });

        var preview = (await host.Send(HttpMethod.Get, "/v1/pay/me/deletion", who.Token)).Body;
        Assert.Equal(stops ? 1 : 0, preview.GetProperty("openCount").GetInt32());
        if (stops) Assert.Equal(payment.Id, preview.GetProperty("open")[0].GetProperty("id").GetString());
        Assert.Equal(status == PaySessionStatus.Expired ? 1 : 0, preview.GetProperty("watchedCount").GetInt32());

        var (code, body, _) = await Delete(host, who);
        Assert.Equal(stops ? HttpStatusCode.Conflict : HttpStatusCode.NoContent, code);
        if (stops) Assert.Equal("payments_in_progress", body.GetProperty("error").GetString());
        await host.Factory.WithDb(async db => Assert.Equal(stops, await db.Sessions.AnyAsync(s => s.Id == payment.Id)));
    }

    [Fact]
    public async Task A_failure_halfway_deletes_nothing()
    {
        await using var host = new MapTestHost();
        var who = await host.Merchant();
        await Fill(host, who, TestDdKeys.Words);
        var listing = (await host.Row(who)).Id;
        var before = await Rows(host, who, listing);
        await host.Factory.WithDb(db => db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER stop BEFORE DELETE ON \"Merchants\" BEGIN SELECT RAISE(ABORT, 'no'); END"));

        try { Assert.Equal(HttpStatusCode.InternalServerError, (await Delete(host, who)).Status); }
        catch (Exception ex) when (ex is not Xunit.Sdk.XunitException) { /* the test server passes the exception on */ }

        Assert.Equal(before, await Rows(host, who, listing));
        await host.Factory.WithDb(async db => Assert.Null((await db.DdKeySequences.SingleAsync(k => k.Id == TestDdKeys.KeyId())).LastPaidIndex));
    }

    [Fact]
    public async Task A_used_digidollar_address_is_never_given_out_again()
    {
        await using var host = new MapTestHost();
        var who = await host.Merchant();
        await Fill(host, who, TestDdKeys.Words); // next index 9, index 6 paid
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(host, who)).Status);

        var back = await host.Merchant();
        await TestDdKeys.GiveKey(host.Client, back.ApiKey, back.StoreId);
        await host.Factory.WithDb(async db =>
        {
            var store = await db.Stores.SingleAsync(s => s.Id == back.StoreId);
            Assert.Equal(TestDdKeys.Address(9), await new DdAddressAllocator(db).AllocateAsync(store, DdAddress.KindPayment, null));
            // 7, 8 and 9 were given out since the last paid one: the long-unpaid warning doesn't start over at 10.
            Assert.Equal(3, (await Endpoints.MerchantMeEndpoints.DdUnpaidRunsAsync(db, [store.DdKeyId])).Single().Value);
        });
    }

    [Fact]
    public async Task A_used_digibyte_address_is_never_given_out_again()
    {
        await using var host = new MapTestHost();
        var who = await host.Merchant();
        async Task GiveXpub(MapAccount a) => Assert.Equal(HttpStatusCode.OK,
            (await host.Send(HttpMethod.Patch, $"/v1/pay/stores/{a.StoreId}", a.Token, new { addressOrXpub = Xpub() })).Status);
        async Task<string> Take(MapAccount a)
        {
            var address = "";
            await host.Factory.WithDb(async db => address = (await new StoreAddressAllocator(db).AllocateAsync(await db.Stores.SingleAsync(s => s.Id == a.StoreId))).Address);
            return address;
        }
        await GiveXpub(who);
        var used = new[] { await Take(who), await Take(who), await Take(who) };
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(host, who)).Status);

        // Back through the dashboard, and through registration with an SDK: both go on where the key stopped.
        var back = await host.Merchant();
        await GiveXpub(back);
        var fourth = await Take(back);
        Assert.DoesNotContain(fourth, used);
        Assert.Equal(MerchantAddressService.DeriveAddress(Xpub(), "mainnet", 3), fourth);

        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Post, "/v1/pay/merchants", null,
            new { displayName = "Sdk", addressOrXpub = Xpub(), network = "mainnet" })).Status);
        await host.Factory.WithDb(async db =>
        {
            Assert.Equal(4, (await db.Stores.SingleAsync(s => s.Name == "Sdk")).NextAddressIndex); // 3 went to the store above
            Assert.DoesNotContain(Xpub(), (await db.DgbKeySequences.SingleAsync()).Id);
        });

        // A store on the same key that used less never lowers the number.
        await host.Factory.WithDb(async db =>
        {
            var less = await db.Stores.SingleAsync(s => s.Id == back.StoreId);
            less.NextAddressIndex = 1;
            await DgbKeySequences.RememberAsync(db, [less], default);
            Assert.Equal(4, await DgbKeySequences.StartIndexAsync(db, Xpub(), "mainnet"));
            Assert.Equal(0, await DgbKeySequences.StartIndexAsync(db, Xpub(TestDdKeys.OtherWords), "mainnet"));
        });
    }

    [Theory]
    [InlineData("same key again")]
    [InlineData("cleared")]
    [InlineData("other key")]
    [InlineData("single address")]
    [InlineData("store deleted")]
    public async Task A_store_that_loses_its_key_never_makes_it_start_over(string how)
    {
        await using var host = new MapTestHost();
        var who = await host.Merchant();
        async Task<HttpStatusCode> Receive(string storeId, string key) =>
            (await host.Send(HttpMethod.Patch, $"/v1/pay/stores/{storeId}", who.Token, new { addressOrXpub = key })).Status;
        async Task<string> Pay(string storeId) => (await host.Send(HttpMethod.Post, "/v1/pay/sessions", who.Token, new { storeId, amount = 1 }))
            .Body.GetProperty("address").GetString()!;
        static string At(int i) => MerchantAddressService.DeriveAddress(Xpub(), "mainnet", i);
        var second = (await host.Send(HttpMethod.Post, "/v1/pay/stores", who.Token, new { name = "Second", network = "mainnet" })).Body.GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.OK, await Receive(second, Xpub()));
        Assert.Equal(At(0), await Pay(second));
        Assert.Equal(At(1), await Pay(second));

        var store = second;
        switch (how)
        {
            case "cleared": Assert.Equal(HttpStatusCode.OK, await Receive(second, "")); break;
            case "single address": Assert.Equal(HttpStatusCode.OK, await Receive(second, PayFactory.NewAddress())); break;
            case "other key":
                Assert.Equal(HttpStatusCode.OK, await Receive(second, Xpub(TestDdKeys.OtherWords)));
                Assert.Equal(MerchantAddressService.DeriveAddress(Xpub(TestDdKeys.OtherWords), "mainnet", 0), await Pay(second));
                break;
            case "store deleted":
                Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Delete, $"/v1/pay/stores/{second}", who.Token)).Status);
                store = who.StoreId;
                break;
        }

        Assert.Equal(HttpStatusCode.OK, await Receive(store, Xpub()));
        Assert.Equal(At(2), await Pay(store));
        Assert.Equal(At(3), await Pay(store));
    }

    [Fact]
    public async Task Rows_written_just_after_the_deletion_go_in_the_second_pass()
    {
        await using var host = new MapTestHost();
        var who = await host.Merchant();
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(host, who)).Status);
        await host.Factory.WithDb(async db =>
        {
            db.Sessions.Add(Payment(who, PaySessionStatus.Pending));
            db.AuditEvents.Add(new AuditEvent { Id = "aud_late", MerchantId = who.Id, ActorType = "session", Action = "x", TargetType = "Store", TargetId = who.StoreId });
            db.WebhookDeliveries.Add(new WebhookDelivery { Id = "wdel_late", StoreId = who.StoreId, EventName = "session.paid", Url = "https://shop.example" });
            await db.SaveChangesAsync();
            await AccountDeletion.EraseAsync(db, who.Id, [who.StoreId], default);
            Assert.False(await db.Sessions.AnyAsync() || await db.WebhookDeliveries.AnyAsync() || await db.AuditEvents.AnyAsync(a => a.MerchantId == who.Id));
        });
    }

    [Fact]
    public async Task An_export_holds_every_payment_not_just_the_newest_25()
    {
        await using var host = new MapTestHost();
        var who = await host.Merchant();
        await host.Factory.WithDb(async db =>
        {
            for (var i = 0; i < 30; i++) db.Sessions.Add(Payment(who, PaySessionStatus.Confirmed));
            await db.SaveChangesAsync();
        });
        static int Lines(string csv) => csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        Assert.Equal(31, Lines((await host.Send(HttpMethod.Get, "/v1/pay/sessions?format=csv", who.Token)).Text));
        Assert.Equal(6, Lines((await host.Send(HttpMethod.Get, "/v1/pay/sessions?format=csv&skip=25", who.Token)).Text));
        Assert.Equal(25, (await host.Send(HttpMethod.Get, "/v1/pay/sessions", who.Token)).Body.GetProperty("take").GetInt32());
    }
}
