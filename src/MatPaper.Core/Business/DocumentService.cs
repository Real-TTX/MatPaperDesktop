using System.Globalization;
using MatPaper.Core.Infrastructure;
using MatPaper.Core.Models;
using MatPaper.Core.Sources;

namespace MatPaper.Core.Business;

/// <summary>What a person enters on the page of a document.</summary>
public sealed record DocumentInput
{
    public long Id { get; init; }

    public string Title { get; init; } = "";

    public DateOnly? Date { get; init; }

    public string? Correspondent { get; init; }

    /// <summary>For whom the document is; ignored in a library that knows no recipients.</summary>
    public string? Recipient { get; init; }

    public string? DocumentType { get; init; }

    public string? Project { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public long? ArchiveSerialNumber { get; init; }

    /// <summary>The letters of the number range (null: the one the document has, else the default one).</summary>
    public string? ArchiveNumberPrefix { get; init; }

    public string? InvoiceNumber { get; init; }

    public decimal? NetAmount { get; init; }

    public decimal? TaxAmount { get; init; }

    public decimal? GrossAmount { get; init; }

    public string? Currency { get; init; }

    public DateOnly? DueDate { get; init; }

    /// <summary>Take the document over (out of the inbox); false leaves it as it is (an inbox document stays there).</summary>
    public bool Reviewed { get; init; }

    public FilingMode Filing { get; init; }

    /// <summary>MatPaper: the storage location a document taken over is filed into (null: the one it is meant for, else the default).</summary>
    public long? StorageLocationId { get; init; }
}

/// <summary>The documents of the open library: the list, one document, its text and file, changes, the inbox, the trash.</summary>
public static class DocumentService
{
    public static DocumentResults Query(DocumentQuery query) => LibraryService.Session?.Index.Query(query) ?? new DocumentResults([], 0, 1, query.PageSize);

    public static IReadOnlyList<long> QueryIds(DocumentQuery query) => LibraryService.Session?.Index.QueryIds(query) ?? [];

    public static IReadOnlyList<AmountTotal> Totals(DocumentQuery query) => LibraryService.Session?.Index.Totals(query) ?? [];

    public static int Count(DocumentScope scope) => LibraryService.Session?.Index.Count(scope) ?? 0;

    public static DocumentRecord? Find(long id) => LibraryService.Session?.Index.Find(id);

    /// <summary>The page of a document in MatPaper's web app (to open in the browser); null outside a MatPaper library.</summary>
    public static string? WebUrl(DocumentRecord document) =>
        document.RemoteId.Length > 0 ? LibraryService.WebPage("Documents/Edit?id=" + Uri.EscapeDataString(document.RemoteId)) : null;

    public static IReadOnlyList<DocumentRecord> FindMany(IEnumerable<long> ids) => LibraryService.Session?.Index.FindMany(ids) ?? [];

    /// <summary>Whether title, date, correspondent, type and project can be changed in the open library (not in MatPaper).</summary>
    public static bool CanChangeFiling => LibraryService.Session?.Source.CanChangeFiling == true;

    /// <summary>Whether the open library has a trash MatPaper lists (a folder library).</summary>
    public static bool HasTrash => LibraryService.Session?.Source.HasTrash == true;

    /// <summary>Whether documents can be deleted from here (a folder library into its trash; a MatPaper that deletes through its API).</summary>
    public static bool CanDelete => LibraryService.Session?.Source.CanDelete == true;

    /// <summary>Whether documents can be deleted and blocked here ("Löschen und sperren").</summary>
    public static bool CanBlock => LibraryService.Session?.Source.CanBlock == true;

    /// <summary>Whether the trash can be emptied for good (MatPaper's bin cannot).</summary>
    public static bool CanEmptyTrash => LibraryService.Session?.Source.CanEmptyTrash == true;

    /// <summary>Whether the blocked contents are listed and released here (MatPaper: an administrator only).</summary>
    public static bool CanManageBlocklist => LibraryService.Session?.Source.CanManageBlocklist == true;

