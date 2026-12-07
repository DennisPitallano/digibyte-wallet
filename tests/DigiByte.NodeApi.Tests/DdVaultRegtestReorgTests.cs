using System.Text.Json;
using System.Text.Json.Nodes;
using DigiByte.NodeApi.DigiDollar;
using DigiByte.NodeApi.RpcClient;
using DigiByte.Tests.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace DigiByte.NodeApi.Tests;

/// <summary><see cref="IDdChainSource"/> over the regtest node's RPC, so the real indexer runs against a real chain.</summary>
internal sealed class RegtestChainSource(RegtestNode node) : IDdChainSource
{
    public Task<int> GetTipHeightAsync(CancellationToken ct) => node.GetBlockCountAsync();

    public async Task<int?> GetNetworkHeightAsync(CancellationToken ct) =>
        (await node.CallAsync("getblockchaininfo"))!["headers"]?.GetValue<int>();

    public async Task<string?> GetBlockHashAsync(int height, CancellationToken ct)
    {
        try { return await node.GetBlockHashAsync(height); }
        catch (RegtestRpcException) { return null; }
    }

    public async Task<ChainBlock> GetBlockAsync(int height, CancellationToken ct)
    {
        var hash = await node.GetBlockHashAsync(height);
        var block = (await node.CallAsync("getblock", null, hash, 2))!;
        var txs = block["tx"]!.AsArray().Select(t => new ChainTx(
            t!["txid"]!.GetValue<string>(), unchecked((uint)t["version"]!.GetValue<int>()), t["hex"]!.GetValue<string>(),
            t["fee"] is JsonNode f ? (long)Math.Round(f.GetValue<decimal>() * 100_000_000m) : null)).ToList();
        return new ChainBlock(height, hash, block["time"]!.GetValue<long>(), txs);
    }

    public async Task<IReadOnlyList<string>> GetMempoolTxidsAsync(CancellationToken ct) =>
        (await node.CallAsync("getrawmempool"))!.AsArray().Select(n => n!.GetValue<string>()).ToList();

    public async Task<string?> GetRawTransactionHexAsync(string txid, CancellationToken ct)
    {
        try { return (await node.CallAsync("getrawtransaction", null, txid, false))!.GetValue<string>(); }
        catch (RegtestRpcException) { return null; }
    }

    public Task<ChainTxStatus> GetTxStatusAsync(string txid, CancellationToken ct) =>
        Task.FromResult(new ChainTxStatus(ChainTxState.Unknown, 0));

    public async Task<DdProtectionStatus> GetProtectionStatusAsync(CancellationToken ct)
    {
        var err = (await node.GetProtectionStatusAsync())["err"]!;
        return new DdProtectionStatus(err["current_ratio"]!.GetValue<int>(), err["err_ratio_bps"]?.GetValue<int?>(),
            err["required_burn_per_10000"]?.GetValue<long?>());
    }
}

/// <summary>
/// Spec 015 T048 (SC-005): the vault index follows a real regtest chain through a mint, a redeem and two reorgs.
/// Opt-in: <c>DD_REGTEST=1</c> with the <c>docker-compose.yml</c> regtest node running; runs in the
/// <c>digidollar-regtest</c> CI job. Regtest only (FR-025); keys are generated per run (FR-026).
/// </summary>
[Trait("Category", "DdRegtest")]
[Collection(RegtestCollection.Name)]
public class DdVaultRegtestReorgTests(ITestOutputHelper output)
{
    private const string Wallet = "dd015-reorg";

    private readonly DdIndexStore _store = DdIndexStore.InMemory();
    private readonly DdMempoolOverlay _mempool = new(RegtestDd.Net);
    private readonly DdIndexStatus _status = new();
    private readonly DigiDollarConfig _config = new() { Enabled = true };

    private async Task RefreshAsync(DdIndexSync sync, RegtestChainSource source)
    {
        await sync.SyncAsync(10_000, default);
        await _mempool.RefreshAsync(source, default);
        _status.Update(await source.GetTipHeightAsync(default), await source.GetNetworkHeightAsync(default), _store.GetState().LastHeight);
    }

