namespace DigiByte.Pay.Api.Data;

/// <summary>
/// Visitors saying that something on the map is wrong (specs/048 data-model). Open reports for the same target and reason
/// are one row with a count, which doesn't prove different people. Nothing about the visitors is stored.
/// </summary>
public class MapReport
{
    /// <summary><c>rpt_</c> + random.</summary>
    public required string Id { get; init; }
    /// <summary>A <see cref="MapListing"/> or <see cref="MapPlace"/> id.</summary>
    public required string TargetId { get; init; }
    /// <summary>One of <see cref="MapReportReason.All"/>.</summary>
    public required string Reason { get; init; }
    public int Count { get; set; } = 1;
    /// <summary>JSON list with the first 2 and the latest 3 notes, each up to 280 characters.</summary>
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public DateTime LastReportedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
}

public static class MapReportReason
{
    public static readonly IReadOnlyList<string> All = ["closed", "no_dgb", "wrong_place", "abusive", "owner_removal"];
}
