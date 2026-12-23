using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using MatDesktop;
using MatPaper.Core.Business;
using MatPaper.Core.Models;

namespace MatPaper.Controls;

/// <summary>
/// Why a field of the inbox has its value ("Name im Text: Muster GmbH"), in one line under it instead of the hint of the field, with "Bitte prüfen" when
/// MatPaper is not sure. It goes as soon as the field holds another value, and comes back with the same one.
/// </summary>
public sealed class FieldReasonLine : StackPanel
{
    private readonly List<(FieldReason Reason, Func<bool> Holds, Control Line)> _lines = [];
    private string? _hint;

    public FieldReasonLine()
    {
        Spacing = 3;
        Margin = new Thickness(0, 6, 0, 0);
        IsVisible = false;
    }

    /// <summary>The field it stands in.</summary>
    public MatFormField? Field { get; init; }

    /// <summary>The hint of the field, shown while there is no reason.</summary>
    public string? Hint
    {
        get => _hint;
        set
        {
            _hint = value;
            ShowHint();
        }
    }

    /// <summary>A value MatPaper is not sure of stands in the field.</summary>
    public bool IsUnsure => _lines.Any(line => line.Reason.IsUnsure && line.Line.IsVisible);

    /// <summary>What is shown (tests).</summary>
    internal IReadOnlyList<string> Texts => [.. _lines.Where(line => line.Line.IsVisible).Select(line => ReasonTexts.Say(line.Reason))];

    /// <summary>Shows reasons; <c>About</c> names the value where a field has several (a tag), <c>Holds</c> says whether the field still has it.</summary>
    public void Show(IEnumerable<(FieldReason Reason, string? About, Func<bool> Holds)> reasons)
    {
        _lines.Clear();
        Children.Clear();
        foreach (var (reason, about, holds) in reasons.Where(entry => ReasonTexts.IsShown(entry.Reason)))
        {
            var said = ReasonTexts.Say(reason);
            var text = new TextBlock { Text = about is null ? said : $"{about}: {said}", TextWrapping = TextWrapping.Wrap, FontSize = MatTokens.Type.FsSm }.Themed("MatText.Muted");
            var line = new WrapPanel(); // the reason goes below the mark where a narrow field has no room beside it
            if (reason.IsUnsure)
            {
                var pill = new StatePill(T("Bitte prüfen", "Please check"), "alert", Tone.Warning) { Padding = new Thickness(8, 2, 10, 2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
                line.Children.Add(pill);
                text.Margin = new Thickness(0, 2, 0, 0);
            }

            line.Children.Add(text);
            _lines.Add((reason, holds, line));
            Children.Add(line);
        }

        Refresh();
    }

    public void Clear() => Show([]);

    /// <summary>Looks again whether the field still has the values the reasons are about.</summary>
    public void Refresh()
    {
        foreach (var (_, holds, line) in _lines)
        {
            line.IsVisible = holds();
        }

        IsVisible = _lines.Any(line => line.Line.IsVisible);
        ShowHint();
    }

    private void ShowHint()
    {
        if (Field is not null)
        {
            Field.Hint = IsVisible ? null : _hint;
        }
    }
}
