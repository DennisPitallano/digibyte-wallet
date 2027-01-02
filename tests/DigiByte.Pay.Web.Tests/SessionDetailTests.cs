using System.Net;
using System.Text;
using DigiByte.Pay.Web.Components.Pages;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Pay.Web.Tests;

// The merchant's payment page: amounts in DGB, underpaid next steps, the right explorer, and
// refund/cancel errors inside the dialog in plain words.
public class SessionDetailTests : BunitContext
{
    private string status = "paid";
    private string network = "mainnet";
    private string? txid = "a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2c3d4e5f6a1b2";
    private long received = 100_000_000;
    private HttpStatusCode voidStatus = HttpStatusCode.OK;
    private bool twoStores;
    // specs/034 T047: a DigiDollar payment with its payout details, as the owner's session read returns them.
    private bool ddPaidOut;

    private IRenderedComponent<SessionDetail> RenderPage(string? back = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string?>("localStorage.getItem", "digipay-token").SetResult("dps_test");
        Services.AddLogging();
        Services.AddScoped<ToastService>();
        Services.AddSingleton<IHttpClientFactory>(new Stub(this));
        if (back is not null)
        {
            var nav = Services.GetRequiredService<NavigationManager>();
            nav.NavigateTo(nav.GetUriWithQueryParameter("back", back));
        }
        return Render<SessionDetail>(p => p.Add(x => x.SessionId, "ses_abc"));
    }

    // ----- Inside the dashboard navigation -----

