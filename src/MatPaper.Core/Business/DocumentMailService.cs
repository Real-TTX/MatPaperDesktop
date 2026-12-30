using System.Text;
using MatCloud.Contract;
using MatCloud.Contract.Mail;
using MatPaper.Core.Infrastructure;
using MatPaper.Core.Models;
using MatPaper.Core.Platform;
using MatPaper.Core.Sources;
using MailAddress = System.Net.Mail.MailAddress;

namespace MatPaper.Core.Business;

/// <summary>How a document leaves this computer by mail (MatDesign docs/CLOUD.md 3).</summary>
public enum MailWay
{
    /// <summary>A MatPaper library: MatPaper sends it (its MatSMTP or its MatCloud).</summary>
    MatPaper,

    /// <summary>MatCloud, this computer signed in and the cloud can send.</summary>
    MatCloud,

    /// <summary>An <c>.eml</c> the mail program opens as a new mail.</summary>
    MailProgram,
}

/// <summary>The way a mail goes, the sentence the dialog shows about it and the address it proposes (the tax advisor).</summary>
public sealed record MailWayInfo(MailWay Way, string Text, string DefaultTo = "");

/// <summary>A mail with a document as the person writes it in the dialog: addresses separated by commas or semicolons.</summary>
public sealed record DocumentMail
{
    public string To { get; init; } = "";

    public string Cc { get; init; } = "";

    public string Subject { get; init; } = "";

    public string Text { get; init; } = "";
}

/// <summary>
/// A document by mail – to the tax advisor, to anybody (MatDesign docs/CLOUD.md 2–3) – with its file as the attachment. A MatPaper library sends it
/// through **MatPaper** (<c>POST documents/{id}/mail</c>: MatPaper's MatSMTP or MatCloud, replies to the person, the tax advisor's address as the
/// proposal). Else **MatCloud** sends it in the name of the account from the cloud's sender address. Without either the mail is written as an
/// <c>.eml</c> file that the mail program opens as a new mail (Outlook, Apple Mail, Thunderbird).
/// </summary>
public static class DocumentMailService
{
    /// <summary>The proposal of the dialog: the address given (the tax advisor), the title as the subject and a short German text.</summary>
    public static DocumentMail DraftOf(DocumentRecord document, string defaultTo = "")
    {
        var title = TitleOf(document);
        var text = new StringBuilder()
            .AppendLine(T("Guten Tag,", "Hello,"))
            .AppendLine()
            .AppendLine(F("anbei das Dokument „{0}“.", "please find attached the document “{0}”.", title))
            .AppendLine()
            .Append(T("Viele Grüße", "Kind regards"));
        return new DocumentMail { To = defaultTo, Subject = title, Text = text.ToString() };
    }

