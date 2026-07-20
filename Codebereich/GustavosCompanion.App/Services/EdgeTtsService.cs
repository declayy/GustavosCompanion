using NAudio.Wave;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Free, offline-quality TTS via Microsoft Edge's Neural TTS WebSocket API.
/// No API key required. Voices include Azure Neural quality in 45+ languages.
/// German: de-DE-KatjaNeural (standard), de-DE-ConradNeural (male).
/// Japanese: ja-JP-NanamiNeural. English: en-US-AriaNeural.
///
/// Protocol: connects to speech.platform.bing.com, sends SSML, receives MP3 chunks.
/// Based on the open-source edge-tts project (MIT compatible, widely documented).
/// </summary>
public sealed class EdgeTtsService : IDisposable
{
    private const string WssEndpoint =
        "wss://speech.platform.bing.com/consumer/speech/synthesize/realtimeTTS/edge/v1" +
        "?TrustedClientToken=6A5AA1D4EAFF4E9FB37E23D68491D6F4&ConnectionId={0}";

    // Audio format: 24 kHz 48kbps mono MP3 — good balance of quality vs bandwidth.
    private const string AudioFormat = "audio-24khz-48kbitrate-mono-mp3";

    private string _voice = "de-DE-KatjaNeural";
    private float  _rate  = 0f;    // speaking rate offset %
    private float  _pitch = 0f;   // pitch offset Hz

    private bool _disposed;

    public event Action<string>? SpeechStarted;
    public event Action?         SpeechFinished;
    public event Action<string>? Error;

    /// Fires roughly every 50ms during audio playback with the peak amplitude (0-1).
    /// Wire this to UnityBridge.SendLipSync for real-time lip sync.
    public event Action<float>? AmplitudeUpdate;

    // ── Configuration ─────────────────────────────────────────────────────────

    public void Configure(string voice, float ratePercent = 0f, float pitchHz = 0f)
    {
        _voice = voice;
        _rate  = ratePercent;
        _pitch = pitchHz;
    }

    // ── Emotion-modulated prosody ─────────────────────────────────────────────
    // Each emotion maps to a (rateOffset%, pitchOffset Hz) delta applied on top of user settings.
    // Keeps the voice feeling alive and in-character without the user having to configure anything.

    private static readonly Dictionary<string, (float rate, float pitch)> EmotionProsody = new()
    {
        ["joy"]         = (+15f, +20f),
        ["excited"]     = (+20f, +25f),
        ["happy"]       = (+10f, +15f),
        ["love"]        = ( -5f,  +8f),
        ["sad"]         = (-15f, -15f),
        ["sadness"]     = (-20f, -20f),
        ["angry"]       = (+15f, -10f),
        ["anger"]       = (+20f, -15f),
        ["fear"]        = (+10f, +10f),
        ["surprised"]   = (+12f, +18f),
        ["shy"]         = ( -8f,  -5f),
        ["embarrassed"] = ( -5f,  -8f),
        ["proud"]       = ( +5f,  +5f),
        ["neutral"]     = (  0f,   0f),
        ["disgust"]     = ( +8f, -12f),
        ["seductive"]   = (-10f,  -8f),  // slow, lower pitch
        ["playful"]     = (+15f, +12f),  // upbeat, higher pitch
        ["confident"]   = ( +5f,  -5f),  // measured, slightly lower
        ["curious"]     = ( +8f, +10f),  // slightly faster, higher
        ["dreamy"]      = (-18f, +5f),   // slow, slightly elevated
    };

    private string? _currentEmotion;

    /// Set the current emotion so the next SpeakAsync call adjusts prosody accordingly.
    public void SetEmotion(string emotion) => _currentEmotion = emotion;

    private (float rate, float pitch) GetEffectiveProsody()
    {
        if (_currentEmotion != null &&
            EmotionProsody.TryGetValue(_currentEmotion, out var delta))
            return (_rate + delta.rate, _pitch + delta.pitch);
        return (_rate, _pitch);
    }

    /// Maps from simple language/style codes to Edge TTS voice names.
    public static string VoiceForLanguage(string lang) => lang.ToLowerInvariant() switch
    {
        "de" or "german"   => "de-DE-KatjaNeural",
        "en" or "english"  => "en-US-AriaNeural",
        "ja" or "japanese" => "ja-JP-NanamiNeural",
        "fr" or "french"   => "fr-FR-DeniseNeural",
        "es" or "spanish"  => "es-ES-ElviraNeural",
        "zh" or "chinese"  => "zh-CN-XiaoxiaoNeural",
        _                  => "de-DE-KatjaNeural"
    };

    // ── Synthesis + Playback ──────────────────────────────────────────────────

