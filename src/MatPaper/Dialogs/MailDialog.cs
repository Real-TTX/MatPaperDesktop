using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using MatDesktop;
using MatPaper.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Models;

namespace MatPaper.Dialogs;

/// <summary>
/// "Per Mail senden": the recipient, copy, subject and text of a document's mail, with the way it goes (MatPaper, MatCloud or the mail program) said above the
/// buttons. The confirm button runs the send; a problem is shown in the dialog (at its field) and the dialog stays open. True when it was sent or handed
/// to the mail program.
/// </summary>
internal sealed class MailDialog : MatWindow
{
    private readonly TextBox _to = new();
    private readonly TextBox _cc = new();
    private readonly TextBox _subject = new();
    private readonly TextBox _text = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 160, MaxHeight = 320 };
    private readonly InfoBar _problem = new() { IsVisible = false, Margin = new Thickness(0, 0, 0, 12) };
    private readonly MatFormField _toField;
    private readonly MatFormField _ccField;
    private readonly MatFormField _subjectField;
    private string? _problemText;
    private readonly Button _confirm;
    private readonly Func<DocumentMail, Task> _send;
    private bool _done;

    private MailDialog(DocumentRecord document, DocumentMail draft, MailWayInfo way, Func<DocumentMail, Task> send)
    {
        _send = send;
        Title = "Per Mail senden";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Use(BackgroundProperty, "Mat.Surface");
        _to.Text = draft.To;
        _cc.Text = draft.Cc;
        _subject.Text = draft.Subject;
        _text.Text = draft.Text;
        Way = way.Way;
        AutomationProperties.SetName(_to, "An");
        AutomationProperties.SetName(_cc, "Kopie an");
        AutomationProperties.SetName(_subject, "Betreff");
        AutomationProperties.SetName(_text, "Text");
        _confirm = new Button
        {
            Content = new IconLabel { Icon = "mail", Text = way.Way != MailWay.MailProgram ? "Senden" : "Im Mailprogramm öffnen" },
            Theme = Ui.Theme("MatButton.Primary"),
        };
        _confirm.Click += async (_, _) => await ConfirmAsync();
        var cancel = new Button { Content = new IconLabel { Icon = "x", Text = "Abbrechen" }, IsCancel = true };
        cancel.Click += (_, _) => Close();
        var heading = new TextBlock
        {
            Text = $"„{Path.GetFileNameWithoutExtension(DocumentMailService.FileNameOf(document))}“ per Mail senden",
            FontSize = MatTokens.Type.FsLg,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 0, 12),
            TextWrapping = TextWrapping.Wrap,
        };
        _toField = new MatFormField { Label = "An", Content = _to, Hint = way.Way == MailWay.MatPaper ? "Mehrere Adressen mit Komma trennen; leer: an den Steuerberater aus MatPaper." : "Mehrere Adressen mit Komma trennen." };
        _ccField = new MatFormField { Label = "Kopie an", Content = _cc };
        _subjectField = new MatFormField { Label = "Betreff", Content = _subject };
        var wayText = new TextBlock { Text = way.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 14) }.Themed("MatText.Muted");
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(24, 22),
                Children =
                {
                    heading,
                    _toField,
                    _ccField,
                    _subjectField,
                    new MatFormField { Label = "Text", Content = _text, Hint = $"Anhang: {DocumentMailService.FileNameOf(document)}." },
                    wayText,
                    _problem,
                    new ActionBar { Children = { _confirm, cancel } },
                },
            },
        };
        Opened += (_, _) =>
        {
            Current = this;
            _to.Focus();
        };
        Closed += (_, _) => Current = Current == this ? null : Current;
    }

    /// <summary>The dialog shown now (tests fill and confirm it).</summary>
    internal static MailDialog? Current { get; private set; }

    internal MailWay Way { get; }

    internal TextBox To => _to;

    internal TextBox Subject => _subject;

    internal string? Problem => _problemText;

    /// <summary>Presses the confirm button (tests).</summary>
    internal Task ConfirmAsync() => SendAsync();

    public static async Task<bool> ShowAsync(Window? owner, DocumentRecord document, DocumentMail draft, MailWayInfo way, Func<DocumentMail, Task> send)
    {
        var dialog = new MailDialog(document, draft, way, send);
        if (owner is { IsVisible: true })
        {
            await dialog.ShowDialog(owner);
        }
        else
        {
            var closed = new TaskCompletionSource();
            dialog.Closed += (_, _) => closed.TrySetResult();
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.Show();
            await closed.Task;
        }

        return dialog._done;
    }

    private async Task SendAsync()
    {
        _confirm.IsEnabled = false;
        _problem.Hide();
        _problemText = null;
        _toField.Error = _ccField.Error = _subjectField.Error = null;
        try
        {
            await _send(new DocumentMail { To = _to.Text ?? "", Cc = _cc.Text ?? "", Subject = _subject.Text ?? "", Text = _text.Text ?? "" });
            _done = true;
            Close();
        }
        catch (BusinessException exception)
        {
            _problemText = exception.Message;
            var field = exception.Field switch { "to" => _toField, "cc" => _ccField, "subject" => _subjectField, _ => null };
            if (field is null)
            {
                _problem.Show(exception.Message, InfoSeverity.Error);
            }
            else
            {
                field.Error = exception.Message;
                (field.Content as Control)?.Focus();
            }
        }
        finally
        {
            _confirm.IsEnabled = true;
        }
    }
}
