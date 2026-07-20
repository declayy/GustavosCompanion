using GustavosCompanion.App.Models;
using GustavosCompanion.App.Services;
using GustavosCompanion.App.ViewModels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GustavosCompanion.App.Controls;

public partial class Companion3D : UserControl
{
    // ── Dependency Properties ─────────────────────────────────────────────
    public static readonly DependencyProperty EmotionProperty =
        DependencyProperty.Register(nameof(Emotion), typeof(EmotionState), typeof(Companion3D),
            new PropertyMetadata(EmotionState.Idle, OnEmotionChanged));

    public static readonly DependencyProperty CompanionNameProperty =
        DependencyProperty.Register(nameof(CompanionName), typeof(string), typeof(Companion3D),
            new PropertyMetadata("Yuki", OnNameChanged));

    public static readonly DependencyProperty VrmPathProperty =
        DependencyProperty.Register(nameof(VrmPath), typeof(string), typeof(Companion3D),
            new PropertyMetadata(string.Empty, OnVrmPathChanged));

    public static readonly DependencyProperty CharacterConfigProperty =
        DependencyProperty.Register(nameof(CharacterConfig), typeof(CharacterConfig), typeof(Companion3D),
            new PropertyMetadata(null, OnCharacterConfigChanged));

    public EmotionState    Emotion         { get => (EmotionState)GetValue(EmotionProperty);    set => SetValue(EmotionProperty, value); }
    public string          CompanionName   { get => (string)GetValue(CompanionNameProperty);     set => SetValue(CompanionNameProperty, value); }
    public string          VrmPath         { get => (string)GetValue(VrmPathProperty);           set => SetValue(VrmPathProperty, value); }
    public CharacterConfig? CharacterConfig { get => (CharacterConfig?)GetValue(CharacterConfigProperty); set => SetValue(CharacterConfigProperty, value); }

    // ── Private ───────────────────────────────────────────────────────────
    UnityBridge?  _bridge;
    string?       _pendingVrm;
    EmotionState  _pendingEmotion = EmotionState.Idle;
    CancellationTokenSource _cts = new();

    public Companion3D()
    {
        InitializeComponent();
        Loaded           += OnLoaded;
        Unloaded         += OnUnloaded;
        DataContextChanged += OnDataContextChanged;
    }

    // ── Init ──────────────────────────────────────────────────────────────
    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Wait until HwndHost has created its container window
        await Task.Yield();

        var dpi = VisualTreeHelper.GetDpi(this);
        int w   = (int)(UnityHost.ActualWidth  * dpi.DpiScaleX);
        int h   = (int)(UnityHost.ActualHeight * dpi.DpiScaleY);

        _bridge                  = new UnityBridge();
        _bridge.Ready           += OnUnityReady;
        _bridge.MessageReceived += OnUnityMessage;
        _bridge.ProcessExited   += OnUnityExited;

        UnityHost.SizeChanged += OnHostSizeChanged;

