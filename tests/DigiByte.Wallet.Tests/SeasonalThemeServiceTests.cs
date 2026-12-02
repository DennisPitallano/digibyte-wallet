using DigiByte.Web.Services;
using DigiByte.Web.Services.Seasons;
using Microsoft.Extensions.Time.Testing;

namespace DigiByte.Wallet.Tests;

/// <summary>Spec 037: applying the season, the on/off switch, and the seasonal Baku notes (FR-002 to FR-008, FR-016, FR-017, FR-022).</summary>
public class SeasonalThemeServiceTests
{
    private static (SeasonalThemeService svc, SeasonFakeJs js, BakuService baku, FakeTimeProvider time) Create(
        string now, Dictionary<string, string>? seed = null)
    {
        var js = new SeasonFakeJs(seed);
        var baku = new BakuService(js);
        var time = SeasonClock.At(now);
        return (new SeasonalThemeService(js, baku, time), js, baku, time);
    }

    // ── Preference (FR-005, FR-006) ──

    [Theory]
    [InlineData(null)]
    [InlineData("garbage")]
    [InlineData("on")]
    public async Task Enabled_ByDefault_UnlessOff(string? saved)
    {
        var seed = saved is null ? null : new Dictionary<string, string> { ["dgb-seasonal"] = saved };
        var (svc, js, _, _) = Create("2026-12-15T10:00", seed);
        await svc.InitializeAsync();
        Assert.True(svc.Enabled);
        Assert.Equal("winter", svc.Active?.Id);
        Assert.Equal(["winter"], js.Applied);
    }

    [Fact]
    public async Task Off_AppliesNothing()
    {
        var (svc, js, _, _) = Create("2026-12-15T10:00", new() { ["dgb-seasonal"] = "off" });
        await svc.InitializeAsync();
        Assert.False(svc.Enabled);
        Assert.Null(svc.Active);
        Assert.Equal([""], js.Applied);
    }

    [Fact]
    public async Task StorageFailure_KeepsDefaults_AndNeverThrows()
    {
        var (svc, js, _, _) = Create("2026-12-15T10:00");
        js.ThrowOnInvoke = true;
        await svc.InitializeAsync();
        await svc.SetEnabledAsync(false);
        await svc.RefreshAsync();
        Assert.False(svc.Enabled);
    }

    [Fact]
    public async Task SetEnabled_SavesAppliesAndRaisesOnce()
    {
        var (svc, js, _, _) = Create("2026-12-15T10:00");
        await svc.InitializeAsync();
        var raised = 0;
        svc.OnChanged += () => raised++;

        await svc.SetEnabledAsync(false);
        Assert.Equal("off", js.Store["dgb-seasonal"]);
        Assert.Equal("", js.Applied[^1]);
        Assert.Equal(1, raised);

        await svc.SetEnabledAsync(true);
        Assert.Equal("on", js.Store["dgb-seasonal"]);
        Assert.Equal("winter", js.Applied[^1]);
        Assert.Equal(2, raised);
    }

    [Fact]
    public async Task Toggling_NeverTouchesTheAppearanceChoice()
    {
        var (svc, js, _, _) = Create("2026-12-15T10:00", new() { ["dgb-theme"] = "light" });
        await svc.InitializeAsync();
        await svc.SetEnabledAsync(false);
        await svc.SetEnabledAsync(true);
        Assert.Equal("light", js.Store["dgb-theme"]);
    }

    // ── Re-resolving (FR-002) ──

