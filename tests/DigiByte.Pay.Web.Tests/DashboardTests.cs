using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DigiByte.Pay.Web.Components.Pages;
using DigiByte.Pay.Web.Components.Pages.Merchant;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.Pay.Web.Tests;

// The merchant dashboard against a fake Pay API: fiat links are priced at the live rate, lists
// and tiles use the API's totals, the getting-started checklist, and the webhook signing secret.
public class DashboardTests : BunitContext
{
    private readonly FakePayApi api = new();

    public DashboardTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string?>("localStorage.getItem", "digipay-token").SetResult("dps_test");
        Services.AddLogging();
        Services.AddSingleton<IHttpClientFactory>(api);
        Services.AddScoped<ToastService>();
        Services.AddScoped<LiveAnnouncer>();
    }

    private IRenderedComponent<Dashboard> RenderSection(string? section, string? query = null)
    {
        if (query is not null)
        {
            var nav = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
            nav.NavigateTo($"/merchant/{section}{query}");
        }
        return Render<Dashboard>(p => p.Add(x => x.Section, section));
    }

    private static IEnumerable<AngleSharp.Dom.IElement> Buttons(IRenderedComponent<Dashboard> cut, string text) =>
        cut.FindAll("button").Where(b => b.TextContent.Trim() == text);

    // ----- 0. The visitor's address, for the audit log -----

    private void ConnectFrom(string address, string? trustedClientKey)
    {
        Services.AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DigiPay:TrustedClientKey"] = trustedClientKey }).Build());
        Services.AddScoped(_ => VisitorConnectionTests.ConnectedFrom(address));
    }

    [Fact]
    public void A_change_names_the_visitor_and_reading_doesnt()
    {
        ConnectFrom("203.0.113.9", "k1");
        SaveACurrency();

        Assert.Equal(("203.0.113.9", "k1"), api.Visitors["PATCH /v1/pay/stores/sto_1"]);
        Assert.Equal((null, null), api.Visitors["GET /v1/pay/me/"]);
    }

    [Fact]
    public void Without_a_trusted_key_a_change_doesnt_name_the_visitor()
    {
        ConnectFrom("203.0.113.9", null);
        SaveACurrency();

        Assert.Equal((null, null), api.Visitors["PATCH /v1/pay/stores/sto_1"]);
    }

    private void SaveACurrency()
    {
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#store-currency")));
        cut.Find("#store-currency").Click();
        cut.FindAll("#store-currency-picker .ui-picker-row").First(b => b.TextContent.Contains("EUR")).Click();
        cut.WaitForAssertion(() => Assert.NotNull(api.LastPatch));
    }

    // ----- 1. Fiat payment links -----

    [Fact]
    public void A_fiat_link_is_charged_in_dgb_at_the_live_price()
    {
        api.Price = 0.0123m;
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Your currency")));

        Buttons(cut, "Your currency").First().Click();
        cut.WaitForAssertion(() => Assert.Contains("1 DGB = $0.0123 USD", cut.Markup));
        Assert.Contains(api.Requests, r => r.StartsWith("GET /v1/pay/public/price?currency=usd"));

        cut.Find("#np-amount").Input("12.50");
        cut.WaitForAssertion(() => Assert.False(Buttons(cut, "Create payment").Single().HasAttribute("disabled")));
        Buttons(cut, "Create payment").Single().Click();

        cut.WaitForAssertion(() => Assert.NotNull(api.CreatedSession));
        var body = api.CreatedSession!;
        // 12.50 / 0.0123 = 1016.260162601626… rounded to 8 decimals (1 satoshi).
        Assert.Equal(1016.26016260m, body["amount"]!.GetValue<decimal>());
        Assert.Equal(0.0123m, body["dgbPriceAtCreation"]!.GetValue<decimal>());
        Assert.Equal(12.50m, body["fiatAmount"]!.GetValue<decimal>());
        Assert.Equal("USD", body["fiatCurrency"]!.GetValue<string>());
    }

    [Fact]
    public void A_link_can_be_priced_in_any_wallet_currency_from_the_picker()
    {
        api.Price = 1.52m;
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Your currency")));
        Buttons(cut, "Your currency").First().Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#np-currency")));

        cut.Find("#np-currency").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#np-currency-picker")));
        cut.Find("#np-currency-picker input[type=search]").Input("kenya");
        cut.WaitForAssertion(() => Assert.Contains("Kenyan Shilling", cut.Find("#np-currency-picker").TextContent));
        cut.FindAll("#np-currency-picker .ui-picker-row").Single(b => b.TextContent.Contains("KES")).Click();

        cut.WaitForAssertion(() => Assert.Contains(api.Requests, r => r.StartsWith("GET /v1/pay/public/price?currency=kes")));
        Assert.Contains("KES", cut.Find("#np-currency").TextContent);
    }

    [Fact]
    public void Without_a_live_price_a_fiat_link_cant_be_created_and_says_why()
    {
        api.Price = null; // price feed down
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Your currency")));

        Buttons(cut, "Your currency").First().Click();
        cut.WaitForAssertion(() => Assert.Contains("live DGB price isn't available", cut.Markup));
        cut.Find("#np-amount").Input("10");

        Assert.True(Buttons(cut, "Create payment").Single().HasAttribute("disabled"));
        Assert.Null(api.CreatedSession);
    }

    // ----- 1b. The store's default currency -----

    [Fact]
    public void Settings_saves_the_default_currency_from_the_picker()
    {
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.Contains("Not set", cut.Find("#store-currency").TextContent));

        cut.Find("#store-currency").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#store-currency-picker")));
        // DGB is offered alongside the fiat list.
        Assert.Contains(cut.FindAll("#store-currency-picker .ui-picker-row"), b => b.TextContent.Contains("DigiByte (no conversion)"));
        cut.Find("#store-currency-picker input[type=search]").Input("philipp");
        cut.FindAll("#store-currency-picker .ui-picker-row").Single(b => b.TextContent.Contains("PHP")).Click();

        cut.WaitForAssertion(() => Assert.Equal("PHP", api.LastPatch?["defaultCurrency"]?.GetValue<string>()));
        cut.WaitForAssertion(() => Assert.Contains("Philippine Peso", cut.Find("#store-currency").TextContent));
        var toasts = Services.GetRequiredService<ToastService>();
        Assert.Contains(toasts.Items, t => t.Tone == ToastTone.Success && t.Text.Contains("PHP"));

        // Clearing sends an empty string.
        Buttons(cut, "Clear default").Single().Click();
        cut.WaitForAssertion(() => Assert.Equal("", api.LastPatch?["defaultCurrency"]?.GetValue<string>()));
        cut.WaitForAssertion(() => Assert.Contains("Not set", cut.Find("#store-currency").TextContent));
    }

    [Fact]
    public void A_rejected_default_currency_shows_a_plain_error()
    {
        api.PatchError = (HttpStatusCode.BadRequest, """{"error":"defaultCurrency must be DGB or a supported fiat currency code"}""");
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#store-currency")));

        cut.Find("#store-currency").Click();
        cut.FindAll("#store-currency-picker .ui-picker-row").First(b => b.TextContent.Contains("EUR")).Click();

        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll("[role=alert]"), a => a.TextContent.Contains("Choose DGB or one of the listed currencies")));
        Assert.Contains("Not set", cut.Find("#store-currency").TextContent);
    }

    [Fact]
    public void Payment_links_start_in_the_stores_fiat_default()
    {
        api.DefaultCurrency = "EUR";
        api.Price = 0.02m;
        var cut = RenderSection("new");

        cut.WaitForAssertion(() => Assert.Contains("EUR", cut.Find("#np-currency").TextContent));
        Assert.Equal("true", Buttons(cut, "Your currency").Single().GetAttribute("aria-pressed"));
        cut.WaitForAssertion(() => Assert.Contains(api.Requests, r => r.StartsWith("GET /v1/pay/public/price?currency=eur")));

        // The store default is the first suggestion in the link's currency picker.
        cut.Find("#np-currency").Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#np-currency-picker")));
        Assert.Contains("EUR", cut.FindAll("#np-currency-picker .ui-picker-row").First().TextContent);
    }

    [Fact]
    public void Payment_links_start_in_dgb_when_that_is_the_store_default()
    {
        api.DefaultCurrency = "DGB";
        var cut = RenderSection("new");

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#np-amount")));
        Assert.Equal("true", Buttons(cut, "DGB").Single().GetAttribute("aria-pressed"));
        Assert.DoesNotContain(api.Requests, r => r.StartsWith("GET /v1/pay/public/price"));
    }

    // ----- 2. Totals and Load more -----

    [Fact]
    public void The_payments_list_shows_the_api_total_and_loads_more()
    {
        api.Total = 30;
        var cut = RenderSection("sessions");
        cut.WaitForAssertion(() => Assert.Contains("Showing 25 of 30", cut.Markup));
        Assert.Equal(25, cut.FindAll("a.dash-row-link").Count);

        Buttons(cut, "Load more").Single().Click();
        cut.WaitForAssertion(() => Assert.Equal(30, cut.FindAll("a.dash-row-link").Count));
        Assert.Contains(api.Requests, r => r.Contains("skip=25"));
        Assert.Empty(Buttons(cut, "Load more"));
        Assert.Contains("30 payments", cut.Markup);
    }

    [Fact]
    public void Overview_tiles_count_every_payment_not_just_the_first_page()
    {
        api.Total = 130;
        api.StatusTotals["underpaid"] = 2;
        api.StatusTotals["expired"] = 5;
        api.StatusTotals["voided"] = 2;
        var cut = RenderSection(null);
        cut.WaitForAssertion(() => Assert.Contains("130", cut.Markup));

        var underpaid = cut.FindAll("a.dash-stat").Single(a => a.TextContent.Contains("Underpaid"));
        Assert.Contains("2", underpaid.TextContent);
        Assert.Contains("Needs your action", underpaid.TextContent);
        Assert.EndsWith("/merchant/sessions?status=underpaid", underpaid.GetAttribute("href"));
        var expired = cut.FindAll("a.dash-stat").Single(a => a.TextContent.Contains("Closed"));
        Assert.Contains("7", expired.TextContent);
    }

    [Fact]
    public void The_status_filter_in_the_address_reaches_the_api()
    {
        api.Total = 3;
        var cut = RenderSection("sessions", "?status=underpaid");
        cut.WaitForAssertion(() => Assert.Contains(api.Requests, r => r.StartsWith("GET /v1/pay/sessions?take=25") && r.Contains("status=underpaid")));
        var pressed = cut.FindAll(".dash-filter .segmented-item").Single(b => b.GetAttribute("aria-pressed") == "true");
        Assert.Equal("Underpaid", pressed.TextContent.Trim());
    }

    [Theory]
    [InlineData("seen", "Waiting", "pending,seen")] // an API status, as older links have it
    [InlineData("confirmed", "Paid", "paid,confirmed")]
    [InlineData("closed", "Closed", "expired,refunded,voided")]
    public void A_filter_covers_every_status_it_stands_for(string inAddress, string label, string statuses)
    {
        var cut = RenderSection("sessions", $"?status={inAddress}");
        cut.WaitForAssertion(() => Assert.Contains(api.Requests, r => r.Contains("status=" + Uri.EscapeDataString(statuses))));
        Assert.Equal(label, cut.FindAll(".dash-filter .segmented-item").Single(b => b.GetAttribute("aria-pressed") == "true").TextContent.Trim());
        Assert.Equal(5, cut.FindAll(".dash-filter .segmented-item").Count);
    }

    [Fact]
    public void A_search_asks_the_api_and_is_still_there_on_the_way_back_from_a_payment()
    {
        api.Total = 3;
        var cut = RenderSection("sessions");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("a.dash-row-link")));

        cut.Find("#pay-search").Input("  table 4 ");

        var nav = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        cut.WaitForAssertion(() => Assert.EndsWith("/merchant/sessions?q=table%204", nav.Uri), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void A_searched_address_finds_the_same_payments_and_rows_lead_back_to_it()
    {
        api.Total = 2;
        var cut = RenderSection("sessions", "?q=table%204");
        cut.WaitForAssertion(() => Assert.Contains(api.Requests, r => r.StartsWith("GET /v1/pay/sessions?take=25") && r.EndsWith("&q=table%204")));
        Assert.Equal("table 4", cut.Find("#pay-search").GetAttribute("value"));
        cut.WaitForAssertion(() => Assert.EndsWith("?back=" + Uri.EscapeDataString("/merchant/sessions?q=table%204"), cut.Find("a.dash-row-link").GetAttribute("href")));
    }

    [Fact]
    public void Payments_stand_under_their_day_with_what_was_paid_that_day()
    {
        api.Total = 3;
        var cut = RenderSection("sessions");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-day]")));
        Assert.Equal(3, cut.FindAll("[data-day] a.dash-row-link").Count);
        Assert.EndsWith(" DGB paid", cut.FindAll("[data-day-total]")[0].TextContent.Trim());
    }

    [Fact]
    public void A_day_that_goes_on_below_load_more_has_no_total_yet()
    {
        api.Total = 30;
        var cut = RenderSection("sessions");
        cut.WaitForAssertion(() => Assert.Contains("Showing 25 of 30", cut.Markup));
        Assert.Empty(cut.FindAll("[data-day]").Last().QuerySelectorAll("[data-day-total]"));
    }

    // ----- 13. Getting started -----

    [Fact]
    public void A_new_merchant_sees_the_getting_started_checklist()
    {
        api.HasReceive = false;
        api.Total = 0;
        var cut = RenderSection(null);
        cut.WaitForAssertion(() => Assert.Contains("0 of 3 done", cut.Markup));

        Assert.NotNull(cut.Find("a[href='/merchant/settings#receive']"));
        Assert.Contains("Create your first payment", cut.Markup);
        Assert.Contains("Connect your shop or pair a POS tablet", cut.Markup);
        Assert.DoesNotContain("No stores", cut.Markup);
    }

    [Fact]
    public void The_checklist_counts_progress()
    {
        api.HasReceive = true;
        api.Total = 0;
        var cut = RenderSection(null);
        cut.WaitForAssertion(() => Assert.Contains("1 of 3 done", cut.Markup));
    }

    [Fact]
    public void The_checklist_hides_once_every_step_is_done()
    {
        api.HasReceive = true;
        api.Total = 4;
        api.ApiKeys = 1;
        var cut = RenderSection(null);
        cut.WaitForAssertion(() => Assert.Contains("All payments", cut.Markup));
        Assert.DoesNotContain("Get started", cut.Markup);
    }

    [Fact]
    public void The_map_is_a_step_until_the_store_is_on_it_or_the_merchant_says_no()
    {
        api.Total = 4;
        api.ApiKeys = 1;
        api.MapState = "draft";
        var cut = RenderSection(null);
        cut.WaitForAssertion(() => Assert.Contains("3 of 4 done", cut.Markup));
        Assert.Equal("/merchant/map", cut.Find("[data-step-map] a").GetAttribute("href"));

        Buttons(cut, "Not for this store").Single().Click();
        cut.WaitForAssertion(() => Assert.DoesNotContain("Get started", cut.Markup));
        Assert.Contains(JSInterop.Invocations["localStorage.setItem"], i => Equals(i.Arguments[0], "digipay-map-skip:sto_1"));
    }

    [Fact]
    public void A_store_on_the_map_has_nothing_left_to_do()
    {
        api.Total = 4;
        api.ApiKeys = 1;
        api.MapState = "published";
        var cut = RenderSection(null);
        cut.WaitForAssertion(() => Assert.Contains("All payments", cut.Markup));
        cut.WaitForAssertion(() => Assert.Contains(api.Requests, r => r.EndsWith("/map-listing")));
        Assert.DoesNotContain("Get started", cut.Markup);
    }

    [Fact]
    public void A_store_without_payments_sees_its_steps_and_no_rows_of_zeros()
    {
        api.Total = 0;
        var cut = RenderSection(null);
        cut.WaitForAssertion(() => Assert.Contains("Create your first payment", cut.Markup));
        Assert.DoesNotContain("All payments", cut.Markup);
        Assert.Empty(cut.FindAll("section.sales"));
        Assert.DoesNotContain(api.Requests, r => r.Contains("/stats/daily"));
    }

    [Fact]
    public void Underpaid_payments_are_pointed_out()
    {
        api.StatusTotals["underpaid"] = 2;
        var cut = RenderSection(null);
        cut.WaitForAssertion(() => Assert.Contains("2 payments came in short.", cut.Find("[data-underpaid-notice]").TextContent));
        Assert.EndsWith("?status=underpaid", cut.Find("[data-underpaid-notice] a").GetAttribute("href"));
    }

    // ----- A new payment in the merchant's own currency -----

    [Fact]
    public void A_new_payment_starts_in_the_stores_currency_and_is_charged_in_dgb()
    {
        api.DefaultCurrency = "EUR";
        api.Price = 0.02m;
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.Contains("1 DGB = €0.02 EUR", cut.Markup));
        Assert.Equal("Amount (EUR)", cut.Find("label[for=np-amount]").TextContent);
        Assert.True(Buttons(cut, "Create payment").Single().HasAttribute("disabled"));

        cut.Find("#np-amount").Input("12.5");
        cut.WaitForAssertion(() => Assert.Contains("The customer pays 625 DGB", cut.Markup.Replace("<strong class=\"text-slate-900 dark:text-white\">", "")));
        Buttons(cut, "Create payment").Single().Click();

        cut.WaitForAssertion(() => Assert.NotNull(api.CreatedSession));
        var body = api.CreatedSession!;
        Assert.Equal(625m, body["amount"]!.GetValue<decimal>());
        Assert.Equal("EUR", body["fiatCurrency"]!.GetValue<string>());
        Assert.Equal(12.5m, body["fiatAmount"]!.GetValue<decimal>());
        Assert.Equal(0.02m, body["dgbPriceAtCreation"]!.GetValue<decimal>());
        Assert.True(body["buyerChoice"]!.GetValue<bool>());
        cut.WaitForAssertion(() => Assert.Contains("12.50", cut.Find("[data-created-amount]").TextContent));
        Assert.Contains("625 DGB", cut.Find("[data-created]").TextContent);
        // The code takes the form's place; another payment starts empty.
        Assert.Empty(cut.FindAll("#np-amount"));
        Assert.NotNull(cut.Find("img[alt='QR code for the payment page']"));
        Buttons(cut, "Create another").Single().Click();
        Assert.True(string.IsNullOrEmpty(cut.Find("#np-amount").GetAttribute("value")));
    }

    [Fact]
    public void Without_a_price_a_new_payment_can_still_be_made_in_dgb()
    {
        api.DefaultCurrency = "EUR";
        api.Price = null;
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.Contains("live DGB price isn't available", cut.Markup));
        cut.Find("#np-amount").Input("10");
        Assert.True(Buttons(cut, "Create payment").Single().HasAttribute("disabled"));

        Buttons(cut, "DGB").Single().Click();
        // Never converted: what was typed is gone.
        Assert.True(string.IsNullOrEmpty(cut.Find("#np-amount").GetAttribute("value")));
        cut.Find("#np-amount").Input("10");
        Buttons(cut, "Create payment").Single().Click();
        cut.WaitForAssertion(() => Assert.Equal(10m, api.CreatedSession?["amount"]?.GetValue<decimal>()));
        Assert.Null(api.CreatedSession!["fiatCurrency"]);
    }

    // ----- The currency is asked for once -----

    [Fact]
    public void A_store_without_a_currency_starts_in_a_likely_one_and_asks()
    {
        api.Price = 0.01m;
        var cut = RenderSection("new");
        // No browser zone in the test, so nothing to guess from: dollars.
        cut.WaitForAssertion(() => Assert.Contains("US Dollar", cut.Find("[data-first-currency]").TextContent));
        Assert.Equal("Amount (USD)", cut.Find("label[for=np-amount]").TextContent);
        cut.Find("#np-amount").Input("12.5");

        Buttons(cut, "Yes, use USD").Single().Click();

        cut.WaitForAssertion(() => Assert.Equal("USD", api.LastPatch?["defaultCurrency"]?.GetValue<string>()));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-first-currency]")));
        Assert.Equal("12.5", cut.Find("#np-amount").GetAttribute("value")); // answering doesn't undo the typing
    }

    [Fact]
    public void A_store_with_a_currency_isnt_asked()
    {
        api.DefaultCurrency = "DGB";
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.Equal("Amount (DGB)", cut.Find("label[for=np-amount]").TextContent));
        Assert.Empty(cut.FindAll("[data-first-currency]"));
    }

    [Theory]
    [InlineData("Asia/Manila", "PHP")]
    [InlineData("Europe/Amsterdam", "EUR")]
    [InlineData("Asia/Calcutta", "INR")]
    [InlineData("America/Argentina/Cordoba", "ARS")]
    [InlineData("America/Indiana/Knox", "USD")]
    [InlineData("UTC", null)]
    [InlineData("Antarctica/Troll", null)]
    [InlineData(null, null)]
    public void The_first_currency_follows_the_time_zone(string? zone, string? code) =>
        Assert.Equal(code, CurrencyGuess.FromTimeZone(zone));

    [Fact]
    public void Only_currencies_the_wallet_knows_are_suggested() =>
        Assert.All(CurrencyGuess.Currencies, c => Assert.NotNull(DigiByte.Wallet.Models.FiatCurrencies.Find(c)));

    [Fact]
    public void Time_to_pay_is_picked_from_a_list()
    {
        api.DefaultCurrency = "DGB";
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#np-amount")));
        cut.Find("#np-amount").Input("5");
        Assert.Contains("As in Settings (30 minutes)", cut.Find("#np-expiry").TextContent);
        cut.Find("#np-expiry").Change("1440");
        Buttons(cut, "Create payment").Single().Click();
        cut.WaitForAssertion(() => Assert.Equal(86400, api.CreatedSession?["expiresInSeconds"]?.GetValue<int>()));
    }

    [Fact]
    public void Settings_are_in_groups_to_jump_to()
    {
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".dash-jump a")));
        foreach (var link in cut.FindAll(".dash-jump a"))
        {
            var href = link.GetAttribute("href")!;
            Assert.StartsWith("/merchant/settings", href);
            Assert.NotNull(cut.Find("section" + href[href.IndexOf('#')..]));
        }
    }

    // ----- Settings are saved together -----

    [Fact]
    public void Settings_say_what_isnt_saved_and_save_it_at_once()
    {
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.Equal("Corner Café", cut.Find("#store-name").GetAttribute("value")));
        Assert.Empty(cut.FindAll("[data-settings-save]"));

        cut.Find("#store-name").Input("Kape Corner");
        cut.Find("#expiry-input").Input("45");
        cut.Find("#account-name").Input("Ana");
        Assert.Contains("Unsaved changes", cut.Find("[data-settings-save]").TextContent);
        Buttons(cut, "Save changes").Single().Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-settings-save]")));
        Assert.Contains(api.Patches, p => p["name"]?.GetValue<string>() == "Kape Corner");
        Assert.Contains(api.Patches, p => p["defaultSessionExpiryMinutes"]?.GetValue<int>() == 45);
        Assert.Equal("Ana", cut.Find("#account-name").GetAttribute("value"));
        Assert.Contains(Services.GetRequiredService<ToastService>().Items, t => t.Text == "Settings saved.");
    }

    [Fact]
    public void A_setting_that_cant_be_saved_stays_with_its_reason_while_the_others_are_saved()
    {
        api.NameError = (HttpStatusCode.InternalServerError, "{}");
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#store-name")));
        cut.Find("#store-name").Input("Kape Corner");
        cut.Find("#account-name").Input("Ana");
        Buttons(cut, "Save changes").Single().Click();

        cut.WaitForAssertion(() => Assert.Equal("true", cut.Find("#account-name").GetAttribute("aria-invalid")));
        Assert.Equal("Ana", cut.Find("#account-name").GetAttribute("value"));
        Assert.Equal("Kape Corner", cut.Find("#store-name").GetAttribute("value"));
        Assert.NotEmpty(cut.FindAll("[data-settings-save]"));

        Buttons(cut, "Undo").Single().Click();
        Assert.Equal("Test Shop", cut.Find("#account-name").GetAttribute("value"));
        Assert.Empty(cut.FindAll("[data-settings-save]"));
    }

    [Fact]
    public void Settings_arent_sent_with_an_empty_name_or_an_impossible_time()
    {
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#store-name")));
        cut.Find("#store-name").Input(" ");
        cut.Find("#expiry-input").Input("5000");
        Buttons(cut, "Save changes").Single().Click();
        Assert.Contains("Enter a name for the store.", cut.Markup);
        Assert.Contains("Choose 1 to 1440 minutes.", cut.Markup);
        Assert.Empty(api.Patches);
    }

    [Fact]
    public void The_only_store_cant_be_deleted_and_the_list_comes_first()
    {
        var cut = RenderSection("stores");
        cut.WaitForAssertion(() => Assert.Contains("Showing now", cut.Markup));
        Assert.Empty(Buttons(cut, "Delete"));
        Assert.True(cut.Markup.IndexOf("Your stores", StringComparison.Ordinal) < cut.Markup.IndexOf("Add a new store", StringComparison.Ordinal));
    }

    // ----- 14. Grouped menu -----

    [Fact]
    public void The_rail_lists_sections_under_their_groups()
    {
        var cut = RenderSection(null);
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".dp-rail .dash-nav-heading")));

        var headings = cut.FindAll(".dp-rail .dash-nav-heading").Select(h => h.TextContent.Trim()).ToArray();
        Assert.Equal(new[] { "Payments", "Insights", "Developers", "Account" }, headings);
        var payments = cut.Find("#nav-rail-payments + ul");
        Assert.Contains("Payments", payments.TextContent);
        Assert.Contains("POS tablets", payments.TextContent);
        Assert.NotNull(cut.Find(".dp-rail a[href='/merchant/sessions']"));
    }

    // ----- Items on the till -----

    [Fact]
    public void Items_are_added_repriced_and_removed_for_every_tablet()
    {
        api.DefaultCurrency = "EUR";
        var cut = RenderSection("pos");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#item-name")));
        void Submit(string name, string price)
        {
            cut.Find("#item-name").Input(name);
            cut.Find("#item-price").Input(price);
            cut.Find("[data-pos-items] form").Submit();
        }

        Submit("Coffee", "");
        Assert.Contains("Enter a price", cut.Find("[data-pos-items] [role=alert]").TextContent);
        Assert.Null(api.LastPatch);

        Submit("Coffee", "3,50");
        cut.WaitForAssertion(() => Assert.Contains("€3.50", cut.Find("[data-pos-items] ul").TextContent));
        Submit("coffee", "4");
        cut.WaitForAssertion(() => Assert.Contains("€4.00", cut.Find("[data-pos-items] ul").TextContent));
        Assert.Single(cut.FindAll("[data-pos-items] li"));
        Assert.Equal("""{"EUR":[{"name":"coffee","price":4}]}""", api.LastPatch!["posItems"]!.ToJsonString());

        cut.Find("[data-pos-items] li button").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-pos-items] li")));
    }

    [Fact]
    public void On_a_phone_refresh_and_export_wait_behind_one_button()
    {
        var cut = RenderSection("sessions");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-payments-more]")));
        Assert.Empty(cut.FindAll("#payments-more"));
        cut.Find("[data-payments-more]").Click();
        Assert.Equal(["Refresh list", "Download as CSV"], cut.FindAll("#payments-more button").Select(b => b.TextContent.Trim()));
        cut.FindAll("#payments-more button")[0].Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#payments-more")));
    }

    // ----- Connect a website -----

    [Fact]
    public void Connecting_a_website_asks_what_it_is_and_then_shows_the_steps()
    {
        api.WebhookUrl = null;
        api.HasSecret = false;
        var cut = RenderSection("connect");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-use]")));
        Assert.Empty(cut.FindAll("#webhook-url"));

        cut.Find("[data-use=woocommerce]").Click();
        Assert.Equal(["1. Install the plugin", "2. Create a key", "3. Let your website hear about payments", "Signing secret", "4. Try it"],
            cut.FindAll("h2").Select(h => h.TextContent.Trim()).SkipWhile(h => !h.StartsWith("1.")).ToArray());
        Assert.NotNull(cut.Find("#new-key-label"));
        Assert.NotNull(cut.Find("#webhook-url"));

        cut.Find("[data-use=code]").Click();
        Assert.Contains("1. Read how it works", cut.Markup);
    }

    [Fact]
    public void Someone_with_a_key_sees_the_steps_and_their_keys_at_once()
    {
        api.ApiKeys = 1;
        var cut = RenderSection("connect");
        cut.WaitForAssertion(() => Assert.Contains("Your keys", cut.Markup));
        Assert.Equal("true", cut.Find("[data-use=code]").GetAttribute("aria-pressed"));
    }

    [Fact]
    public void Finished_steps_fold_and_a_working_website_says_so()
    {
        api.ApiKeys = 1;
        api.WebhookUrl = "https://shop.example/hook";
        api.HasSecret = true;
        var cut = RenderSection("connect");
        cut.WaitForAssertion(() => Assert.Contains("Next: try it", cut.Find("[data-connect-next]").TextContent));
        Assert.Contains("2. Create a key", Assert.Single(cut.FindAll("[data-done-step] summary")).TextContent);
        Assert.Empty(cut.FindAll("[data-connected]"));

        api.DeliveryOk = true;
        cut.Find("[data-try]").Click();

        cut.WaitForAssertion(() => Assert.Contains("Your website is connected.", cut.Find("[data-connected]").TextContent));
        Assert.Equal(2, cut.FindAll("[data-done-step]").Count);
    }

    [Fact]
    public void A_website_that_refuses_the_test_isnt_called_connected()
    {
        api.ApiKeys = 1;
        api.WebhookUrl = "https://shop.example/hook";
        api.DeliveryOk = false;
        var cut = RenderSection("connect");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-try]")));
        cut.Find("[data-try]").Click();
        cut.WaitForAssertion(() => Assert.Contains("didn't accept the message", cut.Markup));
        Assert.Empty(cut.FindAll("[data-connected]"));
    }

    [Fact]
    public void The_donation_amount_starts_empty()
    {
        var cut = RenderSection("donation");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#don-amount")));
        Assert.True(string.IsNullOrEmpty(cut.Find("#don-amount").GetAttribute("value")));
        Assert.DoesNotContain("amount=", cut.Find("pre").TextContent);
        cut.Find("#don-amount").Input("5");
        Assert.Contains("amount=5", cut.Find("pre").TextContent);
    }

    // ----- 3. Webhook signing secret -----

    [Fact]
    public void The_first_webhook_save_shows_the_signing_secret_once()
    {
        api.WebhookUrl = null;
        api.SecretOnPatch = "s3cret-first";
        var cut = RenderSection("webhook");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#webhook-url")));
        Assert.Contains("Save a webhook address above", cut.Markup);

        cut.Find("#webhook-url").Change("https://shop.example/hook");
        Buttons(cut, "Save").Single().Click();

        cut.WaitForAssertion(() => Assert.Contains("s3cret-first", cut.Find("#webhook-secret").TextContent));
        Assert.Contains("copy it now", cut.Markup);
        Assert.NotNull(cut.Find("button[aria-label='Copy signing secret']"));

        Buttons(cut, "Dismiss").Single().Click();
        Assert.DoesNotContain("s3cret-first", cut.Markup);
    }

    [Fact]
    public void Rotating_asks_first_then_shows_the_new_secret()
    {
        api.WebhookUrl = "https://shop.example/hook";
        api.HasSecret = true;
        var cut = RenderSection("webhook");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Rotate secret")));

        Buttons(cut, "Rotate secret").First().Click();
        cut.WaitForAssertion(() => Assert.Contains("old secret stops working", cut.Markup));
        Assert.DoesNotContain(api.Requests, r => r.Contains("webhook-secret/rotate"));

        // The dialog's confirm button.
        cut.Find(".ui-dialog .ui-dialog-actions .btn-danger").Click();
        cut.WaitForAssertion(() => Assert.Contains("rotated-secret", cut.Markup));
        Assert.Contains(api.Requests, r => r == "POST /v1/pay/stores/sto_1/webhook-secret/rotate");
    }

    // ----- 4. Unpairing a tablet refreshes the tablets -----

    [Fact]
    public void Unpairing_a_tablet_reloads_the_paired_devices()
    {
        api.Devices = 1;
        var cut = RenderSection("pos");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Unpair")));
        var before = api.Requests.Count(r => r == "GET /v1/pay/pos/devices");

        api.Devices = 0;
        Buttons(cut, "Unpair").Single().Click();
        cut.Find(".ui-dialog .ui-dialog-actions .btn-danger").Click();

        cut.WaitForAssertion(() => Assert.Contains("No paired tablets", cut.Markup));
        Assert.True(api.Requests.Count(r => r == "GET /v1/pay/pos/devices") > before);
    }

    // ----- 4b. Pairing codes -----

    [Fact]
    public void A_new_pairing_code_shows_with_copy_and_countdown_then_turns_into_paired()
    {
        var cut = RenderSection("pos");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Get a code")));

        Buttons(cut, "Get a code").Single().Click();

        cut.WaitForAssertion(() => Assert.Equal("ABC234", cut.Find(".dash-pair-code").TextContent.Trim()));
        Assert.NotEmpty(Buttons(cut, "Copy code"));
        Assert.Matches(@"Expires in \d+:\d\d", cut.Find(".dash-pair").TextContent);
        Assert.Contains("Waiting for the tablet", cut.Markup);

        api.Claimed = true; // the tablet types the code in
        cut.WaitForAssertion(() => Assert.Contains("Tablet paired", cut.Markup), TimeSpan.FromSeconds(15));
    }

    [Fact]
    public void Re_pairing_a_tablet_reuses_its_name_and_revokes_the_old_key_once_paired()
    {
        api.Devices = 1;
        var cut = RenderSection("pos");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Re-pair")));

        Buttons(cut, "Re-pair").Single().Click();

        cut.WaitForAssertion(() => Assert.Contains("Re-pair code for POS — Front", cut.Markup));
        Assert.Equal("Front", api.PairingBody!["deviceLabel"]!.GetValue<string>());
        Assert.DoesNotContain(api.Requests, r => r == "DELETE /v1/pay/api-keys/key_pos0");

        api.Claimed = true;
        cut.WaitForAssertion(() => Assert.Contains(api.Requests, r => r == "DELETE /v1/pay/api-keys/key_pos0"), TimeSpan.FromSeconds(15));
        cut.WaitForAssertion(() => Assert.Contains("old key has been revoked", cut.Markup), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void A_tablet_paired_before_store_binding_is_flagged_for_re_pairing()
    {
        api.Devices = 1;
        api.DeviceStoreId = null; // paired before tablets were tied to a store
        var cut = RenderSection("pos");
        cut.WaitForAssertion(() => Assert.Contains("Re-pair it to limit it to", cut.Markup));
    }

    [Fact]
    public void A_store_bound_tablet_is_not_flagged()
    {
        api.Devices = 1;
        var cut = RenderSection("pos");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Unpair")));
        Assert.DoesNotContain("Re-pair it to limit it to", cut.Markup);
    }

    // ----- 5. Donation without a receive address -----

    [Fact]
    public void The_donation_page_explains_a_missing_receive_address_instead_of_loading()
    {
        api.HasReceive = false;
        var cut = RenderSection("donation");
        cut.WaitForAssertion(() => Assert.Contains("Configure where to receive payments", cut.Markup));
        Assert.DoesNotContain("Loading the donation address", cut.Markup);
    }

    [Fact]
    public void The_donation_button_can_show_the_DigiByte_logo()
    {
        var cut = RenderSection("donation");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#don-logo")));
        Assert.DoesNotContain("digibyte-logo.svg", cut.Markup);

        cut.Find("#don-logo").Change("dgb");

        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll("pre"), p => p.TextContent.Contains("data-logo=\"dgb\""))); // widget snippet
        Assert.Contains("digibyte-logo.svg", cut.Markup);                                     // previews + plain snippets
        Assert.Equal(3, cut.FindAll("a img[src$='/digibyte-logo.svg']").Count);
    }

    [Fact]
    public void A_custom_donation_logo_must_be_an_http_link()
    {
        var cut = RenderSection("donation");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#don-logo")));
        cut.Find("#don-logo").Change("custom");

        cut.Find("#don-logo-url").Input("javascript:alert(1)");
        cut.WaitForAssertion(() => Assert.Contains("Use a full https:// image link.", cut.Markup));
        Assert.DoesNotContain("javascript:alert", cut.Markup.Replace("value=\"javascript:alert(1)\"", ""));
        Assert.Empty(cut.FindAll("a img[width='20']"));

        cut.Find("#don-logo-url").Input("https://example.com/logo.png");
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll("a img[src='https://example.com/logo.png']").Count));
        Assert.Contains(cut.FindAll("pre"), p => p.TextContent.Contains("data-logo=\"https://example.com/logo.png\""));
    }

    // ----- 12. Plain errors -----

    [Fact]
    public void Api_errors_are_shown_in_plain_language_not_raw()
    {
        api.CreateError = (HttpStatusCode.BadRequest, """{"error":"store has no receive address or xpub configured — PATCH /v1/pay/stores/{id} first"}""");
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#np-amount")));
        cut.Find("#np-amount").Input("5");
        Buttons(cut, "Create payment").Single().Click();

        cut.WaitForAssertion(() => Assert.Contains("nowhere to receive payments", cut.Markup));
        Assert.DoesNotContain("PATCH", cut.Markup);
    }

    /// <summary>A small in-memory Pay API: one merchant, one store, generated sessions.</summary>
    [Fact]
    public void Overview_shows_the_sales_charts_for_the_active_store_in_the_browsers_zone()
    {
        api.DefaultCurrency = "EUR";
        var cut = RenderSection(null);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("section.sales")));
        // No browser zone in the test: UTC. The store's currency asks for today's rate.
        cut.WaitForAssertion(() => Assert.Contains(api.Requests, r => r == "GET /v1/pay/stores/sto_1/stats/daily?days=30&tz=UTC"));
        cut.WaitForAssertion(() => Assert.Contains(api.Requests, r => r == "GET /v1/pay/public/price?currency=eur"));
    }

    // ----- DigiDollar setting text (specs/033 User Story 5) -----

    [Fact]
    public void With_the_DD_surfaces_off_the_setting_lists_the_API_only_and_says_DD_goes_straight_to_the_wallet()
    {
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#dd-setting-text")));
        var text = cut.Find("#dd-setting-text").TextContent;

        Assert.Contains("only through the DigiPay API", text);
        Assert.Contains("goes straight to your wallet", text);
        Assert.Contains("DigiPay never holds it", text);
        Assert.Contains("1 DD = $1", text);
        Assert.DoesNotContain("payout", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("withdrawn", text);
        Assert.DoesNotContain("POS", text);
        Assert.DoesNotContain("donation", text);
        Assert.DoesNotContain("checkout", text);
    }

    [Fact]
    public void With_the_DD_surfaces_on_the_setting_lists_every_place_DD_is_offered()
    {
        api.DdSurfacesEnabled = true;
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.Contains("POS till", cut.Find("#dd-setting-text").TextContent));
        var text = cut.Find("#dd-setting-text").TextContent;

        foreach (var place in new[] { "POS till", "payment links", "one-off payments", "choice at checkout", "donation page", "the API" })
            Assert.Contains(place, text);
        Assert.Contains("goes straight to your wallet", text);
        Assert.DoesNotContain("payout", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DigiPay holds", text);
    }

    [Theory]
    [InlineData(false, true, "DigiDollar is on. Buyers can pay in DD through the DigiPay API")]
    [InlineData(true, true, "DigiDollar is on. Buyers can pay in DD through the POS till")]
    [InlineData(false, false, "DigiDollar is off. New payments through the DigiPay API")]
    public void Turning_DD_on_or_off_names_the_places(bool surfaces, bool turnOn, string expected)
    {
        api.DdSurfacesEnabled = surfaces;
        api.DigiDollarEnabled = !turnOn;
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#dd-setting-text")));

        cut.Find("section input[type=checkbox].accent-dgb-500").Change(turnOn);

        cut.WaitForAssertion(() => Assert.Contains(expected, cut.Markup));
        Assert.Equal(turnOn, api.LastPatch!["digiDollarEnabled"]!.GetValue<bool>());
    }

    [Fact]
    public void Without_a_DigiDollar_key_the_toggle_is_off_limits_and_says_why()
    {
        // specs/035 FR-004: every DD address comes from the store's own key.
        api.HasDdKey = false;
        api.DigiDollarEnabled = false;
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#dd-key-card")));

        Assert.True(cut.Find("#dd-enabled").HasAttribute("disabled"));
        Assert.Contains("Add your DigiDollar key first", cut.Find("[data-dd-needs-key]").TextContent);
        Assert.NotNull(cut.Find("#dd-key-input"));
    }

    [Fact]
    public void With_a_DigiDollar_key_the_card_shows_it_and_the_toggle_works()
    {
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-dd-key-first]")));

        Assert.Equal("DDfirst1", cut.Find("[data-dd-key-first]").TextContent);
        Assert.False(cut.Find("#dd-enabled").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("[data-dd-needs-key]"));
    }

    [Fact]
    public void While_DigiDollar_cant_be_confirmed_the_store_says_confirmations_may_be_delayed()
    {
        // specs/035 US4 scenario 3.
        api.DigiDollarEnabled = true;
        api.DdDown = true;
        var cut = RenderSection("settings");

        cut.WaitForAssertion(() => Assert.Contains("confirmations may be delayed", cut.Find("[data-dd-delayed]").TextContent));
    }

    [Fact]
    public void The_delay_note_is_hidden_while_DigiDollar_is_available()
    {
        api.DigiDollarEnabled = true;
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#dd-key-card")));

        Assert.Empty(cut.FindAll("[data-dd-delayed]"));
    }

    // ----- DigiDollar links and one-off payments (specs/033 US2) -----

    private void AllowDd()
    {
        api.DdSurfacesEnabled = true;
        api.DigiDollarEnabled = true;
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void The_link_form_offers_DigiDollar_only_when_the_store_can_take_it(bool surfaces, bool ddOn, bool offered)
    {
        api.DdSurfacesEnabled = surfaces;
        api.DigiDollarEnabled = ddOn;
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Your currency")));

        Assert.Equal(offered, Buttons(cut, "DigiDollar").Any());
    }

    [Fact]
    public void A_DigiDollar_link_posts_the_dollars_in_cents_with_no_price_lookup()
    {
        AllowDd();
        api.DefaultCurrency = "DGB";
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "DigiDollar")));
        Buttons(cut, "DigiDollar").Single().Click();

        cut.Find("#np-amount").Input("40");
        cut.WaitForAssertion(() => Assert.False(Buttons(cut, "Create payment").Single().HasAttribute("disabled")));
        Buttons(cut, "Create payment").Single().Click();

        cut.WaitForAssertion(() => Assert.NotNull(api.CreatedSession));
        var body = api.CreatedSession!;
        Assert.Equal("DD", body["currency"]!.GetValue<string>());
        Assert.Equal(4000, body["amountCentsDd"]!.GetValue<long>());
        Assert.False(body.ContainsKey("amount"));
        Assert.DoesNotContain(api.Requests, r => r.StartsWith("GET /v1/pay/public/price"));
    }

    [Fact]
    public void A_DigiDollar_link_outside_the_limits_cannot_be_created()
    {
        AllowDd();
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "DigiDollar")));
        Buttons(cut, "DigiDollar").Single().Click();

        cut.Find("#np-amount").Input("0.50");

        Assert.True(Buttons(cut, "Create payment").Single().HasAttribute("disabled"));
    }

    [Fact]
    public void Switching_a_link_to_DigiDollar_keeps_a_USD_amount_and_clears_any_other()
    {
        AllowDd();
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Your currency")));
        Buttons(cut, "Your currency").First().Click();
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#np-amount")));
        cut.Find("#np-amount").Input("12.5");

        Buttons(cut, "DigiDollar").Single().Click();
        Assert.Equal("12.5", cut.Find("#np-amount").GetAttribute("value"));

        Buttons(cut, "DGB").First().Click();
        cut.Find("#np-amount").Input("300");
        Buttons(cut, "DigiDollar").Single().Click();
        Assert.True(string.IsNullOrEmpty(cut.Find("#np-amount").GetAttribute("value")));
    }

    [Fact]
    public void A_failed_DigiDollar_link_offers_the_same_dollars_in_DGB()
    {
        AllowDd();
        // specs/035: making a DD payment needs no outside service, so it fails only when DD can't be taken (turned off).
        api.CreateError = (HttpStatusCode.BadRequest, """{"error":"digidollar_not_enabled_for_store"}""");
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "DigiDollar")));
        Buttons(cut, "DigiDollar").Single().Click();
        cut.Find("#np-amount").Input("40");
        Buttons(cut, "Create payment").Single().Click();

        cut.WaitForAssertion(() => Assert.Contains("DigiDollar isn't turned on for this store", cut.Markup));
        api.CreateError = null;
        api.Price = 0.01m;
        cut.Find("[data-dd-fallback]").Click();

        cut.WaitForAssertion(() => Assert.NotNull(api.CreatedSession));
        var body = api.CreatedSession!;
        Assert.Equal("USD", body["fiatCurrency"]!.GetValue<string>());
        Assert.Equal(40m, body["fiatAmount"]!.GetValue<decimal>());
        Assert.Equal(4000m, body["amount"]!.GetValue<decimal>());
    }

    [Fact]
    public void A_one_off_payment_can_be_in_DigiDollar()
    {
        AllowDd();
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "DigiDollar")));
        Buttons(cut, "DigiDollar").Single().Click();
        Assert.Contains("US dollars, paid in DD", cut.Find("label[for=np-amount]").TextContent);

        cut.Find("#np-amount").Input("12.50");
        Buttons(cut, "Create payment").Single().Click();

        cut.WaitForAssertion(() => Assert.NotNull(api.CreatedSession));
        Assert.Equal("DD", api.CreatedSession!["currency"]!.GetValue<string>());
        Assert.Equal(1250, api.CreatedSession!["amountCentsDd"]!.GetValue<long>());
    }

    [Fact]
    public void A_saved_DigiDollar_default_opens_the_link_form_on_USD_while_DD_is_off()
    {
        api.DefaultCurrency = "DD";
        api.DdSurfacesEnabled = true;
        api.DigiDollarEnabled = false;
        var cut = RenderSection("new");

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#np-currency")));
        Assert.Contains("USD", cut.Find("#np-currency").TextContent);
        Assert.Empty(Buttons(cut, "DigiDollar"));
    }

    [Fact]
    public void A_DigiDollar_default_opens_the_link_form_on_DD_while_DD_is_on()
    {
        api.DefaultCurrency = "DD";
        AllowDd();
        var cut = RenderSection("new");

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#np-amount")));
    }

    // ----- Buyer choice (specs/033 US3) -----

    [Fact]
    public void Merchants_who_had_DD_on_see_the_buyer_choice_notice_once()
    {
        AllowDd();
        api.DdChoiceNoticePending = true;
        var cut = RenderSection("overview");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-dd-choice-notice]")));

        Buttons(cut, "Got it").Single().Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-dd-choice-notice]")));
        Assert.True(api.NoticeDismissed);
    }

    [Fact]
    public void The_notice_can_turn_buyer_choice_off_for_the_store()
    {
        AllowDd();
        api.DdChoiceNoticePending = true;
        var cut = RenderSection("overview");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Turn off for Corner Café")));

        Buttons(cut, "Turn off for Corner Café").Single().Click();

        cut.WaitForAssertion(() => Assert.True(api.NoticeDismissed));
        Assert.False(api.LastPatch!["buyerChoiceEnabled"]!.GetValue<bool>());
    }

    [Fact]
    public void The_notice_waits_for_the_DD_surfaces_switch()
    {
        api.DigiDollarEnabled = true;
        api.DdChoiceNoticePending = true;
        var cut = RenderSection("overview");
        cut.WaitForAssertion(() => Assert.Contains("Overview", cut.Markup));

        Assert.Empty(cut.FindAll("[data-dd-choice-notice]"));
    }

    [Fact]
    public void The_DigiDollar_setting_has_a_buyer_choice_switch()
    {
        AllowDd();
        var cut = RenderSection("settings");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#buyer-choice")));

        cut.Find("#buyer-choice").Change(false);

        cut.WaitForAssertion(() => Assert.False(api.LastPatch!["buyerChoiceEnabled"]!.GetValue<bool>()));
    }

    [Fact]
    public void A_fiat_link_asks_for_buyer_choice()
    {
        AllowDd();
        api.Price = 0.0123m;
        var cut = RenderSection("new");
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Your currency")));
        Buttons(cut, "Your currency").First().Click();
        cut.WaitForAssertion(() => Assert.Contains("1 DGB = $0.0123 USD", cut.Markup));
        cut.Find("#np-amount").Input("12.50");
        cut.WaitForAssertion(() => Assert.False(Buttons(cut, "Create payment").Single().HasAttribute("disabled")));
        Buttons(cut, "Create payment").Single().Click();

        cut.WaitForAssertion(() => Assert.NotNull(api.CreatedSession));
        Assert.True(api.CreatedSession!["buyerChoice"]!.GetValue<bool>());
    }

    [Fact]
    public void Payments_with_an_extra_payment_are_flagged_for_refund()
    {
        api.ExtraOnRows = true;
        var cut = RenderSection("sessions");

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-extra-flag]")));
        Assert.Contains("Extra DD received, refund the buyer", cut.Find("[data-extra-flag]").TextContent);
    }

    // ----- Deleting a store that still holds DD (specs/034 T060) -----

    private static void DeleteOldKiosk(IRenderedComponent<Dashboard> cut)
    {
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("button").Where(b => b.GetAttribute("aria-label")?.Contains("Old Kiosk") == true || b.TextContent.Trim() == "Delete")));
        var delete = cut.FindAll("button").Where(b => b.TextContent.Trim() == "Delete").Last();
        delete.Click();
        cut.WaitForAssertion(() => Assert.NotEmpty(Buttons(cut, "Delete store")));
        Buttons(cut, "Delete store").Single().Click();
    }

    [Fact]
    public void Deleting_a_store_just_deletes_it_with_no_DigiDollar_to_pay_out_first()
    {
        // specs/035 US5: DigiPay never holds DD, so nothing blocks deleting a store.
        api.TwoStores = true;
        var cut = RenderSection("stores");

        DeleteOldKiosk(cut);

        cut.WaitForAssertion(() => Assert.True(api.StoreDeleted));
        Assert.DoesNotContain("payout", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    // ----- DigiDollar donations (specs/033 US4) -----

    [Fact]
    public void The_donation_tab_offers_DigiDollar_only_where_the_store_can_take_it()
    {
        var cut = RenderSection("donation");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#don-logo")));

        Assert.Empty(cut.FindAll("#don-accept-dd"));
    }

    [Fact]
    public void A_DigiDollar_donation_button_points_at_the_store_and_its_options()
    {
        AllowDd();
        var cut = RenderSection("donation");
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("#don-accept-dd")));

        cut.Find("#don-accept-dd").Change(true);
        cut.WaitForAssertion(() => Assert.Equal("DDdonation0001", cut.Find("#don-dd-address").TextContent.Trim()));
        cut.Find("#don-open-on").Change("DD");
        cut.Find("#don-dd-amount").Input("5");

        cut.WaitForAssertion(() => Assert.Contains(cut.FindAll("pre"), p => p.TextContent.Contains("data-store=\"sto_1\"")));
        var widget = cut.FindAll("pre").First(p => p.TextContent.Contains("data-store"));
        Assert.Contains("data-currency=\"DD\"", widget.TextContent);
        Assert.Contains("data-dd-amount=\"5.00\"", widget.TextContent);
        Assert.Contains("Tip in DGB or DD", widget.TextContent);
        Assert.Contains(cut.FindAll("pre"), p => p.TextContent.Contains("store=sto_1&amp;currency=DD&amp;ddAmount=5.00") || p.TextContent.Contains("store=sto_1&currency=DD&ddAmount=5.00"));
    }

    // ----- Storefront QR (specs/045) -----

    [Fact]
    public void Turning_the_pay_page_on_shows_the_sign_as_ready_at_once()
    {
        api.HasXpub = true;
        var cut = RenderSection("storefront-qr");
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[data-pay-page-off] button")));

        cut.Find("[data-pay-page-off] button").Click();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-pay-page-off]")));
        Assert.True(api.LastPatch!["payPageEnabled"]!.GetValue<bool>());
        Assert.False(cut.Find("[data-print]").HasAttribute("disabled"));
    }

    private sealed class FakePayApi : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Requests { get; } = [];
        /// <summary>The visitor address and key each request carried, by "METHOD path".</summary>
        public System.Collections.Concurrent.ConcurrentDictionary<string, (string? Address, string? Key)> Visitors { get; } = new();
        public bool HasReceive { get; set; } = true;
        public string? WebhookUrl { get; set; }
        public bool HasSecret { get; set; }
        public string? SecretOnPatch { get; set; }
        public string? DefaultCurrency { get; set; }
        public bool DdSurfacesEnabled { get; set; }
        public bool DigiDollarEnabled { get; set; }
        public bool DdChoiceNoticePending { get; set; }
        public bool BuyerChoiceEnabled { get; set; } = true;
        public bool NoticeDismissed { get; private set; }
        public bool TwoStores { get; set; }
        public bool HasDdKey { get; set; } = true;
        public bool DdDown { get; set; }
        /// <summary>Gives every listed payment an extra DD payment (specs/033 FR-025).</summary>
        public bool ExtraOnRows { get; set; }
        /// <summary>DELETE /v1/pay/stores/sto_2 answers 409 dd_held with these (specs/034 T060); null deletes it.</summary>
        public bool StoreDeleted { get; private set; }
        public bool PayPageEnabled { get; private set; }
        public bool HasXpub { get; set; }
        public JsonObject? LastPatch { get; private set; }
        public (HttpStatusCode Status, string Body)? PatchError { get; set; }
        public int Total { get; set; } = 3;
        public Dictionary<string, int> StatusTotals { get; } = new();
        public decimal? Price { get; set; } = 0.01m;
        public int ApiKeys { get; set; }
        private JsonNode? posItems;
        /// <summary>How the store's website answered the last message; null when nothing was sent.</summary>
        public bool? DeliveryOk { get; set; }
        /// <summary>The store's state on the merchant map; null answers 404.</summary>
        public string? MapState { get; set; }
        public (HttpStatusCode Status, string Body)? NameError { get; set; }
        public List<JsonObject> Patches { get; } = [];
        private string name = "Test Shop", storeName = "Corner Café";
        private int? expiry;
        public int Devices { get; set; }
        public bool Claimed;
        public string? DeviceStoreId = "sto_1";
        public JsonObject? PairingBody;
        public JsonObject? CreatedSession { get; private set; }
        public (HttpStatusCode Status, string Body)? CreateError { get; set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("http://pay-api.test") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            var method = request.Method.Method;
            lock (Requests) Requests.Add($"{method} {path}");
            Visitors[$"{method} {path}"] = VisitorConnectionTests.Sent(request);
            var q = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);

            if (method == "GET" && path == "/v1/pay/me/")
                return Json(new { id = "mer_1", displayName = name, digiIdAddress = (string?)null, createdAt = DateTime.UtcNow, stores = !TwoStores ? new[] { Store() } : new[] { Store(), SecondStore() }, ddSurfacesEnabled = DdSurfacesEnabled, ddChoiceNoticePending = DdChoiceNoticePending, ddUnavailableNetworks = DdDown ? new[] { "mainnet" } : Array.Empty<string>() });

            if (method == "GET" && request.RequestUri.AbsolutePath == "/v1/pay/sessions")
            {
                var status = q["status"];
                var take = int.Parse(q["take"] ?? "25", CultureInfo.InvariantCulture);
                var skip = int.Parse(q["skip"] ?? "0", CultureInfo.InvariantCulture);
                var total = status is null ? Total : StatusTotals.GetValueOrDefault(status);
                var rows = Enumerable.Range(skip, Math.Max(0, Math.Min(take, total - skip))).Select(i => ExtraOnRows ? SessionWithExtra($"ses_{i:D4}", status ?? "confirmed") : Session($"ses_{i:D4}", status ?? "confirmed"));
                return Json(new { total, take, skip, sessions = rows });
            }

            if (method == "POST" && path == "/v1/pay/sessions")
            {
                if (CreateError is { } err) return new HttpResponseMessage(err.Status) { Content = new StringContent(err.Body, Encoding.UTF8, "application/json") };
                CreatedSession = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
                return Json(Session("ses_new", "pending"));
            }

            if (method == "GET" && path.StartsWith("/v1/pay/public/price"))
                return Price is decimal p
                    ? Json(new { currency = q["currency"], dgbPrice = p, fetchedAt = DateTime.UtcNow })
                    : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("""{"error":"price unavailable"}""") };

            if (method == "DELETE" && path.StartsWith("/v1/pay/stores/sto_2", StringComparison.Ordinal))
            {
                StoreDeleted = true;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (method == "POST" && path == "/v1/pay/me/notices/dd-choice/dismiss")
            {
                NoticeDismissed = true;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (method == "PATCH" && path == "/v1/pay/me/")
            {
                if (NameError is { } ne) return new HttpResponseMessage(ne.Status) { Content = new StringContent(ne.Body, Encoding.UTF8, "application/json") };
                name = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!["displayName"]!.GetValue<string>();
                return Json(new { ok = true });
            }

            if (method == "GET" && path == "/v1/pay/stores/sto_1/map-listing" && MapState is { } ms)
                return Json(new { state = ms, confirmDue = false });

            if (method == "PATCH" && path == "/v1/pay/stores/sto_1")
            {
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
                LastPatch = body;
                Patches.Add(body);
                if (PatchError is { } pe) return new HttpResponseMessage(pe.Status) { Content = new StringContent(pe.Body, Encoding.UTF8, "application/json") };
                if (body["name"] is JsonNode sn) storeName = sn.GetValue<string>();
                if (body.ContainsKey("defaultSessionExpiryMinutes")) expiry = body["defaultSessionExpiryMinutes"]?.GetValue<int>();
                if (body["posItems"] is JsonNode items) posItems = items.DeepClone();
                if (body.ContainsKey("payPageEnabled")) PayPageEnabled = body["payPageEnabled"]!.GetValue<bool>();
                if (body.ContainsKey("defaultCurrency"))
                {
                    var c = body["defaultCurrency"]?.GetValue<string>();
                    DefaultCurrency = string.IsNullOrEmpty(c) ? null : c.ToUpperInvariant();
                }
                if (body["digiDollarEnabled"] is JsonNode dd) DigiDollarEnabled = dd.GetValue<bool>();
                if (body["buyerChoiceEnabled"] is JsonNode bce) BuyerChoiceEnabled = bce.GetValue<bool>();
                string? secret = null;
                if (body["webhookUrl"] is JsonNode url)
                {
                    WebhookUrl = url.GetValue<string>();
                    if (!HasSecret) { secret = SecretOnPatch; HasSecret = true; }
                }
                var dto = JsonSerializer.SerializeToNode(Store(), JsonSerializerOptions.Web)!.AsObject();
                dto["webhookSecret"] = secret;
                return Json(dto);
            }

            if (method == "POST" && path == "/v1/pay/stores/sto_1/webhook-secret/rotate")
                return Json(new { webhookSecret = "rotated-secret" });

            if (method == "GET" && path.StartsWith("/v1/pay/stores/sto_1/webhook-deliveries"))
                return Json(DeliveryOk is not { } ok ? Array.Empty<object>() : [new { id = "whd_1", storeId = "sto_1", sessionId = "ses_test_1", eventName = "webhook.test",
                    url = WebhookUrl, attempt = 1, statusCode = ok ? 200 : 500, durationMs = 12, createdAt = DateTime.UtcNow, success = ok }]);

            if (method == "POST" && path == "/v1/pay/stores/sto_1/webhook/test")
                return Json(new { ok = true });

            if (method == "GET" && path == "/v1/pay/stores/sto_1/donation-address?currency=DD")
                return Json(new { address = "DDdonation0001", mode = "dd" });

            if (method == "GET" && path == "/v1/pay/stores/sto_1/donation-address")
                return HasReceive ? Json(new { address = "dgb1qdonation", mode = "address" }) : new HttpResponseMessage(HttpStatusCode.BadRequest);

            if (method == "GET" && path == "/v1/pay/api-keys")
                return Json(Enumerable.Range(0, ApiKeys).Select(i => new { id = $"key_{i}", label = "production", prefix = "dgp_x", createdAt = DateTime.UtcNow, lastUsedAt = (DateTime?)null, revokedAt = (DateTime?)null, isRevoked = false }));

            if (method == "POST" && path == "/v1/pay/pos/pairings")
            {
                PairingBody = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!.AsObject();
                var name = PairingBody["deviceLabel"]?.GetValue<string>();
                return Json(new { code = "ABC234", expiresAt = DateTime.UtcNow.AddMinutes(10), storeId = "sto_1", storeName = "Corner Café",
                    deviceLabel = name is null ? "POS device — today" : $"POS — {name}", prefix = "dgp_new" });
            }

            if (method == "GET" && path == "/v1/pay/pos/devices")
            {
                var devices = Enumerable.Range(0, Devices)
                    .Select(i => new { id = $"key_pos{i}", label = "POS — Front", prefix = "dgp_p", createdAt = DateTime.UtcNow, lastUsedAt = (DateTime?)null, storeId = DeviceStoreId })
                    .ToList();
                if (Claimed) devices.Add(new { id = "key_new", label = "POS — Front", prefix = "dgp_new", createdAt = DateTime.UtcNow, lastUsedAt = (DateTime?)null, storeId = (string?)"sto_1" });
                return Json(devices);
            }

            if (method == "DELETE" && path.StartsWith("/v1/pay/api-keys/"))
                return Json(new { ok = true });

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private object Store() => new
        {
            id = "sto_1", merchantId = "mer_1", name = storeName, network = "mainnet", payPageEnabled = PayPageEnabled,
            receiveMode = HasXpub ? "xpub" : HasReceive ? "address" : "unconfigured", hasReceive = HasReceive,
            receivePreview = HasReceive ? "dgb1qreceive" : null,
            webhookUrl = WebhookUrl, hasWebhookSecret = HasSecret,
            defaultSessionExpiryMinutes = expiry, createdAt = DateTime.UtcNow, digiDollarEnabled = DigiDollarEnabled,
            defaultCurrency = DefaultCurrency,
            buyerChoiceEnabled = BuyerChoiceEnabled,
            posItems,
            ddKey = HasDdKey ? new { set = true, network = "mainnet", fingerprint = "a1b2c3d4", firstAddress = "DDfirst1", setAt = DateTime.UtcNow, unpaidRun = 0, unpaidRunWarning = false } : null,
        };

        private static object SecondStore() => new
        {
            id = "sto_2", merchantId = "mer_1", name = "Old Kiosk", network = "mainnet",
            receiveMode = "address", hasReceive = true, receivePreview = "dgb1qold",
            webhookUrl = (string?)null, hasWebhookSecret = false,
            defaultSessionExpiryMinutes = (int?)null, createdAt = DateTime.UtcNow, digiDollarEnabled = true,
            defaultCurrency = (string?)null,
        };

        private static object SessionWithExtra(string id, string status) => new
        {
            id, storeId = "sto_1", address = "dgb1qexample", amountSatoshis = 100_000_000L, amount = 1m,
            fiatCurrency = "USD", fiatAmount = 25m, label = (string?)null, memo = (string?)null,
            status, createdAt = DateTime.UtcNow, expiresAt = DateTime.UtcNow.AddMinutes(30),
            seenAt = (DateTime?)null, paidAt = (DateTime?)null, receivedSatoshis = 100_000_000L, confirmations = 6, paidTxid = (string?)null,
            uri = "digibyte:dgb1qexample?amount=1", checkoutUrl = $"http://pay.test/pay/{id}",
            currency = "DGB", buyerChoice = true, lockedAt = DateTime.UtcNow,
            extra = new { currency = "DD", amount = 500L, txid = "ddextra", seenAt = DateTime.UtcNow },
        };

        private static object Session(string id, string status) => new
        {
            id, storeId = "sto_1", address = "dgb1qexample", amountSatoshis = 100_000_000L, amount = 1m,
            fiatCurrency = (string?)null, fiatAmount = (decimal?)null, label = (string?)null, memo = (string?)null,
            status, createdAt = DateTime.UtcNow, expiresAt = DateTime.UtcNow.AddMinutes(30),
            seenAt = (DateTime?)null, paidAt = (DateTime?)null, receivedSatoshis = 0L, confirmations = 0, paidTxid = (string?)null,
            uri = "digibyte:dgb1qexample?amount=1", checkoutUrl = $"http://pay.test/pay/{id}",
        };

        private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"),
        };
    }
}
