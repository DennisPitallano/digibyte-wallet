namespace DigiByte.Pay.Api.Data;

/// <summary>
/// A logo or photo sent with "Add your business" (specs/048 data-model). It never changes, so the operator who approves its place has
/// seen it: it is public exactly while its place is. Deleted as soon as the place is rejected, removed or replaced.
/// </summary>
public class MapPlacePicture
{
    /// <summary><c>pic_</c> + random, as for <see cref="MapPicture"/>.</summary>
    public required string Id { get; init; }
    public required string PlaceId { get; init; }
    /// <summary><see cref="MapPicture.Logo"/> or <see cref="MapPicture.Photo"/>; at most one of each for a place.</summary>
    public required string Kind { get; init; }
    /// <summary>As <see cref="Services.Map.MapPictureRules.Clean"/> returned it.</summary>
    public required byte[] Jpeg { get; init; }
}
