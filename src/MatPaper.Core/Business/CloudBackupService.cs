using System.IO.Compression;
using System.Security.Cryptography;
using MatCloud.Contract;
using MatCloud.Contract.Backups;
using MatPaper.Core.Files;
using MatPaper.Core.Infrastructure;
using MatPaper.Core.Models;

namespace MatPaper.Core.Business;

/// <summary>A backup of the account as the settings page lists it.</summary>
public sealed record CloudBackup(string Id, string Name, long Size, DateTimeOffset CreatedAt, string DeviceName, bool FromThisComputer);

/// <summary>
/// Backups of a library to MatCloud (MatCloud contract 1.29.0, MatDesign docs/CLOUD.md 5): the folder of a folder or NAS library – every document with
/// its <c>.matpaper.json</c>, <c>Eingang/</c> and <c>.thixpaper/</c> (catalog, searches, journals, trash, blocklist; not the cache, which every computer
/// makes again) – as one ZIP, by hand or once a day. MatCloud takes at most 2 GB in one backup and keeps the last <see cref="Keep"/> of this computer;
/// every computer of the account sees them. A restore never writes into an existing library: it unpacks a backup into an empty folder and adds that folder
/// as a new library. A MatPaper library is backed up by MatPaper (its backup task "Nach MatCloud sichern").
/// </summary>
public static class CloudBackupService
{
    /// <summary>Backups MatCloud keeps of this computer.</summary>
    public const int Keep = 10;

    /// <summary>A day between two automatic backups of a library.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    /// <summary>A daily backup that failed is tried again after this.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);

    /// <summary>For tests: a smaller limit than MatCloud's 2 GB.</summary>
    internal static long? MaxBytesForTests { get; set; }

    private static long MaxBytes => MaxBytesForTests ?? BackupContract.MaxBackupBytes;

    /// <summary>The name of a backup: "MatPaper Familienablage 2026-12-13 14.30.zip" – the library and the time (no colon, MatCloud refuses it).</summary>
    public static string NameOf(Library library, DateTimeOffset at) =>
        $"MatPaper {Clean(library.Name)} {at.ToLocalTime():yyyy-MM-dd HH.mm}.zip";

    /// <summary>Whether a library can be backed up here: one with a folder (not MatPaper).</summary>
    public static bool CanBackUp(Library library) => library.Kind is LibraryKind.Folder or LibraryKind.NetworkShare;

    /// <summary>Whether the daily backup of <paramref name="library"/> is due: switched on, signed in to MatCloud, a day since the last one.</summary>
    public static bool IsDue(Library library)
    {
        var settings = SettingsService.Get();
        if (!settings.BackupToCloudDaily || !settings.Cloud.IsConnected || !CanBackUp(library) || AccessPolicy.IsCloudDisabled)
        {
            return false;
        }

        return !settings.CloudBackupTimes.TryGetValue(library.Id, out var last) || AppClock.UtcNow - last >= Interval;
    }

    /// <summary>The daily backup: like <see cref="BackUpAsync"/>; a failure is logged and tried again an hour later (not every round of the watch loop).</summary>
    public static async Task RunDueAsync(Library library, CancellationToken cancellationToken)
    {
        try
        {
            await BackUpAsync(library, cancellationToken);
        }
        catch (Exception exception) when (exception is BusinessException or CloudException or HttpRequestException or IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Backup of the library {library.Id} to MatCloud failed: {exception.Message}");
            SettingsService.Remember(settings => settings with { CloudBackupTimes = new(settings.CloudBackupTimes) { [library.Id] = AppClock.UtcNow - Interval + RetryAfter } });
        }
    }

    /// <summary>Backs up the open library now (the button of the settings page).</summary>
    public static Task<CloudBackup> BackUpNowAsync(CancellationToken cancellationToken = default) =>
        BackUpAsync(LibraryService.RequireSession().Library, cancellationToken);

