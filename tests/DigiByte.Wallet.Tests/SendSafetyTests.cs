using System.Net;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Crypto.Networks;
using DigiByte.Crypto.Transactions;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Storage;
using DigiByte.Web.Services;
using NBitcoin;

namespace DigiByte.Wallet.Tests;

/// <summary>
/// What the wallet says about a payment has to be true: sent, not sent, or not known yet. Broadcasts run through the real
/// fallback service and explorer clients over a simulated network; no request leaves the test.
/// </summary>
public class SendSafetyTests
{
    private static readonly Network Net = DigiByteNetwork.Mainnet;
    private const string InMempool = """sendrawtransaction RPC error: {"code":-27,"message":"txn-already-in-mempool"}""";

    // ─── The simulated network ───

    /// <summary>One explorer pair (Esplora, then Blockbook) and a node that is down for good unless told otherwise.</summary>
    private sealed class Net0 : HttpMessageHandler
    {
        public Func<HttpResponseMessage> EsploraBroadcast { get; set; } = () => Text(HttpStatusCode.OK, "accepted");
        public Func<HttpResponseMessage> BlockbookBroadcast { get; set; } = () => Text(HttpStatusCode.ServiceUnavailable, "");
        public Func<string, HttpResponseMessage> Utxos { get; set; } = _ => Text(HttpStatusCode.OK, "[]");
        public bool EsploraKnowsTx { get; set; }
        public string Outspends { get; set; } = "[]";
        public List<byte[]> Broadcasts { get; } = [];
        public int Lookups { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.RequestUri.Host == "node.test") return Text(HttpStatusCode.NotFound, "");
            if (path.Contains("/sendtx/")) return BlockbookBroadcast();
            if (path.EndsWith("/api/tx") && request.Method == HttpMethod.Post)
            {
                Broadcasts.Add(Convert.FromHexString(await request.Content!.ReadAsStringAsync(ct)));
                return EsploraBroadcast();
            }
            if (path.EndsWith("/outspends")) return Text(HttpStatusCode.OK, Outspends);
            if (path.EndsWith("/tip/height")) return Text(HttpStatusCode.OK, "1000");
            if (path.Contains("/api/tx/"))
            {
                Lookups++;
                var id = path[(path.LastIndexOf('/') + 1)..];
                return EsploraKnowsTx ? Text(HttpStatusCode.OK, $$$"""{"txid":"{{{id}}}","fee":1,"status":{"confirmed":false}}""") : Text(HttpStatusCode.NotFound, "");
            }
            return path.EndsWith("/utxo") ? Utxos(path.Split('/')[^2]) : Text(HttpStatusCode.NotFound, "");
        }
    }

    private static HttpResponseMessage Text(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body) };

    private static HttpResponseMessage Dropped() => throw new HttpRequestException("TypeError: Failed to fetch");

    private static FallbackBlockchainService Chain(Net0 net)
    {
        var http = new HttpClient(net);
        return new FallbackBlockchainService(new NodeApiBlockchainService(http, "http://node.test"),
            [new BlockchainApiService(http), new BlockbookApiService(http, "https://blockbook.test")], http, isDevelopment: false)
        {
            BroadcastLookupDelays = [TimeSpan.Zero, TimeSpan.Zero],
        };
    }

    private static string Coins(params (long Satoshis, bool Confirmed)[] coins) => "[" + string.Join(",", coins.Select((c, i) =>
        $$$"""{"txid":"{{{new string((char)('a' + i % 6), 64)}}}","vout":{{{i}}},"value":{{{c.Satoshis}}},"status":{"confirmed":{{{(c.Confirmed ? "true" : "false")}}}}}""")) + "]";

    private static async Task<(WalletService Wallet, TransactionTracker Tracker)> WalletAsync(Net0 net, params (long, bool)[] coins) => await WalletAsync(net, new Memory(), coins);

    private static async Task<(WalletService Wallet, TransactionTracker Tracker)> WalletAsync(Net0 net, Memory storage, params (long, bool)[] coins)
    {
        var tracker = new TransactionTracker(storage);
        var wallet = new WalletService(new WalletKeyStore(storage), new PlainCrypto(), Chain(net), tracker);
        wallet.SetNetworkMode("mainnet");
        await wallet.CreateWalletAsync("Test", new Mnemonic(Wordlist.English, WordCount.Twelve).ToString(), "123456");
        var funded = await wallet.GetReceivingAddressAsync();
        if (coins.Length > 0)
            net.Utxos = a => Text(HttpStatusCode.OK, a == funded ? Coins(coins) : "[]");
        return (wallet, tracker);
    }

    private static string NewAddress(ScriptPubKeyType type = ScriptPubKeyType.Segwit) => new Key().PubKey.GetAddress(type, Net).ToString();

    private static readonly (long, bool)[] TwoCoins = [(500_000_000, true), (300_000_000, true)];

    // ─── 1. Broadcast answers ───

    [Fact]
    public async Task Lost_reply_then_already_in_mempool_is_a_success_and_is_recorded()
    {
        var net = new Net0 { EsploraBroadcast = Dropped, BlockbookBroadcast = () => Text(HttpStatusCode.BadRequest, """{"error":"-27: txn-already-in-mempool"}""") };
        var (wallet, tracker) = await WalletAsync(net, TwoCoins);

        var txId = await wallet.SendAsync(NewAddress(), 1m, null, 100);

        Assert.Equal(Transaction.Load(net.Broadcasts.Single(), Net).GetHash().ToString(), txId);
        Assert.Equal(txId, Assert.Single(await tracker.GetAllAsync()).TxId);
        Assert.Empty(wallet.UncertainSends);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task Lost_reply_is_a_success_when_the_lookup_finds_the_payment(bool batch)
    {
        var net = new Net0 { EsploraBroadcast = Dropped, EsploraKnowsTx = true };
        var (wallet, tracker) = await WalletAsync(net, TwoCoins);

        await SendAsync(wallet, batch);

        Assert.Single(await tracker.GetAllAsync());
        Assert.Empty(wallet.UncertainSends);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task Lost_reply_that_no_lookup_settles_is_unknown_never_unsent(bool batch)
    {
        var net = new Net0 { EsploraBroadcast = Dropped };
        var (wallet, tracker) = await WalletAsync(net, TwoCoins);

        var ex = await Assert.ThrowsAsync<BroadcastException>(() => SendAsync(wallet, batch));

        Assert.Equal(BroadcastFailure.Unknown, ex.Failure);
        Assert.True(SendMessages.MaybeSent(ex));
        Assert.Equal("send.unsure.body", SendMessages.Failure(ex).Key);
        Assert.True(net.Lookups > 0);
        Assert.Equal(ex.TxId, Assert.Single(wallet.UncertainSends).TxId);
        Assert.Empty(await tracker.GetAllAsync());
    }

    [Fact]
    public async Task Checking_an_unknown_payment_again_only_ever_sends_the_same_bytes()
    {
        var net = new Net0 { EsploraBroadcast = Dropped };
        var (wallet, tracker) = await WalletAsync(net, TwoCoins);
        var ex = await Assert.ThrowsAsync<BroadcastException>(() => SendAsync(wallet, batch: false));

        Assert.Equal(UncertainSendState.Unclear, (await wallet.CheckUncertainSendAsync(ex.TxId!, sendAgain: false)).State);
        Assert.Single(net.Broadcasts);
        Assert.Equal(UncertainSendState.Unclear, (await wallet.CheckUncertainSendAsync(ex.TxId!, sendAgain: true)).State);
        net.EsploraBroadcast = () => Text(HttpStatusCode.BadRequest, InMempool);
        Assert.Equal(UncertainSendState.Sent, (await wallet.CheckUncertainSendAsync(ex.TxId!, sendAgain: true)).State);

        Assert.All(net.Broadcasts, b => Assert.Equal(net.Broadcasts[0], b));
        Assert.Equal(ex.TxId, Assert.Single(await tracker.GetAllAsync()).TxId);
        Assert.Empty(wallet.UncertainSends);
        await wallet.CheckUncertainSendAsync(ex.TxId!, sendAgain: true); // settled: not recorded or sent twice
        Assert.Equal(3, net.Broadcasts.Count);
        Assert.Single(await tracker.GetAllAsync());
    }

    [Theory]
    [InlineData("""{"code":-26,"message":"dust"}""", "send.error.dust")]
    [InlineData("""{"code":-26,"message":"min relay fee not met, 10 < 100"}""", "send.error.fee_too_low")]
    [InlineData("""{"code":-25,"message":"bad-txns-inputs-missingorspent"}""", "send.error.inputs_spent")]
    [InlineData("some-new-reason-42", "send.error.rejected")]
    public async Task A_real_refusal_reaches_the_user_with_its_reason(string answer, string key)
    {
        var refused = () => Text(HttpStatusCode.BadRequest, "sendrawtransaction RPC error: " + answer);
        var (wallet, tracker) = await WalletAsync(new Net0 { EsploraBroadcast = refused, BlockbookBroadcast = refused }, TwoCoins);

        var ex = await Assert.ThrowsAsync<BroadcastException>(() => SendAsync(wallet, batch: false));

        Assert.Equal(BroadcastFailure.Rejected, ex.Failure);
        Assert.False(SendMessages.MaybeSent(ex));
        var message = SendMessages.Failure(ex);
        Assert.Equal(key, message.Key);
        if (key == "send.error.rejected") Assert.Equal(["some-new-reason-42"], message.Args);
        Assert.Empty(wallet.UncertainSends);
        Assert.Empty(await tracker.GetAllAsync());
    }

    [Fact]
    public async Task A_refusal_after_a_lost_reply_is_still_unknown()
    {
        var net = new Net0 { EsploraBroadcast = Dropped, BlockbookBroadcast = () => Text(HttpStatusCode.BadRequest, """{"error":"-25: bad-txns-inputs-missingorspent"}""") };
        var (wallet, _) = await WalletAsync(net, TwoCoins);

        var ex = await Assert.ThrowsAsync<BroadcastException>(() => SendAsync(wallet, batch: false));

        Assert.Equal(BroadcastFailure.Unknown, ex.Failure);
        Assert.Contains("missingorspent", ex.Reason);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, BroadcastReply.Meaning.NotSent)]
    [InlineData(HttpStatusCode.ServiceUnavailable, BroadcastReply.Meaning.Unclear)]
    [InlineData(HttpStatusCode.GatewayTimeout, BroadcastReply.Meaning.Unclear)]
    [InlineData(HttpStatusCode.TooManyRequests, BroadcastReply.Meaning.Unclear)]
    [InlineData(HttpStatusCode.BadRequest, BroadcastReply.Meaning.Unclear)]
    public void An_answer_without_a_reason_proves_only_what_its_status_says(HttpStatusCode status, BroadcastReply.Meaning meaning) =>
        Assert.Equal(meaning, BroadcastReply.Read(new BroadcastReplyException("Broadcast failed: ", status)));

    // ─── 1b. Unclear payments outlive the app ───

    /// <summary>The app after a reload: nothing left but its storage, unlocked again.</summary>
    private static async Task<(WalletService Wallet, TransactionTracker Tracker)> ReloadAsync(Net0 net, Memory storage)
    {
        var tracker = new TransactionTracker(storage);
        var wallet = new WalletService(new WalletKeyStore(storage), new PlainCrypto(), Chain(net), tracker);
        wallet.SetNetworkMode("mainnet");
        Assert.Empty(wallet.UncertainSends);
        Assert.True(await wallet.UnlockWalletAsync((await wallet.GetAllWalletsAsync()).First().Id, "123456"));
        await wallet.LoadUncertainSendsAsync();
        return (wallet, tracker);
    }

    private static async Task<string> UnclearAsync(WalletService wallet, bool batch = false) =>
        (await Assert.ThrowsAsync<BroadcastException>(() => SendAsync(wallet, batch))).TxId!;

    private static string[] Entries(Memory storage) => storage.Items.Keys.Where(k => k.StartsWith("uncertain_send_")).ToArray();

    [Theory, InlineData(false), InlineData(true)]
    public async Task An_unclear_payment_survives_a_reload_and_is_settled_with_the_same_bytes(bool batch)
    {
        var net = new Net0 { EsploraBroadcast = Dropped };
        var storage = new Memory();
        var (first, _) = await WalletAsync(net, storage, TwoCoins);
        var txId = await UnclearAsync(first, batch);

        var (wallet, tracker) = await ReloadAsync(net, storage);
        var send = Assert.Single(wallet.UncertainSends);
        Assert.Equal((txId, batch ? 2 : 1, batch ? 3m : 1m), (send.TxId, send.Recipients, send.AmountDgb));
        Assert.Equal(first.UncertainSends[0].Address, send.Address);

        net.EsploraBroadcast = () => Text(HttpStatusCode.BadRequest, InMempool);
        Assert.Equal(UncertainSendState.Sent, (await wallet.CheckUncertainSendAsync(txId, sendAgain: true)).State);

        Assert.Equal(net.Broadcasts[0], net.Broadcasts[^1]);
        Assert.Equal(txId, Assert.Single(await tracker.GetAllAsync()).TxId);
        Assert.Empty(wallet.UncertainSends);
        Assert.Empty(Entries(storage));
        Assert.Empty((await ReloadAsync(net, storage)).Wallet.UncertainSends);
    }

    [Fact]
    public async Task A_payment_is_already_saved_while_it_is_on_its_way_but_not_called_unclear_yet()
    {
        var net = new Net0();
        var storage = new Memory();
        var (wallet, _) = await WalletAsync(net, storage, TwoCoins);
        var savedMeanwhile = 0;
        net.EsploraBroadcast = () => { savedMeanwhile = Entries(storage).Length; return Text(HttpStatusCode.OK, "accepted"); };

        await SendAsync(wallet, batch: false);

        Assert.Equal(1, savedMeanwhile); // closing the app right then would still leave it
        Assert.Empty(Entries(storage));
        Assert.Empty(wallet.UncertainSends);
    }

    [Fact]
    public async Task A_refused_payment_leaves_nothing_behind()
    {
        var refused = () => Text(HttpStatusCode.BadRequest, """sendrawtransaction RPC error: {"code":-26,"message":"dust"}""");
        var storage = new Memory();
        var (wallet, _) = await WalletAsync(new Net0 { EsploraBroadcast = refused, BlockbookBroadcast = refused }, storage, TwoCoins);

        await UnclearAsync(wallet);

        Assert.Empty(Entries(storage));
        Assert.Empty(wallet.UncertainSends);
    }

    [Fact]
    public async Task Two_unclear_payments_are_both_kept_and_settled_one_by_one()
    {
        var net = new Net0 { EsploraBroadcast = Dropped };
        var storage = new Memory();
        var (first, _) = await WalletAsync(net, storage, TwoCoins);
        var a = await UnclearAsync(first);
        var b = await UnclearAsync(first, batch: true);

        var (wallet, tracker) = await ReloadAsync(net, storage);
        Assert.Equal([a, b], wallet.UncertainSends.Select(s => s.TxId));
        net.EsploraKnowsTx = true;
        Assert.Equal(UncertainSendState.Sent, (await wallet.CheckUncertainSendAsync(b, sendAgain: false)).State);

        Assert.Equal(a, Assert.Single(wallet.UncertainSends).TxId);
        Assert.Equal(a, Assert.Single((await ReloadAsync(net, storage)).Wallet.UncertainSends).TxId);
        Assert.Equal(b, Assert.Single(await tracker.GetAllAsync()).TxId);
    }

    [Fact]
    public async Task Storage_that_fails_never_turns_a_sent_payment_into_an_error()
    {
        var net = new Net0();
        var storage = new Memory();
        var (wallet, _) = await WalletAsync(net, storage, TwoCoins);
        storage.Broken = k => k.StartsWith("uncertain_send_");

        await wallet.SendAsync(NewAddress(), 1m, null, 200);

        Assert.Single(net.Broadcasts);
        await wallet.LoadUncertainSendsAsync();
        Assert.Empty(wallet.UncertainSends);

        // An unclear one is still shown for as long as the app is open.
        net.EsploraBroadcast = Dropped;
        var unclear = await UnclearAsync(wallet);
        await wallet.LoadUncertainSendsAsync();
        Assert.Equal(unclear, Assert.Single(wallet.UncertainSends).TxId);
    }

    [Fact]
    public async Task An_entry_that_could_not_be_removed_does_not_come_back_as_unclear()
    {
        var storage = new Memory();
        var (wallet, _) = await WalletAsync(new Net0(), storage, TwoCoins);
        storage.KeepEntries = true;
        await SendAsync(wallet, batch: false);
        Assert.Single(Entries(storage));

        storage.KeepEntries = false;
        await wallet.LoadUncertainSendsAsync();

        Assert.Empty(wallet.UncertainSends);
        Assert.Empty(Entries(storage));
    }

    [Fact]
    public async Task Damaged_entries_are_passed_over_and_the_good_one_still_shows()
    {
        var net = new Net0 { EsploraBroadcast = Dropped };
        var storage = new Memory();
        var (first, _) = await WalletAsync(net, storage, TwoCoins);
        var txId = await UnclearAsync(first);
        var good = Assert.Single(Entries(storage));
        var prefix = good[..^64];
        storage.Items[prefix + "x"] = "{not json";
        storage.Items[prefix + "y"] = "null";
        storage.Items[prefix + "z"] = "{}";
        storage.Items[prefix + new string('a', 64)] = storage.Items[good].Replace(txId, new string('a', 64)); // bytes of another payment

        var (wallet, _) = await ReloadAsync(net, storage);

        Assert.Equal(txId, Assert.Single(wallet.UncertainSends).TxId);
        net.EsploraBroadcast = () => Text(HttpStatusCode.OK, "accepted");
        await SendAsync(wallet, batch: false); // and sending still works
    }

    [Fact]
    public async Task Each_wallet_and_network_shows_only_its_own_and_removing_a_wallet_removes_them()
    {
        var net = new Net0 { EsploraBroadcast = Dropped };
        var storage = new Memory();
        var (wallet, _) = await WalletAsync(net, storage, TwoCoins);
        var one = wallet.ActiveWallet!.Id;
        await UnclearAsync(wallet);
        storage.Items[$"uncertain_send_{one}_damaged"] = "{";

        wallet.SetNetworkMode("testnet");
        Assert.Empty(wallet.UncertainSends);
        wallet.SetNetworkMode("mainnet");

        await wallet.CreateWalletAsync("Other", new Mnemonic(Wordlist.English, WordCount.Twelve).ToString(), "123456");
        await wallet.LoadUncertainSendsAsync();
        Assert.Empty(wallet.UncertainSends);
        await wallet.SwitchWalletAsync(one);
        Assert.Single(wallet.UncertainSends);

        await wallet.DeleteWalletAsync(one);
        Assert.Empty(wallet.UncertainSends);
        Assert.Empty(Entries(storage));
    }

    private static string SpentBy(string txId, int height) =>
        "[" + string.Join(",", Enumerable.Repeat($$$"""{"spent":true,"txid":"{{{txId}}}","vin":0,"status":{"confirmed":true,"block_height":{{{height}}}}}""", 3)) + "]";

    [Fact]
    public async Task A_payment_whose_coin_is_gone_for_good_can_be_let_go_and_is_not_sent_again()
    {
        var net = new Net0 { EsploraBroadcast = Dropped };
        var storage = new Memory();
        var (wallet, tracker) = await WalletAsync(net, storage, TwoCoins);
        var txId = await UnclearAsync(wallet);
        var other = new string('f', 64);

        Assert.False(await wallet.ForgetUncertainSendAsync(txId)); // nothing proven yet
        net.Outspends = SpentBy(other, 996); // 5 confirmations: could still be undone
        Assert.Equal(UncertainSendState.Unclear, (await wallet.CheckUncertainSendAsync(txId, sendAgain: true)).State);
        Assert.False(await wallet.ForgetUncertainSendAsync(txId));

        var sent = net.Broadcasts.Count;
        net.Outspends = SpentBy(other, 995);
        var check = await wallet.CheckUncertainSendAsync(txId, sendAgain: true);

        Assert.Equal((UncertainSendState.CoinSpent, other, true), (check.State, check.OtherTxId, check.CanForget));
        Assert.Equal(sent, net.Broadcasts.Count);
        Assert.Single(wallet.UncertainSends); // stays until the user removes it
        Assert.True(await wallet.ForgetUncertainSendAsync(txId));
        Assert.Empty(wallet.UncertainSends);
        Assert.Empty(Entries(storage));
        Assert.Empty(await tracker.GetAllAsync());
    }

    [Fact]
    public async Task A_coin_spent_by_the_payment_itself_never_counts_as_gone()
    {
        var net = new Net0 { EsploraBroadcast = Dropped };
        var (wallet, _) = await WalletAsync(net, TwoCoins);
        var txId = await UnclearAsync(wallet);
        net.Outspends = SpentBy(txId, 10);

        Assert.Equal(UncertainSendState.Unclear, (await wallet.CheckUncertainSendAsync(txId, sendAgain: true)).State);
    }

    [Theory, InlineData(2, false), InlineData(30, true)]
    public async Task A_refusal_lets_a_payment_go_only_when_it_is_over_a_day_old(int hoursOld, bool canForget)
    {
        var net = new Net0 { EsploraBroadcast = Dropped };
        var storage = new Memory();
        var (first, _) = await WalletAsync(net, storage, TwoCoins);
        var txId = await UnclearAsync(first);
        var key = Assert.Single(Entries(storage));
        var saved = System.Text.Json.JsonSerializer.Deserialize<UncertainSend>(storage.Items[key])!;
        storage.Items[key] = System.Text.Json.JsonSerializer.Serialize(saved with { StartedUtc = DateTime.UtcNow.AddHours(-hoursOld) });
        var refused = () => Text(HttpStatusCode.BadRequest, """sendrawtransaction RPC error: {"code":-25,"message":"bad-txns-inputs-missingorspent"}""");
        net.EsploraBroadcast = net.BlockbookBroadcast = refused;
        var (wallet, _) = await ReloadAsync(net, storage);

        var check = await wallet.CheckUncertainSendAsync(txId, sendAgain: true);

        Assert.Equal(canForget, check.CanForget);
        if (canForget) Assert.Contains("missingorspent", check.Reason);
        Assert.Equal(canForget, await wallet.ForgetUncertainSendAsync(txId));
    }

    // ─── 2. Coin reads ───

    [Theory, InlineData(false), InlineData(true)]
    public async Task A_failed_coin_read_says_so_and_never_that_the_funds_are_gone(bool batch)
    {
        var net = new Net0 { Utxos = _ => Dropped() };
        var (wallet, _) = await WalletAsync(net);

        var ex = await Assert.ThrowsAsync<CoinReadException>(() => SendAsync(wallet, batch));

        Assert.Equal("send.error.coins_unread", SendMessages.Failure(ex).Key);
        Assert.Empty(net.Broadcasts);
        await Assert.ThrowsAsync<CoinReadException>(() => wallet.GetSpendableCoinsAsync());
        await Assert.ThrowsAsync<CoinReadException>(() => wallet.QuoteSendAsync([(NewAddress(), 1m)], null, 200));
    }

    [Fact]
    public async Task A_failed_balance_read_is_an_error_and_never_zero()
    {
        var (wallet, _) = await WalletAsync(new Net0()); // it answers for coins and broadcasts only, so no balance can be read

        await Assert.ThrowsAnyAsync<Exception>(() => wallet.GetBalanceAsync());
    }

    [Fact]
    public async Task One_unread_address_fails_the_read_instead_of_hiding_its_coins()
    {
        var net = new Net0();
        var (wallet, _) = await WalletAsync(net);
        var funded = await wallet.GetReceivingAddressAsync();
        net.Utxos = a => a == funded ? Dropped() : Text(HttpStatusCode.OK, "[]");

        await Assert.ThrowsAsync<CoinReadException>(() => SendAsync(wallet, batch: false));
    }

    [Fact]
    public async Task An_empty_wallet_is_still_called_empty()
    {
        var (wallet, _) = await WalletAsync(new Net0());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => SendAsync(wallet, batch: false));

        Assert.Equal("send.error.no_coins", SendMessages.Failure(ex).Key);
    }

    // ─── 3. Spending limit ───

    [Fact]
    public async Task A_blocking_limit_gives_the_form_a_reason_to_show()
    {
        var storage = new Memory();
        var limits = new SpendingLimitService(storage, new TransactionTracker(storage));
        await limits.SaveSettingsAsync("w", new SpendingLimitSettings { Enabled = true, DailyLimitDgb = 10, HardBlock = true });

        var l = await LocaleAsync();
        var blocked = SendMessages.Limit(await limits.CheckLimitAsync("w", 12.5m), 12.5m, l);

        Assert.Equal("send.limit.blocked", blocked!.Key);
        Assert.Contains("daily", blocked.In(l));
        Assert.Null(SendMessages.Limit(await limits.CheckLimitAsync("w", 1m), 1m, l));
    }

    [Fact]
    public void Every_message_has_its_words_in_every_locale_file()
    {
        var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/DigiByte.Web"));
        var used = new[] { "Services/SendMessages.cs", "Pages/Send.razor", "Pages/Receive.razor", "Components/Shared/BakuWarningDialog.razor", "Components/Shared/ModalDialog.razor", "Components/Shared/UnsureSend.razor" }
            .Select(f => Path.Combine(folder, f)).Where(File.Exists)
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "\"((?:send|receive|common|baku)\\.[a-z_A-Z.0-9]*[a-zA-Z0-9])\"").Select(m => m.Groups[1].Value))
            .Where(k => k is not ("send.error" or "receive.tip")).ToHashSet();
        used.UnionWith(["send.limit.daily", "send.limit.weekly", "send.limit.monthly"]);

        foreach (var file in Directory.GetFiles(Path.Combine(folder, "wwwroot/locales"), "*.json"))
        {
            var words = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            Assert.Empty(used.Where(k => !words.ContainsKey(k)).Select(k => $"{Path.GetFileName(file)}: {k}"));
        }
    }

    // ─── 4. Max and fees ───

    public static TheoryData<int, string?, int> MaxCases => new()
    {
        { 1, null, 200 }, { 1, null, 100 }, { 4, null, 400 }, { 30, "thanks for lunch", 200 }, { 300, null, 100 }, { 3, "ñandú", 1 },
    };

    [Theory, MemberData(nameof(MaxCases))]
    public async Task Max_sends_everything_with_a_fee_that_is_enough_and_not_much_more(int coins, string? memo, int rate)
    {
        var net = new Net0();
        var (wallet, tracker) = await WalletAsync(net, Enumerable.Range(1, coins).Select(i => (100_000_000L + i, true)).ToArray());
        var total = (await wallet.GetSpendableCoinsAsync()).Coins.Sum(c => c.Satoshis);
        var to = NewAddress(coins % 2 == 0 ? ScriptPubKeyType.Legacy : ScriptPubKeyType.Segwit);

        var max = (await wallet.GetSpendableCoinsAsync()).Max(to, memo, rate, total);
        var quote = await wallet.QuoteSendAsync([(to, max.AmountDgb)], memo, rate);
        await wallet.SendAsync(to, max.AmountDgb, memo, rate);

        var tx = Transaction.Load(net.Broadcasts.Single(), Net);
        var fee = total - tx.TotalOut.Satoshi;
        Assert.Equal(coins, tx.Inputs.Count);
        Assert.Equal(memo is null ? 1 : 2, tx.Outputs.Count); // no change output
        Assert.Equal(max.AmountSatoshis, tx.Outputs.Max(o => o.Value.Satoshi));
        Assert.Equal(max.FeeSatoshis, fee);
        Assert.True(quote.Covered);
        Assert.Equal(fee, quote.FeeSatoshis);
        var needed = Math.Max(rate, 100) * (long)tx.GetVirtualSize();
        Assert.InRange(fee, needed, needed + needed / 50 + 200);
        Assert.Equal(fee, Assert.Single(await tracker.GetAllAsync()).FeeSatoshis);
    }

    [Fact]
    public async Task One_satoshi_over_max_is_not_covered()
    {
        var (wallet, _) = await WalletAsync(new Net0(), TwoCoins);
        var to = NewAddress();
        var max = (await wallet.GetSpendableCoinsAsync()).Max(to, null, 200, 800_000_000);

        Assert.False((await wallet.QuoteSendAsync([(to, max.AmountDgb + 0.00000001m)], null, 200)).Covered);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => wallet.SendAsync(to, max.AmountDgb + 0.00000001m, null, 200));
        Assert.Equal("send.error.funds_changed", SendMessages.Failure(ex).Key);
    }

    [Fact]
    public void Max_never_offers_money_that_is_still_coming_in_but_counts_the_wallets_own_change()
    {
        var incoming = new SpendableCoins([new(500, true, null), new(1_000_000_000, false, null)]);
        Assert.Equal(0, incoming.Max(null, null, 100, availableSatoshis: 500).AmountSatoshis);

        var ownChange = new SpendableCoins([new(900_000_000, false, null)]);
        Assert.InRange(ownChange.Max(null, null, 100, availableSatoshis: 900_000_000).AmountSatoshis, 899_900_000, 899_999_999);
    }

    [Fact]
    public async Task Tiny_change_goes_to_the_fee_instead_of_a_dust_output()
    {
        var net = new Net0();
        var (wallet, _) = await WalletAsync(net, (800_000_000, true));
        var to = NewAddress();
        var max = (await wallet.GetSpendableCoinsAsync()).Max(to, null, 200, 800_000_000);

        // Room for a change output and 1,000 sat in it, which nodes refuse as dust.
        await wallet.SendAsync(to, max.AmountDgb - 0.00000200m * 31 - 0.00001000m, null, 200);

        Assert.Single(Transaction.Load(net.Broadcasts.Single(), Net).Outputs);
    }

    [Fact]
    public async Task Confirmed_coins_that_cover_the_amount_but_not_the_fee_are_topped_up()
    {
        var net = new Net0();
        var (wallet, _) = await WalletAsync(net, (100_000_000, true), (50_000_000, false));

        await wallet.SendAsync(NewAddress(), 1m, null, 200);

        Assert.Equal(2, Transaction.Load(net.Broadcasts.Single(), Net).Inputs.Count);
    }

    // ─── Helpers ───

    private static async Task<LocalizationService> LocaleAsync()
    {
        var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/DigiByte.Web/wwwroot/locales"));
        var l = new LocalizationService(new HttpClient(new LocaleFiles(folder)) { BaseAddress = new Uri("http://localhost/") }, new NoBrowser(), _ => { });
        await l.InitializeAsync();
        return l;
    }

    private sealed class LocaleFiles(string folder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(Text(HttpStatusCode.OK, File.ReadAllText(Path.Combine(folder, Path.GetFileName(request.RequestUri!.AbsolutePath)))));
    }

    private sealed class NoBrowser : Microsoft.JSInterop.IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult<T>(default!);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken ct, object?[]? args) => ValueTask.FromResult<T>(default!);
    }

    private static Task<string> SendAsync(WalletService wallet, bool batch) => batch
        ? wallet.SendBatchAsync([(NewAddress(), 1m), (NewAddress(), 2m)], null, 200)
        : wallet.SendAsync(NewAddress(), 1m, null, 200);

    private sealed class PlainCrypto : LegacyCryptoBase
    {
        public override Task<byte[]> EncryptAsync(byte[] plaintext, string pin) => Task.FromResult(plaintext);
        public override Task<byte[]?> DecryptAsync(byte[] ciphertext, string pin) => Task.FromResult<byte[]?>(ciphertext);
    }

    private sealed class Memory : ISecureStorage
    {
        public Dictionary<string, string> Items { get; } = new();
        public Func<string, bool> Broken { get; set; } = _ => false;
        public bool KeepEntries { get; set; }

        private void Try(string key) { if (Broken(key)) throw new InvalidOperationException("storage is broken"); }
        public Task<string?> GetAsync(string key) { Try(key); return Task.FromResult(Items.GetValueOrDefault(key)); }
        public Task SetAsync(string key, string value) { Try(key); Items[key] = value; return Task.CompletedTask; }
        public Task RemoveAsync(string key)
        {
            Try(key);
            if (KeepEntries && key.StartsWith("uncertain_send_")) throw new InvalidOperationException("can't remove");
            Items.Remove(key);
            return Task.CompletedTask;
        }
        public Task<bool> ContainsKeyAsync(string key) => Task.FromResult(Items.ContainsKey(key));
        public Task ClearAsync() { Items.Clear(); return Task.CompletedTask; }
        public Task<List<string>> GetKeysWithPrefixAsync(string prefix) { Try(prefix); return Task.FromResult(Items.Keys.Where(k => k.StartsWith(prefix)).ToList()); }
    }
}