    /// <summary>Which way a mail would go now: MatPaper for a MatPaper library that sends mail, else MatCloud when it can send, else the mail program.</summary>
    public static async Task<MailWayInfo> WayAsync(CancellationToken cancellationToken = default)
    {
        if (LibraryService.RequireSession().Source is MatPaperSource matPaper)
        {
            try
            {
                if (await matPaper.MailStatusAsync(cancellationToken) is { Available: true } status)
                {
                    return new MailWayInfo(MailWay.MatPaper, status.Via == "matsmtp"
                        ? T("Wird über MatPaper gesendet (mit dem Mailserver, den MatPaper nutzt); Antworten gehen an deine Adresse in MatPaper.", "Sent through MatPaper (with the mail server MatPaper uses); replies go to your address in MatPaper.")
                        : T("Wird über MatPaper gesendet (MatPaper nutzt dafür seine MatCloud); Antworten gehen an deine Adresse in MatPaper.", "Sent through MatPaper (MatPaper uses its MatCloud for this); replies go to your address in MatPaper."),
                        status.TaxAdvisor ?? "");
                }
            }
            catch (Exception exception) when (exception is StorageException or HttpRequestException or TaskCanceledException)
            {
                Log.Warning($"MatPaper's mail status could not be read: {exception.Message}");
            }
        }

        if (!AccessPolicy.IsCloudDisabled && await Task.Run(CloudSyncService.ConnectedClient, cancellationToken) is { } client)
        {
            using (client)
            {
                try
                {
                    var status = await client.GetMailStatusAsync(cancellationToken);
                    if (status.Available)
                    {
                        return new MailWayInfo(MailWay.MatCloud,
                            F("Wird über MatCloud gesendet: von {0}. Heute gesendet: {1} von {2}.", "Sent through MatCloud: from {0}. Sent today: {1} of {2}.", status.SenderAddress, status.SentToday, status.DailyLimit));
                    }

                    return new MailWayInfo(MailWay.MailProgram, (status.Note ?? T("Diese MatCloud versendet keine Mails.", "This MatCloud doesn’t send mail.")) + T(" Die Mail wird in deinem Mailprogramm geöffnet.", " The mail opens in your mail program."));
                }
                catch (Exception exception) when (exception is CloudException or HttpRequestException or TaskCanceledException)
                {
                    return new MailWayInfo(MailWay.MailProgram, T("MatCloud ist gerade nicht erreichbar. Die Mail wird in deinem Mailprogramm geöffnet.", "MatCloud can’t be reached right now. The mail opens in your mail program."));
                }
            }
        }

        return new MailWayInfo(MailWay.MailProgram, T("Die Mail wird in deinem Mailprogramm geöffnet (mit MatCloud verbunden ginge sie direkt hinaus).", "The mail opens in your mail program (connected to MatCloud, it would go out directly)."));
    }