    [Fact]
    public async Task Refresh_AfterMidnight_MovesToTheNextSeason()
    {
        var (svc, js, _, time) = Create("2026-12-30T23:59");
        await svc.InitializeAsync();
        var raised = 0;
        svc.OnChanged += () => raised++;

        await svc.RefreshAsync();
        Assert.Equal(0, raised); // nothing changed

        time.Advance(TimeSpan.FromMinutes(2));
        await svc.RefreshAsync();
        Assert.Equal("newyear", svc.Active?.Id);
        Assert.Equal("newyear", js.Applied[^1]);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task NoSeason_ReportsTheNextOne()
    {
        var (svc, _, _, _) = Create("2026-11-30T10:00");
        await svc.InitializeAsync();
        Assert.Null(svc.Active);
        Assert.Equal("winter", svc.Next?.Season.Id);
    }

    [Fact]
    public async Task ActiveRun_GivesTheEndDate()
    {
        var (svc, _, _, _) = Create("2026-12-15T10:00");
        await svc.InitializeAsync();
        Assert.Equal(new DateOnly(2026, 12, 30), svc.ActiveRun?.End);
    }

    [Theory]
    [InlineData("2026-12-23T12:00", false)]
    [InlineData("2026-12-24T00:00", true)]
    [InlineData("2026-12-25T23:59", true)]
    [InlineData("2026-12-26T00:00", false)]
    public async Task IsGiftDay_On24And25December(string now, bool expected)
    {
        var (svc, _, _, _) = Create(now);
        await svc.InitializeAsync();
        Assert.Equal(expected, svc.IsGiftDay);
    }

    [Fact]
    public async Task IsGiftDay_FalseWhenThemesOff()
    {
        var (svc, _, _, _) = Create("2026-12-24T12:00", new() { ["dgb-seasonal"] = "off" });
        await svc.InitializeAsync();
        Assert.False(svc.IsGiftDay);
    }

    [Theory]
    [InlineData("2026-12-24T12:00", ToastStyle.Gift)]
    [InlineData("2026-12-15T12:00", ToastStyle.Default)]
    [InlineData("2027-02-13T12:00", ToastStyle.Hearts)]
    [InlineData("2027-02-21T12:00", ToastStyle.Default)]
    [InlineData("2026-10-31T12:00", ToastStyle.Treat)]
    [InlineData("2026-10-14T12:00", ToastStyle.Default)]
    [InlineData("2027-01-01T00:05", ToastStyle.Glitter)]
    [InlineData("2027-01-10T12:00", ToastStyle.Default)]
    [InlineData("2027-02-07T12:00", ToastStyle.Envelope)]
    [InlineData("2026-11-08T19:00", ToastStyle.Glitter)]   // Diwali
    [InlineData("2027-03-27T12:00", ToastStyle.Default)]   // Easter
    [InlineData("2026-11-26T12:00", ToastStyle.Default)]   // Thanksgiving
    public async Task PaymentToastStyle_FollowsTheSeason(string now, ToastStyle expected)
    {
        var (svc, _, _, _) = Create(now);
        await svc.InitializeAsync();
        Assert.Equal(expected, svc.PaymentToastStyle);
    }

    [Fact]
    public async Task PaymentToastStyle_IsPlainWhenThemesOff()
    {
        var (svc, _, _, _) = Create("2027-02-14T12:00", new() { ["dgb-seasonal"] = "off" });
        await svc.InitializeAsync();
        Assert.Equal(ToastStyle.Default, svc.PaymentToastStyle);
    }

    // ── The unlock page's note ──

    [Fact]
    public async Task UnlockNote_IsTheSeasonsGreeting_WithTheUnlockLine()
    {
        var (svc, _, baku, _) = Create("2026-10-31T20:00");
        await baku.InitializeAsync();
        await svc.InitializeAsync();
        var id = Assert.IsType<string>(svc.UnlockNoteId);
        var note = Assert.IsType<BakuMessage>(baku.Find(id));
        Assert.Equal("season.halloween.greeting.title", note.Title);
        Assert.Equal("season.unlock.body", note.Body);
        Assert.Equal("greeting", note.PoseId);
    }

    [Fact]
    public async Task UnlockNote_IsNull_OnAnOrdinaryDay_OrWithThemesOff()
    {
        var (plain, _, _, _) = Create("2026-11-15T12:00");
        await plain.InitializeAsync();
        Assert.Null(plain.UnlockNoteId);

        var (off, _, _, _) = Create("2026-12-15T12:00", new() { ["dgb-seasonal"] = "off" });
        await off.InitializeAsync();
        Assert.Null(off.UnlockNoteId);
    }

    [Theory]
    [InlineData(ToastStyle.Gift, "gift")]
    [InlineData(ToastStyle.Glitter, "glitter")]
    [InlineData(ToastStyle.Envelope, "envelope")]
    [InlineData(ToastStyle.Hearts, "hearts")]
    [InlineData(ToastStyle.Treat, "treat")]
    [InlineData(ToastStyle.Default, null)]
    public void ReceiveFlourish_FollowsTheNotice(ToastStyle style, string? expected) =>
        Assert.Equal(expected, SoundService.FlourishFor(style));

    // ── Seasonal greeting (US1, FR-016, FR-017) ──

    [Fact]
    public async Task HomeNote_IsTheGreeting_BeforeTheCountdown()
    {
        var (svc, _, baku, _) = Create("2026-12-05T10:00");
        await baku.InitializeAsync();
        await svc.InitializeAsync();
        Assert.Equal("season.greeting.winter.2026", svc.HomeNoteId);

        var note = baku.Find(svc.HomeNoteId!)!;
        Assert.Equal(BakuSeverity.Tip, note.Severity);
        Assert.Equal("greeting", note.PoseId);
        Assert.Equal("season.winter.greeting.title", note.Title);
    }

    [Fact]
    public async Task HomeNote_Hidden_WhenGreetingDismissed()
    {
        var (svc, _, baku, _) = Create("2026-12-05T10:00");
        await baku.InitializeAsync();
        await svc.InitializeAsync();
        await baku.DismissAsync("season.greeting.winter.2026");
        Assert.Null(svc.HomeNoteId);
    }

    [Theory]
    [InlineData(BakuMode.GuardianOnly)]
    [InlineData(BakuMode.Off)]
    public async Task HomeNote_OnlyWhenBakuIsFull(BakuMode mode)
    {
        var (svc, _, baku, _) = Create("2026-12-05T10:00");
        await svc.InitializeAsync();
        await baku.SetModeAsync(mode);
        Assert.Null(svc.HomeNoteId);
    }

    [Fact]
    public async Task HomeNote_NullWhenOffOrOutOfSeason()
    {
        var (off, _, _, _) = Create("2026-12-05T10:00", new() { ["dgb-seasonal"] = "off" });
        await off.InitializeAsync();
        Assert.Null(off.HomeNoteId);

        var (none, _, _, _) = Create("2026-11-05T10:00");
        await none.InitializeAsync();
        Assert.Null(none.HomeNoteId);
    }

    [Fact]
    public async Task Notes_AreRegisteredAgain_WhenTheLanguageChanges()
    {
        var js = new SeasonFakeJs();
        var baku = new BakuService(js);
        var language = "en";
        var svc = new SeasonalThemeService(js, baku, SeasonClock.At("2026-12-05T10:00"), (key, _) => $"{language}:{key}");
        await svc.InitializeAsync();
        Assert.Equal("en:season.winter.greeting.title", baku.Find(svc.HomeNoteId!)!.Title);

        language = "es";
        svc.RefreshText();
        Assert.Equal("es:season.winter.greeting.title", baku.Find(svc.HomeNoteId!)!.Title);
    }

    // ── Holiday Security Countdown (US5, FR-022) ──

    [Theory]
    [InlineData("2026-12-13T08:00", "season.countdown.2026-12-13", 1, 12)]
    [InlineData("2026-12-20T08:00", "season.countdown.2026-12-20", 8, 5)]
    [InlineData("2026-12-24T08:00", "season.countdown.2026-12-24", 12, 1)]
    public async Task HomeNote_IsTheDaysCountdownTip(string now, string id, int tip, int daysToGo)
    {
        var (svc, _, baku, _) = Create(now);
        await svc.InitializeAsync();
        Assert.Equal(id, svc.HomeNoteId);
        var note = baku.Find(id)!;
        Assert.Equal("idea", note.PoseId);
        Assert.Equal(BakuSeverity.Tip, note.Severity);
        Assert.Equal($"season.countdown.tip{tip}", note.Body);
        Assert.Equal(daysToGo == 1 ? "season.countdown.last" : $"season.countdown.title:{daysToGo}", note.Title);
    }

    [Fact]
    public async Task HomeNote_DismissedTip_DoesNotFallBackToTheGreeting()
    {
        var (svc, _, baku, _) = Create("2026-12-20T08:00");
        await svc.InitializeAsync();
        await baku.DismissAsync("season.countdown.2026-12-20");
        Assert.Null(svc.HomeNoteId);
    }

    [Fact]
    public async Task HomeNote_AfterTheCountdown_FallsBackToTheGreeting()
    {
        var (svc, _, _, _) = Create("2026-12-25T08:00");
        await svc.InitializeAsync();
        Assert.Equal("season.greeting.winter.2026", svc.HomeNoteId);
    }

    // ── Dev-only date override (research R7) ──

#if DEBUG
    [Fact]
    public async Task DateOverride_ChangesTheSeason_AndClears()
    {
        var (svc, js, _, _) = Create("2026-11-15T10:00");
        await svc.InitializeAsync();
        await svc.SetDateOverrideAsync("2027-01-10T09:00");
        Assert.Equal("birthday", svc.Active?.Id);
        Assert.Equal("2027-01-10T09:00", js.Store["dgb-season-date-override"]);

        await svc.SetDateOverrideAsync("clear");
        Assert.Null(svc.Active);
    }
#endif

    // ── Moments (FR-023) ──

    [Fact]
    public async Task TryClaimMoment_OncePerKey()
    {
        var (svc, _, _, _) = Create("2027-01-01T00:00");
        await svc.InitializeAsync();
        Assert.True(await svc.TryClaimMomentAsync("newyear:2027"));
        Assert.False(await svc.TryClaimMomentAsync("newyear:2027"));
    }
}
