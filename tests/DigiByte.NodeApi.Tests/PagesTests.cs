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
    [InlineData("/404.html", "text/html")]
    [InlineData("/favicon.ico", "image/x-icon")]
    [InlineData("/assets/favicon.svg", "image/svg+xml")]
    [InlineData("/assets/apple-touch-icon.png", "image/png")]
    [InlineData("/assets/og-status.png", "image/png")]
    [InlineData("/assets/og-console.png", "image/png")]
    [InlineData("/assets/og-vaults.png", "image/png")]
    [InlineData("/assets/vaults.css", "text/css")]
    [InlineData("/assets/vaults.js", "javascript")]
    [InlineData("/assets/digidollar-logo-64.png", "image/png")]
    [InlineData("/assets/app.css", "text/css")]
    [InlineData("/assets/node.css", "text/css")]
    [InlineData("/assets/contrast.css", "text/css")]
    [InlineData("/assets/status.js", "javascript")]
    [InlineData("/assets/sounds.js", "javascript")]
    [InlineData("/assets/lcd.js", "javascript")]
    [InlineData("/assets/block.js", "javascript")]
    [InlineData("/assets/panels.js", "javascript")]
    [InlineData("/assets/console.js", "javascript")]
    [InlineData("/assets/console.css", "text/css")]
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

    [Theory]
    [InlineData("index.html", "og-status.png")]
    [InlineData("vaults.html", "og-vaults.png")]
    [InlineData("console.html", "og-console.png")]
    public void Page_HasALinkPreviewCard_WithAnAbsoluteImage(string page, string image)
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, page));
        foreach (var tag in new[] { "og:title", "og:description", "og:image", "og:url", "twitter:card", "twitter:image" })
            Assert.Contains(tag, html);
        Assert.Contains("content=\"summary_large_image\"", html);
        Assert.Contains($"content=\"https://nodeapi.dgbwallet.app/assets/{image}\"", html);
        Assert.True(File.Exists(Path.Combine(WwwRoot, "assets", image)));
    }

    [Fact]
    public void EveryPage_HasATabIcon()
    {
        foreach (var file in Directory.EnumerateFiles(WwwRoot, "*.html"))
            Assert.Contains("rel=\"icon\" href=\"/assets/favicon.svg\"", File.ReadAllText(file));
    }

    private static async Task<HttpResponseMessage> Send(NodeApiTestHost h, HttpMethod method, string path, string accept)
    {
        var req = new HttpRequestMessage(method, path);
        req.Headers.TryAddWithoutValidation("Accept", accept);
        return await h.Http.SendAsync(req);
    }

    [Theory]
    [InlineData("/nope")]
    [InlineData("/vaults/abc/0")]
    [InlineData("/assets/nope.html")]
    public async Task UnknownAddress_InABrowser_GetsTheNotFoundPage_AndStays404(string path)
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await Send(h, HttpMethod.Get, path, "text/html,application/xhtml+xml,*/*;q=0.8");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Equal("text/html", res.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Nothing is plugged in here", await res.Content.ReadAsStringAsync());
        Assert.Equal(PageSecurityHeaders.ContentSecurityPolicy, res.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Theory]
    [InlineData("GET", "/api/nope", "text/html")] // API addresses answer as an API, whoever asks
    [InlineData("GET", "/openapi/nope.json", "text/html")]
    [InlineData("GET", "/nope", "application/json")]
    [InlineData("GET", "/assets/nope.js", "*/*")]
    [InlineData("POST", "/nope", "text/html")]
    public async Task UnknownAddress_OutsideABrowserPage_KeepsItsPlain404(string method, string path, string accept)
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await Send(h, new HttpMethod(method), path, accept);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.DoesNotContain("Nothing is plugged in here", await res.Content.ReadAsStringAsync());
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
        // The SVG namespace only looks like an address: it's the fixed name browsers know SVG by, and nothing is fetched from it.
        const string svgNamespace = "http://www.w3.org/2000/svg";
        // Only two absolute addresses, neither of them loaded by the page: this site's own address in the link-preview card
        // (crawlers need absolute URLs) and the block explorer the vault page links to.
        string[] allowed = ["https://nodeapi.dgbwallet.app/", "https://digiexplorer.info/tx/"];
        foreach (var file in Directory.EnumerateFiles(WwwRoot, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".png") && !f.EndsWith(".ico")))
        {
            var text = File.ReadAllText(file).Replace($"\"{svgNamespace}\"", "");
            Assert.DoesNotContain("http://", text);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "https://[^\\s\"'<>)`]+"))
                Assert.True(allowed.Any(a => m.Value.StartsWith(a, StringComparison.Ordinal)), $"{Path.GetFileName(file)}: {m.Value}");
        }
        // And a preview card's address is only ever in a meta tag, never in a src or href the page loads.
        foreach (var page in Directory.EnumerateFiles(WwwRoot, "*.html"))
            Assert.DoesNotMatch("(src|href)=\"https?://", File.ReadAllText(page));
    }

    [Theory]
    [InlineData("index.html")]
    [InlineData("vaults.html")]
    [InlineData("console.html")]
    [InlineData("404.html")]
    public void EveryPage_LoadsTheHighContrastStylesLast_AndSaysItsHost(string page)
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, page));
        var sheets = System.Text.RegularExpressions.Regex.Matches(html, "<link rel=\"stylesheet\"[^>]*>");

        Assert.Equal("<link rel=\"stylesheet\" href=\"/assets/contrast.css\" media=\"(forced-colors: active)\">", sheets[^1].Value);
        Assert.Contains("id=\"host\"", html);
        Assert.Contains("getElementById(\"host\")", File.ReadAllText(Path.Combine(WwwRoot, "assets", "theme.js")));
        Assert.Contains("src=\"/assets/theme.js\"", html);
    }

    [Fact]
    public void VaultsAndTransactions_LinkToEachOther_InsteadOfAnotherSite()
    {
        string Asset(string name) => File.ReadAllText(Path.Combine(WwwRoot, "assets", name));

        Assert.Contains("`/#tx/${encodeURIComponent(txid)}`", Asset("vaults.js"));
        Assert.DoesNotContain("https://", Asset("vaults.js"));
        Assert.Contains("`#tx/${tx.txid}`", Asset("block.js"));
        Assert.DoesNotContain("https://", Asset("block.js"));
        Assert.Contains("`/vaults/${tx.txid}/0`", Asset("tx.js")); // a mint's vault is always its output 0
        Assert.Contains("`/vaults/${tx.vin[0].txid}/${tx.vin[0].vout}`", Asset("tx.js")); // a redeem spends it first
        Assert.Contains("https://digiexplorer.info/tx/", Asset("tx.js")); // the one way out
    }

    [Theory]
    [InlineData("index.html")]
    [InlineData("vaults.html")]
    [InlineData("console.html")]
    public async Task Footer_LinksOnlyToDataAnyoneCanRead(string page)
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, page));
        var ports = html[html.IndexOf("class=\"foot-ports\"", StringComparison.Ordinal)..html.IndexOf("</footer>", StringComparison.Ordinal)];
        var links = System.Text.RegularExpressions.Regex.Matches(ports, "href=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToArray();
        await using var h = await NodeApiTestHost.StartAsync();

        Assert.Contains("/openapi/v1.json", links);
        foreach (var link in links)
        {
            var status = (await h.Http.GetAsync(link)).StatusCode;
            Assert.False(status is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, $"{link}: {status}");
        }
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
    public void StatusPage_EveryLightLeadsToABayOfTheNode()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, "index.html"));
        var lights = System.Text.RegularExpressions.Regex.Matches(html, "href=\"#(bay-[a-z]+)\" data-bay=\"([a-z-]+)\"");
        var bays = System.Text.RegularExpressions.Regex.Matches(html, "<section class=\"bay[^\"]*\" id=\"([a-z-]+)\"");

        Assert.NotEmpty(bays);
        Assert.All(lights, m => Assert.Equal(m.Groups[1].Value, m.Groups[2].Value));
        Assert.Equal(bays.Select(m => m.Groups[1].Value).Order(), lights.Select(m => m.Groups[1].Value).Order());
    }

    /// <summary>The script fills elements by id: every one it names has to be on the page, once.</summary>
    [Fact]
    public void StatusPage_HasEveryElementItsScriptFills()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, "index.html"));
        var js = File.ReadAllText(Path.Combine(WwwRoot, "assets", "status.js"));
        var ids = System.Text.RegularExpressions.Regex.Matches(html, " id=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                     js, "(?:\\$|tone|setFigure|setValue|setFact|drawCells)\\(\"([a-z-]+)\""))
            Assert.Contains(m.Groups[1].Value, ids);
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
    public void ConsoleLinks_CarryTheEndpointOnly_AndSendNothing()
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot, "assets", "console.js")).ReplaceLineEndings("\n");

        // The method and path template: nothing typed into the form, and never the key.
        Assert.Contains("const linkTo = (e) => `#${e.method}${encodeURI(e.path)}`;", js);
        var from = js.IndexOf("function openLinked()", StringComparison.Ordinal);
        var body = js[from..js.IndexOf("\n}\n", from, StringComparison.Ordinal)];
        Assert.DoesNotContain("send(", body);
        Assert.DoesNotContain("operatorKey", body);
    }

    [Theory]
    [InlineData("index.html", 14)]
    [InlineData("vaults.html", 5)]
    public void KeysThatOpenAPart_NameAPartOnThePage(string page, int count)
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, page));
        var keys = System.Text.RegularExpressions.Regex.Matches(
            html, "<button type=\"button\" class=\"(?:help-key|fold-key)[^\"]*\" aria-expanded=\"false\" aria-controls=\"([^\"]+)\"");

        Assert.Equal(count, keys.Count);
        Assert.All(keys, k => Assert.Contains($"id=\"{k.Groups[1].Value}\"", html));
    }

    [Theory]
    [InlineData("index.html", "sound")]
    [InlineData("vaults.html", "vaults-sound")]
    [InlineData("vaults.html", "d-sound")]
    public void SoundKey_StartsOn(string page, string id)
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, page));

        Assert.Contains($"id=\"{id}\" class=\"key sound-key\" aria-pressed=\"true\"", html);
    }

    [Fact]
    public void ThemeSwitch_LastsForTheTabOnly_AndStoresNothing()
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot, "assets", "theme.js"));

        Assert.DoesNotContain("localStorage", js);
        Assert.DoesNotContain("sessionStorage", js);
        Assert.DoesNotContain("document.cookie", js);
        Assert.DoesNotContain("indexedDB", js);
        foreach (var page in new[] { "index.html", "console.html", "vaults.html", "404.html" })
            Assert.Contains("/assets/theme.js", File.ReadAllText(Path.Combine(WwwRoot, page)));
    }

    [Theory]
    [InlineData("status.js")]
    [InlineData("block.js")]
    [InlineData("sounds.js")]
    [InlineData("panels.js")]
    [InlineData("tx.js")]
    [InlineData("trend.js")]
    [InlineData("unlock-alert.js")]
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
    public void StatusPage_HasEveryElementTheOpenedBlockFills()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, "index.html"));
        var js = File.ReadAllText(Path.Combine(WwwRoot, "assets", "block.js")) + File.ReadAllText(Path.Combine(WwwRoot, "assets", "tx.js"));
        var ids = System.Text.RegularExpressions.Regex.Matches(js, "(?:\\$|drawLcd)\\(\"([\\w-]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();

        Assert.True(ids.Count > 20);
        Assert.All(ids, id => Assert.Contains($"id=\"{id}\"", html));
        // It reads the public block endpoint, which needs no key.
        Assert.Contains("/api/blockchain/block/", js);
    }

    [Fact]
    public void VaultsPage_HasEveryElementItsScriptFills()
    {
        var html = File.ReadAllText(Path.Combine(WwwRoot, "vaults.html"));
        var js = File.ReadAllText(Path.Combine(WwwRoot, "assets", "vaults.js"));
        var ids = System.Text.RegularExpressions.Regex.Matches(js, "(?:\\$|\\b(?:drawLcd|fact))\\(\"([\\w-]+)\"").Select(m => m.Groups[1].Value).Distinct().ToList();

        Assert.True(ids.Count > 40);
        Assert.All(ids, id => Assert.Contains($"id=\"{id}\"", html));
        // Lit digits are drawn for the eye only; the same figure stands beside them as text.
        foreach (var id in new[] { "d-lock-lcd", "d-dgb-lcd", "d-worth-lcd", "d-at-mint-lcd", "m-p-then-lcd", "m-p-end-lcd", "m-wi-lcd" })
            Assert.Contains($"id=\"{id}\" aria-hidden=\"true\"></span><", html.Replace("></span> <", "></span><"));
    }

    [Fact]
    public void EveryPage_LinksToEveryTab()
    {
        foreach (var page in new[] { "index.html", "console.html", "vaults.html", "404.html" })
        {
            var html = File.ReadAllText(Path.Combine(WwwRoot, page));
            foreach (var tab in new[] { "href=\"/\"", "href=\"/vaults\"", "href=\"/console\"" })
                Assert.Contains(tab, html);
        }
    }
}
