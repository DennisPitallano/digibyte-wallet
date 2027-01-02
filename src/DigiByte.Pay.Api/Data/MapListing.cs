namespace DigiByte.Pay.Api.Data;

/// <summary>
/// What a merchant publishes about one store on the public merchant map (specs/048 data-model). Whether it is public right
/// now is decided only by <see cref="Services.Map.MapVisibility"/>.
/// </summary>
public class MapListing
{
    /// <summary><c>lst_</c> + random. Used in public links instead of the store id.</summary>
    public required string Id { get; init; }
    public required string StoreId { get; init; }
    public required string MerchantId { get; init; }

    public string Name { get; set; } = "";
    /// <summary>One of <see cref="MapCategory.All"/>.</summary>
    public string Category { get; set; } = MapCategory.Other;
    public string? Description { get; set; }
    public string? Website { get; set; }
    public string? Phone { get; set; }
    /// <summary>Weekly opening hours as JSON, in the store's local time.</summary>
    public string? Hours { get; set; }
    /// <summary>IANA name. Required when <see cref="Hours"/> is set.</summary>
    public string? TimeZone { get; set; }
    /// <summary>ISO 3166-1 alpha-2.</summary>
    public string Country { get; set; } = "";

    // PRIVATE: exactly what the merchant entered. For an approximate listing this may be someone's home. Only the merchant's
    // own endpoints may read these three; public and operator code reads the Public* fields below.
    public string? Address { get; set; }
    public double? Lat { get; set; }
    public double? Lon { get; set; }

    /// <summary>Show only the area, not the address.</summary>
    public bool Approximate { get; set; }

    // PUBLIC: the exact values, or the area's name and the centre of its grid cell (Services.Map.AreaGrid).
    public string? PublicAddress { get; set; }
    public double? PublicLat { get; set; }
    public double? PublicLon { get; set; }

    public bool ShowRecentlyPaid { get; set; }
    /// <summary>Set once a day by the map's daily job; false whenever <see cref="ShowRecentlyPaid"/> is off.</summary>
    public bool RecentlyPaid { get; set; }

    /// <summary>Null = draft, or taken off the map.</summary>
    public DateTime? PublishedAt { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    /// <summary>Left the map after a long quiet time. Only the merchant brings it back.</summary>
    public DateTime? LapsedAt { get; set; }

    /// <summary>Set by an operator, and only an operator clears it, whatever the merchant edits or removes.</summary>
    public DateTime? HiddenAt { get; set; }
    public string? HiddenReason { get; set; }
    /// <summary>The merchant's open request for another look; cleared when an operator answers.</summary>
    public DateTime? ReviewRequestedAt { get; set; }
    /// <summary>Null = waiting to be looked over by an operator.</summary>
    public DateTime? ReviewedAt { get; set; }

    /// <summary>Why an operator took the listing's pictures off. Cleared by the next one the merchant adds.</summary>
    public string? PicturesRefused { get; set; }

    /// <summary>The community place the merchant says is this store.</summary>
    public string? ReplacesPlaceId { get; set; }

    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    /// <summary>New on every write, so an operator never acts on something they haven't seen.</summary>
    public Guid Version { get; set; } = Guid.NewGuid();
}

/// <summary>The fixed set of categories for listings and community places.</summary>
public static class MapCategory
{
    public const string Other = "other";
    public static readonly IReadOnlyList<string> All = ["food", "shopping", "services", "travel", "health", "entertainment", Other];
}
