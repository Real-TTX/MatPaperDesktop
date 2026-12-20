using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using MatDesktop;
using MatPaper.Core.Business;
using MatPaper.Core.Models;

namespace MatPaper.Controls;

/// <summary>
/// The number ranges of a folder library, one row each: letters, name, digits; the first one is the default. Letters that documents have numbers with are on
/// labels already: they stay, and so does their range.
/// </summary>
public sealed class NumberRangeEditor : StackPanel
{
    private const string Columns = "96,*,72,40,40";

    private readonly StackPanel _rows = new() { Spacing = 6 };
    private readonly Button _add = Ui.Button("plus", T("Nummernkreis hinzufügen", "Add number range"));

    public NumberRangeEditor()
    {
        Spacing = 8;
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), ColumnSpacing = 8 };
        foreach (var (column, text) in new[] { (0, T("Buchstaben", "Letters")), (1, T("Wofür", "What for")), (2, T("Stellen", "Digits")) })
        {
            var title = Ui.Text(text, "MatText.Muted");
            Grid.SetColumn(title, column);
            header.Children.Add(title);
        }

        _add.HorizontalAlignment = HorizontalAlignment.Left;
        _add.Click += (_, _) => Append(new NumberRange(""), isInUse: false).Letters.Focus();
        Children.Add(header);
        Children.Add(_rows);
        Children.Add(_add);
    }

    /// <summary>What the rows say now (checked by <see cref="NumberRangeService.SaveAsync"/>).</summary>
    public IReadOnlyList<NumberRange> Ranges
    {
        get => [.. Rows.Select(row => new NumberRange(row.Letters.Text ?? "", row.Purpose.Text ?? "",
            int.TryParse(row.Digits.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var digits) ? digits : 0))];
        set
        {
            _rows.Children.Clear();
            foreach (var range in value)
            {
                Append(range, NumberRangeService.IsInUse(range.Prefix));
            }

            ShowButtons();
        }
    }

    internal IEnumerable<Row> Rows => _rows.Children.OfType<Row>();

    internal Button AddButton => _add;

    private Row Append(NumberRange range, bool isInUse)
    {
        var row = new Row(range, isInUse);
        row.Up.Click += (_, _) =>
        {
            var index = _rows.Children.IndexOf(row);
            _rows.Children.Move(index, index - 1);
            ShowButtons();
        };
        row.Remove.Click += (_, _) =>
        {
            _rows.Children.Remove(row);
            ShowButtons();
        };
        _rows.Children.Add(row);
        ShowButtons();
        return row;
    }

    private void ShowButtons()
    {
        foreach (var row in Rows)
        {
            row.Up.IsEnabled = _rows.Children.IndexOf(row) > 0;
            row.Remove.IsEnabled = !row.IsInUse && _rows.Children.Count > 1;
        }
    }

    internal sealed class Row : Grid
    {
        public Row(NumberRange range, bool isInUse)
        {
            IsInUse = isInUse;
            ColumnDefinitions = new ColumnDefinitions(Columns);
            ColumnSpacing = 8;
            Letters = new TextBox { Text = range.Prefix, MaxLength = 8, IsReadOnly = isInUse };
            Purpose = new TextBox { Text = range.Name, MaxLength = 60, Watermark = T("z. B. Rechnungen", "e.g. Invoices") };
            Digits = new TextBox { Text = range.Digits.ToString(CultureInfo.InvariantCulture), MaxLength = 2 };
            Up = IconButton("arrow-up", T("Nach oben (der erste ist vorgewählt)", "Up (the first one is preselected)"));
            Remove = IconButton("trash", T("Nummernkreis entfernen", "Remove number range"));
            AutomationProperties.SetName(Letters, T("Buchstaben", "Letters"));
            AutomationProperties.SetName(Purpose, T("Wofür", "What for"));
            AutomationProperties.SetName(Digits, T("Stellen", "Digits"));
            if (isInUse)
            {
                ToolTip.SetTip(Letters, T("Dokumente haben Nummern mit diesen Buchstaben, sie stehen auf den Etiketten.", "Documents have numbers with these letters, they are on the labels."));
            }

            var column = 0;
            foreach (var control in new Control[] { Letters, Purpose, Digits, Up, Remove })
            {
                SetColumn(control, column++);
                Children.Add(control);
            }
        }

        public bool IsInUse { get; }

        public TextBox Letters { get; }

        public TextBox Purpose { get; }

        public TextBox Digits { get; }

        public Button Up { get; }

        public Button Remove { get; }

        private static Button IconButton(string icon, string tip)
        {
            var button = new Button { Content = new MatIcon { Icon = icon, Size = 16 }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(0) };
            ToolTip.SetTip(button, tip);
            AutomationProperties.SetName(button, tip);
            return button;
        }
    }
}
