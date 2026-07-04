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
                var json     = File.ReadAllText(_path);
                var settings = JsonConvert.DeserializeObject<CompanionSettings>(json) ?? new();
                // Decrypt sensitive fields (transparent migration from plaintext)
                settings.LicenseKey   = DataSecrets.Unprotect(settings.LicenseKey);
                settings.LicenseToken = DataSecrets.Unprotect(settings.LicenseToken);
                return settings;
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

            // Temporarily encrypt sensitive fields, serialize, then restore originals
            var origKey   = settings.LicenseKey;
            var origToken = settings.LicenseToken;
            settings.LicenseKey   = DataSecrets.Protect(settings.LicenseKey);
            settings.LicenseToken = DataSecrets.Protect(settings.LicenseToken);
            var toSave = settings;

            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(toSave, Formatting.Indented));
            File.Move(tmp, _path, overwrite: true);

            // Restore plaintext in the live object so callers can keep using it
            settings.LicenseKey   = origKey;
            settings.LicenseToken = origToken;
        }
        catch { }
    }
}
