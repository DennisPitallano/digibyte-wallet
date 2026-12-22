using System.Net.Http.Json;
using DigiByte.Pay.Api.Data;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;
using static DigiByte.Pay.Api.Tests.StorefrontCalls;
using static DigiByte.Pay.Api.Tests.StorefrontTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>specs/045 T013: expired unpaid storefront checkouts stay out of the way, and only the merchant sees the note.</summary>
public class StorefrontListingTests
{
    private const string Note = "Table seven";

    private static async Task<System.Text.Json.JsonElement> Get(HttpClient client, string url, string? key) =>
        await Json(await client.SendAsync(key is null
            ? new HttpRequestMessage(HttpMethod.Get, url)
            : PayFactory.Authed(HttpMethod.Get, url, key)));

    [Fact]
    public async Task Expired_storefront_checkouts_are_hidden_unless_asked_for()
    {
        using var factory = PageFactory();
        var (client, key, storeId, xpub) = await XpubStore(factory);
        var hidden = (await Seed(factory, storeId, xpub, 1))[0];
        var shown = (await Seed(factory, storeId, xpub, 1, source: null))[0];

        var list = await Get(client, $"/v1/pay/sessions?storeId={storeId}", key);
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        Assert.Equal(shown.Id, list.GetProperty("sessions")[0].GetProperty("id").GetString());

        var expired = await Get(client, $"/v1/pay/sessions?storeId={storeId}&status=expired", key);
        Assert.Equal(2, expired.GetProperty("total").GetInt32());

        var csv = await (await client.SendAsync(PayFactory.Authed(HttpMethod.Get, "/v1/pay/sessions?format=csv&take=100", key))).Content.ReadAsStringAsync();
        Assert.DoesNotContain(hidden.Id, csv);
        Assert.Contains(shown.Id, csv);

        var analytics = await Get(client, $"/v1/pay/stores/{storeId}/analytics", key);
        Assert.Equal(1, analytics.GetProperty("summary").GetProperty("totalSessions").GetInt32());
        var daily = await Get(client, $"/v1/pay/stores/{storeId}/stats/daily", key);
        Assert.Equal(1, daily.GetProperty("totals").GetProperty("payments").GetInt32());
        var shift = await Get(client, $"/v1/pay/pos/shift-report?storeId={storeId}&since={Uri.EscapeDataString(DateTime.UtcNow.AddDays(-1).ToString("O"))}", key);
        Assert.Equal(1, shift.GetProperty("outcomes").GetProperty("expired").GetInt32());
    }

    [Fact]
    public async Task Expiry_of_a_storefront_checkout_sends_no_webhook_and_a_late_payment_brings_it_back()
    {
        using var factory = PageFactory();
        var (client, key, storeId, _) = await XpubStore(factory);
        await factory.SetStoreWebhook(storeId, "https://shop.example/hook");
        var id = await NewCheckout(client, storeId);
        await factory.WithDb(async db =>
        {
            var s = await db.Sessions.FindAsync(id);
            db.Entry(s!).Property(x => x.ExpiresAt).CurrentValue = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        });

        await Tick(factory);

        Assert.Equal(PaySessionStatus.Expired, (await Load(factory, id)).Status);
        Assert.Empty(await factory.LoadDeliveries(storeId));

        factory.Chain.Pay((await Load(factory, id)).Address, (await Load(factory, id)).AmountSatoshis, confirmations: 1);
        await Tick(factory);

        Assert.Equal(PaySessionStatus.Paid, (await Load(factory, id)).Status);
        Assert.Equal("session.paid", Assert.Single(await factory.LoadDeliveries(storeId)).EventName);
        Assert.Equal(1, (await Get(client, $"/v1/pay/sessions?storeId={storeId}", key)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Only_the_merchant_sees_the_note()
    {
        using var factory = PageFactory();
        var (client, key, storeId, _) = await XpubStore(factory);
        var (otherKey, _) = await factory.RegisterMerchant(client);
        var tablet = await PosKey(client, key, storeId);
        var id = await NewCheckout(client, storeId, body: new { amount = "10", unit = "USD", note = Note });

        Assert.Equal(Note, (await Get(client, $"/v1/pay/sessions?storeId={storeId}", key)).GetProperty("sessions")[0].GetProperty("shopperNote").GetString());
        Assert.Equal(Note, (await Get(client, $"/v1/pay/sessions/{id}", key)).GetProperty("session").GetProperty("shopperNote").GetString());
        Assert.Equal(Note, (await Get(client, $"/v1/pay/sessions/{id}", tablet)).GetProperty("session").GetProperty("shopperNote").GetString());
        var csv = await (await client.SendAsync(PayFactory.Authed(HttpMethod.Get, "/v1/pay/sessions?format=csv", key))).Content.ReadAsStringAsync();
        Assert.EndsWith(",shopperNote", csv.Split('\n')[0].TrimEnd('\r'));
        Assert.Contains(Note, csv);

        foreach (var caller in new[] { null, otherKey })
        {
            var read = await Get(client, $"/v1/pay/sessions/{id}", caller);
            Assert.DoesNotContain(Note, read.GetRawText());
            Assert.DoesNotContain("Table", read.GetProperty("session").GetProperty("uri").GetString()!);
        }
    }

    [Fact]
    public async Task A_storefront_checkout_shows_the_stores_name_not_the_accounts()
    {
        using var factory = PageFactory();
        var (client, key, storeId, _) = await XpubStore(factory);
        (await PatchStore(client, key, storeId, new { name = "Corner Cafe" })).EnsureSuccessStatusCode();
        var id = await NewCheckout(client, storeId);

        Assert.Equal("Corner Cafe", (await Get(client, $"/v1/pay/sessions/{id}", null)).GetProperty("merchantName").GetString());
    }

    [Fact]
    public async Task Webhooks_never_carry_the_note()
    {
        using var factory = PageFactory();
        var (client, _, storeId, _) = await XpubStore(factory);
        await factory.SetStoreWebhook(storeId, "https://shop.example/hook");
        var bodies = new List<string>();
        factory.Receiver.Respond = request =>
        {
            bodies.Add(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("ok") };
        };
        var id = await NewCheckout(client, storeId, body: new { amount = "10", unit = "USD", note = Note });
        var s = await Load(factory, id);
        factory.Chain.Pay(s.Address, s.AmountSatoshis, confirmations: 1);

        await Tick(factory);

        Assert.DoesNotContain(Note, Assert.Single(bodies));
    }
}
