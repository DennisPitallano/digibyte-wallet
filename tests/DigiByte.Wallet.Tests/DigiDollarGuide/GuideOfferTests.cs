using DigiByte.Web.Services;
using Microsoft.JSInterop;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarGuide;

/// <summary>Spec 040 T041: the one-time "New to DigiDollar? Watch a 1-minute demo" offer (FR-019).</summary>
public class GuideOfferTests
{
    [Fact]
    public async Task NoAnswerYet_ShowsTheOffer()
    {
        var offer = new DigiDollarGuideOffer(new FakeStorageJs());
        await offer.LoadAsync();
        Assert.True(offer.ShouldShow);
        Assert.True(offer.ShouldShowFor(trial: false));
    }

    [Theory]
    [InlineData(true, "watched")]
    [InlineData(false, "skipped")]
    public async Task AnAnswer_IsKeptAndHidesTheOffer(bool watched, string saved)
    {
        var js = new FakeStorageJs();
        var offer = new DigiDollarGuideOffer(js);
        await offer.LoadAsync();
        if (watched) await offer.MarkWatchedAsync();
        else await offer.MarkSkippedAsync();
        Assert.False(offer.ShouldShow);
        Assert.Equal(saved, js.Store[DigiDollarGuideOffer.StorageKey]);

        var later = new DigiDollarGuideOffer(js);
        await later.LoadAsync();
        Assert.False(later.ShouldShow);
    }

    [Fact]
    public async Task UnreadableStorage_NeverShowsTheOffer()
    {
        var offer = new DigiDollarGuideOffer(new FakeStorageJs { ThrowOnInvoke = true });
        await offer.LoadAsync();
        Assert.False(offer.ShouldShow);
    }

    [Fact]
    public async Task NotLoadedYet_NeverShowsTheOffer()
    {
        var offer = new DigiDollarGuideOffer(new FakeStorageJs());
        Assert.False(offer.ShouldShow);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ATrialMint_NeverShowsTheOffer()
    {
        var offer = new DigiDollarGuideOffer(new FakeStorageJs());
        await offer.LoadAsync();
        Assert.False(offer.ShouldShowFor(trial: true));
    }

    [Fact]
    public async Task AnUnknownSavedValue_CountsAsNoAnswer()
    {
        var js = new FakeStorageJs();
        js.Store[DigiDollarGuideOffer.StorageKey] = "something-else";
        var offer = new DigiDollarGuideOffer(js);
        await offer.LoadAsync();
        Assert.True(offer.ShouldShow);
    }

    private sealed class FakeStorageJs : IJSRuntime
    {
        public Dictionary<string, string> Store { get; } = new();
        public bool ThrowOnInvoke { get; set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (ThrowOnInvoke) throw new JSException("storage unavailable");
            switch (identifier)
            {
                case "localStorage.getItem":
                    object? value = Store.TryGetValue((string)args![0]!, out var v) ? v : null;
                    return new ValueTask<TValue>((TValue)value!);
                case "localStorage.setItem":
                    Store[(string)args![0]!] = (string)args[1]!;
                    break;
            }
            return default;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }
}
