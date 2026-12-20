using System.Globalization;
using System.Text.RegularExpressions;

namespace MatPaper.Core.Models;

/// <summary>
/// A number range of the archive numbers (MatPaper's "Nummernkreis"): the letters on the label tell the ranges apart – ASN 17 and RE 17 are two papers –,
/// what it is for, and how many digits a number gets.
/// </summary>
public sealed partial record NumberRange(string Prefix, string Name = "", int Digits = NumberRange.DefaultDigits)
{
    /// <summary>The letters of a number that names none (a metadata file from before there were several ranges).</summary>
    public const string DefaultPrefix = "ASN";

    public const int DefaultDigits = 5;
    public const int MaxDigits = 12;

    /// <summary>What a library has that says nothing else.</summary>
    public static readonly IReadOnlyList<NumberRange> Standard = [new(DefaultPrefix)];

    /// <summary>The letters a range can have: 1 to 8 plain letters (MatPaper's rule; a digit would run into the number).</summary>
    public static bool IsValidPrefix(string? prefix) => prefix is { Length: >= 1 and <= 8 } && prefix.All(char.IsAsciiLetter);

    /// <summary>The range in a list: <c>RE – Rechnungen</c>, just the letters without a name.</summary>
    public string ListText() => Name.Length == 0 ? Prefix : $"{Prefix} – {Name}";

    /// <summary>What the code on the label says (<c>RE00017</c>), also <c>{Asn}</c> in a file name.</summary>
    public string Code(long number) => Prefix + Padded(number);

    /// <summary>The number as a person reads it on a label (<c>RE 00017</c>).</summary>
    public string Readable(long number) => Prefix + " " + Padded(number);

    public bool Is(string? prefix) => Prefix.Equals(prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The range with these letters; without letters the first one, for letters no range has one with the usual digits.</summary>
    public static NumberRange Of(IReadOnlyList<NumberRange> ranges, string? prefix) =>
        string.IsNullOrEmpty(prefix)
            ? ranges.Count > 0 ? ranges[0] : Standard[0]
            : ranges.FirstOrDefault(range => range.Is(prefix)) ?? new NumberRange(prefix);

    /// <summary>The letters and the number of a label somebody types into the search (<c>RE 00017</c>, <c>re17</c>); null for anything else.</summary>
    public static (string Prefix, long Number)? ParseLabel(string text) =>
        LabelText().Match(text) is { Success: true } match && long.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? (match.Groups[1].Value, number)
            : null;

    private string Padded(long number) => number.ToString(CultureInfo.InvariantCulture).PadLeft(Math.Clamp(Digits, 1, MaxDigits), '0');

    [GeneratedRegex(@"^\s*([A-Za-z]{1,8})[\s\-_:]*(\d{1,12})\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex LabelText();
}
