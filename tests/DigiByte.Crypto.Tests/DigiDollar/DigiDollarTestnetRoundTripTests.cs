using System.Text.Json.Nodes;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Networks;
using DigiByte.Tests.Shared;
using NBitcoin;
using Xunit.Abstractions;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>
/// Spec 015 T037 (FR-013b, SC-004): one live tier-0 mint and redeem on testnet26. Opt-in only, never in CI:
/// <list type="bullet">
/// <item><c>DD_TESTNET=1</c> turns it on.</item>
/// <item><c>DD_TESTNET_RPC</c>: the testnet26 node, e.g. <c>http://user:pass@127.0.0.1:14023</c>.</item>
/// <item><c>DD_TESTNET_WIF</c>: a throwaway funded testnet key, never committed or logged. It funds the mint, is the vault's
/// owner key, and pays the redeem fee.</item>
/// <item><c>DD_TESTNET_MINT_TXID</c>: for <see cref="RedeemTier0"/>, the txid <see cref="MintTier0"/> printed.</item>
/// </list>
/// Testnet only: the network is fixed to testnet26 and nothing here can reach mainnet (FR-025).
/// </summary>
[Trait("Category", "DdTestnet")]
public class DigiDollarTestnetRoundTripTests(ITestOutputHelper output)
{
    private static readonly DigiDollarNetwork Net = DigiDollarConsensus.Testnet;

    private static bool Enabled => Environment.GetEnvironmentVariable("DD_TESTNET") == "1";

    private static (RegtestNode Node, Key Key) Connect()
    {
        var url = Environment.GetEnvironmentVariable("DD_TESTNET_RPC") ?? throw new InvalidOperationException("Set DD_TESTNET_RPC.");
        var wif = Environment.GetEnvironmentVariable("DD_TESTNET_WIF") ?? throw new InvalidOperationException("Set DD_TESTNET_WIF.");
        var key = Key.Parse(wif, DigiByteNetworkSet.Instance.Testnet);
        return (new RegtestNode(url), key);
    }

    private static async Task<List<CoinInput>> CoinsOfAsync(RegtestNode node, Key key)
    {
        var address = key.PubKey.WitHash.GetAddress(Net.Network).ToString();
        var scan = (await node.CallAsync("scantxoutset", null, "start", new[] { $"addr({address})" }))!;
        return scan["unspents"]!.AsArray()
            .Select(u => new CoinInput(new OutPoint(uint256.Parse(u!["txid"]!.GetValue<string>()), u["vout"]!.GetValue<uint>()),
                Money.Coins(u["amount"]!.GetValue<decimal>()).Satoshi, key.PubKey.WitHash.ScriptPubKey))
            .OrderByDescending(c => c.ValueSats)
            .ToList();
    }

    [Fact]
    public async Task MintTier0()
    {
        if (!Enabled) return;
        var (node, key) = Connect();
        using var _ = node;

        var height = await node.GetBlockCountAsync();
        var estimate = (await node.EstimateCollateralAsync(10_000, 0)).AsObject();
        estimate["height"] = height;
        var quote = Assert.IsType<CollateralQuote>(CollateralEstimateParser.ParseAndCheck(estimate.ToJsonString()));

        var coins = await CoinsOfAsync(node, key);
        var req = new MintRequest(10_000, 0, await node.GetBlockCountAsync(), key.PubKey.TaprootInternalKey.ToBytes(), quote,
            quote.WalletSats, coins, key.PubKey.WitHash.GetAddress(Net.Network), Net);
        var built = Assert.IsType<BuildResult.Built>(MintBuilder.Build(req));
        var signed = DigiDollarSigner.SignMint(built.Unsigned, built.SpentOutputs, coins.Select(_ => key).ToList());

        var txid = await node.SendRawTransactionAsync(signed.ToHex());
        output.WriteLine($"testnet26 mint: {txid} (fee {built.FeeSats} sats, quote height {quote.Height})");
    }

    [Fact]
    public async Task RedeemTier0()
    {
        if (!Enabled) return;
        var mintTxid = Environment.GetEnvironmentVariable("DD_TESTNET_MINT_TXID");
        if (string.IsNullOrEmpty(mintTxid)) return;
        var (node, key) = Connect();
        using var _ = node;

        var mintHex = (await node.CallAsync("getrawtransaction", null, mintTxid, false))!.GetValue<string>();
        var mint = Transaction.Parse(mintHex, Net.Network);
        var vault = Assert.IsType<ReadResult.Mint>(VaultReader.Read(mint, Net)).Facts;
        var tip = await node.GetBlockCountAsync();
        Assert.True(tip >= vault.UnlockHeight, $"wait until height {vault.UnlockHeight} (tip {tip})");

        var err = (await node.GetProtectionStatusAsync())["err"]!;
        var health = err["current_ratio"]!.GetValue<int>();
        var ddOutput = new DdCoinInput(new OutPoint(mint.GetHash(), (uint)vault.DdOutput.Vout), 0,
            mint.Outputs[vault.DdOutput.Vout].ScriptPubKey, vault.PrincipalCents);
        var fee = (await CoinsOfAsync(node, key)).First();
        var req = new RedeemRequest(vault, tip, health, EmergencyBurnCalculator.Required(vault.PrincipalCents, health), [ddOutput], [fee],
            key.PubKey.WitHash.GetAddress(Net.Network), key.PubKey.WitHash.GetAddress(Net.Network), Net);
        var built = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(req));
        var collateral = CollateralScript.For(vault.UnlockHeight, vault.PrincipalCents, Convert.FromHexString(vault.OwnerKeyHex));
        var signed = DigiDollarSigner.SignRedeem(built.Unsigned, built.SpentOutputs, collateral, key, [key], [key]);

        var txid = await node.SendRawTransactionAsync(signed.ToHex());
        output.WriteLine($"testnet26 redeem: {txid} (fee {built.FeeSats} sats, health {health}%)");
    }
}
