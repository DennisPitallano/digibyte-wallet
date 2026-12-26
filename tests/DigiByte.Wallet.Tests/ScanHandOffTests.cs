using DigiByte.Crypto.Networks;
using DigiByte.Web.Services;
using NBitcoin;

namespace DigiByte.Wallet.Tests;

/// <summary>
/// What the scan panel does with a value (specs/030-desktop-paste-scan): FR-009, FR-011a, FR-027 and User Story 1,
/// scenario 6. Pasted, typed, picture, camera and screen values all go through these rules.
/// </summary>
public class ScanHandOffTests
{
    private const string App = "https://dgbwallet.app/";
    private static readonly string Address =
        new Key().PubKey.GetAddress(ScriptPubKeyType.Segwit, DigiByteNetwork.Mainnet).ToString();
    private static readonly string Phrase = new Mnemonic(Wordlist.English, WordCount.Twelve).ToString();
    private static readonly string Wif = new Key().GetWif(DigiByteNetwork.Mainnet).ToString();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n ")]
    [InlineData("\"\"")]
    public void Nothing_usable_hands_nothing_over(string? raw)
    {
        Assert.Equal(new HandOffDecision(HandOffOutcome.Nothing, null), ScanHandOff.Decide(raw, true, true, App));
        Assert.Equal(new HandOffDecision(HandOffOutcome.Nothing, null), ScanHandOff.Decide(raw, false, true, App));
    }

    [Fact]
    public void Text_over_the_limit_is_kept_for_correction()
    {
        var raw = new string('a', 8193);

        Assert.Equal(new HandOffDecision(HandOffOutcome.TooLong, raw), ScanHandOff.Decide(raw, true, true, App));
    }

    // ----- The menu -----

    [Fact]
    public void A_recovery_phrase_in_the_menu_is_cleared_not_handed_over()
    {
        var decision = ScanHandOff.Decide("  " + Phrase + "\n", fromMenu: true, keepOpenIfUnknown: true, App);

        Assert.Equal(HandOffOutcome.SecretCleared, decision.Outcome);
        Assert.Null(decision.Value);
    }

    [Fact]
    public void A_private_key_from_the_menu_camera_is_cleared_too()
    {
        Assert.Equal(HandOffOutcome.SecretCleared, ScanHandOff.Decide(Wif, fromMenu: true, keepOpenIfUnknown: false, App).Outcome);
    }

    [Fact]
    public void Text_the_menu_cannot_open_is_kept_in_the_field()
    {
        Assert.Equal(new HandOffDecision(HandOffOutcome.Unknown, "hello world"), ScanHandOff.Decide(" 'hello world' ", true, true, App));
    }

    [Fact]
    public void An_unknown_camera_code_in_the_menu_is_still_handed_to_the_menu_which_reports_it()
    {
        Assert.Equal(new HandOffDecision(HandOffOutcome.HandOver, "hello world"), ScanHandOff.Decide("hello world", true, false, App));
    }

    [Fact]
    public void An_address_in_the_menu_is_handed_over_cleaned()
    {
        Assert.Equal(new HandOffDecision(HandOffOutcome.HandOver, Address), ScanHandOff.Decide($"\"{Address}\"\r\n", true, true, App));
    }

    [Fact]
    public void A_payment_link_in_the_menu_is_handed_over_whole_for_the_menu_to_route()
    {
        var link = $"{App}pay#digibyte:{Address}?amount=2&message=Thanks";

        Assert.Equal(new HandOffDecision(HandOffOutcome.HandOver, link), ScanHandOff.Decide(link, true, true, App));
    }

    // ----- A page's own scan button -----

    [Fact]
    public void A_page_receives_a_private_key_because_the_page_decides()
    {
        // Recover's own scan button exists to take a private key.
        Assert.Equal(new HandOffDecision(HandOffOutcome.HandOver, Wif), ScanHandOff.Decide(Wif, false, true, App));
    }

    [Fact]
    public void A_page_receives_unknown_text_and_checks_it_itself()
    {
        Assert.Equal(new HandOffDecision(HandOffOutcome.HandOver, "hello world"), ScanHandOff.Decide("hello world", false, true, App));
    }

