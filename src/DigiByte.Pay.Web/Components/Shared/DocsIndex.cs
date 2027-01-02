using DigiByte.Pay.Web.Components.Pages;

namespace DigiByte.Pay.Web.Components.Shared;

/// <summary>Every docs page and section, for the search box. Built from the pages' own "On this page" lists, so it can't go stale.</summary>
public static class DocsIndex
{
    public sealed record Entry(string Href, string Label, string Page, string Words);

    private static readonly Dictionary<string, DocsTocItem[]> Sections = new()
    {
        ["/docs"] = Docs.Toc,
        ["/docs/payments"] = DocsPayments.Toc,
        ["/docs/webhooks"] = DocsWebhooks.Toc,
        ["/docs/tools"] = DocsTools.Toc,
        ["/docs/api"] = ApiDocs.Toc,
        ["/docs/woocommerce"] = WooCommerceDocs.Toc,
        ["/docs/pos"] = PosDocs.Toc,
    };

    /// <summary>What people call things that the headings name differently.</summary>
    private static readonly Dictionary<string, string> AlsoCalled = new()
    {
        ["/docs#qs-key"] = "token secret authorization bearer",
        ["/docs#qs-receive"] = "xpub wallet address payout",
        ["/docs#qs-session"] = "invoice payment order create",
        ["/docs#qs-webhook"] = "signature hmac callback notify",
        ["/docs#testing"] = "sandbox testnet fake coins",
        ["/docs#local-dev"] = "localhost tunnel development",
        ["/docs/payments#lifecycle"] = "status pending seen paid confirmed expired confirmations",
        ["/docs/payments#stores"] = "xpub wallet address payout",
        ["/docs/payments#checkout"] = "iframe popup modal button javascript return url",
        ["/docs/payments#retries"] = "idempotency duplicate key",
        ["/docs/payments#late-payments"] = "expired underpaid too late",
        ["/docs/payments#digidollar"] = "dd stablecoin usd dollar",
        ["/docs/webhooks#webhooks"] = "signature hmac callback notify events retry",
        ["/docs/tools#storefront-qr"] = "print poster sticker pay page nfc",
        ["/docs/tools#merchant-map"] = "listing place shop directory",
        ["/docs/tools#donation-button"] = "tip jar widget",
        ["/docs/api#sessions"] = "invoice payment order",
        ["/docs/api#create-session"] = "invoice payment order amount fiat currency",
        ["/docs/api#void-session"] = "cancel",
        ["/docs/api#verify-signature"] = "hmac secret",
        ["/docs/api#embed"] = "iframe popup modal javascript",
        ["/docs/api#public"] = "price rate stats",
        ["/docs/api#errors"] = "400 401 403 404 409 429",
        ["/sdks"] = "node python .net csharp npm pip nuget library",
        ["/docs/woocommerce"] = "wordpress shop plugin",
        ["/docs/pos"] = "tablet till counter in person",
    };

    public static IReadOnlyList<Entry> All { get; } = DocsLayout.Pages
        .SelectMany(p => new[] { Make(p.Href, p.Label, p.Label) }
            .Concat(Sections.GetValueOrDefault(p.Href, []).Select(s => Make($"{p.Href}#{s.Id}", s.Label, p.Label))))
        .ToArray();

    private static Entry Make(string href, string label, string page) =>
        new(href, label, page, $"{label} {page} {AlsoCalled.GetValueOrDefault(href)}");

    /// <summary>Entries that have every typed word; those with them in their own name come first.</summary>
    public static IReadOnlyList<Entry> Find(string? query, int max = 8)
    {
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return [];
        bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
        return All.Where(e => words.All(w => Has(e.Words, w)))
            .OrderByDescending(e => words.Count(w => Has(e.Label, w)))
            .ThenByDescending(e => e.Label.StartsWith(words[0], StringComparison.OrdinalIgnoreCase))
            .Take(max).ToArray();
    }
}
