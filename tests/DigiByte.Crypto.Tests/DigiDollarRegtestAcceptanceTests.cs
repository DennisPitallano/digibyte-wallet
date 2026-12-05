using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigiByte.Crypto.Addresses;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using NBitcoin;
using Xunit.Abstractions;

namespace DigiByte.Crypto.Tests;

/// <summary>
/// T002 (specs/001): proves that a real DigiByte Core node (v9.26.7) accepts a DigiDollar transfer built and signed by
/// <see cref="DigiDollarTransferBuilder"/>, not just that the bytes look right. Opt-in: set <c>DD_REGTEST=1</c> with the
/// regtest node from <c>docker-compose.yml</c> running (RPC on 127.0.0.1:18443, override with <c>DD_REGTEST_RPC</c>).
/// Skipped (passes trivially) otherwise.
///
/// Flow: the node wallet mints DD if it has none, sends $5.00 to this wallet's BIP86 receive key and 1 DGB to a P2WPKH fee
/// key, and confirms both. The wallet then spends that DD output with its own builder: $3.00 back to a node-wallet DD
/// address and $2.00 change to its BIP86 change key. The node must accept it into the mempool, mine it, and credit the
/// node wallet with the $3.00.
///
/// The builder only knows mainnet and testnet. Regtest shares testnet's BIP86 coin type (1') and the transaction bytes
/// do not depend on the address prefix, so the builder runs with "testnet" and the keys are re-encoded as RD addresses
/// for the node.
/// </summary>
public class DigiDollarRegtestAcceptanceTests(ITestOutputHelper output)
{
    private const string Mnemonic =
        "abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon about";

    private const string NodeWallet = "dd-accept";

    private static bool Enabled => Environment.GetEnvironmentVariable("DD_REGTEST") == "1";

    private static string RpcUrl => Environment.GetEnvironmentVariable("DD_REGTEST_RPC") ?? "http://127.0.0.1:18443";

    [Fact]
    public async Task RealNode_Accepts_AWalletBuiltTransfer()
    {
        if (!Enabled) return;
        using var rpc = new Rpc(RpcUrl, "dgbrpc", "changeme");

        await EnsureWalletAsync(rpc);
        var mineTo = (await rpc.CallAsync("getnewaddress", NodeWallet, "", "bech32")).GetValue<string>();

        // --- node side: make sure it holds DD, then pay this wallet $5.00 DD and 1 DGB for the fee ---
        var nodeDd = (await rpc.CallAsync("getdigidollarbalance", NodeWallet))!["confirmed"]!.GetValue<long>();
        if (nodeDd < 500)
        {
            var dgb = (await rpc.CallAsync("getbalance", NodeWallet)).GetValue<decimal>();
            if (dgb < 160_000) await rpc.CallAsync("generatetoaddress", null, 300, mineTo);
            var mint = await rpc.CallAsync("mintdigidollar", NodeWallet, 10_000, 0);
            output.WriteLine($"minted: {mint}");
            await rpc.CallAsync("generatetoaddress", null, 1, mineTo);
        }

        var hd = new DigiDollarKeyDerivation(new Mnemonic(Mnemonic, Wordlist.English), network: "testnet");
        var receive = hd.Derive(DigiDollarChain.Receive, 0);
        var change = hd.Derive(DigiDollarChain.Change, 0);
        var receiveRd = DigiDollarAddressValidator.Encode(receive.OutputKey, "regtest");

        var feeKey = new Key();
        var feeScript = feeKey.PubKey.WitHash.ScriptPubKey;
        var feeAddress = feeKey.PubKey.WitHash.GetAddress(DigiByteNetwork.Regtest).ToString();

        var ddFundTxid = (await rpc.CallAsync("senddigidollar", NodeWallet, receiveRd, 500))!["txid"]!.GetValue<string>();
        var dgbFundTxid = (await rpc.CallAsync("sendtoaddress", NodeWallet, feeAddress, 1.0m)).GetValue<string>();
        await rpc.CallAsync("generatetoaddress", null, 1, mineTo); // DD inputs must be confirmed

        var ddFund = await GetTxAsync(rpc, ddFundTxid);
        var ddVout = ddFund.Outputs.FindIndex(o => o.ScriptPubKey == DigiDollarScripts.CreateOutputScript(receive.OutputKey.ToBytes()));
        Assert.True(ddVout >= 0, "the node's DD send has no output to this wallet's receive key");
        Assert.Equal(Money.Zero, ddFund.Outputs[ddVout].Value);
        var ddCents = DdAmountOf(ddFund, ddVout);
        Assert.Equal(500, ddCents);

        var dgbFund = await GetTxAsync(rpc, dgbFundTxid);
        var feeVout = dgbFund.Outputs.FindIndex(o => o.ScriptPubKey == feeScript);
        Assert.True(feeVout >= 0);

        // --- wallet side: build and sign with the wallet's own code ---
        var nodeRecipientRd = (await rpc.CallAsync("getdigidollaraddress", NodeWallet)).GetValue<string>();
        Assert.True(DigiDollarAddressValidator.TryDecode(nodeRecipientRd, "regtest", out _, out var nodeKey));
        var nodeRecipientTd = DigiDollarAddressValidator.Encode(nodeKey, "testnet");

        var result = DigiDollarTransferBuilder.Build(new DdTransferRequest(
            "testnet",
            [new DdInput(ddFundTxid, ddVout, ddCents, receive)],
            [new DgbFeeInput(dgbFundTxid, (uint)feeVout, dgbFund.Outputs[feeVout].Value.Satoshi, feeKey)],
            nodeRecipientTd,
            300,
            change,
            feeScript,
            0));
        output.WriteLine($"built {result.Txid} fee={result.FeeSats} sat, DD change={result.DdChangeCents}");
        output.WriteLine(result.Hex);

        var accept = (await rpc.CallAsync("testmempoolaccept", null, new JsonArray(result.Hex)))!.AsArray()[0]!;
        Assert.True(accept["allowed"]!.GetValue<bool>(), $"node rejected the transfer: {accept}");

        var before = (await rpc.CallAsync("getdigidollarbalance", NodeWallet, nodeRecipientRd))!["total"]!.GetValue<long>();
        var sent = (await rpc.CallAsync("sendrawtransaction", null, result.Hex)).GetValue<string>();
        Assert.Equal(result.Txid, sent);
        await rpc.CallAsync("generatetoaddress", null, 1, mineTo);

        var confirmations = (await rpc.CallAsync("getrawtransaction", null, sent, true))!["confirmations"]!.GetValue<int>();
        Assert.True(confirmations >= 1);
        var after = (await rpc.CallAsync("getdigidollarbalance", NodeWallet, nodeRecipientRd))!["confirmed"]!.GetValue<long>();
        Assert.Equal(before + 300, after);
    }

