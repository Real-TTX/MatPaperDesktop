using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using MatDesktop;
using MatPaper.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Models;
using MatPaper.Dialogs;

namespace MatPaper.Pages;

/// <summary>
/// The documents of the open library: all, the inbox, the newest, those with an amount, the documents of a correspondent, recipient, type, tag or project, or a saved search.
/// The toolbar above filters (search in the text, correspondent, recipient – once the library has one –, type, tag, time) and sorts and switches between tiles and a list; below the list the actions on
/// the chosen documents (Öffnen, Übernehmen, Tag …, Im Ordner zeigen, gap, Papierkorb) and the pages. Files dropped on the page are added to the inbox; documents
/// dragged onto a tag in the menu get that tag.
/// </summary>
public sealed class DocumentsPage : UserControl
{
    private static string AllCorrespondents => T("Alle Korrespondenten", "All correspondents");
    private static string AllTypes => T("Alle Typen", "All types");
    private static string AllTags => T("Alle Tags", "All tags");
    private static string[] Periods => [T("Jeder Zeitraum", "Any time"), T("Dieses Jahr", "This year"), T("Letztes Jahr", "Last year"), T("Letzte 30 Tage", "Last 30 days"), T("Letzte 12 Monate", "Last 12 months")];
    private static string[] Sorts => [T("Neu hinzugefügt", "Newly added"), T("Datum: neueste zuerst", "Date: newest first"), T("Datum: älteste zuerst", "Date: oldest first"), T("Titel", "Title"), T("Korrespondent", "Correspondent"), T("Betrag", "Amount")];

    private readonly PageFrame _frame = new(T("Alle Dokumente", "All documents"));
    private readonly ListToolbar _toolbar = new(T("In Dokumenten suchen (Titel, Text, Namen)", "Search documents (title, text, names)"));
    private readonly ComboBox _correspondent;
    private readonly RecipientBox _recipient = new(T("Alle Empfänger", "All recipients")) { MinWidth = 160 };
    private readonly ComboBox _type;
    private readonly ComboBox _tag;
    private readonly ComboBox _period;
    private readonly ComboBox _sort;
    private readonly ComboBox _inboxView;
    private readonly ToggleButton _listToggle = new() { Content = new MatIcon { Icon = "list", Size = 16 } };
    private readonly Button _saveSearch = Ui.Button("filter", T("Als Suche speichern", "Save as search"));
    private readonly ListBox _documents = new() { SelectionMode = SelectionMode.Multiple };
    private readonly Border _listHeader = new();
    private readonly TextBlock _empty = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
    private readonly Pager _pager = new(hideWhenSingle: true);
    private readonly Button _open = Ui.Button("eye", T("Öffnen", "Open"), "MatButton.Primary");
    private readonly Button _review = Ui.Button("check", T("Übernehmen", "Confirm"));
    private readonly Button _addTag = Ui.Button("tag", T("Tag …", "Tag …"));
    private readonly Button _openFile = Ui.Button("external", T("Mit Programm öffnen", "Open with program"));
    private readonly Button _reveal = Ui.Button("folder-open", T("Im Ordner zeigen", "Show in folder"));
    private readonly Button _export = Ui.Button("export", T("Exportieren …", "Export …"));
    private readonly Button _trash = Ui.Button("trash", T("Papierkorb", "Trash"), "MatButton.Danger");
    private readonly Button _block = Ui.Button("x-circle", T("Löschen und sperren", "Delete and block"), "MatButton.Danger");
    private readonly Button _add = Ui.Button("upload", T("Hinzufügen", "Add"), "MatButton.Primary");
    private readonly Controls.Spinner _working = new() { Width = 16, Height = 16, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private DocumentQuery _query = new();
    private string _title = T("Alle Dokumente", "All documents");
    private Guid? _searchId;
    private bool _refreshPosted;
    private bool _filling;
    private bool _hasRecipients;

    public DocumentsPage()
    {
        _correspondent = _toolbar.AddChoice(T("Korrespondent", "Correspondent"), [AllCorrespondents], 190);
        _toolbar.AddChoice(_recipient, T("Empfänger", "Recipient"));
        _type = _toolbar.AddChoice(T("Dokumenttyp", "Document type"), [AllTypes], 150);
        _tag = _toolbar.AddChoice(T("Tag", "Tag"), [AllTags], 140);
        _period = _toolbar.AddChoice(T("Zeitraum", "Period"), Periods, 150);
        _sort = _toolbar.AddChoice(T("Sortierung", "Sort order"), Sorts, 190);
        _inboxView = _toolbar.AddChoice(T("Eingang", "Inbox"), [T("Wartend", "Waiting"), T("Ignoriert", "Ignored")], 130);
        _inboxView.IsVisible = false;
        _listToggle.Themed("MatButton.Icon");
        AutomationProperties.SetName(_listToggle, T("Als Liste zeigen", "Show as list"));
        ToolTip.SetTip(_listToggle, T("Liste oder Kacheln", "List or tiles"));
        _listToggle.IsChecked = SettingsService.Get().ListView;
        _listToggle.IsCheckedChanged += (_, _) =>
        {
            SettingsService.Remember(settings => settings with { ListView = _listToggle.IsChecked == true });
            ApplyView();
            Load();
        };
        _toolbar.AddItem(_listToggle);
        _toolbar.AddItem(_saveSearch);
        _toolbar.Changed += (_, _) =>
        {
            if (!_filling)
            {
                _query = _query with { Page = 1 };
                Load();
            }
        };
        _pager.PageChanged += (_, index) =>
        {
            _query = _query with { Page = index + 1 };
            Load();
        };

        _documents.Themed("MatList");
        _documents.Background = Brushes.Transparent;
        _documents.ItemTemplate = new FuncDataTemplate<DocumentRecord>((document, _) => document is null ? new Panel() : IsList ? Row(document, _hasRecipients) : Tile(document), supportsRecycling: false);
        _documents.SelectionChanged += (_, _) => UpdateActions();
        _documents.DoubleTapped += (_, e) =>
        {
            if (e.Source is Visual visual && visual.FindAncestorOfType<ListBoxItem>() is { DataContext: DocumentRecord document })
            {
                OpenDocument(document);
            }
        };
        _documents.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _documents.SelectedItem is DocumentRecord document)
            {
                e.Handled = true;
                OpenDocument(document);
            }
            else if (e.Key == Key.Delete && _trash.IsEnabled)
            {
                e.Handled = true;
                _ = TrashAsync();
            }
        };
        AutomationProperties.SetName(_documents, T("Dokumente", "Documents"));
        AllowDrag();

