using GustavosCompanion.App.Models;
using System.IO;
using System.Text.Json;

namespace GustavosCompanion.App.Services;

public sealed class SceneSnapshotService
{
    private static readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "scene_snapshots.json");

    private static readonly JsonSerializerOptions _opts = new()
    {
        WriteIndented = true
    };

    private List<SceneSnapshot> _snapshots = [];

    public IReadOnlyList<SceneSnapshot> Snapshots => _snapshots;

    public SceneSnapshotService() => Load();

    public void Save(SceneSnapshot snapshot)
    {
        // Replace existing by same name, or add
        var existing = _snapshots.FindIndex(s =>
            s.Name.Equals(snapshot.Name, StringComparison.OrdinalIgnoreCase));

        if (existing >= 0)
            _snapshots[existing] = snapshot;
        else
            _snapshots.Add(snapshot);

        Persist();
    }

    public void Delete(string name)
    {
        _snapshots.RemoveAll(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        Persist();
    }

    public SceneSnapshot? Get(string name) =>
        _snapshots.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            _snapshots = JsonSerializer.Deserialize<List<SceneSnapshot>>(
                File.ReadAllText(_path), _opts) ?? [];
        }
        catch { _snapshots = []; }
    }

    private void Persist()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_snapshots, _opts));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
    }
}
