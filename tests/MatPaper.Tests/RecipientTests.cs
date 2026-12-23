using System.Text.Json.Nodes;
using MatPaper.Core.Business;
using MatPaper.Core.Documents;
using MatPaper.Core.Files;
using MatPaper.Core.Infrastructure;
using MatPaper.Core.Models;
using MatPaper.Core.Sources;

namespace MatPaper.Tests;

/// <summary>
/// For whom a document is. In a folder library: the field of the metadata file, <c>recipients.json</c>, the template, the simple recognition by name and
/// address, filter, search, rename, import, export and saved searches, an index from before. In MatPaper: chosen from its list, the presets of another recipient
/// in the inbox, confirmed only when named, the reasons and their words, an upload, import rules, groups and exports – and nothing of it with an older MatPaper.
/// </summary>
public sealed class RecipientTests : IDisposable
{
    private const string Private = "Max Mustermann";
    private const string Design = "Muster Design GmbH";
    private const string Estate = "Muster Immobilien GmbH";

    private readonly TestData _data = new();
    private readonly FakeMatPaper _server = new();

    public RecipientTests() => MatPaperClient.HandlerForTests = () => _server;

    public void Dispose()
    {
        TaskService.Stop();
        MatPaperTaskService.ForgetAccess();
        LibraryService.Close();
        _data.Dispose();
    }

    /// <summary>The sample library with its recipients.</summary>
    private string Samples(string name = "Bibliothek")
    {
        var folder = Path.Combine(_data.Folder, name);
        SampleDocuments.Create(folder, withRecipients: true);
        return folder;
    }

    private static async Task<Library> OpenServerAsync()
    {
        var library = LibraryService.Save(new LibraryInput { Name = "MatPaper", Kind = LibraryKind.MatPaper, ServerUrl = FakeMatPaper.Server, ApiKey = FakeMatPaper.WriteKey, AccountName = "Anna" });
        await LibraryService.OpenAsync(library.Id);
        await LibraryService.ScanAsync();
        return library;
    }

    private static DocumentRecord OfServer(string title) =>
        DocumentService.Query(new DocumentQuery { PageSize = 500 }).Items.Concat(DocumentService.Query(new DocumentQuery { Scope = DocumentScope.Inbox, PageSize = 500 }).Items)
            .First(document => document.Meta.Title == title);

    private static IReadOnlyList<string> Filtered(DocumentFilter filter) =>
        [.. DocumentService.Query(new DocumentQuery { Filter = filter, PageSize = 500 }).Items.Where(document => document.Meta.Reviewed).Select(document => document.DisplayTitle).Order()];

    private static DocumentInput InputOf(DocumentRecord document) => new()
    {
        Id = document.Id, Title = document.Meta.Title, Date = document.Meta.Date, Correspondent = document.Meta.Correspondent, Recipient = document.Meta.Recipient,
        DocumentType = document.Meta.DocumentType, Project = document.Meta.Project, Tags = document.Meta.Tags, GrossAmount = document.Meta.GrossAmount,
        Currency = document.Meta.Currency, ArchiveSerialNumber = document.Meta.ArchiveSerialNumber, Reviewed = document.Meta.Reviewed,
    };

    // ---- the format ------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_metadata_file_has_the_recipient_and_keeps_what_others_wrote()
    {
        var file = Path.Combine(_data.Folder, "Rechnung.pdf" + DocumentSidecar.Suffix);
        File.WriteAllText(file, """{ "version": 1, "title": "Strom", "recipient": "Firma A GmbH", "reviewed": true, "sellerIban": "DE02120300000000202051", "later": { "a": 1 } }""");
        var (meta, hash) = DocumentSidecar.Read(file)!.Value;
        Assert.Equal("Firma A GmbH", meta.Recipient);

        DocumentSidecar.Write(file, meta with { Recipient = "Firma B GmbH" }, hash, "MatPaper test");
        var written = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        Assert.Equal("Firma B GmbH", (string?)written["recipient"]);
        Assert.Equal("DE02120300000000202051", (string?)written["sellerIban"]);
        Assert.Equal(1, (int?)written["later"]!["a"]);

        DocumentSidecar.Write(file, meta with { Recipient = null }, hash, "MatPaper test");
        Assert.Null(DocumentSidecar.Read(file)!.Value.Meta.Recipient);
        Assert.Equal("DE02120300000000202051", (string?)JsonNode.Parse(File.ReadAllText(file))!["sellerIban"]);
    }

