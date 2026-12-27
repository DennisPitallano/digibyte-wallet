namespace DigiByte.Pay.Api.Data;

/// <summary>
/// The record of what operators did on the merchant map (specs/048 FR-036). Separate from <see cref="AuditEvent"/>, which
/// merchants can read. Rows are never changed or deleted.
/// </summary>
public class MapOperatorAction
{
    /// <summary><c>act_</c> + random.</summary>
    public required string Id { get; init; }
    public required string OperatorMerchantId { get; init; }
    /// <summary>One of the names in the data model, e.g. <c>hide</c>.</summary>
    public required string Action { get; init; }
    /// <summary>The listing, place or report. Null for opening and closing the map.</summary>
    public string? TargetId { get; init; }
    /// <summary>The listing's owner, kept so that the queue can flag an account even after its store is deleted.</summary>
    public string? TargetMerchantId { get; init; }
    public string? Reason { get; init; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
}
