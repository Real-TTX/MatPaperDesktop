using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using MatDesktop;
using MatPaper.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Models;
using MatPaper.Pages;

namespace MatPaper.UiTests;

/// <summary>
/// For whom a document is, on the pages: MatPaper's inbox with its reasons and "Bitte prüfen", another recipient that brings its values while typed ones stay, the
/// upload, the list that is changed only in the browser, a rule – and an older MatPaper that shows none of it; a folder library with the filter, the column, the
/// menu, the form of a recipient and the tasks.
/// </summary>
public sealed class RecipientPageTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly Tests.FakeMatPaper _server = new Tests.FakeMatPaper().UseCurrentMatPaper();

    public RecipientPageTests() => Core.Sources.MatPaperClient.HandlerForTests = () => _server;

    public void Dispose()
    {
        MatPaperTaskService.ForgetAccess();
        _data.Dispose();
    }

    private static async Task<MainWindow> OpenAsync()
    {
        var library = LibraryService.Save(new LibraryInput { Name = "MatPaper", Kind = LibraryKind.MatPaper, ServerUrl = Tests.FakeMatPaper.Server, ApiKey = Tests.FakeMatPaper.WriteKey });
        await LibraryService.OpenAsync(library.Id);
        await LibraryService.ScanAsync();
        return await TestData.WindowAsync();
    }

    private static DocumentRecord Document(string title) =>
        DocumentService.Query(new DocumentQuery { Scope = DocumentScope.Inbox, PageSize = 500 }).Items.Concat(DocumentService.Query(new DocumentQuery { PageSize = 500 }).Items)
            .First(document => document.Meta.Title == title || document.FileName == title);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static bool Shows(Control control, string text) =>
        control.GetVisualDescendants().OfType<TextBlock>().Any(block => block.IsEffectivelyVisible && block.Text?.Contains(text, StringComparison.Ordinal) == true);

    private static JsonObject Reason(string field, string source, string? kind, string? value = null, bool unsure = false, string? recipient = null) => new()
    {
        ["field"] = field, ["source"] = source, ["kind"] = kind, ["value"] = value, ["unsure"] = unsure, ["confirmed"] = false, ["count"] = null, ["percent"] = null, ["identifiers"] = null, ["similarDocument"] = null,
        ["recipient"] = recipient is null ? null : new JsonObject { ["id"] = 31, ["name"] = recipient },
    };

    private void SuggestForTheScan(params JsonObject[] reasons)
    {
        var scan = _server.Document("Scan vom Drucker");
        _server.Suggestions[(long)scan["id"]!] = new JsonObject
        {
            ["correspondents"] = new JsonArray(), ["existingCorrespondent"] = null, ["archiveSerialNumber"] = null, ["recipient"] = null, ["reasons"] = new JsonArray([.. reasons]),
        };
    }

    [AvaloniaFact]
    public async Task The_inbox_says_by_what_a_value_was_recognised_and_what_to_check()
    {
        _server.UseRecipients();
        var scan = _server.Document("Scan vom Drucker");
        scan["recipient"] = new JsonObject { ["id"] = 31, ["name"] = "Firma A GmbH" };
        scan["documentType"] = new JsonObject { ["id"] = 1, ["name"] = "Rechnung" };
        scan["invoice"] = new JsonObject { ["gross"] = 119m, ["currency"] = "EUR", ["fromEInvoice"] = false };
        SuggestForTheScan(
            Reason("recipient", "marks", "vat", value: "DE123456789"),
            Reason("type", "text", "keyword", value: "Rechnung", unsure: true),
            Reason("amount", "text", "label", value: "Gesamtbetrag", unsure: true),
            Reason("project", "ai", "ai", value: "Umzug"));
        var window = await OpenAsync();
        var document = Document("Scan vom Drucker");
        window.ShowDocument(document.Id, [document.Id]);
        var page = window.DocumentPage;
        await TestData.UntilAsync(() => page.ReasonLine("recipient").Texts.Count == 1, "the reasons");

        Assert.True(page.RecipientField.IsVisible);
        Assert.Equal("Firma A GmbH", page.RecipientBox.Value);
        Assert.Equal(["USt-IdNr. DE123456789 gefunden"], page.ReasonLine("recipient").Texts);
        Assert.False(page.ReasonLine("recipient").IsUnsure);
        Assert.Null(page.RecipientField.Hint); // the reason stands where the hint was
        Assert.True(page.ReasonLine("type").IsUnsure);
        Assert.True(Shows(page.ReasonLine("type"), "Bitte prüfen"));
        Assert.True(Shows(page.ReasonLine("type"), "Stichwort im Text: Rechnung"));
        Assert.Empty(page.ReasonLine("project").Texts); // no value, no reason

        // the amount is behind another tab: that one gets the mark
        var invoice = page.Tabs.Items.OfType<TabItem>().ElementAt(1);
        Assert.Equal("Rechnung – Bitte prüfen", Avalonia.Automation.AutomationProperties.GetName(invoice));

        // another value: the reason was about the one before
        page.GrossBox.Text = "120,00";
        await TestData.SettleAsync();
        Assert.False(page.ReasonLine("amount").IsUnsure);
        Assert.Equal("Rechnung", Avalonia.Automation.AutomationProperties.GetName(invoice));
        page.GrossBox.Text = "119,00";
        await TestData.SettleAsync();
        Assert.True(page.ReasonLine("amount").IsUnsure);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Another_recipient_brings_its_values_and_what_was_typed_stays()
    {
        _server.UseRecipients();
        var window = await OpenAsync();
        var document = Document("Scan vom Drucker");
        window.ShowDocument(document.Id, [document.Id]);
        var page = window.DocumentPage;
        await TestData.UntilAsync(() => page.StorageLocationBox.ItemCount == 2, "the storage locations");
        Assert.Null(page.RecipientBox.Value);
        Assert.Equal("Ohne Empfänger", page.RecipientBox.SelectedItem);

        page.TitleBox.Text = "Ein getippter Titel";
        page.CorrespondentBox.Text = "Ein getippter Name";
        page.TagBox.Add("Privat");
        await TestData.SettleAsync(); // as a person does it: the page has answered before the next field
        SuggestForTheScan(Reason("tag:3", "preset", null, recipient: "Firma A GmbH"));
        page.RecipientBox.Choose("Firma A GmbH");
        await TestData.UntilAsync(() => page.ProjectBox.Value == "Renovierung" && page.StorageLocationBox.SelectedItem as string == "Google Drive", "the presets of the recipient");
        await TestData.SettleAsync();
        Assert.Equal("Renovierung", page.ProjectBox.Value);
        Assert.Equal("Ein getippter Name", page.CorrespondentBox.Value);
        Assert.Equal("Ein getippter Titel", page.TitleBox.Text);
        Assert.Equal(["Finanzamt", "Privat"], page.TagBox.Tags.Order());
        await TestData.UntilAsync(() => page.ReasonLine("tag").Texts.Count == 1, "the reason of the tag");
        Assert.True(Shows(page.ReasonLine("tag"), "Finanzamt: Vorauswahl von Firma A GmbH"));
        Assert.True(Shows(page, "Empfänger gespeichert, die Vorauswahl ist eingetragen."));
        Assert.Equal("Scan vom Drucker", (string?)_server.Documents.Single(each => each["id"]!.ToJsonString() == document.RemoteId)["title"]); // the title is not saved yet

        // taken over: everything on the page, the recipient named
        await TestData.UntilAsync(() => page.ReviewButton.IsEnabled, "ready to take over");
        Click(page.ReviewButton);
        await TestData.UntilAsync(() => (string?)_server.LastChange?["review"] == "reviewed", "taken over");
        Assert.Equal("Firma A GmbH", (string?)_server.LastChange!["recipient"]);
        Assert.Equal("Ein getippter Titel", (string?)_server.LastChange["title"]);
        Assert.Equal("Ein getippter Name", (string?)_server.LastChange["correspondent"]);
        Assert.Equal(3, (int?)_server.LastChange["storageLocation"]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_recipient_matpaper_refuses_leaves_the_page_as_it_was()
    {
        _server.UseRecipients();
        var window = await OpenAsync();
        var document = Document("Scan vom Drucker");
        window.ShowDocument(document.Id, [document.Id]);
        var page = window.DocumentPage;
        await TestData.UntilAsync(() => page.StorageLocationBox.ItemCount == 2, "the storage locations");
        page.TitleBox.Text = "Ein getippter Titel";

        _server.Names["recipients"].RemoveAt(1); // an administrator deleted it meanwhile
        page.RecipientBox.Choose("Firma B GmbH");
        await TestData.UntilAsync(() => page.RecipientField.Error is not null, "the refusal at the field");
        Assert.Null(page.RecipientBox.Value);
        Assert.True(page.RecipientBox.IsEnabled);
        Assert.True(page.SaveButton.IsEnabled);
        Assert.Equal("Ein getippter Titel", page.TitleBox.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Files_are_added_for_a_recipient_and_the_list_is_managed_in_the_browser()
    {
        _server.UseRecipients();
        var window = await OpenAsync();
        window.ShowImport();
        await TestData.SettleAsync();
        Assert.True(window.ImportPage.RecipientField.IsVisible);
        Assert.Equal("Automatisch erkennen", window.ImportPage.RecipientBox.SelectedItem);
        window.ImportPage.RecipientBox.Choose("Firma B GmbH");
        var file = Path.Combine(_data.Folder, "Brief.pdf");
        File.WriteAllBytes(file, SampleDocuments.WritePdf(SampleDocuments.All[4]));
        await window.ImportPage.AddAsync([file]);
        Assert.Equal(["Firma B GmbH"], _server.LastUpload["recipient"]);

        window.ShowCatalog(CatalogKind.Recipient);
        await TestData.SettleAsync();
        Assert.Equal(3, window.CatalogPage.Table.ItemCount);
        Assert.True(window.CatalogPage.WebButton.IsVisible);
        Click(window.CatalogPage.WebButton);
        Assert.Equal([Tests.FakeMatPaper.Server + "/Recipients"], _data.Opened);
        window.ShowCatalogForm(CatalogKind.Recipient, "Anna Muster");
        await TestData.SettleAsync();
        Assert.False(window.CatalogForm.SaveButton.IsEnabled);
        Assert.Equal(1, window.CatalogForm.RecipientKindBox.SelectedIndex);
        Assert.False(Shows(window.CatalogForm, "Weitere Namen")); // MatPaper tells them only an administrator
        Assert.True(Shows(window.CatalogForm, CatalogService.RecipientsManagedMessage));
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_older_matpaper_shows_nothing_of_it()
    {
        var window = await OpenAsync();
        Assert.False(window.DocumentsPage.RecipientFilter.IsVisible);
        Assert.False(Shows(window.Menu, "Empfänger"));
        var document = Document("Scan vom Drucker");
        window.ShowDocument(document.Id, [document.Id]);
        await TestData.SettleAsync();
        Assert.False(window.DocumentPage.RecipientField.IsVisible);
        window.ShowImport();
        await TestData.SettleAsync();
        Assert.False(window.ImportPage.RecipientField.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_rule_of_matpaper_is_for_a_recipient()
    {
        _server.UseTaskAdmin().UseRecipients();
        var window = await OpenAsync();
        window.ShowTasks();
        window.TasksPage.ShowMatPaper();
        window.ShowMatPaperRuleForm(13, null);
        var form = window.MatPaperRuleForm;
        await TestData.UntilAsync(() => form.NameBox.Text == "Scanner", "the rule");
        Assert.True(form.RecipientField.IsVisible);
        Assert.Equal("Automatisch erkennen", form.RecipientBox.SelectedItem);
        form.RecipientBox.SelectedItem = "Firma A GmbH";
        Click(form.SaveButton);
        await TestData.UntilAsync(() => _server.TaskBodies.Any(body => body.Contains("\"recipientId\":31", StringComparison.Ordinal)), "saved with the recipient");
        window.Close();
    }

    // ---- a folder library ------------------------------------------------------------------------------------------------------------------

    [AvaloniaFact]
    public async Task A_folder_library_filters_by_recipient_and_the_menu_lists_them()
    {
        await _data.OpenSamplesAsync(withRecipients: true);
        SettingsService.Remember(settings => settings with { ListView = true });
        var window = await TestData.WindowAsync();
        window.ShowDocuments(DocumentScope.All);
        await TestData.SettleAsync();
        var page = window.DocumentsPage;
        Assert.True(page.RecipientFilter.IsVisible);
        Assert.True(Shows(page, "Muster Immobilien GmbH")); // the column
        page.RecipientFilter.Choose("Muster Design GmbH");
        await TestData.SettleAsync();
        Assert.Equal(3, page.List.ItemCount); // two filed, the scan of the inbox by its address
        page.RecipientFilter.SelectedItem = "Ohne Empfänger";
        await TestData.SettleAsync();
        Assert.Equal(0, page.List.ItemCount);
        page.RecipientFilter.SelectedIndex = 0;
        await TestData.SettleAsync();
        Assert.Equal(15, page.List.ItemCount);

        Click(window.Menu.GetVisualDescendants().OfType<Button>().Single(button => Avalonia.Automation.AutomationProperties.GetName(button) == "Empfänger aufklappen"));
        await TestData.SettleAsync();
        Click(window.Menu.ItemOf(DocumentSidebar.NameKey(CatalogKind.Recipient, "Muster Immobilien GmbH"))!);
        await TestData.SettleAsync();
        Assert.Equal(4, page.List.ItemCount);

        // on a document: chosen, saved with the page
        var strom = Document("Stromabrechnung 2025");
        window.ShowDocument(strom.Id, [strom.Id]);
        await TestData.SettleAsync();
        Assert.Equal("Max Mustermann", window.DocumentPage.RecipientBox.Value);
        window.DocumentPage.RecipientBox.Choose("Muster Design GmbH");
        await TestData.SettleAsync();
        Assert.Equal("Max Mustermann", Document("Stromabrechnung 2025").Meta.Recipient);
        Click(window.DocumentPage.SaveButton);
        await TestData.UntilAsync(() => Document("Stromabrechnung 2025").Meta.Recipient == "Muster Design GmbH", "saved");
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_first_recipient_is_made_in_its_form_and_then_the_pages_show_the_field()
    {
        await _data.OpenSamplesAsync();
        var window = await TestData.WindowAsync();
        Assert.False(window.DocumentsPage.RecipientFilter.IsVisible);
        Assert.True(Shows(window.Menu, "Empfänger"));
        window.ShowCatalog(CatalogKind.Recipient);
        window.ShowCatalogForm(CatalogKind.Recipient, null);
        await TestData.SettleAsync();
        window.CatalogForm.NameBox.Text = "Firma A GmbH";
        window.CatalogForm.OtherNamesBox.Text = "Firma A\nFirma Alpha";
        Click(window.CatalogForm.SaveButton);
        await TestData.UntilAsync(() => window.CurrentPage is CatalogPage, "back on the list");
        var entry = Assert.Single(CatalogService.List(CatalogKind.Recipient));
        Assert.Equal(["Firma A", "Firma Alpha"], entry.OtherNames);

        window.ShowDocuments(DocumentScope.All);
        await TestData.SettleAsync();
        Assert.True(window.DocumentsPage.RecipientFilter.IsVisible);
        window.ShowDocument(Document("Stromabrechnung 2025").Id, []);
        await TestData.SettleAsync();
        Assert.True(window.DocumentPage.RecipientField.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_tasks_of_this_computer_are_for_a_recipient()
    {
        await _data.OpenSamplesAsync(withRecipients: true);
        var scans = Directory.CreateDirectory(Path.Combine(_data.Folder, "Scans")).FullName;
        var window = await TestData.WindowAsync();
        window.ShowTasks();
        window.ShowTaskForm(null, LibraryTaskKind.Import);
        await TestData.SettleAsync();
        window.TaskForm.NameBox.Text = "Scanner";
        window.TaskForm.FolderBox.Text = scans;
        window.TaskForm.RecipientBox.Choose("Muster Design GmbH");
        Click(window.TaskForm.SaveButton);
        await TestData.UntilAsync(() => TaskService.List().Count == 1, "the import saved");
        Assert.Equal("Muster Design GmbH", TaskService.List()[0].Import!.Recipient);

        window.ShowTaskForm(null, LibraryTaskKind.Export);
        await TestData.SettleAsync();
        window.TaskForm.NameBox.Text = "Ohne";
        window.TaskForm.TargetBox.Text = Path.Combine(_data.Folder, "Ohne");
        window.TaskForm.RecipientFilter.SelectedItem = "Ohne Empfänger";
        Click(window.TaskForm.SaveButton);
        await TestData.UntilAsync(() => TaskService.List().Count == 2, "the export saved");
        var export = TaskService.List().Single(task => task.Kind == LibraryTaskKind.Export).Export!;
        Assert.True(export.Selection.WithoutRecipient);
        Assert.Null(export.Selection.Recipient);
        window.Close();
    }
}
