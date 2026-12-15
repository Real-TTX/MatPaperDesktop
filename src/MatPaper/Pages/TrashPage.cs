using Avalonia.Controls;
using MatDesktop;
using MatPaper.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Models;
using MatPaper.Dialogs;

namespace MatPaper.Pages;

/// <summary>
/// The trash of the open library (<c>.thixpaper/trash</c>, shared by every computer): Wiederherstellen puts a document back where it was, Leeren deletes for good.
/// In MatPaper (feature <c>trash</c>) its bin: Wiederherstellen, no Leeren – MatPaper never empties it.
/// </summary>
public sealed class TrashPage : UserControl
{
    private readonly PageFrame _frame = new(T("Papierkorb", "Trash"), T("Gelöschte Dokumente mit ihren Angaben – bis der Papierkorb geleert wird. Er gehört zur Bibliothek, jeder Computer sieht denselben.", "Deleted documents with their details – until the trash is emptied. It belongs to the library; every computer sees the same one."));
    private readonly EntryList<TrashEntry> _list;
    private readonly Button _restore = Ui.Button("restore", T("Wiederherstellen", "Restore"), "MatButton.Primary");
    private readonly Button _empty = Ui.Button("trash", T("Papierkorb leeren", "Empty trash"), "MatButton.Danger");
    private readonly Button _blocked = Ui.Button("x-circle", T("Gesperrte Inhalte", "Blocked content"));
    private IReadOnlyList<TrashEntry> _entries = [];

    public TrashPage()
    {
        _list = new EntryList<TrashEntry>(T("Im Papierkorb suchen", "Search the trash"), T("Papierkorb", "Trash"), () => _entries,
            (entry, search) => EntryList<TrashEntry>.Has(entry.Title, search) || EntryList<TrashEntry>.Has(entry.OriginalPath, search), entry => entry.Id);
        _list.Table
            .AddColumn(T("Dokument", "Document"), "3*", entry => DataTable<TrashEntry>.TextCell(entry.Title, isStrong: true))
            .AddColumn(T("Lag unter", "Was in"), "4*", entry => DataTable<TrashEntry>.TextCell(entry.OriginalPath, "Mat.TextMuted"))
            .AddColumn(T("Größe", "Size"), "100", entry => DataTable<TrashEntry>.TextCell(Formats.Bytes(entry.Size)), alignRight: true)
            .AddColumn(T("Gelöscht", "Deleted"), "150", entry => DataTable<TrashEntry>.TextCell(Formats.When(entry.DeletedDate)));
        _list.Table.EmptyText = T("Der Papierkorb ist leer.", "The trash is empty.");
        _list.Table.SelectionChanged += (_, _) => UpdateActions();
        _restore.Click += async (_, _) =>
        {
            if (_list.Table.SelectedItem is { } entry)
            {
                await RunAsync(async () =>
                {
                    await DocumentService.RestoreAsync([entry]);
                    return F("„{0}“ ist zurück.", "“{0}” is back.", entry.Title);
                });
            }
        };
        _empty.Click += async (_, _) =>
        {
            if (await ConfirmDialog.AskAsync(Ui.WindowOf(this), T("Papierkorb leeren?", "Empty the trash?"), F("{0} Dokumente werden endgültig gelöscht – auf allen Computern.", "{0} documents will be deleted for good – on every computer.", _entries.Count), T("Endgültig löschen", "Delete for good"), isDestructive: true))
            {
                await RunAsync(async () =>
                {
                    await DocumentService.EmptyTrashAsync();
                    return T("Der Papierkorb ist leer.", "The trash is empty.");
                });
            }
        };
        _blocked.Click += (_, _) => Ui.MainOf(this)?.ShowBlocklist();
        ActionBar.SetSeparated(_empty, true);
        _frame.SetToolbar(_list.Toolbar);
        _frame.Body = _list.Table;
        _frame.SetFooter(new ActionBar { Children = { _restore, _blocked, _empty } }, _list.Pager);
        Content = _frame;
        Ui.WhileShown(this, () => { }, () => { }, () => _ = RefreshAsync());
    }

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    internal Button EmptyButton => _empty;

    internal Button RestoreButton => _restore;

    internal EntryList<TrashEntry> List => _list;

    public async Task RefreshAsync()
    {
        _frame.Message.Hide();
        try
        {
            _entries = await DocumentService.ListTrashAsync();
        }
        catch (BusinessException exception)
        {
            _entries = [];
            _frame.Message.Show(exception.Message, InfoSeverity.Error);
        }

        _list.Refresh();
        UpdateActions();
        var inMatPaper = LibraryService.Current is { Kind: LibraryKind.MatPaper };
        _frame.Subtitle = DocumentService.HasTrash && !DocumentService.CanEmptyTrash
            ? T("Der Papierkorb des MatPaper-Servers: gelöschte Dokumente mit ihren Angaben. Wiederherstellen holt sie zurück.", "The MatPaper server’s trash: deleted documents with their details. Restore brings them back.")
            : T("Gelöschte Dokumente mit ihren Angaben – bis der Papierkorb geleert wird. Er gehört zur Bibliothek, jeder Computer sieht denselben.", "Deleted documents with their details – until the trash is emptied. It belongs to the library; every computer sees the same one.");
        if (!DocumentService.HasTrash && LibraryService.Current is not null)
        {
            _frame.Message.Show(T("Diese Bibliothek hat hier keinen Papierkorb (eine MatPaper-Bibliothek löscht auf dem MatPaper-Server).", "This library has no trash here (a MatPaper library deletes on the MatPaper server)."), InfoSeverity.Info);
        }
        else if (inMatPaper && !DocumentService.CanEmptyTrash)
        {
            _frame.Message.Show(T("Der MatPaper-Server leert seinen Papierkorb nicht: gelöschte Dokumente bleiben dort, bis jemand sie wiederherstellt.", "The MatPaper server doesn’t empty its trash: deleted documents stay there until someone restores them."), InfoSeverity.Info);
        }
    }

    private async Task RunAsync(Func<Task<string>> work)
    {
        (string Text, InfoSeverity Severity) outcome;
        try
        {
            outcome = (await work(), InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            outcome = (exception.Message, InfoSeverity.Error);
        }

        await RefreshAsync();
        ShowMessage(outcome.Text, outcome.Severity);
    }

    private void UpdateActions()
    {
        var canWrite = LibraryService.CanWrite;
        _restore.IsEnabled = canWrite && _list.Table.SelectedItem is not null;
        _empty.IsVisible = !DocumentService.HasTrash || DocumentService.CanEmptyTrash;
        _empty.IsEnabled = canWrite && _entries.Count > 0 && !AccessPolicy.IsDeleteDisabled;
        _blocked.IsVisible = DocumentService.CanBlock;
    }
}
