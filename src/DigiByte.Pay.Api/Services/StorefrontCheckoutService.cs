using System.Globalization;
using System.Security.Cryptography;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Endpoints;
using DigiByte.Wallet.Models;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services;

/// <summary>
/// The store pay page (specs/045): what a shopper sees, and the checkout made from the amount they enter. The shopper
/// sends an amount, its unit and a note; the server alone decides the address, the rate and the DGB amount.
/// </summary>
public sealed class StorefrontCheckoutService(
    DigiPayDbContext db,
    DgbPriceService prices,
    SessionOptionService options,
    StoreAddressAllocator addresses,
    StorefrontLimiter limiter,
    IChainServiceProvider chains,
    ILogger<StorefrontCheckoutService> log)
{
    public const string Source = "storefront";
    public const int MaxOpen = 15;
    public const int MaxNote = 60;

    /// <summary>With this many unused storefront addresses past the last paid one, an old one is used again.</summary>
    public const int UnusedRun = 15;

    /// <summary>
    /// With this many DigiDollar addresses in a row unpaid, a checkout stops offering DigiDollar (research R6). The
    /// wallet's deeper search goes 500, and the checkouts already open can add at most <see cref="MaxOpen"/>.
    /// </summary>
    public const int DdCutoffRun = 400;

    public static readonly TimeSpan Expiry = TimeSpan.FromMinutes(10);

    private const decimal MinDgb = 0.1m;
    private const decimal MaxUsd = 10_000m;
    private const decimal MaxDgbWithoutRate = 10_000_000m;
    private const int ReuseChecks = 3;
    private static readonly TimeSpan ReuseCheckTime = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan LateWatch = TimeSpan.FromDays(3);

    /// <summary>
    /// What lists, counts, exports and analytics include: everything but storefront checkouts that expired unpaid
    /// (FR-018). A late payment changes the status, so such a checkout comes back by itself.
    /// </summary>
    public static readonly System.Linq.Expressions.Expression<Func<PaySession, bool>> Listed =
        s => !(s.Source == Source && s.Status == PaySessionStatus.Expired);

    public static bool IsAvailable(PayStore store) => store.PayPageEnabled && !string.IsNullOrEmpty(store.Xpub);

    /// <summary>The unit the shopper types in: the store's default currency, with DigiDollar read as US dollars.</summary>
    public static string CurrencyOf(PayStore store) => store.DefaultCurrency switch
    {
        null or "" or "DD" => "USD",
        var code => code,
    };

    public async Task<bool> HasRateAsync(string currency, CancellationToken ct) =>
        currency == "DGB" || await prices.GetAsync(currency, ct) is not null;

    public sealed record Refusal(int Status, string Error, TimeSpan? RetryAfter = null);

    public async Task<(string? SessionId, Refusal? Refusal)> CreateAsync(
        string storeId, string? amountText, string? unit, string? noteText, string visitor, CancellationToken ct)
    {
        var store = await db.Stores.FirstOrDefaultAsync(s => s.Id == storeId, ct);
        if (store is null) return Refuse(404, "not_found");
        if (!IsAvailable(store)) return Refuse(409, "pay_page_off");

        var note = new string((noteText ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (note.Length > MaxNote) return Refuse(400, "invalid_note");

        var currency = CurrencyOf(store);
        var sent = unit?.Trim().ToUpperInvariant();
        var quote = currency == "DGB" ? null : await prices.GetAsync(currency, ct);
        var rateMissing = currency != "DGB" && quote is null;
        // DGB is typed only by a DGB store, or when the store's currency can't be priced.
        if (sent != currency && !(sent == "DGB" && rateMissing)) return Refuse(400, "invalid_unit");

        var decimals = sent == "DGB" ? 8 : FiatCurrencies.Find(sent)!.Decimals;
        if (!decimal.TryParse(amountText?.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0 || decimal.Round(amount, decimals) != amount)
            return Refuse(400, "invalid_amount");
        if (sent != "DGB" && quote is null) return Refuse(503, "no_rate");

        // Far above any sale, and small enough that the arithmetic below can't overflow.
        if (amount > 1_000_000_000_000m) return Refuse(400, "out_of_range");
        var dgb = sent == "DGB" ? amount : decimal.Round(amount / quote!.DgbPrice, 8);
        var usd = await prices.GetAsync("USD", ct);
        var tooMuch = usd is null ? dgb > MaxDgbWithoutRate : dgb * usd.DgbPrice > MaxUsd;
        if (dgb < MinDgb || tooMuch) return Refuse(400, "out_of_range");

        if (!limiter.TryAcquire(visitor, store.Id, out var wait)) return Refuse(429, "too_many_requests", wait);

        var gate = limiter.LockFor(store.Id);
        await gate.WaitAsync(ct);
        try
        {
            var now = DateTime.UtcNow;
            var open = await db.Sessions
                .Where(s => s.StoreId == store.Id && s.Source == Source && s.Status == PaySessionStatus.Pending && s.ExpiresAt > now)
                .Select(s => s.ExpiresAt)
                .ToListAsync(ct);
            if (open.Count >= MaxOpen) return Refuse(503, "busy", open.Min() - now);

            var (index, address) = await ReusableAsync(store, now, ct) ?? await addresses.AllocateAsync(store, ct);
            var fiat = sent != "DGB" ? sent : null;
            var fiatAmount = fiat is null ? (decimal?)null : amount;
            var price = fiat is null ? (decimal?)null : quote!.DgbPrice;
            // Starts on DGB; a DigiDollar address is made only if the shopper switches (research R6).
            var asked = new CreateSessionRequest(dgb, store.Id, fiat, fiatAmount, price, null, null, null, null, BuyerChoice: true);
            var session = new PaySession
            {
                Id = $"ses_{RandomNumberGenerator.GetString("abcdefghijkmnpqrstuvwxyz23456789", 16)}",
                MerchantId = store.MerchantId,
                StoreId = store.Id,
                AddressIndex = index,
                Address = address,
                AmountSatoshis = (long)Math.Round(dgb * 100_000_000m),
                FiatCurrency = fiat,
                FiatAmount = fiatAmount,
                DgbPriceAtCreation = price,
                ShopperNote = note.Length == 0 ? null : note,
                Source = Source,
                ExpiresAt = now + Expiry,
                BuyerChoice = options.Allowed(asked, store, "DGB") && await DdRunAllowsAsync(store),
            };
            db.Sessions.Add(session);
            if (session.BuyerChoice) db.SessionOptions.Add(SessionOptionService.DgbOption(session));
            await db.SaveChangesAsync(ct);
            return (session.Id, null);
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Whether the store's DigiDollar key can still give strangers an address. Counted per key, as the wallet scans, so a
    /// paid DigiDollar payment from anywhere (till, link, another store on the key) brings the offer back.
    /// </summary>
    private async Task<bool> DdRunAllowsAsync(PayStore store)
    {
        var runs = await MerchantMeEndpoints.DdUnpaidRunsAsync(db, [store.DdKeyId]);
        if (store.DdKeyId is null || !runs.TryGetValue(store.DdKeyId, out var run) || run < DdCutoffRun) return true;
        log.LogInformation("Store {StoreId} has {Run} DigiDollar addresses unpaid in a row; offering DGB only", store.Id, run);
        return false;
    }

    /// <summary>
    /// The address of an old storefront checkout to use again, or null to take a new one (research R1, data-model.md).
    /// The wallet stops looking after 20 unused addresses in a row, so abandoned checkouts must not push later payments
    /// out of its sight. Only an address the explorer shows no transaction on is ever used again.
    /// </summary>
    private async Task<(int Index, string Address)?> ReusableAsync(PayStore store, DateTime now, CancellationToken ct)
    {
        var lastPaid = await LastPaidIndexAsync(store, ct);
        var rows = await db.Sessions.AsNoTracking()
            .Where(s => s.StoreId == store.Id && s.AddressIndex > lastPaid)
            .Select(s => new
            {
                s.AddressIndex, s.Source, s.Status, s.Currency, s.PaidTxid, s.LockedAt, s.ExpiresAt,
                DgbAddress = db.SessionOptions.Where(o => o.SessionId == s.Id && o.Currency == "DGB")
                    .Select(o => o.Address).FirstOrDefault() ?? s.Address,
            })
            .ToListAsync(ct);

        // Only addresses the store's current xpub gives: a replaced key's addresses are not the wallet's to watch.
        var derived = new Dictionary<int, string>();
        string At(int index) => derived.TryGetValue(index, out var a)
            ? a
            : derived[index] = MerchantAddressService.DeriveAddress(store.Xpub!, store.Network, index);
        var run = rows.Where(r => r.DgbAddress == At(r.AddressIndex))
            .GroupBy(r => r.DgbAddress)
            .Where(g => g.Any(r => r.Source == Source))
            .ToList();
        if (run.Count < UnusedRun) return null;

        var candidates = run
            .Where(g => g.All(r => r.Source == Source && (
                (r.Status is PaySessionStatus.Expired or PaySessionStatus.Voided && r.PaidTxid == null)
                || (r.Currency == "DD" && r.LockedAt != null && r.ExpiresAt <= now - LateWatch
                    && r.Status is PaySessionStatus.Paid or PaySessionStatus.Confirmed or PaySessionStatus.Refunded))))
            .OrderBy(g => g.Max(r => r.ExpiresAt))
            .Take(ReuseChecks)
            .Select(g => (Index: g.First().AddressIndex, Address: g.Key));

        var chain = chains.For(store.Network);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(ReuseCheckTime);
        foreach (var candidate in candidates)
        {
            // Before stores with one key shared a counter, two of them could give out the same address.
            if (await db.Sessions.AnyAsync(s => s.StoreId != store.Id && s.Address == candidate.Address, ct)
                || await db.SessionOptions.AnyAsync(o => o.Address == candidate.Address
                    && db.Sessions.Any(s => s.Id == o.SessionId && s.StoreId != store.Id), ct))
                continue;
            try
            {
                var transactions = await chain.GetAddressTransactionsAsync(candidate.Address, 0, 1).WaitAsync(limit.Token);
                if (transactions.Count == 0) return candidate;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Not knowing is not the same as unused: take a new address instead.
                log.LogInformation(ex, "Explorer could not confirm an address is unused; not reusing for store {StoreId}", store.Id);
                return null;
            }
        }
        return null;
    }

    /// <summary>The highest index of the current xpub that received DGB, from any kind of payment; -1 when none has.</summary>
    private async Task<int> LastPaidIndexAsync(PayStore store, CancellationToken ct)
    {
        var paid = db.Sessions.AsNoTracking()
            .Where(s => s.StoreId == store.Id && ((s.Currency == "DGB" && s.PaidTxid != null) || s.ExtraCurrency == "DGB"))
            .OrderByDescending(s => s.AddressIndex)
            .Select(s => new
            {
                s.AddressIndex,
                DgbAddress = db.SessionOptions.Where(o => o.SessionId == s.Id && o.Currency == "DGB")
                    .Select(o => o.Address).FirstOrDefault() ?? s.Address,
            })
            .AsAsyncEnumerable();
        await foreach (var row in paid.WithCancellation(ct))
            if (row.DgbAddress == MerchantAddressService.DeriveAddress(store.Xpub!, store.Network, row.AddressIndex))
                return row.AddressIndex;
        return -1;
    }

    private static (string?, Refusal?) Refuse(int status, string error, TimeSpan? retryAfter = null) =>
        (null, new Refusal(status, error, retryAfter));
}
