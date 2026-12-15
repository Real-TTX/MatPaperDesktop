using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MatDesktop;
using MatPaper.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Models;
using MatPaper.Dialogs;

namespace MatPaper.Pages;

/// <summary>
/// "In MatPaper" on the page Aufgaben (a MatPaper library is open): MatPaper's own imports and exports, instance-wide, as System in MatPaper's browser – tabs
/// Import-Regeln (the groups with their rules), Export-Aufgaben, Verlauf and Verbindungen. Somebody who is no administrator of that MatPaper sees a short
/// note and "In MatPaper öffnen" instead. While a task waits or runs (<c>busy</c>) the lists ask again every few seconds.
/// </summary>
internal sealed class MatPaperTasksSection : Panel
{
    private readonly TasksPage _page;
    private readonly StackPanel _note = new() { Spacing = 12, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _noteText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _openWeb = Ui.Button("external", T("In MatPaper öffnen", "Open in MatPaper"));
    private readonly TabControl _tabs = new();
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool _loading;
    private bool _again;

    public MatPaperTasksSection(TasksPage page)
    {
        _page = page;
        Rules = new MatPaperRulesView(page);
        Exports = new MatPaperExportsView(page);
        Runs = new MatPaperRunsView(page);
        Connections = new MatPaperConnectionsView(page);
        _tabs.Items.Add(new TabItem { Header = T("Import-Regeln", "Import rules"), Content = Rules });
        _tabs.Items.Add(new TabItem { Header = T("Export-Aufgaben", "Export tasks"), Content = Exports });
        _tabs.Items.Add(new TabItem { Header = T("Verlauf", "History"), Content = Runs });
        _tabs.Items.Add(new TabItem { Header = T("Verbindungen", "Connections"), Content = Connections });
        _tabs.IsVisible = false;
        _noteText.Themed("MatText.Muted");
        _openWeb.Click += (_, _) =>
        {
            if (MatPaperTaskService.WebPage() is { } url)
            {
                Ui.OpenExternal(url);
            }
        };
        _note.Children.Add(_noteText);
        _note.Children.Add(new ActionBar { Children = { _openWeb } });
        Children.Add(_note);
        Children.Add(_tabs);
        _poll.Tick += async (_, _) =>
        {
            if (Rules.HasBusy || Exports.HasBusy || Runs.HasRunning)
            {
                await ReloadAsync(quiet: true);
            }
        };
        AttachedToVisualTree += (_, _) => _poll.Start();
        DetachedFromVisualTree += (_, _) => _poll.Stop();
    }

    internal MatPaperRulesView Rules { get; }

    internal MatPaperExportsView Exports { get; }

    internal MatPaperRunsView Runs { get; }

    internal MatPaperConnectionsView Connections { get; }

    internal TabControl Tabs => _tabs;

    internal TextBlock NoteText => _noteText;

    /// <summary>Asks MatPaper again: whether the account may manage the tasks, then every list.</summary>
    public async Task ReloadAsync(bool quiet = false)
    {
        if (_loading)
        {
            _again |= !quiet; // asked again while a round runs (back from a form): one more round afterwards
            return;
        }

        _loading = true;
        try
        {
            if (!quiet)
            {
                _noteText.Text = T("Frage den MatPaper-Server …", "Asking the MatPaper server …");
            }

            var access = await MatPaperTaskService.GetAccessAsync(refresh: !quiet);
            _tabs.IsVisible = access.CanManage;
            _note.IsVisible = !access.CanManage;
            _openWeb.IsVisible = MatPaperTaskService.WebPage() is not null;
            if (!access.CanManage)
            {
                _noteText.Text = access.IsAdmin
                    ? T("Dieser MatPaper-Server kennt die Aufgaben über die API noch nicht – er braucht ein Update. Bis dahin richtest du Import und Export dort im Browser ein.", "This MatPaper server doesn’t offer the tasks through its API yet – it needs an update. Until then, set up import and export there in the browser.")
                    : MatPaperTaskService.NoAdminMessage + F(" Die Anmeldung dieses Computers gehört {0}, das kein Administrator ist.", " This computer is signed in as {0}, which is not an administrator.", access.AccountName.Length > 0 ? access.AccountName : T("einem Konto", "an account"));
                return;
            }

            await Task.WhenAll(Rules.ReloadAsync(), Exports.ReloadAsync(), Runs.ReloadAsync(), Connections.ReloadAsync());
        }
        catch (BusinessException exception)
        {
            _tabs.IsVisible = false;
            _note.IsVisible = true;
            _noteText.Text = exception.Message;
        }
        finally
        {
            _loading = false;
        }

        if (_again)
        {
            _again = false;
            await ReloadAsync();
        }
    }
}

/// <summary>A list of the section: toolbar above, table, actions and pager below; the entries come from MatPaper (asked again by <see cref="ReloadAsync"/>).</summary>
internal abstract class MatPaperListView<T> : DockPanel
    where T : class
{
    private readonly DockPanel _footer = new() { Margin = new Thickness(0, 14, 0, 0) };

    protected MatPaperListView(TasksPage page, string searchWatermark, string tableName, Func<T, string, bool> matches, Func<T, object> keyOf)
    {
        Page = page;
        List = new EntryList<T>(searchWatermark, tableName, () => Items, matches, keyOf);
        List.Toolbar.Margin = new Thickness(0, 2, 0, 14);
        List.Table.SelectionChanged += (_, _) => UpdateActions();
        _footer.Children.Add(Ui.Docked(List.Pager, Dock.Right));
        Children.Add(Ui.Docked(List.Toolbar, Dock.Top));
        Children.Add(Ui.Docked(_footer, Dock.Bottom));
    }

    protected TasksPage Page { get; }

    protected EntryList<T> List { get; }

    protected IReadOnlyList<T> Items { get; private set; } = [];

    internal DataTable<T> Table => List.Table;

    internal ListToolbar Toolbar => List.Toolbar;

    public async Task ReloadAsync()
    {
        try
        {
            Items = await LoadAsync();
        }
        catch (BusinessException exception)
        {
            Page.ShowMessage(exception.Message, InfoSeverity.Error);
        }

        List.Refresh();
        UpdateActions();
    }

    /// <summary>The actions below the table (from positive to negative; a delete button with a gap).</summary>
    protected void SetActions(ActionBar actions) => _footer.Children.Add(actions);

    /// <summary>The body between the table and the actions (the log of the history).</summary>
    protected void SetBody(Control table, Control? below = null)
    {
        if (below is not null)
        {
            Children.Add(Ui.Docked(below, Dock.Bottom));
        }

        Children.Add(table);
    }

    protected abstract Task<IReadOnlyList<T>> LoadAsync();

    protected abstract void UpdateActions();

    /// <summary>Runs an action of MatPaper and shows its message (or why not), then asks the list again.</summary>
    protected async Task ActAsync(Func<Task<string>> action)
    {
        try
        {
            var message = await action();
            if (message.Length > 0)
            {
                Page.ShowMessage(message, InfoSeverity.Success);
            }
        }
        catch (BusinessException exception)
        {
            Page.ShowMessage(exception.Message, InfoSeverity.Error);
        }

        await ReloadAsync();
    }
}

/// <summary>A line of the import list: a group (with its rules below it, indented) or a rule.</summary>
internal sealed record MatPaperImportRow(MatPaperImportGroup? Group, MatPaperImportRule? Rule)
{
    public string Key => Group is { } group ? $"group:{group.Id}" : $"rule:{Rule!.Id}";

