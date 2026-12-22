using System.Text.Json;
using DigiByte.Crypto.Networks;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;
using NBitcoin;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>
/// A fixed-address store gives every payment the same address, so one transaction must settle at most one payment, and
/// never one created after the money was sent.
/// </summary>
public class InvoiceMonitorSharedAddressTests
{
    private const long Coin = 100_000_000;

    private static async Task<(PayFactory Factory, HttpClient Client, string Key, string StoreId)> FixedStore()
    {
        var factory = Factory();
        var client = factory.CreateClient();
        var (key, storeId) = await factory.RegisterMerchant(client);
        return (factory, client, key, storeId);
    }

    private static async Task<(string Id, string Address)> NewSession(HttpClient client, string key, string storeId, decimal dgb = 100m)
    {
        var response = await Create(client, key, new { storeId, amount = dgb });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var body = await Json(response);
        return (body.GetProperty("id").GetString()!, body.GetProperty("address").GetString()!);
    }

    private static Task Change(PayFactory factory, string id, Action<PaySession> change) => factory.WithDb(async db =>
    {
        change(await db.Sessions.FirstAsync(x => x.Id == id));
        await db.SaveChangesAsync();
    });

    [Fact]
    public async Task A_payment_made_before_the_session_was_created_does_not_pay_it()
    {
        var (factory, client, key, storeId) = await FixedStore();
        using var _f = factory;
        var (_, address) = await NewSession(client, key, storeId);
        // Sent to the store's address yesterday: a donation, or a sale DigiPay no longer watches.
        factory.Chain.Pay(address, 100 * Coin, confirmations: 6, at: DateTime.UtcNow.AddDays(-1));
        var (id, _) = await NewSession(client, key, storeId);

        await Tick(factory);

        var s = await Load(factory, id);
        Assert.Equal(PaySessionStatus.Pending, s.Status);
        Assert.Null(s.PaidTxid);
    }

    [Fact]
    public async Task A_transaction_that_paid_one_session_does_not_pay_the_next()
    {
        var (factory, client, key, storeId) = await FixedStore();
        using var _f = factory;
        var (first, address) = await NewSession(client, key, storeId);
        var txid = factory.Chain.Pay(address, 100 * Coin, confirmations: 6);
        await Tick(factory);
        var (second, _) = await NewSession(client, key, storeId);

        await Tick(factory);

        Assert.Equal(txid, (await Load(factory, first)).PaidTxid);
        Assert.Equal(PaySessionStatus.Pending, (await Load(factory, second)).Status);
    }

    [Fact]
    public async Task One_payment_settles_only_one_of_two_open_sessions()
    {
        var (factory, client, key, storeId) = await FixedStore();
        using var _f = factory;
        var (first, address) = await NewSession(client, key, storeId);
        var (second, _) = await NewSession(client, key, storeId);
        factory.Chain.Pay(address, 100 * Coin, confirmations: 6);

        await Tick(factory);
        await Tick(factory);

        Assert.Equal(PaySessionStatus.Confirmed, (await Load(factory, first)).Status);
        Assert.Equal(PaySessionStatus.Pending, (await Load(factory, second)).Status);
    }

    [Fact]
    public async Task A_payment_goes_to_the_session_whose_amount_it_matches()
    {
        var (factory, client, key, storeId) = await FixedStore();
        using var _f = factory;
        var (big, address) = await NewSession(client, key, storeId, 500m);
        var (small, _) = await NewSession(client, key, storeId, 100m);
        factory.Chain.Pay(address, 100 * Coin, confirmations: 6);

        await Tick(factory);

        Assert.Equal(PaySessionStatus.Pending, (await Load(factory, big)).Status);
        Assert.Equal(PaySessionStatus.Confirmed, (await Load(factory, small)).Status);
    }

    [Fact]
    public async Task A_session_keeps_its_own_transaction_when_a_newer_one_arrives()
    {
        var (factory, client, key, storeId) = await FixedStore();
        using var _f = factory;
        var (id, address) = await NewSession(client, key, storeId);
        var mine = factory.Chain.Pay(address, 100 * Coin, confirmations: 1);
        await Tick(factory);
        factory.Chain.Pay(address, 100 * Coin);

        await Tick(factory);

        var s = await Load(factory, id);
        Assert.Equal(mine, s.PaidTxid);
        Assert.Equal(PaySessionStatus.Paid, s.Status);
    }

    [Fact]
    public async Task A_late_payment_goes_to_the_open_session_and_otherwise_rescues_the_expired_one()
    {
        var (factory, client, key, storeId) = await FixedStore();
        using var _f = factory;
        var (old, address) = await NewSession(client, key, storeId);
        await Change(factory, old, s => s.ExpiresAt = DateTime.UtcNow.AddMinutes(-1));
        await Tick(factory);
        var (open, _) = await NewSession(client, key, storeId);

        factory.Chain.Pay(address, 100 * Coin, confirmations: 6);
        await Tick(factory);

        Assert.Equal(PaySessionStatus.Confirmed, (await Load(factory, open)).Status);
        Assert.Equal(PaySessionStatus.Expired, (await Load(factory, old)).Status);

        factory.Chain.Pay(address, 100 * Coin, confirmations: 6);
        await Tick(factory);

        Assert.Equal(PaySessionStatus.Confirmed, (await Load(factory, old)).Status);
    }

