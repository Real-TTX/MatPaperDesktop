using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using MatDesktop;
using MatPaper.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Models;

namespace MatPaper.Pages;

/// <summary>The saved searches of the library: the table with what each one filters, the actions below (Zeigen, Neu, Bearbeiten, gap, Löschen).</summary>
public sealed class SearchesPage : UserControl
{
    private readonly PageFrame _frame = new(T("Gespeicherte Suchen", "Saved searches"), T("Eine Suche merkt sich Filter und Suchtext; sie steht im Menü und in der Bibliothek, also auf allen Computern.",
        "A search remembers filters and search text; it is in the menu and in the library, so on every computer."));
    private readonly EntryList<SavedSearch> _list;
    private readonly Button _show = Ui.Button("eye", T("Zeigen", "Show"), "MatButton.Primary");
    private readonly Button _add = Ui.Button("plus", T("Neu", "New"));
    private readonly Button _edit = Ui.Button("edit", T("Bearbeiten", "Edit"));
    private readonly Button _delete = Ui.Button("trash", T("Löschen", "Delete"), "MatButton.Danger");

    public SearchesPage()
    {
        _list = new EntryList<SavedSearch>(T("Suchen", "Search"), T("Gespeicherte Suchen", "Saved searches"), SearchService.List, (search, text) => EntryList<SavedSearch>.Has(search.Name, text), search => search.Id);
        _list.Table
            .AddColumn(T("Name", "Name"), "2*", search => DataTable<SavedSearch>.TextCell(search.Name, isStrong: true))
            .AddColumn(T("Filter", "Filters"), "4*", search => DataTable<SavedSearch>.TextCell(Describe(search), "Mat.TextMuted"))
            .AddColumn(T("Dokumente", "Documents"), "110", search => DataTable<SavedSearch>.TextCell(Formats.Count(DocumentService.Query(new DocumentQuery { Scope = search.Scope, Filter = search.Filter, PageSize = 1 }).Total)), alignRight: true);
        _list.Table.EmptyText = T("Noch keine gespeicherte Suche. Filtere die Dokumente und wähle „Als Suche speichern“.", "No saved search yet. Filter the documents and choose “Save as search”.");
        _list.Table.ItemActivated += (_, search) => Ui.MainOf(this)?.ShowSearch(search.Id);
        _list.Table.SelectionChanged += (_, _) => UpdateActions();
        _show.Click += (_, _) =>
        {
            if (_list.Table.SelectedItem is { } search)
            {
                Ui.MainOf(this)?.ShowSearch(search.Id);
            }
        };
        _add.Click += (_, _) => Ui.MainOf(this)?.ShowSearchForm(null, null);
        _edit.Click += (_, _) =>
        {
            if (_list.Table.SelectedItem is { } search)
            {
                Ui.MainOf(this)?.ShowSearchForm(search.Id, null);
            }
        };
        _delete.Click += async (_, _) =>
        {
            if (_list.Table.SelectedItem is { } search && await Dialogs.ConfirmDialog.AskAsync(Ui.WindowOf(this), F("„{0}“ löschen?", "Delete “{0}”?", search.Name),
                    T("Die Suche geht; die Dokumente bleiben.", "The search goes; the documents stay."), T("Löschen", "Delete"), isDestructive: true))
            {
                try
                {
                    await SearchService.DeleteAsync(search.Id);
                    ShowMessage(F("„{0}“ ist gelöscht.", "“{0}” is deleted.", search.Name), InfoSeverity.Success);
                }
                catch (BusinessException exception)
                {
                    ShowMessage(exception.Message, InfoSeverity.Error);
                }

                Refresh();
            }
        };
        ActionBar.SetSeparated(_delete, true);
        _frame.SetToolbar(_list.Toolbar);
        _frame.Body = _list.Table;
        _frame.SetFooter(new ActionBar { Children = { _show, _add, _edit, _delete } }, _list.Pager);
        Content = _frame;
        Ui.WhileShown(this, () => LibraryService.Changed += OnChanged, () => LibraryService.Changed -= OnChanged, Refresh);
    }

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    public void Refresh()
    {
        _list.Refresh();
        UpdateActions();
    }

