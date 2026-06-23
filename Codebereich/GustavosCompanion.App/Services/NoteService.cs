using System.IO;
using System.Text.Json;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Persists user-defined short notes that are injected into every system prompt
/// as session context — useful for reminders, project context, or anything the
/// AI should always keep in mind.  Stored in %AppData%\GustavosCompanion\notes.json.
/// </summary>
public sealed class NoteService
{
    private static readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "notes.json");

    private List<string> _notes = [];

    public NoteService() => Load();

    public int Count => _notes.Count;

    public IReadOnlyList<string> GetNotes() => _notes.AsReadOnly();

    public void Add(string note)
    {
        var trimmed = note.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return;
        _notes.Add(trimmed);
        if (_notes.Count > 20) _notes.RemoveAt(0); // cap at 20 notes
        Save();
    }

    public bool Remove(int index)
    {
        if (index < 0 || index >= _notes.Count) return false;
        _notes.RemoveAt(index);
        Save();
        return true;
    }

    public bool RemoveByPartial(string partial)
    {
        var idx = _notes.FindIndex(n => n.Contains(partial, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return false;
        _notes.RemoveAt(idx);
        Save();
        return true;
    }

    public void Clear()
    {
        _notes.Clear();
        Save();
    }

    /// Builds the system prompt section injected into every prompt.
    public string BuildPromptBlock()
    {
        if (_notes.Count == 0) return string.Empty;
        var sb = new System.Text.StringBuilder("## AKTUELLE NOTIZEN (vom Nutzer festgelegt)\n");
        for (int i = 0; i < _notes.Count; i++)
            sb.AppendLine($"{i + 1}. {_notes[i]}");
        sb.Append("Berücksichtige diese Notizen im Gespräch wo sinnvoll.");
        return sb.ToString();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            _notes = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_path)) ?? [];
        }
        catch { _notes = []; }
    }

    private void Save()
    {
        try
        {
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_notes, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
    }
}
