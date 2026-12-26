using DigiByte.Pay.Web.Components.Shared;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Pay.Web.Tests;

/// <summary>specs/047 T011: the dashboard's NFC tag card. The script itself is covered by tests/js/nfc.test.mjs.</summary>
public class StorefrontNfcTests : BunitContext
{
    private const string Link = "https://pay.example.test/pay/store/sto_abc";

    public StorefrontNfcTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLogging();
        Services.AddScoped<ToastService>();
        Services.AddScoped<LiveAnnouncer>();
    }

    private IRenderedComponent<StorefrontNfc> Show(bool canUse = true, bool canLock = true, bool on = true,
        string network = "mainnet", string url = Link, bool tagLink = true)
    {
        JSInterop.Setup<StorefrontNfc.NfcFacts?>("digiNfc.facts").SetResult(new(canUse, canLock));
        var cut = Render<StorefrontNfc>(p => p
            .Add(x => x.Url, url).Add(x => x.StoreName, "Corner Cafe").Add(x => x.Network, network).Add(x => x.PayPageEnabled, on));
        if (on && tagLink) cut.WaitForElement("[data-nfc-step]");
        return cut;
    }

    private static void Send(IRenderedComponent<StorefrontNfc> cut, string state, string detail = "") =>
        cut.InvokeAsync(() => cut.Instance.OnNfcState(state, detail)).GetAwaiter().GetResult();

    private static void Click(IRenderedComponent<StorefrontNfc> cut, string text) =>
        cut.FindAll("button").Single(b => b.TextContent.Trim() == text).Click();

    private static bool Has(IRenderedComponent<StorefrontNfc> cut, string text) =>
        cut.FindAll("button").Any(b => b.TextContent.Trim() == text);

    private static IRenderedComponent<StorefrontNfc> Lock(IRenderedComponent<StorefrontNfc> cut)
    {
        Send(cut, "ready");
        Click(cut, "Lock tag");
        return cut;
    }

    [Fact]
    public void While_the_pay_page_is_off_nothing_can_be_written_or_copied()
    {
        var cut = Show(on: false);

        Assert.Contains("Turn on the pay page first", cut.Markup);
        Assert.Empty(cut.FindAll("button"));
        Assert.DoesNotContain(Link, cut.Markup);
    }

    [Theory]
    [InlineData("http://pay.example.test/pay/store/sto_abc")]
    [InlineData("http://localhost.example.com/pay/store/sto_abc")]
    public void An_address_without_https_offers_neither_write_nor_copy(string url)
    {
        var cut = Show(url: url, tagLink: false);

        Assert.Contains("https", cut.Markup);
        Assert.Empty(cut.FindAll("button"));
    }

    [Theory]
    [InlineData(Link)]
    [InlineData("http://localhost:5999/pay/store/sto_abc")]
    public void The_write_button_carries_exactly_the_signs_link(string url)
    {
        var cut = Show(url: url);

        var button = cut.Find("[data-nfc-action=write]");
        Assert.Equal("Write NFC tag", button.TextContent.Trim());
        Assert.Equal(url, button.GetAttribute("data-nfc-url"));
        Assert.Equal("false", button.GetAttribute("data-nfc-replace"));
        Assert.Contains("Corner Cafe", cut.Markup);
        Assert.Contains("beside the printed sign", cut.Markup);
        Assert.NotEmpty(JSInterop.Invocations["digiNfc.bind"]);
    }

    [Fact]
    public void Where_tags_cannot_be_written_the_link_can_be_copied_with_steps_for_another_app()
    {
        var cut = Show(canUse: false, canLock: false);

        Assert.Empty(cut.FindAll("[data-nfc-action]"));
        Assert.True(Has(cut, "Copy link"));
        Assert.Contains(Link, cut.Markup);
        Assert.NotEmpty(cut.FindAll("[data-nfc-other-app] li"));
        Assert.Contains("Chrome on an Android phone", cut.Markup);
    }

    [Fact]
    public void A_test_store_warns_first()
    {
        Assert.Contains("test store", Show(network: "testnet").Find("[data-nfc-test]").TextContent);
        Assert.Empty(Show().FindAll("[data-nfc-test]"));
    }

    [Theory]
    [InlineData("waiting", "Hold the tag")]
    [InlineData("writing", "Keep the tag still")]
    [InlineData("checking", "lift the tag")]
    [InlineData("retry", "still looking")]
    public void While_it_works_it_says_what_to_do_and_can_be_cancelled(string state, string says)
    {
        var cut = Show();
        Send(cut, state);

        Assert.Contains(says, cut.Markup);
        Assert.DoesNotContain("Tag ready", cut.Markup);
        Click(cut, "Cancel");
        Assert.NotEmpty(JSInterop.Invocations["digiNfc.cancel"]);
    }

    [Fact]
    public void Replacing_what_is_on_a_tag_asks_first()
    {
        var cut = Show();
        Send(cut, "occupied");

        Assert.Contains("This tag already has something on it", cut.Markup);
        var replace = cut.Find("[data-nfc-action=write]");
        Assert.Equal("Replace", replace.TextContent.Trim());
        Assert.Equal("true", replace.GetAttribute("data-nfc-replace"));

        Click(cut, "Cancel");
        Assert.Equal("false", cut.Find("[data-nfc-action=write]").GetAttribute("data-nfc-replace"));
    }

    [Fact]
    public void Only_the_ready_state_says_the_tag_is_ready()
    {
        foreach (var state in new[] { "waiting", "writing", "checking", "retry", "occupied", "mismatch", "stopped", "failed", "nonsense" })
        {
            var cut = Show();
            Send(cut, state, state == "failed" ? "unknown" : "");
            Assert.DoesNotContain("Tag ready", cut.Markup);
            Assert.False(Has(cut, "Lock tag"), state);
        }
        var ready = Show();
        Send(ready, "ready");
        Assert.Contains("Tag ready", ready.Markup);
    }

    [Fact]
    public void Locking_is_recommended_but_can_be_skipped()
    {
        var cut = Show();
        Send(cut, "ready");

        Assert.Contains("Recommended", cut.Markup);
        Assert.Contains("anyone with a phone can rewrite", cut.Markup);
        Assert.Contains("btn-primary", cut.FindAll("button").Single(b => b.TextContent.Trim() == "Lock tag").ClassList);

        Click(cut, "Not now");
        Assert.Contains("isn't locked", cut.Markup);
        Assert.Contains("beside the printed sign", cut.Markup);
        Click(cut, "Write another");
        Assert.Equal("Write NFC tag", cut.Find("[data-nfc-action=write]").TextContent.Trim());
    }

    [Fact]
    public void Holding_up_the_tag_just_written_is_not_another_tag()
    {
        var cut = Show();
        foreach (var state in new[] { "waiting", "writing", "checking", "ready" }) Send(cut, state);
        Click(cut, "Not now");
        Click(cut, "Write another");

        Send(cut, "waiting");
        Assert.Contains("Hold the next tag", cut.Markup);
        Send(cut, "ready"); // it already holds the link, so the script writes nothing

        Assert.DoesNotContain("Tag ready", cut.Markup);
        Assert.Contains("Nothing was written", cut.Markup);
        Assert.True(Has(cut, "Lock tag"));
        Assert.Equal("Write another", cut.Find("[data-nfc-action=write]").TextContent.Trim());

        foreach (var state in new[] { "waiting", "writing", "checking", "ready" }) Send(cut, state);
        Assert.Contains("Tag ready", cut.Markup);
    }

    [Fact]
    public void Another_stores_first_tag_is_not_a_copy()
    {
        var cut = Show();
        Send(cut, "ready");
        cut.Render(p => p.Add(x => x.Url, Link + "2"));

        Send(cut, "waiting");
        Assert.DoesNotContain("Hold the next tag", cut.Markup);
        Send(cut, "ready");
        Assert.Contains("Tag ready", cut.Markup);
    }

    [Fact]
    public void Without_lock_support_there_is_advice_instead_of_a_button()
    {
        var cut = Show(canLock: false);
        Send(cut, "ready");

        Assert.False(Has(cut, "Lock tag"));
        Assert.Contains("can't lock tags", cut.Markup);
    }

    [Fact]
    public void Locking_is_confirmed_and_starts_in_the_browser()
    {
        var cut = Show();
        Assert.Empty(cut.FindAll(".ui-dialog"));
        Lock(cut);

        Assert.Contains("Lock this tag for good?", cut.Find(".ui-dialog").TextContent);
        Assert.Contains("even by you", cut.Find(".ui-dialog").TextContent);
        var confirm = cut.Find(".ui-dialog [data-nfc-action=lock]");
        Assert.Equal(Link, confirm.GetAttribute("data-nfc-url"));
        Assert.False(confirm.HasAttribute("blazor:onclick"));

        Send(cut, "waiting", "lock");
        Assert.Empty(cut.FindAll(".ui-dialog"));
        Assert.Contains("same tag", cut.Markup);
        Send(cut, "locking");
        Send(cut, "locked");
        Assert.Contains("locked for good", cut.Markup);
        Assert.True(Has(cut, "Write another"));
    }

    [Fact]
    public void Cancelling_the_dialog_leaves_the_tag_ready_and_unlocked()
    {
        var cut = Lock(Show());
        cut.FindAll(".ui-dialog button").Single(b => b.TextContent.Trim() == "Cancel").Click();

        Assert.Empty(cut.FindAll(".ui-dialog"));
        Assert.Contains("Tag ready", cut.Markup);
    }

    [Theory]
    [InlineData("failed", "denied", "isn't allowed to use NFC", true)]
    [InlineData("failed", "unavailable", "no NFC, or it is switched off", true)]
    [InlineData("failed", "moved", "moved away too soon", false)]
    [InlineData("failed", "unreadable", "couldn't read this tag", true)]
    [InlineData("failed", "unknown", "may be full or locked", true)]
    [InlineData("failed", "NotSupportedError: raw", "may be full or locked", true)]
    [InlineData("mismatch", "", "isn't ready", false)]
    [InlineData("stopped", "", "Stopped waiting", false)]
    public void A_problem_while_writing_says_what_happened_and_what_to_do(string state, string detail, string says, bool copy)
    {
        var cut = Show();
        Send(cut, "waiting");
        Send(cut, state, detail);

        Assert.Contains(says, cut.Markup);
        Assert.DoesNotContain("raw", cut.Markup);
        Assert.Equal(Link, cut.Find("[data-nfc-action=write]").GetAttribute("data-nfc-url"));
        Assert.Equal(copy, Has(cut, "Copy link"));
        Assert.False(Has(cut, "Lock tag"));
    }

    [Fact]
    public void A_link_the_script_refuses_asks_for_a_reload()
    {
        var cut = Show();
        Send(cut, "failed", "invalid");

        Assert.Contains("Reload the page", cut.Markup);
        Assert.Empty(cut.FindAll("[data-nfc-action]"));
    }

    [Theory]
    [InlineData("failed", "different", "isn't the tag you just wrote")]
    [InlineData("failed", "denied", "works but couldn't be locked")]
    [InlineData("failed", "moved", "works but couldn't be locked")]
    [InlineData("stopped", "", "works but couldn't be locked")]
    public void A_problem_while_locking_never_says_locked_and_asks_again_before_retrying(string state, string detail, string says)
    {
        foreach (var started in new[] { true, false }) // the browser can refuse before it starts waiting
        {
            var cut = Lock(Show());
            if (started) Send(cut, "waiting", "lock");
            Send(cut, state, detail);

            Assert.Contains(says, cut.Markup);
            Assert.DoesNotContain("locked for good", cut.Markup);
            Assert.Empty(cut.FindAll(".ui-dialog"));
            Click(cut, "Try again");
            Assert.Single(cut.FindAll(".ui-dialog"));
            cut.FindAll(".ui-dialog button").Single(b => b.TextContent.Trim() == "Cancel").Click();
            Click(cut, "Not now");
            Assert.Contains("Tag written", cut.Markup);
            Assert.DoesNotContain("isn't locked", cut.Markup); // it may have been locked before
        }
    }

    [Fact]
    public void Each_state_is_announced()
    {
        var cut = Show();
        var announcer = Services.GetRequiredService<LiveAnnouncer>();
        Send(cut, "waiting");
        Assert.Contains("Hold the tag", announcer.Polite);
        Send(cut, "ready");
        Assert.Contains("Tag ready", announcer.Polite);
    }

    [Fact]
    public void Another_store_or_turning_the_page_off_stops_and_starts_over()
    {
        var cut = Show();
        Send(cut, "ready");
        cut.Render(p => p.Add(x => x.Url, Link + "2"));
        Assert.DoesNotContain("Tag ready", cut.Markup);
        Assert.Equal(Link + "2", cut.Find("[data-nfc-action=write]").GetAttribute("data-nfc-url"));
        Assert.Single(JSInterop.Invocations["digiNfc.cancel"]);

        Send(cut, "waiting");
        cut.Render(p => p.Add(x => x.PayPageEnabled, false));
        Assert.Equal(2, JSInterop.Invocations["digiNfc.cancel"].Count);
        Assert.Empty(cut.FindAll("button"));
    }

    [Fact]
    public async Task Leaving_the_page_stops_the_reader()
    {
        Show();
        await DisposeComponentsAsync();
        Assert.Single(JSInterop.Invocations["digiNfc.cancel"]);
    }
}
