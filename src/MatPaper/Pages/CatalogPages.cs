using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatPaper.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Models;
using MatPaper.Dialogs;

namespace MatPaper.Pages;

/// <summary>
/// The list of one kind of names – Korrespondenten, Empfänger, Dokumenttypen, Tags or Projekte – in one code: the toolbar (search, sort), the table (name, colour,
/// words that point to it, number of documents), the actions below (Dokumente zeigen, Neu, Bearbeiten, In MatPaper öffnen for its recipients, gap, Löschen) and
/// the pages.
/// </summary>
public sealed class CatalogPage : UserControl
{
    private static string[] Sorts => [T("Name", "Name"), T("Meiste Dokumente", "Most documents")];

    private readonly PageFrame _frame = new(T("Korrespondenten", "Correspondents"));
    private readonly EntryList<CatalogEntry> _list;
    private readonly ComboBox _sort;
    private readonly Button _show = Ui.Button("file-text", T("Dokumente zeigen", "Show documents"), "MatButton.Primary");
    private readonly Button _add = Ui.Button("plus", T("Neu", "New"));
    private readonly Button _edit = Ui.Button("edit", T("Bearbeiten", "Edit"));
    private readonly Button _web = Ui.Button("external", T("In MatPaper öffnen", "Open in MatPaper"));
    private readonly Button _delete = Ui.Button("trash", T("Löschen", "Delete"), "MatButton.Danger");
    private CatalogKind _kind;

