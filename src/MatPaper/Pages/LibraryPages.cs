using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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
/// The libraries of this computer (with the cloud: of every computer): a folder here, a share of the NAS that several computers open at the same time, or a
/// MatPaper server. One is open; Öffnen switches.
/// </summary>
public sealed class LibrariesPage : UserControl
{
    private readonly PageFrame _frame = new(T("Bibliotheken", "Libraries"), T("Wo deine Dokumente liegen. Jeder Computer mit derselben Verbindung sieht dieselbe Bibliothek – mit Korrespondenten, Tags und Eingang.", "Where your documents are. Every computer with the same connection sees the same library – with correspondents, tags and inbox."));
    private readonly EntryList<LibrarySummary> _list;
    private readonly Button _open = Ui.Button("folder-open", T("Öffnen", "Open"), "MatButton.Primary");
    private readonly Button _add = Ui.Button("plus", T("Neue Bibliothek", "New library"));
    private readonly Button _edit = Ui.Button("edit", T("Bearbeiten", "Edit"));
    private readonly Button _scan = Ui.Button("refresh", T("Neu einlesen", "Rescan"));
    private readonly Button _web = Ui.Button("external", T("In MatPaper öffnen", "Open in MatPaper"));
    private readonly Button _delete = Ui.Button("trash", T("Entfernen", "Remove"), "MatButton.Danger");

