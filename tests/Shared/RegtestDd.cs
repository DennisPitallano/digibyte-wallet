using System.Text.Json.Nodes;
using DigiByte.Crypto.Addresses;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.Tests.Shared;

/// <summary>All regtest suites share one node and its mock oracle price, so they run one at a time.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RegtestCollection
{
    public const string Name = "DdRegtest";
}

/// <summary>
/// Shared steps for the spec 015 regtest suites: fund throwaway keys from the node wallet, quote, mint, redeem.
/// Every key is generated in memory for the run and never logged or stored (FR-026). Regtest only (FR-025).
/// </summary>
public sealed class RegtestDd(RegtestNode node, string wallet)
{
    public static readonly DigiDollarNetwork Reg = DigiDollarConsensus.Regtest;
    public static Network Net => DigiByteNetworkSet.Instance.Regtest;

    /// <summary>
    /// The mock oracle price the suites mint at, in micro-USD. Core v9.26.7 doesn't schedule Thaw Day on regtest, so its
    /// legacy volatility freeze applies: minting is refused once the mock price is more than about 20% from the node's
    /// starting price of 6,500 (5,300 and 7,500 mint; 5,100 and 8,000 are refused). Redeems are never frozen, so a suite
    /// may move the price after minting but must come back here before minting again.
    /// </summary>
    public const long BasePrice = 7_000;

    /// <summary>DGB the node wallet should hold before a suite starts (collateral for its mints, plus headroom).</summary>
    public const decimal WalletTargetDgb = 2_500_000m;

    /// <summary>DigiDollar cents the node wallet should hold, so <see cref="ReceiveDdAsync"/> has something to send.</summary>
    public const long WalletTargetDdCents = 20_000;

    public RegtestNode Node => node;

    public async Task<string> MineToAsync() => await node.GetNewAddressAsync(wallet);

    /// <summary>
    /// Mines <paramref name="blocks"/> blocks. The mock oracle price is re-set (unchanged) first: Core puts a mint or redeem in
    /// a block only with a fresh oracle bundle (<c>bad-oracle-missing</c>), and a mock price left alone for a few hundred
    /// blocks goes stale, so DigiDollar transactions would sit in the mempool unmined.
    /// </summary>
    public async Task MineAsync(int blocks)
    {
        var price = (await node.CallAsync("getmockoracleprice"))!["price_micro_usd"]!.GetValue<long>();
        await node.SetMockOraclePriceAsync(price);
        await node.GenerateToAddressAsync(blocks, await MineToAsync());
    }

    /// <summary>Fails unless <paramref name="txid"/> is in a block.</summary>
    public async Task AssertConfirmedAsync(string txid)
    {
        var confirmations = (await node.GetRawTransactionAsync(txid))["confirmations"]?.GetValue<int>() ?? 0;
        Assert.True(confirmations >= 1, $"{txid} is not in a block");
    }

    /// <summary>
    /// Starts the mock oracle at <paramref name="priceMicroUsd"/> (normally <see cref="BasePrice"/>), mines until the node
    /// wallet holds <see cref="WalletTargetDgb"/> of mature coins, and gives it <see cref="WalletTargetDdCents"/> of DigiDollar.
    /// </summary>
    public async Task SetUpAsync(long priceMicroUsd = BasePrice)
    {
        await node.EnsureWalletAsync(wallet);
        await node.EnableMockOracleAsync(true);
        await node.SetMockOraclePriceAsync(priceMicroUsd);
        for (var i = 0; i < 40 && await BalanceAsync() < WalletTargetDgb; i++)
            await MineAsync(i == 0 ? 300 : 200); // the first batch also covers coinbase maturity (100 blocks)

        var dd = (await node.CallAsync("getdigidollarbalance", wallet))!["confirmed"]!.GetValue<long>();
        if (dd < WalletTargetDdCents)
        {
            await node.MintDigiDollarAsync(wallet, 50_000, 9);
            await MineAsync(1);
        }
    }

    private async Task<decimal> BalanceAsync() => (await node.CallAsync("getbalance", wallet))!.GetValue<decimal>();

    /// <summary>The node's estimate with the tip height read first, parsed but not checked (it may be restricted).</summary>
    public async Task<CollateralEstimate> EstimateAsync(long cents, int tier)
    {
        var height = await node.GetBlockCountAsync();
        var estimate = (await EstimateRawAsync(cents, tier)).AsObject();
        estimate["height"] = height;
        Assert.True(CollateralEstimateParser.TryParse(estimate.ToJsonString(), out var parsed, out var failure), failure?.Reason);
        return parsed!;
    }

    /// <summary>Sends <paramref name="sats"/> to a fresh P2WPKH key and confirms it.</summary>
    public async Task<(CoinInput Coin, Key Key)> FundAsync(long sats)
    {
        var key = new Key();
        var address = key.PubKey.WitHash.GetAddress(Net).ToString();
        var txid = (await node.CallAsync("sendtoaddress", wallet, address, Money.Satoshis(sats).ToDecimal(MoneyUnit.BTC)))!.GetValue<string>();
        await MineAsync(1);
        var tx = await GetTxAsync(txid);
        var vout = tx.Outputs.FindIndex(o => o.ScriptPubKey == key.PubKey.WitHash.ScriptPubKey);
        return (new CoinInput(new OutPoint(tx.GetHash(), (uint)vout), sats, key.PubKey.WitHash.ScriptPubKey), key);
    }

    public async Task<Transaction> GetTxAsync(string txid)
    {
        var hex = (await node.CallAsync("getrawtransaction", null, txid, false))!.GetValue<string>();
        return Transaction.Parse(hex, Net);
    }

