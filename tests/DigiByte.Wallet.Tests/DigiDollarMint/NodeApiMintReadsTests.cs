using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>With the explorer backend, the mint, vault and redeem reads go to the node API on mainnet and stay on the explorer elsewhere.</summary>
public class NodeApiMintReadsTests
{
    [Fact]
    public async Task Mainnet_SendsTheThreeReadsToTheNodeApi()
    {
        var explorer = new FakeDdNodeApi { ReadsDown = MintUnavailable.NoNodeForNetwork };
        var node = new FakeDdNodeApi { Height = 900 };
        node.VaultsByKey["k1"] = [new NodeVault("t", 0, 1, 10_000, 0, 1152, 900, "open", 340, null, null, null)];
        var needs = DdRead<RedeemNeeds>.Of(new RedeemNeeds(1200, "t", 0, 10_000, 1152, 0, true, null, 300, false, null, 10_000, 10_000));
        node.Needs[("t", 0)] = needs;
        var api = new NodeApiMintReadsDigiDollarApi(explorer, node, () => true);

        var estimate = await api.GetCollateralEstimateAsync(10_000, 3, default);
        var vaults = await api.GetVaultsByOwnerAsync(["k1"], default);
        var redeem = await api.GetRedeemNeedsAsync("t", 0, default);

        Assert.Equal(900, estimate.Value!.Height);
        Assert.Single(vaults.Value!.Vaults["k1"]);
        Assert.Same(needs, redeem);
        Assert.Equal(3, node.MintReadCalls);
        Assert.Equal(0, explorer.MintReadCalls);
    }

    [Fact]
    public async Task OtherNetworks_KeepTheExplorersNoNodeAnswer()
    {
        var explorer = new FakeDdNodeApi { ReadsDown = MintUnavailable.NoNodeForNetwork };
        var node = new FakeDdNodeApi();
        var api = new NodeApiMintReadsDigiDollarApi(explorer, node, () => false);

        var estimate = await api.GetCollateralEstimateAsync(10_000, 3, default);
        var vaults = await api.GetVaultsByOwnerAsync(["k1"], default);
        var redeem = await api.GetRedeemNeedsAsync("t", 0, default);

        Assert.Equal(MintUnavailableKind.NoNodeForNetwork, estimate.Unavailable!.Kind);
        Assert.Equal(MintUnavailableKind.NoNodeForNetwork, vaults.Unavailable!.Kind);
        Assert.Equal(MintUnavailableKind.NoNodeForNetwork, redeem.Unavailable!.Kind);
        Assert.Equal(0, node.MintReadCalls);
    }

    [Fact]
    public async Task EveryOtherCall_StaysOnTheExplorer()
    {
        var explorer = new FakeDdNodeApi();
        var node = new FakeDdNodeApi();
        var api = new NodeApiMintReadsDigiDollarApi(explorer, node, () => true);

        await api.GetUtxosAsync(["dgb1qa"], 1, default);
        await api.GetHistoryAsync(["dgb1qa"], 10, null, default);
        await api.BroadcastAsync("00", default);

        Assert.Equal(2, explorer.DataCalls);
        Assert.Single(explorer.Broadcasts);
        Assert.Equal(0, node.DataCalls);
        Assert.Empty(node.Broadcasts);
    }
}