    public LibrariesPage()
    {
        _list = new EntryList<LibrarySummary>(T("Bibliotheken suchen", "Search libraries"), T("Bibliotheken", "Libraries"), LibraryService.Summaries,
            (summary, search) => EntryList<LibrarySummary>.Has(summary.Library.Name, search) || EntryList<LibrarySummary>.Has(summary.Library.Address, search), summary => summary.Library.Id);
        var kind = _list.Toolbar.AddChoice(T("Art", "Kind"), [T("Alle Arten", "All kinds"), T("Ordner", "Folder"), T("Netzwerkfreigabe", "Network share"), "MatPaper"], 180);
        _list.Arrange = entries => (kind.SelectedIndex > 0 ? entries.Where(summary => (int)summary.Library.Kind == kind.SelectedIndex - 1) : entries)
            .OrderByDescending(summary => summary.IsCurrent).ThenBy(summary => summary.Library.Name, StringComparer.CurrentCultureIgnoreCase);
        _list.Table
            .AddColumn(T("Bibliothek", "Library"), "2*", Cell)
            .AddColumn(T("Ort", "Location"), "3*", summary => DataTable<LibrarySummary>.TextCell(summary.Library.Address, "Mat.TextMuted"))
            .AddColumn(T("Dokumente", "Documents"), "110", summary => DataTable<LibrarySummary>.TextCell(summary.DocumentCount >= 0 ? Formats.Count(summary.DocumentCount) : "–"), alignRight: true)
            .AddColumn(T("Zustand", "State"), "200", summary => State(summary));
        _list.Table.EmptyText = T("Noch keine Bibliothek – lege eine an.", "No library yet – create one.");
        _list.Table.ItemActivated += async (_, summary) => await OpenAsync(summary.Library);
        _list.Table.SelectionChanged += (_, _) => UpdateActions();
        _open.Click += async (_, _) =>
        {
            if (_list.Table.SelectedItem is { } summary)
            {
                await OpenAsync(summary.Library);
            }
        };
        _add.Click += (_, _) => Ui.MainOf(this)?.ShowLibraryForm(null);
        _edit.Click += (_, _) =>
        {
            if (_list.Table.SelectedItem is { } summary)
            {
                Ui.MainOf(this)?.ShowLibraryForm(summary.Library.Id);
            }
        };
        _web.Click += (_, _) =>
        {
            if (_list.Table.SelectedItem is { } summary && LibraryService.WebUrl(summary.Library) is { } url)
            {
                Ui.OpenExternal(url);
            }
        };
        _scan.Click += async (_, _) =>
        {
            try
            {
                var result = await LibraryService.ScanAsync();
                ShowMessage(result.HasChanges ? F("Eingelesen: {0} neu, {1} geändert, {2} entfernt.", "Scanned: {0} new, {1} changed, {2} removed.", result.Added, result.Changed, result.Removed) : T("Eingelesen – nichts hat sich geändert.", "Scanned – nothing has changed."), InfoSeverity.Success);
            }
            catch (BusinessException exception)
            {
                ShowMessage(exception.Message, InfoSeverity.Error);
            }

            Refresh();
        };
        _delete.Click += async (_, _) =>
        {
            if (_list.Table.SelectedItem is { } summary && await LibraryForm.ConfirmDeleteAsync(this, summary.Library))
            {
                try
                {
                    LibraryService.Delete(summary.Library.Id);
                    ShowMessage(F("„{0}“ ist entfernt – die Dokumente sind unberührt.", "“{0}” is removed – the documents are untouched.", summary.Library.Name), InfoSeverity.Success);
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
        _frame.SetFooter(new ActionBar { Children = { _open, _add, _edit, _scan, _web, _delete } }, _list.Pager);
        Content = _frame;
        Ui.WhileShown(this, Subscribe, Unsubscribe, Refresh);
    }

    internal DataTable<LibrarySummary> Table => _list.Table;

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    public void Refresh()
    {
        _list.Refresh();
        UpdateActions();
    }

    private void Subscribe()
    {
        LibraryService.ListChanged += OnChanged;
        LibraryService.CurrentChanged += OnChanged;
        LibraryService.StatusChanged += OnStatus;
    }

    private void Unsubscribe()
    {
        LibraryService.ListChanged -= OnChanged;
        LibraryService.CurrentChanged -= OnChanged;
        LibraryService.StatusChanged -= OnStatus;
    }

    private void OnChanged(object? sender, EventArgs e) => Ui.Post(Refresh);

    private void OnStatus(object? sender, LibraryStatus status) => Ui.Post(() =>
    {
        if (status.State is LibraryState.Ready or LibraryState.Offline)
        {
            Refresh();
        }
    });

    private void UpdateActions()
    {
        var chosen = _list.Table.SelectedItem;
        var locked = AccessPolicy.IsConfigurationLocked;
        _open.IsEnabled = chosen is { IsCurrent: false };
        _add.IsEnabled = !locked;
        _edit.IsEnabled = chosen is not null;
        _scan.IsEnabled = chosen is { IsCurrent: true } && LibraryService.Status.State is LibraryState.Ready or LibraryState.Offline;
        _web.IsEnabled = chosen is not null && LibraryService.WebUrl(chosen.Library) is not null;
        _delete.IsEnabled = chosen is not null && !locked;
    }

    private async Task OpenAsync(Library library)
    {
        if (Ui.MainOf(this) is { } window)
        {
            await window.OpenLibraryAsync(library.Id);
        }
        else
        {
            await LibraryService.OpenAsync(library.Id);
        }

        Ui.MainOf(this)?.ShowDocuments(DocumentScope.All);
    }

    private static Control Cell(LibrarySummary summary)
    {
        var tile = Ui.IconTile(LibraryForm.IconOf(summary.Library.Kind), 34, 17);
        tile.Margin = new Thickness(0, 0, 12, 0);
        var name = new TextBlock { Text = summary.Library.Name, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        var line = new TextBlock { Text = LibraryForm.KindName(summary.Library.Kind) + (summary.IsCurrent ? T(" · geöffnet", " · open") : ""), FontSize = MatTokens.Type.FsXs }.Themed("MatText.Muted");
        return new DockPanel { Children = { Ui.Docked(tile, Dock.Left), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, line } } } };
    }

    private static Control State(LibrarySummary summary)
    {
        if (!summary.IsCurrent)
        {
            return DataTable<LibrarySummary>.TextCell(T("Nicht geöffnet", "Not open"), "Mat.TextMuted");
        }

        var status = LibraryService.Status;
        return status.State switch
        {
            LibraryState.Ready => new StatePill(T("Bereit", "Ready"), "check-circle", Tone.Success),
            LibraryState.Offline => new StatePill(T("Nicht erreichbar", "Not reachable"), "alert", Tone.Warning),
            LibraryState.Scanning => new StatePill(T("Liest ein …", "Scanning …"), "refresh", Tone.Accent),
            _ => new StatePill(T("Öffnet …", "Opening …"), "refresh", Tone.Accent),
        };
    }
}

/// <summary>
/// Creates or edits a library in tabs: Allgemein (name and kind), Verbindung (the folder, the share with its account, or MatPaper with its address and the sign-in of this computer in the browser – a code confirmed there)
/// and Ablage (the template of the paths – not for MatPaper, which files by its own). Only the fields of the chosen kind show.
/// </summary>
public sealed class LibraryForm : UserControl
{
    private readonly PageFrame _frame = new(T("Neue Bibliothek", "New library"));
    private readonly FormFields _fields = new();
    private readonly TabControl _tabs = new();
    private readonly TabItem _generalTab = new() { Header = T("Allgemein", "General") };
    private readonly TabItem _connectionTab = new() { Header = T("Verbindung", "Connection") };
    private readonly TabItem _filingTab = new() { Header = T("Ablage", "Filing") };
    private readonly TabItem _numbersTab = new() { Header = T("Archivnummern", "Archive numbers") };
    private readonly NumberRangeEditor _ranges = new();
    private readonly TextBox _name = new();
    private readonly ChoiceCards _kind = new(T("Art", "Kind"), [
        new CardChoice("folder", "hard-drive", T("Ordner", "Folder"), T("Ein Ordner auf diesem Computer oder einem Laufwerk.", "A folder on this computer or a drive.")),
        new CardChoice("share", "network", T("Netzwerkfreigabe", "Network share"), T("Eine Freigabe auf der NAS (SMB) – mehrere Computer öffnen sie zugleich.", "A share on the NAS (SMB) – several computers open it at the same time.")),
        new CardChoice("matpaper", "server", "MatPaper", T("Die Dokumente deines MatPaper-Servers.", "The documents of your MatPaper server.")),
    ]);
    private readonly StackPanel _folderPart = new();
    private readonly StackPanel _sharePart = new();
    private readonly StackPanel _matPaperPart = new();
    private readonly TextBox _folder = new();
    private readonly TextBox _share = new() { Watermark = T(@"\\nas\dokumente  oder  smb://nas/dokumente", @"\\nas\documents  or  smb://nas/documents") };
    private readonly TextBox _userName = new();
    private readonly TextBox _password = new() { PasswordChar = '●' };
    private readonly TextBox _serverUrl = new() { Watermark = "https://paper.example.com" };
    private readonly Button _signIn = Ui.Button("globe", T("Im Browser anmelden", "Sign in in the browser"), "MatButton.Primary");
    private readonly Button _openWeb = Ui.Button("external", T("In MatPaper öffnen", "Open in MatPaper"));
    private readonly Border _codeCard = new() { IsVisible = false };
    private readonly TextBlock _code = new() { FontSize = MatTokens.Type.Fs2xl, FontWeight = FontWeight.SemiBold, LetterSpacing = 3 };
    private readonly TextBlock _account = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _template = new();
    private readonly TextBlock _templateExample = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _save = Ui.Button("save", T("Speichern", "Save"), "MatButton.Primary");
    private readonly Button _back = Ui.Button("back", T("Zurück", "Back"));
    private readonly Button _delete = Ui.Button("trash", T("Entfernen", "Remove"), "MatButton.Danger");
    private string _accountName = "";
    private string? _token;
    private Guid? _id;
    private CancellationTokenSource? _signingIn;

    public LibraryForm()
    {
        AutomationProperties.SetName(_name, "Name");
        AutomationProperties.SetName(_folder, T("Ordner", "Folder"));
        AutomationProperties.SetName(_share, T("Freigabe", "Share"));
        AutomationProperties.SetName(_userName, T("Benutzername", "User name"));
        AutomationProperties.SetName(_password, T("Passwort", "Password"));
        AutomationProperties.SetName(_serverUrl, T("Adresse", "Address"));
        AutomationProperties.SetName(_code, T("Code für die Anmeldung", "Sign-in code"));
        AutomationProperties.SetName(_template, T("Ablagevorlage", "Filing template"));
        _kind.SelectionChanged += (_, _) => ShowKind();

        var browse = Ui.Button("folder-open", T("Durchsuchen …", "Browse …"));
        browse.Margin = new Thickness(8, 0, 0, 0);
        browse.Click += async (_, _) =>
        {
            if (await FolderPicker.PickAsync(this, T("Ordner der Bibliothek wählen", "Choose the library folder"), _folder.Text) is { } folder)
            {
                _folder.Text = folder;
                if (string.IsNullOrWhiteSpace(_name.Text))
                {
                    _name.Text = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                }
            }
        };

        _generalTab.Content = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                _fields.Add(nameof(LibraryInput.Name), "Name", _name, T("So heißt die Bibliothek in MatPaper, z. B. „Familienablage“.", "The library’s name in MatPaper, e.g. “Family files”."), _generalTab),
                _fields.Add(nameof(LibraryInput.Kind), T("Art", "Kind"), _kind, tab: _generalTab),
            },
        };

        _folderPart.Children.Add(_fields.Add(nameof(LibraryInput.FolderPath), T("Ordner", "Folder"), new DockPanel { Children = { Ui.Docked(browse, Dock.Right), _folder } },
            T("Der Ordner mit den Dokumenten. MatPaper legt darin „Eingang“ und den Ordner .thixpaper an (Korrespondenten, Tags, Änderungsprotokoll, Vorschaubilder).", "The folder with the documents. MatPaper creates “Eingang” (the inbox) and the folder .thixpaper in it (correspondents, tags, change log, thumbnails)."), _connectionTab));
        _sharePart.Children.Add(_fields.Add(nameof(LibraryInput.ShareAddress), T("Freigabe", "Share"), _share,
            T("Die Freigabe auf der NAS. Jeder Computer mit derselben Freigabe sieht dieselbe Bibliothek; die Angaben stehen lesbar in .matpaper.json neben den Dokumenten.", "The share on the NAS. Every computer with the same share sees the same library; the details are readable in .matpaper.json next to the documents."), _connectionTab));
        _sharePart.Children.Add(FormFields.Pair(
            _fields.Add(nameof(LibraryInput.UserName), T("Benutzername", "User name"), _userName, T("Leer: die Anmeldung von Windows bzw. macOS.", "Empty: the Windows or macOS sign-in."), _connectionTab),
            _fields.Add(nameof(LibraryInput.Password), T("Passwort", "Password"), _password, T("Bleibt auf diesem Computer (verschlüsselt), nie in der Cloud.", "Stays on this computer (encrypted), never in the cloud."), _connectionTab)));

        var codeHint = new TextBlock { Text = T("Bestätige diesen Code im Browser. Die App verbindet sich, sobald du dort „Erlauben“ gewählt hast.", "Confirm this code in the browser. The app connects as soon as you have chosen “Allow” there."), TextWrapping = TextWrapping.Wrap }
            .Themed("MatText.Muted");
        var cancelSignIn = Ui.Button("x", T("Abbrechen", "Cancel"));
        cancelSignIn.Click += (_, _) => _signingIn?.Cancel();
        _code.Use(TextBlock.ForegroundProperty, "Mat.AccentText");
        _code.FontFamily = (FontFamily?)Application.Current?.FindResource("Mat.Mono") ?? FontFamily.Default;
        _codeCard.Child = new StackPanel { Spacing = 8, Children = { Ui.Text(T("Dein Code", "Your code"), "MatText.Muted"), _code, codeHint, new ActionBar { Children = { cancelSignIn } } } };
        _codeCard.Themed("MatCard");
        _codeCard.Margin = new Thickness(0, 8, 0, 8);
        _signIn.Click += async (_, _) => await SignInAsync();
        _openWeb.Margin = new Thickness(8, 0, 0, 0);
        _openWeb.Click += (_, _) =>
        {
            if (LibraryService.WebUrl(_serverUrl.Text) is { } url)
            {
                Ui.OpenExternal(url);
            }
        };
        _serverUrl.TextChanged += (_, _) => _openWeb.IsEnabled = LibraryService.WebUrl(_serverUrl.Text) is not null;
        _account.Themed("MatText.Muted");
        _account.Margin = new Thickness(12, 0, 0, 0);
        _matPaperPart.Children.Add(_fields.Add(nameof(LibraryInput.ServerUrl), T("Adresse des MatPaper-Servers", "Address of the MatPaper server"), _serverUrl, tab: _connectionTab));
        _matPaperPart.Children.Add(_fields.Add(nameof(LibraryInput.ApiKey), T("Anmeldung", "Sign-in"), new DockPanel { Children = { Ui.Docked(_signIn, Dock.Left), Ui.Docked(_openWeb, Dock.Right), _account } },
            T("Die App öffnet den MatPaper-Server im Browser; dort erlaubst du diesen Computer. Er bekommt einen eigenen Schlüssel, der verschlüsselt auf diesem Computer bleibt, nie in der Cloud. " +
            "Auf dem MatPaper-Server unter Konto → Verbundene Apps trennst du ihn wieder.",
                "The app opens the MatPaper server in the browser; there you allow this computer. It gets its own key, which stays encrypted on this computer, never in the cloud. " +
                "You disconnect it again on the MatPaper server under Account → Connected apps."), _connectionTab));
        _matPaperPart.Children.Add(_codeCard);
        _connectionTab.Content = new StackPanel { Spacing = 4, Children = { _folderPart, _sharePart, _matPaperPart } };

        _templateExample.Themed("MatText.Muted");
        _template.TextChanged += (_, _) => ShowExample();
        var reset = Ui.Button("restore", T("Wie der MatPaper-Server", "Like the MatPaper server"));
        reset.Click += (_, _) => _template.Text = Library.DefaultPathTemplate;
        _filingTab.Content = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                _fields.Add(nameof(LibraryInput.PathTemplate), T("Ablagevorlage", "Filing template"), _template,
                    F("Wohin ein übernommenes Dokument kommt. Platzhalter: {0}. Ändert sich ein Korrespondent oder Titel, zieht die Datei mit um.", "Where a confirmed document goes. Placeholders: {0}. If a correspondent or title changes, the file moves along.", string.Join(" ", Core.Files.PathTemplate.Tokens)), _filingTab),
                _templateExample,
                new ActionBar { Margin = new Thickness(0, 8, 0, 0), Children = { reset } },
            },
        };

        _numbersTab.Content = _fields.Add(nameof(NumberRange), T("Nummernkreise", "Number ranges"), _ranges,
            T("Jeder Nummernkreis hat eigene Buchstaben und zählt für sich: ASN 00017 und RE 00017 sind zwei Papiere. Der erste ist vorgewählt. Sie gehören zur Bibliothek und gelten auf jedem Computer.", "Every number range has letters of its own and counts for itself: ASN 00017 and RE 00017 are two papers. The first one is preselected. They belong to the library and apply on every computer."), _numbersTab);

        _tabs.Items.Add(_generalTab);
        _tabs.Items.Add(_connectionTab);
        _tabs.Items.Add(_filingTab);
        _tabs.Items.Add(_numbersTab);
        _save.IsDefault = true;
        _save.Click += async (_, _) => await SaveAsync();
        _back.Click += (_, _) => Ui.MainOf(this)?.GoBack();
        _delete.Click += async (_, _) =>
        {
            if (_id is { } id && LibraryService.Find(id) is { } library && await ConfirmDeleteAsync(this, library))
            {
                try
                {
                    LibraryService.Delete(id);
                    Closed?.Invoke(null);
                }
                catch (BusinessException exception)
                {
                    _frame.Message.Show(exception.Message, InfoSeverity.Error);
                }
            }
        };
        DetachedFromVisualTree += (_, _) => _signingIn?.Cancel();
        _frame.Body = PageFrame.FormBody(_tabs, 820);
        _frame.SetFooter(PageFrame.FormActions(_save, _back, _delete));
        Content = _frame;
    }

    /// <summary>Called with the saved library (null after removing it).</summary>
    public Action<Library?>? Closed { get; set; }

    internal TextBox NameBox => _name;

    internal TextBox FolderBox => _folder;

    internal ChoiceCards KindCards => _kind;

    internal TabControl Tabs => _tabs;

    internal Button SaveButton => _save;

    internal TabItem NumbersTab => _numbersTab;

    internal NumberRangeEditor RangeEditor => _ranges;

    internal TextBox ServerUrlBox => _serverUrl;

    internal Button SignInButton => _signIn;

    internal TextBlock CodeText => _code;

    internal TextBlock AccountText => _account;

    internal Button OpenWebButton => _openWeb;

    /// <summary>The snapshot draws the form while a sign-in waits for the browser.</summary>
    internal void ShowCodeForSnapshot(string code)
    {
        _code.Text = code;
        _codeCard.IsVisible = true;
        _signIn.IsEnabled = false;
    }

    public static string IconOf(LibraryKind kind) => kind switch
    {
        LibraryKind.NetworkShare => "network",
        LibraryKind.MatPaper => "server",
        _ => "hard-drive",
    };

    public static string KindName(LibraryKind kind) => kind switch
    {
        LibraryKind.NetworkShare => T("Netzwerkfreigabe", "Network share"),
        LibraryKind.MatPaper => "MatPaper",
        _ => T("Ordner", "Folder"),
    };

    internal static Task<bool> ConfirmDeleteAsync(Control owner, Library library) => ConfirmDialog.AskAsync(Ui.WindowOf(owner), F("„{0}“ entfernen?", "Remove “{0}”?", library.Name),
        T("MatPaper vergisst die Bibliothek auf diesem Computer (mit der Cloud auf allen). Die Dokumente und ihre .matpaper.json bleiben, wo sie sind – du kannst sie jederzeit wieder als Bibliothek anlegen.", "MatPaper forgets the library on this computer (with the cloud, on all of them). The documents and their .matpaper.json stay where they are – you can add them as a library again at any time."),
        T("Entfernen", "Remove"), isDestructive: true);

    public void Load(Guid? id)
    {
        _signingIn?.Cancel();
        _id = id;
        _token = null;
        _fields.Clear();
        _frame.Message.Hide();
        var library = id is { } known ? LibraryService.Find(known) : null;
        _frame.TitleText.Text = library is null ? T("Neue Bibliothek", "New library") : F("Bibliothek „{0}“", "Library “{0}”", library.Name);
        _frame.Subtitle = library is null ? "" : $"{KindName(library.Kind)} · {library.Address}";
        _name.Text = library?.Name ?? "";
        _kind.SelectedKey = library?.Kind switch { LibraryKind.NetworkShare => "share", LibraryKind.MatPaper => "matpaper", _ => "folder" };
        _kind.IsEnabled = library is null;
        _folder.Text = library?.FolderPath ?? "";
        _share.Text = library?.ShareAddress ?? "";
        _userName.Text = library?.UserName ?? "";
        _password.Text = "";
        _password.Watermark = library is { HasSecret: true, Kind: LibraryKind.NetworkShare } ? T("gespeichert – leer lassen, um es zu behalten", "saved – leave empty to keep it") : "";
        _serverUrl.Text = library?.ServerUrl ?? "";
        _accountName = library?.AccountName ?? "";
        var signedIn = library is { HasSecret: true, Kind: LibraryKind.MatPaper };
        _account.Text = signedIn ? (_accountName.Length > 0 ? F("Angemeldet als {0}.", "Signed in as {0}.", _accountName) : T("Angemeldet.", "Signed in.")) : T("Noch nicht angemeldet.", "Not signed in yet.");
        SetSignInLabel(signedIn ? T("Neu anmelden", "Sign in again") : T("Im Browser anmelden", "Sign in in the browser"));
        _template.Text = library?.PathTemplate ?? Library.DefaultPathTemplate;
        _delete.IsVisible = library is not null;

        // the number ranges lie in the library: only of the open one, and MatPaper's are changed there
        _numbersTab.IsVisible = library is not null && LibraryService.Current?.Id == library.Id && NumberRangeService.CanEdit;
        _ranges.Ranges = _numbersTab.IsVisible ? NumberRangeService.List() : [];
        _save.IsEnabled = _delete.IsEnabled = !AccessPolicy.IsConfigurationLocked;
        if (AccessPolicy.IsConfigurationLocked)
        {
            _frame.Message.Show(T("Von deiner Organisation festgelegt: Bibliotheken können nicht geändert werden (Richtlinie LockConfiguration).", "Set by your organization: libraries can’t be changed (policy LockConfiguration)."), InfoSeverity.Info);
        }

        _tabs.SelectedIndex = 0;
        ShowKind();
    }

    private LibraryKind Kind => _kind.SelectedKey switch { "share" => LibraryKind.NetworkShare, "matpaper" => LibraryKind.MatPaper, _ => LibraryKind.Folder };

    private void ShowKind()
    {
        _folderPart.IsVisible = Kind == LibraryKind.Folder;
        _sharePart.IsVisible = Kind == LibraryKind.NetworkShare;
        _matPaperPart.IsVisible = Kind == LibraryKind.MatPaper;

        // MatPaper files its documents by its own storage locations
        _filingTab.IsVisible = Kind != LibraryKind.MatPaper;
        if (Kind == LibraryKind.MatPaper && !AccessPolicy.IsLibraryKindAllowed(LibraryKind.MatPaper))
        {
            _frame.Message.Show(T("Von deiner Organisation festgelegt: Bibliotheken auf einem MatPaper-Server sind ausgeschaltet (Richtlinie DisableMatPaper).", "Set by your organization: libraries on a MatPaper server are turned off (policy DisableMatPaper)."), InfoSeverity.Warning);
        }

        ShowExample();
    }

    private void ShowExample()
    {
        var template = (_template.Text ?? "").Trim();
        if (Core.Files.PathTemplate.Problem(template) is { } problem)
        {
            _templateExample.Text = problem;
            return;
        }

        var example = Core.Files.PathTemplate.Build(template, new DocumentMeta
        {
            Title = T("Stromabrechnung", "Electricity bill"), Correspondent = T("Stadtwerke", "City utilities"), Recipient = T("Muster GmbH", "Sample Ltd"), DocumentType = T("Rechnung", "Invoice"), ArchiveSerialNumber = 117,
        }, new DateOnly(2026, 3, 14), "scan.pdf");
        _templateExample.Text = T("Beispiel: ", "Example: ") + example;
    }

    private void SetSignInLabel(string text)
    {
        _signIn.Content = new IconLabel { Icon = "globe", Text = text };
        AutomationProperties.SetName(_signIn, text);
    }

    /// <summary>
    /// The sign-in of this computer: MatPaper answers a code, the browser opens MatPaper's page to allow it, MatPaper asks until the person said yes and then
    /// checks the key it got (whose it is, what it may).
    /// </summary>
    private async Task SignInAsync()
    {
        if (_signingIn is not null)
        {
            return;
        }

        _fields.Clear();
        _frame.Message.Hide();
        _signingIn = new CancellationTokenSource();
        _signIn.IsEnabled = false;
        var serverUrl = (_serverUrl.Text ?? "").Trim();
        try
        {
            var start = await LibraryService.StartMatPaperSignInAsync(serverUrl, _signingIn.Token);
            _code.Text = start.UserCode;
            _codeCard.IsVisible = true;
            Ui.OpenExternal(start.VerificationUrl);
            var token = await LibraryService.WaitForMatPaperSignInAsync(serverUrl, start, _signingIn.Token);
            var account = await LibraryService.CheckMatPaperAsync(serverUrl, token.Token, _signingIn.Token);
            _token = token.Token;
            _accountName = account.DisplayName.Length > 0 ? account.DisplayName : account.Username;
            _account.Text = account.CanWrite ? F("Angemeldet als {0} – darf lesen und schreiben.", "Signed in as {0} – may read and write.", _accountName) : F("Angemeldet als {0} – darf nur lesen.", "Signed in as {0} – may only read.", _accountName);
            SetSignInLabel(T("Neu anmelden", "Sign in again"));
            if (string.IsNullOrWhiteSpace(_name.Text))
            {
                _name.Text = "MatPaper";
            }

            _frame.Message.Show(T("Angemeldet. Speichere die Bibliothek, um sie zu öffnen.", "Signed in. Save the library to open it."), InfoSeverity.Success);
        }
        catch (OperationCanceledException)
        {
            _frame.Message.Show(T("Die Anmeldung wurde abgebrochen.", "The sign-in was canceled."), InfoSeverity.Info);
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
            _codeCard.IsVisible = false;
            _signIn.IsEnabled = true;
            _signingIn.Dispose();
            _signingIn = null;
        }
    }

    private async Task SaveAsync()
    {
        _fields.Clear();
        _frame.Message.Hide();
        var input = new LibraryInput
        {
            Id = _id,
            Name = (_name.Text ?? "").Trim(),
            Kind = Kind,
            FolderPath = (_folder.Text ?? "").Trim(),
            ShareAddress = (_share.Text ?? "").Trim(),
            UserName = (_userName.Text ?? "").Trim(),
            Password = string.IsNullOrEmpty(_password.Text) ? null : _password.Text,
            ServerUrl = (_serverUrl.Text ?? "").Trim(),
            AccountName = _accountName,
            ApiKey = Kind == LibraryKind.MatPaper ? _token : null,
            PathTemplate = (_template.Text ?? "").Trim(),
        };
        try
        {
            if (_numbersTab.IsVisible)
            {
                await NumberRangeService.SaveAsync(_ranges.Ranges);
            }

            var library = LibraryService.Save(input);
            _password.Text = "";
            _token = null;
            if (_id is null || LibraryService.Current?.Id == library.Id)
            {
                if (Ui.MainOf(this) is { } window)
                {
                    await window.OpenLibraryAsync(library.Id);
                }
                else
                {
                    await LibraryService.OpenAsync(library.Id);
                }
            }

            Closed?.Invoke(library);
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
