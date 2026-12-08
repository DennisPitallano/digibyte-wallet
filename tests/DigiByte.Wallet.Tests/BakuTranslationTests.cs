using System.Net;
using System.Text.Json;
using DigiByte.Web.Services;
using Microsoft.JSInterop;

namespace DigiByte.Wallet.Tests;

/// <summary>
/// Baku speaks the wallet language: every catalog message has its words in each locale file, English matches the
/// catalog's source text, and the screens look a catalog message up in the current language while a runtime
/// (seasonal) message keeps the text it was registered with.
/// </summary>
public class BakuTranslationTests
{
    private static readonly string LocalesDir = Path.Combine(FindRepoRoot(), "src", "DigiByte.Web", "wwwroot", "locales");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "src.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Could not find the repository root (src/src.sln).");
    }

    private static Dictionary<string, string> Load(string code) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(LocalesDir, code + ".json")))!;

    public static TheoryData<string> CatalogIds => new(BakuCatalog.All.Select(m => m.Id));

    [Theory]
    [MemberData(nameof(CatalogIds))]
    public void English_MatchesTheCatalog(string id)
    {
        var en = Load("en");
        var m = BakuCatalog.Find(id)!;
        Assert.Equal(m.Title, en[BakuCatalog.TitleKey(id)]);
        Assert.Equal(m.Body, en[BakuCatalog.BodyKey(id)]);
    }

    [Theory]
    [MemberData(nameof(CatalogIds))]
    public void Spanish_HasItsOwnWords(string id)
    {
        var es = Load("es");
        var m = BakuCatalog.Find(id)!;
        Assert.False(string.IsNullOrWhiteSpace(es.GetValueOrDefault(BakuCatalog.TitleKey(id))));
        Assert.False(string.IsNullOrWhiteSpace(es.GetValueOrDefault(BakuCatalog.BodyKey(id))));
        Assert.NotEqual(m.Body, es[BakuCatalog.BodyKey(id)]);
    }

    [Fact]
    public void LocaleFiles_HaveNoBakuMessageTheCatalogLacks()
    {
        var known = BakuCatalog.All.SelectMany(m => new[] { BakuCatalog.TitleKey(m.Id), BakuCatalog.BodyKey(m.Id) })
            .Concat(["baku.dismiss_tip", "baku.dialog.go_back", "baku.dialog.continue"])
            .ToHashSet();
        var stray = Load("en").Keys.Where(k => k.StartsWith("baku.", StringComparison.Ordinal) && !known.Contains(k)).ToList();
        Assert.True(stray.Count == 0, $"Baku keys with no catalog message: {string.Join(", ", stray)}");
    }

    // ─── What the screens show ───

    private sealed class RealLocaleFiles : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var file = Path.Combine(LocalesDir, Path.GetFileName(request.RequestUri!.AbsolutePath));
            return Task.FromResult(File.Exists(file)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(File.ReadAllText(file)) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    /// <summary>A browser whose saved wallet language is <paramref name="saved"/>.</summary>
    private sealed class SavedLanguage(string saved) : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) =>
            InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            ValueTask.FromResult(identifier == "localStorage.getItem" && typeof(TValue) == typeof(string) ? (TValue)(object)saved : default!);
    }

    private static async Task<LocalizationService> InAsync(string locale)
    {
        var l = new LocalizationService(new HttpClient(new RealLocaleFiles()) { BaseAddress = new Uri("http://localhost/") },
            new SavedLanguage(locale), _ => { });
        await l.InitializeAsync();
        Assert.Equal(locale, l.CurrentLocale);
        return l;
    }

    [Fact]
    public async Task CatalogMessage_IsShownInTheWalletLanguage()
    {
        var es = await InAsync("es");
        var greeting = BakuCatalog.Find("unlock.greeting")!;

        Assert.Equal("Qué gusto verte", es.TitleOf(greeting));
        Assert.Equal("Desbloquea tu billetera para continuar.", es.BodyOf(greeting));

        var en = await InAsync("en");
        Assert.Equal(greeting.Title, en.TitleOf(greeting));
        Assert.Equal(greeting.Body, en.BodyOf(greeting));
    }

    [Fact]
    public async Task GuardianWarnings_AreShownInSpanish()
    {
        var es = await InAsync("es");
        foreach (var m in BakuCatalog.All.Where(m => m.Severity >= BakuSeverity.Warning))
        {
            Assert.NotEqual(m.Title, es.TitleOf(m));
            Assert.NotEqual(m.Body, es.BodyOf(m));
        }
    }

    [Fact]
    public async Task RuntimeMessage_KeepsTheTextItWasRegisteredWith()
    {
        var es = await InAsync("es");
        var seasonal = new BakuMessage("season.test.greeting", BakuSeverity.Tip, "greeting", "¡Felices fiestas!", "Desbloquea tu billetera para continuar.");

        Assert.Equal("¡Felices fiestas!", es.TitleOf(seasonal));
        Assert.Equal(seasonal.Body, es.BodyOf(seasonal));
    }
}