    public string Name => Group?.Name ?? Rule!.Name;

    public bool Enabled => Group?.Enabled ?? Rule!.Enabled;

    public bool Busy => Group?.Busy ?? Rule!.Busy;

    // a group that never ran, or runs only on demand, has null here: never fall through to the rule a group line does not have
    public string? Cron => Group is { } group ? group.Cron : Rule!.Cron;

    public MatPaperRunInfo? LastRun => Group is { } group ? group.LastRun : Rule!.LastRun;

    public DateTimeOffset? NextRun => Group is { } group ? group.NextRun : Rule!.NextRun;

    public bool InGroup => Rule?.Group is not null;
}

/// <summary>Import-Regeln: the groups with their rules in running order, then the single rules.</summary>
internal sealed class MatPaperRulesView : MatPaperListView<MatPaperImportRow>
{
    private static string[] Types => [T("Alle Arten", "All types"), T("Ordner", "Folder"), "IMAP", "POP3", T("Netzwerkfreigabe", "Network share"), T("Gruppen", "Groups")];
    private static readonly string[] TypeKeys = ["", "filesystem", "imap", "pop3", "smb", "group"];
    private readonly Button _run = Ui.Button("play", T("Jetzt ausführen", "Run now"), "MatButton.Primary");
    private readonly Button _newRule = Ui.Button("plus", T("Neue Regel", "New rule"));
    private readonly Button _newGroup = Ui.Button("layers", T("Neue Gruppe", "New group"));
    private readonly Button _edit = Ui.Button("edit", T("Bearbeiten", "Edit"));
    private readonly Button _toggle = Ui.Button("power", T("Ausschalten", "Disable"));
    private readonly Button _reset = Ui.Button("restore", T("Neu beginnen", "Start over"));
    private readonly Button _delete = Ui.Button("trash", T("Löschen", "Delete"), "MatButton.Danger");

