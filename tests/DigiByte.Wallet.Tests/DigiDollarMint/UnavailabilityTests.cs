using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;
using DigiByte.Wallet.Storage;
using static DigiByte.Wallet.Tests.DigiDollarMint.VaultTrackerTests;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T055 (US6): every call names why the node can't help, and nothing else is affected (spec 016 FR-003, FR-030, FR-031).</summary>
public class UnavailabilityTests
{
    public enum Call { Quote, Mint, RefreshVaults, RestoreVaults, PrepareRedeem, Redeem }

    public static TheoryData<Call, MintUnavailable> Matrix()
    {
        var data = new TheoryData<Call, MintUnavailable>();
        foreach (var call in Enum.GetValues<Call>())
            foreach (var cause in QuoteTests.Causes)
                data.Add(call, cause);
        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task EveryCall_AnswersWithTheCause_AndSendsAndSavesNothing(Call call, MintUnavailable cause)
    {
        var rc = await RedeemFixture.UnlockableAsync();
        var env = rc.Env;
        env.Fees.Add(5, MintTestEnv.Whale);
        var quote = await env.QuoteAsync();
        var prepared = await rc.PrepareAsync();
        var before = await env.SavedAsync();
        var broadcasts = env.Api.Broadcasts.Count;

        env.Api.ReadsDown = cause;
        MintUnavailable? answered = call switch
        {
            Call.Quote => Assert.IsType<QuoteResult.Unavailable>(await env.Service.GetQuoteAsync(10_000, 0)).Cause,
            Call.Mint => Assert.IsType<MintResult.Unavailable>(await env.Service.MintAsync(quote)).Cause,
            Call.RefreshVaults => (await env.Service.RefreshVaultsAsync()).StaleCause,
            Call.RestoreVaults => (await env.Service.RestoreVaultsAsync()).StaleCause,
            Call.PrepareRedeem => Assert.IsType<RedeemPrepResult.Unavailable>(await env.Service.PrepareRedeemAsync(rc.Key)).Cause,
            Call.Redeem => Assert.IsType<RedeemResult.Unavailable>(await env.Service.RedeemAsync(prepared)).Cause,
            _ => null,
        };

        Assert.Equal(cause, answered); // IndexBehind keeps its lag
        Assert.Equal(broadcasts, env.Api.Broadcasts.Count);
        var after = await env.SavedAsync();
        Assert.Equal(before.MintAttempts.Count, after.MintAttempts.Count);
        Assert.Equal(before.PendingRedeems.Count, after.PendingRedeems.Count);
        Assert.Equal(before.Addresses.Count, after.Addresses.Count); // a mint saves its owner key only past the read
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError));
        }
    }

    [Fact]
    public async Task OnTestnetWithNoNodeApi_EveryCallIsNoNodeForNetwork_AndNothingReachesTheExplorer()
    {
        // A quote and a prepared redeem made while a node served this network; then the wallet runs on the explorer backend.
        var rc = await RedeemFixture.UnlockableAsync();
        rc.Env.Fees.Add(5, MintTestEnv.Whale);
        var quote = await rc.Env.QuoteAsync();
        var prepared = await rc.PrepareAsync();
        var handler = new CountingHandler();
        var esplora = new EsploraDigiDollarApi(new HttpClient(handler), "https://main.example/api", "https://test.example/api", () => true);
        var service = new DigiDollarMintService(rc.Env.Sessions, esplora, rc.Env.Store, rc.Env.Fees, () => rc.Env.Clock);
        var none = MintUnavailable.NoNodeForNetwork;

        Assert.Equal(none, Assert.IsType<QuoteResult.Unavailable>(await service.GetQuoteAsync(10_000, 0)).Cause);
        Assert.Equal(none, Assert.IsType<MintResult.Unavailable>(await service.MintAsync(quote)).Cause);
        Assert.Equal(none, (await service.RefreshVaultsAsync()).StaleCause);
        Assert.Equal(none, (await service.RestoreVaultsAsync()).StaleCause);
        Assert.Equal(none, Assert.IsType<RedeemPrepResult.Unavailable>(await service.PrepareRedeemAsync(rc.Key)).Cause);
        Assert.Equal(none, Assert.IsType<RedeemPrepResult.Unavailable>(
            await service.PrepareRedeemAsync(new VaultKey(new string('e', 64), 0))).Cause);
        Assert.Equal(none, Assert.IsType<RedeemResult.Unavailable>(await service.RedeemAsync(prepared)).Cause);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [MemberData(nameof(QuoteTests.Causes), MemberType = typeof(QuoteTests))]
    public async Task WithTheMintReadsFailing_DigiDollarBalanceReceiveHistoryAndSend_StillWork(MintUnavailable cause)
    {
        var (env, a) = await MintedAsync();
        env.Api.VaultsByKey[a.OwnerKeyHex] = [Node(a, "open", 1001)];
        var receive = await env.DdService.NewReceiveAddressAsync();
        env.Api.Utxos[receive.Address] = [new DigiDollarUtxo(new string('c', 64), 1, receive.Address, 5_000, "5120" + new string('0', 64), 0, 3)];
        env.Fees.Add(7, 100_000_000);
        env.Api.ReadsDown = cause;

        var dashboard = await env.DdService.RefreshAsync();
        var addresses = await env.DdService.GetReceiveAddressesAsync();

        var check = await env.DdService.CheckSendAsync(receive.Address, 1_000);

        Assert.NotEqual(DdViewState.Unavailable, dashboard.State);
        Assert.NotEqual(DdViewState.UnavailableCached, dashboard.State);
        Assert.Equal(5_000, dashboard.Balance!.ConfirmedCents);
        Assert.Contains(addresses, x => x.Address == receive.Address);
        Assert.NotNull(dashboard.History);
        Assert.NotEqual(DdSendIssue.Offline, check.Issue);
    }
}
