using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace GustavosCompanion.App.Services;

public enum SetupStatus { Pending, Checking, Ok, Fixing, Failed }

public class SetupService
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(5) };

    public string OllamaHost  { get; set; } = "http://localhost:11434";
    public string ModelName   { get; set; } = "dolphin3:8b";
    public string UnityExePath => Path.Combine(
        AppContext.BaseDirectory, "UnityPlayer", "GustavosCompanion3D.exe");

    // ── Ollama installation ───────────────────────────────────────────────────

    public string? FindOllamaExe()
    {
        // Common install locations on Windows
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                         "Programs", "Ollama", "ollama.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                         "Ollama", "ollama.exe"),
            "ollama.exe" // in PATH
        };

        foreach (var c in candidates)
        {
            try
            {
                if (c == "ollama.exe")
                {
                    // Check PATH
                    using var p = Process.Start(new ProcessStartInfo("where", "ollama")
                        { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true });
                    var result = p?.StandardOutput.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(result) && File.Exists(result)) return result;
                }
                else if (File.Exists(c)) return c;
            }
            catch { }
        }
        return null;
    }

    // ── Ollama running ────────────────────────────────────────────────────────

    public async Task<bool> IsOllamaRunningAsync()
    {
        try
        {
            var resp = await _http.GetAsync($"{OllamaHost}/api/tags");
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public bool StartOllama(string ollamaExe)
    {
        try
        {
            Process.Start(new ProcessStartInfo(ollamaExe, "serve")
            {
                UseShellExecute  = false,
                CreateNoWindow   = true,
            });
            return true;
        }
        catch { return false; }
    }

    // ── Model ─────────────────────────────────────────────────────────────────

    public async Task<bool> IsModelPulledAsync()
    {
        try
        {
            var resp = await _http.GetAsync($"{OllamaHost}/api/tags");
            if (!resp.IsSuccessStatusCode) return false;
            await using var stream = await resp.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            if (!doc.RootElement.TryGetProperty("models", out var models)) return false;
            foreach (var m in models.EnumerateArray())
            {
                var name = m.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (name.StartsWith(ModelName.Split(':')[0], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        catch { return false; }
    }

    /// Pulls the model and reports progress lines via the callback.
    public async Task PullModelAsync(Action<string> onProgress, CancellationToken ct = default)
    {
        // Use Ollama CLI for pull (streaming JSON would need manual parsing)
        var ollamaExe = FindOllamaExe() ?? "ollama";
        var psi = new ProcessStartInfo(ollamaExe, $"pull {ModelName}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            UseShellExecute        = false,
            CreateNoWindow         = true,
        };

        using var proc = Process.Start(psi) ?? throw new Exception("Konnte Ollama nicht starten.");

        // Read stdout + stderr concurrently
        var outTask = ReadLinesAsync(proc.StandardOutput, onProgress, ct);
        var errTask = ReadLinesAsync(proc.StandardError,  onProgress, ct);
        await Task.WhenAll(outTask, errTask);
        await proc.WaitForExitAsync(ct);

        if (proc.ExitCode != 0)
            throw new Exception($"ollama pull fehlgeschlagen (Exit {proc.ExitCode}).");
    }

    private static async Task ReadLinesAsync(
        System.IO.StreamReader reader, Action<string> onLine, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line == null) break;
            if (!string.IsNullOrWhiteSpace(line)) onLine(line.Trim());
        }
    }

    // ── Unity Player ──────────────────────────────────────────────────────────

    public bool IsUnityPlayerBuilt() => File.Exists(UnityExePath);
}
