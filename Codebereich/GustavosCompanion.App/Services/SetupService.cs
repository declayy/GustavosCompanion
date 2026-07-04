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
    public string ModelName   { get; set; } = "dolphin-qwen2.5:7b";
    public string UnityExePath => Path.Combine(
        AppContext.BaseDirectory, "UnityPlayer", "GustavosCompanion3D.exe");

    // Models that MUST be present before the app can be used.
    public static readonly string[] RequiredModels =
    [
        "dolphin-qwen2.5:7b",  // main chat / personality        (~4.7 GB)
        "qwen2.5:3b",           // fast extraction / summarization (~2.0 GB)
        "mxbai-embed-large",    // semantic memory embeddings      (~670 MB)
    ];

    // Optional heavy models — downloaded on first use, not at setup time.
    public static readonly string[] OptionalModels =
    [
        "qwen2.5-coder:14b",   // coding / agent mode
        "qwen3:14b",            // reasoning / planning (thinking mode)
        "minicpm-v:8b",         // image description (beats llama3.2-vision on benchmarks)
    ];

    // ── Ollama installation ───────────────────────────────────────────────────

    // Bundled ollama.exe ships in Runtime\ next to the .exe — no install needed.
    public string BundledOllamaPath => Path.Combine(
        AppContext.BaseDirectory, "Runtime", "ollama.exe");

    public string? FindOllamaExe()
    {
        // Prefer bundled copy — zero-install experience
        if (File.Exists(BundledOllamaPath)) return BundledOllamaPath;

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

    public async Task<bool> IsModelPulledAsync(string? modelName = null)
    {
        modelName ??= ModelName;
        try
        {
            var resp = await _http.GetAsync($"{OllamaHost}/api/tags");
            if (!resp.IsSuccessStatusCode) return false;
            await using var stream = await resp.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            if (!doc.RootElement.TryGetProperty("models", out var models)) return false;
            var prefix = modelName.Split(':')[0];
            foreach (var m in models.EnumerateArray())
            {
                var name = m.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        catch { return false; }
    }

    /// Checks all required models and returns the names of any that are missing.
    public async Task<List<string>> GetMissingRequiredModelsAsync()
    {
        var missing = new List<string>();
        foreach (var m in RequiredModels)
            if (!await IsModelPulledAsync(m))
                missing.Add(m);
        return missing;
    }

    /// Pulls a specific model and reports progress via the callback.
    public async Task PullModelAsync(string modelName, Action<string> onProgress, CancellationToken ct = default)
    {
        var ollamaExe = FindOllamaExe() ?? "ollama";
        var psi = new ProcessStartInfo(ollamaExe, $"pull {modelName}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            UseShellExecute        = false,
            CreateNoWindow         = true,
        };

        using var proc = Process.Start(psi) ?? throw new Exception("Konnte Ollama nicht starten.");
        var outTask = ReadLinesAsync(proc.StandardOutput, onProgress, ct);
        var errTask = ReadLinesAsync(proc.StandardError,  onProgress, ct);
        await Task.WhenAll(outTask, errTask);
        await proc.WaitForExitAsync(ct);

        if (proc.ExitCode != 0)
            throw new Exception($"ollama pull {modelName} fehlgeschlagen (Exit {proc.ExitCode}).");
    }

    /// Ensures a single model is present — pulls it silently if missing.
    /// Used for optional on-demand models (coding, reasoning, vision).
    public async Task EnsureModelAsync(string modelName, Action<string>? onProgress = null, CancellationToken ct = default)
    {
        if (await IsModelPulledAsync(modelName)) return;
        await PullModelAsync(modelName, onProgress ?? (_ => { }), ct);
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
