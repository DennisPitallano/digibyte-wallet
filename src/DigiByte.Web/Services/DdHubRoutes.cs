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

    /// <summary>A vault's redeem screen, for <see cref="ReceiveBack"/>.</summary>
    public static string Redeem(string txid, int vout, string? from) =>
        $"/digidollar/vaults/{txid}/{vout}/redeem?from={(from is "vaults" or "activity" or "overview" ? from : "vaults")}";

    private static readonly System.Text.RegularExpressions.Regex RedeemPath =
        new(@"^/digidollar/vaults/[0-9a-f]{64}/\d{1,4}/redeem\?from=(vaults|activity|overview)\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Where the hub's "ready to redeem" pill goes: straight to the redeem when one vault is ready, else to Vaults.</summary>
    public static string Ready(IReadOnlyList<DigiByte.Wallet.Models.Vault> ready) =>
        ready.Count == 1 ? Redeem(ready[0].MintTxid, ready[0].CollateralVout, "overview") : "/digidollar/vaults";

    /// <summary>A vault's detail screen, remembering the tab it was opened from.</summary>
    public static string Vault(DigiByte.Wallet.Models.Vault v, string from) =>
        $"/digidollar/vaults/{v.MintTxid}/{v.CollateralVout}?from={from}";

    /// <summary>
    /// The key the layout gives the page for a path. The hub's three tabs share one, so switching tabs keeps the page (no
    /// entrance animation, no reload); every other path is its own key.
    /// </summary>
    public static string PageKey(string path)
    {
        var p = path.TrimEnd('/');
        return p.Equals("/digidollar/vaults", StringComparison.OrdinalIgnoreCase)
               || p.Equals("/digidollar/activity", StringComparison.OrdinalIgnoreCase)
            ? "/digidollar"
            : path;
    }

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
