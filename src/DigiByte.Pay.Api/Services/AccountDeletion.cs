using System.Threading.Channels;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services;

public sealed record OpenPayment(string Id, string StoreId, string StoreName, string? Label, string Status);

/// <param name="ConfirmText">What the merchant types to confirm.</param>
/// <param name="Open">The newest <see cref="AccountDeletion.OpenShown"/> payments in progress; <paramref name="OpenCount"/> counts all.</param>
/// <param name="WatchedCount">Finished payments still watched for money that arrives late. They don't stop the deletion.</param>
public sealed record AccountDeletionPreview(
    string ConfirmText, int StoreCount, int PaymentCount, int OpenCount, IReadOnlyList<OpenPayment> Open, int WatchedCount);

/// <summary>
/// Deletes a merchant's account and everything tied to it, in one transaction. What stays: the address counters
/// (<see cref="DdKeySequence"/>, <see cref="DgbKeySequence"/>), so no used address is given out again, and what operators did
/// on the merchant map (<see cref="MapOperatorAction"/>).
/// </summary>
public sealed class AccountDeletion(DigiPayDbContext db, AccountDeletionFollowUp followUp, ILogger<AccountDeletion> log)
{
    public const int OpenShown = 5;

    /// <summary>The account name without a trailing "…", which the default names end in and few keyboards have.</summary>
    public static string ConfirmTextOf(PayMerchant merchant)
    {
        var text = merchant.DisplayName.Trim().TrimEnd('…').TrimEnd();
        return text.Length > 0 ? text : "DELETE";
    }

    /// <summary>
    /// Payments that stop a deletion: open for payment, or paid and not yet final. Sandbox payments never move by themselves,
    /// and an open one past its deadline only waits for the monitor to close it, so neither counts.
    /// </summary>
    private IQueryable<PaySession> InProgress(string merchantId, DateTime now) => db.Sessions.AsNoTracking().Where(s =>
        s.MerchantId == merchantId && !s.Simulated
        && ((s.Status == PaySessionStatus.Pending && s.ExpiresAt > now) || s.Status == PaySessionStatus.Seen || s.Status == PaySessionStatus.Paid));

    public async Task<AccountDeletionPreview> PreviewAsync(PayMerchant merchant, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var inProgress = InProgress(merchant.Id, now);
        var open = await inProgress.OrderByDescending(s => s.CreatedAt).Take(OpenShown)
            .Select(s => new { s.Id, s.StoreId, StoreName = db.Stores.Where(x => x.Id == s.StoreId).Select(x => x.Name).FirstOrDefault(), s.Label, s.Status })
            .ToListAsync(ct);
        var openCount = await inProgress.CountAsync(ct);
        var watched = await InvoiceMonitor.SessionsToWatch(db, now).CountAsync(s => s.MerchantId == merchant.Id
            && s.Status != PaySessionStatus.Pending && s.Status != PaySessionStatus.Seen && s.Status != PaySessionStatus.Paid, ct);
        return new(ConfirmTextOf(merchant),
            await db.Stores.CountAsync(s => s.MerchantId == merchant.Id, ct),
            await db.Sessions.CountAsync(s => s.MerchantId == merchant.Id, ct),
            openCount,
            open.Select(s => new OpenPayment(s.Id, s.StoreId, s.StoreName ?? "Deleted store", s.Label, s.Status.ToString().ToLowerInvariant())).ToList(),
            watched);
    }

    /// <summary>False, with nothing changed, while a payment is in progress.</summary>
    public async Task<bool> DeleteAsync(string merchantId, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Locks the stores first: a payment being created waits here for its address, so the counters below are final.
        await db.Stores.Where(s => s.MerchantId == merchantId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.NextAddressIndex, s => s.NextAddressIndex), ct);
        if (await InProgress(merchantId, DateTime.UtcNow).AnyAsync(ct)) return false;

        var stores = await db.Stores.AsNoTracking().Where(s => s.MerchantId == merchantId).ToListAsync(ct);
        await DgbKeySequences.RememberAsync(db, stores, ct);

        var storeIds = await StoreIdsAsync(merchantId, stores, ct);
        await RememberDdPaidAsync(storeIds, ct);
        var payments = await EraseAsync(db, merchantId, storeIds, ct);
        await transaction.CommitAsync(ct);