    [Fact]
    public void The_template_files_by_recipient()
    {
        var date = new DateOnly(2026, 3, 14);
        Assert.Null(PathTemplate.Problem("{Recipient}/{Year}/{Title}"));
        Assert.Equal("Firma A GmbH/2026/Strom.pdf", PathTemplate.Build("{Recipient}/{Year}/{Title}{Ext}", new DocumentMeta { Title = "Strom", Recipient = "Firma A GmbH" }, date, "x.pdf"));
        Assert.Equal("Ohne Empfänger/2026/Strom.pdf", PathTemplate.Build("{Recipient}/{Year}/{Title}{Ext}", new DocumentMeta { Title = "Strom" }, date, "x.pdf"));
    }

    [Fact]
    public void The_file_of_the_recipients_keeps_the_fields_of_a_later_program()
    {
        var root = Path.Combine(_data.Folder, "Bibliothek");
        LibraryFiles.WriteRecipients(root, []);
        Assert.False(File.Exists(LibraryLayout.RecipientsFile(root)));

        Directory.CreateDirectory(LibraryLayout.DataDirectory(root));
        File.WriteAllText(LibraryLayout.RecipientsFile(root), """
            { "version": 1, "later": true, "recipients": [
              { "name": "Firma A GmbH", "kind": "company", "otherNames": ["Firma A"], "address": "Hafenweg 3", "vatId": "DE123456789" },
              { "name": "Anna Muster", "kind": "person" }, { "name": " " } ] }
            """);
        var recipients = LibraryFiles.ReadRecipients(root);
        Assert.Equal(["Firma A GmbH", "Anna Muster"], recipients.Select(entry => entry.Name));
        Assert.Equal((false, true), (recipients[0].IsPerson, recipients[1].IsPerson));
        Assert.Equal(["Firma A"], recipients[0].OtherNames);

        LibraryFiles.WriteRecipients(root, [recipients[0] with { Name = "Firma Alpha GmbH" }, recipients[1]]);
        var written = JsonNode.Parse(File.ReadAllText(LibraryLayout.RecipientsFile(root)))!.AsObject();
        Assert.True((bool?)written["later"]);
        Assert.Equal("Firma Alpha GmbH", (string?)written["recipients"]![0]!["name"]);
        Assert.Equal("DE123456789", (string?)written["recipients"]![0]!["vatId"]);
        Assert.Equal("person", (string?)written["recipients"]![1]!["kind"]);
        Assert.False(written["recipients"]![1]!.AsObject().ContainsKey("otherNames"));
    }

    [Theory]
    [InlineData("Stadtwerke\nMuster GmbH\nHafenweg 3\n12345 Lindenau", "Muster GmbH")]
    [InlineData("Stadtwerke\nHerrn\nMax   Muster\nAm Markt 7", "Max Muster")]
    [InlineData("Stadtwerke\nFamilie Muster, Am Markt 7", "Max Muster")] // the street alone
    [InlineData("Stadtwerke\nAn die Bewohner, Hafenstr. 12", "Erika Beispiel")] // "Str." and "Straße" are the same
    [InlineData("Stadtwerke\nAn die Bewohner, Hafenstr. 120", null)]
    [InlineData("Max Muster und Muster GmbH", null)] // both: a person has to say
    [InlineData("Maxi Musterfrau", null)]
    [InlineData("", null)]
    public void The_recognition_knows_a_recipient_by_name_and_street(string text, string? expected)
    {
        CatalogEntry[] recipients =
        [
            new() { Kind = CatalogKind.Recipient, Name = "Muster GmbH", Address = "Hafenweg 3\n12345 Lindenau" },
            new() { Kind = CatalogKind.Recipient, Name = "Max Muster", IsPerson = true, Address = "Am Markt 7, 12345 Lindenau" },
            new() { Kind = CatalogKind.Recipient, Name = "Erika Beispiel", IsPerson = true, OtherNames = ["Beispiel, Erika"], Address = "Hafenstraße 12" },
        ];
        Assert.Equal(expected, DocumentAnalyzer.FindRecipient(text, recipients));
    }

