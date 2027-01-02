using DigiByte.Pay.Web.Components.Shared.Ui;

namespace DigiByte.Pay.Web.Tests;

public class DgbTests
{
    [Theory]
    [InlineData("1222.82608696", "≈ 1,222.83 DGB")]
    [InlineData("12.5", "12.5 DGB")]
    [InlineData("3", "3 DGB")]
    [InlineData("0.01842", "≈ 0.0184 DGB")]
    [InlineData("0.00012345", "0.00012345 DGB")]
    [InlineData("0", "0 DGB")]
    public void Amounts_are_short_and_say_when_digits_were_left_out(string dgb, string text) =>
        Assert.Equal(text, Dgb.Text(decimal.Parse(dgb, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("EUR", "€3.50")]
    [InlineData("USD", "$3.50")]
    [InlineData("KWD", "KWD 3.500")]
    [InlineData("SEK", "kr 3.50 SEK")]
    public void The_code_is_only_added_to_a_symbol_that_others_use_too(string code, string text) =>
        Assert.Equal(text, Fiat.FormatWithCode(3.5m, code));
}
