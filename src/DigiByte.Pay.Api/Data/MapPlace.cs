namespace DigiByte.Pay.Api.Data;

/// <summary>
/// A business without a DigiPay store, suggested by a visitor (specs/048 data-model). Nothing about the visitor is stored.
/// Not public until an operator has set its pin and approved it.
/// </summary>
public class MapPlace
{
    /// <summary><c>plc_</c> + random.</summary>
    public required string Id { get; init; }
    public required string Name { get; set; }
    /// <summary>One of <see cref="MapCategory.All"/>.</summary>
    public required string Category { get; set; }
    public string? Website { get; set; }
    /// <summary>ISO 3166-1 alpha-2.</summary>
    public required string Country { get; set; }
    public required string Address { get; set; }

    /// <summary>The town the visitor picked. Used to find duplicates, never shown as the pin.</summary>
    public required string Town { get; set; }
    public double TownLat { get; set; }
    public double TownLon { get; set; }

    /// <summary>The visitor's pin, if they placed one, until the operator confirms or moves it. Required to approve.</summary>
    public double? Lat { get; set; }
    public double? Lon { get; set; }

    public bool AcceptsDgb { get; set; }
    public bool AcceptsDd { get; set; }

    /// <summary>Public page showing that the business takes DGB. Shown to operators only, and never opened by DigiPay.</summary>
    public required string ProofUrl { get; set; }

    public string Status { get; set; } = MapPlaceStatus.Waiting;
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    /// <summary>When an operator last approved or rechecked it.</summary>
    public DateTime? CheckedAt { get; set; }
    /// <summary>When an operator rejected it, so it can be deleted 12 months later.</summary>
    public DateTime? RejectedAt { get; set; }
    /// <summary>New on every write, so an operator never acts on something they haven't seen.</summary>
    public Guid Version { get; set; } = Guid.NewGuid();
}

public static class MapPlaceStatus
{
    public const string Waiting = "waiting";
    public const string Approved = "approved";
    public const string Rejected = "rejected";
    /// <summary>Taken down, for example at the owner's request. Kept so that a new suggestion of it is flagged.</summary>
    public const string Removed = "removed";
    /// <summary>The owner's own listing took its place.</summary>
    public const string Replaced = "replaced";
}