    [Fact]
    public void The_longer_name_is_meant_where_it_stands()
    {
        CatalogEntry[] recipients = [new() { Kind = CatalogKind.Recipient, Name = "Max Muster" }, new() { Kind = CatalogKind.Recipient, Name = "Max Muster GmbH" }];
        Assert.Equal("Max Muster GmbH", DocumentAnalyzer.FindRecipient("Stadtwerke\nMax Muster GmbH\nHafenweg 3", recipients));
        Assert.Equal("Max Muster", DocumentAnalyzer.FindRecipient("Stadtwerke\nMax Muster\nHafenweg 3", recipients));
        Assert.Null(DocumentAnalyzer.FindRecipient("Max Muster GmbH an Max Muster", recipients));
    }

    [Fact]
    public void The_recipient_is_not_its_own_correspondent()
    {
        CatalogEntry[] catalog =
        [
            new() { Kind = CatalogKind.Recipient, Name = "Muster GmbH" },
            new() { Kind = CatalogKind.Correspondent, Name = "Muster GmbH" },
            new() { Kind = CatalogKind.Correspondent, Name = "Stadtwerke" },
        ];
        var suggestion = DocumentAnalyzer.Suggest("Muster GmbH\nHafenweg 3\n\nStadtwerke\nRechnung vom 01.12.2026", "scan.pdf", catalog, new DateOnly(2026, 12, 5));
        Assert.Equal(("Muster GmbH", "Stadtwerke"), (suggestion.Recipient, suggestion.Correspondent));
    }

    // ---- a folder library ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_folder_library_lists_filters_and_suggests_recipients()
    {
        var root = Samples();
        await TestData.OpenFolderAsync(root);

        Assert.True(CatalogService.HasRecipients);
        Assert.True(CatalogService.CanEditKind(CatalogKind.Recipient));
        Assert.False(DocumentService.RecipientsHavePresets);
        Assert.Equal([Private, Design, Estate], CatalogService.List(CatalogKind.Recipient).Select(entry => entry.Name));
        Assert.Equal(Private, TestData.Document("Stromabrechnung 2025").Meta.Recipient);

        Assert.Equal(["Mobilfunk November", "Mobilfunk Oktober"], Filtered(new DocumentFilter { Recipient = "muster design gmbh" }));
        Assert.Empty(Filtered(new DocumentFilter { WithoutRecipient = true }));
        Assert.Contains("Mobilfunk Oktober", Filtered(new DocumentFilter { Text = "design" })); // the name is searched too

        // the inbox: recognised by the address field
        var inbox = DocumentService.Query(new DocumentQuery { Scope = DocumentScope.Inbox }).Items.ToDictionary(document => document.FileName, document => document.Meta.Recipient);
        Assert.Equal(Design, inbox["Scan_20261205_0001.pdf"]);
        Assert.Equal(Estate, inbox["Scan_20261205_0002.pdf"]);
        Assert.Equal(Private, inbox["Beitragsrechnung Hausrat 2027.pdf"]);

        // changed, removed; an unknown one is refused at the field
        var strom = await DocumentService.SaveAsync(InputOf(TestData.Document("Stromabrechnung 2025")) with { Recipient = Design });
        Assert.Equal(Design, DocumentSidecar.Read(DocumentSidecar.PathOf(LibraryLayout.ToLocal(root, strom.Path)))!.Value.Meta.Recipient);
        await DocumentService.SaveAsync(InputOf(strom) with { Recipient = null });
        Assert.Equal(["Stromabrechnung 2025"], Filtered(new DocumentFilter { WithoutRecipient = true }));
        var refused = await Assert.ThrowsAsync<BusinessException>(() => DocumentService.SaveAsync(InputOf(strom) with { Recipient = "Muster Desing GmbH" }));
        Assert.Equal(nameof(DocumentInput.Recipient), refused.Field);
    }

