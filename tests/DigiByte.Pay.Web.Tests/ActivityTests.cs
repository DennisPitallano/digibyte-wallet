using DigiByte.Pay.Web.Components.Pages;
using DigiByte.Pay.Web.Components.Shared;

namespace DigiByte.Pay.Web.Tests;

// The audit log in sentences, and the shop-first Features page.
public class ActivityTests : BunitContext
{
    [Theory]
    [InlineData("session.refund", "Session", "Refunded session ses_1 (250 DGB)", """{"amountSatoshis":25000000000}""", "You recorded a refund of 250 DGB")]
    [InlineData("session.refund", "Session", "Refunded session ses_1 (0 DGB)", """{"amountSatoshis":0}""", "You recorded a refund")] // DigiDollar
    [InlineData("session.void", "ApiKey", "Voided session ses_1", null, "Your website or a tablet cancelled a payment")]
    [InlineData("session.late_reconciled", "System", null, """{"receivedSatoshis":150000000}""", "A late payment of 1.5 DGB arrived after its time was up")]
    [InlineData("store.update", "Session", "Updated store \"Corner \"Cafe\"\" (name, webhook)", """{"fields":["name","webhook"]}""", "You changed the name and the webhook address of “Corner \"Cafe\"”")]
    [InlineData("store.update", "Session", "Updated store \"Cafe\"", "{\"fields\":[\"na", "You changed the settings of “Cafe”")] // cut off by the API
    [InlineData("key.create", "Session", "Created API key dgp_x (My shop)", """{"prefix":"dgp_x","label":"My shop"}""", "You created the API key “My shop”")]
    [InlineData("key.revoke", "Session", "Revoked API key dgp_x (unlabelled)", """{"prefix":"dgp_x","label":null}""", "You revoked an API key")]
    [InlineData("map.picture", "Session", "Added a logo to the merchant map listing", null, "Added a logo to the merchant map listing")]
    [InlineData("new.thing", "Session", null, null, "new.thing")]
    public void An_entry_reads_as_a_sentence(string action, string actor, string? summary, string? metadata, string expected) =>
        Assert.Equal(expected, ActivityText.For(action, actor, summary, metadata));

    [Fact]
    public void The_features_page_is_sorted_by_what_a_shop_wants()
    {
        var cut = Render<Features>();
        Assert.Equal("true", cut.FindAll("#tour button")[0].GetAttribute("aria-pressed"));
        cut.FindAll("#tour button").Single(b => b.TextContent.Contains("sign in my shop")).Click();
        Assert.Contains("Shoppers scan", cut.Find("#tour-panel").TextContent);

        foreach (var title in new[] { "The customer scans", "It's paid", "It's final", "You ask for" }) // and round again
        {
            cut.Find("#sim button").Click();
            Assert.Contains(title, cut.Find("#sim h3").TextContent);
        }
    }
}
