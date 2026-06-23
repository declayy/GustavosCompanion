using GustavosCompanion.App.Models;
using Newtonsoft.Json;

namespace GustavosCompanion.App.Services;

public class SettingsService
{
    private static readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "settings.json");

    public CompanionSettings Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var json = File.ReadAllText(_path);
                return JsonConvert.DeserializeObject<CompanionSettings>(json) ?? new();
            }
        }
        catch { }
        return new();
    }

    public void Save(CompanionSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(settings, Formatting.Indented));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
    }
}
