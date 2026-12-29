using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using MatPaper.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Models;
using MatPaper.Core.Sources;
using MatPaper.Dialogs;

namespace MatPaper.Pages;

/// <summary>
/// One document: its pages at the left (drawn as they come into view, zoom to fit or larger), its metadata at the right in tabs – Allgemein (title, date,
/// correspondent, type, project, tags, archive number), Rechnung (amounts, currency, invoice number, due date), Text (what was recognised) and Datei (where it lies,
/// where it will go, the original name, size, pages). A document in the inbox shows the suggestions of its text and "Übernehmen" (save and file it). The buttons:
/// Übernehmen / Speichern, Zurück, gap, Papierkorb; at the top the previous and next document of the list it came from (Alt+← →). In a MatPaper library title,
/// date, correspondent, type and project are read-only in an older MatPaper; a MatPaper of today fills its inbox itself: the card "Vom MatPaper-Server vorgeschlagen"
/// (its proposals, storage location, keep/refile, Neu analysieren, Texterkennung starten, Ignorieren / Wiederherstellen) replaces MatPaper's suggestions, each
/// field says by what it was recognised (<see cref="FieldReasonLine"/>), another recipient is saved at once and brings the values set up for it, the
/// Rechnung tab shows the e-invoice facts and saves its XML, the Datei tab owner, common area, storage location and the public links; a document MatPaper
/// lets the person only see is read-only.
/// </summary>
public sealed class DocumentPage : UserControl
{
    private const double MinZoom = 0.5;
    private const double MaxZoom = 3;