    public CatalogPage()
    {
        _list = new EntryList<CatalogEntry>(T("Suchen", "Search"), T("Einträge", "Entries"), () => CatalogService.List(_kind),
            (entry, search) => EntryList<CatalogEntry>.Has(entry.Name, search) || EntryList<CatalogEntry>.Has(WordsOf(entry), search) || EntryList<CatalogEntry>.Has(entry.Notes, search),
            entry => entry.Name);
        _sort = _list.Toolbar.AddChoice(T("Sortierung", "Sort"), Sorts, 170);
        _list.Arrange = entries => _sort.SelectedIndex == 1
            ? entries.OrderByDescending(entry => entry.DocumentCount).ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            : entries.OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase);
        _list.Table
            .AddColumn("Name", "3*", NameCell)
            .AddColumn(T("Erkennen an", "Recognize by"), "3*", entry => DataTable<CatalogEntry>.TextCell(WordsOf(entry), "Mat.TextMuted"))
            .AddColumn(T("Dokumente", "Documents"), "110", entry => DataTable<CatalogEntry>.TextCell(Formats.Count(entry.DocumentCount)), alignRight: true);
        _list.Table.ItemActivated += (_, entry) => Ui.MainOf(this)?.ShowCatalogForm(_kind, entry.Name);
        _list.Table.SelectionChanged += (_, _) => UpdateActions();
        _show.Click += (_, _) =>
        {
            if (_list.Table.SelectedItem is { } entry)
            {
                Ui.MainOf(this)?.ShowName(_kind, entry.Name);
            }
        };
        _add.Click += (_, _) => Ui.MainOf(this)?.ShowCatalogForm(_kind, null);
        _edit.Click += (_, _) =>
        {
            if (_list.Table.SelectedItem is { } entry)
            {
                Ui.MainOf(this)?.ShowCatalogForm(_kind, entry.Name);
            }
        };
        _web.Click += (_, _) =>
        {
            if (CatalogService.WebPage(_kind) is { } url)
            {
                Ui.OpenExternal(url);
            }
        };
        _delete.Click += async (_, _) =>
        {
            if (_list.Table.SelectedItem is { } entry && await CatalogForm.ConfirmDeleteAsync(this, entry))
            {
                try
                {
                    await CatalogService.DeleteAsync(_kind, entry.Name);
                    ShowMessage(F("„{0}“ ist gelöscht – die Dokumente bleiben.", "“{0}” is deleted – the documents stay.", entry.Name), InfoSeverity.Success);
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
        _frame.SetFooter(new ActionBar { Children = { _show, _add, _edit, _web, _delete } }, _list.Pager);
        Content = _frame;
        Ui.WhileShown(this, () => LibraryService.Changed += OnChanged, () => LibraryService.Changed -= OnChanged, Refresh);
    }

    public CatalogKind Kind => _kind;

    internal DataTable<CatalogEntry> Table => _list.Table;

    internal Button WebButton => _web;

    /// <summary>What an entry is recognised by: the words of a correspondent or type, the other names of a recipient.</summary>
    private static string WordsOf(CatalogEntry entry) => entry.Kind == CatalogKind.Recipient ? string.Join(", ", entry.OtherNames) : entry.MatchPattern;

    public void Show(CatalogKind kind)
    {
        _kind = kind;
        _frame.TitleText.Text = CatalogService.KindPlural(kind);
        _frame.Subtitle = kind switch
        {
            CatalogKind.Correspondent => T("Von wem deine Dokumente kommen. Neue Dokumente bekommen den Korrespondenten, dessen Name oder Wörter im Text stehen.", "Who your documents come from. New documents get the correspondent whose name or words appear in the text."),
            CatalogKind.DocumentType => T("Rechnung, Vertrag, Bescheid … Der Typ ist Teil der Ablage und wird aus den Wörtern des Textes vorgeschlagen.", "Invoice, contract, notice … The type is part of the filing and is suggested from the words of the text."),
            CatalogKind.Tag => T("Schlagworte mit Farbe. Ein Dokument hat beliebig viele; ziehe Dokumente im Menü auf einen Tag.", "Tags with a color. A document can have any number of them; drag documents onto a tag in the menu."),
            CatalogKind.Recipient => T("Für wen deine Dokumente sind: deine Firmen und Personen.", "Who your documents are for: your companies and persons."),
            _ => T("Dokumente, die zu einem Vorhaben gehören – eine Renovierung, ein Umzug, ein Auftrag.", "Documents that belong to an undertaking – a renovation, a move, an order."),
        };
        _frame.Message.Hide();
        _list.Toolbar.SearchBox.Text = "";
        _list.Table.EmptyText = MatLanguage.IsGerman ? $"Noch keine {CatalogService.KindPlural(kind)}." : $"No {CatalogService.KindPlural(kind).ToLowerInvariant()} yet.";
        Refresh();
    }

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    public void Refresh()
    {
        _list.Refresh();
        UpdateActions();
        if (!CatalogService.CanEdit && LibraryService.Current is { Kind: LibraryKind.MatPaper })
        {
            _frame.Message.Show(F("Die {0} einer MatPaper-Bibliothek werden auf dem MatPaper-Server verwaltet.", "The {0} of a MatPaper library are managed on the MatPaper server.", MatLanguage.IsGerman ? CatalogService.KindPlural(_kind) : CatalogService.KindPlural(_kind).ToLowerInvariant()), InfoSeverity.Info);
        }
        else if (CatalogService.CanEdit && !CatalogService.CanEditKind(_kind))
        {
            _frame.Message.Show(CatalogForm.ReadOnlyReason(_kind, null), InfoSeverity.Info);
        }
    }

    private void OnChanged(object? sender, EventArgs e) => Ui.Post(Refresh);

    private void UpdateActions()
    {
        var chosen = _list.Table.SelectedItem;
        _show.IsEnabled = chosen is not null;
        _add.IsEnabled = CatalogService.CanEditKind(_kind);
        _web.IsVisible = CatalogService.WebPage(_kind) is not null;
        _edit.IsEnabled = chosen is not null;
        _delete.IsEnabled = chosen is not null && CatalogService.CanEditEntry(chosen) && !AccessPolicy.IsDeleteDisabled;
    }

    private Control NameCell(CatalogEntry entry)
    {
        Control mark = entry.Color.Length > 0 && Color.TryParse(entry.Color, out var color)
            ? new Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(color), Margin = new Thickness(4, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center }
            : new MatIcon { Icon = DocumentSidebar.IconOf(_kind), Size = 16, Margin = new Thickness(2, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = entry.Name, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        return new DockPanel { Children = { Ui.Docked(mark, Dock.Left), name } };
    }
}

/// <summary>
/// Creates or edits a correspondent, recipient, type, tag or project: name; a colour for tags and projects; the words that point to a correspondent or type; whether a
/// recipient is a company or a person, its other names and its address; notes. Only the fields of the kind show. A new name goes into every document that had the old one. In MatPaper a correspondent also has e-mail, phone and address, a project
/// "gemeinsam" and its owner; a document type is read-only for somebody who is no administrator, a project of somebody else too, a recipient for everybody.
/// </summary>
public sealed class CatalogForm : UserControl
{
    private static readonly string[] Palette = ["#c0392b", "#d35400", "#ef6c00", "#f9a825", "#2e7d32", "#00838f", "#1565c0", "#283593", "#6a1b9a", "#ad1457", "#5d4037", "#546e7a"];

    private readonly PageFrame _frame = new(T("Neuer Eintrag", "New entry"));
    private readonly FormFields _fields = new();
    private readonly TextBox _name = new();
    private readonly TextBox _color = new() { Watermark = "#2e7d32", MaxLength = 7 };
    private readonly WrapPanel _swatches = new();
    private readonly TextBox _match = new() { Watermark = "Stadtwerke, SWL" };
    private readonly ComboBox _recipientKind = new() { ItemsSource = new[] { T("Firma", "Company"), T("Person", "Person") }, MinWidth = 240 };
    private readonly TextBox _otherNames = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60 };
    private readonly TextBox _email = new() { Watermark = "info@stadtwerke.de" };
    private readonly TextBox _phone = new();
    private readonly TextBox _address = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60 };
    private readonly ToggleSwitch _common = new();
    private readonly TextBox _notes = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 80 };
    private readonly MatFormField _colorField;
    private readonly MatFormField _matchField;
    private readonly MatFormField _recipientKindField;
    private readonly MatFormField _otherNamesField;
    private readonly MatFormField _emailField;
    private readonly MatFormField _phoneField;
    private readonly MatFormField _addressField;
    private readonly MatFormField _notesField;
    private readonly Control _commonRow;
    private readonly TextBlock _usage = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _save = Ui.Button("save", T("Speichern", "Save"), "MatButton.Primary");
    private readonly Button _back = Ui.Button("back", T("Zurück", "Back"));
    private readonly Button _delete = Ui.Button("trash", T("Löschen", "Delete"), "MatButton.Danger");
    private CatalogKind _kind;
    private string? _original;
    private bool _canEdit;

    public CatalogForm()
    {
        AutomationProperties.SetName(_name, "Name");
        AutomationProperties.SetName(_color, T("Farbe", "Color"));
        AutomationProperties.SetName(_match, T("Erkennen an", "Recognize by"));
        AutomationProperties.SetName(_recipientKind, T("Art", "Kind"));
        AutomationProperties.SetName(_otherNames, T("Weitere Namen", "Other names"));
        AutomationProperties.SetName(_email, T("E-Mail", "Email"));
        AutomationProperties.SetName(_phone, T("Telefon", "Phone"));
        AutomationProperties.SetName(_address, T("Adresse", "Address"));
        AutomationProperties.SetName(_notes, T("Notizen", "Notes"));
        foreach (var swatch in Palette)
        {
            var color = Color.Parse(swatch);
            var button = new Button { Width = 26, Height = 26, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 6), Content = new Ellipse { Width = 18, Height = 18, Fill = new SolidColorBrush(color) } }.Themed("MatButton.Icon");
            AutomationProperties.SetName(button, F("Farbe {0}", "Color {0}", swatch));
            button.Click += (_, _) => _color.Text = swatch;
            _swatches.Children.Add(button);
        }

        _colorField = _fields.Add(nameof(CatalogInput.Color), T("Farbe", "Color"), new StackPanel { Spacing = 6, Children = { _swatches, _color } }, T("Leer: die Farbe von MatPaper.", "Empty: MatPaper’s color."));
        _matchField = _fields.Add(nameof(CatalogInput.MatchPattern), T("Erkennen an", "Recognize by"), _match, T("Wörter im Text, durch Komma getrennt. Leer: der Name selbst.", "Words in the text, separated by commas. Empty: the name itself."));
        _recipientKindField = _fields.Add(nameof(CatalogInput.IsPerson), T("Art", "Kind"), _recipientKind);
        _otherNamesField = _fields.Add(nameof(CatalogInput.OtherNames), T("Weitere Namen", "Other names"), _otherNames, T("So steht der Empfänger auch in Briefen, ein Name pro Zeile.", "How letters also name the recipient, one name per line."));
        _emailField = _fields.Add(nameof(CatalogInput.Email), T("E-Mail", "Email"), _email);
        _phoneField = _fields.Add(nameof(CatalogInput.Phone), T("Telefon", "Phone"), _phone);
        _addressField = _fields.Add(nameof(CatalogInput.Address), T("Adresse", "Address"), _address);
        _notesField = _fields.Add(nameof(CatalogInput.Notes), T("Notizen", "Notes"), _notes);
        _commonRow = FormFields.SwitchRow(T("Gemeinsam", "Shared"), T("Im gemeinsamen Bereich: jeder auf dem MatPaper-Server sieht das Projekt.", "In the shared area: everyone on the MatPaper server sees the project."), _common, isLast: true);
        _usage.Themed("MatText.Muted");
        var body = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                _fields.Add(nameof(CatalogInput.Name), "Name", _name),
                _recipientKindField,
                _colorField,
                _matchField,
                _otherNamesField,
                FormFields.Pair(_emailField, _phoneField),
                _addressField,
                _commonRow,
                _notesField,
                _usage,
            },
        };
        _save.IsDefault = true;
        _save.Click += async (_, _) => await SaveAsync();
        _back.Click += (_, _) => Ui.MainOf(this)?.GoBack();
        _delete.Click += async (_, _) =>
        {
            if (_original is not null && CatalogService.Find(_kind, _original) is { } entry && await ConfirmDeleteAsync(this, entry))
            {
                try
                {
                    await CatalogService.DeleteAsync(_kind, entry.Name);
                    Closed?.Invoke(null);
                }
                catch (BusinessException exception)
                {
                    _frame.Message.Show(exception.Message, InfoSeverity.Error);
                }
            }
        };
        _frame.Body = PageFrame.FormBody(body, 640);
        _frame.SetFooter(PageFrame.FormActions(_save, _back, _delete));
        Content = _frame;
    }

    /// <summary>Called with the saved entry (null after deleting it).</summary>
    public Action<CatalogEntry?>? Closed { get; set; }

    internal TextBox NameBox => _name;

    internal TextBox ColorBox => _color;

    internal TextBox MatchBox => _match;

    internal TextBox EmailBox => _email;

    internal ComboBox RecipientKindBox => _recipientKind;

    internal TextBox OtherNamesBox => _otherNames;

    internal TextBox PhoneBox => _phone;

    internal TextBox AddressBox => _address;

    internal TextBox NotesBox => _notes;

    internal ToggleSwitch CommonSwitch => _common;

    internal FormFields Fields => _fields;

    internal Button SaveButton => _save;

    internal Button DeleteButton => _delete;

    internal static Task<bool> ConfirmDeleteAsync(Control owner, CatalogEntry entry) => ConfirmDialog.AskAsync(Ui.WindowOf(owner), F("„{0}“ löschen?", "Delete “{0}”?", entry.Name),
        CatalogService.KeepsDocuments
            ? T("Der MatPaper-Server löscht den Eintrag, wie seine Seiten es tun: die Dokumente bleiben, wie sie sind.", "The MatPaper server deletes the entry the way its pages do: the documents stay as they are.")
            : entry.DocumentCount == 0
                ? T("Kein Dokument hat diesen Eintrag.", "No document has this entry.")
                : F("{0} ihn; die Dokumente selbst bleiben. Liegen sie nach der Ablagevorlage, ziehen sie um.", "{0} it; the documents themselves stay. If they are filed by the template, they move.",
                    entry.DocumentCount == 1 ? T("1 Dokument verliert", "1 document loses") : F("{0} Dokumente verlieren", "{0} documents lose", entry.DocumentCount)),
        T("Löschen", "Delete"), isDestructive: true);

    public void Load(CatalogKind kind, string? name)
    {
        _kind = kind;
        _original = name;
        _fields.Clear();
        _frame.Message.Hide();
        var entry = name is null ? null : CatalogService.Find(kind, name);
        var kindName = CatalogService.KindName(kind);
        var contacts = CatalogService.HasContacts;
        _frame.TitleText.Text = entry is null ? (kind == CatalogKind.Project ? T("Neues Projekt", "New project") : MatLanguage.IsGerman ? $"Neuer {kindName}" : $"New {kindName.ToLowerInvariant()}") : F("{0} „{1}“", "{0} “{1}”", kindName, entry.Name);
        _frame.Subtitle = entry is { Kind: CatalogKind.Project, Owner: { } owner } ? F("Gehört {0}", "Belongs to {0}", owner) + (entry.IsCommon ? T(" · gemeinsam", " · shared") : "") : "";
        _name.Text = entry?.Name ?? "";
        _color.Text = entry?.Color ?? "";
        _match.Text = entry?.MatchPattern ?? "";
        _recipientKind.SelectedIndex = entry?.IsPerson == true ? 1 : 0;
        _otherNames.Text = string.Join("\n", entry?.OtherNames ?? []);
        _email.Text = entry?.Email ?? "";
        _phone.Text = entry?.Phone ?? "";
        _address.Text = entry?.Address ?? "";
        _common.IsChecked = entry?.IsCommon == true;
        _notes.Text = entry?.Notes ?? "";
        _colorField.IsVisible = kind is CatalogKind.Tag or CatalogKind.Project;
        _colorField.Hint = contacts && kind == CatalogKind.Tag ? T("Leer: Grau.", "Empty: gray.") : T("Leer: die Farbe von MatPaper.", "Empty: MatPaper’s color.");
        _matchField.IsVisible = kind is CatalogKind.Correspondent or CatalogKind.DocumentType;
        _emailField.IsVisible = _phoneField.IsVisible = contacts && kind == CatalogKind.Correspondent;
        _addressField.IsVisible = kind == CatalogKind.Recipient || (contacts && kind == CatalogKind.Correspondent);
        _addressField.Hint = kind == CatalogKind.Recipient ? T("Daran werden Briefe erkannt.", "Letters are recognized by it.") : null;
        _recipientKindField.IsVisible = _otherNamesField.IsVisible = kind == CatalogKind.Recipient;
        _commonRow.IsVisible = contacts && kind == CatalogKind.Project;

        // MatPaper keeps notes only for correspondents
        _notesField.IsVisible = !contacts || kind is CatalogKind.Correspondent or CatalogKind.Recipient;
        _usage.Text = entry is null ? "" : entry.DocumentCount == 1 ? T("1 Dokument hat diesen Eintrag.", "1 document has this entry.") : CatalogService.KeepsDocuments
            ? F("{0} Dokumente haben diesen Eintrag. Ein neuer Name gilt auf dem MatPaper-Server sofort für sie alle.", "{0} documents have this entry. A new name applies to all of them on the MatPaper server right away.", Formats.Count(entry.DocumentCount))
            : F("{0} Dokumente haben diesen Eintrag. Ein neuer Name ändert sie alle.", "{0} documents have this entry. A new name changes all of them.", Formats.Count(entry.DocumentCount));
        _delete.IsVisible = entry is not null;
        _canEdit = entry is null ? CatalogService.CanEditKind(kind) : CatalogService.CanEditEntry(entry);
        _save.IsEnabled = _delete.IsEnabled = _canEdit;
        _name.IsReadOnly = _color.IsReadOnly = _match.IsReadOnly = _email.IsReadOnly = _phone.IsReadOnly = _address.IsReadOnly = _notes.IsReadOnly = !_canEdit;
        _otherNames.IsReadOnly = !_canEdit;
        _common.IsEnabled = _swatches.IsEnabled = _recipientKind.IsEnabled = _canEdit;
        if (!_canEdit)
        {
            // MatPaper tells only its administrators more than the name and the kind of a recipient
            _otherNamesField.IsVisible &= !string.IsNullOrEmpty(_otherNames.Text);
            _addressField.IsVisible &= kind != CatalogKind.Recipient || !string.IsNullOrEmpty(_address.Text);
            _notesField.IsVisible &= kind != CatalogKind.Recipient || !string.IsNullOrEmpty(_notes.Text);
            _frame.Message.Show(ReadOnlyReason(kind, entry), InfoSeverity.Info);
        }
    }

    /// <summary>Why the entry cannot be changed here.</summary>
    internal static string ReadOnlyReason(CatalogKind kind, CatalogEntry? entry) =>
        kind == CatalogKind.Recipient && LibraryService.Current is { Kind: LibraryKind.MatPaper }
            ? CatalogService.RecipientsManagedMessage
            : CatalogService.CanEdit && kind == CatalogKind.DocumentType && !CatalogService.CanEditKind(kind)
            ? T("Dokumenttypen verwaltet auf dem MatPaper-Server ein Administrator – du siehst sie hier nur.", "Document types are managed by an administrator on the MatPaper server – you can only view them here.")
            : CatalogService.CanEdit && entry is { CanEdit: false }
                ? F("Dieses Projekt ändert nur, wem es gehört ({0}), oder ein Administrator.", "Only the owner of this project ({0}) or an administrator can change it.", entry.Owner ?? T("jemand anderem", "someone else"))
                : T("In dieser Bibliothek lassen sich die Einträge nicht ändern (der MatPaper-Server verwaltet sie, oder sie kann nur gelesen werden).", "The entries can’t be changed in this library (the MatPaper server manages them, or it is read only).");

    private async Task SaveAsync()
    {
        _fields.Clear();
        _frame.Message.Hide();
        _save.IsEnabled = false;
        try
        {
            var saved = await CatalogService.SaveAsync(new CatalogInput
            {
                Kind = _kind,
                OriginalName = _original,
                Name = _name.Text ?? "",
                Color = _colorField.IsVisible ? _color.Text ?? "" : "",
                MatchPattern = _matchField.IsVisible ? _match.Text ?? "" : "",
                Notes = _notesField.IsVisible ? _notes.Text ?? "" : "",
                Email = _emailField.IsVisible ? _email.Text ?? "" : "",
                Phone = _phoneField.IsVisible ? _phone.Text ?? "" : "",
                Address = _addressField.IsVisible ? _address.Text ?? "" : "",
                OtherNames = _otherNamesField.IsVisible ? _otherNames.Text ?? "" : "",
                IsPerson = _recipientKindField.IsVisible && _recipientKind.SelectedIndex == 1,
                IsCommon = _commonRow.IsVisible && _common.IsChecked == true,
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
        finally
        {
            _save.IsEnabled = _canEdit;
        }
    }
}
