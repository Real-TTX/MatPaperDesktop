using System.IO.Compression;
using MatPaper.Core.Business;
using MatPaper.Core.Infrastructure;
using MatPaper.Core.Models;
using MatPaper.Core.Sources;

namespace MatPaper.Tests;

/// <summary>
/// Mail and backups (MatDesign docs/CLOUD.md): a document by mail through MatPaper (a MatPaper library), through MatCloud or in the mail program, and
/// backups of a folder library to MatCloud with the restore into a new folder library. Against <see cref="FakeCloud"/> and <see cref="FakeMatPaper"/>.
/// </summary>
public sealed class CloudServicesTests : IDisposable
{
    private const string Server = "https://cloud.example.com";
    private readonly TestData _data = new();
    private readonly FakeCloud _cloud = new();
    private readonly FakeMatPaper _matPaper = new FakeMatPaper().UseCurrentMatPaper();

    public CloudServicesTests()
    {
        CloudClient.HandlerForTests = () => _cloud;
        MatPaperClient.HandlerForTests = () => _matPaper;
    }

    public void Dispose()
    {
        LibraryService.Close();
        CloudBackupService.MaxBytesForTests = null;
        _data.Dispose();
    }

    private static DocumentRecord AnyDocument() => DocumentService.Query(new DocumentQuery { PageSize = 1000 }).Items.First(d => d.FileName.EndsWith(".pdf", StringComparison.Ordinal));

    [Fact]
    public async Task A_document_goes_out_through_MatCloud_with_its_file()
    {
        await TestData.OpenFolderAsync(_data.Samples());
        await CloudSyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "Anna-PC");
        var document = AnyDocument();

        var way = await DocumentMailService.WayAsync();
        Assert.Equal(MailWay.MatCloud, way.Way);
        Assert.Contains("cloud@example.com", way.Text);

        var draft = DocumentMailService.DraftOf(document, way.DefaultTo);
        Assert.Equal(document.Meta.Title, draft.Subject);
        Assert.Contains(document.Meta.Title, draft.Text);

        var sent = await DocumentMailService.SendAsync(document.Id, draft with { To = "kanzlei@steuer.example", Cc = "ben@familie.example" }, way.Way);

