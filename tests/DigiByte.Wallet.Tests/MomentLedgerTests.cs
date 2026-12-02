using DigiByte.Web.Services.Seasons;

namespace DigiByte.Wallet.Tests;

/// <summary>Spec 037 US4: one-time seasonal moments (the New Year fireworks, the birthday confetti), FR-023.</summary>
public class MomentLedgerTests
{
    private const string Key = "dgb-season-moments";

    private static MomentLedger Create(SeasonFakeJs js, string now) =>
        new(js, () => DateTime.Parse(now));

    [Fact]
    public async Task TryClaim_TrueOnce_ThenFalse_EvenAfterARestart()
    {
        var js = new SeasonFakeJs();
        var ledger = Create(js, "2027-01-01T00:00:02");
        Assert.True(await ledger.TryClaimAsync("newyear:2027"));
        Assert.False(await ledger.TryClaimAsync("newyear:2027"));

        var restarted = Create(js, "2027-01-01T09:00:00");
        Assert.False(await restarted.TryClaimAsync("newyear:2027"));
        Assert.True(await restarted.TryClaimAsync("birthday:2027"));
    }

    [Fact]
    public async Task MovingTheClockBack_WithinTheYear_DoesNotMakeItClaimableAgain()
    {
        var js = new SeasonFakeJs();
        Assert.True(await Create(js, "2027-01-10T12:00:00").TryClaimAsync("birthday:2027"));
        Assert.False(await Create(js, "2027-01-02T12:00:00").TryClaimAsync("birthday:2027"));
    }

    [Fact]
    public async Task OnLoad_EarlierYearsArePruned()
    {
        var js = new SeasonFakeJs(new()
        {
            [Key] = """{"newyear:2026":"2026-01-01T00:00:01","birthday:2026":"2026-01-10T08:00:00","newyear:2027":"2027-01-01T00:00:03"}""",
        });
        var ledger = Create(js, "2027-01-05T10:00:00");
        Assert.True(await ledger.TryClaimAsync("birthday:2027"));
        Assert.DoesNotContain("2026", js.Store[Key]);
        Assert.Contains("newyear:2027", js.Store[Key]);
        Assert.False(await ledger.TryClaimAsync("newyear:2027"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1,2,3]")]
    [InlineData("")]
    public async Task UnparseableJson_IsTreatedAsEmpty(string stored)
    {
        var js = new SeasonFakeJs(new() { [Key] = stored });
        Assert.True(await Create(js, "2027-01-01T00:00:00").TryClaimAsync("newyear:2027"));
    }

    [Fact]
    public async Task WhenStorageThrows_ClaimsWorkInMemoryForTheSession()
    {
        var js = new SeasonFakeJs { ThrowOnInvoke = true };
        var ledger = Create(js, "2027-01-01T00:00:00");
        Assert.True(await ledger.TryClaimAsync("newyear:2027"));
        Assert.False(await ledger.TryClaimAsync("newyear:2027"));
    }
}