    /// <summary>
    /// Sends the document the way the dialog showed (<see cref="WayAsync"/>). A problem a person can fix comes as <see cref="BusinessException"/> at its
    /// field (<c>to</c>, <c>cc</c>, <c>subject</c>) or in the words of MatPaper or the cloud. Returns the addresses it went to.
    /// </summary>
    public static async Task<IReadOnlyList<string>> SendAsync(long id, DocumentMail mail, MailWay way, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        var document = session.Index.Find(id) ?? throw new BusinessException(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."));
        switch (way)
        {
            case MailWay.MatPaper:
            {
                // MatPaper sends it to its tax advisor when no address is given
                var (to, cc) = Check(mail, needsRecipient: false);
                if (session.Source is not MatPaperSource matPaper)
                {
                    throw new BusinessException(T("Diese Bibliothek liegt nicht in MatPaper.", "This library isn’t in MatPaper."));
                }

                var sent = await matPaper.SendMailAsync(document, string.Join(", ", to), string.Join(", ", cc), mail.Subject.Trim(), mail.Text, cancellationToken);
                Log.Info($"Document {id} sent by mail through MatPaper ({sent.Via}).");
                return sent.To;
            }

            case MailWay.MatCloud:
            {
                AccessPolicy.EnsureCloudAllowed();
                var (to, cc) = Check(mail);
                var path = await DocumentService.GetLocalFileAsync(id, cancellationToken);
                var content = await File.ReadAllBytesAsync(path, cancellationToken);
                if (content.Length > MailContract.MaxMessageBytes * 3L / 4 - 64 * 1024)
                {
                    throw new BusinessException(F("Die Datei ist zu groß für eine Mail über MatCloud ({0}; höchstens etwa 14 MB).", "The file is too large for a mail through MatCloud ({0}; at most about 14 MB).", Format.Bytes(content.Length)));
                }

                using var client = await Task.Run(CloudSyncService.ConnectedClient, cancellationToken) ?? throw new BusinessException(T("Dieser Computer ist nicht mit MatCloud verbunden (Einstellungen › MatCloud).", "This computer isn’t connected to MatCloud (Settings › MatCloud)."));
                var message = new MailMessage
                {
                    To = to,
                    Cc = cc.Count > 0 ? cc : null,
                    Subject = mail.Subject.Trim(),
                    Text = mail.Text,
                    Attachments = [new MailAttachment(FileNameOf(document), ContentTypeOf(document), content)],
                };
                try
                {
                    await client.SendMailAsync(message, cancellationToken);
                }
                catch (CloudException exception)
                {
                    throw new BusinessException(exception.Message, exception.Field switch
                    {
                        { } field when field.StartsWith("to", StringComparison.Ordinal) => "to",
                        { } field when field.StartsWith("cc", StringComparison.Ordinal) => "cc",
                        "subject" => "subject",
                        _ => null,
                    });
                }
                catch (HttpRequestException)
                {
                    throw new BusinessException(T("MatCloud ist nicht erreichbar. Die Mail wurde nicht gesendet.", "MatCloud can’t be reached. The mail wasn’t sent."));
                }

                Log.Info($"Document {id} sent by mail through MatCloud.");
                return to;
            }

            default:
                throw new BusinessException(T("Diese Mail wird im Mailprogramm geöffnet, nicht von hier gesendet.", "This mail opens in the mail program; it isn’t sent from here."));
        }
    }

    /// <summary>Writes the mail with the file as an <c>.eml</c> (marked as not sent yet, so the mail program opens it as a new mail) and returns its path.</summary>
    public static async Task<string> WriteForMailProgramAsync(long id, DocumentMail mail, string? folder = null, CancellationToken cancellationToken = default)
    {
        var session = LibraryService.RequireSession();
        var document = session.Index.Find(id) ?? throw new BusinessException(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."));
        var (to, cc) = Check(mail, needsRecipient: false);
        var content = await File.ReadAllBytesAsync(await DocumentService.GetLocalFileAsync(id, cancellationToken), cancellationToken);
        var directory = folder ?? LinuxFiles.TemporaryFolder("MatPaper-Mail");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Path.ChangeExtension(FileNameOf(document), ".eml"));
        await File.WriteAllTextAsync(path, Eml(to, cc, mail.Subject.Trim(), mail.Text, FileNameOf(document), ContentTypeOf(document), content),
            new UTF8Encoding(false), cancellationToken);
        return path;
    }

    /// <summary>
    /// Opens the mail that <see cref="WriteForMailProgramAsync"/> wrote. Windows and macOS have a program for the file (<paramref name="open"/>); on Linux the mail programs differ in what they
    /// take, and some need the document as a file beside it.
    /// </summary>
    public static async Task OpenInMailProgramAsync(string file, long id, DocumentMail mail, Action<string> open)
    {
        if (!OperatingSystem.IsLinux())
        {
            open(file);
            return;
        }

        var document = LibraryService.RequireSession().Index.Find(id) ?? throw new BusinessException(T("Dieses Dokument gibt es nicht mehr.", "This document no longer exists."));
        var (to, cc) = Check(mail, needsRecipient: false);
        var attachment = Path.Combine(Path.GetDirectoryName(file)!, FileNameOf(document));
        await using (var source = File.OpenRead(await DocumentService.GetLocalFileAsync(id)))
        await using (var target = File.Create(attachment))
        {
            await source.CopyToAsync(target);
        }

        if (!await Task.Run(() => LinuxFiles.OpenMail(file, attachment, to, cc, mail.Subject.Trim(), mail.Text)))
        {
            throw new BusinessException(T("Auf diesem Computer ist kein Mailprogramm eingerichtet. Nimm „Im Ordner zeigen“ und hänge die Datei an deine Mail.", "No mail program is set up on this computer. Use “Show in folder” and attach the file to your mail."));
        }
    }

    /// <summary>One plain address (no name, no line break), or false.</summary>
    public static bool IsAddress(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed.Any(c => char.IsWhiteSpace(c) || c is '<' or '>' or ',' or ';') || trimmed.Count(c => c == '@') != 1)
        {
            return false;
        }

        return MailAddress.TryCreate(trimmed, out var address) && address.Address == trimmed && address.Host.Contains('.', StringComparison.Ordinal);
    }

    /// <summary>The addresses of a field: separated by commas or semicolons, empty parts left out.</summary>
    public static IReadOnlyList<string> AddressesOf(string text) =>
        text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The name of the attachment: the file's own name.</summary>
    public static string FileNameOf(DocumentRecord document) =>
        document.FileName.Length > 0 ? document.FileName : TitleOf(document) + ".pdf";

