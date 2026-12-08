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

    public static async Task AddAsync(IJSRuntime js, DateTimeOffset unlockAt, string summary, string body, string mintTxid, int vout)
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
        }
        catch (JSException) { }
    }
}
