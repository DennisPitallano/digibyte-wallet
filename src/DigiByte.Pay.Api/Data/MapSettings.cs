namespace DigiByte.Pay.Api.Data;

/// <summary>The merchant map's single settings row (specs/048 FR-039). No row means closed.</summary>
public class MapSettings
{
    public const int OnlyId = 1;

    public int Id { get; init; } = OnlyId;
    /// <summary>Whether the public may see the map. Only an operator changes it.</summary>
    public bool IsOpen { get; set; }
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;
}
