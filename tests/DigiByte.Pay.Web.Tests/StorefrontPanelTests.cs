using System.Xml.Linq;
using DigiByte.Pay.Web.Components.Pages.Merchant;
using DigiByte.Pay.Web.Components.Shared;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.Extensions.DependencyInjection;
using QRCoder;

namespace DigiByte.Pay.Web.Tests;

/// <summary>specs/045 T024, T030 and T036: the dashboard's Storefront QR section and the sign it prints.</summary>
public class StorefrontPanelTests : BunitContext
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private const string Url = "https://pay.example.test/pay/store/sto_abc";

    public StorefrontPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLogging();
        Services.AddScoped<ToastService>();
        Services.AddScoped<LiveAnnouncer>();
    }

    private readonly List<bool> switched = [];

    private IRenderedComponent<StorefrontPanel> Show(bool xpub = true, bool on = true, string network = "mainnet",
        string store = "sto_abc", string name = "Corner Cafe", string? currency = "PHP")
    {
        var cut = Render<StorefrontPanel>(p => p
            .Add(x => x.StoreId, store).Add(x => x.StoreName, name).Add(x => x.Network, network)
            .Add(x => x.HasXpub, xpub).Add(x => x.PayPageEnabled, on).Add(x => x.DefaultCurrency, currency)
            .Add(x => x.SetPayPage, value => { switched.Add(value); return Task.FromResult<string?>(null); }));
        if (xpub) cut.WaitForElement("svg[data-format]");
        return cut;
    }

    private static XElement Draw(StorefrontDesign design, string name = "Corner Cafe", bool test = false) =>
        XElement.Parse(StorefrontSheet.Render(design, name, Url, test));

    private static IEnumerable<XElement> With(XElement sheet, string attribute) =>
        sheet.Descendants().Where(e => e.Attribute(attribute) is not null);

    [Fact]
    public void The_section_has_its_own_address() =>
        Assert.Equal("storefront", DashboardSections.ForSlug("storefront-qr")?.Key);

    [Fact]
    public void Without_an_xpub_it_links_to_the_receive_settings()
    {
        var cut = Show(xpub: false);

        Assert.Equal("/merchant/settings#receive", cut.Find("a.btn-primary").GetAttribute("href"));
        Assert.Empty(cut.FindAll("svg[data-format]"));
    }

    [Fact]
    public void While_the_page_is_off_the_sign_previews_and_only_turning_it_on_is_offered()
    {
        var cut = Show(on: false);

        foreach (var button in new[] { "[data-print]", "[data-save-pdf]", "[data-download-png]" })
            Assert.Empty(cut.FindAll(button));
        Assert.Empty(cut.FindAll(".storefront-print"));
        Assert.Empty(cut.FindAll("[data-nfc-card]"));

        cut.Find("[data-pay-page-off] button").Click();
        Assert.Equal([true], switched);

        // The store comes back with the page on: the sign is ready.
        cut.Render(p => p.Add(x => x.PayPageEnabled, true));
        Assert.Contains("Your sign is ready", cut.Find("[data-sign-ready]").TextContent);
        Assert.NotNull(cut.Find("[data-print]"));
    }

    [Fact]
    public void The_format_is_up_front_and_the_rest_of_the_design_folded_away()
    {
        var cut = Show();

        Assert.Empty(cut.FindAll("[data-design] [data-format-option]"));
        Assert.False(cut.Find("[data-design]").HasAttribute("open"));
        foreach (var option in new[] { "[data-style-option]", "[data-border-option]", "#sf-headline", "#sf-logo", "#sf-paper", "[data-reset]" })
            Assert.NotEmpty(cut.FindAll($"[data-design] {option}"));
    }

    [Fact]
    public void Turning_the_page_off_asks_first()
    {
        var cut = Show();

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Turn off pay page").Click();
        Assert.Empty(switched);
        Assert.Contains("NFC tags", cut.Find(".ui-dialog").TextContent);
        cut.FindAll(".ui-dialog button").Single(b => b.TextContent.Trim() == "Turn off").Click();

        Assert.Equal([false], switched);
    }

    [Fact]
    public void The_ready_sign_can_be_printed_and_its_code_opens_this_stores_pay_page()
    {
        var cut = Show();

        Assert.False(cut.Find("[data-print]").HasAttribute("disabled"));
        Assert.Single(cut.FindAll(".storefront-print"));
        var expected = $"{Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().BaseUri.TrimEnd('/')}/pay/store/sto_abc";
        Assert.Equal(expected, cut.Find("[data-qr]").GetAttribute("data-url"));
        Assert.Contains("Corner Cafe", cut.Find("svg[data-format]").TextContent);
    }

    [Fact]
    public void The_nfc_tag_gets_the_same_link_as_the_sign()
    {
        var cut = Show();
        Assert.Equal(cut.Find("[data-qr]").GetAttribute("data-url"), cut.FindComponent<StorefrontNfc>().Instance.Url);
        Assert.Empty(cut.FindAll(".storefront-print [data-nfc-card]"));
    }

    [Fact]
    public void Save_as_pdf_opens_the_print_window_and_says_what_to_pick()
    {
        var cut = Show();

        cut.Find("[data-save-pdf]").Click();

        Assert.Contains("Save as PDF", cut.Find("[data-pdf-hint]").TextContent);
        JSInterop.VerifyInvoke("digipayStorefront.print");
    }

    [Fact]
    public void Another_store_gets_its_own_sign()
    {
        var cut = Show();

        cut.Render(p => p.Add(x => x.StoreId, "sto_other").Add(x => x.StoreName, "Second Shop"));

        cut.WaitForAssertion(() => Assert.EndsWith("/pay/store/sto_other", cut.Find("[data-qr]").GetAttribute("data-url")));
        Assert.Contains("Second Shop", cut.Find("svg[data-format]").TextContent);
    }

    [Fact]
    public void Options_change_the_sign_and_are_saved_for_the_store()
    {
        var cut = Show();

        cut.Find("[data-format-option=stickers]").Click();
        cut.Find("[data-style-option=bold]").Click();

        Assert.Equal("stickers", cut.Find("svg[data-format]").GetAttribute("data-format"));
        Assert.Equal("bold", cut.Find("svg[data-format]").GetAttribute("data-style"));
        var saved = JSInterop.Invocations["digipayStorefront.save"].Last().Arguments;
        Assert.Equal("sto_abc", saved[0]);
        Assert.Contains("\"format\":\"stickers\"", (string)saved[1]!);

        cut.Find("[data-reset]").Click();
        Assert.Equal("poster", cut.Find("svg[data-format]").GetAttribute("data-format"));
    }

    [Fact]
    public void The_headline_and_message_are_limited()
    {
        var cut = Show();

        Assert.Equal("40", cut.Find("#sf-headline").GetAttribute("maxlength"));
        Assert.Equal("90", cut.Find("#sf-message").GetAttribute("maxlength"));
        cut.Find("#sf-headline").Input("");
        Assert.Contains(StorefrontDesign.DefaultHeadline, cut.Find("svg[data-format]").TextContent);
    }

    [Theory]
    [InlineData("test", "testnet", true)]
    [InlineData("test", "regtest", true)]
    [InlineData("real", "mainnet", false)]
    public void A_test_store_is_marked_on_the_sign(string _, string network, bool marked)
    {
        var cut = Show(network: network);

        Assert.Equal(marked, cut.Find("svg[data-format]").TextContent.Contains("TEST – do not pay"));
    }

    [Theory]
    [InlineData("poster", 1, 150)]
    [InlineData("card", 1, 65)]
    [InlineData("tent", 2, 60)]
    [InlineData("stickers", 12, 36)]
    public void Each_format_has_its_copies_and_code_size_and_stays_on_the_sheet(string format, int copies, double code)
    {
        var sheet = Draw(new StorefrontDesign { Format = format });

        Assert.Equal("190mm", sheet.Attribute("width")!.Value);
        Assert.Equal("259mm", sheet.Attribute("height")!.Value);
        Assert.Equal(copies, With(sheet, "data-sign").Count());
        Assert.All(With(sheet, "data-qr"), qr => Assert.Equal(code, (double)qr.Attribute("data-code-width")!));
        var layout = StorefrontSheet.LayoutFor(format);
        // The code and its quiet zone fit inside one sign, leaving room underneath for the words.
        Assert.All(With(sheet, "data-qr"), qr => Assert.True(layout.Header + (double)qr.Element(Svg + "rect")!.Attribute("height")! < layout.H - layout.Small * 2));
    }

    [Fact]
    public void A_table_tent_has_one_face_upside_down_and_a_fold_line()
    {
        var sheet = Draw(new StorefrontDesign { Format = "tent" });

        Assert.StartsWith("rotate(180", With(sheet, "data-face").Single().Attribute("transform")!.Value);
        Assert.Single(With(sheet, "data-fold"));
    }

    [Theory]
    [InlineData("classic")]
    [InlineData("bold")]
    [InlineData("ink-saver")]
    public void The_code_stays_black_on_white_whatever_the_style_and_accent(string style)
    {
        var sheet = Draw(new StorefrontDesign { Style = style, Accent = "#ffee00" });

        var qr = With(sheet, "data-qr").Single();
        Assert.Equal("#ffffff", qr.Element(Svg + "rect")!.Attribute("fill")!.Value);
        Assert.Equal("#000000", qr.Element(Svg + "path")!.Attribute("fill")!.Value);
        if (style == "ink-saver") Assert.DoesNotContain("#ffee00", sheet.ToString());
    }

    [Fact]
    public void The_drawn_modules_are_the_ones_the_address_encodes()
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(Url, QRCodeGenerator.ECCLevel.H);
        var dark = data.ModuleMatrix.Sum(row => row.Cast<bool>().Count(on => on));
        var qr = With(Draw(new StorefrontDesign()), "data-qr").Single();
        var module = 150d / (data.ModuleMatrix.Count - 8);

        // Every run of the path is "M x y h width ..."; together they cover exactly the dark modules.
        var runs = System.Text.RegularExpressions.Regex.Matches(qr.Element(Svg + "path")!.Attribute("d")!.Value, @"h([0-9.]+)v");
        var drawn = runs.Sum(m => (int)Math.Round(double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) / module));

        Assert.Equal(dark, drawn);
    }

    [Theory]
    [InlineData("poster")]
    [InlineData("stickers")]
    public void Merchant_text_cannot_break_the_drawing_and_never_promises_digidollar(string format)
    {
        var name = "<script>alert(1)</script> & \"Sons\" \u0001 " + new string('W', 80);

        var sheet = Draw(new StorefrontDesign { Format = format, Message = "A <b>warm</b> welcome" }, name);

        Assert.Empty(sheet.Descendants(Svg + "script"));
        Assert.Contains("<script>", sheet.Value);
        Assert.DoesNotContain("DigiDollar", sheet.Value);
        // A name far too long is squeezed into its space rather than running off the sign.
        Assert.Contains(sheet.Descendants(Svg + "text"), t => t.Attribute("textLength") is not null);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("{\"format\":\"billboard\",\"style\":null,\"accent\":\"red\\\" onload=\\\"x\",\"headline\":\"\",\"message\":null,\"paper\":\"a0\",\"logo\":\"data:image/svg+xml;base64,AAAA\"}")]
    public void A_damaged_saved_design_falls_back_to_the_defaults(string? stored)
    {
        Assert.Equal(StorefrontDesign.Default("PHP"), StorefrontDesign.Parse(stored, "PHP"));
    }

    [Fact]
    public void Us_dollar_stores_start_on_letter_paper()
    {
        Assert.Equal("letter", StorefrontDesign.Default("USD").Paper);
        Assert.Equal("a4", StorefrontDesign.Default(null).Paper);
    }

    private const string PngLogo = "data:image/png;base64,iVBORw0KGgo=";

    private static XElement? QrLogo(XElement sheet) => With(sheet, "data-qr-logo").FirstOrDefault();

    [Theory]
    [InlineData("digibyte", null, "/digibyte-logo.svg")]
    [InlineData("mine", PngLogo, PngLogo)]
    [InlineData("mine", null, "/digibyte-logo.svg")] // no logo uploaded, or it was removed
    [InlineData("none", PngLogo, null)]
    public void The_code_carries_the_chosen_logo(string choice, string? uploaded, string? expected)
    {
        var sheet = Draw(new StorefrontDesign { QrLogo = choice, Logo = uploaded });

        Assert.Equal(expected, QrLogo(sheet)?.Attribute("href")?.Value);
    }

    [Theory]
    [InlineData("poster")]
    [InlineData("card")]
    [InlineData("tent")]
    [InlineData("stickers")]
    public void The_logo_sits_in_the_middle_and_leaves_the_code_readable(string format)
    {
        var sheet = Draw(new StorefrontDesign { Format = format });
        var qr = With(sheet, "data-qr").First();
        double Number(XElement e, string name) => double.Parse(e.Attribute(name)!.Value, System.Globalization.CultureInfo.InvariantCulture);
        var total = Number(qr.Element(Svg + "rect")!, "width");
        var plate = With(qr, "data-qr-plate").Single();
        var side = Number(plate, "width");

        // Level H rebuilds up to 30% of the code; a plate this size hides about 5%.
        Assert.InRange(side / Number(qr, "data-code-width"), 0.15, 0.23);
        Assert.Equal(total / 2, Number(plate, "x") + side / 2, 2);
        Assert.Equal(total / 2, Number(plate, "y") + side / 2, 2);
    }

    [Fact]
    public void An_unknown_logo_choice_reads_as_digibyte() =>
        Assert.Equal("digibyte", StorefrontDesign.Parse("""{"qrLogo":"elsewhere"}""", "USD").QrLogo);

    [Fact]
    public void My_logo_can_be_chosen_only_once_one_is_uploaded()
    {
        var cut = Show();

        Assert.True(cut.Find("[data-qr-logo-option=mine]").HasAttribute("disabled"));
        cut.Find("[data-qr-logo-option=none]").Click();
        Assert.Empty(cut.FindAll("[data-qr-logo]"));
    }

    [Theory]
    [InlineData("line")]
    [InlineData("rounded")]
    [InlineData("double")]
    [InlineData("corners")]
    public void A_border_goes_round_every_sign_and_keeps_the_code_big_enough(string border)
    {
        foreach (var (format, signs) in new[] { ("poster", 1), ("card", 1), ("tent", 2), ("stickers", 12) })
        {
            var sheet = Draw(new StorefrontDesign { Format = format, Border = border });

            Assert.Equal(signs, With(sheet, "data-border").Count());
            Assert.All(With(sheet, "data-border"), b => Assert.Equal(border, b.Attribute("data-border")!.Value));
            // FR-007: the content shrinks to make room, and the code stays at least 3 cm wide.
            Assert.All(With(sheet, "data-qr"), qr => Assert.True(
                double.Parse(qr.Attribute("data-code-width")!.Value, System.Globalization.CultureInfo.InvariantCulture) >= 30));
        }
    }

    [Fact]
    public void There_is_no_border_unless_one_is_chosen()
    {
        Assert.Empty(With(Draw(new StorefrontDesign()), "data-border"));
        Assert.Equal("none", StorefrontDesign.Parse("""{"border":"zigzag"}""", "USD").Border);
    }

    [Fact]
    public void The_ink_saver_border_is_black()
    {
        var sheet = Draw(new StorefrontDesign { Border = "double", Style = "ink-saver", Accent = "#ff0000" });

        Assert.DoesNotContain("#ff0000", With(sheet, "data-border").Single().ToString());
    }

    [Fact]
    public void Choosing_a_border_draws_it()
    {
        var cut = Show();

        cut.Find("[data-border-option=rounded]").Click();

        Assert.NotEmpty(cut.FindAll("[data-border=rounded]"));
    }
}