    private static async Task EnsureWalletAsync(Rpc rpc)
    {
        var loaded = (await rpc.CallAsync("listwallets")).AsArray().Select(n => n!.GetValue<string>());
        if (loaded.Contains(NodeWallet)) return;
        try { await rpc.CallAsync("loadwallet", null, NodeWallet); }
        catch (InvalidOperationException) { await rpc.CallAsync("createwallet", null, NodeWallet); }
    }

    private static async Task<Transaction> GetTxAsync(Rpc rpc, string txid)
    {
        var hex = (await rpc.CallAsync("getrawtransaction", null, txid)).GetValue<string>();
        return Transaction.Parse(hex, DigiByteNetwork.Regtest);
    }

    /// <summary>The DD amount of output <paramref name="vout"/>: the n-th zero-value canonical P2TR output gets the n-th OP_RETURN amount.</summary>
    private static long DdAmountOf(Transaction tx, int vout)
    {
        var opReturn = tx.Outputs.Single(o => DigiDollarScripts.TryParseOpReturn(o.ScriptPubKey, out _, out _));
        DigiDollarScripts.TryParseOpReturn(opReturn.ScriptPubKey, out _, out var amounts);
        var position = tx.Outputs.Take(vout).Count(o => o.Value == Money.Zero && DigiDollarScripts.TryGetOutputKey(o.ScriptPubKey, out _));
        return amounts[position];
    }

    private sealed class Rpc : IDisposable
    {
        private readonly HttpClient _http;
        private readonly string _url;

        public Rpc(string url, string user, string password)
        {
            _url = url.TrimEnd('/');
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            _http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}")));
        }

        /// <summary>Calls <paramref name="method"/>, against <paramref name="wallet"/> when given. Throws on an RPC error.</summary>
        public async Task<JsonNode> CallAsync(string method, string? wallet = null, params object[] args)
        {
            var body = new JsonObject
            {
                ["jsonrpc"] = "1.0",
                ["id"] = "t002",
                ["method"] = method,
                ["params"] = JsonSerializer.SerializeToNode(args),
            };
            var url = wallet is null ? _url : $"{_url}/wallet/{wallet}";
            using var response = await _http.PostAsync(url, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
            if (json["error"] is JsonNode error && error.GetValueKind() != JsonValueKind.Null)
                throw new InvalidOperationException($"{method}: {error}");
            return json["result"]!;
        }

        public void Dispose() => _http.Dispose();
    }
}