    /// <summary>Packs the folder of <paramref name="library"/> into a ZIP and uploads it; remembers when.</summary>
    public static async Task<CloudBackup> BackUpAsync(Library library, CancellationToken cancellationToken = default)
    {
        AccessPolicy.EnsureCloudAllowed();
        if (!CanBackUp(library))
        {
            throw new BusinessException(T("Eine MatPaper-Bibliothek sichert MatPaper selbst (Aufgaben › In MatPaper); hier werden Ordner- und NAS-Bibliotheken gesichert.", "MatPaper backs up a MatPaper library itself (Tasks › In MatPaper); folder and NAS libraries are backed up here."));
        }

        var root = RootOf(library);
        if (!File.Exists(LibraryLayout.ManifestFile(root)))
        {
            throw new BusinessException(T("Der Ordner der Bibliothek ist nicht erreichbar oder noch keine Bibliothek.", "The library’s folder can’t be reached or isn’t a library yet."));
        }

        var size = await Task.Run(() => FilesOf(root).Sum(file => new FileInfo(file).Length), cancellationToken);
        if (size > MaxBytes)
        {
            throw new BusinessException(F("Die Bibliothek ist mit {0} zu groß für eine Sicherung in MatCloud (höchstens {1}). Sichere sie mit einer Export-Aufgabe auf eine Platte oder NAS.", "At {0} the library is too large for a backup in MatCloud (at most {1}). Back it up to a drive or NAS with an export task.", Format.Bytes(size), Format.Bytes(MaxBytes)));
        }

        using var client = await Task.Run(CloudSyncService.ConnectedClient, cancellationToken) ?? throw new BusinessException(T("Dieser Computer ist nicht mit MatCloud verbunden (Einstellungen › MatCloud).", "This computer isn’t connected to MatCloud (Settings › MatCloud)."));
        var zip = Path.Combine(Path.GetTempPath(), $"matpaper-backup-{Guid.NewGuid():N}.zip");
        try
        {
            await Task.Run(() => Pack(root, zip), cancellationToken);
            BackupInfo sent;
            await using (var file = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous))
            {
                try
                {
                    sent = await client.UploadBackupAsync(NameOf(library, AppClock.UtcNow), file, Keep, cancellationToken);
                }
                catch (CloudException exception)
                {
                    throw new BusinessException(exception.Message);
                }
            }

            SettingsService.Remember(settings => settings with { CloudBackupTimes = new(settings.CloudBackupTimes) { [library.Id] = AppClock.UtcNow } });
            Log.Info($"Library {library.Id} backed up to MatCloud ({sent.Size} bytes).");
            return Of(sent);
        }
        finally
        {
            File.Delete(zip);
        }
    }

    /// <summary>The backups of MatPaper in the account (every computer), the newest first.</summary>
    public static async Task<IReadOnlyList<CloudBackup>> ListAsync(CancellationToken cancellationToken = default)
    {
        AccessPolicy.EnsureCloudAllowed();
        using var client = await Task.Run(CloudSyncService.ConnectedClient, cancellationToken) ?? throw new BusinessException(T("Dieser Computer ist nicht mit MatCloud verbunden (Einstellungen › MatCloud).", "This computer isn’t connected to MatCloud (Settings › MatCloud)."));
        try
        {
            return [.. (await client.ListBackupsAsync(cancellationToken)).Items.OrderByDescending(b => b.CreatedAt).Select(Of)];
        }
        catch (CloudException exception)
        {
            throw new BusinessException(exception.Message);
        }
    }

    /// <summary>When this computer last backed up <paramref name="library"/>, or null.</summary>
    public static DateTimeOffset? LastBackupOf(Guid library) =>
        SettingsService.Get().CloudBackupTimes.TryGetValue(library, out var at) ? at : null;

    /// <summary>
    /// Restores a backup into <paramref name="folder"/> (empty or not there yet) and adds it as a new folder library named <paramref name="name"/>.
    /// The bytes are checked against the SHA-256 MatCloud names; a path in the ZIP that would leave the folder is refused.
    /// </summary>
    public static async Task<Library> RestoreAsync(string backupId, string folder, string name, CancellationToken cancellationToken = default)
    {
        AccessPolicy.EnsureCloudAllowed();
        if (name.Trim().Length == 0)
        {
            throw new BusinessException(T("Wie soll die wiederhergestellte Bibliothek heißen?", "What should the restored library be called?"), "name");
        }

        var target = Path.GetFullPath(folder.Trim().Length == 0 ? throw new BusinessException(T("Wähle einen leeren Ordner.", "Choose an empty folder."), "folder") : folder);
        if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
        {
            throw new BusinessException(T("Der Ordner ist nicht leer. Eine Sicherung wird nur in einen leeren Ordner zurückgeholt.", "The folder isn’t empty. A backup is only restored into an empty folder."), "folder");
        }

        using var client = await Task.Run(CloudSyncService.ConnectedClient, cancellationToken) ?? throw new BusinessException(T("Dieser Computer ist nicht mit MatCloud verbunden (Einstellungen › MatCloud).", "This computer isn’t connected to MatCloud (Settings › MatCloud)."));
        var zip = Path.Combine(Path.GetTempPath(), $"matpaper-restore-{Guid.NewGuid():N}.zip");
        try
        {
            BackupInfo info;
            try
            {
                info = (await client.ListBackupsAsync(cancellationToken)).Items.FirstOrDefault(b => b.Id == backupId)
                       ?? throw new BusinessException(T("Diese Sicherung gibt es in MatCloud nicht mehr.", "This backup no longer exists in MatCloud."));
                await using var file = new FileStream(zip, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
                await client.DownloadBackupAsync(backupId, file, cancellationToken);
            }
            catch (CloudException exception)
            {
                throw new BusinessException(exception.Message);
            }

            await using (var check = File.OpenRead(zip))
            {
                if (!string.Equals(Convert.ToHexStringLower(await SHA256.HashDataAsync(check, cancellationToken)), info.Sha256, StringComparison.Ordinal))
                {
                    throw new BusinessException(T("Die Sicherung kam beschädigt an. Bitte noch einmal versuchen.", "The backup arrived damaged. Please try again."));
                }
            }

            await Task.Run(() => Unpack(zip, target), cancellationToken);
            return LibraryService.Save(new LibraryInput { Name = name.Trim(), Kind = LibraryKind.Folder, FolderPath = target });
        }
        finally
        {
            File.Delete(zip);
        }
    }

    /// <summary>The files of a backup: everything below the library but its cache.</summary>
    internal static IEnumerable<string> FilesOf(string root)
    {
        var cache = Path.TrimEndingDirectorySeparator(LibraryLayout.CacheDirectory(root)) + Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(path => !path.StartsWith(cache, StringComparison.Ordinal));
    }

    /// <summary>The ZIP of a library folder, paths with '/'; documents that are compressed already (PDF, pictures) are stored as they are.</summary>
    internal static void Pack(string root, string zip)
    {
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        foreach (var path in FilesOf(root))
        {
            var entry = Path.GetRelativePath(root, path).Replace('\\', '/');
            var level = Path.GetExtension(path).ToLowerInvariant() is ".pdf" or ".jpg" or ".jpeg" or ".png" or ".webp" or ".heic" or ".zip" or ".docx" or ".xlsx"
                ? CompressionLevel.NoCompression
                : CompressionLevel.Optimal;
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var target = archive.CreateEntry(entry, level).Open();
            source.CopyTo(target);
        }
    }

    /// <summary>Unpacks a backup into <paramref name="target"/>; it has to be a library (<c>.thixpaper/library.json</c>) and every path has to stay inside.</summary>
    internal static void Unpack(string zip, string target)
    {
        using var archive = ZipFile.OpenRead(zip);
        var inside = Path.TrimEndingDirectorySeparator(target) + Path.DirectorySeparatorChar;
        if (!archive.Entries.Any(e => e.FullName == $"{LibraryLayout.DataFolder}/library.json"))
        {
            throw new BusinessException(T("Diese Sicherung ist keine Bibliothek von MatPaper.", "This backup isn’t a MatPaper library."));
        }

        if (archive.Entries.Any(e => !Path.GetFullPath(Path.Combine(target, e.FullName)).StartsWith(inside, StringComparison.Ordinal)))
        {
            throw new BusinessException(T("Die Sicherung enthält Pfade außerhalb der Bibliothek und wird nicht zurückgeholt.", "The backup contains paths outside the library and won’t be restored."));
        }

        Directory.CreateDirectory(target);
        archive.ExtractToDirectory(target);
    }

    private static string RootOf(Library library) =>
        LibraryService.Current?.Id == library.Id && LibraryService.CurrentRoot is { } open ? open : library.FolderPath;

    private static CloudBackup Of(BackupInfo info) => new(info.Id, info.Name, info.Size, info.CreatedAt, info.DeviceName, info.OwnDevice);

    private static string Clean(string name)
    {
        var cleaned = new string(name.Trim().Select(c => char.IsControl(c) || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '-' : c).ToArray());
        return cleaned.Length == 0 ? "Bibliothek" : cleaned[..Math.Min(cleaned.Length, 100)];
    }
}
