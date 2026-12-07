using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T008: an explorer backend cannot serve the mint reads; the oracle wrapper passes them through unchanged.</summary>
public class EsploraMintReadsTests
{
    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError));
        }
    }

    private sealed class IdleFeed : IOracleFeed
    {
        public OracleReading? Current => null;
        public bool IsLoading => false;
        public event Action? Changed { add { } remove { } }
        public void RequestRefresh() { }
    }

    [Fact]
    public async Task Esplora_AnswersAllThreeReadsWithNoNodeForNetwork_WithoutAnyRequest()
    {
        var handler = new CountingHandler();
        var api = new EsploraDigiDollarApi(new HttpClient(handler), "https://main.example/api", "https://test.example/api", () => false);

        var estimate = await api.GetCollateralEstimateAsync(10_000, 0, default);
        var vaults = await api.GetVaultsByOwnerAsync(["00"], default);
        var needs = await api.GetRedeemNeedsAsync("aa", 0, default);

        Assert.Equal(MintUnavailableKind.NoNodeForNetwork, estimate.Unavailable!.Kind);
        Assert.Equal(MintUnavailableKind.NoNodeForNetwork, vaults.Unavailable!.Kind);
        Assert.Equal(MintUnavailableKind.NoNodeForNetwork, needs.Unavailable!.Kind);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task OracleWrapper_PassesTheThreeReadsThroughUnchanged()
    {
        var inner = new FakeDdNodeApi { Height = 812 };
        inner.VaultsByKey["k1"] = [new NodeVault("t", 0, 1, 10_000, 0, 1152, 812, "open", 340, null, null, null)];
        var needs = DdRead<RedeemNeeds>.Of(new RedeemNeeds(1200, "t", 0, 10_000, 1152, 0, true, null, 300, false, null, 10_000, 10_000));
        inner.Needs[("t", 0)] = needs;
        var api = new OracleEnrichedDigiDollarApi(inner, new IdleFeed(), () => true);

        var estimate = await api.GetCollateralEstimateAsync(10_000, 3, default);
        var vaults = await api.GetVaultsByOwnerAsync(["k1"], default);
        var redeem = await api.GetRedeemNeedsAsync("t", 0, default);

        Assert.Equal([(10_000L, 3)], inner.EstimateCalls);
        Assert.Equal(812, estimate.Value!.Height);
        Assert.Single(vaults.Value!.Vaults["k1"]);
        Assert.Same(needs, redeem);
    }

    [Fact]
    public async Task OracleWrapper_PassesAnUnavailableCauseThrough()
    {
        var inner = new FakeDdNodeApi { ReadsDown = MintUnavailable.IndexBehind(7) };
        var api = new OracleEnrichedDigiDollarApi(inner, new IdleFeed(), () => true);

        var read = await api.GetVaultsByOwnerAsync(["k1"], default);

        Assert.Equal(MintUnavailableKind.IndexBehind, read.Unavailable!.Kind);
        Assert.Equal(7, read.Unavailable.LagBlocks);
    }
}