    public MatPaperRulesView(TasksPage page)
        : base(page, T("Regeln suchen", "Search rules"), T("Import-Regeln", "Import rules"), (row, search) => EntryList<MatPaperImportRow>.Has(row.Name, search), row => row.Key)
    {
        var type = List.Toolbar.AddChoice(T("Art", "Type"), Types, 170);
        var state = List.Toolbar.AddChoice(T("Zustand", "Status"), [T("Alle", "All"), T("Eingeschaltet", "Enabled"), T("Ausgeschaltet", "Disabled"), T("Läuft oder wartet", "Running or waiting")], 170);
        List.Arrange = rows => rows.Where(row =>
            (type.SelectedIndex == 0 || (TypeKeys[type.SelectedIndex] == "group" ? row.Group is not null : row.Rule?.Type == TypeKeys[type.SelectedIndex])) &&
            state.SelectedIndex switch { 1 => row.Enabled, 2 => !row.Enabled, 3 => row.Busy, _ => true });
        List.Table
            .AddColumn(T("Regel", "Rule"), "4*", NameCell)
            .AddColumn(T("Zeitplan", "Schedule"), "2*", row => DataTable<MatPaperImportRow>.TextCell(row.InGroup ? T("Mit der Gruppe", "With the group") : MatPaperTexts.Cron(row.Cron), "Mat.TextMuted"))
            .AddColumn(T("Letzter Lauf", "Last run"), "190", row => MatPaperTexts.LastRunCell(row.Busy, row.LastRun))
            .AddColumn(T("Nächster Lauf", "Next run"), "150", row => DataTable<MatPaperImportRow>.TextCell(MatPaperTexts.NextRun(row.Enabled, row.NextRun), "Mat.TextMuted"));
        List.Table.EmptyText = T("Noch keine Import-Regel. Eine Regel holt Dokumente aus einem Ordner des Servers, einem Postfach oder einer Netzwerkfreigabe.", "No import rules yet. A rule fetches documents from a server folder, a mailbox or a network share.");
        List.Table.ItemActivated += (_, row) => Edit(row);
        _run.Click += async (_, _) =>
        {
            if (List.Table.SelectedItem is not { } row)
            {
                return;
            }

            var (kind, id) = row.Group is { } group ? ("importgroup", group.Id) : ("import", row.Rule!.Id);
            await ActAsync(() => row.Busy
                ? MatPaperTaskService.CancelTaskAsync(kind, id)
                : row.Group is not null ? MatPaperTaskService.RunGroupAsync(id) : MatPaperTaskService.RunImportAsync(id));
        };
        _newRule.Click += (_, _) => Ui.MainOf(this)?.ShowMatPaperRuleForm(null, List.Table.SelectedItem?.Group?.Id ?? List.Table.SelectedItem?.Rule?.Group?.Id);
        _newGroup.Click += (_, _) => Ui.MainOf(this)?.ShowMatPaperGroupForm(null);
        _edit.Click += (_, _) =>
        {
            if (List.Table.SelectedItem is { } row)
            {
                Edit(row);
            }
        };
        _toggle.Click += async (_, _) =>
        {
            if (List.Table.SelectedItem is { } row)
            {
                await ActAsync(async () =>
                {
                    if (row.Group is { } group)
                    {
                        await MatPaperTaskService.SetGroupEnabledAsync(group.Id, !group.Enabled);
                    }
                    else
                    {
                        await MatPaperTaskService.SetImportEnabledAsync(row.Rule!.Id, !row.Rule.Enabled);
                    }

                    return row.Enabled ? F("„{0}“ ist ausgeschaltet.", "“{0}” is disabled.", row.Name) : F("„{0}“ ist eingeschaltet.", "“{0}” is enabled.", row.Name);
                });
            }
        };
        _reset.Click += async (_, _) =>
        {
            if (List.Table.SelectedItem is { } row && await ConfirmDialog.AskAsync(Ui.WindowOf(this), F("„{0}“ neu beginnen?", "Start “{0}” over?", row.Name),
                    T("Die Regel vergisst, wo sie stehen geblieben ist, und kann Dokumente, die seither gelöscht wurden, noch einmal holen.", "The rule forgets where it left off and may fetch documents again that were deleted since."), T("Neu beginnen", "Start over")))
            {
                await ActAsync(() => row.Group is { } group ? MatPaperTaskService.ResetGroupAsync(group.Id) : MatPaperTaskService.ResetImportAsync(row.Rule!.Id));
            }
        };
        _delete.Click += async (_, _) =>
        {
            if (List.Table.SelectedItem is { } row && await ConfirmDialog.AskAsync(Ui.WindowOf(this), F("„{0}“ löschen?", "Delete “{0}”?", row.Name),
                    row.Group is not null ? T("Die Gruppe geht; ihre Regeln bleiben als einzelne Regeln.", "The group is removed; its rules stay as single rules.") : T("Die Regel geht auf dem MatPaper-Server; die Dokumente, die sie geholt hat, bleiben.", "The rule is removed from the MatPaper server; the documents it fetched stay."), T("Löschen", "Delete"), isDestructive: true))
            {
                await ActAsync(async () =>
                {
                    if (row.Group is { } group)
                    {
                        await MatPaperTaskService.DeleteGroupAsync(group.Id);
                    }
                    else
                    {
                        await MatPaperTaskService.DeleteImportAsync(row.Rule!.Id);
                    }

                    return F("„{0}“ ist gelöscht.", "“{0}” is deleted.", row.Name);
                });
            }
        };
        ActionBar.SetSeparated(_delete, true);
        SetActions(new ActionBar { Children = { _run, _newRule, _newGroup, _edit, _toggle, _reset, _delete } });
        SetBody(List.Table);
    }