    /// Synthesize <paramref name="text"/> and play it through the default audio device.
    /// Returns when playback completes. Cancellation stops both network and playback.
    public async Task SpeakAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text) || _disposed) return;

        try
        {
            SpeechStarted?.Invoke(text);
            var mp3 = await SynthesizeAsync(text, ct);
            if (mp3 == null || mp3.Length == 0) return;

            await PlayMp3Async(mp3, AmplitudeUpdate, ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppLogger.ForVoice().Warning(ex, "EdgeTTS SpeakAsync failed");
            Error?.Invoke(ex.Message);
        }
        finally
        {
            // Signal silence so Unity mouth closes after speech ends
            AmplitudeUpdate?.Invoke(0f);
            SpeechFinished?.Invoke();
        }
    }

    /// Synthesize text → raw MP3 bytes. Returns null on failure.
    public async Task<byte[]?> SynthesizeAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var connId  = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var reqId   = Guid.NewGuid().ToString("N").ToUpperInvariant();
        var url     = string.Format(WssEndpoint, connId);
        var mp3Buf  = new List<byte>(65536);
        var done    = false;

        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin",    "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
        ws.Options.SetRequestHeader("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) "
            + "AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36 Edg/120.0.0.0");

        try
        {
            await ws.ConnectAsync(new Uri(url), ct);

            // 1. Send speech config
            var timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
            var configMsg =
                $"X-Timestamp:{timestamp}\r\n" +
                $"Content-Type:application/json; charset=utf-8\r\n" +
                $"Path:speech.config\r\n\r\n" +
                $"{{\"context\":{{\"synthesis\":{{\"audio\":{{\"metadataoptions\":{{" +
                $"\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"}}," +
                $"\"outputFormat\":\"{AudioFormat}\"}}}}}}}}";

            await SendTextAsync(ws, configMsg, ct);

            // 2. Send SSML synthesis request
            var (effRate, effPitch) = GetEffectiveProsody();
            var rateStr  = effRate  >= 0 ? $"+{effRate:F0}%"  : $"{effRate:F0}%";
            var pitchStr = effPitch >= 0 ? $"+{effPitch:F0}Hz" : $"{effPitch:F0}Hz";
            var ssml =
                $"<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='en-US'>" +
                $"<voice name='{_voice}'>" +
                $"<prosody rate='{rateStr}' pitch='{pitchStr}'>" +
                EscapeXml(text) +
                "</prosody></voice></speak>";

            var ssmlMsg =
                $"X-RequestId:{reqId}\r\n" +
                $"Content-Type:application/ssml+xml\r\n" +
                $"X-Timestamp:{timestamp}Z\r\n" +
                $"Path:ssml\r\n\r\n" +
                ssml;

            await SendTextAsync(ws, ssmlMsg, ct);

            // 3. Receive MP3 audio frames until turn.end
            var recvBuf = new byte[16384];
            while (!done && !ct.IsCancellationRequested)
            {
                var result = await ws.ReceiveAsync(recvBuf, ct);

                if (result.MessageType == WebSocketMessageType.Close) break;
                if (result.MessageType == WebSocketMessageType.Text)
                {
                    var text2 = Encoding.UTF8.GetString(recvBuf, 0, result.Count);
                    if (text2.Contains("Path:turn.end")) { done = true; break; }
                    continue;
                }

                // Binary frame: find header separator (0x00 0x67 0x58 0x02 header, then "Path:audio")
                // Header ends at first \r\n\r\n after "Path:audio"
                var data = recvBuf.AsSpan(0, result.Count);
                int headerEnd = FindAudioBodyStart(data);
                if (headerEnd >= 0)
                    mp3Buf.AddRange(data.Slice(headerEnd).ToArray());
            }

            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex)
        {
            AppLogger.ForVoice().Warning(ex, "EdgeTTS WebSocket error");
            return null;
        }

        return mp3Buf.Count > 0 ? [.. mp3Buf] : null;
    }

    // ── Audio playback ────────────────────────────────────────────────────────

    private static async Task PlayMp3Async(byte[] mp3, Action<float>? ampCallback, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ct.Register(() => tcs.TrySetCanceled());

        using var ms     = new MemoryStream(mp3);
        using var reader = new Mp3FileReader(ms);
        using var output = new WaveOutEvent();

        if (ampCallback != null)
        {
            // MeteringSampleProvider fires StreamVolume every N samples (~50ms at 24kHz = 1200 samples)
            var sampleProvider = reader.ToSampleProvider();
            int samplesPerBlock = sampleProvider.WaveFormat.SampleRate / 20; // 20 times/sec = 50ms
            var meter = new NAudio.Wave.SampleProviders.MeteringSampleProvider(sampleProvider, samplesPerBlock);
            meter.StreamVolume += (_, e) =>
            {
                float peak = e.MaxSampleValues.Length > 0 ? e.MaxSampleValues[0] : 0f;
                ampCallback(peak);
            };
            output.Init(meter);
        }
        else
        {
            output.Init(reader);
        }

        output.PlaybackStopped += (_, _) => tcs.TrySetResult(true);
        output.Play();

        await tcs.Task;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static async Task SendTextAsync(ClientWebSocket ws, string message, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(message);
        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    /// Finds the offset of the MP3 data in a binary audio frame.
    /// Frames have a text header ending with "\r\n\r\n", then the raw audio bytes.
    private static int FindAudioBodyStart(Span<byte> data)
    {
        // Binary frames start with 2 bytes of header length (big-endian)
        if (data.Length < 2) return -1;
        int headerLen = (data[0] << 8) | data[1];
        int bodyStart = 2 + headerLen;
        return bodyStart < data.Length ? bodyStart : -1;
    }

    private static string EscapeXml(string s) => s
        .Replace("&",  "&amp;")
        .Replace("<",  "&lt;")
        .Replace(">",  "&gt;")
        .Replace("\"", "&quot;")
        .Replace("'",  "&apos;");

    // ── IDisposable ───────────────────────────────────────────────────────────

    public void Dispose()
    {
        _disposed = true;
    }
}