    private async Task<JsonElement?> VaultAsync(string ownerHex)
    {
        var result = DdVaultReadHandlers.ByOwner(new DdVaultsByOwnerRequest([ownerHex]), _config, _store, _mempool, _status);
        var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Response.Body = new MemoryStream();
        await result.ExecuteAsync(ctx);
        ctx.Response.Body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(ctx.Response.Body);
        Assert.Equal(200, ctx.Response.StatusCode);
        var list = doc.RootElement.GetProperty("vaults").GetProperty(ownerHex).EnumerateArray().ToList();
        return list.Count == 0 ? null : list[0].Clone();
    }

    private static string? State(JsonElement? v) => v?.GetProperty("state").GetString();

    [Fact]
    public async Task TheVaultFollowsMintRedeemAndReorgs()
    {
        if (!RegtestNode.Enabled) return;
        using var node = new RegtestNode();
        var dd = new RegtestDd(node, Wallet);
        await dd.SetUpAsync();

        var source = new RegtestChainSource(node);
        var sync = new DdIndexSync(_store, source, RegtestDd.Net, await node.GetBlockCountAsync() + 1);

        var m = await dd.MintAsync(10_000, 0);
        var owner = m.Vault.OwnerKeyHex;
        await RefreshAsync(sync, source);
        var vault = await VaultAsync(owner);
        Assert.Equal("open", State(vault));
        var mintHeight = vault!.Value.GetProperty("mintHeight").GetInt32();
        output.WriteLine($"mint {m.Txid} at {mintHeight}, unlock {m.Vault.UnlockHeight}");

        var tip = await node.GetBlockCountAsync();
        if (tip < m.Vault.UnlockHeight) await dd.MineAsync(m.Vault.UnlockHeight - tip);
        await RefreshAsync(sync, source);
        Assert.Equal("unlockable", State(await VaultAsync(owner)));

        var (redeem, _) = await dd.RedeemAsync(m, [m.DdOutput], [m.Owner], await dd.HealthAsync());
        var redeemTxid = await node.SendRawTransactionAsync(redeem.ToHex());
        await dd.MineAsync(1);
        await RefreshAsync(sync, source);
        vault = await VaultAsync(owner);
        Assert.Equal("redeemed", State(vault));
        Assert.Equal(redeemTxid, vault!.Value.GetProperty("redeemTxid").GetString());
        var redeemHeight = vault.Value.GetProperty("redeemHeight").GetInt32();
        var redeemBlock = await node.GetBlockHashAsync(redeemHeight);
        var mintBlock = await node.GetBlockHashAsync(mintHeight);

        // Disconnect the redeem's block: the vault is unlockable again, with the redeem back in the mempool.
        await node.InvalidateBlockAsync(redeemBlock);
        await RefreshAsync(sync, source);
        vault = await VaultAsync(owner);
        Assert.Equal("unlockable", State(vault));
        var pending = vault!.Value.GetProperty("pendingRedeemTxid");
        Assert.True(pending.ValueKind == JsonValueKind.Null || pending.GetString() == redeemTxid);

        // Disconnect the mint's block: the vault leaves the index (pending while the mint is back in the mempool).
        await node.InvalidateBlockAsync(mintBlock);
        await RefreshAsync(sync, source);
        Assert.Empty(_store.GetVaultsByOwners([Convert.FromHexString(owner)]));
        vault = await VaultAsync(owner);
        Assert.True(vault is null || State(vault) == "pending", $"state {State(vault)}");

        // Reconnect both: redeemed again, same txid and height.
        await node.ReconsiderBlockAsync(mintBlock);
        await node.ReconsiderBlockAsync(redeemBlock);
        await RefreshAsync(sync, source);
        vault = await VaultAsync(owner);
        Assert.Equal("redeemed", State(vault));
        Assert.Equal(redeemTxid, vault!.Value.GetProperty("redeemTxid").GetString());
        Assert.Equal(redeemHeight, vault.Value.GetProperty("redeemHeight").GetInt32());
    }
}
