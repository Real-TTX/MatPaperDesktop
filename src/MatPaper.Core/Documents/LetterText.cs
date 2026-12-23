using System.Text;
using System.Text.RegularExpressions;

namespace MatPaper.Core.Documents;

/// <summary>
/// A document the way <see cref="InvoiceAmountReader"/> looks at it: its lines (blank ones left out) and the words of every line. Every word also comes folded
/// (<see cref="Fold"/>), so that the usual mistakes of a text recognition do not hide a label: "Rcchnungsbctrag" is still "Rechnungsbetrag".
/// </summary>
internal sealed partial class LetterText
{
    internal readonly record struct Word(string Text, string Fold, int Start)
    {
        public int End => Start + Text.Length;
        public bool IsNumber => Text.All(char.IsDigit);
    }

    internal sealed record Line(int Index, string Text, IReadOnlyList<Word> Words);

    public LetterText(string? text, int maxLength)
    {
        var source = text ?? string.Empty;
        if (source.Length > maxLength)
        {
            source = source[..maxLength];
        }

        var lines = new List<Line>();
        foreach (var raw in source.Split('\n', '\f'))
        {
            foreach (var line in AroundSalutation(OddSpaces().Replace(raw, " ").Trim()).Where(l => l.Length > 0))
            {
                lines.Add(new Line(lines.Count, line, WordsOf(line)));
            }
        }

        Lines = lines;
    }

    public IReadOnlyList<Line> Lines { get; }

    public static IReadOnlyList<Word> WordsOf(string line)
    {
        var words = new List<Word>();
        foreach (Match match in WordPattern().Matches(line))
        {
            words.Add(new Word(match.Value, Fold(match.Value), match.Index));
        }

        return words;
    }

    /// <summary>
    /// The word with everything a text recognition mixes up made equal: l, I, 1 and j; O and 0; e and c; n and u; h, b, 8 and ß; t and f; g and q; m and rn; and
    /// no umlauts. A word of up to four letters only loses its case and its umlauts: too many short words would become the same.
    /// </summary>
    public static string Fold(string word)
    {
        var lower = word.ToLowerInvariant();
        var isShort = lower.Length < 5;
        var folded = new StringBuilder(lower.Length);
        for (var i = 0; i < lower.Length; i++)
        {
            var c = lower[i] switch { 'ä' => 'a', 'ö' => 'o', 'ü' => 'u', 'é' or 'è' => 'e', var other => other };
            if (isShort)
            {
                folded.Append(c);
                continue;
            }

            if (c == 'r' && i + 1 < lower.Length && lower[i + 1] == 'n')
            {
                folded.Append('m');
                i++;
                continue;
            }

            folded.Append(c switch
            {
                'l' or '1' or 'j' or 'í' => 'i',
                '0' => 'o',
                'c' => 'e',
                'u' => 'n',
                'b' or '8' or 'ß' => 'h',
                'f' => 't',
                'q' => 'g',
                '5' => 's',
                _ => c,
            });
        }

        return folded.ToString();
    }

    /// <summary>The digits a text recognition read as letters made digits again (l4.O3.2O26), or null when something else is in it or most of it are letters.</summary>
    public static string? Digits(string value)
    {
        var real = 0;
        var digits = new char[value.Length];
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsAsciiDigit(c))
            {
                real++;
                digits[i] = c;
                continue;
            }

