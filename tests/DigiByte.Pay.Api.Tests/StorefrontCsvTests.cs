using static DigiByte.Pay.Api.Tests.StorefrontCalls;
using static DigiByte.Pay.Api.Tests.StorefrontTestKit;

namespace DigiByte.Pay.Api.Tests;

/// <summary>A shopper's note is a stranger's text, and the merchant opens the export in a spreadsheet (specs/045).</summary>
public class StorefrontCsvTests
{
    [Theory]
    [InlineData("=HYPERLINK(1)", "'=HYPERLINK(1)")]
    [InlineData("+1+1", "'+1+1")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("Table 4", "Table 4")]
    public async Task A_note_is_never_exported_as_a_formula(string note, string cell)
    {
        using var factory = PageFactory();
        var (client, key, storeId, _) = await XpubStore(factory);
        await NewCheckout(client, storeId, body: new { amount = "10", unit = "USD", note });

        var response = await client.SendAsync(PayFactory.Authed(HttpMethod.Get, "/v1/pay/sessions?format=csv", key));
        var csv = await response.Content.ReadAsStringAsync();

        Assert.EndsWith($",{cell}\r\n", csv);
    }
}
