using MatDesktop;
using MatPaper.Core.Business;
using MatPaper.Core.Infrastructure;
using MatPaper.Core.Models;

namespace MatPaper;

/// <summary>
/// MatPaper was called ThixPaper until 0.1.28 (exe, setup, bundle info.schmoldt.thixpaper, folders, manifest thixpaper-update.json). An installed ThixPaper still asks
/// thixpaper-update.json: the desktop workflow writes it as a copy of matpaper-update.json, so its updater installs MatPaper (Windows: MatPaperSetup.exe --update; macOS: MatPaper.app
/// in the place of ThixPaper.app). Here MatPaper takes over what the old one leaves (MatDesktop's <see cref="MatLegacyInstall"/>):
///  - <see cref="ChoicesForFirstInstall"/>: the first install keeps ThixPaper's autostart and desktop shortcut.
///  - <see cref="TakeOver"/> (every start of the installed MatPaper): macOS moves ThixPaper.app to MatPaper.app first; then a running ThixPaper ends, its data folder (settings, libraries,
///    thixpaper.db as matpaper.db) moves to MatPaper's once, and its autostart, shortcuts, uninstall entry, program folder or bundle go.
/// The secrets (device tokens, keys, passwords) are read with ThixPaper's DPAPI entropy or Keychain service when MatPaper's do not open them (TokenStore).
/// </summary>
internal static class LegacyInstallation
{
    public static readonly MatLegacyNames Names = new("ThixPaper", "MatPaper", "info.schmoldt.thixpaper")
    {
        FileRenames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["thixpaper.db"] = Path.GetFileName(AppPaths.DatabaseFile) },
    };

    private static MatLegacyInstall Legacy => new(Names, AppPaths.DataDirectory, log: Log.Info);

    /// <summary>Only the installed MatPaper (never a development run, one with its own data folder, the self test or a snapshot).</summary>
    public static bool AppliesTo(string executablePath) =>
        !AppPaths.HasOverride && !AppInfo.IsLocalBuild &&
        (OperatingSystem.IsWindows() ? InstallService.IsInstalledExecutable(executablePath) : OperatingSystem.IsMacOS() && MatLegacyInstall.BundleOf(executablePath) is not null);

    /// <summary>Windows: the install options of a first install, ThixPaper's autostart, desktop shortcut and automatic updates where the command line says nothing.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static InstallChoices? ChoicesForFirstInstall(InstallChoices? choices)
    {
        if (InstallService.IsInstalled)
        {
            return choices;
        }

        var legacy = Legacy;
        var (desktopShortcut, autostart) = legacy.ChoicesOfOldInstallation();
        // the automatic updates as ThixPaper had them (its settings were taken over just before)
        bool? updates = legacy.EarlierAdoption == MatLegacyAdoption.Adopted ? SettingsService.Get().InstallUpdatesAutomatically : null;
        return desktopShortcut is null && autostart is null && updates is null
            ? choices
            : (choices ?? new InstallChoices()).Over(new InstallChoices(desktopShortcut, autostart, updates));
    }

    /// <summary>
    /// Windows, the setup before a first install (quiet, "--update" from ThixPaper's updater, or the assistant): the install writes settings.json (the automatic
    /// updates), which would count as data of MatPaper's own, so ThixPaper's data is taken over first.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void AdoptBeforeFirstInstall()
    {
        if (AppPaths.HasOverride || AppInfo.IsLocalBuild || InstallService.IsInstalled)
        {
            return;
        }

        Adopt(Legacy);
    }

    /// <summary>
    /// At the start of the installed MatPaper, before anything reads the data folder. Returns false when MatPaper must end now (macOS: it moves its bundle and opens again).
    /// The removal runs in the background (a folder in use is tried a few times).
    /// </summary>
    public static bool TakeOver(string executablePath)
    {
        if (!AppliesTo(executablePath))
        {
            return true;
        }

        var legacy = Legacy;
        if (OperatingSystem.IsMacOS() && legacy.OldBundleToRename(executablePath) is { } oldBundle)
        {
            legacy.StartRename(oldBundle, Path.Combine(Path.GetTempPath(), "matpaper-rename"), Path.Combine(AppPaths.LogDirectory, "update.log"));
            return false;
        }

        Adopt(legacy);

        _ = Task.Run(() => legacy.RemoveOldInstallation(executablePath,
            enableAutostart: () =>
            {
                if (!AutostartService.IsEnabled())
                {
                    AutostartService.WriteEntry(executablePath);
                }
            },
            enableDesktopShortcut: () =>
            {
                if (OperatingSystem.IsWindows() && !InstallService.HasDesktopShortcut)
                {
                    InstallService.SetDesktopShortcut(true);
                }
            }));
        return true;
    }

    /// <summary>A running ThixPaper ends, then its data folder moves here (once).</summary>
    private static void Adopt(MatLegacyInstall legacy)
    {
        legacy.StopOldProcesses();
        if (legacy.AdoptData(Path.GetFileName(AppPaths.SettingsFile), Path.GetFileName(AppPaths.DatabaseFile)) == MatLegacyAdoption.Adopted)
        {
            SettingsStore.Reset();
        }
    }
}