    [Fact]
    public void A_page_receives_a_payment_link_as_its_digibyte_request_without_the_note()
    {
        var decision = ScanHandOff.Decide($"{App}pay#digibyte:{Address}?amount=2&label=Coffee&message=Thanks", false, true, App);

        Assert.Equal(HandOffOutcome.HandOver, decision.Outcome);
        Assert.StartsWith($"digibyte:{Address}?amount=2", decision.Value);
        Assert.DoesNotContain("label", decision.Value);
        Assert.DoesNotContain("message", decision.Value);
    }

    [Fact]
    public void A_look_alike_payment_link_reaches_the_page_unchanged()
    {
        var link = $"https://dgbwallet.app.evil.example/pay#digibyte:{Address}?amount=2";

        Assert.Equal(new HandOffDecision(HandOffOutcome.HandOver, link), ScanHandOff.Decide(link, false, true, App));
    }

    [Fact]
    public void A_payment_links_price_lock_survives_the_hand_over_without_its_note()
    {
        var link = $"{App}pay#digibyte:{Address}?amount=2&label=Coffee&fiat=12.50&currency=EUR&expires=1795000000";

        var decision = ScanHandOff.Decide(link, false, true, App);

        Assert.Equal(HandOffOutcome.HandOver, decision.Outcome);
        Assert.Contains("fiat=12.50", decision.Value);
        Assert.Contains("currency=EUR", decision.Value);
        Assert.Contains("expires=1795000000", decision.Value);
        Assert.DoesNotContain("Coffee", decision.Value);
    }

    // ----- On DigiDollar (spec 039, FR-010): the menu's panel hands a DigiDollar code over instead of refusing it -----

    private static readonly string DdMainnet =
        DigiByte.Crypto.Addresses.DigiDollarAddressValidator.Encode(new Key().PubKey.GetTaprootFullPubKey().ToBytes(), "mainnet");

    [Theory]
    [InlineData("{0}")]
    [InlineData("digidollar:{0}?amount=5")]
    public void On_DigiDollar_a_typed_DigiDollar_code_is_handed_over(string format)
    {
        var raw = string.Format(format, DdMainnet);

        var decision = ScanHandOff.Decide(raw, fromMenu: true, keepOpenIfUnknown: true, App, digiDollarNetwork: "mainnet");

        Assert.Equal(new HandOffDecision(HandOffOutcome.HandOver, raw), decision);
    }

    [Fact]
    public void Off_DigiDollar_a_DigiDollar_code_still_cannot_be_opened()
    {
        Assert.Equal(HandOffOutcome.Unknown, ScanHandOff.Decide(DdMainnet, true, true, App).Outcome);
    }

    [Fact]
    public void On_DigiDollar_an_address_for_another_network_still_cannot_be_opened()
    {
        Assert.Equal(HandOffOutcome.Unknown, ScanHandOff.Decide(DdMainnet, true, true, App, digiDollarNetwork: "testnet").Outcome);
    }

    [Fact]
    public void Off_DigiDollar_the_message_for_an_unknown_code_is_unchanged()
    {
        Assert.Equal(("scan.unknown", (string?)null), ScanHandOff.UnknownMessage("hello", null));
    }

    [Fact]
    public void On_DigiDollar_the_message_for_an_unknown_code_names_DigiDollar()
    {
        Assert.Equal(("scan.unknown_dd", (string?)null), ScanHandOff.UnknownMessage("hello", "mainnet"));
    }

    [Theory]
    [InlineData("{0}")]
    [InlineData("digidollar:{0}?amount=5")]
    public void On_DigiDollar_an_address_for_another_network_says_so(string format)
    {
        Assert.Equal(("scan.dd_other_network", (string?)"testnet"),
            ScanHandOff.UnknownMessage(string.Format(format, DdMainnet), "testnet"));
    }

    // ----- The menu and Send: store links, another network, and NFC tags (spec 047, T037) -----

