using Avalonia.Headless.XUnit;
using MatDesktop;
using MatPaper.Core.Infrastructure;

namespace MatPaper.UiTests;

/// <summary>
/// The take-over of ThixPaper (LegacyInstallation with MatDesktop's MatLegacyInstall): ThixPaper's names, its data folder moved with thixpaper.db as matpaper.db, a test run never
/// taking anything over, and a secret ThixPaper protected read by MatPaper. Every place is a folder of the test; nothing real is touched.
/// </summary>
public sealed class LegacyInstallationTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    [AvaloniaFact]
    public void The_old_names_are_thixpapers()
    {
        Assert.Equal("ThixPaper", LegacyInstallation.Names.OldProduct);
        Assert.Equal("MatPaper", LegacyInstallation.Names.NewProduct);
        Assert.Equal("info.schmoldt.thixpaper", LegacyInstallation.Names.OldBundleId);
        Assert.Equal("matpaper.db", LegacyInstallation.Names.FileRenames["thixpaper.db"]);
        Assert.Equal("matpaper.db", Path.GetFileName(AppPaths.DatabaseFile));
    }

    [AvaloniaFact]
    public void ThixPapers_data_folder_becomes_matpapers()
    {
        var places = MatLegacyPlaces.ForTests(LegacyInstallation.Names, Path.Combine(_data.Folder, "legacy"));
        Directory.CreateDirectory(Path.Combine(places.DataDirectory, "libraries", "0f"));
        File.WriteAllText(Path.Combine(places.DataDirectory, "settings.json"), "{}");
        File.WriteAllText(Path.Combine(places.DataDirectory, "thixpaper.db"), "db");
        File.WriteAllText(Path.Combine(places.DataDirectory, "thixpaper.db-shm"), "shm");
        var target = Path.Combine(_data.Folder, "new-data");

        var legacy = new MatLegacyInstall(LegacyInstallation.Names, target, places);
        Assert.Equal(MatLegacyAdoption.Adopted, legacy.AdoptData(Path.GetFileName(AppPaths.SettingsFile), Path.GetFileName(AppPaths.DatabaseFile)));
        Assert.Equal("db", File.ReadAllText(Path.Combine(target, "matpaper.db")));
        Assert.True(File.Exists(Path.Combine(target, "matpaper.db-shm")));
        Assert.True(Directory.Exists(Path.Combine(target, "libraries", "0f")));
    }

    [AvaloniaFact]
    public void A_run_with_its_own_data_folder_takes_nothing_over()
    {
        Assert.True(AppPaths.HasOverride);
        Assert.False(LegacyInstallation.AppliesTo(Path.Combine(_data.Folder, "MatPaper.exe")));
        Assert.True(LegacyInstallation.TakeOver(Path.Combine(_data.Folder, "MatPaper.exe")));
    }

    [AvaloniaFact]
    public void A_secret_thixpaper_protected_is_read()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var old = TokenStore.ProtectAsThixPaperForTests("geheim");
        Assert.Equal("geheim", TokenStore.UnprotectForTests(old));
    }
}