    public bool HasBusy => Items.Any(row => row.Busy);

    internal Button RunButton => _run;

    internal Button NewRuleButton => _newRule;

    protected override async Task<IReadOnlyList<MatPaperImportRow>> LoadAsync()
    {
        var rules = MatPaperTaskService.ListImportsAsync();
        var groups = MatPaperTaskService.ListGroupsAsync();
        await Task.WhenAll(rules, groups);
        var rows = new List<MatPaperImportRow>();
        foreach (var group in groups.Result.OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            rows.Add(new MatPaperImportRow(group, null));
            rows.AddRange(rules.Result.Where(rule => rule.Group?.Id == group.Id).OrderBy(rule => rule.Priority).Select(rule => new MatPaperImportRow(null, rule)));
        }

        rows.AddRange(rules.Result.Where(rule => rule.Group is null || groups.Result.All(group => group.Id != rule.Group.Id))
            .OrderBy(rule => rule.Name, StringComparer.CurrentCultureIgnoreCase).Select(rule => new MatPaperImportRow(null, rule)));
        return rows;
    }

    protected override void UpdateActions()
    {
        var chosen = List.Table.SelectedItem;
        _run.Content = new IconLabel { Icon = chosen?.Busy == true ? "stop" : "play", Text = chosen?.Busy == true ? T("Abbrechen", "Cancel") : T("Jetzt ausführen", "Run now") };
        _run.IsEnabled = _edit.IsEnabled = _toggle.IsEnabled = _reset.IsEnabled = _delete.IsEnabled = chosen is not null;
        _toggle.Content = new IconLabel { Icon = "power", Text = chosen is { Enabled: false } ? T("Einschalten", "Enable") : T("Ausschalten", "Disable") };
        _reset.IsEnabled = chosen is not null && !chosen.Busy;
    }

    private void Edit(MatPaperImportRow row)
    {
        if (row.Group is { } group)
        {
            Ui.MainOf(this)?.ShowMatPaperGroupForm(group.Id);
        }
        else
        {
            Ui.MainOf(this)?.ShowMatPaperRuleForm(row.Rule!.Id, null);
        }
    }

    private Control NameCell(MatPaperImportRow row)
    {
        var tile = Ui.IconTile(row.Group is not null ? "layers" : MatPaperTexts.RuleIcon(row.Rule!.Type), 34, 17);
        tile.Margin = new Thickness(row.InGroup ? 28 : 0, 0, 12, 0);
        var name = new TextBlock { Text = row.Name + (row.Enabled ? "" : T(" (aus)", " (off)")), FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        if (!row.Enabled)
        {
            name.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        }

        var line = row.Group is { } group
            ? F("Gruppe · {0}", "Group · {0}", group.Rules.Count == 1 ? T("1 Regel", "1 rule") : F("{0} Regeln", "{0} rules", group.Rules.Count)) +
              (group.Source is { } source ? F(" · gemeinsame Quelle: {0}{1}{2}", " · shared source: {0}{1}{2}", MatPaperTexts.RuleType(source.Type), source.Connection is { } connection ? " " + connection.Name : "", source.Path is { Length: > 0 } path ? " " + path : "") : "")
            : MatPaperTexts.RuleType(row.Rule!.Type) + (row.Rule.Group is { } inGroup ? F(" · {0}. in „{1}“", " · #{0} in “{1}”", row.Rule.Priority + 1, inGroup.Name) : "");
        var detail = new TextBlock { Text = line, FontSize = MatTokens.Type.FsXs, TextTrimming = TextTrimming.CharacterEllipsis }.Themed("MatText.Muted");
        return new DockPanel { Children = { Ui.Docked(tile, Dock.Left), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, detail } } } };
    }
}

/// <summary>Export-Aufgaben: backups of MatPaper and exports into a storage location.</summary>
internal sealed class MatPaperExportsView : MatPaperListView<MatPaperExportTask>
{
    private readonly Button _run = Ui.Button("play", T("Jetzt ausführen", "Run now"), "MatButton.Primary");
    private readonly Button _newBackup = Ui.Button("archive", T("Neue Sicherung", "New backup"));
    private readonly Button _newExport = Ui.Button("export", T("Neuer Export", "New export"));
    private readonly Button _edit = Ui.Button("edit", T("Bearbeiten", "Edit"));
    private readonly Button _toggle = Ui.Button("power", T("Ausschalten", "Disable"));
    private readonly Button _delete = Ui.Button("trash", T("Löschen", "Delete"), "MatButton.Danger");

