using DigiByte.Wallet.Models;

namespace DigiByte.Web.Services;

/// <summary>The node chip's three states (spec 016 US7): online, catching up, offline. Unknown until the first read.</summary>
public enum DdNodeState { Unknown, Online, Syncing, Offline }

/// <summary>The price feed, as the hub's status says it: a signed price for the next block, waiting for one, or minting paused.</summary>
public enum DdPriceState { Ready, Waiting, Paused }

public static class DdNodeStatus
{
    /// <summary>From the health the DigiDollar dashboard already reads: offline when unreachable, syncing when behind the network.</summary>
    public static DdNodeState From(NetworkHealth? health) => health switch
    {
        null => DdNodeState.Unknown,
        { Available: false } => DdNodeState.Offline,
        { NetworkHeight: int net } h when net - h.NodeHeight > NetworkHealth.NodeLagBlocks => DdNodeState.Syncing,
        _ => DdNodeState.Online,
    };
}