        _empty.Themed("MatText.Muted");
        _listHeader.Child = ListHeader(_hasRecipients);
        _listHeader.Use(Border.BackgroundProperty, "Mat.Surface2");
        _listHeader.Use(Border.BorderBrushProperty, "Mat.Border");
        _listHeader.BorderThickness = new Thickness(0, 0, 0, 1);
        var body = new DockPanel { Children = { Ui.Docked(_listHeader, Dock.Top), new Panel { Children = { _documents, _empty } } } };
        var card = new Border { Child = body, ClipToBounds = true, Padding = new Thickness(0) }.Themed("MatCard");

        _open.Click += (_, _) =>
        {
            if (Chosen.FirstOrDefault() is { } document)
            {
                OpenDocument(document);
            }
        };
        _review.Click += async (_, _) => await RunAsync(async () =>
        {
            var count = await DocumentService.ReviewAsync([.. Chosen.Select(document => document.Id)]);
            return count == 1 ? T("1 Dokument übernommen und abgelegt.", "1 document confirmed and filed.") : F("{0} Dokumente übernommen und abgelegt.", "{0} documents confirmed and filed.", count);
        });
        _addTag.Click += async (_, _) => await AddTagAsync();
        _openFile.Click += async (_, _) => await OpenFileAsync(reveal: false);
        _reveal.Click += async (_, _) => await OpenFileAsync(reveal: true);
        _export.Click += async (_, _) => await ExportAsync();
        _trash.Click += async (_, _) => await TrashAsync();
        _block.Click += async (_, _) => await BlockAsync();
        _add.Click += async (_, _) => await AddFilesAsync(await FilePicker.PickDocumentsAsync(this, T("Dokumente hinzufügen", "Add documents")));
        _saveSearch.Click += (_, _) => Ui.MainOf(this)?.ShowSearchForm(_searchId, _searchId is null ? new SavedSearch { Scope = _query.Scope, Filter = CurrentFilter() } : null);
        ActionBar.SetSeparated(_trash, true);
        _frame.AddHeaderButton(_working);
        _frame.AddHeaderButton(_export);
        _frame.AddHeaderButton(_add);
        _frame.SetToolbar(_toolbar);
        _frame.Body = card;
        _frame.SetFooter(new ActionBar { Children = { _open, _review, _addTag, _openFile, _reveal, _trash, _block } }, _pager);
        Content = _frame;

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) && LibraryService.CanWrite ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            if (e.DataTransfer.TryGetFiles() is { } items)
            {
                e.Handled = true;
                await AddFilesAsync([.. items.Select(item => item.TryGetLocalPath()).OfType<string>()]);
            }
        });

        ApplyView();
        Ui.WhileShown(this, Subscribe, Unsubscribe, Reload);
    }

    public DocumentQuery Query => _query;

    internal ListBox List => _documents;

    internal ListToolbar Toolbar => _toolbar;

    internal ComboBox InboxView => _inboxView;

    internal Button ReviewButton => _review;

    internal Button TrashButton => _trash;

    internal Button BlockButton => _block;

    internal Button ExportButton => _export;

    internal Pager Pager => _pager;

    internal RecipientBox RecipientFilter => _recipient;

    internal IReadOnlyList<DocumentRecord> Chosen => [.. _documents.SelectedItems?.OfType<DocumentRecord>() ?? []];

    private bool IsList => _listToggle.IsChecked == true;

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    /// <summary>Takes tiles or list from the settings (the snapshot switches them).</summary>
    public void ApplyListSetting() => _listToggle.IsChecked = SettingsService.Get().ListView;

    /// <summary>Shows a view of the library: a scope, a name of the catalog, or a saved search.</summary>
    public void Show(DocumentScope scope, (CatalogKind Kind, string Name)? name = null, SavedSearch? search = null)
    {
        _frame.Message.Hide();
        _searchId = search?.Id;
        var filter = search?.Filter ?? new DocumentFilter();
        if (name is { } chosen)
        {
            filter = chosen.Kind switch
            {
                CatalogKind.Correspondent => filter with { Correspondent = chosen.Name },
                CatalogKind.DocumentType => filter with { DocumentType = chosen.Name },
                CatalogKind.Tag => filter with { Tags = [chosen.Name] },
                CatalogKind.Recipient => filter with { Recipient = chosen.Name },
                _ => filter with { Project = chosen.Name },
            };
        }

        _title = search?.Name ?? name?.Name ?? scope switch
        {
            DocumentScope.Inbox or DocumentScope.Ignored => T("Eingang", "Inbox"),
            DocumentScope.Recent => T("Zuletzt hinzugefügt", "Recently added"),
            DocumentScope.WithAmount => T("Mit Betrag", "With amount"),
            _ => T("Alle Dokumente", "All documents"),
        };
        _query = new DocumentQuery { Scope = search?.Scope ?? scope, Filter = filter, Sort = scope == DocumentScope.Inbox ? DocumentSort.Added : _query.Sort };

        // MatPaper's inbox has its ignored documents beside the waiting ones
        _filling = true;
        _inboxView.IsVisible = search is null && name is null && scope is DocumentScope.Inbox or DocumentScope.Ignored && DocumentService.HasLibraryInbox;
        _inboxView.SelectedIndex = scope == DocumentScope.Ignored ? 1 : 0;
        _filling = false;
        _saveSearch.Content = new IconLabel { Icon = "filter", Text = search is null ? T("Als Suche speichern", "Save as search") : T("Suche bearbeiten", "Edit search") };
        FillChoices(filter);
        _documents.SelectedItems?.Clear();
        Load();
    }

    /// <summary>Loads the page again (after a change).</summary>
    public void Reload()
    {
        FillChoices(CurrentFilter());
        Load();
    }

    /// <summary>Runs a change and shows what it did (or why it could not).</summary>
    public async Task RunAsync(Func<Task<string>> change)
    {
        _working.IsVisible = true;
        try
        {
            ShowMessage(await change(), InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            ShowMessage(exception.Message, InfoSeverity.Error);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Core.Platform.StorageException)
        {
            ShowMessage(F("Das ging nicht: {0}", "That didn’t work: {0}", exception.Message), InfoSeverity.Error);
        }
        finally
        {
            _working.IsVisible = false;
            Load();
        }
    }

    /// <summary>Adds files (and folders) to the inbox.</summary>
    public async Task AddFilesAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        await RunAsync(async () =>
        {
            var result = await ImportService.AddAsync(paths);
            return ImportPage.Describe(result);
        });
    }

    private DocumentFilter CurrentFilter()
    {
        var filter = _query.Filter with
        {
            Text = _toolbar.SearchText,
            Correspondent = Picked(_correspondent) ?? (_correspondent.IsEnabled ? null : _query.Filter.Correspondent),
            Recipient = _recipient.IsVisible ? _recipient.Value : _query.Filter.Recipient,
            WithoutRecipient = _recipient.IsVisible ? _recipient.IsNone : _query.Filter.WithoutRecipient,
            DocumentType = Picked(_type) ?? (_type.IsEnabled ? null : _query.Filter.DocumentType),
            Tags = Picked(_tag) is { } tag ? [tag] : _tag.IsEnabled ? [] : _query.Filter.Tags,
        };
        var today = DateOnly.FromDateTime(Core.Infrastructure.AppClock.Now.LocalDateTime);
        return _period.SelectedIndex switch
        {
            1 => filter with { From = new DateOnly(today.Year, 1, 1), To = new DateOnly(today.Year, 12, 31) },
            2 => filter with { From = new DateOnly(today.Year - 1, 1, 1), To = new DateOnly(today.Year - 1, 12, 31) },
            3 => filter with { From = today.AddDays(-30), To = today },
            4 => filter with { From = today.AddMonths(-12), To = today },
            _ => _searchId is not null ? filter : filter with { From = null, To = null },
        };
    }

    private static string? Picked(ComboBox box) => box.SelectedIndex > 0 && box.SelectedItem is string name ? name : null;

    /// <summary>The choices of the toolbar: the names of the library; a name the view is about is fixed (the page of a correspondent filters by it).</summary>
    private void FillChoices(DocumentFilter filter)
    {
        _filling = true;
        try
        {
            Fill(_correspondent, CatalogKind.Correspondent, filter.Correspondent, AllCorrespondents);
            _recipient.Fill(filter.Recipient, filter.WithoutRecipient);
            _recipient.IsVisible = CatalogService.HasRecipients || filter.Recipient is not null || filter.WithoutRecipient;
            Fill(_type, CatalogKind.DocumentType, filter.DocumentType, AllTypes);
            Fill(_tag, CatalogKind.Tag, filter.Tags.FirstOrDefault(), AllTags);
            _sort.SelectedIndex = (int)_query.Sort;
            _period.SelectedIndex = 0;
        }
        finally
        {
            _filling = false;
        }

        void Fill(ComboBox box, CatalogKind kind, string? chosen, string all)
        {
            var names = new List<string> { all };
            names.AddRange(CatalogService.List(kind).Select(entry => entry.Name));
            if (chosen is not null && !names.Contains(chosen))
            {
                names.Add(chosen);
            }

            box.ItemsSource = names;
            box.SelectedIndex = chosen is null ? 0 : names.IndexOf(chosen);
        }
    }

    private void Load()
    {
        if (_filling)
        {
            return;
        }

        if (_inboxView.IsVisible)
        {
            _query = _query with { Scope = _inboxView.SelectedIndex == 1 ? DocumentScope.Ignored : DocumentScope.Inbox };
        }

        if (_hasRecipients != CatalogService.HasRecipients)
        {
            _hasRecipients = !_hasRecipients;
            _listHeader.Child = ListHeader(_hasRecipients);
        }

        var query = _query with { Filter = CurrentFilter(), Sort = (DocumentSort)Math.Max(0, _sort.SelectedIndex), PageSize = IsList ? 100 : 60 };
        var page = DocumentService.Query(query);
        var chosenIds = Chosen.Select(document => document.Id).ToHashSet();
        _documents.ItemsSource = page.Items;
        foreach (var document in page.Items.Where(document => chosenIds.Contains(document.Id)))
        {
            _documents.SelectedItems?.Add(document);
        }

        _pager.Show(page.Page - 1, page.PageCount, page.Total, page.PageSize);
        var hasLibrary = LibraryService.Current is not null;
        _empty.IsVisible = page.Total == 0;
        _empty.Text = !hasLibrary
            ? T("Noch keine Bibliothek. Lege unter Bibliotheken eine an – einen Ordner, eine Freigabe der NAS oder einen MatPaper-Server.",
                "No library yet. Create one under Libraries – a folder, a share on the NAS or a MatPaper server.")
            : query.Scope == DocumentScope.Ignored && query.Filter.IsEmpty
                ? T("Kein ignoriertes Dokument. Was du im Eingang ignorierst, bietet der MatPaper-Server nicht wieder an – hier holst du es zurück.",
                    "No ignored document. What you ignore in the inbox, the MatPaper server doesn’t offer again – here you bring it back.")
            : query.Scope == DocumentScope.Inbox && query.Filter.IsEmpty
                ? T("Der Eingang ist leer. Ziehe Dokumente hierher oder füge sie mit „Hinzufügen“ hinzu.", "The inbox is empty. Drag documents here or add them with “Add”.")
                : query.Filter.IsEmpty ? T("Noch keine Dokumente. Ziehe Dateien hierher oder füge sie mit „Hinzufügen“ hinzu.", "No documents yet. Drag files here or add them with “Add”.")
                    : T("Keine Dokumente passen dazu.", "No documents match.");
        _frame.TitleText.Text = _title;
        _frame.Subtitle = Summary(query, page.Total);
        _frame.ShowTools(hasLibrary);
        UpdateActions();
    }

    /// <summary>"12 Dokumente · 1.424,50 EUR" – the sum of the amounts of the whole list, never only of a page.</summary>
    private static string Summary(DocumentQuery query, int total)
    {
        var text = total == 1 ? T("1 Dokument", "1 document") : F("{0} Dokumente", "{0} documents", Formats.Count(total));
        var totals = DocumentService.Totals(query);
        if (totals.Count > 0)
        {
            text += " · " + string.Join(" · ", totals.Select(sum => F("{0} {1} ({2} mit Betrag)", "{0} {1} ({2} with amount)", sum.Gross.ToString("N2", CultureInfo.CurrentCulture), sum.Currency, Formats.Count(sum.Count))));
        }

        return text;
    }

    private void ApplyView()
    {
        _listHeader.IsVisible = IsList;
        _documents.ItemsPanel = IsList
            ? new FuncTemplate<Panel?>(() => new VirtualizingStackPanel())
            : new FuncTemplate<Panel?>(() => new WrapPanel { Margin = new Thickness(8) });
        _documents.ItemContainerTheme = new ControlTheme(typeof(ListBoxItem))
        {
            BasedOn = Ui.Theme(IsList ? "MatChoiceRow" : "MatCardRow"),
            Setters =
            {
                new Setter(MarginProperty, IsList ? new Thickness(6, 0, 6, 1) : new Thickness(6)),
                new Setter(PaddingProperty, IsList ? new Thickness(10, 0) : new Thickness(10)),
            },
        };
        _documents.Padding = IsList ? new Thickness(0, 4) : new Thickness(0);
        AutomationProperties.SetName(_listToggle, IsList ? T("Als Kacheln zeigen", "Show as tiles") : T("Als Liste zeigen", "Show as list"));
    }

    private void UpdateActions()
    {
        var chosen = Chosen;
        var canWrite = LibraryService.CanWrite;
        _open.IsEnabled = chosen.Count == 1;
        _review.IsVisible = DocumentService.CanChangeFiling;
        _review.IsEnabled = canWrite && chosen.Any(document => !document.Meta.Reviewed && !document.IsIgnored && document.CanEdit && document.Remote?.IsBeingRead != true);
        _addTag.IsEnabled = canWrite && chosen.Count > 0;
        _openFile.IsEnabled = chosen.Count == 1;
        _reveal.IsVisible = LibraryService.CurrentRoot is not null;
        _reveal.IsEnabled = chosen.Count == 1;
        _export.IsEnabled = LibraryService.Current is not null && (chosen.Count > 0 || _documents.ItemCount > 0);
        ToolTip.SetTip(_export, chosen.Count > 0 ? T("Die gewählten Dokumente in einen Ordner kopieren", "Copy the chosen documents into a folder") : T("Alle Dokumente dieser Liste in einen Ordner kopieren", "Copy all documents of this list into a folder"));
        _trash.IsVisible = DocumentService.CanDelete;
        _trash.IsEnabled = canWrite && chosen.Count > 0 && chosen.All(document => document.IsOwner) && !AccessPolicy.IsDeleteDisabled;
        _trash.Content = new IconLabel { Icon = "trash", Text = DocumentService.HasTrash ? T("Papierkorb", "Trash") : T("Löschen", "Delete") };
        _block.IsVisible = DocumentService.CanBlock;
        _block.IsEnabled = _trash.IsEnabled;
        _add.IsEnabled = canWrite;
    }

    /// <summary>"Exportieren …": the chosen documents (none chosen: the whole list, every page) into a folder, by the library's template, with metadata files and a CSV list.</summary>
    private async Task ExportAsync()
    {
        var chosen = Chosen;
        var ids = chosen.Count > 0
            ? chosen.Select(document => document.Id).ToList()
            : DocumentService.QueryIds(_query with { Filter = CurrentFilter(), Sort = (DocumentSort)Math.Max(0, _sort.SelectedIndex) });
        if (await FolderPicker.PickAsync(this, ids.Count == 1 ? T("Ordner für das Dokument wählen", "Choose a folder for the document") : F("Ordner für {0} Dokumente wählen", "Choose a folder for {0} documents", ids.Count)) is not { } folder)
        {
            return;
        }

        await RunAsync(async () => TaskTexts.Describe(await ExportService.ExportAsync(ids, folder), folder));
    }

    private void OpenDocument(DocumentRecord document)
    {
        var all = _documents.ItemsSource as IReadOnlyList<DocumentRecord> ?? [document];
        Ui.MainOf(this)?.ShowDocument(document.Id, all.Select(each => each.Id).ToList());
    }

    private async Task AddTagAsync()
    {
        var tags = CatalogService.List(CatalogKind.Tag);
        var entries = tags.Select(tag => new ChoiceEntry(tag.Name, "tag", tag.Name, tag.DocumentCount == 1 ? T("1 Dokument", "1 document") : F("{0} Dokumente", "{0} documents", Formats.Count(tag.DocumentCount)))).ToList();
        if (entries.Count == 0)
        {
            ShowMessage(T("Die Bibliothek hat noch keine Tags. Lege unter Tags einen an.", "The library has no tags yet. Create one under Tags."), InfoSeverity.Info);
            return;
        }

        if (await ChooseDialog.ShowAsync(Ui.WindowOf(this), T("Tag hinzufügen", "Add tag"), T("Hinzufügen", "Add"), entries) is { } tag)
        {
            var ids = Chosen.Select(document => document.Id).ToList();
            await RunAsync(async () =>
            {
                await DocumentService.ChangeTagAsync(ids, tag, add: true);
                return ids.Count == 1 ? F("„{0}“ an 1 Dokument.", "“{0}” added to 1 document.", tag) : F("„{0}“ an {1} Dokumente.", "“{0}” added to {1} documents.", tag, ids.Count);
            });
        }
    }

    private async Task OpenFileAsync(bool reveal)
    {
        if (Chosen.FirstOrDefault() is not { } document)
        {
            return;
        }

        try
        {
            var local = await DocumentService.GetLocalFileAsync(document.Id);
            if (reveal)
            {
                Core.Platform.FileSystemActions.Reveal(local);
            }
            else
            {
                Core.Platform.FileSystemActions.Open(local);
            }
        }
        catch (BusinessException exception)
        {
            ShowMessage(exception.Message, InfoSeverity.Error);
        }
    }

    private async Task TrashAsync()
    {
        var chosen = Chosen;
        if (chosen.Count == 0)
        {
            return;
        }

        var what = chosen.Count == 1 ? F("„{0}“", "“{0}”", chosen[0].DisplayTitle) : F("{0} Dokumente", "{0} documents", chosen.Count);
        if (!await DeleteQuestions.AskTrashAsync(this, what, chosen.Count > 1))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await DocumentService.TrashAsync([.. chosen.Select(document => document.Id)]);
            return DocumentService.HasTrash ? F("{0} im Papierkorb.", "{0} moved to the trash.", what) : F("{0} gelöscht.", "{0} deleted.", what);
        });
    }

    private async Task BlockAsync()
    {
        var chosen = Chosen;
        if (chosen.Count == 0)
        {
            return;
        }

        var what = chosen.Count == 1 ? F("„{0}“", "“{0}”", chosen[0].DisplayTitle) : F("{0} Dokumente", "{0} documents", chosen.Count);
        if (!await DeleteQuestions.AskBlockAsync(this, what))
        {
            return;
        }

        await RunAsync(async () =>
        {
            await DocumentService.BlockAsync([.. chosen.Select(document => document.Id)]);
            return F("{0} gelöscht und gesperrt.", "{0} deleted and blocked.", what);
        });
    }

    private void AllowDrag()
    {
        Point? start = null;
        _documents.AddHandler(PointerPressedEvent, (_, e) => start = e.GetCurrentPoint(_documents).Properties.IsLeftButtonPressed ? e.GetPosition(_documents) : null, RoutingStrategies.Tunnel);
        _documents.AddHandler(PointerReleasedEvent, (_, _) => start = null, RoutingStrategies.Tunnel);
        _documents.AddHandler(PointerMovedEvent, async (_, e) =>
        {
            if (start is not { } from || Chosen.Count == 0)
            {
                return;
            }

            var position = e.GetPosition(_documents);
            if (Math.Abs(position.X - from.X) < 10 && Math.Abs(position.Y - from.Y) < 10)
            {
                return;
            }

            start = null;
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(DocumentSidebar.DocumentIdsFormat, string.Join(",", Chosen.Select(document => document.Id))));
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Copy);
        }, RoutingStrategies.Tunnel);
    }

    private void Subscribe()
    {
        LibraryService.Changed += OnChanged;
        LibraryService.CurrentChanged += OnChanged;
        TextService.TextRead += OnTextRead;
    }

    private void Unsubscribe()
    {
        LibraryService.Changed -= OnChanged;
        LibraryService.CurrentChanged -= OnChanged;
        TextService.TextRead -= OnTextRead;
    }

    private void OnTextRead(object? sender, long id) => OnChanged(sender, EventArgs.Empty);

    private void OnChanged(object? sender, EventArgs e)
    {
        if (_refreshPosted)
        {
            return;
        }

        _refreshPosted = true;
        Ui.Post(() =>
        {
            _refreshPosted = false;
            Reload();
        });
    }

    // ---------------------------------------------------------------------------------------------------------------- tiles and rows

    private static Control Tile(DocumentRecord document)
    {
        var width = SettingsService.Get().ThumbnailSize;
        var picture = new Border { Width = width, Height = width * 1.33, CornerRadius = new CornerRadius(6), ClipToBounds = true, BorderThickness = new Thickness(1) };
        picture.Use(Border.BackgroundProperty, "Mat.Surface2");
        picture.Use(Border.BorderBrushProperty, "Mat.Border");
        var kind = Ui.Text(DocumentImages.KindLabel(document), "MatText.Muted", MatTokens.Type.FsLg, FontWeight.SemiBold);
        kind.HorizontalAlignment = HorizontalAlignment.Center;
        kind.VerticalAlignment = VerticalAlignment.Center;
        picture.Child = kind;
        _ = LoadThumbnailAsync(picture, document);

        var title = new TextBlock { Text = document.DisplayTitle, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = width, Margin = new Thickness(0, 8, 0, 0) };
        ToolTip.SetTip(title, document.DisplayTitle);
        var line = new TextBlock
        {
            Text = string.Join(" · ", new[] { document.Meta.Correspondent, document.Meta.Recipient is { } recipient ? F("Für {0}", "For {0}", recipient) : null, document.EffectiveDate.ToString("d", CultureInfo.CurrentCulture) }.Where(part => !string.IsNullOrEmpty(part))),
            FontSize = MatTokens.Type.FsXs,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = width,
        }.Themed("MatText.Muted");
        var panel = new StackPanel { Width = width, Children = { new Panel { Children = { picture, Badges(document) } }, title, line } };
        AutomationProperties.SetName(panel, document.DisplayTitle);
        return panel;
    }

    /// <summary>On a tile: "Eingang" while it waits, the amount, the first tags.</summary>
    private static Control Badges(DocumentRecord document)
    {
        var badges = new StackPanel { Orientation = Orientation.Vertical, Spacing = 4, Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        if (!document.Meta.Reviewed)
        {
            badges.Children.Add(new StatePill(T("Eingang", "Inbox"), "mail", Tone.Accent));
        }

        if (document.Meta.GrossAmount is { } gross)
        {
            badges.Children.Add(new StatePill($"{gross.ToString("N2", CultureInfo.CurrentCulture)} {document.Meta.Currency ?? "EUR"}", "currency", Tone.Muted));
        }

        return badges;
    }

    private static async Task LoadThumbnailAsync(Border picture, DocumentRecord document)
    {
        if (await DocumentImages.ThumbnailAsync(document) is { } bitmap)
        {
            picture.Child = new Image { Source = bitmap, Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top };
        }
    }

    /// <summary>The columns of the list; the recipient (after the correspondent) has one once the library has recipients, else it is 0 wide.</summary>
    private static ColumnDefinitions RowColumns(bool withRecipient) => new(withRecipient ? "36,3*,2*,2.1*,1.1*,90,1.6*,110" : "36,3*,2*,0,*,90,2*,110");

    private static Control ListHeader(bool withRecipient)
    {
        var grid = new Grid { ColumnDefinitions = RowColumns(withRecipient), Margin = new Thickness(16, 9, 16, 9) };
        var titles = new[] { "", T("Titel", "Title"), T("Korrespondent", "Correspondent"), withRecipient ? T("Empfänger", "Recipient") : "", T("Typ", "Type"), T("Datum", "Date"), T("Tags", "Tags"), T("Betrag", "Amount") };
        for (var index = 0; index < titles.Length; index++)
        {
            var text = new TextBlock { Text = titles[index], FontSize = MatTokens.Type.FsSm, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 12, 0) };
            text.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            if (index == titles.Length - 1)
            {
                text.HorizontalAlignment = HorizontalAlignment.Right;
            }

            grid.Children.Add(Ui.Cell(text, 0, index));
        }

        return grid;
    }

    private static Control Row(DocumentRecord document, bool withRecipient)
    {
        var grid = new Grid { ColumnDefinitions = RowColumns(withRecipient), MinHeight = 44 };
        var picture = new Border { Width = 26, Height = 34, CornerRadius = new CornerRadius(3), ClipToBounds = true, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        picture.Use(Border.BackgroundProperty, "Mat.Surface2");
        picture.Use(Border.BorderBrushProperty, "Mat.Border");
        _ = LoadThumbnailAsync(picture, document);
        grid.Children.Add(Ui.Cell(picture, 0, 0));

        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        title.Children.Add(new TextBlock { Text = document.DisplayTitle, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!document.Meta.Reviewed)
        {
            title.Children.Add(new TextBlock { Text = T("Im Eingang", "In the inbox"), FontSize = MatTokens.Type.FsXs }.Use(TextBlock.ForegroundProperty, "Mat.AccentText"));
        }

        grid.Children.Add(Ui.Cell(title, 0, 1));
        grid.Children.Add(Ui.Cell(Cell(document.Meta.Correspondent ?? "–"), 0, 2));
        if (withRecipient)
        {
            grid.Children.Add(Ui.Cell(Cell(document.Meta.Recipient ?? "–"), 0, 3));
        }

        grid.Children.Add(Ui.Cell(Cell(document.Meta.DocumentType ?? "–"), 0, 4));
        grid.Children.Add(Ui.Cell(Cell(document.EffectiveDate.ToString("d", CultureInfo.CurrentCulture)), 0, 5));
        var tags = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 12, 4) };
        var colours = CatalogService.List(CatalogKind.Tag).ToDictionary(entry => entry.Name, entry => entry.Color, StringComparer.CurrentCultureIgnoreCase);
        foreach (var tag in document.Meta.Tags.Take(3))
        {
            var chip = TagEditor.Chip(tag, colours.GetValueOrDefault(tag, ""));
            chip.Margin = new Thickness(0, 1, 4, 1);
            tags.Children.Add(chip);
        }

        grid.Children.Add(Ui.Cell(tags, 0, 6));
        var amount = Cell(document.Meta.GrossAmount is { } gross ? $"{gross.ToString("N2", CultureInfo.CurrentCulture)} {document.Meta.Currency ?? "EUR"}" : "");
        amount.HorizontalAlignment = HorizontalAlignment.Right;
        grid.Children.Add(Ui.Cell(amount, 0, 7));
        AutomationProperties.SetName(grid, document.DisplayTitle);
        return grid;
    }

    private static TextBlock Cell(string text) => new() { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
}
