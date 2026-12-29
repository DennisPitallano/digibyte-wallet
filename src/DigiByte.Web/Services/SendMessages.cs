using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;

namespace DigiByte.Web.Services;

/// <summary>A text by its key in the locale files, with its values. Without a key, <see cref="Text"/> is shown as it is.</summary>
public sealed record SendMessage(string? Key, params object[] Args)
{
    public string? Text { get; init; }

    public string In(LocalizationService l) => Key is null ? Text ?? "" : l.T(Key, Args);
}

/// <summary>What the Send screen says when a payment can't be made. Pure, so every case can be tested without the page.</summary>
public static class SendMessages
{
    /// <summary>True when the payment may be out all the same: the screen must not say it wasn't sent, nor offer a plain retry.</summary>
    public static bool MaybeSent(Exception ex) => ex is BroadcastException { Failure: BroadcastFailure.Unknown };

    public static SendMessage Failure(Exception ex) => ex switch
    {
        CoinReadException => new("send.error.coins_unread"),
        BroadcastException { Failure: BroadcastFailure.Unknown } => new("send.unsure.body"),
        BroadcastException { Failure: BroadcastFailure.NotSent } => new("send.error.servers_down"),
        BroadcastException { Failure: BroadcastFailure.Rejected } refused => Refusal(refused.Reason ?? ""),
        FormatException => new("send.error.invalid_address"),
        InvalidOperationException when Has(ex.Message, "No UTXOs available") => new("send.error.no_coins"),
        InvalidOperationException when Has(ex.Message, "Insufficient funds") => new("send.error.funds_changed"),
        _ => new(null) { Text = ex.Message },
    };

    private static SendMessage Refusal(string reason) => reason switch
    {
        _ when Has(reason, "too-long-mempool-chain") => new("send.error.mempool_chain"),
        _ when Has(reason, "insufficient fee") || Has(reason, "fee not met") => new("send.error.fee_too_low"),
        _ when Has(reason, "dust") => new("send.error.dust"),
        _ when Has(reason, "txn-mempool-conflict") => new("send.error.mempool_conflict"),
        _ when Has(reason, "missingorspent") || Has(reason, "missing-inputs") || Has(reason, "missing inputs") => new("send.error.inputs_spent"),
        _ => new("send.error.rejected", reason),
    };

    /// <summary>A spending limit that blocks this payment, or the note that it is over or near one. Null when there is nothing to say.</summary>
    public static SendMessage? Limit(SpendingCheckResult? check, decimal amountDgb, LocalizationService l)
    {
        if (check is null || (check.Allowed && !check.Warning)) return null;
        var period = l.T(check.PeriodLabel switch { "weekly" => "send.limit.weekly", "monthly" => "send.limit.monthly", _ => "send.limit.daily" });
        var total = check.SpentInPeriod + amountDgb;
        if (!check.Allowed)
            return new("send.limit.blocked", period, check.SpentInPeriod.ToString("N4"), check.LimitForPeriod.ToString("N4"));
        return total > check.LimitForPeriod
            ? new("send.limit.over", period, total.ToString("N4"), check.LimitForPeriod.ToString("N4"))
            : new("send.limit.near", period, total.ToString("N4"), check.LimitForPeriod.ToString("N4"));
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);
}
