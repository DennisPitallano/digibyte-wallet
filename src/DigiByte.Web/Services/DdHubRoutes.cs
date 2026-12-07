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
}
