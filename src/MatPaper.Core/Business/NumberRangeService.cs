using System.Globalization;
using MatPaper.Core.Models;

namespace MatPaper.Core.Business;

/// <summary>
/// The number ranges of the archive numbers of the open library. A folder library keeps them in <c>.thixpaper/number-ranges.json</c> and changes them here;
/// MatPaper's are its own (System → Archivnummern, an administrator's).
/// </summary>
public static class NumberRangeService
{
    private const int MaxName = 60;

    /// <summary>The ranges, the default one first; letters that documents carry without a range are listed all the same (never empty).</summary>
    public static IReadOnlyList<NumberRange> List() => LibraryService.Session is { } session ? ListOf(session) : NumberRange.Standard;

    /// <summary>Whether the ranges of the open library are changed here (a folder library that can be written).</summary>
    public static bool CanEdit => LibraryService.Session?.Source is { CanEditNumberRanges: true, CanWrite: true };

    /// <summary>Whether a document has a number with these letters: they are on labels, so the range and its letters stay.</summary>
    public static bool IsInUse(string prefix) => LibraryService.Session?.Index.ArchiveNumberPrefixes().Contains(prefix, StringComparer.OrdinalIgnoreCase) == true;

    /// <summary>An archive number as its label says it (<c>RE 00017</c>); the bare number while the library has only one range.</summary>
    public static string Text(string? prefix, long number)
    {
        var ranges = List();
        return ranges.Count > 1 ? NumberRange.Of(ranges, prefix).Readable(number) : number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Saves the ranges of a folder library, the default one first.</summary>
    public static async Task SaveAsync(IReadOnlyList<NumberRange> ranges, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        if (!session.Source.CanEditNumberRanges)
        {
            throw new BusinessException(T("Die Nummernkreise dieser Bibliothek werden auf dem MatPaper-Server geändert (System → Archivnummern).", "The number ranges of this library are changed on the MatPaper server (System → Archive numbers)."));
        }

        var clean = ranges.Select(range => range with { Prefix = range.Prefix.Trim(), Name = range.Name.Trim() }).ToList();
        Validate(clean, session);
        if (clean.SequenceEqual(ListOf(session)))
        {
            return;
        }

        await session.OneByOneAsync(async () =>
        {
            await session.Source.SaveNumberRangesAsync(clean, cancellationToken);
            return true;
        }, cancellationToken);
        session.SetNumberRanges(clean);
        LibraryService.RaiseChanged();
    }

    internal static IReadOnlyList<NumberRange> ListOf(LibrarySession session)
    {
        var ranges = session.NumberRanges;
        var unknown = session.Index.ArchiveNumberPrefixes().Where(prefix => !ranges.Any(range => range.Is(prefix))).ToList();
        return unknown.Count == 0 ? ranges : [.. ranges, .. unknown.Select(prefix => new NumberRange(prefix))];
    }

    private static void Validate(List<NumberRange> ranges, LibrarySession session)
    {
        if (ranges.Count == 0)
        {
            throw Invalid(T("Ein Nummernkreis muss bleiben.", "One number range has to stay."));
        }

        foreach (var range in ranges)
        {
            if (!NumberRange.IsValidPrefix(range.Prefix))
            {
                throw Invalid(T("Die Buchstaben eines Nummernkreises sind 1 bis 8 Buchstaben ohne Umlaute und Ziffern, z. B. RE.", "The letters of a number range are 1 to 8 plain letters without digits, e.g. RE."));
            }

            if (range.Digits is < 1 or > NumberRange.MaxDigits)
            {
                throw Invalid(F("{0}: Eine Nummer hat 1 bis 12 Stellen.", "{0}: A number has 1 to 12 digits.", range.Prefix));
            }

            if (range.Name.Length > MaxName)
            {
                throw Invalid(F("{0}: Der Name ist zu lang (höchstens 60 Zeichen).", "{0}: The name is too long (at most 60 characters).", range.Prefix));
            }
        }

        if (ranges.GroupBy(range => range.Prefix, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            throw Invalid(F("Die Buchstaben {0} gibt es zweimal.", "The letters {0} are there twice.", twice.Key));
        }

        if (session.Index.ArchiveNumberPrefixes().FirstOrDefault(prefix => !ranges.Any(range => range.Is(prefix))) is { } missing)
        {
            throw Invalid(F("Dokumente haben Nummern mit den Buchstaben {0}: Dieser Nummernkreis bleibt.", "Documents have numbers with the letters {0}: that number range stays.", missing));
        }
    }

    private static BusinessException Invalid(string message) => new(message, nameof(NumberRange));
}
