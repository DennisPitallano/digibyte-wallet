namespace DigiByte.Web.Services;

/// <summary>The hub tab a screen below it returns to (spec 016 US7): <c>?from=vaults</c> or <c>?from=activity</c>, else Overview.</summary>
public static class DdHubRoutes
{
    public static string BackTo(string? from) => from switch
    {
        "vaults" => "/digidollar/vaults",
        "activity" => "/digidollar/activity",
        _ => "/digidollar",
    };

    /// <summary>
    /// Where Receive's Back goes: the redeem screen it was opened from (<c>?back=</c>, only a redeem path of this wallet's own
    /// shape is taken, never another site), else the hub tab named by <c>?from=</c>.
    /// </summary>
    public static string ReceiveBack(string? back, string? from) =>
        back is not null && RedeemPath.IsMatch(back) ? back : BackTo(from);

    /// <summary>The hub tab named by <c>?from=</c> when it is one of the three, else Vaults.</summary>
    public static string Tab(string? from) => from is "vaults" or "activity" or "overview" ? from : "vaults";

    /// <summary>A vault's redeem screen, for <see cref="ReceiveBack"/>.</summary>
    public static string Redeem(string txid, int vout, string? from) =>
        $"/digidollar/vaults/{Uri.EscapeDataString(txid)}/{vout}/redeem?from={Tab(from)}";

    /// <summary>The redeem screen after the slide: reopened (a reload), it shows the vault opening rather than the review.</summary>
    public static string RedeemOpening(string txid, int vout, string? from) => Redeem(txid, vout, from) + "&step=opening";

    /// <summary>A vault's detail screen, remembering a known tab (else Vaults).</summary>
    public static string VaultPage(string txid, int vout, string? from) =>
        $"/digidollar/vaults/{Uri.EscapeDataString(txid)}/{vout}?from={Tab(from)}";

    private static readonly System.Text.RegularExpressions.Regex RedeemPath =
        new(@"^/digidollar/vaults/[0-9a-f]{64}/\d{1,4}/redeem\?from=(vaults|activity|overview)\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The Vaults tab showing only vaults ready to redeem.</summary>
    public const string VaultsReady = "/digidollar/vaults?filter=ready";

    /// <summary>
    /// Where the hub's "ready to redeem" pill goes: straight to the redeem when one vault is ready, to Vaults filtered to the
    /// ready ones when several are, else to Vaults.
    /// </summary>
    public static string Ready(IReadOnlyList<DigiByte.Wallet.Models.Vault> ready) => ready.Count switch
    {
        1 => Redeem(ready[0].MintTxid, ready[0].CollateralVout, "overview"),
        0 => "/digidollar/vaults",
        _ => VaultsReady,
    };

    /// <summary>The Vaults chip a <c>filter</c> query asks for: only "ready" is recognised; anything else leaves the chips as they are.</summary>
    public static DdVaultFilter? FilterFrom(string? query) =>
        string.Equals(query, "ready", StringComparison.OrdinalIgnoreCase) ? DdVaultFilter.Ready : null;

    /// <summary>A vault's detail screen, remembering the tab it was opened from.</summary>
    public static string Vault(DigiByte.Wallet.Models.Vault v, string from) => VaultPage(v.MintTxid, v.CollateralVout, from);

    /// <summary>
    /// The key the layout renders the page under: the routed page's type and its route values, so the hub's three tabs (one
    /// page, three routes) share a key and switching tabs keeps the page, while any other page, or another vault, gets its own.
    /// Taken from the router's RouteData, never from the address: while the router's OnNavigateAsync runs, the app renders the
    /// new address with the old page still routed, and an address key then rebuilt the old page once more (re-initialized with
    /// the new address's query: the mint page reset a mint mid-seal, and pages reloaded their data on the way out).
    /// </summary>
    public static string PageKey(Type pageType, IReadOnlyDictionary<string, object?> routeValues) =>
        routeValues.Count == 0
            ? pageType.FullName ?? pageType.Name
            : (pageType.FullName ?? pageType.Name) + "?" + string.Join("&",
                routeValues.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(kv => kv.Key.ToLowerInvariant() + "=" + Convert.ToString(kv.Value, System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>
    /// The tab a key moves to in the hub's tab list (WAI-ARIA tabs): Left and Right wrap, Home and End go to the ends. Null when
    /// the key doesn't move, or would stay on the current tab.
    /// </summary>
    public static string? TabAfterKey(IReadOnlyList<string> tabs, string current, string key)
    {
        if (tabs.Count == 0) return null;
        var at = Math.Max(0, tabs.ToList().IndexOf(current));
        var to = key switch
        {
            "ArrowRight" => (at + 1) % tabs.Count,
            "ArrowLeft" => (at - 1 + tabs.Count) % tabs.Count,
            "Home" => 0,
            "End" => tabs.Count - 1,
            _ => -1,
        };
        return to < 0 || to == at ? null : tabs[to];
    }
}
