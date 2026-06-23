using System.Globalization;
using System.Speech.Recognition;

namespace GustavosCompanion.App.Services;

/// Wraps Windows SAPI5 speech recognition for voice input.
/// Call Start() to begin listening, Stop() to finish. Recognized text arrives via TextRecognized.
/// Wake-word mode: StartWakeWord(name) runs an always-on grammar listening for "Hey [name]".
public sealed class MicrophoneInputService : IDisposable
{
    private SpeechRecognitionEngine? _engine;
    private SpeechRecognitionEngine? _wakeEngine;
    private bool _listening;
    private bool _wakeActive;

    public bool IsListening  => _listening;
    public bool IsWakeActive => _wakeActive;
    public bool IsAvailable  { get; private set; }

    public event Action<string>? TextRecognized;
    public event Action<string>? PartialResult;
    public event Action?        ListeningStarted;
    public event Action?        ListeningStopped;
    public event Action?        WakeWordDetected;   // fires when "Hey [name]" is heard

    public void Initialize(string language = "")
    {
        try
        {
            var culture = string.IsNullOrWhiteSpace(language)
                ? CultureInfo.CurrentUICulture
                : new CultureInfo(language);

            _engine = new SpeechRecognitionEngine(culture);
        }
        catch
        {
            try { _engine = new SpeechRecognitionEngine(); }
            catch { IsAvailable = false; return; }
        }

        try
        {
            _engine.LoadGrammar(new DictationGrammar());
            _engine.SetInputToDefaultAudioDevice();
        }
        catch { IsAvailable = false; _engine = null; return; }

        _engine.SpeechRecognized += (_, e) =>
        {
            var text = e.Result.Text;
            if (!string.IsNullOrWhiteSpace(text))
                TextRecognized?.Invoke(text);
        };
        _engine.SpeechHypothesized += (_, e) => PartialResult?.Invoke(e.Result.Text);
        _engine.RecognizeCompleted += (_, _) =>
        {
            _listening = false;
            ListeningStopped?.Invoke();
        };

        IsAvailable = true;
    }

    /// Starts always-on wake-word detection for "Hey {name}" (and short variants).
    /// When the wake phrase is heard, WakeWordDetected fires and dictation activates for one phrase.
    public void StartWakeWord(string companionName)
    {
        if (!IsAvailable || _wakeActive) return;

        try
        {
            _wakeEngine = new SpeechRecognitionEngine();
            _wakeEngine.SetInputToDefaultAudioDevice();

            var gb = new GrammarBuilder();
            var choices = new Choices(
                $"hey {companionName}",
                $"hi {companionName}",
                $"ok {companionName}",
                companionName
            );
            gb.Append(choices);
            _wakeEngine.LoadGrammar(new Grammar(gb));

            _wakeEngine.SpeechRecognized += (_, e) =>
            {
                if (e.Result.Confidence < 0.55f) return;
                WakeWordDetected?.Invoke();
                // Auto-start dictation for one phrase
                if (!_listening)
                    Start();
            };

            _wakeEngine.RecognizeAsync(RecognizeMode.Multiple);
            _wakeActive = true;
        }
        catch
        {
            _wakeEngine?.Dispose();
            _wakeEngine = null;
        }
    }

    public void StopWakeWord()
    {
        if (!_wakeActive || _wakeEngine == null) return;
        try { _wakeEngine.RecognizeAsyncStop(); } catch { }
        _wakeEngine.Dispose();
        _wakeEngine = null;
        _wakeActive = false;
    }

    public void Start()
    {
        if (_engine == null || _listening) return;
        _listening = true;
        _engine.RecognizeAsync(RecognizeMode.Multiple);
        ListeningStarted?.Invoke();
    }

    public void Stop()
    {
        if (_engine == null || !_listening) return;
        _engine.RecognizeAsyncStop();
    }

    public void Dispose()
    {
        try
        {
            _engine?.RecognizeAsyncStop();
            _engine?.Dispose();
        }
        catch { }
        try
        {
            _wakeEngine?.RecognizeAsyncStop();
            _wakeEngine?.Dispose();
        }
        catch { }
    }
}
