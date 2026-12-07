using DigiByte.Wallet.Models;

namespace DigiByte.Web.Services;

/// <summary>The words for a vault (spec 016 US9): its state, the door's label, days left. State is always given in text.</summary>
public static class DdVaultText
{
    /// <summary>Whole days until unlock at 15 seconds a block, rounded up; 0 when it opens within a day ("unlocks today").</summary>
    public static int DaysLeft(Vault v)
    {
        var days = Math.Max(0, v.BlocksToUnlock) * 15.0 / 86_400;
        return days < 1 ? 0 : (int)Math.Ceiling(days);
    }

    public static DateTimeOffset UnlockDate(Vault v, DateTimeOffset now) => now.AddSeconds(Math.Max(0, v.BlocksToUnlock) * 15.0);

    public static string State(LocalizationService l, Vault v) => v.State switch
    {
        VaultState.Pending => l.T("dd.vault.state.pending"),
        VaultState.Open => DaysLeft(v) switch
        {
            0 => l.T("dd.vault.state.openToday"),
            1 => l.T("dd.vault.state.openDay"),
            var d => l.T("dd.vault.state.openDays", d),
        },
        VaultState.Unlockable => l.T("dd.vault.state.ready"),
        VaultState.RedeemPending => l.T("dd.vault.state.redeeming"),
        VaultState.Redeemed => l.T("dd.vault.state.redeemed"),
        _ => l.T("dd.vault.state.expired"),
    };

    /// <summary>"Vault, $1,000, unlocks in 137 days".</summary>
    public static string Door(LocalizationService l, Vault v, Func<long, string> usd) =>
        l.T("dd.vault.door", usd(v.PrincipalCents), State(l, v));

    public static string ExpiredReason(LocalizationService l, Vault v) => v.ExpiredReason switch
    {
        MintExpiredReason.DoubleSpent => l.T("dd.vault.failed.doubleSpent"),
        _ => l.T("dd.vault.failed.window"),
    };
}
