using System.Text.Json.Nodes;
using DigiByte.Crypto.Addresses;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using DigiByte.Tests.Shared;
using NBitcoin;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>
/// Shared steps for the spec 015 regtest suites: fund throwaway keys from the node wallet, quote, mint, redeem.
/// Every key is generated in memory for the run and never logged or stored (FR-026). Regtest only (FR-025).
/// </summary>
internal sealed class RegtestDd(RegtestNode node, string wallet)
{
    public static readonly DigiDollarNetwork Reg = DigiDollarConsensus.Regtest;
    public static Network Net => DigiByteNetworkSet.Instance.Regtest;

    public RegtestNode Node => node;

    public async Task<string> MineToAsync() => await node.GetNewAddressAsync(wallet);

    public async Task MineAsync(int blocks) => await node.GenerateToAddressAsync(blocks, await MineToAsync());

    /// <summary>Starts the mock oracle at <paramref name="priceMicroUsd"/> and makes sure the node wallet has mature coins.</summary>
    public async Task SetUpAsync(long priceMicroUsd)
    {
        await node.EnsureWalletAsync(wallet);
        await node.EnableMockOracleAsync(true);
        await node.SetMockOraclePriceAsync(priceMicroUsd);
        var balance = (await node.CallAsync("getbalance", wallet))!.GetValue<decimal>();
        if (balance < 1_000_000m) await MineAsync(400);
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
        var estimate = (await node.EstimateCollateralAsync(cents, tier)).AsObject();
        estimate["height"] = height;
        return CollateralEstimateParser.ParseAndCheck(estimate.ToJsonString());
    }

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
        var built = Assert.IsType<BuildResult.Built>(MintBuilder.Build(req));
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
        var built = Assert.IsType<BuildResult.Built>(RedeemBuilder.Build(req));
        return (Sign(built.Unsigned, built.SpentOutputs, m, ddKeys, feeKey), built);
    }

    public static Transaction Sign(Transaction unsigned, IReadOnlyList<TxOut> spent, Minted m, IReadOnlyList<Key> ddKeys, params Key[] feeKeys)
    {
        var collateral = CollateralScript.For(m.Vault.UnlockHeight, m.Vault.PrincipalCents, Convert.FromHexString(m.Vault.OwnerKeyHex));
        return DigiDollarSigner.SignRedeem(unsigned, spent, collateral, m.Owner, ddKeys, feeKeys);
    }

    public static JsonNode? Err(JsonNode status) => status["err"];
}
