using System.Net;
using DigiByte.NodeApi.Middleware;

namespace DigiByte.NodeApi.Tests;

/// <summary>
/// specs/038 T004, T032: the status page and console are served by NodeApi in Production with a strict CSP, use no
/// third-party resources, are English only, and the console script never stores anything in the browser.
/// </summary>
public class PagesTests
{
    private static string WwwRoot => Path.Combine(NodeApiTestHost.NodeApiProjectDir, "wwwroot");

    [Theory]
    [InlineData("/", "text/html")]
    [InlineData("/console", "text/html")]
    [InlineData("/console.html", "text/html")]
    [InlineData("/vaults", "text/html")]
    [InlineData("/vaults/", "text/html")]
    [InlineData("/vaults.html", "text/html")]
    [InlineData("/vaults/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/0", "text/html")]
    [InlineData("/assets/og-vaults.png", "image/png")]
    [InlineData("/assets/vaults.css", "text/css")]
    [InlineData("/assets/vaults.js", "javascript")]
    [InlineData("/assets/digidollar-logo-64.png", "image/png")]
    [InlineData("/assets/app.css", "text/css")]
    [InlineData("/assets/status.js", "javascript")]
    [InlineData("/assets/console.js", "javascript")]
    [InlineData("/assets/theme.js", "javascript")]
    public async Task Page_IsServed_InProduction_WithSecurityHeaders(string path, string contentType)
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await h.Http.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains(contentType, res.Content.Headers.ContentType?.MediaType ?? "");
        Assert.Equal(PageSecurityHeaders.ContentSecurityPolicy, res.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", res.Headers.GetValues("Referrer-Policy").Single());
        Assert.True(res.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task Root_ServesTheStatusPage_AndConsole_ServesTheConsole()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        Assert.Contains("/assets/status.js", await h.Http.GetStringAsync("/"));
        Assert.Contains("/assets/console.js", await h.Http.GetStringAsync("/console"));
        Assert.Contains("/assets/vaults.js", await h.Http.GetStringAsync("/vaults"));
        Assert.Contains("/assets/vaults.js", await h.Http.GetStringAsync("/vaults/" + new string('b', 64) + "/1"));
    }

    [Fact]
    public async Task VaultPage_OnlyForAWholeOutpoint()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await h.Http.GetAsync("/vaults/abc/0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Http.GetAsync("/vaults/" + new string('b', 64))).StatusCode);
    }

    [Fact]
    public void VaultsPage_HasALinkPreviewCard_WithAnAbsoluteImage()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, "vaults.html"));
        foreach (var tag in new[] { "og:title", "og:description", "og:image", "og:url", "twitter:card", "twitter:image" })
            Assert.Contains(tag, html);
        Assert.Contains("content=\"summary_large_image\"", html);
        Assert.Contains("content=\"https://nodeapi.dgbwallet.app/assets/og-vaults.png\"", html);
        Assert.True(File.Exists(Path.Combine(WwwRoot, "assets", "og-vaults.png")));
    }

    [Fact]
    public async Task ApiResponses_DoNotGetThePageHeaders()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await h.Http.GetAsync("/api/health");

        Assert.False(res.Headers.Contains("Content-Security-Policy"));
    }

    [Fact]
    public void PageFiles_LoadNothingFromOtherSites()
    {
        // Only two absolute addresses, neither of them loaded by the page: this site's own address in the link-preview card
        // (crawlers need absolute URLs) and the block explorer the vault page links to.
        string[] allowed = ["https://nodeapi.dgbwallet.app/", "https://digiexplorer.info/tx/"];
        foreach (var file in Directory.EnumerateFiles(WwwRoot, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".png")))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("http://", text);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "https://[^\\s\"'<>)`]+"))
                Assert.True(allowed.Any(a => m.Value.StartsWith(a, StringComparison.Ordinal)), $"{Path.GetFileName(file)}: {m.Value}");
        }
        // And the preview card's address is only ever in a meta tag, never in a src or href the page loads.
        var vaults = File.ReadAllText(Path.Combine(WwwRoot, "vaults.html"));
        Assert.DoesNotMatch("(src|href)=\"https://", vaults);
    }

    [Fact]
    public void PageFiles_HaveNoInlineScriptsOrStyles()
    {
        foreach (var file in Directory.EnumerateFiles(WwwRoot, "*.html", SearchOption.AllDirectories))
        {
            var html = File.ReadAllText(file);
            Assert.DoesNotContain("style=\"", html);
            Assert.DoesNotContain("<style", html);
            Assert.Matches("<script[^>]*src=", html);
            Assert.DoesNotMatch("<script(?![^>]*src=)[^>]*>", html);
            Assert.DoesNotContain(" onclick=", html);
        }
    }

    [Fact]
    public void Pages_AreEnglishOnly()
    {
        foreach (var file in Directory.EnumerateFiles(WwwRoot, "*.html", SearchOption.AllDirectories))
            Assert.Contains("<html lang=\"en\">", File.ReadAllText(file));
    }

    [Fact]
    public void ConsoleScript_NeverStoresAnythingInTheBrowser()
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot, "assets", "console.js"));

        Assert.DoesNotContain("localStorage", js);
        Assert.DoesNotContain("sessionStorage", js);
        Assert.DoesNotContain("document.cookie", js);
        Assert.DoesNotContain("indexedDB", js);
        Assert.DoesNotContain("innerHTML", js);
    }

    [Fact]
    public void ThemeSwitch_LastsForTheTabOnly_AndStoresNothing()
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot, "assets", "theme.js"));

        Assert.DoesNotContain("localStorage", js);
        Assert.DoesNotContain("sessionStorage", js);
        Assert.DoesNotContain("document.cookie", js);
        Assert.DoesNotContain("indexedDB", js);
        foreach (var page in new[] { "index.html", "console.html", "vaults.html" })
            Assert.Contains("/assets/theme.js", File.ReadAllText(Path.Combine(WwwRoot, page)));
    }

    [Theory]
    [InlineData("status.js")]
    [InlineData("vaults.js")]
    public void PageScripts_WriteTextOnly_AndStoreNothing(string script)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot, "assets", script));

        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotContain("insertAdjacentHTML", js);
        Assert.DoesNotContain("localStorage", js);
        Assert.DoesNotContain("sessionStorage", js);
        Assert.DoesNotContain("document.cookie", js);
    }

    [Fact]
    public void EveryPage_LinksToEveryTab()
    {
        foreach (var page in new[] { "index.html", "console.html", "vaults.html" })
        {
            var html = File.ReadAllText(Path.Combine(WwwRoot, page));
            foreach (var tab in new[] { "href=\"/\"", "href=\"/vaults\"", "href=\"/console\"" })
                Assert.Contains(tab, html);
        }
    }
}
