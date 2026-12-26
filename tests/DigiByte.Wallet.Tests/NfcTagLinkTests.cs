using DigiByte.Crypto.Networks;
using DigiByte.Wallet.Services;

namespace DigiByte.Wallet.Tests;

/// <summary>What a personal tag holds and which tag it fits on (specs/047 T023, contracts/tag-content.md).</summary>
public class NfcTagLinkTests
{
    private static readonly Uri Wallet = new("https://dgbwallet.app/");
    private static readonly NBitcoin.Network Mainnet = DigiByteNetwork.Mainnet;
    private static readonly string Address =
        new NBitcoin.Key().PubKey.GetAddress(NBitcoin.ScriptPubKeyType.Segwit, Mainnet).ToString();
    private const string Family = "👨‍👩‍👧‍👦"; // one emoji to a person, 11 UTF-16 units

    private static string? Link(decimal? amount = null, string? name = null, Uri? site = null, NBitcoin.Network? network = null) =>
        NfcTagLink.TryCreate(site ?? Wallet, network ?? Mainnet, new NfcTag(Address, amount, name));

    [Theory]
    [InlineData(null, null)]
    [InlineData("0.00000001", null)]
    [InlineData("12.5", "Tips & café ☕ #1")]
    [InlineData("20999999999.99999999", "🙂")]
    public void ALink_ReadsBackOnItsNetworkOnly_WithNothingElseInIt(string? amount, string? name)
    {
        decimal? dgb = amount is null ? null : decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        var link = Link(dgb, name)!;

        Assert.StartsWith("https://dgbwallet.app/pay#digibyte:" + Address, link);
        Assert.True(PaymentLink.TryRead(link, Wallet, Mainnet, out var read));
        Assert.Equal(new PaymentLinkData(Address, dgb, name, null), read);
        Assert.False(PaymentLink.TryRead(link, Wallet, DigiByteNetwork.Testnet, out _));
        foreach (var never in new[] { "message=", "return", "fiat", "exp" })
            Assert.DoesNotContain(never, link[(link.IndexOf('?') < 0 ? link.Length : link.IndexOf('?'))..].Split("label=")[0]);
        Assert.Null(Link(dgb, name, network: DigiByteNetwork.Testnet));
    }

    [Theory]
    [InlineData("http://dgbwallet.app/", false)]
    [InlineData("http://localhost.example.com/", false)]
    [InlineData("http://127.0.0.1:5257/", false)]
    [InlineData("http://localhost:5257/", true)]
    public void OnlyASecureSite_OrThisComputer_MakesALink(string site, bool made) =>
        Assert.Equal(made, Link(site: new Uri(site)) is not null);

    [Theory]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("0.000000001", false)]
    [InlineData("21000000000", false)]
    [InlineData("0.00000001", true)]
    [InlineData("20999999999.99999999", true)]
    public void Amounts_FollowTheLinksLimits(string text, bool ok)
    {
        var amount = decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(ok, NfcTagLink.IsValidAmount(amount));
        Assert.Equal(ok, Link(amount) is not null);
    }

    [Fact]
    public void Names_AreTrimmed_AndControlCharactersRemoved()
    {
        Assert.Equal("Tip jar", NfcTagLink.CleanName("  Tip\n jar\t "));
        Assert.Null(NfcTagLink.CleanName(" \r\n "));
        Assert.Null(NfcTagLink.CleanName(null));
    }

    [Fact]
    public void Names_HaveBothLimits()
    {
        Assert.True(NfcTagLink.IsValidName(null));
        Assert.True(NfcTagLink.IsValidName(new string('a', 60)));
        Assert.False(NfcTagLink.IsValidName(new string('a', 61)));
        Assert.True(NfcTagLink.IsValidName(string.Concat(Enumerable.Repeat("🙂", 60))));
        Assert.Equal(60, NfcTagLink.NameLength(string.Concat(Enumerable.Repeat("🙂", 60))));

        var atLimit = string.Concat(Enumerable.Repeat(Family, 23)) + "abc"; // 23 × 11 + 3 = 256
        Assert.Equal(256, atLimit.Length);
        Assert.True(NfcTagLink.IsValidName(atLimit));
        Assert.True(PaymentLink.TryRead(Link(null, atLimit), Wallet, Mainnet, out var read));
        Assert.Equal(atLimit, read!.Label);
        Assert.False(NfcTagLink.IsValidName(atLimit + "d"));
        Assert.Null(Link(null, atLimit + "d"));
    }

    [Fact]
    public void HalfAnEmoji_IsRefused() => Assert.Null(Link(null, "a\ud83d"));

    [Fact]
    public void TheSmallestTagThatFits_IsNamed()
    {
        string Of(int bytes) => "https://" + new string('a', bytes);
        Assert.Equal("NTAG213", NfcTagSize.SmallestFor(Link(12.5m)!));
        Assert.Equal("NTAG215", NfcTagSize.SmallestFor(Link(12.5m, new string('a', 60))!));
        Assert.Equal("NTAG216", NfcTagSize.SmallestFor(Link(12.5m, string.Concat(Enumerable.Repeat("🙂", 60)))!));
        Assert.Null(NfcTagSize.SmallestFor(Link(12.5m, string.Concat(Enumerable.Repeat(Family, 23)))!));

        // On the edges: 8 bytes around a short link, 13 around one over 254 bytes ("https://" itself takes one).
        Assert.Equal(144, NfcTagSize.BytesFor(Of(136)));
        Assert.Equal(("NTAG213", "NTAG215"), (NfcTagSize.SmallestFor(Of(136)), NfcTagSize.SmallestFor(Of(137))));
        Assert.Equal(("NTAG215", "NTAG216"), (NfcTagSize.SmallestFor(Of(491)), NfcTagSize.SmallestFor(Of(492))));
        Assert.Equal(("NTAG216", (string?)null), (NfcTagSize.SmallestFor(Of(875)), NfcTagSize.SmallestFor(Of(876))));
    }
}
