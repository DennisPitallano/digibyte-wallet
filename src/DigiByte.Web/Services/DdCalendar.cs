using Microsoft.JSInterop;

namespace DigiByte.Web.Services;

/// <summary>
/// "Add to calendar" for a vault's unlock (the vault page and the mint done screen): an .ics download. The same vault always gets
/// the same event ID, so adding it again updates the event; the ID is keyed by a random value kept on this device, so a synced
/// calendar can't be matched to the vault on chain.
/// </summary>
public static class DdCalendar
{
    private const string SaltKey = "dgb-dd-calendar-salt";

    /// <summary>Makes the .ics file; false when the browser refused (the caller says so).</summary>
    public static async Task<bool> AddAsync(IJSRuntime js, DateTimeOffset unlockAt, string summary, string body, string mintTxid, int vout)
    {
        try
        {
            var salt = await js.InvokeAsync<string?>("localStorage.getItem", SaltKey);
            if (string.IsNullOrEmpty(salt))
            {
                salt = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                await js.InvokeVoidAsync("localStorage.setItem", SaltKey, salt);
            }
            var ics = DdHubView.Ics(unlockAt, DateTimeOffset.UtcNow, summary, body, DdHubView.CalendarUid(salt, mintTxid, vout));
            await js.InvokeVoidAsync("downloadTextFile", ics, "digidollar-vault.ics", "text/calendar;charset=utf-8");
            return true;
        }
        catch (JSException) { return false; }
    }

    /// <summary>A download is easy to miss, on a phone above all: say it's saved, or that it couldn't be made.</summary>
    public static void Say(NotificationService notifications, LocalizationService l, bool saved)
    {
        if (saved) notifications.Show(l.T("dd.vault.calendar.saved"), ToastType.Success, 3500);
        else notifications.Show(l.T("dd.vault.calendar.failed"), ToastType.Error, 5000);
    }
}
