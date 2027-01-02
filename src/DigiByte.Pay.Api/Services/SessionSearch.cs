using System.Globalization;
using System.Linq.Expressions;
using DigiByte.Pay.Api.Data;

namespace DigiByte.Pay.Api.Services;

/// <summary>
/// The search in a merchant's payments: part of a label, memo, shopper's note, reference or address, a whole transaction id, or an
/// amount exactly as it was asked for, in DGB, DigiDollar or the currency it was priced in.
/// </summary>
public static class SessionSearch
{
    public const int MaxLength = 100;

    /// <summary>Null when there is nothing to search for.</summary>
    public static Expression<Func<PaySession, bool>>? For(string? q)
    {
        var text = q?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > MaxLength) text = text[..MaxLength];
        var lower = text.ToLowerInvariant();
        Expression<Func<PaySession, bool>> words = s =>
            (s.Label != null && s.Label.ToLower().Contains(lower))
            || (s.Memo != null && s.Memo.ToLower().Contains(lower))
            || (s.ShopperNote != null && s.ShopperNote.ToLower().Contains(lower))
            || s.Id.ToLower().Contains(lower)
            || s.Address.ToLower().Contains(lower)
            || s.PaidTxid == lower;
        if (AmountIn(text) is not { } amount) return words;

        // Negative when it can't be an amount of that kind, so that it matches nothing.
        var satoshis = Whole(amount, 100_000_000m);
        var cents = Whole(amount, 100m);
        Expression<Func<PaySession, bool>> amounts = s =>
            (s.Currency != "DD" && s.AmountSatoshis == satoshis) || (s.Currency == "DD" && s.AmountCentsDd == cents) || s.FiatAmount == amount;
        return Expression.Lambda<Func<PaySession, bool>>(
            Expression.OrElse(words.Body, new Swap(amounts.Parameters[0], words.Parameters[0]).Visit(amounts.Body)), words.Parameters);
    }

    /// <summary>"12.50", "$12.50", "1,250 DGB" or "12.5 usd" as a number; null for anything else.</summary>
    private static decimal? AmountIn(string text)
    {
        static bool IsUnit(char c) => char.IsLetter(c) || char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) == UnicodeCategory.CurrencySymbol;
        var number = string.Concat(string.Concat(text.SkipWhile(IsUnit)).Reverse().SkipWhile(IsUnit).Reverse());
        return decimal.TryParse(number, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var amount)
            && amount is > 0 and < 100_000_000_000m ? amount : null;
    }

    private static long Whole(decimal amount, decimal units)
    {
        var scaled = amount * units;
        return scaled <= long.MaxValue && decimal.Truncate(scaled) == scaled ? (long)scaled : -1;
    }

    private sealed class Swap(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}
