namespace DigiByte.Pay.Api.Data;

/// <summary>
/// A logo or photo a merchant adds to a map listing (specs/048 data-model). Visitors get it only once an operator has looked it
/// over, and only while its listing is public.
/// </summary>
public class MapPicture
{
    /// <summary><c>pic_</c> + random. A new picture has a new one, so a browser's copy is never the wrong picture.</summary>
    public required string Id { get; init; }
    public required string ListingId { get; init; }
    /// <summary><see cref="Logo"/> or <see cref="Photo"/>; at most one of each for a listing.</summary>
    public required string Kind { get; init; }
    /// <summary>As <see cref="Services.Map.MapPictureRules.Clean"/> returned it: nothing but the picture itself.</summary>
    public required byte[] Jpeg { get; init; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    /// <summary>Null = not looked over yet, so not public.</summary>
    public DateTime? ApprovedAt { get; set; }

    public const string Logo = "logo";
    public const string Photo = "photo";
}
