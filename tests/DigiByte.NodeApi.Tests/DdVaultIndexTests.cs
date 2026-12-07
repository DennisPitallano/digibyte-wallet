using DigiByte.NodeApi.DigiDollar;
using Microsoft.Data.Sqlite;
using NBitcoin;
using static DigiByte.NodeApi.Tests.DdVaultTestTx;

namespace DigiByte.NodeApi.Tests;

/// <summary>Spec 015 T039: the <c>dd_vault</c> table, filled by <see cref="DdIndexSync"/> through the shared VaultReader.</summary>
public class DdVaultIndexTests : IDisposable
{
    private readonly DdIndexStore _store = DdIndexStore.InMemory();
    private readonly FakeChainSource _chain = new();

    public void Dispose() => _store.Dispose();

    private Task<int> SyncAsync() => new DdIndexSync(_store, _chain, Net, 100).SyncAsync(1000, default);

    private static Transaction Tier0Mint(int seed = 1, long cents = 10_000, int lastMintable = 150, int salt = 0) =>
        Mint(Owner(seed), cents, 0, UnlockFor(0, lastMintable), salt: salt);

    [Fact]
    public async Task ConnectingAMint_InsertsAVaultRowWithEveryColumn()
    {
        var mint = Tier0Mint();
        _chain.AddBlock(100, "h100", mint);
        await SyncAsync();

        var row = Assert.Single(_store.GetVaultsByOwners([Owner(1)]));
        var facts = Facts(mint);
        Assert.Equal(mint.GetHash().ToString(), row.MintTxid);
        Assert.Equal(0, row.CollateralVout);
        Assert.Equal(Owner(1), row.OwnerKey);
        Assert.Equal(10_000, row.PrincipalCents);
        Assert.Equal(2_000_000_000, row.CollateralSats);
        Assert.Equal(0, row.Tier);
        Assert.Equal(facts.UnlockHeight, row.UnlockHeight);
        Assert.Equal(100, row.MintHeight);
        Assert.Null(row.RedeemTxid);
        Assert.Null(row.RedeemHeight);
        Assert.Null(row.DdBurnedCents);
        Assert.Null(row.DdChangeCents);
        Assert.Equal(row with { OwnerKey = [] }, _store.GetVault(row.MintTxid, 0)! with { OwnerKey = [] });
    }

    [Fact]
    public async Task ARedeemBlock_SetsTheRedeemColumns()
    {
        var mint = Tier0Mint();
        _chain.AddBlock(100, "h100", mint);
        var redeem = Redeem(mint, [DdOutput(mint)]);
        _chain.AddBlock(101, "h101", redeem);
        await SyncAsync();

        var row = Assert.Single(_store.GetVaultsByOwners([Owner(1)]));
        Assert.Equal(redeem.GetHash().ToString(), row.RedeemTxid);
        Assert.Equal(101, row.RedeemHeight);
        Assert.Equal(10_000, row.DdBurnedCents);
        Assert.Equal(0, row.DdChangeCents);
    }

    [Fact]
    public async Task ARedeemWithChange_InTheSameBlockAsAnotherDdOutput_CountsItsCents()
    {
        // The redeem spends its own DD output (10,000) and a $50.00 transfer output made earlier in the same block.
        var mint = Tier0Mint();
        _chain.AddBlock(100, "h100", mint);
        var extra = DdTestTx.Transfer([(DdTestTx.Txid(0x7000), 0)], [(Tweak(Owner(1)), 5_000)]);
        var redeem = Redeem(mint, [DdOutput(mint), new OutPoint(extra.GetHash(), 0)], change: 5_000);
        _chain.AddBlock(101, "h101", extra, redeem);
        await SyncAsync();

        var row = Assert.Single(_store.GetVaultsByOwners([Owner(1)]));
        Assert.Equal(10_000, row.DdBurnedCents);
        Assert.Equal(5_000, row.DdChangeCents);
    }

    [Fact]
    public async Task DisconnectingTheRedeem_ClearsIt_AndDisconnectingTheMint_DeletesTheRow()
    {
        var mint = Tier0Mint();
        _chain.AddBlock(100, "h100", mint);
        _chain.AddBlock(101, "h101", Redeem(mint, [DdOutput(mint)]));
        await SyncAsync();

        _chain.AddBlock(101, "h101b"); // the redeem's block is replaced by an empty one
        await SyncAsync();
        var row = Assert.Single(_store.GetVaultsByOwners([Owner(1)]));
        Assert.Null(row.RedeemTxid);
        Assert.Null(row.RedeemHeight);
        Assert.Null(row.DdBurnedCents);
        Assert.Null(row.DdChangeCents);

        _chain.Blocks.Remove(101);
        _chain.AddBlock(100, "h100b"); // and then the mint's
        await SyncAsync();
        Assert.Empty(_store.GetVaultsByOwners([Owner(1)]));
    }

    [Fact]
    public async Task AMintPastItsLastMintableHeight_IsNotIndexed()
    {
        _chain.AddBlock(100, "h100");
        _chain.AddBlock(101, "h101", Tier0Mint(lastMintable: 100));
        await SyncAsync();
        Assert.Empty(_store.GetVaultsByOwners([Owner(1)]));
    }

    [Fact]
    public async Task OwnerLookups_ReturnOnlyTheAskedKeys()
    {
        _chain.AddBlock(100, "h100", Tier0Mint(1, salt: 1), Tier0Mint(2, salt: 2), Tier0Mint(1, cents: 20_000, salt: 3));
        await SyncAsync();

        Assert.Equal(2, _store.GetVaultsByOwners([Owner(1)]).Count);
        Assert.Single(_store.GetVaultsByOwners([Owner(2)]));
        Assert.Empty(_store.GetVaultsByOwners([Owner(3)]));
    }

    [Fact]
    public void OwnerLookups_UseTheOwnerIndex() =>
        Assert.Contains("ix_dd_vault_owner", _store.ExplainOwnerLookup());

    [Fact]
    public async Task AStoreAtVersion2_ResetsTo3_AndEmptiesTheVaultTable()
    {
        Assert.Equal(3, DdIndexStore.IndexVersion);
        var path = Path.Combine(Path.GetTempPath(), $"dd-vault-{Guid.NewGuid():N}.db");
        var cs = $"Data Source={path};Pooling=False";
        try
        {
            using (var store = new DdIndexStore(cs))
            {
                store.ApplyBlock(100, "h100", 1_700_000_100, [], new DdVaultChanges([Facts(Tier0Mint())], []));
                Assert.Single(store.GetVaultsByOwners([Owner(1)]));
                using var conn = new SqliteConnection(cs);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA user_version = 2";
                cmd.ExecuteNonQuery();
            }

            using (var reopened = new DdIndexStore(cs))
            {
                Assert.Equal(new DdIndexerState(null, null), reopened.GetState());
                Assert.Empty(reopened.GetVaultsByOwners([Owner(1)]));
                using var conn = new SqliteConnection(cs);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA user_version";
                Assert.Equal(3L, (long)cmd.ExecuteScalar()!);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }
}
