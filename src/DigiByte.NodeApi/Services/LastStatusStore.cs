using System.Text.Json;

namespace DigiByte.NodeApi.Services;

/// <summary>
/// The last reading taken while the node was up (ok or syncing), kept in a small JSON file so the status page can show it
/// while the node starts again, even when NodeApi restarted too. The snapshot holds no secrets (specs/038, FR-005); the
/// recent-block strip is left out. Saved at most once a minute; a missing or unreadable file is no reading.
/// </summary>
public sealed class LastStatusStore(string? path, ILogger<LastStatusStore>? logger = null)
{
    public static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(1);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DateTimeOffset _savedAt = DateTimeOffset.MinValue;

    public NodeStatusSnapshot? Load()
    {
        if (path is null || !File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<NodeStatusSnapshot>(File.ReadAllText(path), Json); }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Could not read the last status reading; starting without one.");
            return null;
        }
    }

    public void Save(NodeStatusSnapshot snapshot, DateTimeOffset now)
    {
        if (path is null || now - _savedAt < SaveEvery) return;
        _savedAt = now;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (dir is not null) Directory.CreateDirectory(dir);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, Json));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Could not save the last status reading.");
        }
    }
}