    public MatPaperExportsView(TasksPage page)
        : base(page, T("Aufgaben suchen", "Search tasks"), T("Export-Aufgaben", "Export tasks"), (task, search) => EntryList<MatPaperExportTask>.Has(task.Name, search), task => task.Id)
    {
        var type = List.Toolbar.AddChoice(T("Art", "Type"), [T("Alle Arten", "All types"), T("Sicherungen", "Backups"), T("Exporte", "Exports")], 170);
        var state = List.Toolbar.AddChoice(T("Zustand", "Status"), [T("Alle", "All"), T("Eingeschaltet", "Enabled"), T("Ausgeschaltet", "Disabled")], 160);
        List.Arrange = tasks => tasks.Where(task =>
            (type.SelectedIndex == 0 || (type.SelectedIndex == 1) == (task.Type == "backup")) &&
            state.SelectedIndex switch { 1 => task.Enabled, 2 => !task.Enabled, _ => true });
        List.Table
            .AddColumn(T("Aufgabe", "Task"), "4*", NameCell)
            .AddColumn(T("Zeitplan", "Schedule"), "2*", task => DataTable<MatPaperExportTask>.TextCell(MatPaperTexts.Cron(task.Cron), "Mat.TextMuted"))
            .AddColumn(T("Letzter Lauf", "Last run"), "190", task => MatPaperTexts.LastRunCell(task.Busy, task.LastRun))
            .AddColumn(T("Nächster Lauf", "Next run"), "150", task => DataTable<MatPaperExportTask>.TextCell(MatPaperTexts.NextRun(task.Enabled, task.NextRun), "Mat.TextMuted"));
        List.Table.EmptyText = T("Noch keine Export-Aufgabe. Eine Sicherung schreibt der MatPaper-Server in einen seiner Ordner, ein Export kopiert Dokumente in einen Speicherort.", "No export tasks yet. The MatPaper server writes a backup into one of its folders; an export copies documents into a storage location.");
        List.Table.ItemActivated += (_, task) => Ui.MainOf(this)?.ShowMatPaperExportForm(task.Id, task.Type);
        _run.Click += async (_, _) =>
        {
            if (List.Table.SelectedItem is { } task)
            {
                await ActAsync(() => task.Busy ? MatPaperTaskService.CancelTaskAsync("export", task.Id) : MatPaperTaskService.RunExportAsync(task.Id));
            }
        };
        _newBackup.Click += (_, _) => Ui.MainOf(this)?.ShowMatPaperExportForm(null, "backup");
        _newExport.Click += (_, _) => Ui.MainOf(this)?.ShowMatPaperExportForm(null, "export");
        _edit.Click += (_, _) =>
        {
            if (List.Table.SelectedItem is { } task)
            {
                Ui.MainOf(this)?.ShowMatPaperExportForm(task.Id, task.Type);
            }
        };
        _toggle.Click += async (_, _) =>
        {
            if (List.Table.SelectedItem is { } task)
            {
                await ActAsync(async () =>
                {
                    await MatPaperTaskService.SetExportEnabledAsync(task.Id, !task.Enabled);
                    return task.Enabled ? F("„{0}“ ist ausgeschaltet.", "“{0}” is disabled.", task.Name) : F("„{0}“ ist eingeschaltet.", "“{0}” is enabled.", task.Name);
                });
            }
        };
        _delete.Click += async (_, _) =>
        {
            if (List.Table.SelectedItem is { } task && await ConfirmDialog.AskAsync(Ui.WindowOf(this), F("„{0}“ löschen?", "Delete “{0}”?", task.Name),
                    T("Die Aufgabe geht auf dem MatPaper-Server; was sie schon geschrieben hat, bleibt.", "The task is removed from the MatPaper server; what it has already written stays."), T("Löschen", "Delete"), isDestructive: true))
            {
                await ActAsync(async () =>
                {
                    await MatPaperTaskService.DeleteExportAsync(task.Id);
                    return F("„{0}“ ist gelöscht.", "“{0}” is deleted.", task.Name);
                });
            }
        };
        ActionBar.SetSeparated(_delete, true);
        SetActions(new ActionBar { Children = { _run, _newBackup, _newExport, _edit, _toggle, _delete } });
        SetBody(List.Table);
    }

    public bool HasBusy => Items.Any(task => task.Busy);

    protected override async Task<IReadOnlyList<MatPaperExportTask>> LoadAsync() =>
        [.. (await MatPaperTaskService.ListExportsAsync()).OrderBy(task => task.Name, StringComparer.CurrentCultureIgnoreCase)];

    protected override void UpdateActions()
    {
        var chosen = List.Table.SelectedItem;
        _run.Content = new IconLabel { Icon = chosen?.Busy == true ? "stop" : "play", Text = chosen?.Busy == true ? T("Abbrechen", "Cancel") : T("Jetzt ausführen", "Run now") };
        _run.IsEnabled = _edit.IsEnabled = _toggle.IsEnabled = _delete.IsEnabled = chosen is not null;
        _toggle.Content = new IconLabel { Icon = "power", Text = chosen is { Enabled: false } ? T("Einschalten", "Enable") : T("Ausschalten", "Disable") };
    }

