using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using MatDesktop;
using MatPaper.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Documents;
using MatPaper.Core.Models;
using MatPaper.Dialogs;

namespace MatPaper.Pages;

/// <summary>
/// Hinzufügen: a large field to drop files and folders on (or choose them), a line about the import tasks of this computer (a scanner's folder: what lands
/// there comes into the inbox by itself – set up under Aufgaben), for whom the files are (once the library has recipients; else it is recognised) and what the text recognition can do here. Everything added waits in the inbox until it is taken over.
/// </summary>
public sealed class ImportPage : UserControl
{
    private readonly PageFrame _frame = new(T("Hinzufügen", "Add"), T("Neue Dokumente kommen in den Eingang. Dort prüfst du die erkannten Angaben und übernimmst sie – dann legt MatPaper sie nach der Vorlage ab.", "New documents go to the inbox. There you check the recognized details and confirm them – then MatPaper files them by the template."));
    private readonly Border _drop = new() { Padding = new Thickness(24, 40), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2) };
    private readonly Button _choose = Ui.Button("file-new", T("Dateien wählen …", "Choose files …"), "MatButton.Primary");
    private readonly Button _chooseFolder = Ui.Button("folder-open", T("Ordner wählen …", "Choose folder …"));
    private readonly RecipientBox _recipient = new(T("Automatisch erkennen", "Recognize automatically"), hasNone: false) { MinWidth = 280, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly MatFormField _recipientField;
    private readonly TextBlock _tasks = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _openTasks = Ui.Button("list-checks", T("Aufgaben öffnen", "Open tasks"));
    private readonly Button _newImportTask = Ui.Button("plus", T("Neue Import-Aufgabe", "New import task"));
    private readonly TextBlock _ocr = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Controls.Spinner _working = new() { Width = 18, Height = 18, IsVisible = false };

    public ImportPage()
    {
        _drop.Use(Border.BorderBrushProperty, "Mat.Border");
        _drop.Use(Border.BackgroundProperty, "Mat.Surface2");
        _drop.Child = new StackPanel
        {
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new MatIcon { Icon = "upload", Size = 34, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = T("Dateien oder Ordner hierher ziehen", "Drag files or folders here"), FontWeight = FontWeight.SemiBold, FontSize = MatTokens.Type.FsLg, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = T("PDF, Bilder (JPG, PNG, TIFF), Office-Dateien und Text. Gleiche Dateien, die die Bibliothek schon hat, bleiben draußen.", "PDF, images (JPG, PNG, TIFF), Office files and text. Files the library already has stay out."), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 520 }.Themed("MatText.Muted"),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), Children = { _choose, _chooseFolder, _working } },
            },
        };
        AutomationProperties.SetName(_drop, T("Dateien hierher ziehen", "Drag files here"));
        DragDrop.SetAllowDrop(_drop, true);
        _drop.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) && LibraryService.CanWrite ? DragDropEffects.Copy : DragDropEffects.None;
            _drop.Use(Border.BorderBrushProperty, "Mat.Accent");
        });
        _drop.AddHandler(DragDrop.DragLeaveEvent, (_, _) => _drop.Use(Border.BorderBrushProperty, "Mat.Border"));
        _drop.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            _drop.Use(Border.BorderBrushProperty, "Mat.Border");
            if (e.DataTransfer.TryGetFiles() is { } items)
            {
                await AddAsync([.. items.Select(item => item.TryGetLocalPath()).OfType<string>()]);
            }
        });
        _choose.Click += async (_, _) => await AddAsync(await FilePicker.PickDocumentsAsync(this, T("Dokumente hinzufügen", "Add documents")));
        _chooseFolder.Click += async (_, _) =>
        {
            if (await FolderPicker.PickAsync(this, T("Ordner mit Dokumenten wählen", "Choose a folder with documents")) is { } folder)
            {
                await AddAsync([folder]);
            }
        };

        _openTasks.Click += (_, _) => Ui.MainOf(this)?.ShowTasks();
        _newImportTask.Click += (_, _) => Ui.MainOf(this)?.ShowTaskForm(null, LibraryTaskKind.Import);
        _recipientField = new MatFormField { Label = T("Empfänger", "Recipient"), Content = _recipient, Margin = new Thickness(0, 4, 0, 0) };
        _tasks.Themed("MatText.Muted");
        _ocr.Themed("MatText.Muted");

        var body = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new StackPanel
            {
                Spacing = 12,
                MaxWidth = 980,
                HorizontalAlignment = HorizontalAlignment.Left,
                Children =
                {
                    _drop,
                    _recipientField,
                    FormFields.Section(T("Ordner überwachen", "Watch folders")),
                    _tasks,
                    new ActionBar { Children = { _openTasks, _newImportTask } },
                    FormFields.Section(T("Texterkennung", "Text recognition")),
                    _ocr,
                },
            },
        };
        _frame.Body = body;
        Content = _frame;
        Ui.WhileShown(this, () => { }, () => { }, Refresh);
    }

    internal RecipientBox RecipientBox => _recipient;

    internal MatFormField RecipientField => _recipientField;

    public void ShowMessage(string message, InfoSeverity severity) => _frame.Message.Show(message, severity);

    /// <summary>What adding files did, in a sentence.</summary>
    public static string Describe(ImportResult result)
    {
        var parts = new List<string>();
        parts.Add(result.Added.Count switch
        {
            0 => T("Nichts Neues", "Nothing new"),
            1 => T("1 Dokument im Eingang", "1 document in the inbox"),
            var count => F("{0} Dokumente im Eingang", "{0} documents in the inbox", count),
        });
        if (result.Duplicates.Count > 0)
        {
            parts.Add(result.Duplicates.Count == 1 ? T("1 hatte die Bibliothek schon", "1 was already in the library") : F("{0} hatte die Bibliothek schon", "{0} were already in the library", result.Duplicates.Count));
        }

        if (result.Blocked is { Count: > 0 } blocked)
        {
            parts.Add(blocked.Count == 1 ? T("1 ist gesperrt", "1 is blocked") : F("{0} sind gesperrt", "{0} are blocked", blocked.Count));
        }

        if (result.Failed.Count > 0)
        {
            parts.Add(T("nicht aufgenommen: ", "not added: ") + string.Join("; ", result.Failed.Take(3)));
        }

        return string.Join(" · ", parts) + ".";
    }

    public void Refresh()
    {
        UpdateActions();
        _recipient.Fill(null);
        _recipientField.IsVisible = CatalogService.HasRecipients;
        var imports = TaskService.List().Where(task => task is { Kind: LibraryTaskKind.Import, IsEnabled: true } && task.Schedule.Kind == ScheduleKind.Watch).ToList();
        _tasks.Text = imports.Count == 0
            ? T("Ein Scanner, der in einen Ordner speichert, liefert direkt in den Eingang: Lege dafür eine Import-Aufgabe an. Sie holt neue Dateien von selbst und legt sie danach im Unterordner „Importiert“ ab – oder löscht sie.", "A scanner that saves to a folder delivers straight to the inbox: create an import task for it. It picks up new files by itself and then moves them to the subfolder “Importiert” – or deletes them.")
            : (imports.Count == 1 ? T("1 Import-Aufgabe überwacht einen Ordner: ", "1 import task watches a folder: ") : F("{0} Import-Aufgaben überwachen Ordner: ", "{0} import tasks watch folders: ", imports.Count)) +
              string.Join(", ", imports.Select(task => F("„{0}“ ({1})", "“{0}” ({1})", task.Name, task.Import?.Folder))) + T(". Neue Dateien dort kommen von selbst in den Eingang.", ". New files there go to the inbox by themselves.");
        _ocr.Text = F("Scans und Bilder ohne Text liest {0}. Die erkannten Texte liegen im Cache der Bibliothek, damit andere Computer sie nicht noch einmal lesen.", "Scans and images without text are read by {0}. The recognized texts are kept in the library’s cache so other computers don’t read them again.", TextRecognition.Description);
        _frame.ShowTools(LibraryService.Current is not null);
    }

    internal async Task AddAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return;
        }

        await RunAsync(async () => Describe(await ImportService.AddAsync(paths, recipient: _recipientField.IsVisible ? _recipient.Value : null)));
    }

    private async Task RunAsync(Func<Task<string>> work)
    {
        _working.IsVisible = true;
        _choose.IsEnabled = _chooseFolder.IsEnabled = _recipient.IsEnabled = false;
        try
        {
            ShowMessage(await work(), InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            ShowMessage(exception.Message, InfoSeverity.Error);
        }
        finally
        {
            _working.IsVisible = false;
            UpdateActions();
        }
    }

    private void UpdateActions()
    {
        var canWrite = LibraryService.CanWrite;
        _choose.IsEnabled = _chooseFolder.IsEnabled = _recipient.IsEnabled = canWrite;
        _newImportTask.IsEnabled = !AccessPolicy.IsConfigurationLocked;
    }
}
