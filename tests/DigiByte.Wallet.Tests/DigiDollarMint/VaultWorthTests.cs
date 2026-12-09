using System.Globalization;
using System.Net;
using System.Text;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;
using DigiByte.Web.Services;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>A vault's mint date, its worth at the mint block's oracle price, and how that has moved since.</summary>
public class VaultWorthTests
{
    private const string Txid = "aa00000000000000000000000000000000000000000000000000000000000001";
    private static readonly string Owner = new string('0', 63) + "1";
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    private sealed class Answer(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }

    private static async Task<NodeVault> ReadOne(string extra)
    {
        var json = $$"""
            { "height": 900, "vaults": { "{{Owner}}": [ {
              "mintTxid": "{{Txid}}", "collateralVout": 0, "collateralSats": 100000000000, "principalCents": 10000, "tier": 0,
              "unlockHeight": 1152, "mintHeight": 812, "state": "redeemed", "blocksToUnlock": 0,
              "redeemTxid": "{{Txid}}", "redeemHeight": 850, "pendingRedeemTxid": null {{extra}} } ] } }
            """;
        var client = new DigiDollarNodeApiClient(new HttpClient(new Answer(json)), "https://node.example");
        var read = await client.GetVaultsByOwnerAsync([Owner], default);
        Assert.True(read.IsOk);
        return Assert.Single(read.Value!.Vaults[Owner]);
    }

    private static Vault VaultOf(VaultState state, long? mintPrice, long? redeemPrice = null, long sats = 100_000_000_000) => new()
    {
        MintTxid = Txid, CollateralVout = 0, State = state, CollateralSats = sats, PrincipalCents = 10_000, Tier = 0, UnlockHeight = 1152,
        MintHeight = 812, OwnerKeyHex = Owner, OwnerIndex = 0, OwnerCoinType = 20,
        MintPriceMicroUsd = mintPrice, RedeemPriceMicroUsd = redeemPrice,
    };

    // ---------- reading the node API ----------

    [Fact]
    public async Task TheClient_ReadsTheMintTimeAndPrices()
    {
        var v = await ReadOne("""
            , "mintTime": "2026-12-08T13:13:28Z", "mintPriceMicroUsd": 2438, "redeemTime": "2026-12-09T01:00:00Z", "redeemPriceMicroUsd": 2544
            """);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 13, 13, 28, TimeSpan.Zero), v.MintTime);
        Assert.Equal(2_438, v.MintPriceMicroUsd);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 1, 0, 0, TimeSpan.Zero), v.RedeemTime);
        Assert.Equal(2_544, v.RedeemPriceMicroUsd);
    }

    [Theory]
    [InlineData("")] // an older node API
    [InlineData(""", "mintTime": null, "mintPriceMicroUsd": null""")]
    [InlineData(""", "mintTime": "yesterday", "mintPriceMicroUsd": 0, "redeemPriceMicroUsd": -5""")]
    public async Task WithoutThem_OrWithNonsense_TheVaultStillReads_WithNoWorth(string extra)
    {
        var v = await ReadOne(extra);
        Assert.Null(v.MintTime);
        Assert.Null(v.MintPriceMicroUsd);
        Assert.Null(v.RedeemPriceMicroUsd);
    }

    [Fact]
    public void TheWalletsVault_KeepsTheMintFigures_AndTheRedeemPriceOnlyOnceRedeemed()
    {
        var at = new DateTimeOffset(2026, 12, 8, 13, 13, 28, TimeSpan.Zero);
        var node = new NodeVault(Txid, 0, 1, 10_000, 0, 1152, 812, "redeemed", 0, Txid, 850, null, at, 2_438, at, 2_544);
        var redeemed = VaultTracker.FromNode(node, Owner, new OwnerKeyRef(0, 20), 900, false);
        Assert.Equal(at, redeemed.MintTime);
        Assert.Equal(2_438, redeemed.MintPriceMicroUsd);
        Assert.Equal(2_544, redeemed.RedeemPriceMicroUsd);

        var open = VaultTracker.FromNode(node with { State = "open" }, Owner, new OwnerKeyRef(0, 20), 900, false);
        Assert.Null(open.RedeemPriceMicroUsd);
    }

    // ---------- the arithmetic ----------

    [Fact]
    public void AnOpenVault_ComparesTheMintPriceWithTodays()
    {
        // 1,000 DGB minted at $0.002500, today $0.002351.
        var w = VaultWorth.Of(VaultOf(VaultState.Open, 2_500), 2_351)!;
        Assert.Equal(250, w.AtMintCents);
        Assert.Equal(235, w.EndCents);
        Assert.Equal(-15, w.ChangeCents);
        Assert.Equal(-5.96m, w.ChangePercent);
        Assert.Equal(-1, w.Direction);
        Assert.False(w.AtRedeem);
        Assert.Equal("−6.0%", DdVaultText.ChangePercent(w, En));
        Assert.Equal("is-loss", DdVaultText.ChangeClass(w));
    }

    [Fact]
    public void ARedeemedVault_UsesItsRedeemPrice_NotTodays()
    {
        var w = VaultWorth.Of(VaultOf(VaultState.Redeemed, 2_000, 3_000), 1)!;
        Assert.True(w.AtRedeem);
        Assert.Equal(300, w.EndCents);
        Assert.Equal(50m, w.ChangePercent);
        Assert.Equal("+50%", DdVaultText.ChangePercent(w, En));
        Assert.Equal("is-gain", DdVaultText.ChangeClass(w));
    }

    [Fact]
    public void UnderHalfAPercent_IsNoChange()
    {
        var w = VaultWorth.Of(VaultOf(VaultState.Open, 100_000), 100_400)!;
        Assert.Equal(0, w.Direction);
        Assert.Equal("±0%", DdVaultText.ChangePercent(w, En));
        Assert.Equal("", DdVaultText.ChangeClass(w));
    }

    [Fact]
    public void WithoutAMintPrice_ThereIsNoWorth_AndWithoutAnEndPrice_OnlyTheWorthAtMint()
    {
        Assert.Null(VaultWorth.Of(VaultOf(VaultState.Open, null), 2_351));
        Assert.Null(VaultWorth.Of(VaultOf(VaultState.Open, 0), 2_351));

        var noToday = VaultWorth.Of(VaultOf(VaultState.Open, 2_500), null)!;
        Assert.Equal(250, noToday.AtMintCents);
        Assert.Null(noToday.ChangeCents);
        Assert.Null(noToday.Direction);
        Assert.Equal("", DdVaultText.ChangePercent(noToday, En));

        var redeemedUnknown = VaultWorth.Of(VaultOf(VaultState.Redeemed, 2_500, null), 2_351)!;
        Assert.Null(redeemedUnknown.EndCents); // never today's price for a redeemed vault
    }

    [Fact]
    public void APrice_ReadsToTheMicroDollar()
    {
        Assert.Equal("$0.002438", DdVaultText.Price(2_438, En));
        Assert.Equal("$0.25", DdVaultText.Price(250_000, En));
        Assert.Equal("$1,234.50", DdVaultText.Price(1_234_500_000, En));
    }

    [Fact]
    public void TheMintDate_IsShortOnARow_WithTheYearOnlyWhenItIsNotThisYear()
    {
        var now = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        var at = new DateTimeOffset(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal("Nov 8", DdVaultText.MintedShort(at, now, En));
        Assert.Contains("2025", DdVaultText.MintedShort(at.AddYears(-1), now, En));
        Assert.DoesNotContain("noviembre", DdVaultText.MintedShort(at, now, CultureInfo.GetCultureInfo("es")));
    }
}
