namespace DigiByte.Web.Services.Seasons;

/// <summary>The Baku image to draw: the everyday pose, or the season's costumed render of it.</summary>
/// <param name="Src">The image to show.</param>
/// <param name="EverydaySrc">The everyday pose, used for the box size and as the fallback if a costume fails.</param>
/// <param name="IsFull">True when <paramref name="Src"/> is a costumed render (everyday canvas plus 20 % room on top).</param>
public readonly record struct BakuLook(string Src, string EverydaySrc, bool IsFull)
{
    public static BakuLook Everyday(string pose) => new(BakuCatalog.PosePath(pose), BakuCatalog.PosePath(pose), false);
}

/// <summary>
/// Picks Baku's look for a pose (spec 037 FR-015a to FR-015c, contracts/baku-image.md). Rules, in order: themes off, no
/// season, a forced everyday look (warnings) or a guard pose give the everyday pose; a pose the season's outfit covers
/// gives the costumed render; anything else is everyday. Baku being Off is the caller's check (nothing is drawn).
/// </summary>
public static class BakuOutfitResolver
{
    public static BakuLook Resolve(string pose, Season? active, bool themesOn, bool forceEveryday)
    {
        if (!themesOn || active is null || forceEveryday || BakuCatalog.GuardPoses.Contains(pose))
            return BakuLook.Everyday(pose);
        return active.Outfit.FullPoses.Contains(pose)
            ? new BakuLook(active.FullImage(pose), BakuCatalog.PosePath(pose), true)
            : BakuLook.Everyday(pose);
    }
}
