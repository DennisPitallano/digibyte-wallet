using System.Net;
using System.Text;
using DigiByte.Pay.Web.Components.Pages;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Pay.Web.Tests;

// US1: the checkout uses the shared components, copy buttons copy plain values, a shop-set theme
// reaches the receipt link, and shopper pages never show Baku (clarification 2).
public class CheckoutRenderTests : BunitContext
{
    private void UseSession(string status, string? txid = null, string? returnUrl = null, int confirmations = 0, string? logo = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLogging();
        // An unroutable host: the live connection fails fast and the page falls back to polling.
        Services.AddSingleton(new PayApiUrl("http://127.0.0.1:1"));
        Services.AddSingleton<IHttpClientFactory>(new StubFactory(Json(status, txid, returnUrl, confirmations, logo)));
        Services.AddScoped<ToastService>();
        Services.AddScoped<LiveAnnouncer>();
        AddBunitPersistentComponentState();
    }

    private static string Json(string status, string? txid, string? returnUrl, int confirmations, string? logo) => $$"""
        {"session":{"id":"ses_abc","address":"dgb1qexampleaddress0000000000000000000000","amountSatoshis":1234500000000,"amount":12345,
         "fiatCurrency":null,"fiatAmount":null,"dgbPriceAtCreation":null,"label":"Order 1001","memo":null,
         "status":"{{status}}","createdAt":"2026-11-25T00:00:00Z","expiresAt":"2030-01-01T00:00:00Z",
         "receivedSatoshis":0,"confirmations":{{confirmations}},"paidTxid":{{(txid is null ? "null" : $"\"{txid}\"")}},
         "uri":"digibyte:dgb1qexampleaddress0000000000000000000000?amount=12345","checkoutUrl":"http://x/pay/ses_abc",
         "returnUrl":{{(returnUrl is null ? "null" : $"\"{returnUrl}\"")}},"currency":"DGB","amountCentsDd":null},
         "merchantName":"Demo Store","merchantLogo":{{(logo is null ? "null" : $"\"{logo}\"")}}}
        """;

