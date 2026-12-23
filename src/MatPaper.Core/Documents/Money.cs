using System.Globalization;
using System.Text.RegularExpressions;

namespace MatPaper.Core.Documents;

/// <summary>Amounts as people type them and as invoices print them: German (1.234,56) and English (1,234.56) notation, with or without a currency sign.</summary>
internal static partial class Money
{
    /// <summary>
    /// Reads an amount: <c>1.234,56</c>, <c>1234,56</c>, <c>1,234.56</c>, <c>1234.56</c>, <c>-12</c>, <c>12,50 €</c>. The last
    /// separator followed by one or two digits is the decimal separator; a single separator followed by exactly three digits is a thousands
    /// separator (<c>1.234</c> = 1234). Amounts are rounded to cents.
    /// </summary>
    public static bool TryParse(string? input, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        // spaces of every kind (also the no-break and the narrow one) and apostrophes are thousands separators at most
        var text = new string(CurrencySigns().Replace(input, string.Empty).Where(c => !char.IsWhiteSpace(c) && c != '\'').ToArray());
        var negative = false;
        if (text.StartsWith('-') || text.StartsWith('−'))
        {
            negative = true;
            text = text[1..];
        }
        else if (text.EndsWith('-'))
        {
            negative = true;
            text = text[..^1];
        }

        if (text.Length == 0 || !PlainNumber().IsMatch(text))
        {
            return false;
        }

        var lastDot = text.LastIndexOf('.');
        var lastComma = text.LastIndexOf(',');
        var decimalAt = Math.Max(lastDot, lastComma);
        string integer, fraction;
        if (decimalAt < 0)
        {
            integer = text;
            fraction = string.Empty;
        }
        else
        {
            var digitsAfter = text.Length - decimalAt - 1;
            var separator = text[decimalAt];
            var other = separator == '.' ? ',' : '.';
            if (digitsAfter is 1 or 2)
            {
                // 1.234,56 / 1,234.56 / 12,5: the last separator is the decimal one, and it is not used before
                integer = text[..decimalAt];
                fraction = text[(decimalAt + 1)..];
                if (integer.Contains(separator))
                {
                    return false;
                }
            }
            else if (digitsAfter == 3 && !text.Contains(other))
            {
                // 1.234 / 1.234.567 / 1,234: thousands separators only
                integer = text;
                fraction = string.Empty;
            }
            else
            {
                return false;
            }
        }

        // the groups between thousands separators have three digits (the first one up to three)
        var groups = integer.Split('.', ',');
        if (groups.Length > 1 && (groups[0].Length is 0 or > 3 || groups.Skip(1).Any(g => g.Length != 3)))
        {
            return false;
        }

        integer = integer.Replace(".", string.Empty).Replace(",", string.Empty);
        if (integer.Length == 0)
        {
            integer = "0";
        }

        if (!decimal.TryParse(integer + (fraction.Length > 0 ? "." + fraction : string.Empty), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        value = Math.Round(negative ? -parsed : parsed, 2, MidpointRounding.AwayFromZero);
        return true;
    }

    /// <summary>A three-letter currency code in capitals (<c>EUR</c>), or null when <paramref name="input"/> is none.</summary>
    public static string? NormalizeCurrency(string? input)
    {
        var text = input?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text switch
        {
            "€" => "EUR",
            "$" => "USD",
            "£" => "GBP",
            _ => text.Length == 3 && text.All(char.IsAsciiLetter) ? text.ToUpperInvariant() : null,
        };
    }

    [GeneratedRegex(@"€|EUR|USD|CHF|GBP|\$|£", RegexOptions.IgnoreCase)]
    private static partial Regex CurrencySigns();

    [GeneratedRegex(@"^[0-9.,]*[0-9][0-9.,]*$")]
    private static partial Regex PlainNumber();
}
