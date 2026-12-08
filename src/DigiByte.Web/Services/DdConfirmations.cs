namespace DigiByte.Web.Services;

/// <summary>
/// How a confirmed DigiDollar row counts its confirmations: "x / 6 confirmations" until it is settled, then "Confirmed",
/// as the wallet's DGB history does. Hundreds of confirmations tell the user nothing more.
/// </summary>
public static class DdConfirmations
{
    /// <summary>Confirmations after which a transaction reads as settled.</summary>
    public const int Settled = 6;

    /// <summary>The locale key, and its argument when it takes one.</summary>
    public static (string Key, int? Count) For(int confirmations) =>
        confirmations >= Settled ? ("history.confirmed", null) : ("history.confirmations.progress", Math.Max(confirmations, 0));

    public static string Text(LocalizationService l, int confirmations) =>
        For(confirmations) is (var key, { } count) ? l.T(key, count) : l.T(For(confirmations).Key);
}
