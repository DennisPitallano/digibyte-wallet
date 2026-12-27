using System.Text.Json;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services.Map;

public enum MapReportResult { Stored, TooMany, QueueFull }

/// <summary>
/// Takes visitors' reports about places on the map (specs/048 FR-025, research R11). Anonymous, so: a few an hour per visitor, one
/// open report per place and reason, and a cap on open ones. Who reports is known only here, in memory, for the limit. DigiPay runs
/// one API instance; should two overlap during a deploy, the database's unique index still keeps reports merged.
/// </summary>
public sealed class MapReportIntake(IServiceScopeFactory scopes, TimeProvider? clock = null)
{
    public const int PerVisitor = 5;
    public const int MaxOpen = 500;
    /// <summary>The first notes and the latest ones: many junk reports can't keep a later request to remove a business out.</summary>
    private const int FirstNotes = 2, LatestNotes = 3;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _storing = new(1, 1);
    private readonly VisitorLimit _limit = new(PerVisitor);

    /// <summary>Stores a report that was already checked. A refused one doesn't count towards the visitor's limit.</summary>
    public async Task<(MapReportResult Result, TimeSpan RetryAfter)> AddAsync(string visitor, string targetId, string reason, string? note, CancellationToken ct)
    {
        await _storing.WaitAsync(ct);
        try
        {
            var now = _clock.GetUtcNow();
            if (_limit.WaitFor(visitor, now) is { } wait) return (MapReportResult.TooMany, wait);
            if (!await StoreAsync(targetId, reason, note, now.UtcDateTime, ct)) return (MapReportResult.QueueFull, TimeSpan.Zero);
            _limit.Count(visitor, now);
            return (MapReportResult.Stored, TimeSpan.Zero);
        }
        finally { _storing.Release(); }
    }

    private async Task<bool> StoreAsync(string targetId, string reason, string? note, DateTime now, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DigiPayDbContext>();
            var open = await db.MapReports.AsNoTracking().FirstOrDefaultAsync(r => r.TargetId == targetId && r.Reason == reason && r.ResolvedAt == null, ct);
            if (open is not null)
            {
                var notes = WithNote(open.Notes, note);
                // Only while it is still open: an operator may resolve it at this moment, and then this is a new report.
                if (await db.MapReports.Where(r => r.Id == open.Id && r.ResolvedAt == null && r.Count == open.Count)
                        .ExecuteUpdateAsync(u => u.SetProperty(r => r.Count, r => r.Count + 1).SetProperty(r => r.LastReportedAt, now).SetProperty(r => r.Notes, notes), ct) == 1)
                    return true;
                if (attempt < 3) continue;
                throw new InvalidOperationException("The report kept changing while it was stored.");
            }
            if (await db.MapReports.CountAsync(r => r.ResolvedAt == null, ct) >= MaxOpen) return false;
            db.MapReports.Add(new MapReport { Id = $"rpt_{RandomId.New(16)}", TargetId = targetId, Reason = reason, Notes = WithNote(null, note), CreatedAt = now, LastReportedAt = now });
            try
            {
                await db.SaveChangesAsync(ct);
                return true;
            }
            catch (DbUpdateException) when (attempt < 3) { /* another instance has just added the same one */ }
        }
    }

    public static List<string> NotesOf(string? stored) => stored is null ? [] : JsonSerializer.Deserialize<List<string>>(stored) ?? [];

    private static string? WithNote(string? stored, string? note)
    {
        if (note is null) return stored;
        var notes = NotesOf(stored);
        if (notes.Count >= FirstNotes + LatestNotes) notes.RemoveAt(FirstNotes);
        notes.Add(note);
        return JsonSerializer.Serialize(notes);
    }
}