    private static Control NameCell(MatPaperExportTask task)
    {
        var tile = Ui.IconTile(task.Type == "backup" ? "archive" : "export", 34, 17);
        tile.Margin = new Thickness(0, 0, 12, 0);
        var name = new TextBlock { Text = task.Name + (task.Enabled ? "" : T(" (aus)", " (off)")), FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        var line = new TextBlock { Text = task.Type == "backup" ? T("Sicherung des MatPaper-Servers", "Backup of the MatPaper server") : T("Export in einen Speicherort", "Export into a storage location"), FontSize = MatTokens.Type.FsXs }.Themed("MatText.Muted");
        return new DockPanel { Children = { Ui.Docked(tile, Dock.Left), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, line } } } };
    }
}

/// <summary>Verlauf: the task history of MatPaper (imports, groups, exports, searches of storage locations), filtered, with the log of the chosen run.</summary>
internal sealed class MatPaperRunsView : MatPaperListView<MatPaperTaskRun>
{
    private static readonly string[] KindKeys = ["", "import", "importgroup", "export", "scan", "align"];
    private static readonly string[] StateKeys = ["", "running", "success", "failed", "cancelled"];
    private readonly Button _cancel = Ui.Button("stop", T("Abbrechen", "Cancel"));
    private readonly Button _refresh = Ui.Button("refresh", T("Aktualisieren", "Refresh"), "MatButton.Primary");
    private readonly SelectableTextBlock _log = new() { TextWrapping = TextWrapping.Wrap, FontSize = MatTokens.Type.FsSm };
    private readonly TextBlock _logTitle = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 14, 0, 8) };
    private long? _logOf;

    public MatPaperRunsView(TasksPage page)
        : base(page, T("Aufgabe suchen", "Search tasks"), T("Verlauf", "History"), (run, search) => EntryList<MatPaperTaskRun>.Has(run.TaskName, search), run => run.Id)
    {
        var kind = List.Toolbar.AddChoice(T("Art", "Type"), [T("Alle Arten", "All types"), T("Import-Regeln", "Import rules"), T("Gruppen", "Groups"), T("Exporte", "Exports"), T("Speicherorte durchsuchen", "Scan storage locations"), T("Ausrichten", "Align")], 200);
        var state = List.Toolbar.AddChoice(T("Zustand", "Status"), [T("Alle", "All"), T("Läuft", "Running"), T("Erfolgreich", "Successful"), T("Fehler", "Failed"), T("Abgebrochen", "Cancelled")], 160);
        List.Arrange = runs => runs.Where(run => (kind.SelectedIndex == 0 || run.Kind == KindKeys[kind.SelectedIndex]) && (state.SelectedIndex == 0 || run.State == StateKeys[state.SelectedIndex]));
        List.Table
            .AddColumn(T("Gestartet", "Started"), "150", run => DataTable<MatPaperTaskRun>.TextCell(Formats.When(run.StartedAt)))
            .AddColumn(T("Aufgabe", "Task"), "3*", run =>
            {
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock { Text = run.TaskName, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis });
                text.Children.Add(new TextBlock { Text = MatPaperTexts.RunKind(run.Kind), FontSize = MatTokens.Type.FsXs }.Themed("MatText.Muted"));
                return text;
            })
            .AddColumn(T("Zustand", "Status"), "150", run => MatPaperTexts.StatePill(run.State, MatPaperTexts.StateName(run.State)))
            .AddColumn(T("Dauer", "Duration"), "100", run => DataTable<MatPaperTaskRun>.TextCell(run.DurationSeconds is { } seconds ? Formats.Duration(TimeSpan.FromSeconds(seconds)) : "–", "Mat.TextMuted"))
            .AddColumn(T("Dokumente", "Documents"), "100", run => DataTable<MatPaperTaskRun>.TextCell(Formats.Count(run.ItemsProcessed)), alignRight: true);
        List.Table.EmptyText = T("Noch kein Lauf.", "No runs yet.");
        List.Table.SelectionChanged += async (_, _) => await ShowLogAsync();
        _cancel.Click += async (_, _) =>
        {
            if (List.Table.SelectedItem is { State: "running" } run)
            {
                await ActAsync(() => MatPaperTaskService.CancelRunAsync(run.Id));
            }
        };
        _refresh.Click += async (_, _) => await ReloadAsync();
        _log.Use(TextBlock.FontFamilyProperty, "Mat.Mono");
        AutomationProperties.SetName(_log, T("Protokoll des Laufs", "Log of the run"));
        var logPart = new StackPanel { Children = { _logTitle, Ui.Card(new ScrollViewer { Content = _log, Height = 150 }, new Thickness(14, 12)) } };
        SetActions(new ActionBar { Children = { _refresh, _cancel } });
        SetBody(List.Table, logPart);
    }

    public bool HasRunning => Items.Any(run => run.State == "running");

    internal string LogText => _log.Text ?? "";

    protected override async Task<IReadOnlyList<MatPaperTaskRun>> LoadAsync() => (await MatPaperTaskService.ListRunsAsync(pageSize: 300)).Items;

    protected override void UpdateActions() => _cancel.IsEnabled = List.Table.SelectedItem is { State: "running" };

    private async Task ShowLogAsync()
    {
        if (List.Table.SelectedItem is not { } run)
        {
            _logTitle.Text = T("Protokoll", "Log");
            _log.Text = T("Wähle einen Lauf.", "Choose a run.");
            _logOf = null;
            return;
        }

        if (_logOf == run.Id && run.State != "running")
        {
            return;
        }

        _logOf = run.Id;
        _logTitle.Text = F("Protokoll: {0}, {1}", "Log: {0}, {1}", run.TaskName, Formats.When(run.StartedAt));
        try
        {
            var full = await MatPaperTaskService.GetRunAsync(run.Id);
            if (_logOf == run.Id)
            {
                _log.Text = string.IsNullOrWhiteSpace(full.Log) ? T("(kein Protokoll)", "(no log)") : full.Log;
            }
        }
        catch (BusinessException exception)
        {
            _log.Text = exception.Message;
        }
    }
}

