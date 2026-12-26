using System.Net.Http.Json;
using System.Text.Json;
using DigiByte.Pay.Api.Auth;
using DigiByte.Pay.Api.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Pay.Api.Tests;

/// <summary>Who counts as an operator of the merchant map (specs/048 FR-035, research R10).</summary>
public class MapOperatorGateTests
{
    private static async Task<(string Id, string ApiKey, string Token)> SignedIn(PayFactory factory, HttpClient client, string? digiId, DateTime? expires = null)
    {
        var (apiKey, storeId) = await factory.RegisterMerchant(client);
        var (prefix, secret, hash) = MerchantAuthenticator.GenerateSessionToken();
        var id = "";
        await factory.WithDb(async db =>
        {
            id = (await db.Stores.FirstAsync(s => s.Id == storeId)).MerchantId;
            (await db.Merchants.FirstAsync(m => m.Id == id)).DigiIdAddress = digiId;
            db.MerchantSessions.Add(new MerchantSession
            {
                Id = $"sess_{Guid.NewGuid():N}"[..21], MerchantId = id, TokenPrefix = prefix, TokenHash = hash,
                ExpiresAt = expires ?? DateTime.UtcNow.AddDays(1),
            });
            await db.SaveChangesAsync();
        });
        return (id, apiKey, $"{prefix}_{secret}");
    }

    private static async Task<string?> Ask(PayFactory factory, string? token)
    {
        using var scope = factory.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        if (token is not null) http.Request.Headers.Authorization = $"Bearer {token}";
        return (await scope.ServiceProvider.GetRequiredService<OperatorGate>()
            .GetOperatorAsync(http.Request, scope.ServiceProvider.GetRequiredService<DigiPayDbContext>()))?.Id;
    }

    private static PayFactory Factory(string? operators) =>
        PayFactory.Create(settings: new Dictionary<string, string?> { ["DigiPay:OperatorAddresses"] = operators });

    [Fact]
    public async Task Only_a_signed_in_account_named_in_the_settings_passes()
    {
        string digiId = PayFactory.NewAddress(), second = PayFactory.NewAddress();
        await using var factory = Factory($" {digiId} , {second},");
        var client = factory.CreateClient();
        var named = await SignedIn(factory, client, digiId);
        var alsoNamed = await SignedIn(factory, client, second);
        var other = await SignedIn(factory, client, PayFactory.NewAddress());
        var noDigiId = await SignedIn(factory, client, null);
        var emptyDigiId = await SignedIn(factory, client, "");
        var differentCase = await SignedIn(factory, client, digiId.ToLowerInvariant());

        Assert.Equal(named.Id, await Ask(factory, named.Token));
        Assert.Equal(alsoNamed.Id, await Ask(factory, alsoNamed.Token));
        Assert.Null(await Ask(factory, named.ApiKey));
        Assert.Null(await Ask(factory, other.Token));
        Assert.Null(await Ask(factory, noDigiId.Token));
        Assert.Null(await Ask(factory, emptyDigiId.Token));
        Assert.Null(await Ask(factory, differentCase.Token));
        Assert.Null(await Ask(factory, null));
        Assert.Null(await Ask(factory, "dps_made_up"));
        Assert.Null(await Ask(factory, named.Token + "x"));
    }

    [Fact]
    public async Task An_expired_sign_in_does_not_pass()
    {
        var digiId = PayFactory.NewAddress();
        await using var factory = Factory(digiId);
        var expired = await SignedIn(factory, factory.CreateClient(), digiId, DateTime.UtcNow.AddMinutes(-1));
        Assert.Null(await Ask(factory, expired.Token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ")]
    public async Task With_nobody_named_nobody_passes(string? operators)
    {
        await using var factory = Factory(operators);
        var client = factory.CreateClient();
        Assert.Null(await Ask(factory, (await SignedIn(factory, client, PayFactory.NewAddress())).Token));
        Assert.Null(await Ask(factory, (await SignedIn(factory, client, "")).Token));
        Assert.Null(await Ask(factory, (await SignedIn(factory, client, null)).Token));
    }

    [Fact]
    public async Task The_account_says_whether_it_is_an_operator()
    {
        var digiId = PayFactory.NewAddress();
        await using var factory = Factory(digiId);
        var client = factory.CreateClient();
        var named = await SignedIn(factory, client, digiId);
        var other = await SignedIn(factory, client, PayFactory.NewAddress());

        async Task<bool> IsOperator(string token)
        {
            var response = await client.SendAsync(PayFactory.Authed(HttpMethod.Get, "/v1/pay/me", token));
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("isOperator").GetBoolean();
        }

        Assert.True(await IsOperator(named.Token));
        Assert.False(await IsOperator(named.ApiKey));
        Assert.False(await IsOperator(other.Token));
    }
}
