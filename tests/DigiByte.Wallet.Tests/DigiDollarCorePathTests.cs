using DigiByte.Crypto.KeyGeneration;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Storage;
using NBitcoin;

namespace DigiByte.Wallet.Tests;

/// <summary>
/// DigiByte Core's descriptor wallet keeps mainnet DD at <c>m/86'/0'/0'</c>; this wallet uses <c>m/86'/20'/0'</c>. The restore
/// scan also checks Core's path on mainnet so DD received by a Core wallet on the same seed is counted and spendable, while
/// receive addresses and DD change stay on the wallet's own path.
/// </summary>
public class DigiDollarCorePathTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
    private const string External = "DDexternalexternalexternalexternalexternal00";

    private sealed class Env
    {
        private int _funded;
        public TestMemoryStorage Storage { get; } = new();
        public FakeDdNodeApi Api { get; } = new();
        public FakeDdFeeSource Fees { get; } = new();
        public FakeSessionProvider Sessions { get; }
        public DigiDollarStore Store { get; }
        public DigiDollarService Service { get; }
        public DigiDollarKeyDerivation Hd => Sessions.Session!.Derivation!;
        public DigiDollarKeyDerivation CoreHd => Hd.WithCoinType(DigiDollarKeyDerivation.CoreMainnetCoinType);

        public Env(string network = "mainnet")
        {
            Sessions = FakeSessionProvider.Seed(network: network);
            Store = new DigiDollarStore(Storage, new TestAesCrypto());
            Service = new DigiDollarService(Sessions, Api, Store, Fees, () => Now);
        }

        public Task<DigiDollarState?> Saved() => Store.LoadAsync("w1", DigiDollarStore.DeriveStoreSecret(Hd.StorageKeyMaterial()));

        public (string Txid, DigiDollarKey Key) Fund(DigiDollarKeyDerivation hd, DigiDollarChain chain, int index, long cents)
        {
            var txid = (++_funded).ToString("x").PadLeft(64, 'a');
            var key = hd.Derive(chain, index);
            var address = hd.GetAddress(key);
            var script = DigiDollarScripts.CreateOutputScript(key.OutputKey.ToBytes()).ToHex();
            if (!Api.Utxos.TryGetValue(address, out var list)) Api.Utxos[address] = list = [];
            list.Add(new DigiDollarUtxo(txid, 0, address, cents, script, 0, 6, false));
            Api.History.Add(new DdHistoryEntry(txid, 900, Now.AddHours(-1), 6, null,
                [new DdAmountAt(External, cents)], [new DdAmountAt(address, cents)]));
            return (txid, key);
        }
    }

    private static string Recipient()
    {
        var other = FakeSessionProvider.Derivation("mainnet", passphrase: "someone-else");
        return other.GetAddress(other.Derive(DigiDollarChain.Receive, 0));
    }

    [Fact]
    public async Task Scan_FindsDdOnCoresMainnetPath_AndCountsIt_ButNeverHandsItOut()
    {
        var env = new Env();
        env.Fund(env.Hd, DigiDollarChain.Receive, 0, 1000);
        env.Fund(env.CoreHd, DigiDollarChain.Receive, 2, 500);
        env.Fund(env.CoreHd, DigiDollarChain.Change, 0, 250);

        var d = await env.Service.RefreshAsync();

        Assert.Equal(1750, d.Balance!.ConfirmedCents);
        var saved = (await env.Saved())!;
        var core = saved.Addresses.Where(a => a.CoinType == DigiDollarKeyDerivation.CoreMainnetCoinType).ToList();
        Assert.Equal(3, core.Count(a => a.Chain == DigiDollarChain.Receive)); // 0..2
        Assert.Single(core, a => a.Chain == DigiDollarChain.Change);
        Assert.Equal(env.CoreHd.GetAddress(env.CoreHd.Derive(DigiDollarChain.Receive, 2)),
            core.Single(a => a.Chain == DigiDollarChain.Receive && a.Index == 2).Address);

        // Receive list and next receive index are the wallet's own path only.
        Assert.All(d.Addresses, a => Assert.Null(a.CoinType));
        Assert.Single(d.Addresses);
        Assert.Equal(1, saved.Account.NextReceiveIndex);
        var fresh = await env.Service.NewReceiveAddressAsync();
        Assert.Null(fresh.CoinType);
        Assert.Equal(env.Hd.GetAddress(env.Hd.Derive(DigiDollarChain.Receive, 1)), fresh.Address);
    }

    [Fact]
    public async Task Scan_NothingOnCoresPath_AddsNoAddresses()
    {
        var env = new Env();
        env.Fund(env.Hd, DigiDollarChain.Receive, 0, 1000);

        await env.Service.RefreshAsync();

        Assert.DoesNotContain((await env.Saved())!.Addresses, a => a.CoinType is not null);
        // own path: 20 + 20, then receive index 20 (the gap moved past index 0); Core's path: 20 + 20, once
        Assert.Equal([40, 1, 40], env.Api.HistoryBatchSizes.Take(3));
    }

    [Fact]
    public async Task Testnet_DoesNotScanASecondPath()
    {
        var env = new Env("testnet"); // Core and this wallet both use m/86'/1'/0' there
        await env.Service.RefreshAsync();

        Assert.Equal(40, env.Api.HistoryBatchSizes.Sum());
    }

    [Fact]
    public async Task Send_SpendsCorePathDd_WithTheCoreKey_AndChangeGoesToTheOwnPath()
    {
        var env = new Env();
        var (txid, coreKey) = env.Fund(env.CoreHd, DigiDollarChain.Receive, 0, 500);
        var fee = env.Fees.Add(1, 50_000_000);
        await env.Service.RefreshAsync();

        var result = await env.Service.SendAsync(Recipient(), 300);

        Assert.Equal(300, result.AmountCents);
        var tx = Transaction.Parse(env.Api.Broadcasts.Single(), DigiByteNetwork.Mainnet);
        Assert.Equal(txid, tx.Inputs[0].PrevOut.Hash.ToString());

        // The DD input verifies against the Core-path key.
        var spent = new[]
        {
            new TxOut(Money.Zero, DigiDollarScripts.CreateOutputScript(coreKey.OutputKey.ToBytes())),
            new TxOut(Money.Satoshis(fee.ValueSats), fee.PrivateKey.PubKey.WitHash.ScriptPubKey),
        };
        var hash = tx.GetSignatureHashTaproot(tx.PrecomputeTransactionData(spent), new TaprootExecutionData(0));
        Assert.True(TaprootSignature.TryParse(tx.Inputs[0].WitScript[0], out var sig));
        Assert.True(coreKey.OutputKey.VerifySignature(hash, sig!.SchnorrSignature));

        // $2.00 change lands on the wallet's own change chain, not Core's.
        var ownChange = env.Hd.Derive(DigiDollarChain.Change, 0);
        Assert.Contains(tx.Outputs, o => o.ScriptPubKey == DigiDollarScripts.CreateOutputScript(ownChange.OutputKey.ToBytes()));
        var saved = (await env.Saved())!;
        Assert.Contains(saved.Addresses, a => a.CoinType is null && a.Chain == DigiDollarChain.Change && a.Index == 0);
    }
}
