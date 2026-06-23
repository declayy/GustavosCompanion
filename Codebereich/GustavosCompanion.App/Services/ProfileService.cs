using GustavosCompanion.App.Models;
using System.IO;
using System.Text.Json;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Saves and loads named companion profiles (full CompanionSettings) to
/// %AppData%\GustavosCompanion\profiles\<name>.json
/// </summary>
public sealed class ProfileService
{
    private static readonly string _dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "profiles");

    private static readonly JsonSerializerOptions _opts = new() { WriteIndented = true };

    public ProfileService()
    {
        Directory.CreateDirectory(_dir);
    }

    public IReadOnlyList<string> GetNames() =>
        [.. Directory.GetFiles(_dir, "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)];

    public void Save(string name, CompanionSettings settings)
    {
        var path = GetPath(name);
        var json = JsonSerializer.Serialize(settings, _opts);
        var tmp  = path + ".tmp";
        File.WriteAllText(tmp, json, System.Text.Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }

    public CompanionSettings? Load(string name)
    {
        var path = GetPath(name);
        if (!File.Exists(path)) return null;
        try
        {
            var json = File.ReadAllText(path, System.Text.Encoding.UTF8);
            return JsonSerializer.Deserialize<CompanionSettings>(json);
        }
        catch { return null; }
    }

    public bool Delete(string name)
    {
        var path = GetPath(name);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    private string GetPath(string name) =>
        Path.Combine(_dir, SanitizeName(name) + ".json");

    private static string SanitizeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}
