using System.Net;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>GET /v1/pay/sessions/{id}/refund-transaction finds the refund a merchant sent, and only that.</summary>
public class RefundLookupTests
{
    private const long Received = 100_000_000;

    private static async Task<string> PaidSession(PayFactory factory, HttpClient client, string key, string storeId)
    {
        var response = await client.SendAsync(PayFactory.Authed(HttpMethod.Post, "/v1/pay/sessions", key, new { amount = 1m, storeId }));
        var id = (await Json(response)).GetProperty("id").GetString()!;
        await factory.WithDb(async db =>
        {
            var session = await db.Sessions.SingleAsync(s => s.Id == id);
            (session.Status, session.ReceivedSatoshis, session.PaidAt) = (PaySessionStatus.Paid, Received, DateTime.UtcNow);
            await db.SaveChangesAsync();
        });
        return id;
    }

    private static Task<HttpResponseMessage> Look(HttpClient client, string key, string id, string address) =>
        client.SendAsync(PayFactory.Authed(HttpMethod.Get, $"/v1/pay/sessions/{id}/refund-transaction?address={Uri.EscapeDataString(address)}", key));

    private static async Task<string?> Found(HttpClient client, string key, string id, string address)
    {
        var response = await Look(client, key, id, address);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await Json(response)).GetProperty("txid").GetString();
    }

    [Fact]
    public async Task Only_the_same_amount_sent_after_the_payment_counts()
    {
        using var factory = new PayFactory();
        var client = factory.CreateClient();
        var (key, storeId) = await factory.RegisterMerchant(client);
        var id = await PaidSession(factory, client, key, storeId);
        var customer = PayFactory.NewAddress();

        factory.Chain.Pay(customer, Received, at: DateTime.UtcNow.AddDays(-1));
        factory.Chain.Pay(customer, Received - 1);
        Assert.Null(await Found(client, key, id, customer));

        var refund = factory.Chain.Pay(customer, Received);
        Assert.Equal(refund, await Found(client, key, id, customer));
        // Looking records nothing.
        await factory.WithDb(async db => Assert.Equal(PaySessionStatus.Paid, (await db.Sessions.SingleAsync(s => s.Id == id)).Status));
    }

    [Fact]
    public async Task One_refund_is_not_offered_for_two_payments()
    {
        using var factory = new PayFactory();
        var client = factory.CreateClient();
        var (key, storeId) = await factory.RegisterMerchant(client);
        var first = await PaidSession(factory, client, key, storeId);
        var second = await PaidSession(factory, client, key, storeId);
        var customer = PayFactory.NewAddress();
        var refund = factory.Chain.Pay(customer, Received);

        var recorded = await client.SendAsync(PayFactory.Authed(HttpMethod.Post, $"/v1/pay/sessions/{first}/refund", key, new { txid = refund }));
        Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);

        Assert.Null(await Found(client, key, second, customer));
        Assert.Equal(HttpStatusCode.Conflict, (await Look(client, key, first, customer)).StatusCode);
    }

    [Fact]
    public async Task An_explorer_that_is_down_reads_as_not_found_yet()
    {
        using var factory = new PayFactory();
        var client = factory.CreateClient();
        var (key, storeId) = await factory.RegisterMerchant(client);
        var id = await PaidSession(factory, client, key, storeId);
        factory.Chain.Down = true;
        Assert.Null(await Found(client, key, id, PayFactory.NewAddress()));
    }

    [Fact]
    public async Task Bad_addresses_and_strangers_are_turned_away()
    {
        using var factory = new PayFactory();
        var client = factory.CreateClient();
        var (key, storeId) = await factory.RegisterMerchant(client);
        var (otherKey, _) = await factory.RegisterMerchant(client);
        var id = await PaidSession(factory, client, key, storeId);
        var own = "";
        await factory.WithDb(async db => own = (await db.Sessions.SingleAsync(s => s.Id == id)).Address);

        foreach (var wrong in new[] { "", "nonsense", own })
            Assert.Equal(HttpStatusCode.BadRequest, (await Look(client, key, id, wrong)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Look(client, otherKey, id, PayFactory.NewAddress())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/v1/pay/sessions/{id}/refund-transaction?address=x")).StatusCode);
    }
}
