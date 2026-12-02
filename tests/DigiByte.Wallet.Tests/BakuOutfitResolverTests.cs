using DigiByte.Web.Services;
using DigiByte.Web.Services.Seasons;

namespace DigiByte.Wallet.Tests;

/// <summary>Spec 037 US3: which Baku image is drawn (contracts/baku-image.md, FR-015a to FR-015c).</summary>
public class BakuOutfitResolverTests
{
    private static Season Winter => SeasonCalendar.Find("winter")!;

    private static BakuLook Resolve(string pose, Season? season = null, bool themesOn = true, bool forceEveryday = false) =>
        BakuOutfitResolver.Resolve(pose, season, themesOn, forceEveryday);

    public static TheoryData<string, string> GuardPosesInEverySeason()
    {
        var data = new TheoryData<string, string>();
        foreach (var season in SeasonCalendar.All)
        foreach (var pose in BakuCatalog.GuardPoses)
            data.Add(season.Id, pose);
        return data;
    }

    [Theory]
    [MemberData(nameof(GuardPosesInEverySeason))]
    public void GuardPoses_AreNeverCostumed(string season, string pose)
    {
        var look = Resolve(pose, SeasonCalendar.Find(season));
        Assert.False(look.IsFull);
        Assert.Equal(BakuCatalog.PosePath(pose), look.Src);
    }

    [Theory]
    [InlineData("greeting")]
    [InlineData("idea")]
    [InlineData("celebrating")]
    public void FullPoses_AreCostumed_InWinter(string pose)
    {
        var look = Resolve(pose, Winter);
        Assert.True(look.IsFull);
        Assert.Equal($"images/seasons/winter/baku-{pose}.webp", look.Src);
        Assert.Equal(BakuCatalog.PosePath(pose), look.EverydaySrc);
    }

    [Theory]
    [InlineData("welcome")]
    [InlineData("thinking")]
    [InlineData("approve")]
    [InlineData("open-arms")]
    [InlineData("no-funds")]
    [InlineData("support")]
    public void OtherPoses_StayEveryday_InWinter(string pose) => Assert.False(Resolve(pose, Winter).IsFull);

    [Fact]
    public void ThemesOff_NoSeason_OrForcedEveryday_GiveEveryday()
    {
        Assert.False(Resolve("greeting", Winter, themesOn: false).IsFull);
        Assert.False(Resolve("greeting", null).IsFull);
        Assert.False(Resolve("greeting", Winter, forceEveryday: true).IsFull);
    }

    [Fact]
    public void AnUnknownPose_IsEveryday() => Assert.False(Resolve("moonwalk", Winter).IsFull);

    [Fact]
    public void EverySeason_CostumesTheThreeFullPosesOrNone_AndTheirImagesExist()
    {
        // Easter, Diwali and Thanksgiving have no costume renders yet: Baku keeps his everyday look until they do.
        var web = Path.Combine(RepoRoot(), "src", "DigiByte.Web", "wwwroot");
        foreach (var season in SeasonCalendar.All)
        {
            Assert.True(season.Outfit.FullPoses.Count == 0 || season.Outfit.FullPoses.SetEquals(["greeting", "idea", "celebrating"]), season.Id);
            foreach (var pose in season.Outfit.FullPoses)
                Assert.True(File.Exists(Path.Combine(web, season.FullImage(pose))), $"{season.Id}: {pose}");
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DigiByte.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }
}