    [Fact]
    public async Task An_xpub_store_session_is_still_paid()
    {
        var (factory, client, key, storeId) = await FixedStore();
        using var _f = factory;
        var xpub = new Mnemonic(Wordlist.English, WordCount.Twelve).DeriveExtKey().Neuter().ToString(DigiByteNetwork.Mainnet);
        (await client.SendAsync(PayFactory.Authed(HttpMethod.Patch, $"/v1/pay/stores/{storeId}", key, new { addressOrXpub = xpub })))
            .EnsureSuccessStatusCode();
        var (id, address) = await NewSession(client, key, storeId);
        var (other, otherAddress) = await NewSession(client, key, storeId);
        Assert.NotEqual(address, otherAddress);
        factory.Chain.Pay(address, 100 * Coin, confirmations: 6);

        await Tick(factory);

        Assert.Equal(PaySessionStatus.Confirmed, (await Load(factory, id)).Status);
        Assert.Equal(PaySessionStatus.Pending, (await Load(factory, other)).Status);
    }

    [Fact]
    public async Task An_earlier_payment_does_not_lock_a_buyer_choice_session()
    {
        var factory = Factory();
        using var _f = factory;
        var (client, key, storeId) = await DdStore(factory);
        var first = await CreateChoice(client, key, storeId);
        factory.Chain.Pay(first.GetProperty("address").GetString()!, 2500 * Coin, confirmations: 6);
        await Tick(factory);
        var second = (await CreateChoice(client, key, storeId)).GetProperty("id").GetString()!;

        await Tick(factory);

        var s = await Load(factory, second);
        Assert.Null(s.LockedAt);
        Assert.Equal(PaySessionStatus.Pending, s.Status);
    }

    [Fact]
    public async Task Another_sessions_payment_is_not_an_extra_payment()
    {
        var factory = Factory();
        using var _f = factory;
        var (client, key, storeId) = await DdStore(factory);
        var choice = await CreateChoice(client, key, storeId);
        var id = choice.GetProperty("id").GetString()!;
        var dd = Address(await Json(await PickDd(client, id)));
        factory.DdExplorer.Pay(dd, 2500, confirmations: 6);
        await Tick(factory);

        // A plain DGB sale at the same till, for a different amount than the DD session's DGB option.
        var (plain, address) = await NewSession(client, key, storeId, 100m);
        factory.Chain.Pay(address, 100 * Coin, confirmations: 6);
        await Tick(factory);
        await Tick(factory);

        Assert.Null((await Load(factory, id)).ExtraCurrency);
        Assert.Equal(PaySessionStatus.Confirmed, (await Load(factory, plain)).Status);
    }

    [Fact]
    public async Task A_double_payment_on_a_shared_address_is_recorded_on_one_session_only()
    {
        var factory = Factory();
        using var _f = factory;
        var (client, key, storeId) = await DdStore(factory);
        var ids = new List<string>();
        var dgb = "";
        for (var i = 0; i < 2; i++)
        {
            var choice = await CreateChoice(client, key, storeId);
            var id = choice.GetProperty("id").GetString()!;
            ids.Add(id);
            dgb = Address(Option(choice, "DGB"));
            factory.DdExplorer.Pay(Address(await Json(await PickDd(client, id))), 2500, confirmations: 6);
        }
        await Tick(factory);

        var txid = factory.Chain.Pay(dgb, 2500 * Coin, confirmations: 6);
        await Tick(factory);
        await Tick(factory);

        var sessions = new[] { await Load(factory, ids[0]), await Load(factory, ids[1]) };
        var withExtra = Assert.Single(sessions, s => s.ExtraCurrency is not null);
        Assert.Equal(txid, withExtra.ExtraTxid);
        Assert.Equal(2500 * Coin, withExtra.ExtraAmount);
    }

    // specs/045 T012: a storefront checkout may take over an expired, unpaid one's address.
    [Fact]
    public async Task After_an_address_is_reused_a_late_payment_of_the_old_amount_settles_the_old_checkout()
    {
        var (factory, client, key, storeId) = await FixedStore();
        using var _f = factory;
        var (old, address) = await NewSession(client, key, storeId, 100m);
        await Change(factory, old, s => s.ExpiresAt = DateTime.UtcNow.AddMinutes(-1));
        await Tick(factory);
        var (next, nextAddress) = await NewSession(client, key, storeId, 250m);
        Assert.Equal(address, nextAddress);
        factory.Chain.Pay(address, 100 * Coin, confirmations: 1);

        await Tick(factory);

        Assert.Equal(PaySessionStatus.Paid, (await Load(factory, old)).Status);
        Assert.Equal(PaySessionStatus.Pending, (await Load(factory, next)).Status);
    }
}
