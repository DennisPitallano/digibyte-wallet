using DigiByte.Pay.Api.Services.Map;

namespace DigiByte.Pay.Api.Tests;

/// <summary>The rules for a listing's fields (specs/048 data-model).</summary>
public class MapListingRulesTests
{
    private static readonly HashSet<string> Zones = ["Europe/Berlin"];
    private static readonly MapListingInput Good = new("Cafe", "food", null, null, null, null, null, "DE", "Street 1", 52.5, 13.4, false, false, true);

    private static string? Problem(MapListingInput input, bool complete = true) => MapListingRules.Check(input, Zones, complete).Field;
    private static Dictionary<string, string[]?> Monday(params string[] spans) => new() { ["mon"] = spans };

    [Fact]
    public void A_complete_listing_is_accepted() => Assert.Null(Problem(Good));

    [Theory]
    [InlineData(null)]
    [InlineData("A")]
    [InlineData("  A  ")]
    [InlineData("\u202E\u202E")]
    public void Name_is_needed(string? name) => Assert.Equal("name", Problem(Good with { Name = name }));

    [Fact]
    public void Lengths_are_limited()
    {
        Assert.Null(Problem(Good with { Name = new('n', 60), Description = new('d', 280), Address = new('a', 200), Phone = new('1', 30) }));
        Assert.Equal("name", Problem(Good with { Name = new('n', 61) }));
        Assert.Equal("description", Problem(Good with { Description = new('d', 281) }));
        Assert.Equal("address", Problem(Good with { Address = new('a', 201) }));
        Assert.Equal("phone", Problem(Good with { Phone = new('1', 31) }));
        Assert.Equal("website", Problem(Good with { Website = "https://example.org/" + new string('w', 200) }));
    }

    [Theory]
    [InlineData("food", null)]
    [InlineData("shopping", null)]
    [InlineData("services", null)]
    [InlineData("travel", null)]
    [InlineData("health", null)]
    [InlineData("entertainment", null)]
    [InlineData("other", null)]
    [InlineData("Food", "category")]
    [InlineData("casino", "category")]
    [InlineData(null, "category")]
    public void Category_is_one_of_the_set(string? category, string? problem) => Assert.Equal(problem, Problem(Good with { Category = category }));

    [Theory]
    [InlineData("https://example.org", null)]
    [InlineData("https://bücher.example/shop?a=1", null)]
    [InlineData("", null)]
    [InlineData("http://example.org", "website")]
    [InlineData("example.org", "website")]
    [InlineData("javascript:alert(1)", "website")]
    [InlineData("data:text/html,x", "website")]
    [InlineData("https://paypal.com@evil.example", "website")]
    [InlineData("https://localhost/", "website")]
    [InlineData("https://127.0.0.1/", "website")]
    public void Website_is_an_ordinary_secure_link(string website, string? problem) => Assert.Equal(problem, Problem(Good with { Website = website }));

    [Theory]
    [InlineData("+49 (30) 123-456", null)]
    [InlineData("call me", "phone")]
    [InlineData("()", "phone")]
    [InlineData("123;456", "phone")]
    public void Phone_has_only_digits_and_the_usual_signs(string phone, string? problem) => Assert.Equal(problem, Problem(Good with { Phone = phone }));

    [Fact]
    public void Hours_have_up_to_two_spans_a_day_and_need_a_time_zone()
    {
        string? Hours(Dictionary<string, string[]?> hours, string? zone = "Europe/Berlin") => Problem(Good with { Hours = hours, TimeZone = zone });
        Assert.Null(Hours(Monday("09:00-12:00", "13:00-18:00")));
        Assert.Null(Hours(Monday("18:00-02:00")));
        Assert.Null(Hours(Monday("00:00-00:00")));
        Assert.Null(Hours(Monday("08:00-10:00", "20:00-01:00")));
        Assert.Null(Hours(Monday(), zone: null));
        Assert.Equal("timeZone", Hours(Monday("09:00-12:00"), zone: null));
        Assert.Equal("timeZone", Hours(Monday("09:00-12:00"), zone: "Mars/Base"));
        Assert.Equal("hours", Hours(Monday("09:00-10:00", "11:00-12:00", "13:00-14:00")));
        Assert.Equal("hours", Hours(Monday("09:00-12:00", "11:00-14:00")));
        Assert.Equal("hours", Hours(Monday("18:00-02:00", "19:00-20:00")));
        Assert.Equal("hours", Hours(Monday("9:00-12:00")));
        Assert.Equal("hours", Hours(Monday("24:00-25:00")));
        Assert.Equal("hours", Hours(Monday("09:00-12:00\n")));
        Assert.Equal("hours", Hours(new() { ["monday"] = ["09:00-12:00"] }));
        Assert.Equal("hours", Hours(new() { ["mon"] = [null!] }));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(52.5, null)]
    [InlineData(90.1, 0.0)]
    [InlineData(0.0, -180.1)]
    [InlineData(double.NaN, 0.0)]
    [InlineData(0.0, double.PositiveInfinity)]
    public void A_public_listing_needs_a_point_on_the_globe(double? lat, double? lon) => Assert.Equal("location", Problem(Good with { Lat = lat, Lon = lon }));

    [Theory]
    [InlineData("de", null)]
    [InlineData("DEU", "country")]
    [InlineData("D1", "country")]
    [InlineData(null, "country")]
    public void Country_is_two_letters(string? country, string? problem) => Assert.Equal(problem, Problem(Good with { Country = country }));

    [Fact]
    public void An_exact_listing_needs_its_address_and_an_approximate_one_does_not()
    {
        Assert.Equal("address", Problem(Good with { Address = " " }));
        Assert.Null(Problem(Good with { Address = null, Approximate = true }));
    }

    [Fact]
    public void A_draft_needs_only_a_name_and_category() =>
        Assert.Null(Problem(new("Cafe", "food", null, null, null, null, null, null, null, null, null, false, false, false), complete: false));

    [Fact]
    public void Text_is_kept_as_typed_on_one_line_without_reversing_marks()
    {
        var clean = MapListingRules.Check(Good with { Name = " <b>Café</b>\t& \u202ECo ", Description = "One\r\n\r\ntwo\0 👩‍🍳" }, Zones, true).Clean!;
        Assert.Equal("<b>Café</b> & Co", clean.Name);
        Assert.Equal("One two 👩‍🍳", clean.Description);
    }
}