/// <summary>Verbindungen: the saved SMB shares, mailboxes and cloud drives of MatPaper (secrets are never shown, only whether there is one).</summary>
internal sealed class MatPaperConnectionsView : MatPaperListView<MatPaperConnection>
{
    private static readonly string[] KindKeys = ["", "imap", "pop3", "smb", "googledrive", "onedrive"];
    private readonly Button _add = Ui.Button("plus", T("Neue Verbindung", "New connection"), "MatButton.Primary");
    private readonly Button _edit = Ui.Button("edit", T("Bearbeiten", "Edit"));
    private readonly Button _connect = Ui.Button("globe", T("Im Browser verbinden", "Connect in the browser"));
    private readonly Button _delete = Ui.Button("trash", T("Löschen", "Delete"), "MatButton.Danger");

    public MatPaperConnectionsView(TasksPage page)
        : base(page, T("Verbindungen suchen", "Search connections"), T("Verbindungen", "Connections"),
            (connection, search) => EntryList<MatPaperConnection>.Has(connection.Name, search) || EntryList<MatPaperConnection>.Has(connection.Username, search), connection => connection.Id)
    {
        var kind = List.Toolbar.AddChoice(T("Art", "Type"), [T("Alle Arten", "All types"), "IMAP", "POP3", T("Netzwerkfreigabe", "Network share"), "Google Drive", "OneDrive"], 180);
        List.Arrange = connections => connections.Where(connection => kind.SelectedIndex == 0 || connection.Kind == KindKeys[kind.SelectedIndex]);
        List.Table
            .AddColumn(T("Verbindung", "Connection"), "3*", NameCell)
            .AddColumn(T("Konto", "Account"), "3*", connection => DataTable<MatPaperConnection>.TextCell(MatPaperTexts.Account(connection), "Mat.TextMuted"))
            .AddColumn(T("Anmeldung", "Sign-in"), "220", MatPaperTexts.SignInPill);
        List.Table.EmptyText = T("Noch keine Verbindung. Eine Verbindung merkt sich ein Postfach, eine Freigabe oder ein Cloud-Laufwerk für mehrere Regeln.", "No connections yet. A connection remembers a mailbox, a share or a cloud drive for several rules.");
        List.Table.ItemActivated += (_, connection) => Ui.MainOf(this)?.ShowMatPaperConnectionForm(connection.Id, connection.Kind);
        _add.Click += (_, _) => Ui.MainOf(this)?.ShowMatPaperConnectionForm(null, "imap");
        _edit.Click += (_, _) =>
        {
            if (List.Table.SelectedItem is { } connection)
            {
                Ui.MainOf(this)?.ShowMatPaperConnectionForm(connection.Id, connection.Kind);
            }
        };
        _connect.Click += (_, _) =>
        {
            if (List.Table.SelectedItem is { ConnectUrl: { } url })
            {
                Ui.OpenExternal(url);
            }
        };
        _delete.Click += async (_, _) =>
        {
            if (List.Table.SelectedItem is { } connection && await ConfirmDialog.AskAsync(Ui.WindowOf(this), F("„{0}“ löschen?", "Delete “{0}”?", connection.Name),
                    T("Die Verbindung geht auf dem MatPaper-Server mit ihrem gespeicherten Passwort oder Zugang. Regeln, die sie nutzen, brauchen dann eine andere.", "The connection is removed from the MatPaper server with its saved password or access. Rules that use it then need another one."), T("Löschen", "Delete"), isDestructive: true))
            {
                await ActAsync(async () =>
                {
                    await MatPaperTaskService.DeleteConnectionAsync(connection.Id);
                    return F("„{0}“ ist gelöscht.", "“{0}” is deleted.", connection.Name);
                });
            }
        };
        ActionBar.SetSeparated(_delete, true);
        SetActions(new ActionBar { Children = { _add, _edit, _connect, _delete } });
        SetBody(List.Table);
    }

