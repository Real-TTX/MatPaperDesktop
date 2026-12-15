using Avalonia.Controls;
using MatDesktop;
using MatPaper.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Models;
using MatPaper.Dialogs;

namespace MatPaper.Pages;

/// <summary>
/// The blocked contents of the open library ("Löschen und sperren"; <c>.thixpaper/blocklist.json</c>, or MatPaper's blocklist for an administrator): Freigeben lets
/// the same file come in again.
/// </summary>
public sealed class BlocklistPage : UserControl
{
    private readonly PageFrame _frame = new(T("Gesperrte Inhalte", "Blocked content"), T("Gelöschte und gesperrte Dokumente: dieselbe Datei wird nicht wieder aufgenommen – weder beim Hinzufügen noch aus einem überwachten Ordner oder vom Scanner.",
        "Deleted and blocked documents: the same file is not taken in again – not when you add it, nor from a watched folder or the scanner."));
    private readonly EntryList<BlockedEntry> _list;
    private readonly Button _release = Ui.Button("restore", T("Freigeben", "Unblock"), "MatButton.Primary");
    private readonly Button _back = Ui.Button("back", T("Zurück", "Back"));
    private IReadOnlyList<BlockedEntry> _entries = [];

    public BlocklistPage()
    {
        _list = new EntryList<BlockedEntry>(T("Gesperrte suchen", "Search blocked"), T("Gesperrte Inhalte", "Blocked content"), () => _entries,
            (entry, search) => EntryList<BlockedEntry>.Has(entry.Name, search) || EntryList<BlockedEntry>.Has(entry.OriginalFileName ?? "", search), entry => entry.Id);
        _list.Table
            .AddColumn(T("Dokument", "Document"), "3*", entry => DataTable<BlockedEntry>.TextCell(entry.Name, isStrong: true))
            .AddColumn(T("Datei", "File"), "3*", entry => DataTable<BlockedEntry>.TextCell(entry.OriginalFileName ?? "", "Mat.TextMuted"))
            .AddColumn(T("Gesperrt von", "Blocked by"), "160", entry => DataTable<BlockedEntry>.TextCell(entry.BlockedBy ?? ""))
            .AddColumn(T("Gesperrt", "Blocked"), "150", entry => DataTable<BlockedEntry>.TextCell(Formats.When(entry.BlockedDate)));
        _list.Table.EmptyText = T("Nichts ist gesperrt.", "Nothing is blocked.");
        _list.Table.SelectionChanged += (_, _) => UpdateActions();
        _release.Click += async (_, _) =>
        {
            if (_list.Table.SelectedItem is not { } entry ||
                !await ConfirmDialog.AskAsync(Ui.WindowOf(this), F("„{0}“ freigeben?", "Unblock “{0}”?", entry.Name),
                    T("Dieselbe Datei wird danach wieder aufgenommen, wenn sie hinzugefügt wird.", "The same file is then taken in again when it is added."), T("Freigeben", "Unblock")))
            {
                return;
            }

            try
            {
                await DocumentService.ReleaseBlockedAsync([entry]);
                _frame.Message.Show(F("„{0}“ ist freigegeben.", "“{0}” is unblocked.", entry.Name), InfoSeverity.Success);
            }
            catch (BusinessException exception)
            {
                _frame.Message.Show(exception.Message, InfoSeverity.Error);
            }

            await RefreshAsync();
        };
        _back.Click += (_, _) => Ui.MainOf(this)?.GoBack();
        _frame.SetToolbar(_list.Toolbar);
        _frame.Body = _list.Table;
        _frame.SetFooter(new ActionBar { Children = { _release, _back } }, _list.Pager);
        Content = _frame;
    }

    internal EntryList<BlockedEntry> List => _list;

    internal Button ReleaseButton => _release;

    public async Task RefreshAsync()
    {
        _frame.Message.Hide();
        try
        {
            _entries = await DocumentService.ListBlockedAsync();
        }
        catch (BusinessException exception)
        {
            _entries = [];
            _frame.Message.Show(exception.Message, InfoSeverity.Error);
        }

        _list.Refresh();
        UpdateActions();
        if (DocumentService.CanBlock && !DocumentService.CanManageBlocklist)
        {
            _frame.Message.Show(T("Die gesperrten Inhalte des MatPaper-Servers verwaltet ein Administrator (System → Sperrliste) – du siehst sie hier nicht.",
                "An administrator manages the blocked content of the MatPaper server (System → Blocklist) – you don’t see it here."), InfoSeverity.Info);
        }
    }

    private void UpdateActions() => _release.IsEnabled = LibraryService.CanWrite && DocumentService.CanManageBlocklist && _list.Table.SelectedItem is not null;
}
