using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MatCloud.Contract;
using MatDesktop;
using MatPaper.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Infrastructure;
using MatPaper.Core.Models;
using MatPaper.Dialogs;

namespace MatPaper.Pages;

/// <summary>
/// The settings of this computer in tabs. Every change goes through the business layer (SettingsService, AutostartService,
/// CloudSyncService, UpdateService), which checks values and policies; an error is shown at its field or above the
/// tabs. A configuration locked by the organisation (<see cref="AccessPolicy.IsConfigurationLocked"/>) is shown read-only.
/// </summary>
public partial class SettingsPage : UserControl
{
    public const string GeneralTab = "general";
    public const string LibraryTab = "library";
    public const string ImportTab = "import";
    public const string CloudTab = "cloud";
    public const string UpdatesTab = "updates";
    public const string AdvancedTab = "advanced";

    private bool _isLoading;
    private UpdateManifest? _availableUpdate;
    private CancellationTokenSource? _browserSignIn;
    private string? _browserAddress;

    public SettingsPage()
    {
        InitializeComponent();
        PolicyHint.Text = T(@"Administratoren können MatPaper per Richtlinie einschränken (LockConfiguration, DisableCloud, DisableUpdates, DisableDelete, DisableMatPaper) – unter Windows in HKLM\SOFTWARE\Policies\MatPaper, unter macOS per Konfigurationsprofil info.schmoldt.matpaper.desktop.",
            @"Administrators can restrict MatPaper by policy (LockConfiguration, DisableCloud, DisableUpdates, DisableDelete, DisableMatPaper) – on Windows in HKLM\SOFTWARE\Policies\MatPaper, on macOS with the configuration profile info.schmoldt.matpaper.desktop.");
        AutostartSwitch.IsCheckedChanged += (_, _) => Apply(() =>
        {
            if (AutostartSwitch.IsChecked == true)
            {
                AutostartService.Enable(App.ExecutablePath);
            }
            else
            {
                AutostartService.Disable();
            }
        });
        TrayRow.Description = TrayBehavior.Description;
        TraySwitch.IsCheckedChanged += (_, _) => Apply(() => SettingsService.Update(settings => settings with { MinimizeToTray = TraySwitch.IsChecked == true }));
        LanguageRow.LanguageChanged += (_, language) => Apply(() => SettingsService.Update(settings => settings with { Language = language }));
        LanguageRow.RestartRequested += (_, _) => App.Instance.Restart();
        ThemeChoice.SelectionChanged += (_, _) => Apply(() => SettingsService.Update(settings => settings with { Theme = (ThemeChoice)Math.Max(0, ThemeChoice.SelectedIndex) }));
        ScanOnStartSwitch.IsCheckedChanged += (_, _) => Apply(() => SettingsService.Update(settings => settings with { ScanOnStart = ScanOnStartSwitch.IsChecked == true }));
        WatchIntervalBox.ValueChanged += (_, _) => Apply(() => SettingsService.Update(settings => settings with { WatchIntervalSeconds = Whole(WatchIntervalBox) }));
        ShareCacheSwitch.IsCheckedChanged += (_, _) => Apply(() => SettingsService.Update(settings => settings with { ShareCache = ShareCacheSwitch.IsChecked == true }));
        ThumbnailSizeSlider.ValueChanged += (_, _) => Apply(() => SettingsService.Remember(settings => settings with { ThumbnailSize = (int)Math.Round(ThumbnailSizeSlider.Value) }));
        SkipDuplicatesSwitch.IsCheckedChanged += (_, _) => Apply(() => SettingsService.Update(settings => settings with { ImportSkipsDuplicates = SkipDuplicatesSwitch.IsChecked == true }));
        BackupDailySwitch.IsCheckedChanged += (_, _) => Apply(() => SettingsService.Update(settings => settings with { BackupToCloudDaily = BackupDailySwitch.IsChecked == true }));
        CheckUpdatesSwitch.IsCheckedChanged += (_, _) => Apply(() => SettingsService.Update(settings => settings with { CheckForUpdates = CheckUpdatesSwitch.IsChecked == true }));
        AutoInstallSwitch.IsCheckedChanged += (_, _) => Apply(() => SettingsService.Update(settings => settings with { InstallUpdatesAutomatically = AutoInstallSwitch.IsChecked == true }));

        UpdateCoordinator.Checked += (_, result) => ShowUpdateResult(result);
        Ui.WhileShown(this, Subscribe, Unsubscribe, Load);
        Load();
    }

