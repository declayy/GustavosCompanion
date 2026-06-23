using System.IO;
using System.Text.Json;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Persists custom poses learned via [NEWPOSE:] to disk and replays them to Unity on every startup.
/// Keyed by pose name so re-learning the same pose overwrites it instead of duplicating.
/// </summary>
public sealed class PoseLibraryService
{
    private static readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "pose_library.json");

    private static readonly JsonSerializerOptions _opts = new() { WriteIndented = false };

    // name → raw JSON string (the learnPose command)
    private Dictionary<string, string> _poses = [];

    public int Count => _poses.Count;

    public PoseLibraryService() => Load();

    /// <summary>Persist a new or updated pose. Extracts the name from the JSON cmd payload.</summary>
    public void Save(string rawJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() ?? "custom" : "custom";
            _poses[name] = rawJson;
            Persist();
        }
        catch { }
    }

    /// <summary>Delete a pose by name. No-op if not found.</summary>
    public void Delete(string name)
    {
        if (_poses.Remove(name))
            Persist();
    }

    /// <summary>All pose names in alphabetical order.</summary>
    public IReadOnlyList<string> GetNames() =>
        [.. _poses.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase)];

    /// <summary>All raw JSON payloads — send each to Unity on startup.</summary>
    public IReadOnlyCollection<string> GetAll() => _poses.Values;

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            _poses = JsonSerializer.Deserialize<Dictionary<string, string>>(
                File.ReadAllText(_path), _opts) ?? [];
        }
        catch { _poses = []; }
    }

    private void Persist()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_poses, _opts));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
    }
}
