using System.Text;

namespace DigiByte.Wallet.Services;

/// <summary>
/// Which common tag a link fits on (specs/047, research R8). Advice only: a tag's real room is known when writing.
/// </summary>
public static class NfcTagSize
{
    private static readonly (string Name, int Bytes)[] Tags = [("NTAG213", 144), ("NTAG215", 504), ("NTAG216", 888)];

    /// <summary>The bytes a tag needs for one record holding <paramref name="link"/>.</summary>
    public static int BytesFor(string link)
    {
        // The record stores "https://" as one byte; the rest is the text.
        var payload = 1 + Encoding.UTF8.GetByteCount(link.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? link[8..] : link);
        // Flags, type length, payload length (1 or 4 bytes) and the type "U".
        var record = payload + (payload <= 255 ? 4 : 7);
        // Around it: a marker, its length (1 or 3 bytes) and an end marker.
        return record + (record <= 254 ? 3 : 5);
    }

    /// <summary>The smallest of the common tags the link fits on, or null when it fits on none of them.</summary>
    public static string? SmallestFor(string link)
    {
        var needed = BytesFor(link);
        return Tags.FirstOrDefault(t => needed <= t.Bytes).Name;
    }
}