    /// <summary>
    /// The library fills and proposes its inbox itself (MatPaper's <c>inbox</c>): no suggestions of MatPaper's own; ignore, analyse again, start the text
    /// recognition, a storage location when taking over.
    /// </summary>
    public static bool HasLibraryInbox => LibraryService.Session?.Source.HasLibraryInbox == true;

    /// <summary>Whether documents get public links here (MatPaper's <c>share</c>).</summary>
    public static bool CanShare => LibraryService.Session?.Source.CanShare == true;

    /// <summary>Whether documents have archive numbers (MatPaper may have them off).</summary>
    public static bool HasArchiveNumbers => LibraryService.Session?.Source.HasArchiveNumbers != false;

    /// <summary>A project must exist already (MatPaper never makes one through a document).</summary>
    public static bool ProjectsMustExist => LibraryService.Session?.Source.ProjectsMustExist == true;

    /// <summary>
    /// Another recipient of an inbox document is saved at once (<see cref="SetRecipientAsync"/>): the library sets the values that belong to it (MatPaper's presets).
    /// </summary>
    public static bool RecipientsHavePresets => LibraryService.Session?.Source.RecipientsHavePresets == true;

    /// <summary>
    /// Gives a document another recipient (null: none) and nothing else; in MatPaper's inbox the answer has the tags, the project and the storage location of the
    /// new recipient, and lost those of the one before.
    /// </summary>
    public static async Task<DocumentRecord> SetRecipientAsync(long id, string? recipient, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        var document = session.Index.Find(id) ?? throw new BusinessException(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."));
        EnsureEditable(document);
        var meta = document.Meta with { Recipient = string.IsNullOrWhiteSpace(recipient) ? null : recipient.Trim() };
        CheckLibraryRules(session, document, meta);
        var saved = await session.OneByOneAsync(async () =>
        {
            try
            {
                return await session.Source.SaveMetaAsync(session.Index, document, meta, FilingMode.Automatic, cancellationToken);
            }
            catch (Platform.StorageException ex)
            {
                throw new BusinessException(ex.Message);
            }
        }, cancellationToken);
        LibraryService.RaiseChanged();
        return saved;
    }

    /// <summary>The recognised text of a document (empty while it is read).</summary>
    public static string GetText(long id) => LibraryService.Session?.Index.GetText(id) ?? "";

    /// <summary>A file of the document on this computer (to open it with another program or to draw it).</summary>
    public static async Task<string> GetLocalFileAsync(long id, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        var document = session.Index.Find(id) ?? throw new BusinessException(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."));
        try
        {
            return await session.Source.GetLocalFileAsync(document, cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }
    }

    /// <summary>The path where the template of the library puts a document with this metadata (shown under the form).</summary>
    public static string? PlannedPath(DocumentRecord document, DocumentInput input)
    {
        var session = LibraryService.Session;
        if (session is null || !session.Source.CanChangeFiling || session.Source.Root is null)
        {
            return null; // MatPaper files by its own storage locations
        }

        var meta = ToMeta(document, input);
        return Files.PathTemplate.Build(session.Library.PathTemplate, meta, meta.Date ?? document.EffectiveDate, document.FileName, NumberRangeService.ListOf(session));
    }

    /// <summary>Saves what a person entered (checked here, whatever the form allowed) and returns the document as it is now.</summary>
    public static async Task<DocumentRecord> SaveAsync(DocumentInput input, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        var document = session.Index.Find(input.Id) ?? throw new BusinessException(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."));
        Validate(input);
        var meta = ToMeta(document, input);
        if (!session.Source.CanChangeFiling && !FilingUnchanged(document.Meta, meta))
        {
            throw new BusinessException(T("Titel, Datum, Korrespondent, Typ und Projekt werden bei dieser Version des MatPaper-Servers dort im Browser geändert.", "With this version of the MatPaper server, title, date, correspondent, type and project are changed there in the browser."));
        }

        EnsureEditable(document);
        CheckLibraryRules(session, document, meta);
        if (meta.Reviewed && !document.Meta.Reviewed)
        {
            EnsureCanTakeOver(document);
        }

        var saved = await session.OneByOneAsync(async () =>
        {
            try
            {
                return await session.Source.SaveMetaAsync(session.Index, document, meta, input.Filing, input.StorageLocationId, cancellationToken);
            }
            catch (Platform.StorageException ex)
            {
                throw new BusinessException(ex.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new BusinessException(F("„{0}“ ließ sich nicht speichern: {1}", "“{0}” couldn’t be saved: {1}", document.FileName, ex.Message));
            }
        }, cancellationToken);
        LibraryService.RaiseChanged();
        return saved;
    }

    /// <summary>Takes documents over (out of the inbox) with what they have now; in a folder library they are filed by the template.</summary>
    public static async Task<int> ReviewAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        if (!session.Source.CanChangeFiling)
        {
            throw new BusinessException(T("Dokumente werden bei dieser Version des MatPaper-Servers dort im Browser aus dem Eingang übernommen.", "With this version of the MatPaper server, documents are taken over from the inbox there in the browser."));
        }

        var waiting = session.Index.FindMany(ids).Where(document => !document.Meta.Reviewed).ToList();
        var ready = waiting.Where(document => document.CanEdit && !document.IsIgnored && document.Remote?.IsBeingRead != true).ToList();
        if (waiting.Count > 0 && ready.Count == 0)
        {
            EnsureEditable(waiting[0]);
            EnsureCanTakeOver(waiting[0]);
        }

        var done = 0;
        foreach (var document in ready)
        {
            await session.OneByOneAsync(() => session.Source.SaveMetaAsync(session.Index, document, document.Meta with { Reviewed = true }, FilingMode.Automatic, cancellationToken),
                cancellationToken);
            done++;
        }

        LibraryService.RaiseChanged();
        return done;
    }

    /// <summary>Waves documents of MatPaper's inbox away (<paramref name="ignored"/>: MatPaper never offers them again) or brings ignored ones back into the inbox.</summary>
    public static async Task<int> SetIgnoredAsync(IReadOnlyCollection<long> ids, bool ignored, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        if (!session.Source.HasLibraryInbox)
        {
            throw new BusinessException(T("Diese Bibliothek kennt keine ignorierten Dokumente.", "This library has no ignored documents."));
        }

        var documents = session.Index.FindMany(ids).Where(document => ignored ? !document.Meta.Reviewed && !document.IsIgnored : document.IsIgnored).ToList();
        foreach (var document in documents)
        {
            EnsureEditable(document);
        }

        foreach (var document in documents)
        {
            await session.OneByOneAsync(() => session.Source.SetIgnoredAsync(session.Index, document, ignored, cancellationToken), cancellationToken);
        }

        LibraryService.RaiseChanged();
        return documents.Count;
    }

    /// <summary>Lets the library analyse a document again ("Neu analysieren"): the empty fields, all of them with <paramref name="overwrite"/>.</summary>
    public static Task<DocumentRecord> AnalyzeAsync(long id, bool overwrite, CancellationToken cancellationToken = default) =>
        ChangeOnServerAsync(id, (session, document) => session.Source.AnalyzeAsync(session.Index, document, overwrite, cancellationToken), cancellationToken);

    /// <summary>Starts the text recognition of a file MatPaper found and nobody started yet ("Texterkennung starten").</summary>
    public static Task<DocumentRecord> StartRecognitionAsync(long id, CancellationToken cancellationToken = default) =>
        ChangeOnServerAsync(id, (session, document) =>
        {
            if (document.Remote?.Processing != DocumentProcessing.Deferred)
            {
                throw new BusinessException(T("Die Texterkennung läuft schon oder ist fertig.", "Text recognition is already running or done."));
            }

            return session.Source.StartRecognitionAsync(session.Index, document, cancellationToken);
        }, cancellationToken);

    /// <summary>What the library itself proposes for a document of its inbox (new correspondent names, an existing one, the ASN on a label).</summary>
    public static async Task<InboxProposals> GetProposalsAsync(long id, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.Session;
        if (session is null || !session.Source.HasLibraryInbox || session.Index.Find(id) is not { } document)
        {
            return InboxProposals.None;
        }

        try
        {
            return await session.Source.GetProposalsAsync(document, cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }
    }

    /// <summary>The storage locations a document can be filed into when it is taken over (MatPaper; the default first).</summary>
    public static async Task<IReadOnlyList<StorageLocation>> ListStorageLocationsAsync(CancellationToken cancellationToken = default)
    {
        var session = LibraryService.Session;
        if (session is null || !session.Source.HasLibraryInbox)
        {
            return [];
        }

        try
        {
            return await session.Source.ListStorageLocationsAsync(cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }
    }

    /// <summary>The public links of a document (only its owner or an administrator sees them).</summary>
    public static async Task<IReadOnlyList<ShareLink>> ListShareLinksAsync(long id, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.Session;
        if (session is null || !session.Source.CanShare || session.Index.Find(id) is not { IsOwner: true } document)
        {
            return [];
        }

        try
        {
            return await session.Source.ListShareLinksAsync(document, cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }
    }

    /// <summary>A new public link of a document, valid until the end of <paramref name="expires"/> (null: for good).</summary>
    public static async Task<ShareLink> CreateShareLinkAsync(long id, DateOnly? expires, CancellationToken cancellationToken = default)
    {
        var (session, document) = RequireShareable(id);
        DateTimeOffset? until = null;
        if (expires is { } day)
        {
            var end = new DateTimeOffset(day.ToDateTime(new TimeOnly(23, 59, 59)), AppClock.Now.Offset);
            if (end <= AppClock.Now)
            {
                throw new BusinessException(T("Der Link muss nach heute ablaufen (oder gar nicht).", "The link must expire after today (or never)."), "Expires");
            }

            until = end;
        }

        try
        {
            return await session.Source.CreateShareLinkAsync(document, until, cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }
    }

    /// <summary>Ends a public link at once.</summary>
    public static async Task DeleteShareLinkAsync(long id, string linkId, CancellationToken cancellationToken = default)
    {
        var (session, _) = RequireShareable(id);
        try
        {
            await session.Source.DeleteShareLinkAsync(linkId, cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }
    }

    /// <summary>The next free archive number of a number range ("Nächste freie Nummer"; without letters of the default range).</summary>
    public static async Task<ArchiveNumber> NextArchiveNumberAsync(string? prefix = null, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        if (!session.Source.HasArchiveNumbers)
        {
            throw new BusinessException(T("Archivnummern sind in dieser Bibliothek ausgeschaltet.", "Archive numbers are turned off in this library."), nameof(DocumentInput.ArchiveSerialNumber));
        }

        try
        {
            return await session.Source.NextArchiveNumberAsync(session.Index, NumberRange.Of(NumberRangeService.ListOf(session), prefix), cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message, nameof(DocumentInput.ArchiveSerialNumber));
        }
    }

    /// <summary>Saves the original XML of an imported e-invoice into <paramref name="targetPath"/>.</summary>
    public static async Task SaveEInvoiceXmlAsync(long id, string targetPath, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        var document = session.Index.Find(id) ?? throw new BusinessException(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."));
        if (document.Remote?.HasXml != true)
        {
            throw new BusinessException(T("Zu diesem Dokument gibt es keine E-Rechnung als XML.", "This document has no e-invoice as XML."));
        }

        try
        {
            await session.Source.SaveEInvoiceXmlAsync(document, targetPath, cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new BusinessException(F("Die Datei ließ sich nicht speichern: {0}", "The file couldn’t be saved: {0}", ex.Message));
        }
    }

    private static (LibrarySession Session, DocumentRecord Document) RequireShareable(long id)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        if (!session.Source.CanShare)
        {
            throw new BusinessException(T("Diese Bibliothek kennt keine öffentlichen Links.", "This library has no public links."));
        }

        var document = session.Index.Find(id) ?? throw new BusinessException(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."));
        if (!document.IsOwner)
        {
            throw new BusinessException(T("Teilen darf nur, wem das Dokument gehört, oder ein Administrator.", "Only the document’s owner or an administrator can share it."));
        }

        return (session, document);
    }

    private static async Task<DocumentRecord> ChangeOnServerAsync(long id, Func<LibrarySession, DocumentRecord, Task<DocumentRecord>> change, CancellationToken cancellationToken)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        if (!session.Source.HasLibraryInbox)
        {
            throw new BusinessException(T("Diese Bibliothek macht das nicht selbst.", "This library doesn’t do that itself."));
        }

        var document = session.Index.Find(id) ?? throw new BusinessException(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."));
        EnsureEditable(document);
        var changed = await session.OneByOneAsync(async () =>
        {
            try
            {
                return await change(session, document);
            }
            catch (Platform.StorageException ex)
            {
                throw new BusinessException(ex.Message);
            }
        }, cancellationToken);
        LibraryService.RaiseChanged();
        TextService.Kick();
        return changed;
    }

    /// <summary>The person may change the document (MatPaper's <c>canEdit</c>).</summary>
    private static void EnsureEditable(DocumentRecord document)
    {
        if (!document.CanEdit)
        {
            throw new BusinessException(F("„{0}“ darfst du in MatPaper nur ansehen.", "You can only view “{0}” in MatPaper.", document.DisplayTitle));
        }
    }

    /// <summary>Only a document of the inbox whose text is read can be taken over (MatPaper refuses it while it reads, and an ignored one).</summary>
    private static void EnsureCanTakeOver(DocumentRecord document)
    {
        if (document.IsIgnored)
        {
            throw new BusinessException(T("Ein ignoriertes Dokument holst du erst in den Eingang zurück („Wiederherstellen“).", "First bring an ignored document back to the inbox (“Restore”)."));
        }

        if (document.Remote?.IsBeingRead == true)
        {
            throw new BusinessException(T("Der MatPaper-Server liest den Text noch – übernehmen lässt es sich, sobald er gelesen ist.", "The MatPaper server is still reading the text – you can take it over once it’s read."));
        }
    }

    /// <summary>The person may delete, block and restore it (MatPaper: its owner or an administrator).</summary>
    private static void EnsureOwner(IEnumerable<DocumentRecord> documents)
    {
        if (documents.FirstOrDefault(document => !document.IsOwner) is { } other)
        {
            throw new BusinessException(F("„{0}“ löscht in MatPaper nur, wem es gehört, oder ein Administrator.", "In MatPaper, only its owner or an administrator can delete “{0}”.", other.DisplayTitle));
        }
    }

    /// <summary>What MatPaper would refuse: a project or recipient that does not exist, a new document type of somebody who is no administrator.</summary>
    private static void CheckLibraryRules(LibrarySession session, DocumentRecord document, DocumentMeta meta)
    {
        if (meta.Recipient is { } recipient && !recipient.Equals(document.Meta.Recipient, StringComparison.CurrentCultureIgnoreCase))
        {
            CheckRecipient(session, recipient);
        }

        if (session.Source.ProjectsMustExist && meta.Project is { } project && !project.Equals(document.Meta.Project, StringComparison.CurrentCultureIgnoreCase) &&
            !session.Catalog.Projects.Any(entry => entry.Name.Equals(project, StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new BusinessException(F("Das Projekt „{0}“ gibt es in MatPaper nicht – wähle ein vorhandenes (MatPaper legt Projekte nicht über ein Dokument an).", "The project “{0}” doesn’t exist in MatPaper – choose an existing one (MatPaper doesn’t create projects through a document).", project),
                nameof(DocumentInput.Project));
        }

        if (session.Source.CatalogIsComplete && !session.Source.CanEditCatalogKind(CatalogKind.DocumentType) && meta.DocumentType is { } type &&
            !type.Equals(document.Meta.DocumentType, StringComparison.CurrentCultureIgnoreCase) &&
            !session.Catalog.DocumentTypes.Any(entry => entry.Name.Equals(type, StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new BusinessException(F("Den Dokumenttyp „{0}“ gibt es nicht – neue Typen legt in MatPaper ein Administrator an.", "The document type “{0}” doesn’t exist – in MatPaper, an administrator creates new types.", type), nameof(DocumentInput.DocumentType));
        }
    }

    /// <summary>A recipient is chosen from the list of the library, never made on the way: there are few, and a typing error would be one more.</summary>
    internal static void CheckRecipient(LibrarySession session, string recipient)
    {
        if (!session.Source.HasRecipients)
        {
            throw new BusinessException(T("Diese Version des MatPaper-Servers kennt keine Empfänger.", "This version of the MatPaper server doesn’t know recipients."), nameof(DocumentInput.Recipient));
        }

        if (CatalogService.Find(CatalogKind.Recipient, recipient) is null)
        {
            throw new BusinessException(F("Den Empfänger „{0}“ gibt es nicht.", "The recipient “{0}” doesn’t exist.", recipient), nameof(DocumentInput.Recipient));
        }
    }

    /// <summary>Adds or removes a tag on several documents.</summary>
    public static async Task ChangeTagAsync(IReadOnlyCollection<long> ids, string tag, bool add, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        tag = tag.Trim();
        if (tag.Length == 0)
        {
            throw new BusinessException(T("Wähle einen Tag.", "Choose a tag."));
        }

        var chosen = session.Index.FindMany(ids);
        foreach (var document in chosen)
        {
            EnsureEditable(document);
        }

        foreach (var document in chosen)
        {
            var tags = add
                ? document.Meta.Tags.Append(tag).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList()
                : document.Meta.Tags.Where(existing => !existing.Equals(tag, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (tags.Count == document.Meta.Tags.Count && (!add || document.Meta.Tags.Contains(tag, StringComparer.CurrentCultureIgnoreCase)))
            {
                continue;
            }

            await session.OneByOneAsync(() => session.Source.SaveMetaAsync(session.Index, document, document.Meta with { Tags = tags }, FilingMode.KeepPlace, cancellationToken),
                cancellationToken);
        }

        LibraryService.RaiseChanged();
    }

    /// <summary>Moves documents into the trash of the library (MatPaper: into its bin – its owner or an administrator).</summary>
    public static async Task TrashAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        AccessPolicy.EnsureDeleteAllowed();
        if (!session.Source.CanDelete)
        {
            throw new BusinessException(T("Dokumente werden bei dieser Version des MatPaper-Servers dort im Browser gelöscht.", "With this version of the MatPaper server, documents are deleted there in the browser."));
        }

        var documents = session.Index.FindMany(ids);
        EnsureOwner(documents);
        await session.OneByOneAsync(async () =>
        {
            await session.Source.TrashAsync(session.Index, documents, cancellationToken);
            return true;
        }, cancellationToken);
        LibraryService.RaiseChanged();
    }

    /// <summary>
    /// Deletes documents and blocks their contents ("Löschen und sperren", like MatPaper): the same files never come in again – not by adding, a watched folder or a
    /// scanner – until the content is released. A folder library keeps them in its trash; MatPaper in its bin, the content on the owner's blocklist.
    /// </summary>
    public static async Task BlockAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        AccessPolicy.EnsureDeleteAllowed();
        if (!session.Source.CanBlock)
        {
            throw new BusinessException(T("Diese Bibliothek kann Dokumente nicht sperren (der MatPaper-Server braucht dafür ein Update).", "This library can’t block documents (the MatPaper server needs an update for that)."));
        }

        var documents = session.Index.FindMany(ids);
        EnsureOwner(documents);
        await session.OneByOneAsync(async () =>
        {
            await session.Source.BlockAsync(session.Index, documents, cancellationToken);
            return true;
        }, cancellationToken);
        LibraryService.RaiseChanged();
    }

    /// <summary>The blocked contents of the open library (MatPaper shows them only to an administrator).</summary>
    public static async Task<IReadOnlyList<BlockedEntry>> ListBlockedAsync(CancellationToken cancellationToken = default)
    {
        var session = LibraryService.Session;
        if (session is null || !session.Source.CanManageBlocklist)
        {
            return [];
        }

        try
        {
            return await session.Source.ListBlockedAsync(cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }
    }

    /// <summary>Releases blocked contents: the files may come in again.</summary>
    public static async Task ReleaseBlockedAsync(IReadOnlyList<BlockedEntry> entries, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        if (!session.Source.CanManageBlocklist)
        {
            throw new BusinessException(T("Die gesperrten Inhalte dieser Bibliothek verwaltet ein Administrator auf dem MatPaper-Server.", "The blocked content of this library is managed by an administrator on the MatPaper server."));
        }

        try
        {
            await session.Source.ReleaseBlockedAsync(entries, cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }
    }

    public static async Task<IReadOnlyList<TrashEntry>> ListTrashAsync(CancellationToken cancellationToken = default)
    {
        var session = LibraryService.Session;
        if (session is null)
        {
            return [];
        }

        try
        {
            return await session.Source.ListTrashAsync(cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }
    }

    public static async Task RestoreAsync(IReadOnlyList<TrashEntry> entries, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        try
        {
            await session.Source.RestoreAsync(session.Index, entries, cancellationToken);
        }
        catch (Platform.StorageException ex)
        {
            throw new BusinessException(ex.Message);
        }

        LibraryService.RaiseChanged();
        TextService.Kick();
    }

    public static async Task EmptyTrashAsync(CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        session.EnsureWritable();
        AccessPolicy.EnsureDeleteAllowed();
        if (!session.Source.CanEmptyTrash)
        {
            throw new BusinessException(T("Der Papierkorb dieser Bibliothek lässt sich nicht leeren: der MatPaper-Server behält gelöschte Dokumente, bis jemand sie wiederherstellt.", "The trash of this library can’t be emptied: the MatPaper server keeps deleted documents until someone restores them."));
        }

        await session.Source.EmptyTrashAsync(cancellationToken);
    }

    /// <summary>
    /// Suggestions for a document from its text (the inbox shows them). None in a library that fills its inbox itself (MatPaper): its values are the suggestion.
    /// </summary>
    public static DocumentSuggestion Suggest(long id)
    {
        var session = LibraryService.RequireSession();
        var document = session.Index.Find(id) ?? throw new BusinessException(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."));
        if (session.Source.HasLibraryInbox)
        {
            return new DocumentSuggestion();
        }

        return Documents.DocumentAnalyzer.Suggest(session.Index.GetText(id), document.FileName, CatalogService.List(), DateOnly.FromDateTime(AppClock.Now.LocalDateTime));
    }

    /// <summary>Amounts in a message: German as before, else the formats of the language in force.</summary>
    private static CultureInfo AmountCulture => IsGerman ? CultureInfo.GetCultureInfo("de-DE") : CultureInfo.DefaultThreadCurrentCulture ?? CultureInfo.CurrentCulture;

    internal static void Validate(DocumentInput input)
    {
        if (input.Title.Trim().Length > 200)
        {
            throw new BusinessException(T("Der Titel ist zu lang (höchstens 200 Zeichen).", "The title is too long (at most 200 characters)."), nameof(DocumentInput.Title));
        }

        if (input.Date is { Year: < 1800 or > 2200 })
        {
            throw new BusinessException(T("Dieses Datum gibt es so nicht.", "That date doesn’t exist."), nameof(DocumentInput.Date));
        }

        if (input.ArchiveSerialNumber is < 1)
        {
            throw new BusinessException(T("Die Archivnummer ist eine Zahl ab 1.", "The archive number is a number from 1 up."), nameof(DocumentInput.ArchiveSerialNumber));
        }

        if (input.ArchiveSerialNumber is not null && input.ArchiveNumberPrefix is { Length: > 0 } prefix && !NumberRangeService.List().Any(range => range.Is(prefix)))
        {
            throw new BusinessException(F("Den Nummernkreis {0} gibt es nicht.", "There is no number range {0}.", prefix), nameof(DocumentInput.ArchiveSerialNumber));
        }

        if (input.Currency is { Length: > 0 } currency && (currency.Trim().Length != 3 || !currency.Trim().All(char.IsAsciiLetter)))
        {
            throw new BusinessException(T("Die Währung ist ein Code aus drei Buchstaben (EUR).", "The currency is a three-letter code (EUR)."), nameof(DocumentInput.Currency));
        }

        if (input.NetAmount is { } net && input.TaxAmount is { } tax && input.GrossAmount is { } gross && Math.Abs(net + tax - gross) > 0.01m)
        {
            throw new BusinessException(
                F("Netto und Steuer ergeben {0}, nicht {1}.", "Net and tax add up to {0}, not {1}.", (net + tax).ToString("N2", AmountCulture), gross.ToString("N2", AmountCulture)),
                nameof(DocumentInput.GrossAmount));
        }

        foreach (var tag in input.Tags)
        {
            if (tag.Trim().Length is 0 or > 60)
            {
                throw new BusinessException(T("Ein Tag hat 1 bis 60 Zeichen.", "A tag has 1 to 60 characters."), nameof(DocumentInput.Tags));
            }
        }
    }

    internal static DocumentMeta ToMeta(DocumentRecord document, DocumentInput input)
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        // two of net, tax and gross give the third (MatPaper's rule)
        var net = input.NetAmount;
        var tax = input.TaxAmount;
        var gross = input.GrossAmount;
        if (gross is null && net is not null && tax is not null)
        {
            gross = net + tax;
        }
        else if (net is null && gross is not null && tax is not null)
        {
            net = gross - tax;
        }
        else if (tax is null && gross is not null && net is not null)
        {
            tax = gross - net;
        }

        var hasAmount = gross is not null || net is not null;
        return document.Meta with
        {
            Title = input.Title.Trim(),
            Date = input.Date,
            Correspondent = Clean(input.Correspondent),
            Recipient = Clean(input.Recipient),
            DocumentType = Clean(input.DocumentType),
            Project = Clean(input.Project),
            Tags = [.. input.Tags.Select(tag => tag.Trim()).Where(tag => tag.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase)],
            ArchiveSerialNumber = input.ArchiveSerialNumber,
            ArchiveNumberPrefix = input.ArchiveSerialNumber is null
                ? null
                : NumberRange.Of(NumberRangeService.List(), Clean(input.ArchiveNumberPrefix) ?? document.Meta.ArchiveNumberPrefix).Prefix,
            InvoiceNumber = Clean(input.InvoiceNumber),
            NetAmount = net,
            TaxAmount = tax,
            GrossAmount = gross,
            Currency = hasAmount ? Clean(input.Currency)?.ToUpperInvariant() ?? "EUR" : null,
            DueDate = input.DueDate,
            Reviewed = document.Meta.Reviewed || input.Reviewed,
        };
    }

    private static bool FilingUnchanged(DocumentMeta before, DocumentMeta after) =>
        before.Title == after.Title && before.Date == after.Date && before.Correspondent == after.Correspondent && before.Recipient == after.Recipient && before.DocumentType == after.DocumentType &&
        before.Project == after.Project && before.Reviewed == after.Reviewed && before.ArchiveSerialNumber == after.ArchiveSerialNumber &&
        before.ArchiveNumberPrefix == after.ArchiveNumberPrefix;
}
