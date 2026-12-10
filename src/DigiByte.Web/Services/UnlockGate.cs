namespace DigiByte.Web.Services;

/// <summary>Where a page behind <c>&lt;AuthGuard&gt;</c> goes.</summary>
public enum GateRoute
{
    /// <summary>A wallet is open in this session: show the page.</summary>
    Show,
    /// <summary>No wallet on this device yet.</summary>
    Welcome,
    /// <summary>Wallets exist but none is open: the PIN or passphrase is needed.</summary>
    Unlock,
}

/// <summary>
/// The one rule for whether a page that needs the wallet may show. It reads the wallet's own session
/// (<c>WalletService.IsUnlocked</c>, the decrypted keys in memory), never <see cref="AppState.IsWalletUnlocked"/>:
/// that flag is UI state and can disagree with the session after a reload or a lock, and a page shown over a locked
/// session crashes the first time it asks for a key.
/// </summary>
public static class UnlockGate
{
    public const string UnlockPath = "/unlock";
    public const string WelcomePath = "/welcome";

    public static GateRoute Decide(bool anyWallet, bool sessionUnlocked) =>
        !anyWallet ? GateRoute.Welcome
        : !sessionUnlocked ? GateRoute.Unlock
        : GateRoute.Show;

    // Pages that make, restore or open a wallet: going back to one after an unlock makes no sense.
    private static readonly string[] NoReturnPaths = [UnlockPath, WelcomePath, "/create-wallet", "/recover-wallet", "/import-xpub"];

    /// <summary>
    /// The page to go back to after an unlock, or null to go Home. Only a local, base-relative path is accepted
    /// ("/digidollar/vaults/ab/0?x=1"), so ?returnUrl= can't be used as an open redirect: no scheme, no "//host",
    /// no backslashes, no control characters, and never the unlock or onboarding pages themselves.
    /// </summary>
    public static string? SafeReturnPath(string? target)
    {
        if (string.IsNullOrEmpty(target) || target.Length > 2048) return null;
        if (target[0] != '/' || target.StartsWith("//", StringComparison.Ordinal)) return null;
        if (target.Contains('\\') || target.Any(char.IsControl)) return null;

        var path = target.Split('?', '#')[0].TrimEnd('/');
        if (path.Length == 0) return null; // Home: the default anyway
        foreach (var p in NoReturnPaths)
            if (path.Equals(p, StringComparison.OrdinalIgnoreCase)) return null;
        return target;
    }

    /// <summary>
    /// The unlock page, carrying the page the person was on (base-relative, with its query) so the unlock can return
    /// there. <paramref name="relativePath"/> is <c>NavigationManager.ToBaseRelativePath(Nav.Uri)</c>, with or without
    /// its leading slash.
    /// </summary>
    public static string UnlockUrlFor(string? relativePath)
    {
        var here = string.IsNullOrEmpty(relativePath) ? null : (relativePath[0] == '/' ? relativePath : "/" + relativePath);
        return SafeReturnPath(here) is { } back
            ? UnlockPath + "?returnUrl=" + Uri.EscapeDataString(back)
            : UnlockPath;
    }

    /// <summary>The page to send the person to, or null to show the page.</summary>
    public static string? RedirectFor(GateRoute route) => route switch
    {
        GateRoute.Welcome => WelcomePath,
        GateRoute.Unlock => UnlockPath,
        _ => null,
    };
}