    private const string Pay = "https://pay.dgbwallet.app";
    private const string Store = Pay + "/pay/store/st_1";
    private static readonly PaymentScan Scan = new(DigiByteNetwork.Mainnet, Pay);
    private static readonly PaymentScan Tag = Scan with { FromTag = true };

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void A_store_link_is_recognised_only_where_the_page_allows_it(bool menu, bool keepOpen)
    {
        foreach (var scan in new[] { Scan, Tag })
            Assert.Equal(new HandOffDecision(HandOffOutcome.StoreLink, Store), ScanHandOff.Decide(Store, menu, keepOpen, App, null, scan));
        Assert.NotEqual(HandOffOutcome.StoreLink, ScanHandOff.Decide(Store, menu, keepOpen, App).Outcome);
        Assert.NotEqual(HandOffOutcome.StoreLink, ScanHandOff.Decide("https://evil.example/pay/store/st_1", menu, keepOpen, App, null, Scan).Outcome);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_secret_on_a_tag_is_never_handed_on(bool menu)
    {
        foreach (var secret in new[] { Phrase, Wif, new string('a', 64) })
            Assert.Equal(new HandOffDecision(HandOffOutcome.SecretCleared, null), ScanHandOff.Decide(secret, menu, true, App, null, Tag));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unknown_text_on_a_tag_is_not_kept(bool menu)
    {
        foreach (var text in new[] { "hello world", "https://example.com/", "digibyte:nonsense" })
            Assert.Equal(new HandOffDecision(HandOffOutcome.Unknown, null), ScanHandOff.Decide(text, menu, true, App, null, Tag));
    }

    [Fact]
    public void A_login_code_on_a_tag_opens_from_the_menu_but_never_fills_in_Send()
    {
        const string login = "digiid://example.com/callback?x=abc123";
        Assert.Equal(new HandOffDecision(HandOffOutcome.HandOver, login), ScanHandOff.Decide(login, true, true, App, null, Tag));
        Assert.Equal(HandOffOutcome.Unknown, ScanHandOff.Decide(login, false, true, App, null, Tag).Outcome);
    }

    [Fact]
    public void A_payment_for_another_network_is_refused_from_every_route()
    {
        var other = new Key().PubKey;
        var testnet = other.GetAddress(ScriptPubKeyType.Segwit, DigiByteNetwork.Testnet).ToString();
        var regtest = other.GetAddress(ScriptPubKeyType.Segwit, DigiByteNetwork.Regtest).ToString();
        var legacy = other.GetAddress(ScriptPubKeyType.Legacy, DigiByteNetwork.Testnet).ToString();

        foreach (var address in new[] { testnet, regtest, legacy })
        foreach (var code in new[] { address, $"digibyte:{address}?amount=2", $"{App}pay#digibyte:{address}?amount=2" })
        foreach (var menu in new[] { true, false })
        foreach (var keepOpen in new[] { true, false })
        {
            Assert.Equal(new HandOffDecision(HandOffOutcome.WrongNetwork, code), ScanHandOff.Decide(code, menu, keepOpen, App, null, Scan));
            Assert.Equal(new HandOffDecision(HandOffOutcome.WrongNetwork, null), ScanHandOff.Decide(code, menu, keepOpen, App, null, Tag));
            Assert.Equal(HandOffOutcome.HandOver, ScanHandOff.Decide(code, menu, keepOpen, App).Outcome); // other pages, as before
        }
        Assert.Equal(HandOffOutcome.HandOver, ScanHandOff.Decide(testnet, true, true, App, null, Scan with { Network = DigiByteNetwork.Testnet }).Outcome);
        Assert.Equal(HandOffOutcome.WrongNetwork, ScanHandOff.Decide(Address, true, true, App, null, Scan with { Network = DigiByteNetwork.Testnet }).Outcome);
    }

    [Fact]
    public void A_personal_tag_decides_exactly_as_the_same_QR_code()
    {
        var link = DigiByte.Wallet.Services.NfcTagLink.TryCreate(new Uri(App), DigiByteNetwork.Mainnet, new(Address, 12.5m, "Tip jar"))!;
        foreach (var menu in new[] { true, false })
        {
            var scanned = ScanHandOff.Decide(link, menu, false, App);
            Assert.Equal(HandOffOutcome.HandOver, scanned.Outcome);
            Assert.Equal(scanned, ScanHandOff.Decide(link, menu, false, App, null, Scan));
            Assert.Equal(scanned, ScanHandOff.Decide(link, menu, true, App, null, Tag));
        }
    }

    [Fact]
    public void Without_a_tag_the_menu_and_Send_treat_everything_else_as_before()
    {
        foreach (var menu in new[] { true, false })
        foreach (var keepOpen in new[] { true, false })
        foreach (var text in new[] { "", "hello world", Phrase, Wif, Address, "digiid://example.com/callback?x=abc123", "https://example.com/" })
            Assert.Equal(ScanHandOff.Decide(text, menu, keepOpen, App), ScanHandOff.Decide(text, menu, keepOpen, App, null, Scan));
    }
}
