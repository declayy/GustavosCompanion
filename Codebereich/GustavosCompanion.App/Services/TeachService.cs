using System.IO;
using System.Text.Json;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Persists user-defined rules/instructions that are permanently injected into the AI system prompt.
/// Stored in %AppData%\GustavosCompanion\teach_rules.json as a list of strings.
/// </summary>
public sealed class TeachService
{
    private static readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "teach_rules.json");

    private List<string> _rules = [];

    public TeachService() => Load();

    public int Count => _rules.Count;

    public IReadOnlyList<string> GetRules() => _rules.AsReadOnly();

    public void Add(string rule)
    {
        var trimmed = rule.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length < 3) return;
        // Deduplicate (case-insensitive)
        if (_rules.Any(r => r.Equals(trimmed, StringComparison.OrdinalIgnoreCase))) return;
        _rules.Add(trimmed);
        if (_rules.Count > 50) _rules.RemoveAt(0); // cap at 50 rules
        Save();
    }

    public bool Remove(int index)
    {
        if (index < 0 || index >= _rules.Count) return false;
        _rules.RemoveAt(index);
        Save();
        return true;
    }

    public bool RemoveByPartial(string partial)
    {
        var idx = _rules.FindIndex(r => r.Contains(partial, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return false;
        _rules.RemoveAt(idx);
        Save();
        return true;
    }

    public void Clear()
    {
        _rules.Clear();
        Save();
    }

    /// Builds the system prompt section injected at the end of every prompt.
    public string BuildPromptBlock()
    {
        if (_rules.Count == 0) return string.Empty;
        var sb = new System.Text.StringBuilder("## NUTZER-REGELN (dauerhaft, höchste Priorität)\n");
        for (int i = 0; i < _rules.Count; i++)
            sb.AppendLine($"{i + 1}. {_rules[i]}");
        sb.AppendLine("Diese Regeln wurden vom Nutzer explizit festgelegt und MÜSSEN immer eingehalten werden.");
        return sb.ToString().TrimEnd();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            _rules = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_path)) ?? [];
        }
        catch { _rules = []; }
    }

    private void Save()
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_rules, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
    }
}