        Assert.Equal(["kanzlei@steuer.example"], sent);
        var mail = Assert.Single(_cloud.SentMails);
        Assert.Equal(["ben@familie.example"], mail.Cc);
        var attachment = Assert.Single(mail.Attachments!);
        Assert.Equal(document.FileName, attachment.FileName);
        Assert.Equal(await File.ReadAllBytesAsync(await DocumentService.GetLocalFileAsync(document.Id)), attachment.Content);
    }

    [Fact]
    public async Task A_wrong_address_or_a_refusing_cloud_is_said_and_without_the_cloud_the_mail_program_opens_it()
    {
        await TestData.OpenFolderAsync(_data.Samples());
        var document = AnyDocument();
        var draft = DocumentMailService.DraftOf(document);

        var way = await DocumentMailService.WayAsync();
        Assert.Equal(MailWay.MailProgram, way.Way);
        var eml = await File.ReadAllTextAsync(await DocumentMailService.WriteForMailProgramAsync(document.Id, draft with { To = "kanzlei@steuer.example" }, _data.Folder));
        Assert.StartsWith("X-Unsent: 1\r\nTo: kanzlei@steuer.example\r\n", eml);
        Assert.Contains($"filename=\"{document.FileName}\"", eml);

        await CloudSyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "Anna-PC");
        Assert.Equal("to", (await Assert.ThrowsAsync<BusinessException>(() => DocumentMailService.SendAsync(document.Id, draft, MailWay.MatCloud))).Field);
        Assert.Equal("to", (await Assert.ThrowsAsync<BusinessException>(() => DocumentMailService.SendAsync(document.Id, draft with { To = "kanzlei, b@x.de" }, MailWay.MatCloud))).Field);
        Assert.Equal("subject", (await Assert.ThrowsAsync<BusinessException>(() => DocumentMailService.SendAsync(document.Id, draft with { To = "a@b.de", Subject = " " }, MailWay.MatCloud))).Field);

        _cloud.RefuseMail = "550 Empfänger unbekannt";
        Assert.Contains("550", (await Assert.ThrowsAsync<BusinessException>(() => DocumentMailService.SendAsync(document.Id, draft with { To = "a@b.de" }, MailWay.MatCloud))).Message);
        Assert.Empty(_cloud.SentMails);
    }

    [Fact]
    public async Task A_document_of_a_MatPaper_library_goes_out_through_MatPaper_to_its_tax_advisor()
    {
        var library = LibraryService.Save(new LibraryInput { Name = "MatPaper", Kind = LibraryKind.MatPaper, ServerUrl = FakeMatPaper.Server, ApiKey = FakeMatPaper.WriteKey, AccountName = "Anna" });
        await LibraryService.OpenAsync(library.Id);
        await LibraryService.ScanAsync();
        var document = DocumentService.Query(new DocumentQuery { PageSize = 1000 }).Items.First();

        var way = await DocumentMailService.WayAsync();
        Assert.Equal(MailWay.MatPaper, way.Way);
        Assert.Equal("kanzlei@steuer.example", way.DefaultTo);
        Assert.Contains("MatCloud", way.Text);

        // an empty "An" lets MatPaper send it to its tax advisor
        var sent = await DocumentMailService.SendAsync(document.Id, DocumentMailService.DraftOf(document) with { Subject = "Unterlagen 2026" }, way.Way);
        Assert.Equal(["kanzlei@steuer.example"], sent);
        var mail = Assert.Single(_matPaper.SentMails);
        Assert.Equal((long.Parse(document.RemoteId, System.Globalization.CultureInfo.InvariantCulture), "Unterlagen 2026"), (mail.Id, mail.Subject));

        _matPaper.RefuseMail = "550 unknown recipient";
        var refused = await Assert.ThrowsAsync<BusinessException>(() => DocumentMailService.SendAsync(document.Id, DocumentMailService.DraftOf(document), way.Way));
        Assert.StartsWith("MatPaper konnte die Mail nicht senden", refused.Message);

        // MatPaper without a way to send: the mail program (this computer is not in MatCloud)
        _matPaper.MailVia = "none";
        Assert.Equal(MailWay.MailProgram, (await DocumentMailService.WayAsync()).Way);
        Assert.StartsWith("MatPaper versendet keine Mails", (await Assert.ThrowsAsync<BusinessException>(() =>
            DocumentMailService.SendAsync(document.Id, DocumentMailService.DraftOf(document), MailWay.MatPaper))).Message);
    }

    [Fact]
    public async Task A_folder_library_is_backed_up_to_MatCloud_and_restored_on_another_computer()
    {
        var folder = _data.Samples();
        var library = await TestData.OpenFolderAsync(folder);
        await CloudSyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "Anna-PC");
        Assert.True(CloudBackupService.CanBackUp(library));
        Assert.False(CloudBackupService.IsDue(library), "daily backups are off by default");

        var backup = await CloudBackupService.BackUpNowAsync();
        Assert.StartsWith("MatPaper Familienablage ", backup.Name);
        Assert.NotNull(CloudBackupService.LastBackupOf(library.Id));
        using (var zip = new ZipArchive(new MemoryStream(_cloud.Backups.Single().Bytes)))
        {
            Assert.Contains(zip.Entries, e => e.FullName == ".thixpaper/library.json");
            Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith(".thixpaper/cache/", StringComparison.Ordinal));
            Assert.Equal(15, zip.Entries.Count(e => e.FullName.EndsWith(".pdf", StringComparison.Ordinal) && !e.FullName.StartsWith(".thixpaper/", StringComparison.Ordinal)));
        }

        LibraryService.Close();
        _data.UseComputer("ben-pc");
        CloudSyncService.ResetForTests();
        await CloudSyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "Ben-Laptop");
        var listed = Assert.Single(await CloudBackupService.ListAsync());
        Assert.False(listed.FromThisComputer);

        var full = Directory.CreateDirectory(Path.Combine(_data.Folder, "voll")).FullName;
        await File.WriteAllTextAsync(Path.Combine(full, "x.txt"), "x");
        Assert.Equal("folder", (await Assert.ThrowsAsync<BusinessException>(() => CloudBackupService.RestoreAsync(listed.Id, full, "Zurück"))).Field);

        _cloud.CorruptDownloads = true;
        await Assert.ThrowsAsync<BusinessException>(() => CloudBackupService.RestoreAsync(listed.Id, Path.Combine(_data.Folder, "kaputt"), "Zurück"));
        _cloud.CorruptDownloads = false;

        var target = Path.Combine(_data.Folder, "Zurückgeholt");
        var restored = await CloudBackupService.RestoreAsync(listed.Id, target, "Familienablage (Sicherung)");
        Assert.Equal(LibraryKind.Folder, restored.Kind);
        await LibraryService.OpenAsync(restored.Id);
        await LibraryService.ScanAsync();
        Assert.Equal(15, Directory.GetFiles(target, "*.pdf", SearchOption.AllDirectories).Count(file => !file.Contains(".thixpaper", StringComparison.Ordinal)));
        Assert.NotEmpty(DocumentService.Query(new DocumentQuery { PageSize = 1000 }).Items);
    }

    [Fact]
    public async Task A_library_too_large_or_in_MatPaper_is_not_backed_up_and_a_foreign_zip_never_unpacked()
    {
        await TestData.OpenFolderAsync(_data.Samples());
        await CloudSyncService.ConnectAsync(Server, FakeCloud.UserName, FakeCloud.Password, "Anna-PC");
        CloudBackupService.MaxBytesForTests = 1000;
        Assert.Contains("zu groß", (await Assert.ThrowsAsync<BusinessException>(() => CloudBackupService.BackUpNowAsync())).Message);
        Assert.Empty(_cloud.Backups);

        Assert.False(CloudBackupService.CanBackUp(new Library { Kind = LibraryKind.MatPaper }));

        var foreign = Path.Combine(_data.Folder, "fremd.zip");
        using (var zip = ZipFile.Open(foreign, ZipArchiveMode.Create))
        {
            zip.CreateEntry(".thixpaper/library.json");
            zip.CreateEntry("../draussen.txt");
        }

        Assert.Throws<BusinessException>(() => CloudBackupService.Unpack(foreign, Path.Combine(_data.Folder, "ziel")));
        Assert.False(File.Exists(Path.Combine(_data.Folder, "draussen.txt")));

        var noLibrary = Path.Combine(_data.Folder, "keine.zip");
        using (var zip = ZipFile.Open(noLibrary, ZipArchiveMode.Create))
        {
            zip.CreateEntry("brief.pdf");
        }

        Assert.Contains("keine Bibliothek", Assert.Throws<BusinessException>(() => CloudBackupService.Unpack(noLibrary, Path.Combine(_data.Folder, "ziel2"))).Message);
    }
}