    [Fact]
    public async Task A_library_without_recipients_shows_none_until_the_first_is_made()
    {
        var root = _data.Samples();
        await TestData.OpenFolderAsync(root);
        Assert.False(CatalogService.HasRecipients);
        Assert.True(CatalogService.IsListed(CatalogKind.Recipient));
        Assert.False(File.Exists(LibraryLayout.RecipientsFile(root)));

        await CatalogService.SaveAsync(new CatalogInput
        {
            Kind = CatalogKind.Recipient, Name = "Firma A GmbH", OtherNames = "Firma A\n\n firma a \nFirma Alpha", Address = "Hafenweg 3\n12345 Lindenau", Notes = "seit 2020",
        });
        Assert.True(CatalogService.HasRecipients);
        var entry = CatalogService.Find(CatalogKind.Recipient, "Firma A GmbH")!;
        Assert.Equal(["Firma A", "Firma Alpha"], entry.OtherNames);
        Assert.Equal("Hafenweg 3\n12345 Lindenau", entry.Address);
        Assert.DoesNotContain("Firma A", File.ReadAllText(LibraryLayout.CatalogFile(root)), StringComparison.Ordinal); // an older program writes that file whole

        // renamed: every document goes along; deleted: they stay, without one
        await DocumentService.SaveAsync(InputOf(TestData.Document("Stromabrechnung 2025")) with { Recipient = "Firma A GmbH" });
        await CatalogService.SaveAsync(new CatalogInput { Kind = CatalogKind.Recipient, OriginalName = "Firma A GmbH", Name = "Firma B GmbH", IsPerson = false });
        Assert.Equal("Firma B GmbH", TestData.Document("Stromabrechnung 2025").Meta.Recipient);
        await CatalogService.DeleteAsync(CatalogKind.Recipient, "Firma B GmbH");
        Assert.Null(TestData.Document("Stromabrechnung 2025").Meta.Recipient);
        Assert.False(CatalogService.HasRecipients);
        Assert.Equal(15, DocumentService.Count(DocumentScope.All));
    }

    [Fact]
    public async Task An_index_from_before_reads_the_recipients_and_a_change_before_that_loses_none()
    {
        var root = Samples();
        var library = await TestData.OpenFolderAsync(root);
        LibraryService.Close();
        MakeOld(library.Id, "UPDATE Document SET SidecarModified = SidecarModified;");

        // saved before the files were read again: the recipient of the file stays
        await LibraryService.OpenAsync(library.Id);
        var mobil = TestData.Document("Mobilfunk Oktober");
        if (mobil.Meta.Recipient is null)
        {
            await DocumentService.ChangeTagAsync([mobil.Id], "Neu", add: true);
        }

        Assert.Equal(Design, DocumentSidecar.Read(DocumentSidecar.PathOf(LibraryLayout.ToLocal(root, mobil.Path)))!.Value.Meta.Recipient);
        await LibraryService.ScanAsync();
        Assert.Equal(Private, TestData.Document("Stromabrechnung 2025").Meta.Recipient);
        Assert.Equal(Design, TestData.Document("Mobilfunk Oktober").Meta.Recipient);
        Assert.Equal(15, DocumentService.Count(DocumentScope.All));
    }

