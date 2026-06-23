using GustavosCompanion.App.Models;
using Newtonsoft.Json;

namespace GustavosCompanion.App.Services;

public class CharacterService
{
    private static readonly string _path = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "character.json");

    /// <summary>Parts folder relative to the app's base directory.</summary>
    public static string PartsBase => System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "CharacterParts");

    public event Action<CharacterConfig>? ConfigChanged;

    private CharacterConfig _current = new();
    public CharacterConfig Current => _current;

    public CharacterConfig Load()
    {
        try
        {
            if (System.IO.File.Exists(_path))
            {
                var json = System.IO.File.ReadAllText(_path);
                _current = JsonConvert.DeserializeObject<CharacterConfig>(json) ?? new();
                return _current;
            }
        }
        catch { }
        _current = new CharacterConfig();
        return _current;
    }

    public void Save(CharacterConfig config)
    {
        _current = config;
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
            System.IO.File.WriteAllText(_path, JsonConvert.SerializeObject(config, Formatting.Indented));
        }
        catch { }
        ConfigChanged?.Invoke(config);
    }

    public void SaveFromJson(string json)
    {
        try
        {
            var config = JsonConvert.DeserializeObject<CharacterConfig>(json);
            if (config != null) Save(config);
        }
        catch { }
    }

    /// <summary>Returns filenames (no path) for each modular part type.</summary>
    public PartsManifest ScanParts() => new()
    {
        Hair    = ScanFolder("hair"),
        Tops    = ScanFolder("tops"),
        Bottoms = ScanFolder("bottoms"),
        Acc     = ScanFolder("acc"),
    };

    private static List<string> ScanFolder(string sub)
    {
        var dir = System.IO.Path.Combine(PartsBase, sub);
        if (!System.IO.Directory.Exists(dir)) return [];
        return [..System.IO.Directory.GetFiles(dir, "*.glb")
            .Select(System.IO.Path.GetFileName)
            .Where(f => f != null)
            .Cast<string>()
            .OrderBy(f => f)];
    }
}

public record PartsManifest
{
    public List<string> Hair    { get; init; } = [];
    public List<string> Tops    { get; init; } = [];
    public List<string> Bottoms { get; init; } = [];
    public List<string> Acc     { get; init; } = [];
}
