using System.Speech.Synthesis;
using System.Text.RegularExpressions;

namespace GustavosCompanion.App.Services;

/// Windows SAPI5 text-to-speech for assistant responses.
/// Strips *action* markers and [IMAGE:] tags before speaking.
public class VoiceService : IDisposable
{
    private SpeechSynthesizer? _synth;
    // Bold/italic-bold extracted first so **text** content is preserved
    private static readonly Regex _bold =
        new(@"\*{2,3}([^*]+)\*{2,3}", RegexOptions.Compiled);
    // Strip action markers *like this*, command markers, markdown formatting, and emoji
    private static readonly Regex _strip =
        new(@"\*[^*]+\*|\[[A-Z]+:[^\]]+\]|#{1,6}\s|[*_`]{1,3}|[\p{So}\p{Cs}\p{Co}]",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
    // Collapse multiple spaces after stripping
    private static readonly Regex _spaces = new(@"\s{2,}", RegexOptions.Compiled);

    public bool IsAvailable => _synth != null;
    public bool IsEnabled   { get; set; }

    // Fired on background thread — callers must marshal to UI thread
    public event Action? SpeakingStarted;
    public event Action? SpeakingStopped;

    public VoiceService()
    {
        try
        {
            _synth = new SpeechSynthesizer();
            _synth.StateChanged += (_, e) =>
            {
                if (e.State == SynthesizerState.Speaking)
                    SpeakingStarted?.Invoke();
                else if (e.State is SynthesizerState.Ready or SynthesizerState.Paused)
                    SpeakingStopped?.Invoke();
            };
        }
        catch { /* SAPI5 not installed — graceful no-op */ }
    }

    public void Configure(bool enabled, string voiceName, int rate, int volume)
    {
        IsEnabled = enabled;
        if (_synth == null) return;

        _synth.Rate   = Math.Clamp(rate, -10, 10);
        _synth.Volume = Math.Clamp(volume, 0, 100);

        if (!string.IsNullOrWhiteSpace(voiceName))
        {
            try { _synth.SelectVoice(voiceName); }
            catch { /* voice name changed or unavailable */ }
        }
    }

    /// Speak the assistant response (async, non-blocking).
    public void Speak(string text)
    {
        if (!IsEnabled || _synth == null) return;

        var clean = _spaces.Replace(_strip.Replace(_bold.Replace(text, "$1"), " "), " ").Trim();
        if (clean.Length == 0) return;

        _synth.SpeakAsyncCancelAll();
        _synth.SpeakAsync(clean);
    }

    public void Stop() => _synth?.SpeakAsyncCancelAll();

    /// Returns installed SAPI5 voice names (for settings dropdown).
    public List<string> GetAvailableVoices() =>
        _synth?.GetInstalledVoices()
               .Where(v => v.Enabled)
               .Select(v => v.VoiceInfo.Name)
               .ToList() ?? [];

    public void Dispose()
    {
        _synth?.SpeakAsyncCancelAll();
        _synth?.Dispose();
    }
}
