using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;
using DigiByte.Wallet.Storage;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>One mint service over in-memory fakes, with a wallet generated at run time (spec 016 T018).</summary>
internal sealed class MintTestEnv
{
    public static readonly DateTimeOffset Start = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Enough DGB for any $100 tier-0 mint at the mock price (≈144,286 DGB collateral).</summary>
    public const long Whale = 20_000_000_000_000;

    public TestMemoryStorage Storage { get; } = new();
    public FakeDdNodeApi Api { get; } = new() { Height = 1000 };
    public FakeDdFeeSource Fees { get; } = new();
    public FakeSessionProvider Sessions { get; }
    public DigiDollarStore Store { get; }
    public DateTimeOffset Clock { get; set; } = Start;
    public DigiDollarMintService Service { get; }
    public DigiDollarService DdService { get; }

    public MintTestEnv(FakeSessionProvider? sessions = null, string network = "testnet")
    {
        Sessions = sessions ?? FakeSessionProvider.Fresh(network: network);
        Store = new DigiDollarStore(Storage, new TestAesCrypto());
        Service = new DigiDollarMintService(Sessions, Api, Store, Fees, () => Clock);
        DdService = new DigiDollarService(Sessions, Api, Store, Fees, () => Clock);
    }

    public DigiDollarKeyDerivation Hd => Sessions.Session!.Derivation!;

    public DigiDollarNetwork Network => Sessions.Session!.Network switch
    {
        "mainnet" => DigiDollarConsensus.Mainnet,
        "regtest" => DigiDollarConsensus.Regtest,
        _ => DigiDollarConsensus.Testnet,
    };

    public string Secret => DigiDollarStore.DeriveStoreSecret(Hd.StorageKeyMaterial());

    public async Task<DigiDollarState> SavedAsync() => (await Store.LoadAsync("w1", Secret))!;

    public async Task ChangeStateAsync(Func<DigiDollarState, DigiDollarState> change)
    {
        var state = await Store.LoadAsync("w1", Secret) ?? new DigiDollarState
        {
            Account = DigiDollarAccount.Create("w1", Network.IsMainnet ? DdNetwork.Mainnet : DdNetwork.Testnet, Start),
        };
        await Store.SaveAsync(change(state), Secret);
    }

    /// <summary>The x-only owner key (hex) at an external index, as the node's by-owner read is keyed.</summary>
    public string OwnerKeyHex(int index, int? coinType = null)
    {
        var hd = coinType is int c ? Hd.WithCoinType(c) : Hd;
        return Convert.ToHexString(hd.Derive(DigiDollarChain.Receive, index).InternalKey.ToBytes()).ToLowerInvariant();
    }

    public async Task<MintQuote> QuoteAsync(long cents = 10_000, int tier = 0)
    {
        var result = await Service.GetQuoteAsync(cents, tier);
        return Assert.IsType<QuoteResult.Quoted>(result).Quote;
    }
}