            digits[i] = c switch
            {
                'O' or 'o' or 'Q' => '0',
                'l' or 'I' or '|' or 'i' => '1',
                'S' or 's' => '5',
                'B' => '8',
                'Z' or 'z' => '2',
                _ => '?',
            };
            if (digits[i] == '?')
            {
                return null;
            }
        }

        return real * 2 >= value.Length ? new string(digits) : null;
    }

    /// <summary>One line, single spaces, at most <paramref name="max"/> characters, cut between words.</summary>
    public static string Shorten(string value, int max)
    {
        var text = OddSpaces().Replace(value, " ");
        text = ManySpaces().Replace(text, " ").Trim();
        if (text.Length <= max)
        {
            return text;
        }

        var cut = text.LastIndexOf(' ', max);
        return text[..(cut > max / 2 ? cut : max)].TrimEnd(' ', ',', ';', ':', '-', '–', '/', '(', '·');
    }

    public static HashSet<string> Folded(params string[] words) => words.Select(Fold).ToHashSet(StringComparer.Ordinal);

    // A poor scan reads the subject, the salutation and the first sentence into one line: they are lines of their own again.
    private static IEnumerable<string> AroundSalutation(string line)
    {
        var match = SalutationInLine().Match(line);
        return match.Success ? [line[..match.Index].TrimEnd(), match.Value.TrimEnd(), line[(match.Index + match.Length)..].TrimStart()] : [line];
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordPattern();

    // "Sehr geehrte Kundin, sehr geehrter Kunde," with the letters a scan mixes up, or "Guten Tag," as the end of what is said before it
    [GeneratedRegex(@"\b(?:S[ecbhr]{2,3}\s+)?[gq][ec]{2}[hbn]r[tfl][ec]\p{L}?\b[^,.]*,?(?:\s*s[ecbhr]{2,3}\s+[gq][ec]{2}[hbn]r[tfl][ec]\p{L}?\b[^,.]*,?)?|\bG[un][tf][ec][nu] T[ao][gq](?:,|$)")]
    private static partial Regex SalutationInLine();

    [GeneratedRegex(@"[\t\r\u00A0\u2007\u202F]")]
    private static partial Regex OddSpaces();

    [GeneratedRegex(@"\s+")]
    private static partial Regex ManySpaces();
}

/// <summary>
/// Labels and names of one or more words with what they mean, found in the folded words of a line. The longest phrase wins ("next billing date" before
/// "billing date"). A word of eight letters or more is also found with one letter lost or one too many.
/// </summary>
internal sealed class PhraseList<T>
{
    // Behind its first word a phrase is known already, so shorter words may have lost a letter too ("zu zhlen").
    private const int LongWord = 8, LongNextWord = 6;

    private readonly record struct Entry(string[] Words, T Value);

    private readonly Dictionary<string, List<Entry>> _byFirst = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Entry>> _byShortened = new(StringComparer.Ordinal);

    public PhraseList(params (string[] Phrases, T Value)[] groups)
    {
        foreach (var (phrases, value) in groups)
        {
            foreach (var phrase in phrases)
            {
                var entry = new Entry(phrase.Split(' ').Select(LetterText.Fold).ToArray(), value);
                Add(_byFirst, entry.Words[0], entry);
                foreach (var shortened in Shortened(entry.Words[0]))
                {
                    Add(_byShortened, shortened, entry);
                }
            }
        }

        foreach (var entries in _byFirst.Values.Concat(_byShortened.Values))
        {
            entries.Sort((a, b) => b.Words.Length.CompareTo(a.Words.Length));
        }
    }

    public PhraseList(string[] phrases, T value) : this((phrases, value))
    {
    }

    /// <summary>The longest phrase that starts at <paramref name="index"/>: how many words it has, and its meaning.</summary>
    public (int Length, T Value)? At(IReadOnlyList<LetterText.Word> words, int index)
    {
        var first = words[index].Fold;
        if (Match(_byFirst.GetValueOrDefault(first), words, index) is { } exact)
        {
            return exact;
        }

        if (first.Length < LongWord - 1)
        {
            return null;
        }

        if (Match(_byShortened.GetValueOrDefault(first), words, index) is { } lost)
        {
            return lost;
        }

        foreach (var shortened in Shortened(first))
        {
            if (Match(_byFirst.GetValueOrDefault(shortened), words, index) is { } tooMany)
            {
                return tooMany;
            }
        }

        return null;
    }

    private static (int Length, T Value)? Match(List<Entry>? entries, IReadOnlyList<LetterText.Word> words, int index)
    {
        foreach (var entry in entries ?? [])
        {
            var length = entry.Words.Length;
            if (index + length <= words.Count && Enumerable.Range(1, length - 1).All(i => IsSame(entry.Words[i], words[index + i].Fold)))
            {
                return (length, entry.Value);
            }
        }

        return null;
    }

    private static bool IsSame(string label, string word)
        => label == word || Shortened(label, LongNextWord).Contains(word) || (word.Length > label.Length && Shortened(word).Contains(label));

    // One letter gone, but not the last one: "Rechnungs" is no misread "Rechnung", it is the first half of "Rechnungs-Nr.".
    private static IEnumerable<string> Shortened(string word, int longWord = LongWord)
        => word.Length < longWord ? [] : Enumerable.Range(0, word.Length - 1).Select(i => word.Remove(i, 1));

    private static void Add(Dictionary<string, List<Entry>> index, string key, Entry entry)
    {
        if (!index.TryGetValue(key, out var entries))
        {
            index[key] = entries = [];
        }

        entries.Add(entry);
    }
}
