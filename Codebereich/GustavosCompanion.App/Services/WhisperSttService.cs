using NAudio.Wave;
using Whisper.net;
using Whisper.net.Ggml;
using System.IO;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Offline speech-to-text using Whisper.net (MIT) + NAudio for audio capture.
/// Replaces SAPI5 DictationGrammar with ~95%+ accuracy across 99 languages.
/// Model is downloaded once to %AppData%\GustavosCompanion\models\ (~150 MB base).
/// </summary>
public sealed class WhisperSttService : IDisposable
{
    private static readonly string ModelDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "models");

    // Use "base" for ~150 MB / good accuracy. Switch to "tiny" for ~75 MB / fast.
    private const GgmlType ModelType = GgmlType.Base;
    private static readonly string ModelPath = Path.Combine(ModelDir, "ggml-base.bin");

    private WhisperFactory?    _factory;
    private WhisperProcessor?  _processor;
    private WaveInEvent?       _mic;
    private MemoryStream?      _audioBuffer;
    private WaveFileWriter?    _waveWriter;
    private bool               _listening;
    private bool               _disposed;

    public bool IsAvailable  { get; private set; }
    public bool IsListening  => _listening;

    public event Action<string>? TextRecognized;
#pragma warning disable CS0067
    public event Action<string>? PartialResult;     // interface parity with MicrophoneInputService
#pragma warning restore CS0067
    public event Action?         ListeningStarted;
    public event Action?         ListeningStopped;

    // ── Initialization ────────────────────────────────────────────────────────

    /// Downloads model if needed, then initializes Whisper. Call once at startup (async).
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        try
        {
            Directory.CreateDirectory(ModelDir);

            if (!File.Exists(ModelPath))
            {
                AppLogger.ForVoice().Information("Downloading Whisper {Model} model (~150 MB)…", ModelType);
                await using var modelStream = await WhisperGgmlDownloader.GetGgmlModelAsync(ModelType, cancellationToken: ct);
                await using var fileStream  = File.Create(ModelPath);
                await modelStream.CopyToAsync(fileStream, ct);
                AppLogger.ForVoice().Information("Whisper model downloaded to {Path}", ModelPath);
            }

            _factory   = WhisperFactory.FromPath(ModelPath);
            _processor = _factory.CreateBuilder()
                .WithLanguage("auto")               // auto-detect: de, en, etc.
                .WithProbabilities()                // needed for confidence scoring
                .Build();

            // Set up NAudio microphone capture at 16 kHz mono (Whisper requirement)
            _mic = new WaveInEvent
            {
                WaveFormat      = new WaveFormat(16000, 1),
                BufferMilliseconds = 100
            };
            _mic.DataAvailable    += OnAudioData;
            _mic.RecordingStopped += OnRecordingStopped;

            IsAvailable = true;
            AppLogger.ForVoice().Information("WhisperSttService ready (model: {Model})", ModelType);
        }
        catch (Exception ex)
        {
            IsAvailable = false;
            AppLogger.ForVoice().Warning(ex, "WhisperSttService initialization failed — SAPI5 fallback active");
        }
    }

    // ── Recording ─────────────────────────────────────────────────────────────

    /// Start recording. Call Stop() or let StopAfterMs elapse to transcribe.
    public void Start()
    {
        if (!IsAvailable || _listening || _mic == null) return;

        _audioBuffer = new MemoryStream();
        _waveWriter  = new WaveFileWriter(_audioBuffer, _mic.WaveFormat);
        _listening   = true;
        _mic.StartRecording();
        ListeningStarted?.Invoke();
    }

    /// Stop recording and run Whisper transcription on the captured audio.
    public async Task StopAndTranscribeAsync()
    {
        if (!_listening || _mic == null) return;
        _listening = false;
        _mic.StopRecording(); // triggers OnRecordingStopped → but we transcribe here
        await TranscribeAsync();
        ListeningStopped?.Invoke();
    }

    public void Stop()
    {
        if (!_listening || _mic == null) return;
        _listening = false;
        _mic.StopRecording();
    }

    // ── Audio data accumulation ───────────────────────────────────────────────

    private void OnAudioData(object? sender, WaveInEventArgs e)
    {
        _waveWriter?.Write(e.Buffer, 0, e.BytesRecorded);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        _waveWriter?.Flush();
    }

    // ── Transcription ─────────────────────────────────────────────────────────

    private async Task TranscribeAsync()
    {
        if (_processor == null || _audioBuffer == null || _audioBuffer.Length < 8_000) return;

        try
        {
            _audioBuffer.Position = 0;
            await foreach (var segment in _processor.ProcessAsync(_audioBuffer))
            {
                var text = segment.Text?.Trim();
                if (!string.IsNullOrWhiteSpace(text) && segment.Probability > 0.4f)
                {
                    AppLogger.ForVoice().Debug("Whisper: {Text} (p={Prob:F2})", text, segment.Probability);
                    TextRecognized?.Invoke(text);
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.ForVoice().Warning(ex, "Whisper transcription failed");
        }
        finally
        {
            _audioBuffer.Dispose();
            _audioBuffer = null;
            _waveWriter?.Dispose();
            _waveWriter  = null;
        }
    }

    // ── Dispose ───────────────────────────────────────────────────────────────

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _mic?.Dispose();
        _processor?.Dispose();
        _factory?.Dispose();
        _audioBuffer?.Dispose();
        _waveWriter?.Dispose();
    }
}
