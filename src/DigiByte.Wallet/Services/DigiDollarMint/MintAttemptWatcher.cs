using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services.DigiDollarMint;

/// <summary>
/// Watches this device's mint attempts on each vault refresh (research R6, FR-020–FR-022). It runs only after a successful
/// by-owner read: "not mined" is trusted only from a read that answered. For each attempt still pending (or mined, in case
/// of a reorg):
/// <list type="bullet">
/// <item>listed with a mint height → Mined; listed without one → Pending (a reorg puts a mined mint back here);</item>
/// <item>not listed, and the node still has it in the mempool or a block → left alone;</item>
/// <item>not listed, gone, and one of its coins spent elsewhere → Expired (double-spent), coins released;</item>
/// <item>not listed, gone, tip past its last minable height → Expired (window passed), coins released;</item>
/// <item>not listed, gone, inside the window → rebroadcast once.</item>
/// </list>
/// A failed status or coin read changes nothing, so coins stay reserved (FR-020).
/// </summary>
public sealed class MintAttemptWatcher(IDigiDollarNodeApi api, IDdFeeSource fees)
{
    public async Task<IReadOnlyList<MintAttempt>> WatchAsync(
        IReadOnlyList<MintAttempt> attempts, VaultsByOwner read, int tip, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attempts);
        ArgumentNullException.ThrowIfNull(read);

        var listed = new Dictionary<string, NodeVault>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in read.Vaults.Values.SelectMany(l => l))
            if (v.CollateralVout == MintAttempt.CollateralVout) listed.TryAdd(v.MintTxid, v);

        HashSet<DdOutpoint>? unspent = null;
        var unspentRead = false;
        var result = new List<MintAttempt>(attempts.Count);
        foreach (var a in attempts)
        {
            if (a.State == MintAttemptState.Expired)
            {
                result.Add(a);
                continue;
            }

            if (listed.TryGetValue(a.Txid, out var node))
            {
                result.Add(a with { State = node.MintHeight is null || node.State == "pending" ? MintAttemptState.Pending : MintAttemptState.Mined });
                continue;
            }

            // Not listed. Ask whether the node still has it before deciding anything.
            DdTxState status;
            try { status = (await api.GetTxStatusAsync(a.Txid, ct)).State; }
            catch (DdBackendUnavailableException) { result.Add(a); continue; }
            if (status != DdTxState.Unknown)
            {
                result.Add(a with { State = MintAttemptState.Pending });
                continue;
            }

            if (!unspentRead)
            {
                unspentRead = true;
                try
                {
                    unspent = (await fees.GetFeeUtxosAsync(ct)).Select(u => new DdOutpoint(u.Txid, (int)u.Vout)).ToHashSet();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    unspent = null; // unknown: no double-spent verdict this time
                }
            }

            if (unspent is not null && a.SpentCoins.Any(c => !unspent.Contains(c)))
                result.Add(a with { State = MintAttemptState.Expired, ExpiredReason = MintExpiredReason.DoubleSpent });
            else if (tip > a.LastMinableHeight)
                result.Add(a with { State = MintAttemptState.Expired, ExpiredReason = MintExpiredReason.WindowPassed });
            else if (!a.Rebroadcasted)
                result.Add(await RebroadcastAsync(a, ct));
            else
                result.Add(a with { State = MintAttemptState.Pending });
        }
        return result;
    }

    private async Task<MintAttempt> RebroadcastAsync(MintAttempt a, CancellationToken ct)
    {
        try
        {
            await api.BroadcastAsync(a.RawTxHex, ct);
            return a with { State = MintAttemptState.Pending, Rebroadcasted = true };
        }
        catch (DdApiException)
        {
            // The node refused it again: it stays watched until its coins are spent elsewhere or the window passes.
            return a with { State = MintAttemptState.Pending, Rebroadcasted = true };
        }
        catch (DdBackendUnavailableException)
        {
            return a; // try again on the next refresh
        }
    }
}
