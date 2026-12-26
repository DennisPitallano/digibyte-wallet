using DigiByte.Web.Services;

namespace DigiByte.Wallet.Tests;

/// <summary>The one web link outside the wallet that its scanner may offer to open (specs/047 T036, research R10).</summary>
public class DigiPayStoreLinkTests
{
    private const string Pay = "https://pay.dgbwallet.app";

    [Theory]
    [InlineData("https://pay.dgbwallet.app/pay/store/st_Ab-9")]
    [InlineData("HTTPS://PAY.dgbwallet.app/pay/store/st_Ab-9")]
    public void The_official_store_page_is_recognised(string link)
    {
        foreach (var site in new[] { Pay, Pay + "/" })
        {
            Assert.True(DigiPayStoreLink.TryRead(link, site, out var store));
            Assert.Equal(new Uri("https://pay.dgbwallet.app/pay/store/st_Ab-9"), store);
        }
    }

    [Fact]
    public void An_id_may_have_64_characters_and_no_more()
    {
        Assert.True(DigiPayStoreLink.TryRead($"{Pay}/pay/store/{new string('a', 64)}", Pay, out _));
        Assert.False(DigiPayStoreLink.TryRead($"{Pay}/pay/store/{new string('a', 65)}", Pay, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://pay.dgbwallet.app.evil.example/pay/store/a")]
    [InlineData("https://evil.example/pay/store/a")]
    [InlineData("https://pay.dgbwallet.app:8443/pay/store/a")]
    [InlineData("http://pay.dgbwallet.app/pay/store/a")]
    [InlineData("https://user@pay.dgbwallet.app/pay/store/a")]
    [InlineData("https://pay.dgbwallet.app@evil.example/pay/store/a")]
    [InlineData("https://pay.dgbwallet.app\\@evil.example/pay/store/a")]
    [InlineData("https://pay.dgbwallet.app/pay/store/a?x=1")]
    [InlineData("https://pay.dgbwallet.app/pay/store/a#x")]
    [InlineData("https://pay.dgbwallet.app/pay/store/a/b")]
    [InlineData("https://pay.dgbwallet.app/pay/store/a/")]
    [InlineData("https://pay.dgbwallet.app/pay/store/")]
    [InlineData("https://pay.dgbwallet.app/pay/store/..")]
    [InlineData("https://pay.dgbwallet.app/x/../pay/store/a")]
    [InlineData("https://pay.dgbwallet.app/pay/store/a%2Fb")]
    [InlineData("https://pay.dgbwallet.app/pay/store/caf\u00e9")]
    [InlineData("https://pay.dgbwallet.app/pay/store/a b")]
    [InlineData("https://pay.dgbwallet.app/PAY/store/a")]
    [InlineData("https://pay.dgbwallet.app/pay/cs_123")]
    [InlineData("https://pay.dgbwallet.app/merchant")]
    [InlineData("javascript:alert(1)//pay.dgbwallet.app/pay/store/a")]
    public void Anything_else_is_not(string? link) => Assert.False(DigiPayStoreLink.TryRead(link, Pay, out _));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("pay.dgbwallet.app")]
    [InlineData("http://pay.dgbwallet.app")]
    [InlineData("https://pay.dgbwallet.app/sub")]
    public void Without_a_secure_DigiPay_address_nothing_is_recognised(string? site) =>
        Assert.False(DigiPayStoreLink.TryRead($"{(site ?? Pay).TrimEnd('/')}/pay/store/a", site, out _));

    [Fact]
    public void A_local_DigiPay_works_while_developing() =>
        Assert.True(DigiPayStoreLink.TryRead("http://localhost:5010/pay/store/a", "http://localhost:5010", out _));
}