    [Fact]
    public void The_payment_page_shows_the_dashboard_navigation_with_payments_current()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.Contains("Corner Café", cut.Markup));

        Assert.NotNull(cut.Find(".dp-shell .dp-rail"));
        var current = cut.FindAll(".dp-rail a[aria-current='page']");
        Assert.Equal("Payments", Assert.Single(current).TextContent.Trim());
        var bottom = cut.FindAll(".dp-bottom a[aria-current='page']");
        Assert.Equal("Payments", Assert.Single(bottom).TextContent.Trim());
        Assert.Contains("Test Shop", cut.Find(".dp-rail").TextContent);
        // The payment itself sits in the shell's content column.
        Assert.Contains("ses_abc", cut.Find(".dp-main").TextContent);
    }

    [Fact]
    public void With_several_stores_the_navigation_keeps_the_payments_store()
    {
        twoStores = true;
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.Contains("Corner Café", cut.Markup));

        Assert.NotNull(cut.Find(".dp-rail a[href='/merchant/sessions?store=sto_1']"));
        Assert.Equal("sto_1", cut.Find("#store-switch-rail").GetAttribute("data-store-id"));
        Assert.Contains("Corner Café", cut.Find(".dash-topbar-store").TextContent);
    }

    [Fact]
    public void The_back_link_returns_to_the_list_it_came_from()
    {
        var cut = RenderPage(back: "/merchant/sessions?status=paid");
        cut.WaitForAssertion(() => Assert.Contains("Corner Café", cut.Markup));
        Assert.NotNull(cut.Find("a.back-btn[href='/merchant/sessions?status=paid']"));
    }

    [Fact]
    public void A_foreign_back_address_falls_back_to_payments()
    {
        var cut = RenderPage(back: "https://evil.example/merchant");
        cut.WaitForAssertion(() => Assert.Contains("Corner Café", cut.Markup));
        Assert.NotNull(cut.Find("a.back-btn[href='/merchant/sessions']"));
    }

    [Fact]
    public void An_underpaid_payment_says_how_much_is_missing_and_what_to_do()
    {
        status = "underpaid";
        received = 150_000_000;
        txid = null;
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.Contains("0.5 DGB is missing", cut.Markup));

        Assert.Contains("Received 1.5 DGB", cut.Markup);
        Assert.Contains("0.5 DGB short", cut.Markup);
        Assert.DoesNotContain("sats", cut.Markup);
        Assert.DoesNotContain("No actions available", cut.Markup);
        Assert.NotNull(cut.Find("a[href='/merchant/new']"));
    }

    [Fact]
    public void A_mainnet_transaction_links_to_blockchair()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.Contains("Corner Café", cut.Markup));
        var link = cut.Find("a[href^='https://blockchair.com/digibyte/transaction/']");
        Assert.EndsWith(txid!, link.GetAttribute("href"));
        Assert.DoesNotContain("digiexplorer", cut.Markup);
    }

    [Fact]
    public void A_testnet_transaction_has_no_mainnet_explorer_link()
    {
        network = "testnet";
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.Contains("Corner Café", cut.Markup));
        Assert.Empty(cut.FindAll("a[href*='blockchair']"));
    }

    [Fact]
    public void The_confirmed_step_never_shows_the_paid_time()
    {
        status = "confirmed";
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.Contains("Confirmed (6 confirmations)", cut.Markup));
        var confirmed = cut.FindAll("li").Single(li => li.TextContent.Contains("Confirmed (6 confirmations)"));
        Assert.DoesNotContain("2026", confirmed.TextContent);
    }

    [Theory]
    [InlineData("pending", true)]
    [InlineData("confirmed", false)]
    [InlineData("voided", false)]
    public void Only_a_payment_that_can_still_be_paid_says_when_it_expires(string now, bool expires)
    {
        status = now;
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.Contains("Timeline", cut.Markup));
        Assert.Equal(expires, cut.FindAll("li").Any(li => li.TextContent.Contains("Expires ")));
        if (now != "pending") Assert.DoesNotContain("Not yet", cut.Markup);
    }

    [Fact]
    public void Long_codes_wait_under_technical_details()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-technical]")));
        var details = cut.Find("details[data-technical]");
        Assert.False(details.HasAttribute("open"));
        foreach (var code in new[] { "ses_abc", "dgb1qexample", txid! }) Assert.Contains(code, details.TextContent);
        Assert.Contains("2 DGB", cut.Find("[data-amount]").TextContent);
    }

    [Fact]
    public void A_failed_cancel_explains_itself_inside_the_dialog()
    {
        status = "pending";
        txid = null;
        received = 0;
        voidStatus = HttpStatusCode.Conflict;
        var cut = RenderPage();
        // Wait until the page has fully loaded (payment and the menu's account data), so a late re-render
        // can't replace the button between finding and clicking it.
        cut.WaitForAssertion(() =>
        {
            Assert.NotEmpty(cut.FindAll(".dp-rail"));
            Assert.Contains(cut.FindAll("button"), b => b.TextContent.Trim() == "Cancel payment");
        });

        cut.FindAll("button").First(b => b.TextContent.Trim() == "Cancel payment").Click();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".ui-dialog .ui-dialog-actions .btn-danger")));
        cut.Find(".ui-dialog .ui-dialog-actions .btn-danger").Click();

        cut.WaitForAssertion(() => Assert.Contains("may have just been paid", cut.Find(".ui-dialog").TextContent));
        Assert.DoesNotContain("409", cut.Markup);
        Assert.DoesNotContain("cannot be voided", cut.Markup);
    }

    [Fact]
    public void A_DigiDollar_payment_shows_its_DD_amount_and_nothing_about_payouts()
    {
        // specs/035: DD goes straight to the merchant's wallet, so there is no payout to show.
        ddPaidOut = true;
        status = "confirmed";
        received = 1550;
        var cut = RenderPage();

        cut.WaitForAssertion(() => Assert.Contains("12.50 DD", cut.Markup));
        Assert.Empty(cut.FindAll("[data-dd-paid-out]"));
        Assert.Empty(cut.FindAll("[data-dd-extra-refund]"));
        Assert.Empty(cut.FindAll("[data-dd-reversal]"));
        Assert.DoesNotContain("payout", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    // ----- Giving money back -----

    private string? refundOnChain;
    private string? recordedRefund;

    private static AngleSharp.Dom.IElement Press(IRenderedComponent<SessionDetail> cut, string text) => cut.FindAll("button").Last(b => b.TextContent.Trim() == text);

    private IRenderedComponent<SessionDetail> OpenRefund()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => Assert.Contains("Corner Café", cut.Markup));
        Press(cut, "Refund").Click();
        return cut;
    }

    [Fact]
    public void A_refund_is_sent_from_the_merchants_wallet_found_and_recorded()
    {
        refundOnChain = new string('b', 64);
        var cut = OpenRefund();
        Assert.Contains("You send", cut.Markup);
        Assert.Contains("1 DGB", cut.Find("[role=dialog], [role=alertdialog], dialog").TextContent);

        cut.Find("#refund-address").Input("bad");
        Press(cut, "Next").Click();
        cut.WaitForAssertion(() => Assert.Contains("isn't an address this refund can go to", cut.Find("[role=alert]").TextContent));

        cut.Find("#refund-address").Input("dgb1qcustomer");
        Press(cut, "Next").Click();
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-refund-found]")));
        Assert.Equal(refundOnChain, cut.Find("#refund-txid").GetAttribute("value"));

        Press(cut, "Record refund").Click();
        cut.WaitForAssertion(() => Assert.Contains(refundOnChain!, recordedRefund));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#refund-txid")));
    }

    [Fact]
    public void While_the_refund_isnt_there_yet_the_code_to_scan_stays()
    {
        var cut = OpenRefund();
        cut.Find("#refund-address").Input("dgb1qcustomer");
        Press(cut, "Next").Click();

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-refund-looking]")));
        Assert.StartsWith("digibyte:dgb1qcustomer?amount=1&", cut.Find(".refund-send a").GetAttribute("href"));
        Press(cut, "I've sent it").Click();
        Assert.NotNull(cut.Find("#refund-txid"));
    }

    [Fact]
    public void A_refund_that_was_sent_already_is_recorded_straight_away()
    {
        var cut = OpenRefund();
        Press(cut, "I've already sent it").Click();
        Assert.NotNull(cut.Find("#refund-txid"));
        Assert.True(Press(cut, "Record refund").HasAttribute("disabled"));
    }

    private sealed class Stub(SessionDetailTests t) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://pay-api.test") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var method = request.Method.Method;
            if (method == "GET" && path == "/v1/pay/sessions/ses_abc/refund-transaction")
                return Task.FromResult(request.RequestUri.Query.Contains("address=bad")
                    ? new HttpResponseMessage(HttpStatusCode.BadRequest)
                    : Json(t.refundOnChain is null ? """{"txid":null}""" : $$"""{"txid":"{{t.refundOnChain}}"}"""));
            if (method == "POST" && path == "/v1/pay/sessions/ses_abc/refund")
            {
                t.recordedRefund = request.Content!.ReadAsStringAsync(ct).GetAwaiter().GetResult();
                return Task.FromResult(Json("{}"));
            }
            if (method == "GET" && path == "/v1/pay/sessions/ses_abc")
                return Task.FromResult(Json($$"""
                    {"session":{"id":"ses_abc","storeId":"sto_1","address":"dgb1qexample","amountSatoshis":200000000,"amount":2,
                     "fiatCurrency":null,"fiatAmount":null,"label":null,"memo":null,"status":"{{t.status}}",
                     "createdAt":"2026-11-25T10:00:00Z","expiresAt":"2026-11-25T10:30:00Z","seenAt":"2026-11-25T10:01:00Z",
                     "paidAt":"2026-11-25T10:02:00Z","receivedSatoshis":{{t.received}},"confirmations":{{(t.status == "confirmed" ? 6 : 1)}},
                     "paidTxid":{{(t.txid is null ? "null" : $"\"{t.txid}\"")}},"uri":"digibyte:dgb1qexample?amount=2",
                     "checkoutUrl":"http://pay.test/pay/ses_abc"{{(t.ddPaidOut ? ",\"currency\":\"DD\",\"amountCentsDd\":1250" : "")}}},"merchantName":"Test Shop"}
                    """));
            if (method == "GET" && path == "/v1/pay/me/")
                return Task.FromResult(Json($$"""
                    {"id":"mer_1","displayName":"Test Shop","digiIdAddress":null,"stores":[
                     {"id":"sto_1","name":"Corner Café","network":"{{t.network}}"}{{(t.twoStores ? ",{\"id\":\"sto_2\",\"name\":\"Market Stall\",\"network\":\"mainnet\"}" : "")}}]}
                    """));
            if (method == "GET" && path == "/v1/pay/stores/sto_1")
                return Task.FromResult(Json($$"""{"id":"sto_1","name":"Corner Café","network":"{{t.network}}"}"""));
            if (path.StartsWith("/v1/pay/stores/sto_1/webhook-deliveries"))
                return Task.FromResult(Json("[]"));
            if (method == "POST" && path == "/v1/pay/sessions/ses_abc/void")
                return Task.FromResult(new HttpResponseMessage(t.voidStatus)
                {
                    Content = new StringContent("""{"error":"session is paid and cannot be voided"}""", Encoding.UTF8, "application/json"),
                });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
