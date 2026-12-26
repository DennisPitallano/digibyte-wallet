namespace DigiByte.Web.Services;

/// <summary>
/// A store's pay page on the official DigiPay site, <c>{MerchantDashboardUrl}/pay/store/{id}</c> (specs/047, research R10).
/// The only web link to another site the scanner offers to open, so the text must match exactly: anything a browser
/// would first have to tidy up is refused.
/// </summary>
public static class DigiPayStoreLink
{
    private const string Path = "/pay/store/";
    private const int MaxIdLength = 64;

    /// <param name="text">The scanned text.</param>
    /// <param name="digiPayUrl">The wallet's <c>MerchantDashboardUrl</c> setting.</param>
    /// <param name="store">The link, rebuilt from the setting and the store's id.</param>
    public static bool TryRead(string? text, string? digiPayUrl, out Uri store)
    {
        store = null!;
        if (text is null || !Uri.TryCreate(digiPayUrl, UriKind.Absolute, out var site) || site.PathAndQuery != "/") return false;
        if (site.Scheme != Uri.UriSchemeHttps && !(site.Scheme == Uri.UriSchemeHttp && site.Host == "localhost")) return false;

        // Scheme and host in any case, then the exact path, then nothing but the id.
        var origin = site.GetLeftPart(UriPartial.Authority);
        if (!text.StartsWith(origin, StringComparison.OrdinalIgnoreCase)
            || !text.AsSpan(origin.Length).StartsWith(Path, StringComparison.Ordinal)) return false;
        var id = text[(origin.Length + Path.Length)..];
        if (id.Length is 0 or > MaxIdLength || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) return false;

        store = new Uri(origin + Path + id);
        return true;
    }
}