    [Fact]
    public void A_waiting_checkout_has_the_shared_qr_frame_and_copy_buttons_with_plain_values()
    {
        UseSession("pending");
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(".qr-frame img[alt='Scan to pay']")));

        Assert.NotNull(cut.Find("a.btn-primary[href^='digibyte:']"));
        var copyAddress = cut.Find("button[aria-label='Copy address']");
        var copyAmount = cut.Find("button[aria-label='Copy amount']");
        Assert.NotNull(copyAddress);
        Assert.NotNull(copyAmount);

        // Click() doesn't wait for the handler: if the background "Reconnecting" render holds the
        // dispatcher, the copy runs a moment later, so wait for it rather than assert at once.
        copyAmount.Click();
        cut.WaitForAssertion(() =>
        {
            var call = Assert.Single(JSInterop.Invocations, i => i.Identifier == "digipayClipboard.copy");
            Assert.Equal("12345", call.Arguments[0]); // no separators, no unit
        });

        // "Reconnecting…" once the (unreachable) live connection fails; either is correct here.
        Assert.Contains(cut.Find(".ui-badge").TextContent.Trim(), new[] { "Waiting for payment", "Reconnecting…" });
    }

    [Fact]
    public void The_code_can_be_shown_on_a_phone_without_script()
    {
        UseSession("pending");
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".ui-ways")));
        // The stylesheet reads the switch, so it has to come before the code, beside it, and with a label of its own.
        Assert.NotNull(cut.Find("input#show-code[type=checkbox] ~ .ui-ways-code img[alt='Scan to pay']"));
        Assert.NotNull(cut.Find("label[for=show-code]"));
    }

    [Fact]
    public void The_stores_logo_shows_beside_its_name_when_it_has_one()
    {
        UseSession("pending", logo: "/v1/pay/public/map/pictures/pic_1");
        Services.AddSingleton(new PayApiPublicUrl("https://api.test/"));
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Equal("https://api.test/v1/pay/public/map/pictures/pic_1", cut.Find(".ui-store-logo").GetAttribute("src")));
    }

    [Fact]
    public void Live_updates_are_started_once_the_session_has_loaded()
    {
        // Regression: the page used to try only on its first render, which happens while the
        // session is still loading, so live updates never started. With an unreachable hub the
        // attempt shows up as the Reconnecting state (FR-011) and is announced.
        UseSession("pending");
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Equal("Reconnecting…", cut.Find(".ui-badge").TextContent.Trim()), TimeSpan.FromSeconds(10));
        Assert.Contains("Your payment is still being watched", cut.Markup);
        Assert.NotEmpty(cut.FindAll(".qr-frame")); // still payable: never a final state from a dropped connection
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("confirmed")]
    [InlineData("expired")]
    public void Shopper_pages_never_show_baku(string status)
    {
        UseSession(status, txid: status == "confirmed" ? "ab12" : null);
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".ui-badge")));
        Assert.DoesNotContain("mascot/poses", cut.Markup);
        Assert.DoesNotContain("baku", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_expired_checkout_shows_no_qr_code_or_address_and_offers_the_way_back()
    {
        UseSession("expired", returnUrl: "https://shop.example/cart");
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Contains("This price has expired", cut.Markup));

        Assert.Empty(cut.FindAll(".qr-frame"));
        Assert.DoesNotContain("dgb1qexampleaddress", cut.Markup);
        Assert.NotNull(cut.Find("a.btn-primary[href='https://shop.example/cart']"));
    }

    [Fact]
    public void A_paid_checkout_hides_the_payment_details_and_shows_confirmation_progress()
    {
        UseSession("paid", txid: "ab12cd34", confirmations: 2);
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Contains("Confirming your payment", cut.Markup));

        // Nothing left to pay with: no QR, wallet link, address, amount copy or countdown.
        Assert.Empty(cut.FindAll(".qr-frame"));
        Assert.Empty(cut.FindAll("a[href^='digibyte:']"));
        Assert.Empty(cut.FindAll("button[aria-label='Copy address']"));
        Assert.Empty(cut.FindAll("[data-digipay-expires]"));
        Assert.DoesNotContain("dgb1qexampleaddress", cut.Markup);

        Assert.Contains("2 of 6", cut.Find(".ui-confirm-panel-value").TextContent);
        Assert.Equal(2, cut.FindAll(".ui-confirm-block.is-done").Count);
        Assert.Single(cut.FindAll(".ui-confirm-block.is-mining"));
        Assert.NotNull(cut.Find("button[aria-label='Copy transaction ID']"));
    }

    [Fact]
    public void A_detected_payment_waits_for_its_first_block_without_the_qr_code()
    {
        UseSession("seen");
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Contains("Payment detected", cut.Markup));

        Assert.Empty(cut.FindAll(".qr-frame"));
        Assert.Contains("0 of 6", cut.Find(".ui-confirm-panel-value").TextContent);
        Assert.Contains("Waiting for the first block", cut.Markup);
    }

    [Fact]
    public void A_confirmed_checkout_shows_six_of_six_and_makes_the_receipt_the_main_action()
    {
        UseSession("confirmed", txid: "ab12cd34", confirmations: 6);
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Contains("Payment confirmed", cut.Markup));

        Assert.Contains("6 of 6 confirmations", cut.Find(".ui-terminal-final").TextContent);
        Assert.Equal(6, cut.FindAll(".ui-terminal-final .is-done").Count);
        Assert.NotNull(cut.Find("a.btn-primary[href='/pay/ses_abc/receipt']"));
    }

    [Fact]
    public void With_a_shop_to_return_to_the_shop_is_the_main_action_and_the_receipt_is_secondary()
    {
        UseSession("confirmed", txid: "ab12cd34", returnUrl: "https://shop.example/thanks", confirmations: 6);
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Contains("Payment confirmed", cut.Markup));

        Assert.NotNull(cut.Find("a.btn-primary[href='https://shop.example/thanks']"));
        Assert.NotNull(cut.Find("a.btn-secondary[href='/pay/ses_abc/receipt']"));
    }

    [Fact]
    public void The_auto_return_waits_eight_seconds_and_pauses_on_the_receipt_link()
    {
        UseSession("confirmed", txid: "ab12cd34", returnUrl: "https://shop.example/thanks", confirmations: 6);
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Contains("Payment confirmed", cut.Markup));

        Assert.Equal("8", cut.Find("[data-digipay-return-merchant]").GetAttribute("data-digipay-return-seconds"));
        Assert.True(cut.Find("a[href='/pay/ses_abc/receipt']").HasAttribute("data-digipay-return-pause"));
        Assert.True(cut.Find("a.btn-primary[href='https://shop.example/thanks']").HasAttribute("data-digipay-return-link"));
    }

    [Fact]
    public void The_card_tells_the_embed_script_its_session_and_status()
    {
        UseSession("paid", txid: "ab12cd34", returnUrl: "https://shop.example/thanks", confirmations: 1);
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Contains("Confirming your payment", cut.Markup));

        var card = cut.Find("[data-digipay-status]");
        Assert.Equal("paid", card.GetAttribute("data-digipay-status"));
        Assert.Equal("ses_abc", card.GetAttribute("data-digipay-session"));
        Assert.Equal("https://shop.example/thanks", card.GetAttribute("data-digipay-return-url"));
    }

    [Fact]
    public void A_shop_set_theme_is_carried_into_the_receipt_link()
    {
        UseSession("confirmed", txid: "ab12cd34");
        var nav = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        nav.NavigateTo("/pay/ses_abc?theme=Light");
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Contains("Payment confirmed", cut.Markup));

        Assert.NotNull(cut.Find("a[href='/pay/ses_abc/receipt?theme=light']"));
    }

    [Fact]
    public void The_digibyte_wallet_link_returns_to_this_checkout_with_its_theme()
    {
        UseSession("pending");
        var nav = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        nav.NavigateTo("/pay/ses_abc?theme=Dark&utm=x");
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("a.ui-wallet-web")));

        var href = cut.Find("a.ui-wallet-web").GetAttribute("href")!;
        Assert.Equal("https://dgbwallet.app/pay?return=" + Uri.EscapeDataString("http://localhost/pay/ses_abc?theme=dark")
            + "#digibyte:dgb1qexampleaddress0000000000000000000000?amount=12345", href);
    }

    [Fact]
    public void The_status_uses_no_glyph_icons()
    {
        UseSession("underpaid");
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Contains("Too little was received", cut.Markup));
        foreach (var glyph in new[] { "✓", "⏱", "⊘", "↩", "⚠" })
            Assert.DoesNotContain(glyph, cut.Markup);
    }

    private sealed class StubFactory(string json) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new JsonHandler(json)) { BaseAddress = new Uri("http://pay-api.test") };
    }

    [Fact]
    public async Task An_answer_from_before_a_live_update_does_not_undo_it()
    {
        UseSession("paid", "tx1", confirmations: 3);
        var api = new SlowHandler(Json("paid", "tx1", null, 3, null));
        Services.AddSingleton<IHttpClientFactory>(new SlowFactory(api));
        var cut = Render<Checkout>(p => p.Add(x => x.SessionId, "ses_abc"));
        cut.WaitForAssertion(() => Assert.Contains("3 of 6", cut.Markup));

        // The page reads the payment; before the answer is in, the last confirmation arrives live.
        var gate = api.Hold();
        var reading = (Task)Private("RefreshSessionAsync").Invoke(cut.Instance, null)!;
        await cut.InvokeAsync(() => (Task)Private("OnStatusChanged").Invoke(cut.Instance, [new Checkout.StatusUpdate("ses_abc", "confirmed", 1234500000000, 6, "tx1")])!);
        api.Json = Json("confirmed", "tx1", null, 6, null);
        gate.SetResult();
        await reading;

        Assert.Contains("Payment confirmed", cut.Markup);
    }

    private static System.Reflection.MethodInfo Private(string name) =>
        typeof(Checkout).GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

    private sealed class SlowFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = new Uri("http://api.test") };
    }

    /// <summary>Answers with what was true when it was asked, even when the answer is held back.</summary>
    private sealed class SlowHandler(string json) : HttpMessageHandler
    {
        public string Json { get; set; } = json;
        private TaskCompletionSource? held;
        public TaskCompletionSource Hold() => held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var then = Json;
            if (Interlocked.Exchange(ref held, null) is { } gate) await gate.Task;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(then, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class JsonHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }
}
