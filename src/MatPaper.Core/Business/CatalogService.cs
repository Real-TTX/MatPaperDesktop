using System.Text.RegularExpressions;
using MatPaper.Core.Files;
using MatPaper.Core.Models;
using MatPaper.Core.Sources;

namespace MatPaper.Core.Business;

/// <summary>What a person enters for a correspondent, type, tag or project. <see cref="OriginalName"/>: the name it had (null: a new one).</summary>
public sealed record CatalogInput
{
    public CatalogKind Kind { get; init; }

    public string? OriginalName { get; init; }

    public string Name { get; init; } = "";

    public string Color { get; init; } = "";

    public string MatchPattern { get; init; } = "";

    public string Notes { get; init; } = "";

    /// <summary>MatPaper: a correspondent's e-mail address.</summary>
    public string Email { get; init; } = "";

    /// <summary>MatPaper: a correspondent's phone number.</summary>
    public string Phone { get; init; } = "";

    /// <summary>A recipient's postal address; MatPaper: a correspondent's too.</summary>
    public string Address { get; init; } = "";

    /// <summary>Recipients: how else they are written, one per line.</summary>
    public string OtherNames { get; init; } = "";

    /// <summary>Recipients: a person, not a company.</summary>
    public bool IsPerson { get; init; }

    /// <summary>MatPaper: a project of the common area.</summary>
    public bool IsCommon { get; init; }
}

/// <summary>
/// The correspondents, document types, tags and projects of the open library: what <c>catalog.json</c> lists plus every name a document uses. A rename or a
/// delete changes the metadata of every document with that name (and a document filed by the template moves with a new correspondent or type name). In
/// MatPaper (feature <c>names</c>) the lists are MatPaper's own, with all their fields; a rename keeps the documents there (they point at the entry), document
/// types are the administrators', a project only its owner's or an administrator's, recipients are changed there in the browser.
/// </summary>
public static partial class CatalogService
{
    public static string KindName(CatalogKind kind) => kind switch
    {
        CatalogKind.Correspondent => T("Korrespondent", "Correspondent"),
        CatalogKind.DocumentType => T("Dokumenttyp", "Document type"),
        CatalogKind.Tag => T("Tag", "Tag"),
        CatalogKind.Recipient => T("Empfänger", "Recipient"),
        _ => T("Projekt", "Project"),
    };

    public static string KindPlural(CatalogKind kind) => kind switch
    {
        CatalogKind.Correspondent => T("Korrespondenten", "Correspondents"),
        CatalogKind.DocumentType => T("Dokumenttypen", "Document types"),
        CatalogKind.Tag => T("Tags", "Tags"),
        CatalogKind.Recipient => T("Empfänger", "Recipients"),
        _ => T("Projekte", "Projects"),
    };

    /// <summary>Whether the lists can be changed here (not in an older MatPaper library, not a read-only one).</summary>
    public static bool CanEdit => LibraryService.Session?.Source is { CanEditCatalog: true, CanWrite: true };

    /// <summary>Whether a kind can be changed here (MatPaper: document types only by an administrator).</summary>
    public static bool CanEditKind(CatalogKind kind) => CanEdit && LibraryService.Session!.Source.CanEditCatalogKind(kind);

    /// <summary>Whether an entry can be changed or deleted here (MatPaper: a project of somebody else cannot).</summary>
    public static bool CanEditEntry(CatalogEntry entry) => CanEditKind(entry.Kind) && entry.CanEdit;

    /// <summary>Correspondents have e-mail, phone and address, projects an owner and the common area (MatPaper's names); a folder library has neither.</summary>
    public static bool HasContacts => LibraryService.Session?.Source.CatalogHasContacts == true;

    /// <summary>The names belong to MatPaper: a rename or delete changes no document here (MatPaper keeps them pointing at the entry).</summary>
    public static bool KeepsDocuments => LibraryService.Session?.Source.CatalogKeepsDocuments == true;

    /// <summary>
    /// Whether the open library sorts documents by recipient: it knows them and has at least one. Else no page shows the field, the filter or the column (as in
    /// MatPaper).
    /// </summary>
    public static bool HasRecipients => LibraryService.Session?.Source.HasRecipients == true && List(CatalogKind.Recipient).Count > 0;

    public static string RecipientsManagedMessage => T("Empfänger verwaltet ein Administrator im Browser auf dem MatPaper-Server.", "An administrator manages recipients in the browser on the MatPaper server.");

    /// <summary>MatPaper's own page of a kind that is changed only there (its recipients); null for every other.</summary>
    public static string? WebPage(CatalogKind kind) => kind == CatalogKind.Recipient && LibraryService.Session?.Source.HasRecipients == true ? LibraryService.WebPage("Recipients") : null;

    /// <summary>Whether the menu lists a kind: recipients only where there are some or where a person can make the first one here (a folder library).</summary>
    public static bool IsListed(CatalogKind kind) => kind != CatalogKind.Recipient || HasRecipients || CanEditKind(kind);

