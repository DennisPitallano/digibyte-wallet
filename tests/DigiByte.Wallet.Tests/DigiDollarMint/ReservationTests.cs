using DigiByte.Crypto.KeyGeneration;
using DigiByte.Crypto.Networks;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Storage;
using NBitcoin;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>
/// T020: coins held by a pending mint attempt or a pending redeem are never picked by a DigiDollar send (spec 016 FR-007).
/// The DGB send needs no extra rule: a mint or redeem is in the mempool once it is broadcast, and the DGB send's coin list
/// already leaves out outputs the mempool spends.
/// </summary>
public class ReservationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private sealed class Env
    {
        public TestMemoryStorage Storage { get; } = new();
        public FakeDdNodeApi Api { get; } = new();
        public FakeDdFeeSource Fees { get; } = new();
        public FakeSessionProvider Sessions { get; } = FakeSessionProvider.Seed();
        public DigiDollarStore Store { get; }
        public DigiDollarService Service { get; }
        public DigiDollarKeyDerivation Hd => Sessions.Session!.Derivation!;
        private int _funded;

        public Env()
        {
            Store = new DigiDollarStore(Storage, new TestAesCrypto());
            Service = new DigiDollarService(Sessions, Api, Store, Fees, () => Now);
        }

        public string Secret => DigiDollarStore.DeriveStoreSecret(Hd.StorageKeyMaterial());

        public string Fund(int index, long cents)
        {
            var txid = (++_funded).ToString("x").PadLeft(64, 'a');
            var address = Hd.GetAddress(Hd.Derive(DigiDollarChain.Receive, index));
            if (!Api.Utxos.TryGetValue(address, out var list)) Api.Utxos[address] = list = [];
            list.Add(new DigiDollarUtxo(txid, 0, address, cents, "5120" + new string('a', 64), 0, 6, false));
            Api.History.Add(new DdHistoryEntry(txid, 900, Now.AddHours(-1), 6, null,
                [new DdAmountAt("TDexternalexternalexternalexternalexternal00", cents)], [new DdAmountAt(address, cents)]));
            return txid;
        }

        public async Task ReserveAsync(Func<DigiDollarState, DigiDollarState> change)
        {
            var state = await Store.LoadAsync("w1", Secret);
            await Store.SaveAsync(change(state!), Secret);
        }
    }

    private static string Recipient()
    {
        var other = FakeSessionProvider.Derivation("testnet", passphrase: "someone-else");
        return other.GetAddress(other.Derive(DigiDollarChain.Receive, 0));
    }

    private static MintAttempt PendingMint(params DdOutpoint[] coins) => new()
    {
        Txid = new string('b', 64), RawTxHex = "00", OwnerIndex = 9, OwnerCoinType = 1, OwnerKeyHex = new string('c', 64),
        AmountCents = 10_000, Tier = 0, CollateralSats = 1, FeeSats = 10_000_000, BuildHeight = 1000, UnlockHeight = 1340,
        LastMinableHeight = 1100, SpentCoins = coins, CreatedAt = Now,
    };

    private static IEnumerable<DdOutpoint> InputsOf(string hex) =>
        Transaction.Parse(hex, DigiByteNetwork.Testnet).Inputs
            .Select(i => new DdOutpoint(i.PrevOut.Hash.ToString(), (int)i.PrevOut.N));

    [Fact]
    public async Task ADgbCoinHeldByAPendingMint_IsNeverPickedToPayADigiDollarSendFee()
    {
        var env = new Env();
        env.Fund(0, 5_000);
        var held = env.Fees.Add(1, 50_000_000);
        var free = env.Fees.Add(2, 50_000_000);
        await env.Service.RefreshAsync();
        await env.ReserveAsync(s => s with { MintAttempts = [PendingMint(new DdOutpoint(held.Txid, (int)held.Vout))] });

        await env.Service.SendAsync(Recipient(), 1_000);

        var inputs = InputsOf(Assert.Single(env.Api.Broadcasts)).ToList();
        Assert.DoesNotContain(new DdOutpoint(held.Txid, (int)held.Vout), inputs);
        Assert.Contains(new DdOutpoint(free.Txid, (int)free.Vout), inputs);
    }

    [Fact]
    public async Task OnlyHeldDgb_LeavesTheSendWithoutAFee()
    {
        var env = new Env();
        env.Fund(0, 5_000);
        var held = env.Fees.Add(1, 50_000_000);
        await env.Service.RefreshAsync();
        await env.ReserveAsync(s => s with { MintAttempts = [PendingMint(new DdOutpoint(held.Txid, (int)held.Vout))] });

        var check = await env.Service.CheckSendAsync(Recipient(), 1_000);

        Assert.Equal(DdSendIssue.InsufficientDgbFee, check.Issue);
    }

    [Fact]
    public async Task AnExpiredOrMinedAttempt_ReleasesItsCoins()
    {
        var env = new Env();
        env.Fund(0, 5_000);
        var held = env.Fees.Add(1, 50_000_000);
        await env.Service.RefreshAsync();
        var attempt = PendingMint(new DdOutpoint(held.Txid, (int)held.Vout)) with
        {
            State = MintAttemptState.Expired, ExpiredReason = MintExpiredReason.WindowPassed,
        };
        await env.ReserveAsync(s => s with { MintAttempts = [attempt] });

        var check = await env.Service.CheckSendAsync(Recipient(), 1_000);

        Assert.Equal(DdSendIssue.None, check.Issue);
    }

    [Fact]
    public async Task DigiDollarAndDgbHeldByAPendingRedeem_AreNeverPickedByASend()
    {
        var env = new Env();
        var burning = env.Fund(0, 5_000);
        var spare = env.Fund(1, 5_000);
        var redeemFee = env.Fees.Add(1, 50_000_000);
        var free = env.Fees.Add(2, 50_000_000);
        await env.Service.RefreshAsync();
        var redeem = new PendingRedeem
        {
            Txid = new string('e', 64), RawTxHex = "00", Vault = new VaultKey(new string('b', 64), 0), BurnCents = 5_000,
            ReservedDdInputs = [new DdOutpoint(burning, 0)],
            ReservedFeeInputs = [new DdOutpoint(redeemFee.Txid, (int)redeemFee.Vout)],
            BroadcastHeight = 1000,
        };
        await env.ReserveAsync(s => s with { PendingRedeems = [redeem] });

        await env.Service.SendAsync(Recipient(), 1_000);

        var inputs = InputsOf(Assert.Single(env.Api.Broadcasts)).ToList();
        Assert.DoesNotContain(new DdOutpoint(burning, 0), inputs);
        Assert.Contains(new DdOutpoint(spare, 0), inputs);
        Assert.DoesNotContain(new DdOutpoint(redeemFee.Txid, (int)redeemFee.Vout), inputs);
        Assert.Contains(new DdOutpoint(free.Txid, (int)free.Vout), inputs);
    }

    [Fact]
    public async Task HeldDigiDollar_DoesNotCountAsSpendable()
    {
        var env = new Env();
        var burning = env.Fund(0, 5_000);
        env.Fees.Add(2, 50_000_000);
        await env.Service.RefreshAsync();
        await env.ReserveAsync(s => s with
        {
            PendingRedeems =
            [
                new PendingRedeem
                {
                    Txid = new string('e', 64), RawTxHex = "00", Vault = new VaultKey(new string('b', 64), 0), BurnCents = 5_000,
                    ReservedDdInputs = [new DdOutpoint(burning, 0)], ReservedFeeInputs = [], BroadcastHeight = 1000,
                },
            ],
        });

        var check = await env.Service.CheckSendAsync(Recipient(), 1_000);

        Assert.Equal(DdSendIssue.InsufficientDd, check.Issue);
    }
}