        followUp.Add(merchantId, storeIds);
        log.LogInformation("A merchant deleted their account: {Stores} stores, {Payments} payments", stores.Count, payments);
        return true;
    }

    /// <summary>The merchant's stores, and those deleted earlier: their webhook messages and DigiDollar addresses are still here.</summary>
    private async Task<List<string>> StoreIdsAsync(string merchantId, List<PayStore> stores, CancellationToken ct)
    {
        var past = await db.Sessions.Where(s => s.MerchantId == merchantId).Select(s => s.StoreId)
            .Union(db.AuditEvents.Where(a => a.MerchantId == merchantId && a.TargetType == "Store").Select(a => a.TargetId))
            .ToListAsync(ct);
        return stores.Select(s => s.Id).Concat(past).Distinct().ToList();
    }

    /// <summary>
    /// Keeps the highest paid index of each DigiDollar key before its address rows go. Other stores can share the key, and
    /// without it their count of unpaid addresses in a row would start from 0 and warn for nothing.
    /// </summary>
    private async Task RememberDdPaidAsync(List<string> storeIds, CancellationToken ct)
    {
        var paid = await db.DdAddresses.Where(a => storeIds.Contains(a.StoreId) && a.FirstPaidAt != null)
            .GroupBy(a => a.DdKeyId).Select(g => new { Key = g.Key, Last = g.Max(a => a.Index) }).ToListAsync(ct);
        foreach (var key in paid)
            await db.DdKeySequences.Where(k => k.Id == key.Key && (k.LastPaidIndex == null || k.LastPaidIndex < key.Last))
                .ExecuteUpdateAsync(set => set.SetProperty(k => k.LastPaidIndex, key.Last), ct);
    }

    /// <summary>Deletes every row tied to the merchant or the stores. Returns how many payments went.</summary>
    public static async Task<int> EraseAsync(DigiPayDbContext db, string merchantId, List<string> storeIds, CancellationToken ct)
    {
        await db.MapReports.Where(r => db.MapListings.Any(l => l.MerchantId == merchantId && l.Id == r.TargetId)).ExecuteDeleteAsync(ct);
        await db.MapListings.Where(l => l.MerchantId == merchantId).ExecuteDeleteAsync(ct);
        await db.WebhookDeliveries.Where(d => storeIds.Contains(d.StoreId)).ExecuteDeleteAsync(ct);
        await db.DdAddresses.Where(a => storeIds.Contains(a.StoreId)).ExecuteDeleteAsync(ct);
        await db.IdempotencyRecords.Where(r => r.MerchantId == merchantId).ExecuteDeleteAsync(ct);
        await db.SessionOptions.Where(o => db.Sessions.Any(s => s.Id == o.SessionId && s.MerchantId == merchantId)).ExecuteDeleteAsync(ct);
        var payments = await db.Sessions.Where(s => s.MerchantId == merchantId).ExecuteDeleteAsync(ct);
        await db.PosPairings.Where(p => p.MerchantId == merchantId).ExecuteDeleteAsync(ct);
        await db.ApiKeys.Where(k => k.MerchantId == merchantId).ExecuteDeleteAsync(ct);
        await db.MerchantSessions.Where(s => s.MerchantId == merchantId).ExecuteDeleteAsync(ct);
        await db.AuditEvents.Where(a => a.MerchantId == merchantId).ExecuteDeleteAsync(ct);
        await db.Stores.Where(s => s.MerchantId == merchantId).ExecuteDeleteAsync(ct);
        await db.Merchants.Where(m => m.Id == merchantId).ExecuteDeleteAsync(ct);
        return payments;
    }
}

/// <summary>
/// Erases once more, a few minutes after a deletion: a request or webhook that was already running can still write a row (an
/// activity log entry, a webhook result, a payment) after the account is gone. Kept in memory: a restart ends those too.
/// </summary>
public sealed class AccountDeletionFollowUp(IServiceScopeFactory scopes, ILogger<AccountDeletionFollowUp> log) : BackgroundService
{
    private static readonly TimeSpan Wait = TimeSpan.FromMinutes(5);
    private readonly Channel<(string MerchantId, List<string> StoreIds, DateTime Due)> _queue =
        Channel.CreateUnbounded<(string, List<string>, DateTime)>();

    public void Add(string merchantId, List<string> storeIds) => _queue.Writer.TryWrite((merchantId, storeIds, DateTime.UtcNow + Wait));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var (merchantId, storeIds, due) in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            var wait = due - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, stoppingToken);
            try
            {
                using var scope = scopes.CreateScope();
                await AccountDeletion.EraseAsync(scope.ServiceProvider.GetRequiredService<DigiPayDbContext>(), merchantId, storeIds, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(ex, "Second pass of an account deletion failed"); }
        }
    }
}
