using System.IO;
using System.Text.Json;

namespace GustavosCompanion.App.Services;

/// ViewModel-friendly item bound directly to the custom-reactions ItemsControl.
public sealed record QuickReactionItem(string Label, string Text);

/// Persists user-defined quick reaction buttons.
/// Stored at %AppData%\GustavosCompanion\quick_reactions.json
public sealed class QuickReactionService
{
    private static readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "quick_reactions.json");

    private List<(string Label, string Text)> _items = [];

    public QuickReactionService() => Load();

    public int Count => _items.Count;

    public IReadOnlyList<(string Label, string Text)> GetAll() => _items.AsReadOnly();

    public void Add(string label, string text)
    {
        label = label.Trim();
        text  = text.Trim();
        if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(text)) return;
        // De-duplicate by label
        _items.RemoveAll(i => i.Label.Equals(label, StringComparison.OrdinalIgnoreCase));
        _items.Add((label, text));
        if (_items.Count > 30) _items.RemoveAt(0);
        Save();
    }

    public bool Remove(string labelOrPartial)
    {
        var idx = _items.FindIndex(i =>
            i.Label.Equals(labelOrPartial, StringComparison.OrdinalIgnoreCase) ||
            i.Label.Contains(labelOrPartial, StringComparison.OrdinalIgnoreCase) ||
            i.Text.Contains(labelOrPartial, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return false;
        _items.RemoveAt(idx);
        Save();
        return true;
    }

    public void Clear() { _items.Clear(); Save(); }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var raw = JsonSerializer.Deserialize<List<string[]>>(File.ReadAllText(_path));
            if (raw != null)
                _items = raw.Where(a => a.Length >= 2).Select(a => (a[0], a[1])).ToList();
        }
        catch { _items = []; }
    }

    private void Save()
    {
        try
        {
            var data = _items.Select(i => new[] { i.Label, i.Text }).ToList();
            var tmp  = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
    }
}
