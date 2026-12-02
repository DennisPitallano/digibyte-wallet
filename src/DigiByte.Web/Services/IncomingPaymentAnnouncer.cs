using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using Microsoft.JSInterop;

namespace DigiByte.Web.Services;

/// <summary>
/// Says "payment received" once per incoming transaction, for the whole app. Home and Receive share this one instance:
/// the list of transactions already seen lasts as long as the app, starts from the wallet's saved history when there is
/// one, and starts again on a wallet switch. It used to belong to each page, so every return to Home seeded it again
/// from saved history that did not have the payment yet, and the same notice came back on each visit
/// (spec 025, FR-022, FR-026).
/// </summary>
/// <param name="seasonalStyle">How the notice is drawn today (spec 037): gift-wrapped on 24–25 December (FR-018), with
/// rising hearts at Valentine's. Only how it looks changes; the text and the once-per-payment rule stay the same.</param>
public sealed class IncomingPaymentAnnouncer(NotificationService notifications, IJSRuntime js, SoundService? sounds = null,
    Func<ToastStyle>? seasonalStyle = null)
{
    private string? _walletId;
    // Transaction IDs already seen for the wallet; null until the first list (saved or from the network) has been recorded.
    private HashSet<string>? _known;

    /// <summary>
    /// Records the wallet's saved history as already seen, if nothing has been recorded for it yet. A payment that is in the
    /// saved history is then never announced, and one that is not can be.
    /// </summary>
    public void Seed(string? walletId, IReadOnlyList<TransactionRecord>? saved)
    {
        if (string.IsNullOrEmpty(walletId) || saved is not { Count: > 0 }) return;
        Follow(walletId);
        _known ??= saved.Select(t => t.TxId).ToHashSet();
    }

    /// <summary>Forgets what has been seen (a wallet switch): the next list is recorded without announcing anything.</summary>
    public void Forget()
    {
        _walletId = null;
        _known = null;
    }

    /// <summary>
    /// Reports a freshly loaded list. Shows the notice for transactions that just arrived, except
    /// <paramref name="celebrated"/>: those are the wallet's first payment, which the celebration announces instead.
    /// </summary>
    public async Task AnnounceAsync(string? walletId, IReadOnlyList<TransactionRecord> transactions, bool hideAmounts,
        IReadOnlyCollection<string>? celebrated = null)
    {
        if (string.IsNullOrEmpty(walletId)) return;
        Follow(walletId);

        var arrived = NewArrivals.Find(_known, transactions, DateTime.UtcNow)
            .Where(t => celebrated is null || !celebrated.Contains(t.TxId))
            .ToList();
        _known ??= [];
        foreach (var t in transactions) _known.Add(t.TxId);
        if (arrived.Count == 0) return;

        var message = hideAmounts
            ? (arrived.Count == 1 ? "Payment received" : $"{arrived.Count} payments received")
            : arrived.Count == 1
                ? $"+{arrived[0].AmountDgb:0.########} DGB received"
                : $"{arrived.Count} payments received, +{arrived.Sum(t => t.AmountDgb):0.########} DGB";
        var style = seasonalStyle?.Invoke() ?? ToastStyle.Default;
        notifications.Success(message, style);
        try { await js.InvokeVoidAsync("domHelpers.haptic", new[] { 15, 40, 25 }); } catch { }
        if (sounds is not null) await sounds.PlayAsync(Sound.Receive, SoundService.FlourishFor(style));
    }

    private void Follow(string walletId)
    {
        if (_walletId == walletId) return;
        _walletId = walletId;
        _known = null;
    }
}