    /// <summary>What a search filters, in words.</summary>
    public static string Describe(SavedSearch search)
    {
        var parts = new List<string>();
        parts.Add(search.Scope switch
        {
            DocumentScope.Inbox => T("im Eingang", "in the inbox"),
            DocumentScope.Recent => T("zuletzt hinzugefügt", "recently added"),
            DocumentScope.WithAmount => T("mit Betrag", "with amount"),
            _ => T("alle", "all"),
        });
        var filter = search.Filter;
        if (filter.Text.Length > 0)
        {
            parts.Add(F("„{0}“", "“{0}”", filter.Text));
        }

        if (filter.Correspondent is { } correspondent)
        {
            parts.Add(F("von {0}", "from {0}", correspondent));
        }

        if (filter.WithoutRecipient)
        {
            parts.Add(T("ohne Empfänger", "without recipient"));
        }
        else if (filter.Recipient is { } recipient)
        {
            parts.Add(F("für {0}", "for {0}", recipient));
        }

        if (filter.DocumentType is { } type)
        {
            parts.Add(type);
        }

        if (filter.Project is { } project)
        {
            parts.Add(F("Projekt {0}", "Project {0}", project));
        }

        parts.AddRange(filter.Tags.Select(tag => $"#{tag}"));
        if (filter.From is { } from || filter.To is not null)
        {
            parts.Add($"{filter.From?.ToString("d", CultureInfo.CurrentCulture) ?? "…"} – {filter.To?.ToString("d", CultureInfo.CurrentCulture) ?? "…"}");
        }

        return string.Join(" · ", parts);
    }

    private void OnChanged(object? sender, EventArgs e) => Ui.Post(Refresh);

    private void UpdateActions()
    {
        var chosen = _list.Table.SelectedItem;
        _show.IsEnabled = _edit.IsEnabled = chosen is not null;
        _delete.IsEnabled = chosen is not null;
        _add.IsEnabled = LibraryService.Current is not null;
    }
}

/// <summary>Creates or edits a saved search: name, what it shows, the text and the names it filters by and a time span.</summary>
public sealed class SearchForm : UserControl
{
    private static string Any => T("Alle", "All");
    private static string[] Scopes => [T("Alle Dokumente", "All documents"), T("Im Eingang", "In the inbox"), T("Zuletzt hinzugefügt", "Recently added"), T("Mit Betrag", "With amount")];

    private readonly PageFrame _frame = new(T("Neue Suche", "New search"));
    private readonly FormFields _fields = new();
    private readonly TextBox _name = new();
    private readonly ComboBox _scope = new() { ItemsSource = Scopes, MinWidth = 240 };
    private readonly TextBox _text = new() { Watermark = T("Wörter im Titel, Text oder in den Namen", "Words in the title, text or names") };
    private readonly ComboBox _correspondent = new() { MinWidth = 240 };
    private readonly RecipientBox _recipient = new(Any) { MinWidth = 240 };
    private readonly MatFormField _recipientField;
    private readonly ComboBox _type = new() { MinWidth = 240 };
    private readonly ComboBox _project = new() { MinWidth = 240 };
    private readonly ComboBox _tag = new() { MinWidth = 240 };
    private readonly DateBox _from = new(T("Datum ab", "Date from"));
    private readonly DateBox _to = new(T("Datum bis", "Date to"));
    private readonly Button _save = Ui.Button("save", T("Speichern", "Save"), "MatButton.Primary");
    private readonly Button _back = Ui.Button("back", T("Zurück", "Back"));
    private readonly Button _delete = Ui.Button("trash", T("Löschen", "Delete"), "MatButton.Danger");
    private Guid? _id;

