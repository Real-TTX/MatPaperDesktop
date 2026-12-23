using System.Text.RegularExpressions;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using MatDesktop;
using MatPaper.Core.Business;
using MatPaper.Core.Models;
using MatPaper.Pages;

namespace MatPaper.UiTests;

/// <summary>The tests that switch the language of the process run alone: every other test reads the German texts.</summary>
[CollectionDefinition(nameof(LanguageCollection), DisableParallelization = true)]
public sealed class LanguageCollection;

/// <summary>
/// MatPaper in English (MatDesign docs/LANGUAGES.md, section 6): every page, tab and form of the main window, opened with the sample library, shows no German text:
/// no ä, ö, ü or ß and none of the German words of <see cref="GermanWord"/>. The texts read are what a person reads or hears: the text of a text block, the content and header of a
/// control, a watermark, a tooltip, the name for a screen reader, the title, description, label and hint of MatDesktop's rows and fields. The samples themselves (titles,
/// correspondents, folders) are data of the library and stay as they are: <see cref="IsData"/>.
/// </summary>
[Collection(nameof(LanguageCollection))]
public sealed partial class LanguageTests : IDisposable
{
    /// <summary>Texts that are German on purpose: the name of a language in itself.</summary>
    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "Deutsch" };

    private readonly TestData _data;

    public LanguageTests()
    {
        // English before the test data, so what the fresh data folder makes is made in the language of the program
        App.ApplyLanguage("en");
        _data = new TestData();
    }

    public void Dispose()
    {
        App.ApplyLanguage("de");
        _data.Dispose();
    }

    [GeneratedRegex(@"[äöüÄÖÜß]|\b(?:und|oder|nicht|kein|keine|keinen|mit|ohne|für|bei|auf|von|vom|zum|zur|der|die|das|den|dem|des|ist|sind|wird|werden|alle|Dokument|Dokumente|Bibliothek|Bibliotheken|Eingang|Korrespondent|Korrespondenten|Dokumenttyp|Dokumenttypen|Schlagwort|Schlagwörter|Aufgabe|Aufgaben|Suche|Suchen|Einstellungen|Speichern|Zurück|Abbrechen|Ordner|Datei|Dateien|Papierkorb|Importieren|Exportieren|Seite|Seiten|Neu|Strg|Uhr|Anmelden|Trennen|Verbindungen?)\b")]
    private static partial Regex GermanWord();

    [AvaloniaFact]
    public async Task Every_page_and_form_speak_english()
    {
        Assert.False(MatLanguage.IsGerman);
        await _data.OpenSamplesAsync(withRecipients: true);
        var data = DataTexts();
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var window = await TestData.WindowAsync();

        async Task Look(string where, int rounds = 2)
        {
            await TestData.SettleAsync(rounds);
            foreach (var text in TextsOf(window))
            {
                if (!Allowed.Contains(text) && !IsData(text, data) && GermanWord().IsMatch(text))
                {
                    found.Add($"{where}: {text}");
                }
            }
        }

        foreach (var scope in Enum.GetValues<DocumentScope>())
        {
            window.ShowDocuments(scope);
            await Look($"Documents, {scope}", 4);
        }

        var documents = DocumentService.Query(new DocumentQuery { Scope = DocumentScope.All }).Items;
        if (documents.Count > 0)
        {
            window.ShowDocument(documents[0].Id, [.. documents.Select(document => document.Id)]);
            await Look("Document", 4);
        }

        foreach (var document in DocumentService.Query(new DocumentQuery { Scope = DocumentScope.Inbox }).Items.Take(1))
        {
            window.ShowDocument(document.Id, [document.Id]);
            await Look("Document of the inbox", 4);
        }

        foreach (var kind in Enum.GetValues<CatalogKind>())
        {
            window.ShowCatalog(kind);
            await Look($"Catalog, {kind}");
            window.ShowCatalogForm(kind, null);
            await Look($"Catalog form, {kind}");
        }

        window.ShowSearches();
        await Look("Searches");
        window.ShowSearchForm(null, null);
        await Look("Search form");
        window.ShowImport();
        await Look("Import");
        window.ShowTasks();
        await Look("Tasks");
        window.ShowTaskForm(null);
        await Look("Task form");
        window.ShowBlocklist();
        await Look("Blocklist");
        window.ShowLibraries();
        await Look("Libraries");
        window.ShowLibraryForm(null);
        await Look("Library form");
        window.ShowTrash();
        await Look("Trash");
        foreach (var tab in new[] { SettingsPage.GeneralTab, SettingsPage.LibraryTab, SettingsPage.ImportTab, SettingsPage.CloudTab, SettingsPage.UpdatesTab, SettingsPage.AdvancedTab })
        {
            window.ShowSettings(tab);
            await Look($"Settings, {tab}");
        }

        window.ShowAbout();
        await Look("About");

        window.Close();
        Assert.True(found.Count == 0, "German texts in the English program:\n" + string.Join("\n", found));
    }

    [AvaloniaFact]
    public void The_setting_row_offers_the_system_deutsch_and_english_in_english()
    {
        var page = new SettingsPage();
        var row = page.FindControl<MatLanguageRow>("LanguageRow")!;
        Assert.Equal(["Deutsch", "English"], row.Choice.Items.OfType<MatLanguageChoice>().Skip(1).Select(choice => choice.Label));
        Assert.StartsWith("Like the system", row.Choice.Items.OfType<MatLanguageChoice>().First().Label, StringComparison.Ordinal);
    }

    /// <summary>The words of the sample library (titles, correspondents, types, tags, folders, file names, the library's name): data, not texts of the program.</summary>
    private static HashSet<string> DataTexts()
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? part)
        {
            if (string.IsNullOrWhiteSpace(part))
            {
                return;
            }

            words.Add(part);
            foreach (var piece in part.Split('/', ' ', '.', '-', '_'))
            {
                if (piece.Length > 2)
                {
                    words.Add(piece);
                }
            }
        }

        foreach (var document in DocumentService.Query(new DocumentQuery { Scope = DocumentScope.All, PageSize = 1000 }).Items)
        {
            Add(document.Path);
            Add(document.Meta.Title);
            Add(document.Meta.Correspondent);
            Add(document.Meta.Recipient);
            Add(document.Meta.DocumentType);
            foreach (var tag in document.Meta.Tags)
            {
                Add(tag);
            }
        }

        // the names of the catalog (correspondents, types, tags, projects: also the default types a new library has) are the library's
        foreach (var entry in CatalogService.List())
        {
            Add(entry.Name);
        }

        Add(LibraryService.Current?.Name);
        return words;
    }

    private static bool IsData(string text, HashSet<string> data) =>
        data.Contains(text) || GermanWord().Matches(text).All(match => data.Any(word => word.Contains(match.Value, StringComparison.Ordinal) && text.Contains(word, StringComparison.Ordinal)));

    /// <summary>What a person reads or hears in a window, as it is drawn now.</summary>
    private static IEnumerable<string> TextsOf(Window window)
    {
        var controls = window.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible)
            .Concat(window.GetLogicalDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible))
            .Distinct();
        foreach (var control in controls)
        {
            foreach (var text in TextsOf(control))
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    yield return text.Trim();
                }
            }
        }
    }

    private static IEnumerable<string?> TextsOf(Control control)
    {
        yield return AutomationProperties.GetName(control);
        yield return ToolTip.GetTip(control) as string;
        switch (control)
        {
            case TextBlock block:
                yield return block.Text;
                break;
            case TextBox box:
                yield return box.Watermark;
                break;
            case MatSettingRow row:
                yield return row.Title;
                yield return row.Description;
                break;
            case MatFormField field:
                yield return field.Label;
                yield return field.Hint;
                break;
            case Avalonia.Controls.Primitives.HeaderedContentControl headered:
                yield return headered.Header as string;
                yield return headered.Content as string;
                break;
            case ContentControl content:
                yield return content.Content as string;
                break;
        }
    }
}
