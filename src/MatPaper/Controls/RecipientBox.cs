using Avalonia.Automation;
using Avalonia.Controls;
using MatPaper.Core.Business;
using MatPaper.Core.Models;

namespace MatPaper.Controls;

/// <summary>
/// For whom a document is: one of the recipients of the library, chosen, never typed (there are few, and MatPaper refuses an unknown one). Above them stands
/// "Ohne Empfänger" (<paramref name="hasNone"/>) and, for a filter or an import, a first entry of its own words (<paramref name="any"/>: "Alle",
/// "Automatisch erkennen").
/// </summary>
public sealed class RecipientBox(string? any = null, bool hasNone = true) : ComboBox
{
    private readonly List<string> _names = [];

    protected override Type StyleKeyOverride => typeof(ComboBox);

    /// <summary>The name chosen; null for the entries above the names.</summary>
    public string? Value => SelectedIndex - First is >= 0 and var index && index < _names.Count ? _names[index] : null;

    /// <summary>"Ohne Empfänger" is chosen.</summary>
    public bool IsNone => hasNone && SelectedIndex == First - 1;

    private int First => (any is null ? 0 : 1) + (hasNone ? 1 : 0);

    /// <summary>The recipients of the open library with <paramref name="chosen"/> chosen (a name the library does not list stays); null: the first entry, or "Ohne Empfänger" with <paramref name="none"/>.</summary>
    public void Fill(string? chosen, bool none = false)
    {
        if (AutomationProperties.GetName(this) is null)
        {
            AutomationProperties.SetName(this, CatalogService.KindName(CatalogKind.Recipient));
        }

        _names.Clear();
        _names.AddRange(CatalogService.List(CatalogKind.Recipient).Select(entry => entry.Name));
        var index = chosen is null ? -1 : _names.FindIndex(name => name.Equals(chosen, StringComparison.CurrentCultureIgnoreCase));
        if (chosen is not null && index < 0)
        {
            index = _names.Count;
            _names.Add(chosen);
        }

        List<string> entries = [];
        if (any is not null)
        {
            entries.Add(any);
        }

        if (hasNone)
        {
            entries.Add(T("Ohne Empfänger", "No recipient"));
        }

        ItemsSource = entries.Concat(_names).ToList();
        SelectedIndex = index >= 0 ? First + index : none ? First - 1 : 0;
    }

    /// <summary>Chooses a name (null: "Ohne Empfänger"), as a click does.</summary>
    internal void Choose(string? name) => SelectedIndex = name is null ? First - 1 : First + _names.IndexOf(name);
}