    public SearchForm()
    {
        AutomationProperties.SetName(_name, T("Name", "Name"));
        AutomationProperties.SetName(_scope, T("Zeigt", "Shows"));
        AutomationProperties.SetName(_text, T("Suchtext", "Search text"));
        AutomationProperties.SetName(_correspondent, T("Korrespondent", "Correspondent"));
        AutomationProperties.SetName(_recipient, T("Empfänger", "Recipient"));
        AutomationProperties.SetName(_type, T("Dokumenttyp", "Document type"));
        _recipientField = _fields.Add("Recipient", T("Empfänger", "Recipient"), _recipient);
        AutomationProperties.SetName(_project, T("Projekt", "Project"));
        AutomationProperties.SetName(_tag, T("Tag", "Tag"));
        var body = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                _fields.Add(nameof(SavedSearch.Name), T("Name", "Name"), _name, T("So heißt die Suche im Menü.", "The name of the search in the menu.")),
                FormFields.Pair(_fields.Add(nameof(SavedSearch.Scope), T("Zeigt", "Shows"), _scope), _fields.Add("Text", T("Suchtext", "Search text"), _text)),
                FormFields.Pair(_fields.Add("Correspondent", T("Korrespondent", "Correspondent"), _correspondent), _fields.Add("DocumentType", T("Dokumenttyp", "Document type"), _type)),
                _recipientField,
                FormFields.Pair(_fields.Add("Tag", T("Tag", "Tag"), _tag), _fields.Add("Project", T("Projekt", "Project"), _project)),
                FormFields.Pair(_fields.Add("From", T("Datum ab", "Date from"), _from), _fields.Add("To", T("Datum bis", "Date to"), _to)),
            },
        };
        _save.IsDefault = true;
        _save.Click += async (_, _) => await SaveAsync();
        _back.Click += (_, _) => Ui.MainOf(this)?.GoBack();
        _delete.Click += async (_, _) =>
        {
            if (_id is { } id && SearchService.Find(id) is { } search && await Dialogs.ConfirmDialog.AskAsync(Ui.WindowOf(this), F("„{0}“ löschen?", "Delete “{0}”?", search.Name),
                    T("Die Suche geht; die Dokumente bleiben.", "The search goes; the documents stay."), T("Löschen", "Delete"), isDestructive: true))
            {
                try
                {
                    await SearchService.DeleteAsync(id);
                    Closed?.Invoke(null);
                }
                catch (BusinessException exception)
                {
                    _frame.Message.Show(exception.Message, InfoSeverity.Error);
                }
            }
        };
        _frame.Body = PageFrame.FormBody(body, 760);
        _frame.SetFooter(PageFrame.FormActions(_save, _back, _delete));
        Content = _frame;
    }

    /// <summary>Called with the saved search (null after deleting it).</summary>
    public Action<SavedSearch?>? Closed { get; set; }

    internal TextBox NameBox => _name;

    internal RecipientBox RecipientBox => _recipient;

    internal Button SaveButton => _save;

    /// <summary>The search of <paramref name="id"/>, or a new one (with what the document list filters now: <paramref name="template"/>).</summary>
    public void Load(Guid? id, SavedSearch? template)
    {
        _fields.Clear();
        _frame.Message.Hide();
        var search = id is { } known ? SearchService.Find(known) : null;
        _id = search?.Id;
        var shown = search ?? template ?? new SavedSearch();
        _frame.TitleText.Text = search is null ? T("Neue Suche", "New search") : F("Suche „{0}“", "Search “{0}”", search.Name);
        _name.Text = search?.Name ?? "";
        _scope.SelectedIndex = (int)shown.Scope;
        _text.Text = shown.Filter.Text;
        Fill(_correspondent, CatalogKind.Correspondent, shown.Filter.Correspondent);
        _recipient.Fill(shown.Filter.Recipient, shown.Filter.WithoutRecipient);
        _recipientField.IsVisible = CatalogService.HasRecipients || shown.Filter.Recipient is not null || shown.Filter.WithoutRecipient;
        Fill(_type, CatalogKind.DocumentType, shown.Filter.DocumentType);
        Fill(_project, CatalogKind.Project, shown.Filter.Project);
        Fill(_tag, CatalogKind.Tag, shown.Filter.Tags.FirstOrDefault());
        _from.Value = shown.Filter.From;
        _to.Value = shown.Filter.To;
        _delete.IsVisible = search is not null;
    }

    private static void Fill(ComboBox box, CatalogKind kind, string? chosen)
    {
        var names = new List<string> { Any };
        names.AddRange(CatalogService.List(kind).Select(entry => entry.Name));
        if (chosen is not null && !names.Contains(chosen))
        {
            names.Add(chosen);
        }

        box.ItemsSource = names;
        box.SelectedIndex = chosen is null ? 0 : names.IndexOf(chosen);
    }

    private static string? Picked(ComboBox box) => box.SelectedIndex > 0 ? box.SelectedItem as string : null;

    private async Task SaveAsync()
    {
        _fields.Clear();
        _frame.Message.Hide();
        if (!_from.TryValue(out var from) || !_to.TryValue(out var to))
        {
            _fields.ShowError(_from.TryValue(out _) ? "To" : "From", T("Gib das Datum als TT.MM.JJJJ an, z. B. 01.01.2026.", "Enter the date as DD.MM.YYYY, e.g. 01.01.2026."));
            return;
        }

        try
        {
            var saved = await SearchService.SaveAsync(new SavedSearch
            {
                Id = _id ?? Guid.NewGuid(),
                Name = _name.Text ?? "",
                Scope = (DocumentScope)Math.Max(0, _scope.SelectedIndex),
                Filter = new DocumentFilter
                {
                    Text = (_text.Text ?? "").Trim(),
                    Correspondent = Picked(_correspondent),
                    Recipient = _recipient.Value,
                    WithoutRecipient = _recipient.IsNone,
                    DocumentType = Picked(_type),
                    Project = Picked(_project),
                    Tags = Picked(_tag) is { } tag ? [tag] : [],
                    From = from,
                    To = to,
                },
            });
            Closed?.Invoke(saved);
        }
        catch (BusinessException exception)
        {
            if (!_fields.ShowError(exception.Field, exception.Message))
            {
                _frame.Message.Show(exception.Message, InfoSeverity.Error);
            }
        }
    }
}
