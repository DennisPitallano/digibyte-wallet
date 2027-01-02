using System.Globalization;
using System.Text.Json;

namespace DigiByte.Pay.Web.Components.Shared;

/// <summary>An audit log entry as a sentence: "You recorded a refund of 250 DGB".</summary>
public static class ActivityText
{
    public static string For(string action, string actorType, string? summary, string? metadata)
    {
        var who = actorType.ToLowerInvariant() switch { "session" => "You", "system" => "DigiPay", _ => "Your website or a tablet" };
        var name = Quoted(summary);
        var store = name is null ? "the store" : $"“{name}”";
        return action switch
        {
            "session.refund" => $"{who} recorded a refund{Of(Dgb(metadata, "amountSatoshis"))}",
            "session.void" => $"{who} cancelled a payment",
            "session.late_reconciled" => $"A late payment{Of(Dgb(metadata, "receivedSatoshis"))} arrived after its time was up",
            "session.extra_payment" => "A customer paid twice. Send the extra payment back",
            "store.create" => $"{who} added the store {store}",
            "store.update" => $"{who} changed {Fields(metadata)} of {store}",
            "store.delete" => $"{who} deleted the store {store}",
            "store.dd_key_set" => $"{who} set up DigiDollar for {store}",
            "store.dd_key_replaced" => $"{who} replaced the DigiDollar key of {store}",
            "store.dd_key_removed" => $"{who} turned DigiDollar off for {store}",
            "key.create" => $"{who} created {Key(metadata)}",
            "key.revoke" => $"{who} revoked {Key(metadata)}",
            "map.publish" => $"{who} put {store} on the merchant map",
            "map.update" => $"{who} changed the map listing of {store}",
            "map.remove" => $"{who} took {store} off the merchant map",
            "map.confirm" => $"{who} confirmed the map listing of {store}",
            // Anything newer than this page: what the API wrote, or the bare action.
            _ => string.IsNullOrWhiteSpace(summary) ? action : summary,
        };
    }

    public static string Icon(string action) => action switch
    {
        "session.refund" => "undo",
        "session.void" or "store.delete" or "key.revoke" or "map.remove" => "ban",
        "session.extra_payment" => "alert",
        _ when action.StartsWith("session.", StringComparison.Ordinal) => "receipt",
        _ when action.StartsWith("key.", StringComparison.Ordinal) => "key",
        _ when action.StartsWith("map.", StringComparison.Ordinal) => "map-pin",
        _ => "store",
    };

    private static string Of(string? amount) => amount is null ? "" : $" of {amount}";

    /// <summary>An amount in DGB; null for a DigiDollar payment, which has none.</summary>
    private static string? Dgb(string? metadata, string property) =>
        Read(metadata, root => root.TryGetProperty(property, out var v) && v.TryGetInt64(out var satoshis) && satoshis > 0
            ? (satoshis / 100_000_000m).ToString("#,0.########", CultureInfo.InvariantCulture) + " DGB" : null);

    private static string Key(string? metadata) =>
        Read(metadata, root => root.TryGetProperty("label", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null) is { Length: > 0 } label
            ? $"the API key “{label}”" : "an API key";

    private static string Fields(string? metadata)
    {
        var fields = Read(metadata, root => root.TryGetProperty("fields", out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.String).Select(f => FieldName(f.GetString()!)).Distinct().ToList() : null);
        return fields switch
        {
            null or [] => "the settings",
            [var only] => only,
            _ => $"{string.Join(", ", fields.SkipLast(1))} and {fields[^1]}",
        };
    }

    private static string FieldName(string field) => field switch
    {
        "name" => "the name",
        "receive" => "where payments go",
        "network" => "the network",
        "webhook" => "the webhook address",
        "webhookSecret" => "the signing secret",
        "defaultCurrency" => "the currency",
        "pay_page" => "the pay page",
        "posItems" => "the items on the till",
        "digidollar" => "DigiDollar",
        "buyer_choice" => "how customers can pay",
        "expiry" => "the time to pay",
        _ => "the settings",
    };

    private static string? Quoted(string? summary)
    {
        if (summary is null) return null;
        var first = summary.IndexOf('"');
        var last = summary.LastIndexOf('"');
        return last > first + 1 ? summary[(first + 1)..last] : null;
    }

    // Long metadata is cut off by the API, so it isn't always whole JSON.
    private static T? Read<T>(string? json, Func<JsonElement, T?> read) where T : class
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? read(doc.RootElement) : null;
        }
        catch (JsonException) { return null; }
    }
}
