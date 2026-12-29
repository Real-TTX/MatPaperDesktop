using MatPaper.Core.Business;

namespace MatPaper.Tests;

/// <summary>Linux: temporary files belong to one user, and a program from the Snap Store gets a copy it can read (LinuxFiles, a copy from MatLauncher tools/linux).</summary>
public sealed class LinuxFilesTests : IDisposable
{
    private const string Thunderbird = "thunderbird_thunderbird.desktop";

    private readonly string _folder = Directory.CreateTempSubdirectory("linux-files-").FullName;
    private readonly string _entries = LinuxFiles.SnapEntries;
    private readonly string _snaps = LinuxFiles.Snaps;
    private readonly string _home = LinuxFiles.Home;

    public LinuxFilesTests()
    {
        LinuxFiles.SnapEntries = Directory.CreateDirectory(Path.Combine(_folder, "entries")).FullName;
        LinuxFiles.Snaps = Path.Combine(_folder, "snap");
        LinuxFiles.Home = Directory.CreateDirectory(Path.Combine(_folder, "home")).FullName;
        File.WriteAllText(Path.Combine(LinuxFiles.SnapEntries, Thunderbird), "[Desktop Entry]\nX-SnapInstanceName=thunderbird\nX-SnapAppName=thunderbird\nExec=thunderbird %u\n");
    }

    public void Dispose()
    {
        LinuxFiles.SnapEntries = _entries;
        LinuxFiles.Snaps = _snaps;
        LinuxFiles.Home = _home;
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void A_temporary_folder_is_open_to_its_user_only()
    {
        var name = "linux-files-test-" + Guid.NewGuid().ToString("N")[..8];
        var folder = LinuxFiles.TemporaryFolder(name);
        if (!OperatingSystem.IsLinux())
        {
            Assert.Equal(Path.Combine(Path.GetTempPath(), name), folder); // the folder for temporary files belongs to the user there
            return;
        }

        try
        {
            Assert.Equal(Path.Combine(Path.GetTempPath(), $"{name}-{Environment.UserName}"), folder);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));

            // one that was left open is closed, and it stays the same folder
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            Assert.Equal(folder, LinuxFiles.TemporaryFolder(name));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_folder_that_somebody_else_laid_out_is_not_taken()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var name = "linux-files-test-" + Guid.NewGuid().ToString("N")[..8];
        var link = Path.Combine(Path.GetTempPath(), $"{name}-{Environment.UserName}");
        var elsewhere = Directory.CreateDirectory(Path.Combine(_folder, "elsewhere")).FullName;
        var rights = File.GetUnixFileMode(elsewhere);
        Directory.CreateSymbolicLink(link, elsewhere);
        try
        {
            var folder = LinuxFiles.TemporaryFolder(name);
            Assert.NotEqual(link, folder);
            Assert.StartsWith(Path.Combine(Path.GetTempPath(), name + "-"), folder);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
            Assert.Equal(folder, LinuxFiles.TemporaryFolder(name)); // the same as long as the program runs
            Assert.Equal(rights, File.GetUnixFileMode(elsewhere));
            Directory.Delete(folder);
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Fact]
    public void A_snap_gets_a_copy_of_a_file_it_would_not_see()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var file = Path.Combine(_folder, "Rechnung für Müller.pdf");
        File.WriteAllText(file, "PDF");

        var copy = LinuxFiles.ForProgram(file, Thunderbird);

        Assert.StartsWith(Path.Combine(LinuxFiles.Home, "snap", "thunderbird", "common") + "/", copy);
        Assert.Equal("Rechnung für Müller.pdf", Path.GetFileName(copy));
        Assert.Equal("PDF", File.ReadAllText(copy));
        Assert.Equal(UnixFileMode.UserRead, File.GetUnixFileMode(copy)); // nobody works on something that is thrown away
        Assert.Equal(file, LinuxFiles.ForProgram(file, "org.gnome.Evolution.desktop")); // no snap: the file itself
        Assert.Equal(file, LinuxFiles.ForProgram(file, ""));
    }

    [Fact]
    public void A_classic_snap_sees_everything_and_gets_the_file_itself()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        const string code = "code_code.desktop";
        File.WriteAllText(Path.Combine(LinuxFiles.SnapEntries, code), "[Desktop Entry]\nX-SnapInstanceName=code\nExec=code %F\n");
        var about = Path.Combine(LinuxFiles.Snaps, "code", "current", "meta", "snap.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(about)!);
        var file = Path.Combine(_folder, "Notiz.md");
        File.WriteAllText(file, "# Notiz");

        File.WriteAllText(about, "name: code\nconfinement: classic\n");
        Assert.Equal(file, LinuxFiles.ForProgram(file, code));

        File.WriteAllText(about, "name: code\nconfinement: strict\n");
        Assert.NotEqual(file, LinuxFiles.ForProgram(file, code));
    }

    [Fact]
    public void A_visible_file_of_the_home_is_never_copied()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var visible = Written("Dokumente", "Brief.pdf");
        Assert.Equal(visible, LinuxFiles.ForProgram(visible, Thunderbird));

        foreach (var hidden in new[] { Written(".local", "share", "Brief.pdf"), Written("Dokumente", ".Papierkorb", "Brief.pdf") })
        {
            Assert.NotEqual(hidden, LinuxFiles.ForProgram(hidden, Thunderbird));
        }

        Assert.False(LinuxFiles.IsOutOfSight("https://example.com/"));
        Assert.False(LinuxFiles.IsOutOfSight(_folder)); // a folder is shown by the file manager
        LinuxFiles.SnapEntries = Path.Combine(_folder, "missing");
        Assert.False(LinuxFiles.IsOutOfSight(Written(".local", "share", "Brief.pdf"))); // no Snap Store on this computer
    }

    private static string Written(params string[] path)
    {
        var file = Path.Combine([LinuxFiles.Home, .. path]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "PDF");
        return file;
    }
}
