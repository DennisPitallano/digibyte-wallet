using System.Globalization;

namespace DigiByte.Pay.Web.Components.Shared.Ui;

/// <summary>
/// DGB amounts for reading at a glance. Where somebody pays, refunds, copies or exports an amount, the exact one is shown
/// instead.
/// </summary>
public static class Dgb
{
    /// <summary>"1,222.83", "0.0184": two decimals from 1 DGB up, four from a hundredth, every digit below that.</summary>
    public static string Short(decimal dgb) => Math.Abs(dgb) switch
    {
        >= 1m => dgb.ToString("#,0.##", CultureInfo.InvariantCulture),
        >= 0.01m => dgb.ToString("0.####", CultureInfo.InvariantCulture),
        _ => dgb.ToString("0.########", CultureInfo.InvariantCulture),
    };

    /// <summary>"12.5 DGB", or "≈ 1,222.83 DGB" when digits were left out.</summary>
    public static string Text(decimal dgb)
    {
        var text = Short(dgb);
        return $"{(decimal.Parse(text, NumberStyles.Number, CultureInfo.InvariantCulture) == dgb ? "" : "≈ ")}{text} DGB";
    }

    public static string Text(long satoshis) => Text(satoshis / 100_000_000m);

    /// <summary>"1,222.82608696 DGB", every digit.</summary>
    public static string Exact(decimal dgb) => dgb.ToString("#,0.########", CultureInfo.InvariantCulture) + " DGB";
}