    /// <summary>Every entry of every kind.</summary>
    public static IReadOnlyList<CatalogEntry> List() =>
        [.. Enum.GetValues<CatalogKind>().SelectMany(List)];

    /// <summary>The entries of a kind, by name, with the number of documents.</summary>
    public static IReadOnlyList<CatalogEntry> List(CatalogKind kind)
    {
        var session = LibraryService.Session;
        if (session is null)
        {
            return [];
        }

        var inUse = session.Index.NamesInUse(kind);
        var entries = new Dictionary<string, CatalogEntry>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var entry in session.Catalog.ListOf(kind))
        {
            if (entry.Name.Trim().Length == 0 || entries.ContainsKey(entry.Name.Trim()))
            {
                continue;
            }

            entries[entry.Name.Trim()] = new CatalogEntry
            {
                Kind = kind,
                Name = entry.Name.Trim(),
                Color = entry.Color ?? "",
                MatchPattern = entry.Match ?? "",
                Notes = entry.Notes ?? "",
                Email = entry.Email ?? "",
                Phone = entry.Phone ?? "",
                Address = entry.Address ?? "",
                OtherNames = entry.OtherNames,
                IsPerson = entry.IsPerson,
                IsCommon = entry.IsCommon,
                Owner = entry.Owner,
                CanEdit = entry.CanEdit,
                DocumentCount = inUse.GetValueOrDefault(entry.Name.Trim()),
            };
        }

        // MatPaper's own lists are complete (a name only a document still uses was deleted there)
        if (!session.Source.CatalogIsComplete)
        {
            foreach (var (name, count) in inUse)
            {
                entries.TryAdd(name, new CatalogEntry { Kind = kind, Name = name, DocumentCount = count });
            }
        }

