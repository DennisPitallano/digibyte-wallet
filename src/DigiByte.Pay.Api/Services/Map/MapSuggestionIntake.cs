using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services.Map;

/// <summary>What a visitor sends to suggest a business (specs/048 contracts/api.md).</summary>
public sealed record MapSuggestionInput(string? Name, string? Category, string? Address, MapSuggestionTown? Town, bool Dgb, bool Dd, string? ProofUrl, string? Website, bool SameAsChecked, MapSuggestionPin? Pin = null, byte[]? Logo = null, byte[]? Photo = null);
/// <summary>Where the visitor says it is. Only a help for the operator, who confirms or moves it.</summary>
public sealed record MapSuggestionPin(double? Lat, double? Lon);
public sealed record MapSuggestionTown(string? Name, string? Cc, double? Lat, double? Lon);

public enum MapSuggestionResult { Stored, TooMany, QueueFull }

/// <summary>
/// Takes visitors' suggestions of businesses that take DGB (specs/048 FR-030, research R11). Anonymous like reports: a few an hour per
/// visitor and a cap on waiting ones. None is public until an operator has set its pin and approved it.
/// </summary>
public sealed class MapSuggestionIntake(IServiceScopeFactory scopes, TimeProvider? clock = null)
{
    public const int PerVisitor = 5;
    public const int MaxWaiting = 200;
    public const int MaxProof = 500;
    /// <summary>The fields with a logo and a photo in them, which take a third more as text. Pay.Web has the same limit.</summary>
    public const int MaxRequest = 230_000;
    /// <summary>A pin further than this from the chosen town is a mistake.</summary>
    public const double MaxPinKm = 50;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _storing = new(1, 1);
    private readonly VisitorLimit _limit = new(PerVisitor);

    /// <summary>The place to store, or the name of the first field that can't be accepted.</summary>
    public static (MapPlace? Place, string? Field) Check(MapSuggestionInput input, PlaceIndex places)
    {
        var (fields, field) = MapPlaceRules.Check(new(input.Name, input.Category, input.Website, null, input.Address, input.Dgb, input.Dd));
        if (field is not null and not "country") return (null, field);
        if (input.Town is not { Name: { } name, Cc: { } cc, Lat: { } lat, Lon: { } lon } || places.FindTown(name, cc, lat, lon) is not { } town) return (null, "town");
        if (input.Pin is { } pin && !(pin is { Lat: >= -90 and <= 90, Lon: >= -180 and <= 180 } && PlaceMatcher.Km(town.Lat, town.Lon, pin.Lat.Value, pin.Lon.Value) <= MaxPinKm)) return (null, "pin");
        if (!MapListingRules.TryWebsite(input.ProofUrl, MaxProof, out var proof) || proof is null) return (null, "proofUrl");

        // Visitors tend to give only the street, as the town has its own field. The card shows one line.
        var address = fields!.Address!;
        if (!TextFold.Fold(address).Contains(TextFold.Fold(town.Name), StringComparison.Ordinal) && address.Length + town.Name.Length + 2 <= MapListingRules.MaxAddress)
            address = $"{address}, {town.Name}";
        return (new MapPlace
        {
            Id = $"plc_{RandomId.New(16)}", Name = fields.Name!, Category = fields.Category!, Website = fields.Website, Country = town.Country, Address = address,
            Town = town.Region.Length == 0 || town.Region == town.Name ? town.Name : $"{town.Name}, {town.Region}", TownLat = town.Lat, TownLon = town.Lon,
            Lat = input.Pin?.Lat, Lon = input.Pin?.Lon,
            AcceptsDgb = input.Dgb, AcceptsDd = input.Dd, ProofUrl = proof,
        }, null);
    }

    /// <summary>The cleaned pictures sent along, or which of them can't be accepted.</summary>
    public static (List<MapPlacePicture> Pictures, string? Field) CheckPictures(MapSuggestionInput input, string placeId)
    {
        var pictures = new List<MapPlacePicture>();
        foreach (var (kind, file) in new[] { (MapPicture.Logo, input.Logo), (MapPicture.Photo, input.Photo) })
        {
            if (file is null) continue;
            if (MapPictureRules.Clean(file, kind) is not { } jpeg) return ([], kind);
            pictures.Add(new() { Id = $"pic_{RandomId.New(16)}", PlaceId = placeId, Kind = kind, Jpeg = jpeg });
        }
        return (pictures, null);
    }

    /// <summary>Stores a suggestion that was already checked. A refused one doesn't count towards the visitor's limit.</summary>
    public async Task<(MapSuggestionResult Result, TimeSpan RetryAfter)> AddAsync(string visitor, MapPlace place, IReadOnlyList<MapPlacePicture> pictures, CancellationToken ct)
    {
        await _storing.WaitAsync(ct);
        try
        {
            var now = _clock.GetUtcNow();
            if (_limit.WaitFor(visitor, now) is { } wait) return (MapSuggestionResult.TooMany, wait);
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DigiPayDbContext>();
            if (await db.MapPlaces.CountAsync(p => p.Status == MapPlaceStatus.Waiting, ct) >= MaxWaiting) return (MapSuggestionResult.QueueFull, TimeSpan.Zero);
            db.MapPlaces.Add(place);
            db.MapPlacePictures.AddRange(pictures);
            await db.SaveChangesAsync(ct);
            _limit.Count(visitor, now);
            return (MapSuggestionResult.Stored, TimeSpan.Zero);
        }
        finally { _storing.Release(); }
    }
}

/// <summary>The fields of a community place that a visitor gives and an operator may correct.</summary>
public sealed record MapPlaceFields(string? Name, string? Category, string? Website, string? Country, string? Address, bool Dgb, bool Dd);

/// <summary>The same rules as for a merchant's listing (specs/048 data-model).</summary>
public static class MapPlaceRules
{
    private static readonly HashSet<string> NoZones = [];

    /// <summary>The tidied fields and the first one that can't be accepted. Only <c>country</c> still gives the others.</summary>
    public static (MapPlaceFields? Clean, string? Field) Check(MapPlaceFields input)
    {
        var (clean, field) = MapListingRules.Check(new(input.Name, input.Category, null, input.Website, null, null, null, input.Country ?? "", input.Address, null, null, false, false, false), NoZones, complete: false);
        if (clean is null) return (null, field);
        if (clean.Address is null) return (null, "address");
        if (!input.Dgb && !input.Dd) return (null, "currency");
        return (new(clean.Name, clean.Category, clean.Website, clean.Country, clean.Address, input.Dgb, input.Dd), clean.Country!.Length == 0 ? "country" : null);
    }
}
