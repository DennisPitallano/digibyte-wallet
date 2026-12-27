using System.Net;
using System.Text.Json;
using DigiByte.Pay.Api.Auth;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;
using static DigiByte.Pay.Api.Tests.BuyerChoiceTestKit;
using static DigiByte.Pay.Api.Tests.StorefrontTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>A refund or cancellation note is the merchant's own: the public session read never gives it to anyone else.</summary>
public class RefundNotePrivacyTests
{
    private const string Note = "Suspected chargeback fraud";

    private static async Task<JsonElement> Send(HttpClient client, HttpRequestMessage request)
    {
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Json(response);
    }

    private static Task<JsonElement> Get(HttpClient client, string url, string? key) =>
        Send(client, key is null ? new HttpRequestMessage(HttpMethod.Get, url) : PayFactory.Authed(HttpMethod.Get, url, key));

    private static string? NoteOf(JsonElement session) => session.GetProperty("refundNote").GetString();

    /// <summary>A dashboard sign-in token (dps_…) for the merchant who owns the store.</summary>
    private static async Task<string> SignIn(PayFactory factory, string storeId)
    {
        var (prefix, secret, hash) = MerchantAuthenticator.GenerateSessionToken();
        await factory.WithDb(async db =>
        {
            db.MerchantSessions.Add(new MerchantSession
            {
                Id = $"mss_{Guid.NewGuid():N}"[..20],
                MerchantId = (await db.Stores.SingleAsync(s => s.Id == storeId)).MerchantId,
                TokenPrefix = prefix,
                TokenHash = hash,
                ExpiresAt = DateTime.UtcNow.AddDays(1),
            });
            await db.SaveChangesAsync();
        });
        return $"{prefix}_{secret}";
    }

    /// <summary>Creates a payment and refunds or voids it with <see cref="Note"/>; returns its id.</summary>
    private static async Task<string> Close(PayFactory factory, HttpClient client, string key, string storeId, string action, string? idempotencyKey = null)
    {
        var id = (await Send(client, NewSession(key, storeId, idempotencyKey))).GetProperty("id").GetString()!;
        if (action == "refund")
            await factory.WithDb(async db =>
            {
                (await db.Sessions.SingleAsync(s => s.Id == id)).Status = PaySessionStatus.Paid;
                await db.SaveChangesAsync();
            });
        object body = action == "refund" ? new { txid = new string('a', 64), note = Note } : new { note = Note };
        var closed = await Send(client, PayFactory.Authed(HttpMethod.Post, $"/v1/pay/sessions/{id}/{action}", key, body));
        Assert.Equal(Note, NoteOf(closed));
        return id;
    }

    private static HttpRequestMessage NewSession(string key, string storeId, string? idempotencyKey)
    {
        var request = PayFactory.Authed(HttpMethod.Post, "/v1/pay/sessions", key, new { amount = 1m, storeId });
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        return request;
    }

    [Theory]
    [InlineData("refund", "refunded")]
    [InlineData("void", "voided")]
    public async Task Only_the_owner_reads_the_note(string action, string status)
    {
        using var factory = new PayFactory();
        var client = factory.CreateClient();
        var (key, storeId) = await factory.RegisterMerchant(client);
        var (otherKey, otherStoreId) = await factory.RegisterMerchant(client);
        var id = await Close(factory, client, key, storeId, action);

        foreach (var stranger in new[] { null, otherKey, await SignIn(factory, otherStoreId), "dgp_nothing_real" })
        {
            var read = await Get(client, $"/v1/pay/sessions/{id}", stranger);
            Assert.Equal(status, read.GetProperty("session").GetProperty("status").GetString());
            Assert.Null(NoteOf(read.GetProperty("session")));
            Assert.DoesNotContain(Note, read.GetRawText());
        }

        foreach (var owner in new[] { key, await SignIn(factory, storeId), await PosKey(client, key, storeId) })
        {
            Assert.Equal(Note, NoteOf((await Get(client, $"/v1/pay/sessions/{id}", owner)).GetProperty("session")));
            Assert.Equal(Note, NoteOf((await Get(client, "/v1/pay/sessions", owner)).GetProperty("sessions")[0]));
        }
    }

    [Theory]
    [InlineData("refund")]
    [InlineData("void")]
    public async Task The_merchants_webhook_carries_the_note(string action)
    {
        using var factory = new PayFactory();
        var client = factory.CreateClient();
        var (key, storeId) = await factory.RegisterMerchant(client);
        await factory.SetStoreWebhook(storeId, "https://shop.example/hook");
        var bodies = new List<string>();
        factory.Receiver.Respond = request =>
        {
            bodies.Add(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") };
        };

        await Close(factory, client, key, storeId, action);

        using var body = JsonDocument.Parse(Assert.Single(bodies));
        Assert.Equal(Note, NoteOf(body.RootElement.GetProperty("session")));
    }

    [Fact]
    public async Task An_idempotent_replay_gives_the_owner_the_note()
    {
        using var factory = new PayFactory();
        var client = factory.CreateClient();
        var (key, storeId) = await factory.RegisterMerchant(client);
        var id = await Close(factory, client, key, storeId, "void", idempotencyKey: "order-1");

        var replay = await Send(client, NewSession(key, storeId, "order-1"));

        Assert.Equal(id, replay.GetProperty("id").GetString());
        Assert.Equal(Note, NoteOf(replay));
    }
}
