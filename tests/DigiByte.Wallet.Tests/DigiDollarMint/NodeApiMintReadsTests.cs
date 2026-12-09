using DigiByte.Crypto.Transactions;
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

        Assert.Equal(2, explorer.DataCalls);
        Assert.Equal(0, node.DataCalls);
    }

    /// <summary>A raw transaction that starts with <paramref name="version"/> (little-endian), as a signed transaction does.</summary>
    private static string TxWithVersion(uint version)
    {
        var bytes = BitConverter.GetBytes(version);
        if (!BitConverter.IsLittleEndian) Array.Reverse(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant() + "0001";
    }

    public static TheoryData<string> MintAndRedeem => new()
    {
        TxWithVersion(DigiDollarScripts.MakeVersion(DigiDollarTxType.Mint)),
        TxWithVersion(DigiDollarScripts.MakeVersion(DigiDollarTxType.Redeem)),
        TxWithVersion(DigiDollarScripts.MakeVersion(DigiDollarTxType.Redeem, flags: 1)),
    };

    public static TheoryData<string> NotMintOrRedeem => new()
    {
        TxWithVersion(DigiDollarScripts.MakeVersion(DigiDollarTxType.Transfer)),   // DigiDollar send
        TxWithVersion(2),                                                          // plain DGB
        TxWithVersion(1u << 24),                                                   // type byte 1 without the DigiDollar marker
        "",
        "zz",
        "0300",
    };

    private static (FakeDdNodeApi Explorer, FakeDdNodeApi Node, NodeApiMintReadsDigiDollarApi Api) Wired(bool mainnet = true)
    {
        var explorer = new FakeDdNodeApi();
        var node = new FakeDdNodeApi();
        return (explorer, node, new NodeApiMintReadsDigiDollarApi(explorer, node, () => mainnet));
    }

    [Theory]
    [MemberData(nameof(MintAndRedeem))]
    public async Task Mainnet_MintsAndRedeemsGoToTheExplorerFirst(string raw)
    {
        var (explorer, node, api) = Wired();

        await api.BroadcastAsync(raw, default);

        Assert.Equal([raw], explorer.Broadcasts);
        Assert.Empty(node.Broadcasts);
    }

    [Theory]
    [MemberData(nameof(MintAndRedeem))]
    public async Task Mainnet_ExplorerRefuses_TheNodeTakesIt(string raw)
    {
        var (explorer, node, api) = Wired();
        explorer.BroadcastError = "broadcast_rejected";

        var txid = await api.BroadcastAsync(raw, default);

        Assert.Equal([raw], node.Broadcasts);
        Assert.Equal("broadcast-1", txid);
    }

    [Theory]
    [MemberData(nameof(MintAndRedeem))]
    public async Task Mainnet_ExplorerUnreachable_TheNodeTakesIt(string raw)
    {
        var (explorer, node, api) = Wired();
        explorer.BroadcastDown = true;

        await api.BroadcastAsync(raw, default);

        Assert.Equal([raw], node.Broadcasts);
    }

    [Theory]
    [MemberData(nameof(MintAndRedeem))]
    public async Task BothRefuse_TheNodesReasonIsThrown(string raw)
    {
        var (explorer, node, api) = Wired();
        explorer.BroadcastError = "broadcast_rejected";
        node.BroadcastError = "redemption-err-active";

        var e = await Assert.ThrowsAsync<DdApiException>(() => api.BroadcastAsync(raw, default));

        Assert.Equal("redemption-err-active", e.Code);
    }

    [Theory]
    [MemberData(nameof(MintAndRedeem))]
    public async Task NodeUnreachableToo_TheExplorersFailureIsThrown(string raw)
    {
        var (explorer, node, api) = Wired();
        explorer.BroadcastError = "broadcast_rejected";
        node.BroadcastDown = true;

        var e = await Assert.ThrowsAsync<DdApiException>(() => api.BroadcastAsync(raw, default));

        Assert.Equal("broadcast_rejected", e.Code);
    }

    [Theory]
    [MemberData(nameof(MintAndRedeem))]
    public async Task BothUnreachable_StaysUnavailable(string raw)
    {
        var (explorer, node, api) = Wired();
        explorer.BroadcastDown = true;
        node.BroadcastDown = true;

        await Assert.ThrowsAsync<DdBackendUnavailableException>(() => api.BroadcastAsync(raw, default));
    }

    [Theory]
    [MemberData(nameof(NotMintOrRedeem))]
    public async Task Mainnet_EverythingElse_HasNoFallback(string raw)
    {
        var (explorer, node, api) = Wired();
        explorer.BroadcastError = "broadcast_rejected";

        await Assert.ThrowsAsync<DdApiException>(() => api.BroadcastAsync(raw, default));
        explorer.BroadcastError = null;
        await api.BroadcastAsync(raw, default);

        Assert.Equal([raw], explorer.Broadcasts);
        Assert.Empty(node.Broadcasts);
    }

    [Theory]
    [MemberData(nameof(MintAndRedeem))]
    public async Task OtherNetworks_MintsAndRedeemsHaveNoFallback(string raw)
    {
        var (explorer, node, api) = Wired(mainnet: false);
        explorer.BroadcastDown = true;

        await Assert.ThrowsAsync<DdBackendUnavailableException>(() => api.BroadcastAsync(raw, default));

        Assert.Empty(node.Broadcasts);
    }

    private const string MainnetMintHex = "70070001000101d522d076ac2683d75bfb3aed766293950f4a2c2a4aaeda0ccfc007202b63de6e0000000000ffffffff04d4a931fd4928000022512009efac6fac6b48fe75e969d2bdb99c7e2a5d39c3714b4a25c29ef2fb3acb94ab0000000000000000225120d1242ac5231ddc645ed750bb5f086661a59c54f3362b03254106469e62adb06f0000000000000000326a02444401010350c30004e06f94010104207a1ec77082468ddd221e6ba5e5bcd4591d33cbfb98552039b0f48eb1fc38bc68ec2658043c080000160014b8adadceed895da7ac32e073293aa5577a77d4d20247304402207ece91ee831791f74ec5f5decb1a2a5a283a465d3809f61300d2c7b043ef106402200c4b71367ae497c0857bef5e8c0ab54c1819cfbc4cb1bbc980060629773f40370121033a0b8654273468abe2b88316074cc130048670d0924d2ab867d0c05bf7c6c0bb00000000";

    /// <summary>Real mainnet transactions from the spec 015 golden vectors (mint c59a6716028c…, redeem e615bcaa1ee3…).</summary>
    public static TheoryData<string> MainnetMintAndRedeem => new()
    {
        MainnetMintHex,
        "700700030001031bb44f50b3f75f639050afdb5be153f5b09d2517c71cd7a6a4e0143eb1f512130000000000feffffff1bb44f50b3f75f639050afdb5be153f5b09d2517c71cd7a6a4e0143eb1f512130100000000feffffff06ec71eb649fabc9f24c64e67d69bd0880cf1f58166e68103cfaf1e83cc858f80000000000ffffffff025f65e8d8c82300002251200198f2b23ebb84d9d6c41f3b39a06ef56c96d849095ae0577a4a35a5cf0f5d4b0027d03a000000002251209ac4501a89144769a8568e3f5d157a4f582f20eb118a2549dc76fad4a74aed1f034013cb31431b629997c3a25f890e943125c78c509fdb028bcaa2bf5388e71b3cc80a15800a5e016514ecc5d33f06b569f98ee36fff933d55683b641b312e3f08842e04d4657801b175bb021027bc20214cd05880af2a362737712745acb09c5e848487424f78de6b230e2dce7861c4ac41c150929b74c1a04954b78b4b6035e97a5e078a5a0f28ec96d547bfee9ace803ac02796edd7aeb19188772d2ae6aee8d9942b5046d556d9dc17ee3f9351a8448e720140b69881396a652238aa53c9d81f0169c897d7913d2d57bae37c09751bbbdc664d96f330d3073b2a9e85489e83904c0acd2c54158c500ec678541a0d344aec8e5a02473044022068aa83cf578a2cbb856dc89f7d284f928f96d2c20f3218f2f4ffb3935419fddd0220545c4f75b57e27da5a80ee5fc9e0520cb68c0fdbf6da2c88f9a82efd0237e364012102b18907c612f87aef038f47c05d2ef1d779531299a6c4148f859458111c1b57aed4657801",
    };

    [Theory]
    [MemberData(nameof(MainnetMintAndRedeem))]
    public async Task RealMainnetMintAndRedeem_FallBackToTheNode(string raw)
    {
        var (explorer, node, api) = Wired();
        explorer.BroadcastDown = true;

        await api.BroadcastAsync(raw, default);

        Assert.Equal([raw], node.Broadcasts);
    }

    [Theory]
    [InlineData("Transaction already in block chain")]
    [InlineData("txn-already-in-mempool")]
    [InlineData("txn-already-known")]
    [InlineData("Transaction outputs already in utxo set")]
    public async Task ExplorerAnswerLost_NodeSaysAlreadyThere_CountsAsSent(string nodeSays)
    {
        var raw = MainnetMintHex; // the real mainnet mint c59a6716…
        var (explorer, node, api) = Wired();
        explorer.BroadcastDown = true;
        node.BroadcastError = nodeSays;

        var txid = await api.BroadcastAsync(raw, default);

        Assert.Equal("c59a6716028c720666e7c07c0de63bcca4388f1051013e7e7eb7635e4a6cf011", txid);
    }
}
