namespace DigiByte.Wallet.Services;

public enum NodeSourceDot
{
    /// <summary>No indicator at all (node use is off).</summary>
    None,
    /// <summary>Own node active.</summary>
    Green,
    /// <summary>Public explorers in use, which is normal, including while the node syncs.</summary>
    Neutral,
    /// <summary>Real degradation: the node was active and the wallet fell back.</summary>
    Amber,
    /// <summary>No data source is reachable.</summary>
    Red,
}

/// <summary>Which banner the wallet shows, so a screen can pick its translation without reading the English.</summary>
public enum NodeBanner
{
    /// <summary>No banner.</summary>
    None,
    /// <summary>The wallet team's node was in use and the wallet fell back to public explorers.</summary>
    NodeFallback,
    /// <summary>No data source is reachable.</summary>
    Unreachable,
}

/// <summary>
/// One sentence (or two that belong together) of the detail panel, so a screen can show it in the wallet language without
/// reading the English. <see cref="NodeSourceStatusView.Detail"/> is the same parts in English, in the same order.
/// </summary>
public enum NodeDetailPart
{
    /// <summary>Using public block explorers (node use off).</summary>
    ExplorersOnly,
    /// <summary>No data source is reachable; the balance shown is the last known one.</summary>
    Unreachable,
    /// <summary>The wallet team's node is in use.</summary>
    NodeActive,
    /// <summary>Explorers in use; the node is being checked.</summary>
    NodeChecking,
    /// <summary>Explorers in use; the node is still syncing.</summary>
    NodeSyncing,
    /// <summary>Explorers in use; the node is out of step with the network.</summary>
    NodeOutOfStep,
    /// <summary>Explorers in use; the node is not available.</summary>
    NodeUnavailable,
    /// <summary>The light-client gateway is answering balances and history.</summary>
    GatewayAnswering,
    /// <summary>The light-client gateway is ready as a backup.</summary>
    GatewayReady,
    /// <summary>The light-client gateway is being checked.</summary>
    GatewayChecking,
    /// <summary>The light-client gateway is still syncing.</summary>
    GatewaySyncing,
    /// <summary>The light-client gateway is not available.</summary>
    GatewayUnavailable,
    /// <summary>What the light-client gateway sees.</summary>
    GatewayPrivacy,
}

public enum NodeBadgeTone
{
    Good,
    Warn,
    Muted,
}

/// <summary>The short badge for the node row on the Deployment page.</summary>
public sealed record NodeDeploymentBadge(string Label, NodeBadgeTone Tone);

/// <summary>What the status indicator, detail panel and banner should show.</summary>
public sealed record NodeSourceStatusView(
    bool Visible,
    NodeSourceDot Dot,
    string Detail,
    string? PrivacyLine,
    bool ShowBanner,
    string? BannerText,
    NodeBanner Banner = NodeBanner.None,
    IReadOnlyList<NodeDetailPart>? DetailParts = null)
{
    /// <summary><see cref="Detail"/> as language-neutral parts, in order.</summary>
    public IReadOnlyList<NodeDetailPart> Parts => DetailParts ?? [];
}

/// <summary>
/// Turns the monitor state into the wording of specs/005-wallet-own-node-source/contracts/status-ui.md. Pure, so the copy and the
/// banner rule are unit tested. All strings are English; screens show the wallet language through <see cref="NodeDetailPart"/> and <see cref="NodeBanner"/>.
/// <para>
/// The banner appears only on real degradation (research R8): the node was active this session and the wallet fell back, or every
/// source failed. A node that is still syncing, or never became ready, is shown in the detail panel only.
/// </para>
/// </summary>
public static class NodeSourceStatus
{
    public const string PrivacyLine =
        "The wallet team's servers, not a third-party explorer, see the public transactions and addresses this wallet sends or looks up through it. Your keys never leave your device.";

    private const string ExplorersPrefix = "Using public block explorers. ";

    public static NodeSourceStatusView Compute(NodeSourceState state, NodeNotReadyReason reason, bool nodeWasActive, bool allSourcesFailed)
    {
        if (state == NodeSourceState.Disabled)
            return new NodeSourceStatusView(false, NodeSourceDot.None, "Using public block explorers.", null, false, null,
                DetailParts: [NodeDetailPart.ExplorersOnly]);

        if (allSourcesFailed)
        {
            return new NodeSourceStatusView(
                true, NodeSourceDot.Red,
                "No data source is reachable. Showing your last known balance, which may be out of date.",
                null,
                true,
                "Can't reach the blockchain right now. Showing your last known balance, which may be out of date. Sending is unavailable until the connection returns.",
                NodeBanner.Unreachable,
                [NodeDetailPart.Unreachable]);
        }

        if (state == NodeSourceState.Active)
        {
            return new NodeSourceStatusView(
                true, NodeSourceDot.Green,
                "Sending, fees and transaction details use the DigiByte node run by the wallet team. Balances come from public block explorers, with the wallet team's node as a backup.",
                PrivacyLine, false, null, DetailParts: [NodeDetailPart.NodeActive]);
        }

        var part = state == NodeSourceState.Stabilizing
            ? NodeDetailPart.NodeChecking
            : reason switch
            {
                NodeNotReadyReason.Starting or NodeNotReadyReason.Syncing => NodeDetailPart.NodeSyncing,
                NodeNotReadyReason.HeightDrift => NodeDetailPart.NodeOutOfStep,
                _ => NodeDetailPart.NodeUnavailable,
            };
        var detail = state == NodeSourceState.Stabilizing
            ? ExplorersPrefix + "The wallet team's own node is being checked and will be used automatically when it is ready."
            : reason switch
            {
                NodeNotReadyReason.Starting or NodeNotReadyReason.Syncing =>
                    ExplorersPrefix + "The wallet team's own node is still syncing and will be used automatically when it is ready.",
                NodeNotReadyReason.HeightDrift =>
                    ExplorersPrefix + "The wallet team's own node is out of step with the network and is not being used.",
                _ =>
                    ExplorersPrefix + "The wallet team's own node is not available right now.",
            };

        if (nodeWasActive)
        {
            return new NodeSourceStatusView(
                true, NodeSourceDot.Amber, detail, null, true,
                "The wallet team's node is unavailable. Using public explorers instead.",
                NodeBanner.NodeFallback,
                [part]);
        }

        return new NodeSourceStatusView(true, NodeSourceDot.Neutral, detail, null, false, null, DetailParts: [part]);
    }