        await LaunchUnityAsync(w, h);
    }

    void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _cts.Cancel();
        _bridge?.Dispose();
        _bridge = null;
    }

    async Task LaunchUnityAsync(int w, int h)
    {
        StatusLabel.Text = "Lade Unity...";
        try
        {
            await _bridge!.StartAsync(UnityHost.ContainerHandle, w, h, _cts.Token);
        }
        catch (FileNotFoundException)
        {
            StatusLabel.Text = "Unity Player nicht gefunden — build erforderlich";
        }
        catch (Exception ex)
        {
            StatusLabel.Text = $"Fehler: {ex.Message}";
        }
    }

    void OnUnityExited()
    {
        if (_cts.IsCancellationRequested) return;
        StatusLabel.Text = "⚠ Unity abgestürzt — hier klicken zum Neustart";
        StatusLabel.Cursor = System.Windows.Input.Cursors.Hand;
        StatusLabel.MouseLeftButtonDown += RestartUnity_Click;
    }

    async void RestartUnity_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        StatusLabel.MouseLeftButtonDown -= RestartUnity_Click;
        StatusLabel.Cursor              = null;

        _bridge?.Dispose();
        _bridge                  = new UnityBridge();
        _bridge.Ready           += OnUnityReady;
        _bridge.MessageReceived += OnUnityMessage;
        _bridge.ProcessExited   += OnUnityExited;

        var dpi = VisualTreeHelper.GetDpi(this);
        int w   = (int)(UnityHost.ActualWidth  * dpi.DpiScaleX);
        int h   = (int)(UnityHost.ActualHeight * dpi.DpiScaleY);
        await LaunchUnityAsync(w, h);
    }

    // ── Unity events ──────────────────────────────────────────────────────
    void OnUnityReady()
    {
        StatusLabel.Text = "Bereit";

        // Apply current character config
        if (CharacterConfig != null) SendConfig(CharacterConfig);

        // Load pending VRM — fall back to bundled yuki.vrm if none configured
        var vrmToLoad = _pendingVrm ?? FindBundledVrm();
        if (vrmToLoad != null) SendVrm(vrmToLoad);
        else                   SendEmotion(_pendingEmotion);

        // Restore persisted scene state (outfit + background) and custom poses
        if (DataContext is ViewModels.MainViewModel vm)
        {
            vm.RestoreScene();
            foreach (var poseJson in vm.PoseLib.GetAll())
                _bridge?.SendRaw(poseJson);
        }
    }

    void OnUnityMessage(string json)
    {
        // Fast path: substring check avoids full JSON parse for simple event dispatching
        if (json.Contains("\"vrmLoaded\"") && CharacterConfig != null)
            SendConfig(CharacterConfig);
    }

    // ── Size tracking ─────────────────────────────────────────────────────
    void OnHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        int w   = (int)(UnityHost.ActualWidth  * dpi.DpiScaleX);
        int h   = (int)(UnityHost.ActualHeight * dpi.DpiScaleY);
        _bridge?.Resize(w, h);
    }

    // ── ViewModel binding for show/hide Unity when switching tabs ─────────
    void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not MainViewModel vm) return;
        vm.PropertyChanged += (_, pe) =>
        {
            if (pe.PropertyName is nameof(MainViewModel.ShowCharacterEditor) or nameof(MainViewModel.ShowSettings))
                // Keep Unity visible when character editor is open (transparent left column shows Unity)
                _bridge?.SetVisible(!vm.ShowSettings);
        };
        vm.GestureRequested           += OnGestureRequested;
        vm.BackgroundChangeRequested  += OnBackgroundChangeRequested;
        vm.LearnPoseRequested         += OnLearnPoseRequested;
        vm.AppearanceChangeRequested  += OnAppearanceChangeRequested;
        vm.OutfitChangeRequested      += OnOutfitChangeRequested;
        vm.SceneRestoreRequested      += OnSceneRestoreRequested;
        vm.MorphChangeRequested       += OnMorphChangeRequested;
        vm.MotionRequested            += OnMotionRequested;
        vm.UnityCommandRequested      += OnUnityCommandRequested;
        vm.LightingChangeRequested    += preset => _bridge?.Send(new { cmd = "setLighting", preset });
        // Audio-driven lip sync: amplitude fires ~20x/sec from EdgeTTS NAudio metering
        vm.TtsAmplitude               += amp => _bridge?.SendLipSync(amp);
    }

    void OnUnityCommandRequested(object cmd)
        => _bridge?.Send(cmd);

    void OnGestureRequested(string gesture) =>
        _bridge?.Send(new { cmd = "gesture", name = gesture });

    void OnBackgroundChangeRequested(string type, string value)
    {
        // value may encode "@timeOfDay" suffix: "bedroom@sunset"
        string? timeOfDay = null;
        var atIdx = value.IndexOf('@');
        if (atIdx >= 0) { timeOfDay = value[(atIdx + 1)..]; value = value[..atIdx]; }
        _bridge?.Send(timeOfDay != null
            ? (object)new { cmd = "setBackground", type, value, timeOfDay }
            : (object)new { cmd = "setBackground", type, value });
    }

    void OnLearnPoseRequested(string rawJson) =>
        _bridge?.SendRaw(rawJson);

    void OnMorphChangeRequested(string morphJson) =>
        _bridge?.Send(new { cmd = "setBodyMorphs", morphs = morphJson });

    void OnMotionRequested(string poseJson) =>
        _bridge?.SendRaw(poseJson);

    void OnAppearanceChangeRequested(string morphsJson, string matsJson)
    {
        try
        {
            var morphs = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, float>>(morphsJson)
                         ?? new Dictionary<string, float>();
            var mats   = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, string>>(matsJson)
                         ?? new Dictionary<string, string>();
            _bridge?.Send(new { cmd = "loadConfig", morphs, materials = mats });
        }
        catch { }
    }

    void OnOutfitChangeRequested(string state)
    {
        _bridge?.Send(new { cmd = "setOutfit", outfit = state });
        Dispatcher.BeginInvoke(() => OutfitLabel.Text = OutfitEmoji(state));
    }

    void OnSceneRestoreRequested(string outfitState, string bgPreset, string morphsJson)
    {
        _bridge?.Send(new { cmd = "setOutfit", outfit = outfitState });
        _bridge?.Send(new { cmd = "setBackground", type  = "preset", value = bgPreset });
        try
        {
            var morphs = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, float>>(morphsJson)
                         ?? new Dictionary<string, float>();
            if (morphs.Count > 0)
                _bridge?.Send(new { cmd = "loadConfig", morphs, materials = new Dictionary<string, string>() });
        }
        catch { }
        Dispatcher.BeginInvoke(() => OutfitLabel.Text = OutfitEmoji(outfitState));
    }

    static string OutfitEmoji(string state) => state switch
    {
        "nude"       => "✨",
        "topless"    => "🔴",
        "lingerie"   => "🎀",
        "underwear"  => "🩲",
        "bikini"     => "👙",
        "casual"     => "👕",
        _            => "👗",
    };

    // Pre-built emotion string map — VRM expression names sent to Unity
    static readonly Dictionary<EmotionState, string> _emotionNames = new()
    {
        [EmotionState.Idle]      = "idle",
        [EmotionState.Talking]   = "talking",
        [EmotionState.Happy]     = "happy",
        [EmotionState.Sad]       = "sad",
        [EmotionState.Thinking]  = "thinking",
        [EmotionState.Surprised] = "surprised",
        [EmotionState.Angry]     = "angry",
        [EmotionState.Excited]   = "excited",   // excited → blends happy(0.7) + surprised(0.5) in Unity
    };

    // ── Send helpers ──────────────────────────────────────────────────────
    void SendEmotion(EmotionState emotion)
    {
        var name = _emotionNames.TryGetValue(emotion, out var n) ? n : "idle";
        _bridge?.Send(new { cmd = "setEmotion", emotion = name });
    }

    void SendVrm(string path) =>
        _bridge?.Send(new { cmd = "loadVrm", path });

    static string? FindBundledVrm()
    {
        var basePath = AppContext.BaseDirectory;
        // Check common bundled locations — shipped as Assets/yuki.vrm or beside the exe
        var candidates = new[]
        {
            Path.Combine(basePath, "Assets",  "yuki.vrm"),
            Path.Combine(basePath, "yuki.vrm"),
            Path.Combine(basePath, "UnityPlayer", "Assets", "yuki.vrm"),
        };
        return Array.Find(candidates, File.Exists);
    }

    void SendConfig(CharacterConfig cfg) =>
        _bridge?.Send(new { cmd = "loadConfig", morphs = cfg.Morphs, materials = cfg.Materials });

    // ── DP callbacks ──────────────────────────────────────────────────────
    static void OnEmotionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Companion3D c) return;
        var emotion = (EmotionState)e.NewValue;
        c._pendingEmotion = emotion;
        c.UpdateStatus(emotion);
        if (c._bridge?.IsReady == true) c.SendEmotion(emotion);
    }

    static void OnNameChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Companion3D c) c.NameLabel.Text = e.NewValue?.ToString() ?? "Yuki";
    }

    static void OnVrmPathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Companion3D c) return;
        var path = e.NewValue?.ToString() ?? string.Empty;
        c._pendingVrm = string.IsNullOrWhiteSpace(path) ? null : path;
        if (c._bridge?.IsReady == true && !string.IsNullOrWhiteSpace(path)) c.SendVrm(path);
    }

    static void OnCharacterConfigChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Companion3D c && e.NewValue is CharacterConfig cfg && c._bridge?.IsReady == true)
            c.SendConfig(cfg);
    }

    // ── Status ────────────────────────────────────────────────────────────
    void UpdateStatus(EmotionState emotion)
    {
        StatusLabel.Text = emotion switch
        {
            EmotionState.Idle      => "Bereit",
            EmotionState.Talking   => "Antwortet...",
            EmotionState.Happy     => "✨ Fröhlich",
            EmotionState.Thinking  => "💭 Überlegt...",
            EmotionState.Surprised => "😲 Überrascht",
            EmotionState.Sad       => "🥺 Nachdenklich",
            EmotionState.Angry     => "😤 Genervt",
            EmotionState.Excited   => "⚡ Aufgeregt",
            _ => "Bereit"
        };
        EmotionEmojiLabel.Text = emotion switch
        {
            EmotionState.Happy     => "✨",
            EmotionState.Thinking  => "💭",
            EmotionState.Talking   => "💬",
            EmotionState.Sad       => "🥺",
            EmotionState.Angry     => "😤",
            EmotionState.Excited   => "⚡",
            EmotionState.Surprised => "😲",
            _                      => ""
        };
    }

    // ── Buttons ───────────────────────────────────────────────────────────
    void ResetCamera_Click(object sender, RoutedEventArgs e) =>
        _bridge?.Send(new { cmd = "resetCamera" });

    void QuickPose_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string pose)
            _bridge?.Send(new { cmd = "gesture", name = pose });
    }

    void OutfitBtn_Click(object sender, RoutedEventArgs e)
    {
        OutfitPopup.IsOpen = !OutfitPopup.IsOpen;
    }

    void OutfitQuick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string state)
        {
            OutfitPopup.IsOpen = false;
            OnOutfitChangeRequested(state);
            // Also notify the VM if it's the DataContext
            if (DataContext is ViewModels.MainViewModel vm)
                vm.CurrentOutfitState = state;
        }
    }
}