    /// <summary>The node's estimate with the tip height read first, as the node API serves it, parsed and checked.</summary>
    public async Task<CollateralQuoteResult> QuoteAsync(long cents, int tier)
    {
        var height = await node.GetBlockCountAsync();
        var estimate = (await EstimateRawAsync(cents, tier)).AsObject();
        estimate["height"] = height;
        return CollateralEstimateParser.ParseAndCheck(estimate.ToJsonString());
    }

    /// <summary>
    /// <c>estimatecollateral</c>, retried briefly: right after a block Core can answer "circulating supply is unavailable"
    /// while its DigiDollar metadata catches up.
    /// </summary>
    private async Task<JsonNode> EstimateRawAsync(long cents, int tier)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return await node.EstimateCollateralAsync(cents, tier); }
            catch (RegtestRpcException ex) when (attempt < 10 && ex.RpcMessage.Contains("unavailable", StringComparison.OrdinalIgnoreCase))
            {
                await Task.Delay(500);
            }
        }
    }

    /// <summary>The built transaction, or a failure that names the builder's refusal.</summary>
    public static BuildResult.Built Built(BuildResult result) => result switch
    {
        BuildResult.Built b => b,
        BuildResult.Refused r => throw new Xunit.Sdk.XunitException($"builder refused: {r.Reason} ({r.Detail})"),
        _ => throw new Xunit.Sdk.XunitException($"unexpected build result {result}"),
    };

    public async Task<int> HealthAsync() =>
        (await node.GetProtectionStatusAsync())["err"]!["current_ratio"]!.GetValue<int>();

    public sealed record Minted(VaultFacts Vault, Key Owner, DdCoinInput DdOutput, string Txid);

    /// <summary>Quotes, builds, signs and sends a mint of <paramref name="cents"/> at <paramref name="tier"/>, then mines it.</summary>
    public async Task<Minted> MintAsync(long cents, int tier)
    {
        var quote = Assert.IsType<CollateralQuote>(await QuoteAsync(cents, tier));
        var (coin, fundingKey) = await FundAsync(quote.WalletSats + 200_000_000);
        var owner = new Key();
        var height = await node.GetBlockCountAsync();
        var req = new MintRequest(cents, tier, height, owner.PubKey.TaprootInternalKey.ToBytes(), quote, quote.WalletSats,
            [coin], new Key().PubKey.WitHash.GetAddress(Net), Reg);
        var built = Built(MintBuilder.Build(req));
        var signed = DigiDollarSigner.SignMint(built.Unsigned, built.SpentOutputs, [fundingKey]);
        var txid = await node.SendRawTransactionAsync(signed.ToHex());
        await MineAsync(1);

        var vault = Assert.IsType<ReadResult.Mint>(VaultReader.Read(signed, Reg)).Facts;
        var dd = new DdCoinInput(new OutPoint(signed.GetHash(), (uint)vault.DdOutput.Vout), 0,
            signed.Outputs[vault.DdOutput.Vout].ScriptPubKey, cents);
        return new Minted(vault, owner, dd, txid);
    }

    /// <summary>Has the node wallet send <paramref name="cents"/> of DigiDollar to <paramref name="key"/>'s receive key.</summary>
    public async Task<DdCoinInput> ReceiveDdAsync(Key key, long cents)
    {
        var outputKey = key.PubKey.TaprootInternalKey.GetTaprootFullPubKey().OutputKey;
        var address = DigiDollarAddressValidator.Encode(outputKey, "regtest");
        var txid = (await node.CallAsync("senddigidollar", wallet, address, cents))!["txid"]!.GetValue<string>();
        await MineAsync(1);
        var tx = await GetTxAsync(txid);
        var script = DigiDollarScripts.CreateOutputScript(outputKey.ToBytes());
        var vout = tx.Outputs.FindIndex(o => o.ScriptPubKey == script);
        return new DdCoinInput(new OutPoint(tx.GetHash(), (uint)vout), 0, script, cents);
    }

    /// <summary>Builds and signs a redeem. <paramref name="ddKeys"/> sign the DD inputs (key path, tweaked).</summary>
    public async Task<(Transaction Signed, BuildResult.Built Built)> RedeemAsync(Minted m, IReadOnlyList<DdCoinInput> ddInputs,
        IReadOnlyList<Key> ddKeys, int health, int? buildHeight = null)
    {
        var (fee, feeKey) = await FundAsync(100_000_000);
        var req = new RedeemRequest(m.Vault, buildHeight ?? await node.GetBlockCountAsync(), health,
            EmergencyBurnCalculator.Required(m.Vault.PrincipalCents, health), ddInputs, [fee],
            new Key().PubKey.WitHash.GetAddress(Net), new Key().PubKey.WitHash.GetAddress(Net), Reg);
        var built = Built(RedeemBuilder.Build(req));
        return (Sign(built.Unsigned, built.SpentOutputs, m, ddKeys, feeKey), built);
    }

    public static Transaction Sign(Transaction unsigned, IReadOnlyList<TxOut> spent, Minted m, IReadOnlyList<Key> ddKeys, params Key[] feeKeys)
    {
        var collateral = CollateralScript.For(m.Vault.UnlockHeight, m.Vault.PrincipalCents, Convert.FromHexString(m.Vault.OwnerKeyHex));
        return DigiDollarSigner.SignRedeem(unsigned, spent, collateral, m.Owner, ddKeys, feeKeys);
    }

    public static JsonNode? Err(JsonNode status) => status["err"];
}
