namespace DigiByte.Web.Services;

/// <summary>
/// A Baku message's words in the wallet language. A catalog message is looked up by its locale keys; a runtime message
/// (a seasonal note) is registered already translated, so its own text is used as is.
/// </summary>
public static class BakuText
{
    public static string TitleOf(this LocalizationService l, BakuMessage message) =>
        BakuCatalog.Find(message.Id) is null ? message.Title : l.T(BakuCatalog.TitleKey(message.Id));

    public static string BodyOf(this LocalizationService l, BakuMessage message) =>
        BakuCatalog.Find(message.Id) is null ? message.Body : l.T(BakuCatalog.BodyKey(message.Id));
}