    /// <summary>The index of the library as version 3 had it: without the column.</summary>
    private static void MakeOld(Guid libraryId, string further)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using var old = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(AppPaths.LibraryDirectory(libraryId), "index.db")};Pooling=False");
        old.Open();
        using var command = old.CreateCommand();
        command.CommandText = $"ALTER TABLE Document DROP COLUMN Recipient; {further} PRAGMA user_version = 3;";
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task An_import_an_export_and_a_saved_search_know_the_recipient()
    {
        var root = Samples();
        await TestData.OpenFolderAsync(root);
        var folder = _data.MakeTree("Neu", new Dictionary<string, string>());
        File.WriteAllBytes(Path.Combine(folder, "Brief.pdf"), SampleDocuments.WritePdf(SampleDocuments.All[0] with { Title = "Ein Brief" }));

        // chosen while adding: it stays, whatever the text says
        Assert.Single((await ImportService.AddAsync([Path.Combine(folder, "Brief.pdf")], recipient: Estate)).Added);
        await TextService.WaitForAllAsync(CancellationToken.None);
        Assert.Equal(Estate, DocumentService.Query(new DocumentQuery { Scope = DocumentScope.Inbox }).Items.Single(document => document.FileName == "Brief.pdf").Meta.Recipient);
        await Assert.ThrowsAsync<BusinessException>(() => ImportService.AddAsync([Path.Combine(folder, "Brief.pdf")], recipient: "Niemand"));

        // an import task gives it to what it takes in
        var scanner = _data.MakeTree("Scanner", new Dictionary<string, string>());
        File.WriteAllBytes(Path.Combine(scanner, "Scan.pdf"), SampleDocuments.WritePdf(SampleDocuments.All[0] with { Title = "Noch ein Brief" }));
        File.SetLastWriteTimeUtc(Path.Combine(scanner, "Scan.pdf"), DateTime.UtcNow.AddMinutes(-1)); // not being written any more
        var import = TaskService.Save(TaskService.NewImport() with { Name = "Scanner", Schedule = new TaskSchedule { Kind = ScheduleKind.Manual }, Import = new ImportTaskSettings { Folder = scanner, Recipient = Design } });
        Assert.Equal(1, (await TaskService.RunAsync(import.Id)).Items);
        Assert.Equal(Design, DocumentService.Query(new DocumentQuery { Scope = DocumentScope.Inbox }).Items.Single(document => document.FileName == "Scan.pdf").Meta.Recipient);

        // an export of one recipient, filed by it, with the column of the list at the end
        var target = Path.Combine(_data.Folder, "Export");
        var export = TaskService.Save(TaskService.NewExport() with
        {
            Name = "Agentur",
            Export = new ExportTaskSettings { TargetFolder = target, PathTemplate = "{Recipient}/{Title}{Ext}", Selection = new ExportSelection { Scope = ExportScope.Reviewed, Recipient = Design } },
        });
        Assert.Equal(2, (await TaskService.RunAsync(export.Id)).Items);
        Assert.True(File.Exists(Path.Combine(target, Design, "Mobilfunk Oktober.pdf")));
        var csv = File.ReadAllLines(Path.Combine(target, ExportService.CsvFileName));
        Assert.EndsWith(";Empfänger", csv[0], StringComparison.Ordinal);
        Assert.All(csv.Skip(1), line => Assert.EndsWith(";" + Design, line, StringComparison.Ordinal));

        // the words of a saved search are the ones the phone reads
        var search = await SearchService.SaveAsync(new SavedSearch { Name = "Agentur", Filter = new DocumentFilter { Recipient = Design } });
        var file = Directory.EnumerateFiles(LibraryLayout.SearchesDirectory(root)).Single(path => File.ReadAllText(path).Contains("Agentur", StringComparison.Ordinal));
        var filter = JsonNode.Parse(File.ReadAllText(file))!["filter"]!.AsObject();
        Assert.Equal(Design, (string?)filter["recipient"]);
        Assert.False(filter.ContainsKey("withoutRecipient"));
        await SearchService.SaveAsync(search with { Filter = new DocumentFilter { WithoutRecipient = true } });
        Assert.True((bool?)JsonNode.Parse(File.ReadAllText(file))!["filter"]!["withoutRecipient"]);
    }

    // ---- MatPaper --------------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Another_recipient_in_matpapers_inbox_brings_its_presets_and_is_confirmed_when_taken_over()
    {
        _server.UseCurrentMatPaper().UseRecipients();
        await OpenServerAsync();
        Assert.True(CatalogService.HasRecipients);
        Assert.True(DocumentService.RecipientsHavePresets);
        Assert.Equal(["Anna Muster", "Firma A GmbH", "Firma B GmbH"], CatalogService.List(CatalogKind.Recipient).Select(entry => entry.Name));
        var scan = OfServer("Scan vom Drucker");
        Assert.Null(scan.Meta.Recipient);

        scan = await DocumentService.SetRecipientAsync(scan.Id, "Firma A GmbH");
        Assert.Equal(["recipient"], _server.LastChange!.Select(field => field.Key).Except(["createNames", "clearAmounts"]));
        Assert.Equal(("Firma A GmbH", "Renovierung", 3L), (scan.Meta.Recipient, scan.Meta.Project, scan.Remote!.StorageLocationId));
        Assert.Equal(["Finanzamt"], scan.Meta.Tags);
        Assert.Equal("Firma A GmbH", OfServer("Scan vom Drucker").Meta.Recipient);

        // the next one takes them back
        scan = await DocumentService.SetRecipientAsync(scan.Id, "Firma B GmbH");
        Assert.Equal(("Firma B GmbH", null, 1L), (scan.Meta.Recipient, scan.Meta.Project, scan.Remote!.StorageLocationId));
        Assert.Empty(scan.Meta.Tags);

        var unknown = await Assert.ThrowsAsync<BusinessException>(() => DocumentService.SetRecipientAsync(scan.Id, "Firma C GmbH"));
        Assert.Equal(nameof(DocumentInput.Recipient), unknown.Field);

        // taken over: the recipient is named although it did not change, only so MatPaper takes it for confirmed
        await DocumentService.SaveAsync(InputOf(scan) with { Reviewed = true });
        Assert.Equal("Firma B GmbH", (string?)_server.LastChange!["recipient"]);
        Assert.Equal("reviewed", (string?)_server.LastChange["review"]);

        // a filed one: a change is one field, everything else stays
        var strom = OfServer("Stromabrechnung 2025");
        await DocumentService.SaveAsync(InputOf(strom) with { Recipient = "Firma A GmbH" });
        Assert.Equal("Firma A GmbH", (string?)_server.LastChange["recipient"]);
        Assert.Equal(strom.Meta.Tags, OfServer("Stromabrechnung 2025").Meta.Tags);
        await DocumentService.SaveAsync(InputOf(OfServer("Stromabrechnung 2025")) with { Title = "Strom 2025" });
        Assert.False(_server.LastChange.ContainsKey("recipient"));
        Assert.Equal(["Strom 2025"], Filtered(new DocumentFilter { Recipient = "Firma A GmbH" }));
    }

    [Fact]
    public async Task Taking_over_several_documents_names_their_recipients()
    {
        _server.UseCurrentMatPaper().UseRecipients();
        _server.Document("Scan vom Drucker")["recipient"] = new JsonObject { ["id"] = 31, ["name"] = "Firma A GmbH" };
        await OpenServerAsync();
        Assert.Equal(1, await DocumentService.ReviewAsync([OfServer("Scan vom Drucker").Id]));
        Assert.Equal("Firma A GmbH", (string?)_server.LastChange!["recipient"]);
    }

    [Fact]
    public async Task The_reasons_come_with_the_proposals()
    {
        _server.UseCurrentMatPaper().UseRecipients();
        var scan = _server.Document("Scan vom Drucker");
        _server.Suggestions[(long)scan["id"]!] = new JsonObject
        {
            ["correspondents"] = new JsonArray(),
            ["existingCorrespondent"] = null,
            ["archiveSerialNumber"] = null,
            ["recipient"] = null,
            ["reasons"] = new JsonArray(
                Reason("recipient", "marks", "vat", value: "DE123456789"),
                Reason("type", "text", "keyword", value: "Rechnung", unsure: true),
                Reason("correspondent", "learned", "similar", count: 4, identifiers: ["iban", "tax", "new"], similar: "Stromabrechnung 2024"),
                Reason("tag:3", "preset", null, recipient: "Firma A GmbH"),
                Reason("tag:99", "preset", null, recipient: "Firma A GmbH"),
                Reason("title", "user", null)),
        };
        await OpenServerAsync();
        var reasons = (await DocumentService.GetProposalsAsync(OfServer("Scan vom Drucker").Id)).Reasons;

        Assert.Equal(["recipient", "type", "correspondent", "tag", "title"], reasons.Select(reason => reason.Field)); // a tag nobody knows is left out
        Assert.Equal("Finanzamt", reasons[3].TagName);
        Assert.Equal([false, true, false, false, false], reasons.Select(reason => reason.IsUnsure));
        Assert.Equal(
            ["USt-IdNr. DE123456789 gefunden", "Stichwort im Text: Rechnung", "Wie bei 4 bestätigten Dokumenten (gleiche IBAN, Steuernummer), zum Beispiel Stromabrechnung 2024", "Vorauswahl von Firma A GmbH"],
            reasons.Where(ReasonTexts.IsShown).Select(ReasonTexts.Say));
    }

    private static JsonObject Reason(string field, string source, string? kind, string? value = null, bool unsure = false, int? count = null, string[]? identifiers = null, string? similar = null, string? recipient = null) => new()
    {
        ["field"] = field, ["source"] = source, ["kind"] = kind, ["value"] = value, ["unsure"] = unsure, ["confirmed"] = false, ["count"] = count, ["percent"] = null,
        ["identifiers"] = identifiers is null ? null : new JsonArray([.. identifiers.Select(each => (JsonNode)each)]),
        ["similarDocument"] = similar is null ? null : new JsonObject { ["id"] = 398, ["name"] = similar },
        ["recipient"] = recipient is null ? null : new JsonObject { ["id"] = 31, ["name"] = recipient },
    };

    [Theory]
    [InlineData("marks", "address", null, "Name und Anschrift im Adressfeld")]
    [InlineData("marks", "name", "Firma A", "Name im Text: Firma A")]
    [InlineData("marks", "sender", null, "Ist der Absender dieses Schreibens")]
    [InlineData("einvoice", "buyer", "Firma A GmbH", "Käufer der E-Rechnung: Firma A GmbH")]
    [InlineData("import", null, null, "Vom Import gesetzt")]
    [InlineData("ai", "ai", "Firma A", "Von MatAi vorgeschlagen: Firma A")]
    [InlineData("marks", "later", null, "An den Angaben erkannt")] // a kind of a later MatPaper: by its source
    [InlineData("new", "later", null, "Aus dem Text gelesen")]
    public void A_reason_is_said_as_in_matpaper(string source, string? kind, string? value, string expected) =>
        Assert.Equal(expected, ReasonTexts.Say(new FieldReason { Field = "recipient", Source = source, Kind = kind, Value = value }));

    [Fact]
    public async Task Recipients_are_changed_only_in_the_browser_and_an_upload_brings_one()
    {
        _server.UseCurrentMatPaper().UseRecipients();
        await OpenServerAsync();
        Assert.False(CatalogService.CanEditKind(CatalogKind.Recipient));
        Assert.Equal(FakeMatPaper.Server + "/Recipients", CatalogService.WebPage(CatalogKind.Recipient));
        var refused = await Assert.ThrowsAsync<BusinessException>(() => CatalogService.SaveAsync(new CatalogInput { Kind = CatalogKind.Recipient, Name = "Firma C GmbH" }));
        Assert.Equal(CatalogService.RecipientsManagedMessage, refused.Message);
        await Assert.ThrowsAsync<BusinessException>(() => CatalogService.DeleteAsync(CatalogKind.Recipient, "Firma A GmbH"));

        var folder = _data.MakeTree("Neu", new Dictionary<string, string>());
        File.WriteAllBytes(Path.Combine(folder, "Brief.pdf"), SampleDocuments.WritePdf(SampleDocuments.All[4]));
        Assert.Single((await ImportService.AddAsync([Path.Combine(folder, "Brief.pdf")], recipient: "Firma B GmbH")).Added);
        Assert.Equal(["Firma B GmbH"], _server.LastUpload["recipient"]);
        Assert.Equal("Firma B GmbH", OfServer("Brief").Meta.Recipient);
    }

    [Fact]
    public async Task An_index_of_matpaper_from_before_gets_the_recipients_without_a_change_there()
    {
        _server.UseCurrentMatPaper();
        var library = await OpenServerAsync();
        LibraryService.Close();
        MakeOld(library.Id, "");

        _server.UseRecipients();
        _server.Document("Stromabrechnung 2025")["recipient"] = new JsonObject { ["id"] = 31, ["name"] = "Firma A GmbH" };
        await LibraryService.OpenAsync(library.Id);
        await LibraryService.ScanAsync();
        Assert.Equal("Firma A GmbH", OfServer("Stromabrechnung 2025").Meta.Recipient);
    }

    [Fact]
    public async Task An_older_matpaper_knows_no_recipients()
    {
        _server.UseCurrentMatPaper();
        await OpenServerAsync();
        Assert.False(CatalogService.HasRecipients);
        Assert.False(CatalogService.IsListed(CatalogKind.Recipient));
        Assert.False(DocumentService.RecipientsHavePresets);
        Assert.Null(CatalogService.WebPage(CatalogKind.Recipient));
        Assert.DoesNotContain(_server.Requests, line => line.Contains("recipients", StringComparison.Ordinal));

        await DocumentService.SaveAsync(InputOf(OfServer("Scan vom Drucker")) with { Reviewed = true });
        Assert.False(_server.LastChange!.ContainsKey("recipient"));
        var refused = await Assert.ThrowsAsync<BusinessException>(() => DocumentService.SaveAsync(InputOf(OfServer("Stromabrechnung 2025")) with { Recipient = "Firma A GmbH" }));
        Assert.Equal(nameof(DocumentInput.Recipient), refused.Field);
    }

    [Fact]
    public async Task Matpapers_rules_groups_and_exports_keep_their_recipient()
    {
        _server.UseTaskAdmin().UseRecipients();
        await OpenServerAsync();
        var firma = (await MatPaperTaskService.GetChoicesAsync()).Recipients.Single(entry => entry.Name == "Firma A GmbH");

        var rule = await MatPaperTaskService.SaveImportAsync((await MatPaperTaskService.GetImportAsync(13)) with { Recipient = firma });
        Assert.Equal("Firma A GmbH", rule.Recipient!.Name);
        Assert.Equal("Firma A GmbH", (await MatPaperTaskService.SaveImportAsync(rule with { Name = "Scanner im Flur" })).Recipient!.Name);
        Assert.Null((await MatPaperTaskService.SaveImportAsync(rule with { Recipient = null })).Recipient);

        var group = await MatPaperTaskService.SaveGroupAsync((await MatPaperTaskService.GetGroupAsync(3)) with { Recipient = firma });
        Assert.Equal("Firma A GmbH", group.Recipient!.Name);
        var export = await MatPaperTaskService.GetExportAsync(7);
        export = await MatPaperTaskService.SaveExportAsync(export with { Export = export.Export! with { Recipient = firma } });
        Assert.Equal("Firma A GmbH", export.Export!.Recipient!.Name);
    }

    [Fact]
    public async Task A_rule_of_an_older_matpaper_is_sent_without_a_recipient()
    {
        _server.UseTaskAdmin();
        await OpenServerAsync();
        Assert.Empty((await MatPaperTaskService.GetChoicesAsync()).Recipients);
        await MatPaperTaskService.SaveImportAsync((await MatPaperTaskService.GetImportAsync(13)) with { Name = "Fax" });
        await MatPaperTaskService.SaveGroupAsync((await MatPaperTaskService.GetGroupAsync(3)) with { Name = "Post" });
        await MatPaperTaskService.SaveExportAsync((await MatPaperTaskService.GetExportAsync(7)) with { Name = "Kopie" });
        Assert.DoesNotContain(_server.TaskBodies, body => body.Contains("recipient", StringComparison.Ordinal));
    }
}
