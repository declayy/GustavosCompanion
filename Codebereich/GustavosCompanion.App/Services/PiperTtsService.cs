using NAudio.Wave;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Fully-offline, high-quality TTS via Piper (MIT, rhasspy/piper).
/// Piper is a 2025-SOTA local neural TTS: fast, CPU-only, 60ms latency, many languages.
/// Runs as a subprocess — no Python, no CUDA needed.
///
/// Setup (auto-managed):
///   Binary:  %AppData%\GustavosCompanion\piper\piper.exe  (downloaded from GitHub releases)
///   Model:   %AppData%\GustavosCompanion\piper\<voice>.onnx + <voice>.onnx.json
///
/// Default German voice: de_DE-thorsten_emotional-medium (~60 MB ONNX)
/// Quality ranking (free): thorsten_emotional > thorsten > kerstin
///
/// Protocol: piper.exe reads lines from stdin, writes raw 16-bit PCM to stdout.
///   piper.exe --model voice.onnx --output-raw [--length-scale 1.0]
/// NAudio plays the raw PCM stream via WaveOutEvent.
/// </summary>
public sealed class PiperTtsService : IDisposable
{
    private static readonly string PiperDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "piper");

    private static readonly string PiperExe = Path.Combine(PiperDir, "piper.exe");

    // Default German voice — thorsten_emotional-medium is best quality/size tradeoff
    private const string DefaultVoice  = "de_DE-thorsten_emotional-medium";
    private const string VoiceBaseUrl  =
        "https://huggingface.co/rhasspy/piper-voices/resolve/v1.0.0/de/de_DE/thorsten_emotional/medium/";
    private const string PiperZipUrl   =
        "https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_windows_amd64.zip";

    private string _voiceName  = DefaultVoice;
    private float  _lengthScale = 1.0f;   // speech rate: <1 = faster, >1 = slower
    private bool   _disposed;

    public bool IsAvailable  { get; private set; }
    public bool IsDownloading { get; private set; }

    public event Action<string>? SpeechStarted;
    public event Action?         SpeechFinished;
    public event Action<string>? DownloadProgress;
    public event Action<string>? Error;

    // ── Configuration ─────────────────────────────────────────────────────────

    public void Configure(string voiceName, float lengthScale = 1.0f)
    {
        _voiceName    = string.IsNullOrWhiteSpace(voiceName) ? DefaultVoice : voiceName;
        _lengthScale  = Math.Clamp(lengthScale, 0.5f, 3.0f);
    }

    // ── Setup & Availability ──────────────────────────────────────────────────

    /// Check if piper.exe + model are ready. Does NOT download — call InitializeAsync for that.
    public bool CheckAvailable()
    {
        var modelPath = GetModelPath(_voiceName);
        IsAvailable = File.Exists(PiperExe) && File.Exists(modelPath);
        return IsAvailable;
    }

    /// Downloads piper.exe and the voice model if missing. Safe to call multiple times.
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (CheckAvailable()) return;
        if (IsDownloading) return;

        IsDownloading = true;
        try
        {
            Directory.CreateDirectory(PiperDir);

            if (!File.Exists(PiperExe))
                await DownloadPiperBinaryAsync(ct);

            var modelPath = GetModelPath(_voiceName);
            if (!File.Exists(modelPath))
                await DownloadVoiceModelAsync(_voiceName, ct);

            IsAvailable = File.Exists(PiperExe) && File.Exists(modelPath);
            if (IsAvailable)
                AppLogger.ForVoice().Information("PiperTTS ready: {Voice}", _voiceName);
        }
        catch (Exception ex)
        {
            IsAvailable = false;
            AppLogger.ForVoice().Warning(ex, "PiperTTS initialization failed");
            Error?.Invoke(ex.Message);
        }
        finally { IsDownloading = false; }
    }

    // ── Speech synthesis ──────────────────────────────────────────────────────

    /// Synthesize text and play via NAudio. Returns when playback completes.
    public async Task SpeakAsync(string text, CancellationToken ct = default)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(text) || _disposed) return;

        // Strip markdown, action markers, and command tags before speaking
        var clean = CleanText(text);
        if (string.IsNullOrWhiteSpace(clean)) return;

        try
        {
            SpeechStarted?.Invoke(clean);
            await SynthesizeAndPlayAsync(clean, ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppLogger.ForVoice().Warning(ex, "PiperTTS SpeakAsync failed");
            Error?.Invoke(ex.Message);
        }
        finally { SpeechFinished?.Invoke(); }
    }

    private async Task SynthesizeAndPlayAsync(string text, CancellationToken ct)
    {
        var modelPath = GetModelPath(_voiceName);

        using var piper = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName               = PiperExe,
                Arguments              = $"--model \"{modelPath}\" --output-raw --length-scale {_lengthScale:F2}",
                RedirectStandardInput  = true,
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                UseShellExecute        = false,
                CreateNoWindow         = true,
                WorkingDirectory       = PiperDir,
            }
        };

        piper.Start();

        // Write text to piper stdin, then close to signal EOF
        await piper.StandardInput.WriteLineAsync(text);
        piper.StandardInput.Close();

        // Piper outputs raw 16kHz 16-bit mono PCM to stdout
        // Read and play via NAudio WaveOutEvent
        var waveFormat = new WaveFormat(22050, 16, 1); // Piper default: 22050 Hz
        using var rawStream   = piper.StandardOutput.BaseStream;
        using var waveStream  = new RawSourceWaveStream(rawStream, waveFormat);
        using var waveOut     = new WaveOutEvent();

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ct.Register(() => { try { piper.Kill(); } catch { } tcs.TrySetCanceled(); });
        waveOut.PlaybackStopped += (_, _) => tcs.TrySetResult(true);

        waveOut.Init(waveStream);
        waveOut.Play();

        await tcs.Task;
        await piper.WaitForExitAsync(ct);
    }

    // ── Download helpers ──────────────────────────────────────────────────────

    private async Task DownloadPiperBinaryAsync(CancellationToken ct)
    {
        DownloadProgress?.Invoke("Lade Piper TTS Binary herunter (~5 MB)…");
        AppLogger.ForVoice().Information("Downloading Piper TTS from GitHub releases");

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        var zipPath = Path.Combine(PiperDir, "piper.zip");

        using (var resp = await http.GetAsync(PiperZipUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            await using var fs = File.Create(zipPath);
            await resp.Content.CopyToAsync(fs, ct);
        }

        // Extract piper.exe from the zip
        System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, PiperDir, overwriteFiles: true);
        File.Delete(zipPath);

        // piper binary may be in a subdirectory
        var exeInSubdir = Directory.GetFiles(PiperDir, "piper.exe", SearchOption.AllDirectories)
                                   .FirstOrDefault();
        if (exeInSubdir != null && exeInSubdir != PiperExe)
        {
            File.Move(exeInSubdir, PiperExe, overwrite: true);
            // Copy all DLLs from subdir to PiperDir
            var subDir = Path.GetDirectoryName(exeInSubdir)!;
            foreach (var dll in Directory.GetFiles(subDir, "*.dll"))
                File.Copy(dll, Path.Combine(PiperDir, Path.GetFileName(dll)), overwrite: true);
        }

        AppLogger.ForVoice().Information("Piper TTS binary ready at {Path}", PiperExe);
    }

    private async Task DownloadVoiceModelAsync(string voiceName, CancellationToken ct)
    {
        DownloadProgress?.Invoke($"Lade Piper Stimme '{voiceName}' herunter (~60 MB)…");
        AppLogger.ForVoice().Information("Downloading Piper voice: {Voice}", voiceName);

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        var modelPath  = GetModelPath(voiceName);
        var configPath = modelPath + ".json";

        // Download .onnx model
        var onnxUrl = $"{VoiceBaseUrl}{voiceName}.onnx";
        using (var resp = await http.GetAsync(onnxUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            await using var fs = File.Create(modelPath);
            await resp.Content.CopyToAsync(fs, ct);
        }

        // Download .onnx.json config
        var configUrl = $"{VoiceBaseUrl}{voiceName}.onnx.json";
        using (var resp = await http.GetAsync(configUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(ct);
            await File.WriteAllTextAsync(configPath, json, ct);
        }

        AppLogger.ForVoice().Information("Piper voice downloaded: {Voice}", voiceName);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string GetModelPath(string voiceName)
        => Path.Combine(PiperDir, voiceName + ".onnx");

    private static readonly Regex _stripPattern = new(
        @"\*[^*]+\*|\[[A-Z]+:[^\]]+\]|<[^>]+>|#{1,6}\s|```[\s\S]*?```|`[^`]+`",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static string CleanText(string text)
    {
        var clean = _stripPattern.Replace(text, " ");
        // Collapse multiple spaces
        clean = Regex.Replace(clean, @"\s{2,}", " ");
        return clean.Trim();
    }

    // ── Voice library ─────────────────────────────────────────────────────────

    /// Well-known free German Piper voices with quality ratings.
    public static readonly IReadOnlyList<(string Id, string Label, string Quality)> GermanVoices =
    [
        ("de_DE-thorsten_emotional-medium", "Thorsten Emotional (empfohlen)", "★★★★★"),
        ("de_DE-thorsten-high",             "Thorsten High",                  "★★★★☆"),
        ("de_DE-kerstin-low",               "Kerstin",                        "★★★☆☆"),
        ("de_DE-eva_k-x_low",              "Eva K",                          "★★★☆☆"),
    ];

    // ── IDisposable ───────────────────────────────────────────────────────────

    public void Dispose() => _disposed = true;
}