    protected override async Task<IReadOnlyList<MatPaperConnection>> LoadAsync() =>
        [.. (await MatPaperTaskService.ListConnectionsAsync()).OrderBy(connection => connection.Name, StringComparer.CurrentCultureIgnoreCase)];

    protected override void UpdateActions()
    {
        var chosen = List.Table.SelectedItem;
        _edit.IsEnabled = _delete.IsEnabled = chosen is not null;
        _connect.IsVisible = chosen is { AuthMode: "oauth2" };
        _connect.IsEnabled = chosen?.ConnectUrl is not null;
    }

    private static Control NameCell(MatPaperConnection connection)
    {
        var tile = Ui.IconTile(MatPaperTexts.ConnectionIcon(connection.Kind), 34, 17);
        tile.Margin = new Thickness(0, 0, 12, 0);
        var name = new TextBlock { Text = connection.Name, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        var line = new TextBlock { Text = MatPaperTexts.ConnectionKind(connection.Kind), FontSize = MatTokens.Type.FsXs }.Themed("MatText.Muted");
        return new DockPanel { Children = { Ui.Docked(tile, Dock.Left), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, line } } } };
    }
}

/// <summary>The words and pills of MatPaper's tasks.</summary>
internal static class MatPaperTexts
{
    public static string RuleType(string type) => type switch
    {
        "imap" => T("IMAP-Postfach", "IMAP mailbox"),
        "pop3" => T("POP3-Postfach", "POP3 mailbox"),
        "smb" => T("Netzwerkfreigabe", "Network share"),
        _ => T("Ordner des Servers", "Server folder"),
    };

    public static string RuleIcon(string type) => type switch
    {
        "imap" or "pop3" => "mail",
        "smb" => "network",
        _ => "folder",
    };

    public static string ConnectionKind(string kind) => kind switch
    {
        "imap" => T("IMAP-Postfach", "IMAP mailbox"),
        "pop3" => T("POP3-Postfach", "POP3 mailbox"),
        "smb" => T("Netzwerkfreigabe (SMB)", "Network share (SMB)"),
        "googledrive" => "Google Drive",
        "onedrive" => "OneDrive",
        _ => kind,
    };

    public static string ConnectionIcon(string kind) => kind switch
    {
        "imap" or "pop3" => "mail",
        "smb" => "network",
        _ => "cloud",
    };

    public static string Account(MatPaperConnection connection)
    {
        var parts = new[] { connection.Username, connection.Host, connection.Share }.Where(part => !string.IsNullOrWhiteSpace(part));
        return string.Join(" · ", parts);
    }

    public static Control SignInPill(MatPaperConnection connection) => connection.AuthMode == "oauth2"
        ? connection.IsOAuthConnected ? new StatePill(T("Verbunden", "Connected"), "check-circle", Tone.Success) : new StatePill(T("Nicht verbunden", "Not connected"), "alert", Tone.Warning)
        : connection.HasPassword ? new StatePill(T("Passwort gespeichert", "Password saved"), "key", Tone.Success) : new StatePill(T("Kein Passwort", "No password"), "alert", Tone.Warning);

    public static string RunKind(string kind) => kind switch
    {
        "import" => T("Import-Regel", "Import rule"),
        "importgroup" => T("Import-Gruppe", "Import group"),
        "export" => T("Export-Aufgabe", "Export task"),
        "scan" => T("Speicherort durchsuchen", "Scan storage location"),
        "align" => T("Speicherort ausrichten", "Align storage location"),
        _ => kind,
    };

    public static string StateName(string state) => state switch
    {
        "success" => T("Erfolgreich", "Successful"),
        "failed" => T("Fehler", "Failed"),
        "cancelled" => T("Abgebrochen", "Cancelled"),
        "running" => T("Läuft", "Running"),
        _ => state,
    };

    public static StatePill StatePill(string state, string text) => state switch
    {
        "success" => new StatePill(text, "check-circle", Tone.Success),
        "failed" => new StatePill(text, "alert", Tone.Danger),
        "cancelled" => new StatePill(text, "x-circle", Tone.Muted),
        _ => new StatePill(text, "refresh", Tone.Accent),
    };

    public static Control LastRunCell(bool busy, MatPaperRunInfo? run)
    {
        if (busy)
        {
            return new StatePill(run?.State == "running" ? T("Läuft …", "Running …") : T("Wartet …", "Waiting …"), "refresh", Tone.Accent);
        }

        if (run is null)
        {
            return DataTable<object>.TextCell(T("Noch nie", "Never"), "Mat.TextMuted");
        }

        var pill = StatePill(run.State, Formats.When(run.StartedAt));
        ToolTip.SetTip(pill, F("{0} · {1} Dokumente", "{0} · {1} documents", StateName(run.State), Formats.Count(run.ItemsProcessed)));
        return pill;
    }

    public static string Cron(string? cron) => MatPaperTaskService.DescribeCron(cron);

    public static string NextRun(bool enabled, DateTimeOffset? next) => !enabled ? T("Ausgeschaltet", "Disabled") : next is { } at ? Formats.When(at) : T("Von Hand", "Manual");
}