        return [.. entries.Values.OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static CatalogEntry? Find(CatalogKind kind, string name) =>
        List(kind).FirstOrDefault(entry => entry.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Saves a new or changed entry; a new name of an existing one goes into every document that had the old one.</summary>
    public static async Task<CatalogEntry> SaveAsync(CatalogInput input, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        EnsureEditable(session, input.Kind);
        var name = input.Name.Trim();
        if (name.Length == 0)
        {
            throw new BusinessException(T("Gib einen Namen an.", "Enter a name."), nameof(CatalogInput.Name));
        }

        if (name.Length > 100)
        {
            throw new BusinessException(T("Der Name ist zu lang (höchstens 100 Zeichen).", "The name is too long (at most 100 characters)."), nameof(CatalogInput.Name));
        }

        if (PathTemplate.SanitizeTokenValue(name).Trim().Length == 0)
        {
            throw new BusinessException(T("Der Name braucht Buchstaben oder Ziffern.", "The name needs letters or digits."), nameof(CatalogInput.Name));
        }

        var color = input.Color.Trim();
        if (color.Length > 0 && !HexColor().IsMatch(color))
        {
            throw new BusinessException(T("Die Farbe ist ein Wert wie #c0392b.", "The color is a value like #c0392b."), nameof(CatalogInput.Color));
        }

        var email = input.Email.Trim();
        if (email.Length > 0 && (!email.Contains('@', StringComparison.Ordinal) || email.Contains(' ', StringComparison.Ordinal) || email.Length > 200))
        {
            throw new BusinessException(T("Die E-Mail-Adresse ist eine wie info@stadtwerke.de.", "The email address is one like info@example.com."), nameof(CatalogInput.Email));
        }

        var original = input.OriginalName?.Trim();
        var existing = List(input.Kind);
        var before = original is null ? null : existing.FirstOrDefault(entry => entry.Name.Equals(original, StringComparison.CurrentCultureIgnoreCase));
        if (original is not null && before is null)
        {
            throw new BusinessException(F("„{0}“ gibt es nicht mehr.", "“{0}” no longer exists.", original));
        }

        if (before is not null && !before.CanEdit)
        {
            throw new BusinessException(F("„{0}“ ändert nur, wem es gehört ({1}), oder ein Administrator.", "Only its owner ({1}) or an administrator can change “{0}”.", before.Name, before.Owner ?? T("jemand anderem", "someone else")));
        }

        if (existing.Any(entry => entry.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase) &&
                                  !entry.Name.Equals(original ?? "", StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new BusinessException(F("„{0}“ gibt es schon.", "“{0}” already exists.", name), nameof(CatalogInput.Name));
        }

        static string? Clean(string value) => value.Trim() is { Length: > 0 } text ? text : null;
        var fileEntry = new CatalogFileEntry
        {
            Name = name,
            Color = color.Length > 0 ? color.ToLowerInvariant() : null,
            Match = Clean(input.MatchPattern),
            Notes = Clean(input.Notes),
            Email = email.Length > 0 ? email : null,
            Phone = Clean(input.Phone),
            Address = Clean(input.Address),
            IsCommon = input.IsCommon,
            OtherNames = [.. input.OtherNames.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.CurrentCultureIgnoreCase)],
            IsPerson = input.IsPerson,
        };

        if (session.Source.CatalogKeepsDocuments)
        {
            // MatPaper: the entry changes there, its documents keep pointing at it
            await session.OneByOneAsync(async () =>
            {
                await session.Source.SaveCatalogEntryAsync(session.Index, input.Kind, before?.Name, fileEntry, cancellationToken);
                return true;
            }, cancellationToken);
            await ReloadAsync(session, cancellationToken);
            LibraryService.RaiseChanged();
            return Find(input.Kind, name) ?? new CatalogEntry { Kind = input.Kind, Name = name };
        }

        var catalog = await session.Source.LoadCatalogAsync(cancellationToken);
        var list = catalog.ListOf(input.Kind);
        var stored = list.Find(entry => entry.Name.Equals(original ?? name, StringComparison.CurrentCultureIgnoreCase));
        list.RemoveAll(entry => entry.Name.Equals(original ?? name, StringComparison.CurrentCultureIgnoreCase));
        list.Add(input.Kind == CatalogKind.Recipient
            ? fileEntry with { Color = null, Match = null, Email = null, Phone = null, IsCommon = false, Further = stored?.Further }
            : fileEntry with { Email = null, Phone = null, Address = null, IsCommon = false, OtherNames = [], IsPerson = false });
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        await session.Source.SaveCatalogAsync(catalog, cancellationToken);
        session.SetCatalog(catalog);

        if (original is not null && original != name)
        {
            await RenameInDocumentsAsync(session, input.Kind, original, name, cancellationToken);
        }

        LibraryService.RaiseChanged();
        return Find(input.Kind, name)!;
    }

    /// <summary>Deletes an entry; the documents with it lose it (they stay). MatPaper deletes it softly: its documents keep it there.</summary>
    public static async Task DeleteAsync(CatalogKind kind, string name, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        EnsureEditable(session, kind);
        AccessPolicy.EnsureDeleteAllowed();
        if (session.Source.CatalogKeepsDocuments)
        {
            if (Find(kind, name) is { CanEdit: false } entry)
            {
                throw new BusinessException(F("„{0}“ löscht nur, wem es gehört ({1}), oder ein Administrator.", "Only its owner ({1}) or an administrator can delete “{0}”.", entry.Name, entry.Owner ?? T("jemand anderem", "someone else")));
            }

            await session.OneByOneAsync(async () =>
            {
                await session.Source.DeleteCatalogEntryAsync(session.Index, kind, name, cancellationToken);
                return true;
            }, cancellationToken);
            await ReloadAsync(session, cancellationToken);
            LibraryService.RaiseChanged();
            return;
        }

        var catalog = await session.Source.LoadCatalogAsync(cancellationToken);
        catalog.ListOf(kind).RemoveAll(entry => entry.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
        await session.Source.SaveCatalogAsync(catalog, cancellationToken);
        session.SetCatalog(catalog);
        await RenameInDocumentsAsync(session, kind, name, null, cancellationToken);
        LibraryService.RaiseChanged();
    }

    private static async Task ReloadAsync(LibrarySession session, CancellationToken cancellationToken)
    {
        try
        {
            session.SetCatalog(await session.Source.LoadCatalogAsync(cancellationToken));
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }
    }

    private static async Task RenameInDocumentsAsync(LibrarySession session, CatalogKind kind, string from, string? to, CancellationToken cancellationToken)
    {
        foreach (var document in session.Index.WithName(kind, from))
        {
            var meta = kind switch
            {
                CatalogKind.Correspondent => document.Meta with { Correspondent = to },
                CatalogKind.Recipient => document.Meta with { Recipient = to },
                CatalogKind.DocumentType => document.Meta with { DocumentType = to },
                CatalogKind.Project => document.Meta with { Project = to },
                _ => document.Meta with
                {
                    Tags = [.. document.Meta.Tags.Select(tag => tag.Equals(from, StringComparison.CurrentCultureIgnoreCase) ? to : tag).OfType<string>()
                        .Distinct(StringComparer.CurrentCultureIgnoreCase)],
                },
            };
            await session.OneByOneAsync(() => session.Source.SaveMetaAsync(session.Index, document, meta, FilingMode.Automatic, cancellationToken), cancellationToken);
        }
    }

    private static void EnsureEditable(LibrarySession session, CatalogKind kind)
    {
        session.EnsureWritable();
        if (!session.Source.CanEditCatalog)
        {
            throw new BusinessException(T("Korrespondenten, Typen, Tags und Projekte einer MatPaper-Bibliothek werden auf dem MatPaper-Server verwaltet.", "Correspondents, types, tags and projects of a MatPaper library are managed on the MatPaper server."));
        }

        if (kind == CatalogKind.Recipient && !session.Source.CanEditCatalogKind(kind))
        {
            throw new BusinessException(RecipientsManagedMessage);
        }

        if (!session.Source.CanEditCatalogKind(kind))
        {
            throw new BusinessException(T("Dokumenttypen verwaltet auf dem MatPaper-Server ein Administrator.", "Document types are managed by an administrator on the MatPaper server."));
        }
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();
}