    private static string TitleOf(DocumentRecord document) =>
        document.Meta.Title.Trim() is { Length: > 0 } title ? title : Path.GetFileNameWithoutExtension(document.FileName);

    private static string ContentTypeOf(DocumentRecord document) =>
        document.ContentType.Length > 0 ? document.ContentType : "application/octet-stream";

    private static (IReadOnlyList<string> To, IReadOnlyList<string> Cc) Check(DocumentMail mail, bool needsRecipient = true)
    {
        var to = AddressesOf(mail.To);
        var cc = AddressesOf(mail.Cc);
        if (needsRecipient && to.Count == 0)
        {
            throw new BusinessException(T("An wen soll die Mail gehen?", "Who should the mail go to?"), "to");
        }

        if (to.FirstOrDefault(address => !IsAddress(address)) is { } wrongTo)
        {
            throw new BusinessException(F("„{0}“ ist keine Mailadresse.", "“{0}” isn’t a mail address.", wrongTo), "to");
        }

        if (cc.FirstOrDefault(address => !IsAddress(address)) is { } wrongCc)
        {
            throw new BusinessException(F("„{0}“ ist keine Mailadresse.", "“{0}” isn’t a mail address.", wrongCc), "cc");
        }

        if (to.Count + cc.Count > MailContract.MaxRecipients)
        {
            throw new BusinessException(F("Höchstens {0} Empfänger.", "At most {0} recipients.", MailContract.MaxRecipients), "to");
        }

        var subject = mail.Subject.Trim();
        if (subject.Length == 0 || subject.Length > MailContract.MaxSubjectLength || subject.Any(char.IsControl))
        {
            throw new BusinessException(F("Der Betreff braucht 1 bis {0} Zeichen in einer Zeile.", "The subject needs 1 to {0} characters on one line.", MailContract.MaxSubjectLength), "subject");
        }

        return (to, cc);
    }

    /// <summary>A MIME mail (RFC 5322) with a text part and the file; <c>X-Unsent: 1</c> makes Outlook open it as a draft to send.</summary>
    internal static string Eml(IReadOnlyList<string> to, IReadOnlyList<string> cc, string subject, string text, string fileName, string contentType, byte[] content)
    {
        var boundary = "matpaper-" + Guid.NewGuid().ToString("N");
        var mail = new StringBuilder();
        mail.Append("X-Unsent: 1\r\n");
        if (to.Count > 0)
        {
            mail.Append("To: ").Append(string.Join(", ", to)).Append("\r\n");
        }

        if (cc.Count > 0)
        {
            mail.Append("Cc: ").Append(string.Join(", ", cc)).Append("\r\n");
        }

        mail.Append("Subject: ").Append(Encoded(subject)).Append("\r\n")
            .Append("MIME-Version: 1.0\r\n")
            .Append("Content-Type: multipart/mixed; boundary=\"").Append(boundary).Append("\"\r\n\r\n")
            .Append("--").Append(boundary).Append("\r\n")
            .Append("Content-Type: text/plain; charset=utf-8\r\nContent-Transfer-Encoding: base64\r\n\r\n")
            .Append(Base64Lines(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\r\n"))))
            .Append("--").Append(boundary).Append("\r\n")
            .Append("Content-Type: ").Append(contentType).Append("; name=\"").Append(Encoded(fileName)).Append("\"\r\n")
            .Append("Content-Disposition: attachment; filename=\"").Append(Encoded(fileName)).Append("\"\r\n")
            .Append("Content-Transfer-Encoding: base64\r\n\r\n")
            .Append(Base64Lines(content))
            .Append("--").Append(boundary).Append("--\r\n");
        return mail.ToString();
    }

    private static string Encoded(string text) =>
        text.All(c => c is >= ' ' and <= '~' && c != '"') ? text : "=?utf-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(text)) + "?=";

    private static string Base64Lines(byte[] bytes)
    {
        var base64 = Convert.ToBase64String(bytes);
        var lines = new StringBuilder();
        for (var i = 0; i < base64.Length; i += 76)
        {
            lines.Append(base64.AsSpan(i, Math.Min(76, base64.Length - i))).Append("\r\n");
        }

        return lines.ToString();
    }
}