    /// <summary>The note every gateway line carries: the service sees the addresses the wallet asks about (spec FR-021, T110).</summary>
    public const string GatewayPrivacyLine =
        "The light-client gateway sees the addresses this wallet asks about. Your keys never leave your device.";

    /// <summary>
    /// Adds the P2P light-client gateway (specs/011-p2p-spv-gateway) to what the status panel says. When the gateway is not configured
    /// the view is returned unchanged. "Checked" is described as matching transactions to block headers the wallet checked itself, never
    /// as protection against a dishonest source.
    /// </summary>
    public static NodeSourceStatusView WithGateway(NodeSourceStatusView view, NodeSourceState gatewayState, NodeNotReadyReason gatewayReason, bool gatewayAnswering)
    {
        if (gatewayState == NodeSourceState.Disabled)
            return view;

        string line;
        NodeDetailPart[] parts;
        if (gatewayAnswering)
        {
            parts = [NodeDetailPart.GatewayAnswering, NodeDetailPart.GatewayPrivacy];
            line = "Balances and history are being answered by the wallet's light-client gateway and matched to block headers this wallet checked itself. " + GatewayPrivacyLine;
        }
        else if (gatewayState == NodeSourceState.Active)
        {
            parts = [NodeDetailPart.GatewayReady, NodeDetailPart.GatewayPrivacy];
            line = "The wallet's light-client gateway is ready as a backup. " + GatewayPrivacyLine;
        }
        else
        {
            parts = [gatewayState == NodeSourceState.Stabilizing
                ? NodeDetailPart.GatewayChecking
                : gatewayReason is NodeNotReadyReason.Starting or NodeNotReadyReason.Syncing
                    ? NodeDetailPart.GatewaySyncing
                    : NodeDetailPart.GatewayUnavailable];
            line = gatewayState == NodeSourceState.Stabilizing
                ? "The light-client gateway is being checked and will be used as a backup when it is ready."
                : gatewayReason is NodeNotReadyReason.Starting or NodeNotReadyReason.Syncing
                    ? "The light-client gateway is still syncing and is not being used yet."
                    : "The light-client gateway is not available right now and is not being used.";
        }

        var detail = view.Visible ? view.Detail + " " + line : line;
        IReadOnlyList<NodeDetailPart> allParts = view.Visible ? [.. view.Parts, .. parts] : parts;
        var privacy = view.PrivacyLine;
        var dot = view.Dot == NodeSourceDot.None ? NodeSourceDot.Neutral : view.Dot;
        if (gatewayAnswering && dot == NodeSourceDot.Neutral)
            dot = NodeSourceDot.Green;
        return view with { Visible = true, Dot = dot, Detail = detail, PrivacyLine = privacy, DetailParts = allParts };
    }

    /// <summary>Badge for the light-client gateway row on the Deployment page.</summary>
    public static NodeDeploymentBadge GatewayBadge(NodeSourceState state, NodeNotReadyReason reason) => state switch
    {
        NodeSourceState.Disabled => new("Not in use", NodeBadgeTone.Muted),
        NodeSourceState.Active => new("Ready", NodeBadgeTone.Good),
        NodeSourceState.Stabilizing => new("Checking", NodeBadgeTone.Warn),
        NodeSourceState.Unavailable => new("Unreachable", NodeBadgeTone.Warn),
        _ => reason switch
        {
            NodeNotReadyReason.Starting or NodeNotReadyReason.Syncing => new("Syncing", NodeBadgeTone.Warn),
            NodeNotReadyReason.HeightDrift => new("Out of step", NodeBadgeTone.Warn),
            _ => new("Unavailable", NodeBadgeTone.Warn),
        },
    };

    /// <summary>Badge for the "Node API + DigiByte Node" row on the Deployment page, from the live monitor state.</summary>
    public static NodeDeploymentBadge DeploymentBadge(NodeSourceState state, NodeNotReadyReason reason) => state switch
    {
        NodeSourceState.Disabled => new("Not in use", NodeBadgeTone.Muted),
        NodeSourceState.Active => new("In use", NodeBadgeTone.Good),
        NodeSourceState.Stabilizing => new("Checking", NodeBadgeTone.Warn),
        NodeSourceState.Unavailable => new("Unreachable", NodeBadgeTone.Warn),
        _ => reason switch
        {
            NodeNotReadyReason.Starting or NodeNotReadyReason.Syncing => new("Syncing", NodeBadgeTone.Warn),
            NodeNotReadyReason.HeightDrift => new("Out of step", NodeBadgeTone.Warn),
            _ => new("Unavailable", NodeBadgeTone.Warn),
        },
    };
}