    private readonly PageFrame _frame = new(T("Dokument", "Document"));
    private readonly FormFields _fields = new();
    private readonly TabControl _tabs = new();
    private readonly TabItem _generalTab = new() { Header = T("Allgemein", "General") };
    private readonly TabItem _invoiceTab = new() { Header = T("Rechnung", "Invoice") };
    private readonly TabItem _textTab = new() { Header = T("Text", "Text") };
    private readonly TabItem _fileTab = new() { Header = T("Datei", "File") };
    private readonly TextBox _title = new();
    private readonly DateBox _date = new(T("Datum", "Date"));
    private readonly RecipientBox _recipient = new();
    private readonly NameBox _correspondent = new(CatalogKind.Correspondent, T("Korrespondent", "Correspondent"));
    private readonly NameBox _type = new(CatalogKind.DocumentType, T("Dokumenttyp", "Document type"));
    private readonly NameBox _project = new(CatalogKind.Project, T("Projekt", "Project"));
    private readonly TagEditor _tags = new();
    private readonly TextBox _asn = new() { Watermark = "–" };
    private readonly ComboBox _asnRange = new() { Width = 96, Margin = new Thickness(0, 0, 6, 0) };
    private IReadOnlyList<NumberRange> _ranges = [];
    private readonly TextBox _net = new() { Watermark = Money(0) };
    private readonly TextBox _tax = new() { Watermark = Money(0) };
    private readonly TextBox _gross = new() { Watermark = Money(0) };
    private readonly TextBox _currency = new() { Watermark = "EUR", MaxLength = 3 };
    private readonly TextBox _invoiceNumber = new();
    private readonly DateBox _due = new(T("Fällig am", "Due on"));
    private readonly TextBox _text = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 300 };
    private readonly StackPanel _fileFacts = new() { Spacing = 10 };
    private readonly TextBlock _plannedPath = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Border _suggestionCard = new() { IsVisible = false, Margin = new Thickness(0, 0, 0, 12) };
    private readonly TextBlock _suggestionText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Border _libraryCard = new() { IsVisible = false, Margin = new Thickness(0, 0, 0, 12) };
    private readonly MatIcon _libraryIcon = new() { Icon = "sparkles", Size = 16 };
    private readonly TextBlock _libraryTitle = new() { FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _libraryText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly WrapPanel _proposals = new();
    private readonly ComboBox _storageLocation = new() { MinWidth = 240 };
    private readonly ComboBox _filingMode = new() { MinWidth = 240, ItemsSource = new[] { T("Bleibt, wo die Datei liegt", "Stays where the file is"), T("Nach der Vorlage des Speicherorts ablegen", "File by the storage location’s template") }, SelectedIndex = 0 };
    private readonly StackPanel _takeOver = new() { Spacing = 4 };
    private readonly CheckBox _overwrite = new() { Content = T("Vorhandene Angaben überschreiben", "Overwrite existing details"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _analyze = Ui.Button("refresh", T("Neu analysieren", "Analyze again"));
    private readonly Button _startRecognition = Ui.Button("play", T("Texterkennung starten", "Start text recognition"));
    private readonly Button _ignore = Ui.Button("eye-off", T("Ignorieren", "Ignore"));
    private readonly Button _unignore = Ui.Button("restore", T("Wiederherstellen", "Restore"));
    private readonly StackPanel _invoiceFacts = new() { Spacing = 10 };
    private readonly Button _saveXml = Ui.Button("download", T("E-Rechnung (XML) speichern …", "Save e-invoice (XML) …"));
    private readonly StackPanel _sharePanel = new() { Spacing = 8, IsVisible = false };
    private readonly StackPanel _shareLinks = new() { Spacing = 6 };
    private readonly DateBox _shareExpires = new(T("Gültig bis", "Valid until"));
    private readonly Button _createLink = Ui.Button("link", T("Link erstellen", "Create link"));
    private readonly Button _nextAsn = IconButton("plus", T("Nächste freie Nummer", "Next free number"));
    private readonly MatFormField _asnField;
    private readonly MatFormField _recipientField;
    private readonly Dictionary<string, FieldReasonLine> _reasons = [];
    private readonly Dictionary<string, (Func<string> Get, Action<string> Set)> _values;
    private Dictionary<string, string> _filled = [];
    private string? _typedLocation;
    private bool _filling;
    private IReadOnlyList<StorageLocation> _locations = [];
    private int _libraryVersion;
    private readonly StackPanel _pages = new() { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16) };
    private readonly ScrollViewer _pageScroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
    private readonly TextBlock _zoomText = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 48, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _pageInfo = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _review = Ui.Button("check", T("Übernehmen", "Confirm"), "MatButton.Primary");
    private readonly Button _save = Ui.Button("save", T("Speichern", "Save"));
    private readonly Button _back = Ui.Button("back", T("Zurück", "Back"));
    private readonly Button _trash = Ui.Button("trash", T("Papierkorb", "Trash"), "MatButton.Danger");
    private readonly Button _web = Ui.Button("external", T("In MatPaper öffnen", "Open in MatPaper"));
    private readonly Button _block = Ui.Button("x-circle", T("Löschen und sperren", "Delete and block"), "MatButton.Danger");
    private readonly Button _previous = IconButton("chevron-left", T("Vorheriges Dokument (Alt+←)", "Previous document (Alt+←)"));
    private readonly Button _next = IconButton("chevron-right", T("Nächstes Dokument (Alt+→)", "Next document (Alt+→)"));
    private readonly Button _openFile = Ui.Button("external", T("Mit Programm öffnen", "Open with program"));
    private readonly Button _reveal = Ui.Button("folder-open", T("Im Ordner zeigen", "Show in folder"));
    private readonly Button _mail = Ui.Button("mail", T("Per Mail senden …", "Send by mail …"));
    private IReadOnlyList<long> _list = [];
    private DocumentRecord? _document;
    private DocumentSuggestion? _suggestion;
    private double _zoom = 1;
    private int _loadVersion;

    public DocumentPage()
    {
        AutomationProperties.SetName(_title, T("Titel", "Title"));
        AutomationProperties.SetName(_asn, T("Archivnummer", "Archive number"));
        AutomationProperties.SetName(_asnRange, T("Nummernkreis", "Number range"));
        AutomationProperties.SetName(_net, T("Netto", "Net"));
        AutomationProperties.SetName(_tax, T("Steuer", "Tax"));
        AutomationProperties.SetName(_gross, T("Brutto", "Gross"));
        AutomationProperties.SetName(_currency, T("Währung", "Currency"));
        AutomationProperties.SetName(_invoiceNumber, T("Rechnungsnummer", "Invoice number"));
        AutomationProperties.SetName(_text, T("Erkannter Text", "Recognized text"));
        _values = new()
        {
            ["title"] = TextOf(_title), ["date"] = (() => _date.Text ?? "", text => _date.Text = text), ["correspondent"] = (() => _correspondent.Text ?? "", text => _correspondent.Text = text),
            ["type"] = (() => _type.Text ?? "", text => _type.Text = text), ["project"] = (() => _project.Text ?? "", text => _project.Text = text), ["asn"] = TextOf(_asn),
            ["range"] = (() => RangePrefix ?? "", SelectRange), ["amount"] = TextOf(_gross), ["net"] = TextOf(_net), ["tax"] = TextOf(_tax), ["currency"] = TextOf(_currency),
            ["number"] = TextOf(_invoiceNumber), ["due"] = (() => _due.Text ?? "", text => _due.Text = text),
        };

        static (Func<string>, Action<string>) TextOf(TextBox box) => (() => box.Text ?? "", text => box.Text = text);

        var takeSuggestion = Ui.Button("sparkles", T("Vorschläge übernehmen", "Apply suggestions"));
        takeSuggestion.Click += (_, _) => ApplySuggestion();
        _suggestionText.Themed("MatText.Muted");
        _suggestionCard.Child = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new MatIcon { Icon = "sparkles", Size = 16 }, Ui.Text(T("Aus dem Text erkannt", "Recognized from the text"), weight: FontWeight.SemiBold) } },
                _suggestionText,
                new ActionBar { Children = { takeSuggestion } },
            },
        };
        _suggestionCard.Themed("MatCard");
        _suggestionCard.Padding = new Thickness(16);

        // MatPaper's inbox: its values are the suggestion, its proposals, analyse again, ignore, where it is filed
        AutomationProperties.SetName(_storageLocation, T("Speicherort", "Storage location"));
        AutomationProperties.SetName(_filingMode, T("Ablage der Datei", "Filing of the file"));
        _libraryText.Themed("MatText.Muted");
        _takeOver.Children.Add(FormFields.Pair(
            Field(nameof(DocumentInput.StorageLocationId), T("Speicherort", "Storage location"), _storageLocation, "location", _generalTab, T("Wohin MatPaper es beim Übernehmen ablegt.", "Where MatPaper files it when you confirm it.")),
            _fields.Add(nameof(DocumentInput.Filing), T("Datei", "File"), _filingMode, T("Für eine Datei, die MatPaper in einem Speicherort gefunden hat.", "For a file MatPaper found in a storage location."), _generalTab)));
        _analyze.Click += async (_, _) => await RunOnServerAsync(id => DocumentService.AnalyzeAsync(id, _overwrite.IsChecked == true), T("Der MatPaper-Server hat es neu analysiert.", "The MatPaper server analyzed it again."));
        _startRecognition.Click += async (_, _) => await RunOnServerAsync(id => DocumentService.StartRecognitionAsync(id), T("Die Texterkennung ist gestartet.", "Text recognition has started."));
        _ignore.Click += async (_, _) => await SetIgnoredAsync(true);
        _unignore.Click += async (_, _) => await SetIgnoredAsync(false);
        _libraryCard.Child = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _libraryIcon, _libraryTitle } },
                _libraryText,
                _proposals,
                _takeOver,
                new ActionBar { Children = { _analyze, _overwrite, _startRecognition, _ignore, _unignore } },
            },
        };
        _libraryCard.Themed("MatCard");
        _libraryCard.Padding = new Thickness(16);

        _nextAsn.Margin = new Thickness(6, 0, 0, 0);
        _nextAsn.Click += async (_, _) => await NextArchiveNumberAsync();
        _asnField = _fields.Add(nameof(DocumentInput.ArchiveSerialNumber), T("Archivnummer", "Archive number"), new DockPanel { Children = { Ui.Docked(_asnRange, Dock.Left), Ui.Docked(_nextAsn, Dock.Right), _asn } },
            T("Die Nummer des Papieroriginals (ASN).", "The number of the paper original (ASN)."), _generalTab);
        _recipientField = Field(nameof(DocumentInput.Recipient), T("Empfänger", "Recipient"), _recipient, "recipient", _generalTab, T("Für wen es ist.", "Who it is for."));
        _generalTab.Content = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                _suggestionCard,
                _libraryCard,
                Field(nameof(DocumentInput.Title), T("Titel", "Title"), _title, "title", _generalTab),
                FormFields.Pair(Field(nameof(DocumentInput.Date), T("Datum", "Date"), _date, "date", _generalTab, T("Das Datum des Schreibens.", "The date of the letter.")), _asnField),
                _recipientField,
                Field(nameof(DocumentInput.Correspondent), T("Korrespondent", "Correspondent"), _correspondent, "correspondent", _generalTab, T("Von wem es kommt. Ein neuer Name wird angelegt.", "Who it comes from. A new name is created.")),
                FormFields.Pair(Field(nameof(DocumentInput.DocumentType), T("Dokumenttyp", "Document type"), _type, "type", _generalTab), Field(nameof(DocumentInput.Project), T("Projekt", "Project"), _project, "project", _generalTab)),
                Field(nameof(DocumentInput.Tags), T("Tags", "Tags"), _tags, "tag", _generalTab),
            },
        };
        _invoiceTab.Content = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                FormFields.Pair(
                    Field(nameof(DocumentInput.GrossAmount), T("Brutto", "Gross"), _gross, "amount", _invoiceTab, T("Der Betrag, der zu zahlen ist. Zwei der drei Beträge ergeben den dritten.", "The amount to be paid. Two of the three amounts give the third.")),
                    _fields.Add(nameof(DocumentInput.Currency), T("Währung", "Currency"), _currency, tab: _invoiceTab)),
                FormFields.Pair(
                    _fields.Add(nameof(DocumentInput.NetAmount), T("Netto", "Net"), _net, tab: _invoiceTab),
                    _fields.Add(nameof(DocumentInput.TaxAmount), T("Steuer", "Tax"), _tax, tab: _invoiceTab)),
                FormFields.Pair(
                    Field(nameof(DocumentInput.InvoiceNumber), T("Rechnungsnummer", "Invoice number"), _invoiceNumber, "number", _invoiceTab),
                    Field(nameof(DocumentInput.DueDate), T("Fällig am", "Due on"), _due, "due", _invoiceTab)),
                _invoiceFacts,
                new ActionBar { Children = { _saveXml } },
            },
        };
        _saveXml.Click += async (_, _) => await SaveXmlAsync();
        _text.Use(TextBox.FontFamilyProperty, "Mat.Mono");
        _textTab.Content = _text;
        _plannedPath.Themed("MatText.Muted");
        _openFile.Click += async (_, _) => await OpenFileAsync(reveal: false);
        _reveal.Click += async (_, _) => await OpenFileAsync(reveal: true);
        _mail.Click += async (_, _) => await MailAsync();

        // the public links of a MatPaper document (its owner)
        _createLink.Click += async (_, _) => await CreateLinkAsync();
        _sharePanel.Children.Add(FormFields.Section(T("Öffentliche Links", "Public links")));
        _sharePanel.Children.Add(Ui.Text(T("Wer einen Link hat, sieht und lädt das Dokument ohne Anmeldung – bis er abläuft oder gelöscht wird.", "Anyone with a link sees and downloads the document without signing in – until it expires or is deleted."), "MatText.Muted"));
        _sharePanel.Children.Add(_shareLinks);
        _sharePanel.Children.Add(new DockPanel
        {
            Children =
            {
                Ui.Docked(new ActionBar { Children = { _createLink }, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom }, Dock.Right),
                _fields.Add("Expires", T("Gültig bis", "Valid until"), _shareExpires, T("Leer: ohne Ablauf.", "Empty: never expires."), _fileTab),
            },
        });
        _fileTab.Content = new StackPanel { Spacing = 12, Children = { _fileFacts, _plannedPath, new ActionBar { Children = { _openFile, _reveal, _mail } }, _sharePanel } };
        _tabs.Items.Add(_generalTab);
        _tabs.Items.Add(_invoiceTab);
        _tabs.Items.Add(_textTab);
        _tabs.Items.Add(_fileTab);
        _title.TextChanged += (_, _) => OnEdited(isInPath: true);
        _correspondent.TextChanged += (_, _) => OnEdited(isInPath: true);
        _type.TextChanged += (_, _) => OnEdited(isInPath: true);
        _date.TextChanged += (_, _) => OnEdited(isInPath: true);
        _project.TextChanged += (_, _) => OnEdited(isInPath: false);
        _gross.TextChanged += (_, _) => OnEdited(isInPath: false);
        _invoiceNumber.TextChanged += (_, _) => OnEdited(isInPath: false);
        _due.TextChanged += (_, _) => OnEdited(isInPath: false);
        _tags.Changed += (_, _) => OnEdited(isInPath: false);
        _storageLocation.SelectionChanged += (_, _) => OnEdited(isInPath: false);
        _recipient.SelectionChanged += async (_, _) =>
        {
            OnEdited(isInPath: true);
            await SaveRecipientAsync();
        };

        // the pages
        var zoomOut = IconButton("zoom-out", T("Verkleinern", "Zoom out"));
        var zoomIn = IconButton("zoom-in", T("Vergrößern", "Zoom in"));
        var fit = IconButton("columns", T("Seitenbreite", "Fit width"));
        zoomOut.Click += (_, _) => SetZoom(_zoom / 1.25);
        zoomIn.Click += (_, _) => SetZoom(_zoom * 1.25);
        fit.Click += (_, _) => SetZoom(1);
        _pageInfo.Themed("MatText.Muted");
        var pageBar = new DockPanel { Margin = new Thickness(12, 8), Children = { Ui.Docked(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { zoomOut, _zoomText, zoomIn, fit } }, Dock.Right), _pageInfo } };
        _pageScroll.Content = _pages;
        _pageScroll.ScrollChanged += (_, _) => DrawVisiblePages();
        _pageScroll.SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.PreviousSize.Width - e.NewSize.Width) > 24)
            {
                LayoutPages();
            }
        };
        var viewer = new Border { ClipToBounds = true, Padding = new Thickness(0), Child = new DockPanel { Children = { Ui.Docked(pageBar, Dock.Top), _pageScroll } } }.Themed("MatCard");
        viewer.Use(Border.BackgroundProperty, "Mat.Surface2");

        var form = PageFrame.FormBody(_tabs, 640);
        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("5*,16,4*") };
        split.Children.Add(Ui.Cell(viewer, 0, 0));
        split.Children.Add(Ui.Cell(new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns }, 0, 1));
        split.Children.Add(Ui.Cell(form, 0, 2));

        _review.Click += async (_, _) => await SaveAsync(review: true);
        _save.Click += async (_, _) => await SaveAsync(review: false);
        _back.Click += (_, _) => Ui.MainOf(this)?.GoBack();
        _trash.Click += async (_, _) => await TrashAsync();
        _previous.Click += (_, _) => Step(-1);
        _next.Click += (_, _) => Step(1);
        _frame.AddHeaderButton(_previous);
        _frame.AddHeaderButton(_next);
        _frame.Body = split;
        _web.Click += (_, _) =>
        {
            if (_document is not null && DocumentService.WebUrl(_document) is { } url)
            {
                Ui.OpenExternal(url);
            }
        };
        _block.Click += async (_, _) => await BlockAsync();
        var actions = new ActionBar { Children = { _review, _save, _back, _web, _trash, _block } };
        ActionBar.SetSeparated(_trash, true);
        _frame.SetFooter(actions);
        Content = _frame;
        KeyDown += (_, e) =>
        {
            if (e.KeyModifiers == KeyModifiers.Alt && e.Key is Key.Left or Key.Right)
            {
                e.Handled = true;
                Step(e.Key == Key.Left ? -1 : 1);
            }
            else if (e.KeyModifiers.HasFlag(Ui.CommandKey.Modifier) && e.Key == Key.S)
            {
                e.Handled = true;
                _ = SaveAsync(review: false);
            }
        };
    }

    /// <summary>Called after the document went into the trash.</summary>
    public Action? Trashed { get; set; }

    public DocumentRecord? Document => _document;

    internal Button WebButton => _web;

    internal Button BlockButton => _block;

    internal TextBox TitleBox => _title;

    internal NameBox CorrespondentBox => _correspondent;

    internal RecipientBox RecipientBox => _recipient;

    internal MatFormField RecipientField => _recipientField;

    internal NameBox ProjectBox => _project;

    /// <summary>The reasons shown at a field, by MatPaper's name of it ("recipient", "amount", "tag").</summary>
    internal FieldReasonLine ReasonLine(string field) => _reasons[field];

    internal TextBox GrossBox => _gross;

    internal TagEditor TagBox => _tags;

    internal TabControl Tabs => _tabs;

    internal Button ReviewButton => _review;

    internal Button SaveButton => _save;

    internal Border SuggestionCard => _suggestionCard;

    internal Border LibraryCard => _libraryCard;

    internal TextBlock LibraryTitle => _libraryTitle;

    internal TextBlock LibraryText => _libraryText;

    internal WrapPanel Proposals => _proposals;

    internal ComboBox StorageLocationBox => _storageLocation;

    internal Button IgnoreButton => _ignore;

    internal Button UnignoreButton => _unignore;

    internal Button AnalyzeButton => _analyze;

    internal TextBox ArchiveNumberBox => _asn;

    internal ComboBox NumberRangeBox => _asnRange;

    internal MatFormField ArchiveNumberField => _asnField;

    internal Button NextArchiveNumberButton => _nextAsn;

    internal StackPanel InvoiceFacts => _invoiceFacts;

    internal Button SaveXmlButton => _saveXml;

    internal StackPanel SharePanel => _sharePanel;

    internal StackPanel ShareLinks => _shareLinks;

    internal DateBox ShareExpiresBox => _shareExpires;

    internal Button CreateLinkButton => _createLink;

    internal StackPanel FileFacts => _fileFacts;

    internal int PageCount => _pages.Children.Count;

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    /// <summary>Shows a document; <paramref name="list"/> is the list it came from (previous and next).</summary>
    public void Load(long id, IReadOnlyList<long> list)
    {
        _list = list;
        _frame.Message.Hide();
        _fields.Clear();
        _document = DocumentService.Find(id);
        if (_document is null)
        {
            _frame.TitleText.Text = T("Dokument", "Document");
            _frame.Message.Show(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."), InfoSeverity.Warning);
            return;
        }

        Fill(_document);
        _tabs.SelectedIndex = 0;
        _zoom = 1;
        _ = LoadPagesAsync(_document);
    }

    /// <summary>A field that can say by what its value was recognised; <paramref name="reason"/> is MatPaper's name of it.</summary>
    private MatFormField Field(string field, string label, Control box, string reason, TabItem tab, string? hint = null)
    {
        var content = new StackPanel { Children = { box } };
        var formField = _fields.Add(field, label, content, hint, tab);
        var line = new FieldReasonLine { Field = formField, Hint = hint };
        content.Children.Add(line);
        _reasons[reason] = line;
        return formField;
    }

    private void OnEdited(bool isInPath)
    {
        if (_filling)
        {
            return;
        }

        foreach (var line in _reasons.Values)
        {
            line.Refresh();
        }

        MarkInvoiceTab();
        if (isInPath)
        {
            ShowPlannedPath();
        }
    }

    /// <summary>
    /// Shows a document; <paramref name="typed"/> are fields that keep what was typed. A name goes into its box once: an AutoCompleteBox takes over its text a
    /// moment later and drops a second one set before.
    /// </summary>
    private void Fill(DocumentRecord document, IReadOnlyDictionary<string, string>? typed = null)
    {
        _filling = true;
        try
        {
            FillFields(document, typed ?? new Dictionary<string, string>());
        }
        finally
        {
            _filling = false;
        }

        ShowPlannedPath();
    }

    private void FillFields(DocumentRecord document, IReadOnlyDictionary<string, string> typed)
    {
        var meta = document.Meta;
        var names = new Dictionary<string, string?> { ["correspondent"] = meta.Correspondent, ["type"] = meta.DocumentType, ["project"] = meta.Project };
        _frame.TitleText.Text = document.DisplayTitle;
        _frame.Subtitle = string.Join(" · ", new[]
        {
            meta.Reviewed ? null : T("Im Eingang", "In the inbox"),
            meta.Correspondent,
            meta.Recipient is { } recipient ? F("Für {0}", "For {0}", recipient) : null,
            meta.DocumentType,
            document.EffectiveDate.ToString("d", CultureInfo.CurrentCulture),
        }.Where(part => !string.IsNullOrEmpty(part)));
        _title.Text = meta.Title;
        _date.Value = meta.Date;
        _correspondent.Value = typed.GetValueOrDefault("correspondent", names["correspondent"] ?? "");
        _recipient.Fill(meta.Recipient, none: true);
        _recipientField.IsVisible = CatalogService.HasRecipients || meta.Recipient is not null;
        _type.Value = typed.GetValueOrDefault("type", names["type"] ?? "");
        _project.Value = typed.GetValueOrDefault("project", names["project"] ?? "");
        _tags.Tags = meta.Tags;
        _asn.Text = meta.ArchiveSerialNumber?.ToString(CultureInfo.InvariantCulture) ?? "";
        _ranges = NumberRangeService.List();
        _asnRange.ItemsSource = _ranges.Select(range => range.ListText()).ToList();
        SelectRange(meta.ArchiveNumberPrefix);
        _net.Text = Money(meta.NetAmount);
        _tax.Text = Money(meta.TaxAmount);
        _gross.Text = Money(meta.GrossAmount);
        _currency.Text = meta.Currency ?? "";
        _invoiceNumber.Text = meta.InvoiceNumber ?? "";
        _due.Value = meta.DueDate;
        _text.Text = DocumentService.GetText(document.Id) is { Length: > 0 } text ? text : document.HasText ? T("Kein Text erkannt.", "No text recognized.") : T("Der Text wird gerade gelesen …", "The text is being read …");

        // MatPaper decides per document: canEdit (else everything read-only), isOwner (delete, block, share)
        var canWrite = LibraryService.CanWrite && document.CanEdit;
        var canFile = canWrite && DocumentService.CanChangeFiling;
        _title.IsReadOnly = !canFile;
        _date.IsReadOnly = !canFile;
        _recipient.IsEnabled = _correspondent.IsEnabled = _type.IsEnabled = _project.IsEnabled = canFile;
        _asn.IsReadOnly = !canFile;
        _asnRange.IsEnabled = canFile;
        _asnRange.IsVisible = _ranges.Count > 1;
        _asnField.IsVisible = DocumentService.HasArchiveNumbers;
        _nextAsn.IsVisible = canFile;
        _reasons["project"].Hint = DocumentService.ProjectsMustExist ? T("Nur ein Projekt, das es auf dem MatPaper-Server schon gibt – er legt Projekte nicht über ein Dokument an.", "Only a project that already exists on the MatPaper server – it doesn’t create projects from a document.") : null;
        _tags.IsReadOnly = !canWrite;
        _net.IsReadOnly = _tax.IsReadOnly = _gross.IsReadOnly = _currency.IsReadOnly = _invoiceNumber.IsReadOnly = !canWrite || meta.IsEInvoice;
        _due.IsReadOnly = !canWrite || meta.IsEInvoice;
        _review.IsVisible = canFile && !meta.Reviewed && !document.IsIgnored;
        _review.IsEnabled = document.Remote?.IsBeingRead != true;
        _save.IsEnabled = canWrite;
        _save.Theme = _review.IsVisible ? Ui.Theme("MatButton.Ghost") : Ui.Theme("MatButton.Primary");
        _save.Classes.Set("primary", !_review.IsVisible);
        _trash.IsVisible = DocumentService.CanDelete;
        _trash.IsEnabled = LibraryService.CanWrite && document.IsOwner && !AccessPolicy.IsDeleteDisabled;
        _trash.Content = new IconLabel { Icon = "trash", Text = DocumentService.HasTrash ? T("Papierkorb", "Trash") : T("Löschen", "Delete") };
        _block.IsVisible = DocumentService.CanBlock;
        _block.IsEnabled = _trash.IsEnabled;
        _reveal.IsVisible = LibraryService.CurrentRoot is not null;
        _web.IsVisible = DocumentService.WebUrl(document) is not null;
        var index = _list.ToList().IndexOf(document.Id);
        _previous.IsEnabled = index > 0;
        _next.IsEnabled = index >= 0 && index < _list.Count - 1;
        if (LibraryService.CanWrite && !document.CanEdit)
        {
            _frame.Message.Show(T("Dieses Dokument darfst du auf dem MatPaper-Server nur ansehen.", "You may only view this document on the MatPaper server."), InfoSeverity.Info);
        }
        else if (!canFile && canWrite)
        {
            _frame.Message.Show(T("Titel, Datum, Korrespondent, Typ und Projekt änderst du auf dem MatPaper-Server im Browser; Tags und Beträge hier.", "You change title, date, correspondent, type and project on the MatPaper server in the browser; tags and amounts here."), InfoSeverity.Info);
        }
        else if (meta.IsEInvoice)
        {
            _frame.Message.Show(T("Eine E-Rechnung: ihre Beträge sind die des Rechnungsstellers und bleiben, wie sie sind.", "An e-invoice: its amounts are the issuer’s and stay as they are."), InfoSeverity.Info);
        }

        _filled = _values.ToDictionary(value => value.Key, value => names.TryGetValue(value.Key, out var name) ? name ?? "" : value.Value.Get());
        foreach (var (field, value) in typed.Where(field => !names.ContainsKey(field.Key)))
        {
            _values[field].Set(value);
        }

        ShowReasons([]);
        FillFileFacts(document);
        FillInvoiceFacts(document);
        if (DocumentService.HasLibraryInbox)
        {
            _suggestion = null;
            _suggestionCard.IsVisible = false;
            ShowLibraryInbox(document, canFile);
        }
        else
        {
            _libraryCard.IsVisible = false;
            ShowSuggestion(document);
        }

        _ = LoadShareLinksAsync(document);
    }

    /// <summary>By what MatPaper recognised the values of the fields; a value typed since <see cref="Fill"/> hides its reason.</summary>
    private void ShowReasons(IReadOnlyList<FieldReason> reasons)
    {
        foreach (var (field, line) in _reasons)
        {
            line.Show(reasons.Where(reason => reason.Field == field).Select(reason => (reason, reason.TagName, Holds(reason))));
        }

        MarkInvoiceTab();

        Func<bool> Holds(FieldReason reason)
        {
            if (reason.TagName is { } tag)
            {
                return () => _tags.Tags.Contains(tag, StringComparer.CurrentCultureIgnoreCase);
            }

            var recipient = _document?.Meta.Recipient;
            var location = _document?.Remote?.StorageLocationId;
            return reason.Field switch
            {
                "recipient" => () => recipient is not null && _recipient.Value == recipient,
                "location" => () => location is not null && ChosenLocation?.Id == location,
                _ => () => _values[reason.Field].Get() == _filled[reason.Field] && (_filled[reason.Field].Length > 0 || ReasonTexts.IsNameProposal(reason)),
            };
        }
    }

    /// <summary>"Rechnung" gets a mark while it has a value to check: nobody looks for it behind a closed tab.</summary>
    private void MarkInvoiceTab()
    {
        var isUnsure = _reasons["amount"].IsUnsure || _reasons["number"].IsUnsure || _reasons["due"].IsUnsure;
        if (isUnsure == _invoiceTab.Header is string)
        {
            var title = T("Rechnung", "Invoice");
            var mark = new MatIcon { Icon = "alert", Size = 15, VerticalAlignment = VerticalAlignment.Center };
            mark.Use(MatIcon.ForegroundProperty, Tones.Text(Tone.Warning));
            _invoiceTab.Header = isUnsure ? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = title }, mark } } : title;
            ToolTip.SetTip(_invoiceTab, isUnsure ? T("Bitte prüfen", "Please check") : null);
            AutomationProperties.SetName(_invoiceTab, isUnsure ? title + " – " + T("Bitte prüfen", "Please check") : title);
        }
    }

    /// <summary>
    /// Another recipient of a document in MatPaper's inbox: saved at once, because MatPaper then sets its tags, project and storage location itself. The page
    /// shows the answer; what was typed before and not saved yet stays typed.
    /// </summary>
    private async Task SaveRecipientAsync()
    {
        if (_filling || _document is not { } document || document.Meta.Reviewed || document.IsIgnored || !DocumentService.RecipientsHavePresets || _recipient.Value == document.Meta.Recipient)
        {
            return;
        }

        _fields.Clear();
        _frame.Message.Hide();
        var wasReady = _review.IsEnabled;
        _recipient.IsEnabled = _review.IsEnabled = _save.IsEnabled = false;
        try
        {
            var changed = await DocumentService.SetRecipientAsync(document.Id, _recipient.Value);
            if (_document?.Id != document.Id)
            {
                return;
            }

            var typed = _values.Where(value => value.Value.Get() != _filled[value.Key]).ToDictionary(value => value.Key, value => value.Value.Get());
            var added = _tags.Tags.Except(document.Meta.Tags, StringComparer.CurrentCultureIgnoreCase).ToList();
            var removed = document.Meta.Tags.Except(_tags.Tags, StringComparer.CurrentCultureIgnoreCase).ToList();
            _typedLocation = ChosenLocation is { } location && location.Id != (document.Remote?.StorageLocationId ?? _locations[0].Id) ? location.Name : null;
            _document = changed;
            Fill(changed, typed);
            if (added.Count > 0 || removed.Count > 0)
            {
                _tags.Tags = [.. changed.Meta.Tags.Except(removed, StringComparer.CurrentCultureIgnoreCase).Union(added, StringComparer.CurrentCultureIgnoreCase)];
            }

            var hasPreset = changed.Meta.Project != document.Meta.Project || !changed.Meta.Tags.ToHashSet().SetEquals(document.Meta.Tags) || changed.Remote?.StorageLocationId != document.Remote?.StorageLocationId;
            _frame.Message.Show(hasPreset ? T("Empfänger gespeichert, die Vorauswahl ist eingetragen.", "Recipient saved, its preset is filled in.") : T("Empfänger gespeichert.", "Recipient saved."), InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            if (_document?.Id != document.Id)
            {
                return;
            }

            _filling = true;
            _recipient.Fill(document.Meta.Recipient, none: true);
            _filling = false;
            _recipient.IsEnabled = _save.IsEnabled = true;
            _review.IsEnabled = wasReady;
            OnEdited(isInPath: true);
            if (!_fields.ShowError(exception.Field, exception.Message))
            {
                _frame.Message.Show(exception.Message, InfoSeverity.Error);
            }
        }
    }

    private StorageLocation? ChosenLocation => _storageLocation.SelectedIndex is >= 0 and var index && index < _locations.Count ? _locations[index] : null;

    /// <summary>The e-invoice facts MatPaper read from its data (read-only) and its XML.</summary>
    private void FillInvoiceFacts(DocumentRecord document)
    {
        _invoiceFacts.Children.Clear();
        var facts = document.Remote;
        _saveXml.IsVisible = facts?.HasXml == true;
        if (facts is not { HasInvoiceFacts: true })
        {
            _invoiceFacts.IsVisible = false;
            return;
        }

        _invoiceFacts.IsVisible = true;
        _invoiceFacts.Children.Add(FormFields.Section(T("Aus der E-Rechnung", "From the e-invoice")));
        AddFact(_invoiceFacts, T("USt-IdNr. des Rechnungsstellers", "Issuer’s VAT ID"), facts.SellerVatId);
        AddFact(_invoiceFacts, T("IBAN des Rechnungsstellers", "Issuer’s IBAN"), facts.SellerIban);
        AddFact(_invoiceFacts, T("Rechnungsempfänger", "Invoice recipient"), facts.BuyerName);
        AddFact(_invoiceFacts, T("Leitweg-ID / Käuferreferenz", "Leitweg ID / buyer reference"), facts.BuyerReference);
    }

    private static void AddFact(Panel panel, string label, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        panel.Children.Add(new StackPanel { Spacing = 2, Children = { Ui.Text(label, "MatText.FieldLabel"), new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap } } });
    }

    /// <summary>
    /// A document of MatPaper's inbox: MatPaper filled correspondent, type, date and amounts itself – they are its suggestion. The card says so, offers its
    /// proposals (new correspondent names, an existing one, the ASN on a label), "Neu analysieren", "Texterkennung starten" for a found file, "Ignorieren", the
    /// storage location and keep/refile for "Übernehmen"; an ignored document gets "Wiederherstellen".
    /// </summary>
    private void ShowLibraryInbox(DocumentRecord document, bool canFile)
    {
        var version = ++_libraryVersion;
        _proposals.Children.Clear();
        var pending = !document.Meta.Reviewed && !document.IsIgnored;
        _libraryCard.IsVisible = pending || document.IsIgnored;
        if (!_libraryCard.IsVisible)
        {
            return;
        }

        var processing = document.Remote?.Processing ?? DocumentProcessing.Done;
        _libraryIcon.Icon = document.IsIgnored ? "eye-off" : "sparkles";
        _libraryTitle.Text = document.IsIgnored ? T("Ignoriert", "Ignored") : T("Vom MatPaper-Server vorgeschlagen", "Suggested by the MatPaper server");
        _libraryText.Text = document.IsIgnored
            ? T("Der MatPaper-Server bietet dieses Dokument nicht wieder an. „Wiederherstellen“ holt es in den Eingang zurück.", "The MatPaper server won’t offer this document again. “Restore” brings it back to the inbox.")
            : processing switch
            {
                DocumentProcessing.Queued or DocumentProcessing.Running => T("Der MatPaper-Server liest den Text noch – übernehmen lässt es sich, sobald er gelesen ist.", "The MatPaper server is still reading the text – you can confirm it as soon as it is read."),
                DocumentProcessing.Deferred => T("Eine Datei, die der MatPaper-Server in einem Speicherort gefunden hat; ihr Text ist noch nicht gelesen. „Texterkennung starten“ liest ihn jetzt, „Übernehmen“ auch.", "A file the MatPaper server found in a storage location; its text hasn’t been read yet. “Start text recognition” reads it now, and so does “Confirm”."),
                DocumentProcessing.Failed => T("Die Texterkennung auf dem MatPaper-Server ist fehlgeschlagen – trage die Angaben selbst ein.", "Text recognition on the MatPaper server failed – enter the details yourself."),
                _ => T("Der MatPaper-Server hat Korrespondent, Typ, Datum und Beträge aus dem Text eingetragen. Prüfe sie und übernimm das Dokument.", "The MatPaper server filled in correspondent, type, date and amounts from the text. Check them and confirm the document."),
            };
        _takeOver.IsVisible = pending && canFile;
        _analyze.IsVisible = _overwrite.IsVisible = pending && canFile;
        _startRecognition.IsVisible = pending && canFile && processing == DocumentProcessing.Deferred;
        _ignore.IsVisible = pending && canFile;
        _unignore.IsVisible = document.IsIgnored && canFile;
        if (pending)
        {
            _ = LoadLibraryInboxAsync(document, canFile, version);
        }
    }

    private async Task LoadLibraryInboxAsync(DocumentRecord document, bool canFile, int version)
    {
        try
        {
            var proposals = await DocumentService.GetProposalsAsync(document.Id);
            var locations = canFile ? await DocumentService.ListStorageLocationsAsync() : [];
            if (version != _libraryVersion)
            {
                return;
            }

            _locations = locations;
            _storageLocation.ItemsSource = locations.Select(location => location.Name).ToList();
            var meant = locations.ToList().FindIndex(location => _typedLocation is null ? location.Id == document.Remote?.StorageLocationId : location.Name == _typedLocation);
            _typedLocation = null;
            _storageLocation.SelectedIndex = locations.Count == 0 ? -1 : Math.Max(0, meant);
            _filingMode.SelectedIndex = 0;
            ShowReasons(proposals.Reasons);
            if (!canFile)
            {
                return;
            }

            foreach (var name in proposals.NewCorrespondents)
            {
                _proposals.Children.Add(Proposal("user", F("Neuer Korrespondent: {0}", "New correspondent: {0}", name), () => _correspondent.Value = name));
            }

            // a name MatAi read that no correspondent has yet
            if (proposals.Reasons.FirstOrDefault(ReasonTexts.IsNameProposal) is { Value: { } proposed } && _correspondent.Value is null && !proposals.NewCorrespondents.Contains(proposed, StringComparer.CurrentCultureIgnoreCase))
            {
                _proposals.Children.Add(Proposal("user", F("Neuer Korrespondent: {0}", "New correspondent: {0}", proposed), () => _correspondent.Value = proposed));
            }

            if (proposals.ExistingCorrespondent is { } existing && !existing.Equals(_correspondent.Value, StringComparison.CurrentCultureIgnoreCase))
            {
                _proposals.Children.Add(Proposal("user", F("Korrespondent: {0}", "Correspondent: {0}", existing), () => _correspondent.Value = existing));
            }

            if (proposals.ArchiveSerialNumber is { } asn && DocumentService.HasArchiveNumbers &&
                (asn.ToString(CultureInfo.InvariantCulture) != _asn.Text || !NumberRange.Of(_ranges, proposals.ArchiveNumberPrefix).Is(RangePrefix)))
            {
                _proposals.Children.Add(Proposal("tag", F("Archivnummer vom Etikett: {0}", "Archive number from the label: {0}", NumberRangeService.Text(proposals.ArchiveNumberPrefix, asn)), () =>
                {
                    SelectRange(proposals.ArchiveNumberPrefix);
                    _asn.Text = asn.ToString(CultureInfo.InvariantCulture);
                }));
            }
        }
        catch (BusinessException exception)
        {
            if (version == _libraryVersion)
            {
                _libraryText.Text = exception.Message;
            }
        }
    }

    /// <summary>One proposal of MatPaper: a click fills the field.</summary>
    private Button Proposal(string icon, string text, Action fill)
    {
        var button = Ui.Button(icon, text);
        button.Margin = new Thickness(0, 0, 6, 6);
        button.Click += (_, _) =>
        {
            fill();
            button.IsVisible = false;
        };
        return button;
    }

    private async Task RunOnServerAsync(Func<long, Task<DocumentRecord>> change, string done)
    {
        if (_document is null)
        {
            return;
        }

        _frame.Message.Hide();
        try
        {
            var changed = await change(_document.Id);
            _document = changed;
            Fill(changed);
            _frame.Message.Show(done, InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            _frame.Message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    private async Task SetIgnoredAsync(bool ignored)
    {
        if (_document is null)
        {
            return;
        }

        _frame.Message.Hide();
        try
        {
            await DocumentService.SetIgnoredAsync([_document.Id], ignored);
            if (DocumentService.Find(_document.Id) is { } changed)
            {
                _document = changed;
                Fill(changed);
            }

            _frame.Message.Show(ignored ? T("Ignoriert – der MatPaper-Server bietet es nicht wieder an.", "Ignored – the MatPaper server won’t offer it again.") : T("Zurück im Eingang.", "Back in the inbox."), InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            _frame.Message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    /// <summary>The letters of the number range that is chosen.</summary>
    private string? RangePrefix => _asnRange.SelectedIndex is >= 0 and var index && index < _ranges.Count ? _ranges[index].Prefix : null;

    private void SelectRange(string? prefix)
    {
        var range = NumberRange.Of(_ranges, prefix);
        _asnRange.SelectedIndex = Math.Max(0, _ranges.ToList().FindIndex(entry => entry.Is(range.Prefix)));
    }

    private async Task NextArchiveNumberAsync()
    {
        _fields.Clear();
        try
        {
            _asn.Text = (await DocumentService.NextArchiveNumberAsync(RangePrefix)).Number.ToString(CultureInfo.InvariantCulture);
        }
        catch (BusinessException exception)
        {
            if (!_fields.ShowError(exception.Field, exception.Message))
            {
                _frame.Message.Show(exception.Message, InfoSeverity.Error);
            }
        }
    }

    private async Task SaveXmlAsync()
    {
        if (_document is not { } document)
        {
            return;
        }

        var name = Path.GetFileNameWithoutExtension(document.Meta.OriginalFileName ?? document.FileName) + ".xml";
        if (await FilePicker.PickSaveAsync(this, T("E-Rechnung speichern", "Save e-invoice"), name, "XRechnung", "*.xml") is not { } target)
        {
            return;
        }

        try
        {
            await DocumentService.SaveEInvoiceXmlAsync(document.Id, target);
            _frame.Message.Show(F("Gespeichert: {0}", "Saved: {0}", target), InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            _frame.Message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- public links

    private async Task LoadShareLinksAsync(DocumentRecord document)
    {
        _shareLinks.Children.Clear();
        _sharePanel.IsVisible = DocumentService.CanShare && document.IsOwner;
        if (!_sharePanel.IsVisible)
        {
            return;
        }

        IReadOnlyList<ShareLink> links;
        try
        {
            links = await DocumentService.ListShareLinksAsync(document.Id);
        }
        catch (BusinessException exception)
        {
            _shareLinks.Children.Add(Ui.Text(exception.Message, "MatText.Muted"));
            return;
        }

        if (_document?.Id != document.Id)
        {
            return;
        }

        _shareLinks.Children.Clear();
        if (links.Count == 0)
        {
            _shareLinks.Children.Add(Ui.Text(T("Noch kein Link.", "No link yet."), "MatText.Muted"));
        }

        var now = Core.Infrastructure.AppClock.Now;
        foreach (var link in links)
        {
            var copy = IconButton("copy", T("Link kopieren", "Copy link"));
            copy.Click += async (_, _) =>
            {
                await Ui.CopyTextAsync(this, link.Url);
                _frame.Message.Show(T("Der Link ist in der Zwischenablage.", "The link is on the clipboard."), InfoSeverity.Success);
            };
            var delete = IconButton("trash", T("Link löschen", "Delete link"));
            delete.Click += async (_, _) => await DeleteLinkAsync(link);
            var expiry = link.Expires is { } expires
                ? (link.IsExpired(now) ? T("abgelaufen am ", "expired on ") : T("gültig bis ", "valid until ")) + expires.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
                : T("ohne Ablauf", "never expires");
            var url = new SelectableTextBlock { Text = link.Url, TextWrapping = TextWrapping.Wrap };
            var detail = Ui.Text(F("{0} · erstellt {1}", "{0} · created {1}", expiry, Formats.When(link.Created)), "MatText.Muted");
            _shareLinks.Children.Add(new DockPanel
            {
                Tag = link.Id,
                Children =
                {
                    Ui.Docked(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { copy, delete } }, Dock.Right),
                    new StackPanel { Spacing = 2, Children = { url, detail } },
                },
            });
        }
    }

    private async Task CreateLinkAsync()
    {
        if (_document is not { } document)
        {
            return;
        }

        _fields.Clear();
        if (!_shareExpires.TryValue(out var expires))
        {
            _fields.ShowError("Expires", T("Gib das Datum als TT.MM.JJJJ an, z. B. 31.12.2026.", "Enter the date as DD.MM.YYYY, e.g. 31.12.2026."));
            return;
        }

        try
        {
            var link = await DocumentService.CreateShareLinkAsync(document.Id, expires);
            _shareExpires.Text = "";
            await Ui.CopyTextAsync(this, link.Url);
            _frame.Message.Show(T("Der Link ist erstellt und in der Zwischenablage.", "The link is created and on the clipboard."), InfoSeverity.Success);
            await LoadShareLinksAsync(document);
        }
        catch (BusinessException exception)
        {
            if (!_fields.ShowError(exception.Field, exception.Message))
            {
                _frame.Message.Show(exception.Message, InfoSeverity.Error);
            }
        }
    }

    private async Task DeleteLinkAsync(ShareLink link)
    {
        if (_document is not { } document ||
            !await ConfirmDialog.AskAsync(Ui.WindowOf(this), T("Link löschen?", "Delete link?"), T("Wer den Link hat, sieht das Dokument danach nicht mehr.", "Anyone with the link will no longer see the document."), T("Löschen", "Delete"), isDestructive: true))
        {
            return;
        }

        try
        {
            await DocumentService.DeleteShareLinkAsync(document.Id, link.Id);
            _frame.Message.Show(T("Der Link ist gelöscht.", "The link is deleted."), InfoSeverity.Success);
            await LoadShareLinksAsync(document);
        }
        catch (BusinessException exception)
        {
            _frame.Message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    private void FillFileFacts(DocumentRecord document)
    {
        _fileFacts.Children.Clear();
        void Fact(string label, string value)
        {
            var text = new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap };
            _fileFacts.Children.Add(new StackPanel { Spacing = 2, Children = { Ui.Text(label, "MatText.FieldLabel"), text } });
        }

        Fact(LibraryService.CurrentRoot is null ? T("Dokument auf dem MatPaper-Server", "Document on the MatPaper server") : T("Liegt in der Bibliothek unter", "Located in the library at"), document.RemoteId.Length > 0 ? F("Nr. {0} · {1}", "No. {0} · {1}", document.RemoteId, document.FileName) : document.Path);
        Fact(T("Ursprünglicher Name", "Original name"), document.Meta.OriginalFileName ?? document.FileName);
        Fact(T("Art und Größe", "Kind and size"), $"{DocumentImages.KindLabel(document)} · {Formats.Bytes(document.Size)}" +
            (document.PageCount > 0 ? " · " + (document.PageCount == 1 ? T("1 Seite", "1 page") : F("{0} Seiten", "{0} pages", document.PageCount)) : ""));
        Fact(T("Hinzugefügt", "Added"), Formats.When(document.AddedDate));
        if (document.Remote is { } facts)
        {
            if (facts.StorageLocation is { } location)
            {
                Fact(document.Meta.Reviewed ? T("Speicherort auf dem MatPaper-Server", "Storage location on the MatPaper server") : T("Soll in den Speicherort", "Goes to the storage location"), location);
            }

            if (facts.Owner is { } owner)
            {
                Fact(T("Gehört", "Owner"), owner + (facts.IsCommon ? T(" · gemeinsam (jeder sieht und bearbeitet es)", " · shared (everyone sees and edits it)") : ""));
            }
            else if (facts.IsCommon)
            {
                Fact(T("Gehört", "Owner"), T("gemeinsam (jeder sieht und bearbeitet es)", "shared (everyone sees and edits it)"));
            }
        }
        if (document.ContentHash.Length > 0)
        {
            Fact(T("Prüfsumme (SHA-256)", "Checksum (SHA-256)"), document.ContentHash);
        }
    }

    private void ShowSuggestion(DocumentRecord document)
    {
        _suggestion = null;
        _suggestionCard.IsVisible = false;
        if (document.Meta.Reviewed || !LibraryService.CanWrite || !DocumentService.CanChangeFiling || !document.HasText)
        {
            return;
        }

        var suggestion = DocumentService.Suggest(document.Id);
        var parts = new List<string>();
        if (suggestion.Correspondent is { } correspondent && correspondent != document.Meta.Correspondent)
        {
            parts.Add(F("Korrespondent {0}", "Correspondent {0}", correspondent));
        }

        if (suggestion.Recipient is { } recipient && document.Meta.Recipient is null)
        {
            parts.Add(F("Empfänger {0}", "Recipient {0}", recipient));
        }

        if (suggestion.DocumentType is { } type && type != document.Meta.DocumentType)
        {
            parts.Add(F("Typ {0}", "Type {0}", type));
        }

        if (suggestion.Date is { } date && date != document.Meta.Date)
        {
            parts.Add(F("Datum {0}", "Date {0}", date.ToString("d", CultureInfo.CurrentCulture)));
        }

        if (suggestion.GrossAmount is { } gross && gross != document.Meta.GrossAmount)
        {
            parts.Add(suggestion.UnsureAmount is null
                ? F("Betrag {0} {1}", "Amount {0} {1}", gross.ToString("N2", CultureInfo.CurrentCulture), suggestion.Currency)
                : F("Betrag {0} {1} (bitte prüfen)", "Amount {0} {1} (please check)", gross.ToString("N2", CultureInfo.CurrentCulture), suggestion.Currency));
        }

        if (suggestion.UnsureAmount is { } unsure && !document.Meta.IsEInvoice)
        {
            // said while this amount stands in the field: it got there with the text already, or gets there with "Vorschläge übernehmen"
            var read = Money(suggestion.GrossAmount);
            _reasons["amount"].Show([(unsure, null, () => _gross.Text == read)]);
            MarkInvoiceTab();
        }

        if (parts.Count == 0)
        {
            return;
        }

        _suggestion = suggestion;
        _suggestionText.Text = string.Join(" · ", parts);
        _suggestionCard.IsVisible = true;
    }

    private void ApplySuggestion()
    {
        if (_suggestion is not { } suggestion)
        {
            return;
        }

        _correspondent.Value = suggestion.Correspondent ?? _correspondent.Value;
        _type.Value = suggestion.DocumentType ?? _type.Value;
        if (_recipient.Value is null && suggestion.Recipient is { } recipient)
        {
            _recipient.Choose(recipient);
        }

        if (suggestion.Date is { } date)
        {
            _date.Value = date;
        }

        if (suggestion.GrossAmount is { } gross)
        {
            _gross.Text = Money(gross);
            _currency.Text = suggestion.Currency ?? "EUR";
        }

        if (suggestion.InvoiceNumber is { } number && string.IsNullOrWhiteSpace(_invoiceNumber.Text))
        {
            _invoiceNumber.Text = number;
        }

        if (suggestion.Title is { } title && (string.IsNullOrWhiteSpace(_title.Text) || _title.Text == Path.GetFileNameWithoutExtension(_document?.FileName)))
        {
            _title.Text = title;
        }

        _suggestionCard.IsVisible = false;
    }

    private void ShowPlannedPath()
    {
        if (_document is null || !TryInput(out var input, quiet: true))
        {
            _plannedPath.IsVisible = false;
            return;
        }

        var planned = DocumentService.PlannedPath(_document, input with { Reviewed = true });
        _plannedPath.IsVisible = planned is not null;
        _plannedPath.Text = planned is null ? "" : _document.Meta.Reviewed && planned == _document.Path
            ? T("Liegt, wo die Ablagevorlage es hinlegt.", "Located where the filing template puts it.")
            : F("Beim Übernehmen kommt es nach: {0}", "When confirmed, it goes to: {0}", planned);
    }

    private async Task SaveAsync(bool review)
    {
        if (_document is null)
        {
            return;
        }

        _fields.Clear();
        _frame.Message.Hide();
        if (!TryInput(out var input, quiet: false))
        {
            return;
        }

        if (review && DocumentService.HasLibraryInbox)
        {
            // MatPaper's inbox: into the storage location chosen, the found file kept or filed by the template
            input = input with
            {
                StorageLocationId = ChosenLocation?.Id,
                Filing = _filingMode.SelectedIndex == 1 ? FilingMode.ByTemplate : FilingMode.KeepPlace,
            };
        }

        try
        {
            var saved = await DocumentService.SaveAsync(input with { Reviewed = review });
            _document = saved;
            Fill(saved);
            var filed = saved.Remote?.StorageLocation is { } location ? F("Übernommen und in „{0}“ abgelegt.", "Confirmed and filed in “{0}”.", location) : F("Übernommen und abgelegt: {0}", "Confirmed and filed: {0}", saved.Path);
            _frame.Message.Show(review ? filed : T("Gespeichert.", "Saved."), InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            if (!_fields.ShowError(exception.Field, exception.Message))
            {
                _frame.Message.Show(exception.Message, InfoSeverity.Error);
            }
        }
    }

    private bool TryInput(out DocumentInput input, bool quiet)
    {
        input = new DocumentInput();
        if (_document is null)
        {
            return false;
        }

        if (!_date.TryValue(out var date) || !_due.TryValue(out var due))
        {
            if (!quiet)
            {
                _fields.ShowError(_date.TryValue(out _) ? nameof(DocumentInput.DueDate) : nameof(DocumentInput.Date), T("Gib das Datum als TT.MM.JJJJ an, z. B. 14.03.2026.", "Enter the date as DD.MM.YYYY, e.g. 14.03.2026."));
            }

            return false;
        }

        if (!TryMoney(_net, nameof(DocumentInput.NetAmount), quiet, out var net) || !TryMoney(_tax, nameof(DocumentInput.TaxAmount), quiet, out var tax) ||
            !TryMoney(_gross, nameof(DocumentInput.GrossAmount), quiet, out var gross))
        {
            return false;
        }

        long? asn = null;
        if (!string.IsNullOrWhiteSpace(_asn.Text))
        {
            if (!long.TryParse(_asn.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            {
                if (!quiet)
                {
                    _fields.ShowError(nameof(DocumentInput.ArchiveSerialNumber), T("Die Archivnummer ist eine Zahl.", "The archive number is a number."));
                }

                return false;
            }

            asn = number;
        }

        input = new DocumentInput
        {
            Id = _document.Id,
            Title = _title.Text ?? "",
            Date = date,
            Correspondent = _correspondent.Value,
            Recipient = _recipientField.IsVisible ? _recipient.Value : _document.Meta.Recipient,
            DocumentType = _type.Value,
            Project = _project.Value,
            Tags = _tags.Tags,
            ArchiveSerialNumber = asn,
            ArchiveNumberPrefix = RangePrefix,
            InvoiceNumber = _invoiceNumber.Text,
            NetAmount = net,
            TaxAmount = tax,
            GrossAmount = gross,
            Currency = _currency.Text,
            DueDate = due,
        };
        return true;
    }

    private bool TryMoney(TextBox box, string field, bool quiet, out decimal? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(box.Text))
        {
            return true;
        }

        if (Core.Documents.DocumentAnalyzer.ParseAmount(box.Text.Replace("€", "", StringComparison.Ordinal).Trim()) is { } amount)
        {
            value = amount;
            return true;
        }

        if (!quiet)
        {
            _fields.ShowError(field, T("Gib einen Betrag an, z. B. 119,00.", "Enter an amount, e.g. 119.00."));
        }

        return false;
    }

    private static string Money(decimal? value) => value?.ToString("N2", CultureInfo.CurrentCulture) ?? "";

    private async Task TrashAsync()
    {
        if (_document is not { } document || !await DeleteQuestions.AskTrashAsync(this, F("„{0}“", "“{0}”", document.DisplayTitle), many: false))
        {
            return;
        }

        try
        {
            await DocumentService.TrashAsync([document.Id]);
            Trashed?.Invoke();
        }
        catch (BusinessException exception)
        {
            _frame.Message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    private async Task BlockAsync()
    {
        if (_document is not { } document || !await DeleteQuestions.AskBlockAsync(this, F("„{0}“", "“{0}”", document.DisplayTitle)))
        {
            return;
        }

        try
        {
            await DocumentService.BlockAsync([document.Id]);
            Trashed?.Invoke();
        }
        catch (BusinessException exception)
        {
            _frame.Message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    private async Task OpenFileAsync(bool reveal)
    {
        if (_document is null)
        {
            return;
        }

        try
        {
            var local = await DocumentService.GetLocalFileAsync(_document.Id);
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
            _frame.Message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    /// <summary>"Per Mail senden …": through MatPaper (a MatPaper library), MatCloud or the mail program (DocumentMailService).</summary>
    private async Task MailAsync()
    {
        if (_document is null)
        {
            return;
        }

        var document = _document;
        MailWayInfo way;
        try
        {
            way = await DocumentMailService.WayAsync();
        }
        catch (BusinessException exception)
        {
            _frame.Message.Show(exception.Message, InfoSeverity.Error);
            return;
        }

        IReadOnlyList<string>? sentTo = null;
        string? file = null;
        var written = DocumentMailService.DraftOf(document, way.DefaultTo);
        var done = await MailDialog.ShowAsync(Ui.WindowOf(this), document, written, way, async mail =>
        {
            written = mail;
            if (way.Way == MailWay.MailProgram)
            {
                file = await DocumentMailService.WriteForMailProgramAsync(document.Id, mail);
            }
            else
            {
                sentTo = await DocumentMailService.SendAsync(document.Id, mail, way.Way);
            }
        });
        if (!done)
        {
            return;
        }

        if (sentTo is not null)
        {
            _frame.Message.Show(F("Die Mail ist über {0} an {1} hinausgegangen.", "The mail went out through {0} to {1}.", way.Way == MailWay.MatPaper ? "MatPaper" : "MatCloud", string.Join(", ", sentTo)), InfoSeverity.Success);
        }
        else if (file is not null)
        {
            try
            {
                await DocumentMailService.OpenInMailProgramAsync(file, document.Id, written, Ui.OpenExternal);
                _frame.Message.Show(T("Die Mail ist in deinem Mailprogramm geöffnet.", "The mail is open in your mail program."), InfoSeverity.Info);
            }
            catch (BusinessException exception)
            {
                _frame.Message.Show(exception.Message, InfoSeverity.Error);
            }
        }
    }

    /// <summary>The button "Per Mail senden …" (tests).</summary>
    internal Button MailButton => _mail;

    private void Step(int direction)
    {
        if (_document is null)
        {
            return;
        }

        var index = _list.ToList().IndexOf(_document.Id) + direction;
        if (index >= 0 && index < _list.Count)
        {
            Load(_list[index], _list);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- pages

    private async Task LoadPagesAsync(DocumentRecord document)
    {
        var version = ++_loadVersion;
        _pages.Children.Clear();
        _pageInfo.Text = T("Lädt …", "Loading …");
        int count;
        try
        {
            count = await PreviewService.PageCountAsync(document);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or BusinessException or Core.Platform.StorageException
                                              or DllNotFoundException)
        {
            if (version == _loadVersion)
            {
                _pageInfo.Text = "";
                _pages.Children.Add(Placeholder(F("Die Seiten lassen sich nicht zeigen: {0}", "The pages can’t be shown: {0}", exception.Message)));
            }

            return;
        }

        if (version != _loadVersion)
        {
            return;
        }

        if (count == 0)
        {
            _pageInfo.Text = DocumentImages.KindLabel(document);
            _pages.Children.Add(Placeholder(T("Für diese Art von Datei gibt es keine Vorschau. „Mit Programm öffnen“ zeigt sie.", "There is no preview for this kind of file. “Open with program” shows it.")));
            return;
        }

        _pageInfo.Text = count == 1 ? T("1 Seite", "1 page") : F("{0} Seiten", "{0} pages", count);
        for (var index = 0; index < Math.Min(count, 500); index++)
        {
            var frame = new Border { BoxShadow = BoxShadows.Parse("0 1 4 0 #33000000"), Tag = index, Background = Brushes.White };
            AutomationProperties.SetName(frame, F("Seite {0}", "Page {0}", index + 1));
            _pages.Children.Add(frame);
        }

        LayoutPages();
    }

    private static Control Placeholder(string text) => new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 360, Margin = new Thickness(24, 60), TextAlignment = TextAlignment.Center }.Themed("MatText.Muted");

    private double PageWidth => Math.Max(200, (_pageScroll.Bounds.Width > 0 ? _pageScroll.Bounds.Width : 640) - 48) * _zoom;

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        LayoutPages();
    }

    /// <summary>Every page gets its size (A4 until drawn); the ones in view are drawn at that width.</summary>
    private void LayoutPages()
    {
        _zoomText.Text = Formats.Percent(_zoom / 1);
        var width = PageWidth;
        foreach (var frame in _pages.Children.OfType<Border>().Where(frame => frame.Tag is int))
        {
            var ratio = frame.Child is Image { Source: { } source } ? source.Size.Height / source.Size.Width : 1.414;
            frame.Width = width;
            frame.Height = width * ratio;
            if (frame.Child is Image image && image.Tag is int drawnWidth && Math.Abs(drawnWidth - width) > 40)
            {
                image.Tag = null; // drawn again sharper
            }
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(DrawVisiblePages, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void DrawVisiblePages()
    {
        if (_document is not { } document)
        {
            return;
        }

        var top = _pageScroll.Offset.Y;
        var bottom = top + _pageScroll.Viewport.Height + 400;
        foreach (var frame in _pages.Children.OfType<Border>())
        {
            if (frame.Tag is not int index || frame.Bounds.Bottom < top - 400 || frame.Bounds.Top > bottom || frame.Child is Image { Tag: int })
            {
                continue;
            }

            _ = DrawPageAsync(document, frame, index, _loadVersion);
        }
    }

    private async Task DrawPageAsync(DocumentRecord document, Border frame, int index, int version)
    {
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var width = (int)Math.Round(PageWidth * scaling);
        var placeholder = new Image { Tag = width };
        frame.Child = frame.Child as Image ?? placeholder;
        if (frame.Child is Image marker)
        {
            marker.Tag = width;
        }

        try
        {
            var page = await PreviewService.RenderPageAsync(document, index, width);
            if (page is null || version != _loadVersion)
            {
                return;
            }

            var bitmap = DocumentImages.ToBitmap(page);
            frame.Child = new Image { Source = bitmap, Tag = width, Stretch = Stretch.Uniform };
            frame.Height = frame.Width * page.Height / page.Width;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or BusinessException or Core.Platform.StorageException or ArgumentOutOfRangeException
                                              or DllNotFoundException)
        {
            frame.Child = Placeholder(F("Seite {0}: {1}", "Page {0}: {1}", index + 1, exception.Message));
        }
    }

    private static Button IconButton(string icon, string name)
    {
        var button = new Button { Content = new MatIcon { Icon = icon, Size = 16 } }.Themed("MatButton.Icon");
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        return button;
    }
}