    /// <summary>A sign-in in the browser is waiting for its confirmation (the main window stays open meanwhile).</summary>
    public bool IsSigningInInBrowser => _browserSignIn is not null;

    public void SelectTab(string tab) => Tabs.SelectedItem = tab switch
    {
        LibraryTab => LibraryTabItem,
        ImportTab => ImportTabItem,
        CloudTab => CloudTabItem,
        UpdatesTab => UpdatesTabItem,
        AdvancedTab => AdvancedTabItem,
        _ => GeneralTabItem,
    };

    private void Subscribe()
    {
        SettingsService.Changed += OnSettingsChanged;
        CloudSyncService.StatusChanged += OnCloudStatus;
    }

    private void Unsubscribe()
    {
        SettingsService.Changed -= OnSettingsChanged;
        CloudSyncService.StatusChanged -= OnCloudStatus;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings) => Ui.Post(Load);

    private void OnCloudStatus(object? sender, SyncStatus status) => Ui.Post(LoadCloud);

    /// <summary>Shows the stored settings (again after every change, also from the tray or the sidebar).</summary>
    private void Load()
    {
        _isLoading = true;
        try
        {
            var settings = SettingsService.Get();
            var locked = AccessPolicy.IsConfigurationLocked;
            if (locked)
            {
                PolicyNote.Show(T("Von deiner Organisation festgelegt: die Einstellungen sind gesperrt (Richtlinie LockConfiguration). Du kannst sie ansehen, aber nicht ändern.", "Set by your organization: the settings are locked (policy LockConfiguration). You can view them but not change them."), InfoSeverity.Info);
            }
            else if (AccessPolicy.IsCloudDisabled || AccessPolicy.AreUpdatesDisabled || AccessPolicy.IsDeleteDisabled || AccessPolicy.IsMatPaperDisabled)
            {
                PolicyNote.Show(T("Von deiner Organisation festgelegt: was eine Richtlinie bestimmt, ist hier ausgeschaltet.", "Set by your organization: what a policy decides is turned off here."), InfoSeverity.Info);
            }
            else
            {
                PolicyNote.Hide();
            }

            AutostartSwitch.IsChecked = AutostartService.IsEnabled();
            AutostartSwitch.IsEnabled = AutostartService.IsSupported && !locked;
            TraySwitch.IsChecked = settings.MinimizeToTray;
            ThemeChoice.SelectedIndex = (int)settings.Theme;
            LanguageRow.Show(settings.Language);
            ScanOnStartSwitch.IsChecked = settings.ScanOnStart;
            WatchIntervalBox.Value = settings.WatchIntervalSeconds;
            ShareCacheSwitch.IsChecked = settings.ShareCache;
            ThumbnailSizeSlider.Value = settings.ThumbnailSize;
            SkipDuplicatesSwitch.IsChecked = settings.ImportSkipsDuplicates;
            CheckUpdatesSwitch.IsChecked = settings.CheckForUpdates;
            AutoInstallSwitch.IsChecked = settings.InstallUpdatesAutomatically;
            foreach (var control in new Control[]
                     {
                         TraySwitch, ThemeChoice, LanguageRow, ScanOnStartSwitch, WatchIntervalBox, ShareCacheSwitch, SkipDuplicatesSwitch, ResetButton,
                     })
            {
                control.IsEnabled = !locked;
            }

            InstalledVersionText.Text = MatVersion.Value(AppInfo.Version, AppInfo.Channel);
            ChannelText.Text = AppInfo.Channel switch
            {
                "release" => "Release (Branch main)",
                "nightly" => "Nightly (Branch dev)",
                _ => T("Lokaler Build – keine Updates", "Local build – no updates"),
            };
            LastCheckText.Text = UpdateService.LastCheck is { } last ? Formats.When(last) : "–";
            CheckUpdateButton.IsEnabled = UpdateService.CanUpdate;
            CheckUpdatesSwitch.IsEnabled = AutoInstallSwitch.IsEnabled = UpdateService.CanUpdate && !locked;
            LauncherManagedCard.IsVisible = LauncherLink.IsManaged;

            DataFolderRow.Description = AppPaths.DataDirectory;
            LoadCloud();
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void LoadCloud()
    {
        var cloud = SettingsService.Get().Cloud;
        var status = CloudSyncService.Status;
        CloudLogin.IsVisible = !cloud.IsConnected;
        CloudConnected.IsVisible = cloud.IsConnected;
        CloudLogin.IsEnabled = !AccessPolicy.IsCloudDisabled;
        if (AccessPolicy.IsCloudDisabled)
        {
            CloudMessage.Show(T("Von deiner Organisation festgelegt: die Cloud-Synchronisierung ist ausgeschaltet (Richtlinie DisableCloud).", "Set by your organization: cloud sync is turned off (policy DisableCloud)."), InfoSeverity.Warning);
        }
        else if (status.State == CloudState.SignedOut)
        {
            CloudMessage.Show(status.Message, InfoSeverity.Warning);
        }

        if (!cloud.IsConnected)
        {
            if (string.IsNullOrEmpty(ServerUrlBox.Text))
            {
                ServerUrlBox.Text = cloud.ServerUrl.Length > 0 ? cloud.ServerUrl : CloudSyncService.DefaultServerUrl;
            }

            if (string.IsNullOrEmpty(UserNameBox.Text))
            {
                UserNameBox.Text = cloud.UserName;
            }

            if (string.IsNullOrEmpty(DeviceNameBox.Text))
            {
                DeviceNameBox.Text = cloud.DeviceName.Length > 0 ? cloud.DeviceName : AppInfo.MachineName;
            }

            return;
        }

        ServerUrlBox.Text = cloud.ServerUrl; // not shown now: after signing out the sign-in starts with it
        CloudServerText.Text = cloud.ServerUrl;
        CloudAccountText.Text = cloud.DisplayName.Length > 0 && cloud.DisplayName != cloud.UserName ? $"{cloud.DisplayName} ({cloud.UserName})" : cloud.UserName;
        CloudDeviceText.Text = cloud.DeviceName;
        CloudStateText.Text = status.Message;
        CloudLastSyncText.Text = status.LastSync is { } last ? Formats.When(last) : "–";
        LoadBackup();
    }

    private void LoadBackup()
    {
        var library = LibraryService.Current;
        var canBackUp = library is not null && CloudBackupService.CanBackUp(library) && !AccessPolicy.IsCloudDisabled;
        BackupDailySwitch.IsChecked = SettingsService.Get().BackupToCloudDaily;
        BackupDailySwitch.IsEnabled = !AccessPolicy.IsConfigurationLocked && !AccessPolicy.IsCloudDisabled;
        BackupNowButton.IsEnabled = canBackUp;
        RestoreButton.IsEnabled = !AccessPolicy.IsCloudDisabled;
        BackupDailyRow.Description = library is null
            ? T("Einmal am Tag die geöffnete Bibliothek, solange MatPaper läuft.", "The open library once a day, while MatPaper is running.")
            : !CloudBackupService.CanBackUp(library)
                ? F("„{0}“ liegt in MatPaper – MatPaper sichert sie selbst (Aufgaben › In MatPaper).", "“{0}” is in MatPaper – MatPaper backs it up itself (Tasks › In MatPaper).", library.Name)
                : CloudBackupService.LastBackupOf(library.Id) is { } at
                    ? F("Einmal am Tag die geöffnete Bibliothek. „{0}“ zuletzt gesichert: {1}.", "The open library once a day. “{0}” last backed up: {1}.", library.Name, Formats.When(at))
                    : F("Einmal am Tag die geöffnete Bibliothek. „{0}“ ist noch nicht gesichert.", "The open library once a day. “{0}” is not backed up yet.", library.Name);
    }

    private async void OnBackupNowClick(object? sender, RoutedEventArgs e)
    {
        BackupNowButton.IsEnabled = false;
        CloudMessage.Show(T("Die Bibliothek wird gesichert …", "Backing up the library …"), InfoSeverity.Info);
        try
        {
            var backup = await CloudBackupService.BackUpNowAsync();
            CloudMessage.Show(F("Gesichert: {0} ({1}).", "Backed up: {0} ({1}).", backup.Name, Formats.Bytes(backup.Size)), InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            CloudMessage.Show(exception.Message, InfoSeverity.Error);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            CloudMessage.Show(T("Die Sicherung ist fehlgeschlagen: ", "The backup failed: ") + exception.Message, InfoSeverity.Error);
        }
        finally
        {
            LoadBackup();
        }
    }

    private async void OnRestoreClick(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<CloudBackup> backups;
        try
        {
            backups = await CloudBackupService.ListAsync();
        }
        catch (Exception exception) when (exception is BusinessException or HttpRequestException)
        {
            CloudMessage.Show(exception.Message, InfoSeverity.Error);
            return;
        }

        if (backups.Count == 0)
        {
            CloudMessage.Show(T("In MatCloud liegt noch keine Sicherung von MatPaper.", "MatCloud has no MatPaper backup yet."), InfoSeverity.Info);
            return;
        }

        var entries = backups.Select(b => new ChoiceEntry(b.Id, "archive", b.Name,
            $"{Formats.When(b.CreatedAt)} · {b.DeviceName}{(b.FromThisComputer ? T(" (dieser Computer)", " (this computer)") : "")} · {Formats.Bytes(b.Size)}")).ToList();
        var id = await ChooseDialog.ShowAsync(Ui.WindowOf(this), T("Sicherung wiederherstellen", "Restore backup"), T("Weiter", "Continue"), entries);
        if (id is null)
        {
            return;
        }

        var folder = await FolderPicker.PickAsync(this, T("Leeren Ordner für die wiederhergestellte Bibliothek wählen", "Choose an empty folder for the restored library"));
        if (folder is null)
        {
            return;
        }

        var chosen = backups.First(b => b.Id == id);
        var name = chosen.Name.StartsWith("MatPaper ", StringComparison.Ordinal) ? chosen.Name[9..] : chosen.Name;
        name = (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name) + T(" (Sicherung)", " (backup)");
        CloudMessage.Show(T("Die Sicherung wird geladen …", "Loading the backup …"), InfoSeverity.Info);
        try
        {
            var library = await CloudBackupService.RestoreAsync(id, folder, name);
            CloudMessage.Show(F("Wiederhergestellt als neue Bibliothek „{0}“ in {1}. Öffne sie oben über die Bibliotheken.", "Restored as the new library “{0}” in {1}. Open it above from the libraries.", library.Name, library.FolderPath), InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            CloudMessage.Show(exception.Message, InfoSeverity.Error);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            CloudMessage.Show(T("Das Wiederherstellen ist fehlgeschlagen: ", "The restore failed: ") + exception.Message, InfoSeverity.Error);
        }
    }

    private void Apply(Action change)
    {
        if (_isLoading)
        {
            return;
        }

        try
        {
            FormErrors.ShowError(this, null, "");
            PageMessage.Hide();
            change();
        }
        catch (BusinessException exception)
        {
            ShowError(exception.Message, exception.Field);
            Load();
        }
    }

    /// <summary>Says above the tabs what the window did meanwhile (an album dragged in the menu went elsewhere, or why not).</summary>
    internal void ShowMessage(string message, InfoSeverity severity)
    {
        PageMessage.Show(message, severity);
        PageMessage.BringIntoView();
    }

    private void ShowError(string message, string? field)
    {
        if (!FormErrors.ShowError(this, field, message))
        {
            PageMessage.Show(message, InfoSeverity.Error);
        }
    }

    private static int Whole(NumericUpDown box) => (int)Math.Round(box.Value ?? 0);

    // ---------------------------------------------------------------------------------------------------------------- Hinzufügen

    private void OnTasksClick(object? sender, RoutedEventArgs e) => Ui.MainOf(this)?.ShowTasks();

    // ---------------------------------------------------------------------------------------------------------------- Erweitert

    private async void OnResetClick(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmDialog.AskAsync(Ui.WindowOf(this), T("Einstellungen zurücksetzen?", "Reset settings?"),
                T("Erscheinungsbild, Bibliothek, Hinzufügen (auch die überwachten Ordner) und Updates gehen auf den Anfang. Bibliotheken und die Cloud bleiben.", "Appearance, library, adding (also the watched folders) and updates go back to the start. Libraries and the cloud stay."),
                T("Zurücksetzen", "Reset"), isDestructive: true))
        {
            return;
        }

        Apply(() =>
        {
            SettingsService.Update(current => new AppSettings { FirstStartDone = current.FirstStartDone, WindowWidth = current.WindowWidth, WindowHeight = current.WindowHeight });
            PageMessage.Show(T("Die Einstellungen sind zurückgesetzt.", "The settings have been reset."), InfoSeverity.Success);
        });
    }

    private void OnOpenDataFolderClick(object? sender, RoutedEventArgs e) => Ui.OpenExternal(AppPaths.DataDirectory);

    private void OnOpenLogFolderClick(object? sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.LogDirectory);
        Ui.OpenExternal(AppPaths.LogDirectory);
    }

    // ---------------------------------------------------------------------------------------------------------------- Cloud

    /// <summary>The first way: MatCloud shows a code, the browser opens, the person confirms it there; MatPaper waits (Abbrechen ends it).</summary>
    private async void OnBrowserConnectClick(object? sender, RoutedEventArgs e)
    {
        if (_browserSignIn is not null)
        {
            return;
        }

        CloudMessage.Hide();
        FormErrors.ShowError(this, null, "");
        _browserSignIn = new CancellationTokenSource();
        ServerUrlBox.IsEnabled = DeviceNameBox.IsEnabled = BrowserConnectButton.IsEnabled = ShowPasswordSignInButton.IsEnabled = false;
        try
        {
            if (await CloudSyncService.ConnectInBrowserAsync(ServerUrlBox.Text ?? "", DeviceNameBox.Text ?? "", start => Ui.Post(() => ShowBrowserCode(start)),
                    Ui.OpenExternal, _browserSignIn.Token))
            {
                CloudMessage.Show(T("Verbunden. Deine Bibliotheken und Vorgaben werden jetzt mit der MatCloud abgeglichen.", "Connected. Your libraries and defaults are now synced with MatCloud."), InfoSeverity.Success);
            }
        }
        catch (BusinessException exception)
        {
            if (!FormErrors.ShowError(this, exception.Field, exception.Message))
            {
                CloudMessage.Show(exception.Message, InfoSeverity.Error);
            }
        }
        finally
        {
            _browserSignIn.Dispose();
            _browserSignIn = null;
            ServerUrlBox.IsEnabled = DeviceNameBox.IsEnabled = BrowserConnectButton.IsEnabled = ShowPasswordSignInButton.IsEnabled = true;
            ShowSignInWay(password: false);
            LoadCloud();
        }
    }

    /// <summary>The code of a started sign-in in the browser, big, with the hint to confirm it there.</summary>
    internal void ShowBrowserCode(DeviceLinkStart start)
    {
        _browserAddress = start.VerificationUrl;
        BrowserCodeText.Text = start.Code;
        BrowserSignIn.IsVisible = PasswordSignIn.IsVisible = false;
        BrowserCode.IsVisible = true;
        FocusAfterLayout(CancelLinkButton);
    }

    /// <summary>The way to sign in: in the browser (first) or with user name and password (second).</summary>
    internal void ShowSignInWay(bool password)
    {
        BrowserCode.IsVisible = false;
        BrowserSignIn.IsVisible = !password;
        PasswordSignIn.IsVisible = password;
    }

    private void OnShowPasswordSignInClick(object? sender, RoutedEventArgs e)
    {
        ShowSignInWay(password: true);
        FocusAfterLayout(string.IsNullOrEmpty(UserNameBox.Text) ? UserNameBox : PasswordBox);
    }

    private void OnShowBrowserSignInClick(object? sender, RoutedEventArgs e)
    {
        ShowSignInWay(password: false);
        FocusAfterLayout(BrowserConnectButton);
    }

    /// <summary>A control that has just become visible takes the focus once it is laid out (before that it cannot).</summary>
    private static void FocusAfterLayout(Control control) =>
        Dispatcher.UIThread.Post(() => control.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);

    private void OnOpenLinkClick(object? sender, RoutedEventArgs e)
    {
        if (_browserAddress is not null)
        {
            Ui.OpenExternal(_browserAddress);
        }
    }

    private void OnCancelLinkClick(object? sender, RoutedEventArgs e) => _browserSignIn?.Cancel();

    /// <summary>The second way: user name and password of a local account of MatCloud.</summary>
    private async void OnConnectClick(object? sender, RoutedEventArgs e)
    {
        ConnectButton.IsEnabled = false;
        CloudMessage.Hide();
        try
        {
            FormErrors.ShowError(this, null, "");
            await CloudSyncService.ConnectAsync(ServerUrlBox.Text ?? "", UserNameBox.Text ?? "", PasswordBox.Text ?? "", DeviceNameBox.Text ?? "");
            PasswordBox.Text = "";
            CloudMessage.Show(T("Verbunden. Deine Bibliotheken und Vorgaben werden jetzt mit der MatCloud abgeglichen.", "Connected. Your libraries and defaults are now synced with MatCloud."), InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            if (!FormErrors.ShowError(this, exception.Field, exception.Message))
            {
                CloudMessage.Show(exception.Message, InfoSeverity.Error);
            }
        }
        finally
        {
            ConnectButton.IsEnabled = true;
            LoadCloud();
        }
    }

    private void OnSyncNowClick(object? sender, RoutedEventArgs e) => CloudSyncService.Kick();

    private void OnOpenCloudClick(object? sender, RoutedEventArgs e) => Ui.OpenExternal(SettingsService.Get().Cloud.ServerUrl);

    private async void OnDisconnectClick(object? sender, RoutedEventArgs e)
    {
        if (!await ConfirmDialog.AskAsync(Ui.WindowOf(this), T("Von der Cloud abmelden?", "Sign out of the cloud?"),
                T("Dieser Computer wird aus deinem Cloud-Konto entfernt und gleicht nicht mehr ab. Bibliotheken und Vorgaben auf diesem Computer bleiben erhalten.", "This computer is removed from your cloud account and stops syncing. Libraries and defaults on this computer are kept."),
                T("Abmelden", "Sign out"), isDestructive: true))
        {
            return;
        }

        await CloudSyncService.DisconnectAsync();
        CloudMessage.Show(T("Abgemeldet.", "Signed out."), InfoSeverity.Info);
        LoadCloud();
    }

    // ---------------------------------------------------------------------------------------------------------------- Updates

    private async void OnCheckUpdateClick(object? sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        try
        {
            ShowUpdateResult(await UpdateCoordinator.CheckAsync());
        }
        catch (BusinessException exception)
        {
            UpdateMessage.Show(exception.Message, InfoSeverity.Error);
        }
        finally
        {
            CheckUpdateButton.IsEnabled = UpdateService.CanUpdate;
            LastCheckText.Text = UpdateService.LastCheck is { } last ? Formats.When(last) : "–";
        }
    }

    private void ShowUpdateResult(UpdateCheckResult result)
    {
        _availableUpdate = result.Manifest;
        InstallUpdateButton.IsVisible = result is { IsUpdateAvailable: true, CanInstall: true }; // else the message names the way
        UpdateMessage.Show(result.Message, result.HasFailed ? InfoSeverity.Warning : result.IsUpdateAvailable ? InfoSeverity.Success : InfoSeverity.Info);
    }

    private async void OnInstallUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_availableUpdate is null)
        {
            return;
        }

        InstallUpdateButton.IsEnabled = CheckUpdateButton.IsEnabled = false;
        UpdateProgress.IsVisible = true;
        try
        {
            await UpdateCoordinator.InstallAsync(_availableUpdate, new Progress<double>(value => UpdateProgress.Value = value));
        }
        catch (Exception exception) when (exception is BusinessException or HttpRequestException or IOException)
        {
            UpdateMessage.Show(T("Das Update ist fehlgeschlagen: ", "The update failed: ") + exception.Message, InfoSeverity.Error);
            InstallUpdateButton.IsEnabled = CheckUpdateButton.IsEnabled = true;
            UpdateProgress.IsVisible = false;
        }
    }

    /// <summary>An app MatLauncher keeps up to date: its page in the launcher (MatLauncher docs/MANAGED-APPS.md).</summary>
    private void OnShowInLauncherClick(object? sender, RoutedEventArgs e) => LauncherLink.ShowInLauncher();

    private void OnReleasePageClick(object? sender, RoutedEventArgs e) => Ui.OpenExternal(UpdateService.ReleasePageUrl(AppInfo.IsLocalBuild ? "release" : AppInfo.Channel));
}
