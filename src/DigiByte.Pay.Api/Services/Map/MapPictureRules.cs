using System.Buffers.Binary;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services.Map;

/// <summary>The ids of a listing's or a community place's pictures, without the pictures.</summary>
public sealed record PictureIds(string? Logo, string? Photo)
{
    public static readonly PictureIds None = new(null, null);
}

/// <summary>
/// What DigiPay takes as a picture (specs/048 research R23): a JPEG of one fixed size, as the dashboard makes it in the browser. The
/// picture is never decoded here. It is read part by part, and everything that isn't needed to show it is left out, above all where
/// and with what a photo was taken.
/// </summary>
public static class MapPictureRules
{
    /// <summary>The largest file of either kind.</summary>
    public const int MaxBytes = 120_000;

    public static (int Width, int Height, int MaxBytes)? SizeOf(string kind) => kind switch
    {
        MapPicture.Logo => (256, 256, 40_000),
        MapPicture.Photo => (800, 450, MaxBytes),
        _ => null,
    };

    /// <summary>The picture alone, or null when it isn't one DigiPay takes.</summary>
    public static byte[]? Clean(byte[]? file, string kind)
    {
        if (SizeOf(kind) is not { } size || file is not { Length: > 4 } || file.Length > size.MaxBytes || file[0] != 0xFF || file[1] != 0xD8) return null;
        using var clean = new MemoryStream(file.Length);
        clean.Write([0xFF, 0xD8]);
        var (at, hasSize, hasPicture) = (2, false, false);
        while (true)
        {
            if (at + 1 >= file.Length || file[at] != 0xFF) return null;
            var marker = file[at + 1];
            if (marker == 0xFF) { at++; continue; }
            if (marker == 0xD9)
            {
                // Whatever follows the end is dropped.
                clean.Write([0xFF, 0xD9]);
                return hasSize && hasPicture ? clean.ToArray() : null;
            }
            if (at + 4 > file.Length) return null;
            var length = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(at + 2));
            var end = at + 2 + length;
            if (length < 2 || end > file.Length) return null;
            var part = file.AsSpan(at, end - at);
            switch (marker)
            {
                // Notes, and what cameras and programs add: place, time, device, a small copy of the picture, colour profiles.
                case 0xFE or (>= 0xE0 and <= 0xEF):
                    break;
                // The picture's size. Only the two common ways to pack one, in grey or colour.
                case 0xC0 or 0xC1 or 0xC2:
                    if (hasSize || length < 8 || part[4] != 8 || part[9] is not (1 or 3)
                        || BinaryPrimitives.ReadUInt16BigEndian(part[5..]) != size.Height || BinaryPrimitives.ReadUInt16BigEndian(part[7..]) != size.Width) return null;
                    hasSize = true;
                    clean.Write(part);
                    break;
                // Tables the picture is unpacked with.
                case 0xC4 or 0xDB or 0xDD:
                    clean.Write(part);
                    break;
                // The picture itself, up to the next marker.
                case 0xDA:
                    if (!hasSize) return null;
                    var next = end;
                    while (next + 1 < file.Length && (file[next] != 0xFF || file[next + 1] is 0x00 or (>= 0xD0 and <= 0xD7))) next++;
                    if (next + 1 >= file.Length) return null;
                    clean.Write(file.AsSpan(at, next - at));
                    hasPicture = true;
                    end = next;
                    break;
                default:
                    return null;
            }
            at = end;
        }
    }

    /// <summary>
    /// The pictures visitors may see, by listing or community place, or of only one. Whether that itself is public is for
    /// <see cref="MapVisibility"/> to say.
    /// </summary>
    public static async Task<Dictionary<string, PictureIds>> ApprovedAsync(DigiPayDbContext db, string? ownerId, CancellationToken ct) =>
        (await db.MapPictures.AsNoTracking().Where(p => p.ApprovedAt != null && (ownerId == null || p.ListingId == ownerId))
            .Select(p => new { Owner = p.ListingId, p.Kind, p.Id }).ToListAsync(ct))
        .Concat(await db.MapPlacePictures.AsNoTracking().Where(p => ownerId == null || p.PlaceId == ownerId).Select(p => new { Owner = p.PlaceId, p.Kind, p.Id }).ToListAsync(ct))
        .GroupBy(p => p.Owner).ToDictionary(g => g.Key, g => new PictureIds(
            g.FirstOrDefault(p => p.Kind == MapPicture.Logo)?.Id, g.FirstOrDefault(p => p.Kind == MapPicture.Photo)?.Id));
}
