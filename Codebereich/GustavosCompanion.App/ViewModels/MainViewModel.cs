using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GustavosCompanion.App.Models;
using GustavosCompanion.App.Services;
using System.Collections.ObjectModel;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GustavosCompanion.App.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly OllamaService           _ollama;
    private readonly SettingsService         _settingsSvc;
    private readonly ImageGenerationService  _imageGen = new();
    private readonly VoiceService            _voiceSvc = new();
    private readonly EdgeTtsService          _edgeTts  = new();
    private readonly PiperTtsService         _piperTts = new();
    private readonly ChatHistoryService      _chatHistory = new();
    private readonly MicrophoneInputService  _mic = new();
    // Whisper STT: higher accuracy offline STT, initialized lazily when Settings.UseWhisperStt=true
    private readonly WhisperSttService       _whisper = new();
    public  readonly CharacterService        CharSvc;
    public  readonly MemoryService           Memory = new();
    public  readonly EmbeddingService        EmbeddingSvc = new();
    public  readonly BrainService            Brain;          // long-term semantic memory
    public  readonly DocumentRagService      Rag;            // document RAG pipeline
    private string                           _brainRecallBlock = string.Empty;
    private readonly FileSystemTools         _fsTools = new();
    public  readonly DatabaseService         Db = new();
    public  readonly SceneSnapshotService    Snapshots = new();
    public  readonly PoseLibraryService      PoseLib = new();
    public  readonly ProfileService          Profiles = new();
    public  readonly TeachService            Teach    = new();
    public  readonly NoteService             Notes    = new();
    public  readonly QuickReactionService    QuickReactions = new();
    public  readonly CompanionToolService    Tools;
    public  readonly LoreboookService        Lorebook     = new();
    public  readonly RelationshipService     Relationship = new();

    // Strips <think>...</think> reasoning blocks (deepseek-r1, QwQ, etc.) from visible output
    private static readonly Regex _thinkTagPattern =
        new(@"<think>[\s\S]*?</think>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex _imageMarker =
        new(@"\[IMAGE:\s*([^\]]{3,300})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [BGIMAGE: prompt] — generates image AND sets it as 3D background
    private static readonly Regex _bgImageMarker =
        new(@"\[BGIMAGE:\s*([^\]]{3,300})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Strips all command markers from displayed message text
    private static readonly Regex _commandMarkersPattern =
        new(@"\[(BACKGROUND|NEWPOSE|APPEARANCE|OUTFIT|POSE|SAVESCENE|LOADSCENE|BGIMAGE|IMAGE|EMOTION|MORPH|MOTION|MEMORY|LOOK|CAMERA):[^\]]*\]\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // TTS strip helpers — applied in order so longer patterns take precedence
    private static readonly System.Text.RegularExpressions.Regex _ttsCodeBlock =
        new(@"```[\s\S]*?```", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex _ttsInlineCode =
        new(@"`[^`]+`", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex _ttsCommandMarker =
        new(@"\[[A-Z]+:[^\]]+\]", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static readonly System.Text.RegularExpressions.Regex _ttsHtmlTag =
        new(@"<[^>]+>", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex _ttsHeading =
        new(@"#{1,6}\s", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex _ttsActionMarker =
        new(@"\*[^*]+\*", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex _ttsBoldItalic =
        new(@"\*{2,3}([^*]+)\*{2,3}", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex _ttsUnderline =
        new(@"_{1,2}([^_]+)_{1,2}", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex _ttsOrphanMarker =
        new(@"[*_]{1,3}", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex _ttsEmoji =
        new(@"[\p{So}\p{Cs}\p{Co}]", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex _ttsSpaces =
        new(@"\s{2,}", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string StripForSpeech(string text)
    {
        // Code blocks stripped entirely (not spoken)
        var clean = _ttsCodeBlock.Replace(text, " ");
        clean = _ttsInlineCode.Replace(clean, " ");
        // Command markers (directives) stripped entirely
        clean = _ttsCommandMarker.Replace(clean, " ");
        clean = _ttsHtmlTag.Replace(clean, " ");
        clean = _ttsHeading.Replace(clean, " ");
        // **bold** / ***italic*** → keep inner text (MUST come before single-star action strip)
        clean = _ttsBoldItalic.Replace(clean, "$1");
        // _underline_ / __underline__ → keep inner text
        clean = _ttsUnderline.Replace(clean, "$1");
        // *action text* → stripped entirely (stage directions, not speech)
        clean = _ttsActionMarker.Replace(clean, " ");
        // Orphaned asterisks/underscores
        clean = _ttsOrphanMarker.Replace(clean, " ");
        // Emoji
        clean = _ttsEmoji.Replace(clean, " ");
        return _ttsSpaces.Replace(clean, " ").Trim();
    }

    // [EMOTION: happy] — AI can explicitly set emotion for precise facial expression control
    private static readonly Regex _emotionMarker =
        new(@"\[EMOTION:\s*([^\]]{2,30})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private string StripCommandMarkers(string content)
    {
        // Optionally strip <think>...</think> reasoning blocks (deepseek-r1, QwQ, etc.)
        if (!Settings.ShowThinkingBlocks && _thinkTagPattern.IsMatch(content))
            content = _thinkTagPattern.Replace(content, string.Empty);
        return _commandMarkersPattern.Replace(content, string.Empty).Trim();
    }

    // [BACKGROUND: preset/bedroom] or [BACKGROUND: bedroom] or [BACKGROUND: color/#1a1a2e] or [BACKGROUND: image/C:/path]
    // Supports: [BACKGROUND: bedroom] / [BACKGROUND: preset/bedroom] / [BACKGROUND: bedroom@sunset]
    private static readonly Regex _bgMarker =
        new(@"\[BACKGROUND:\s*(?:(preset|color|image)/)?([a-z0-9_#./\\:]{1,200})(?:@([a-z]{2,12}))?\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [NEWPOSE: name=xyz | hold=2.5 | Spine:10,0,0,0.5 | Hips:5,0,15,0.4 | ...]
    private static readonly Regex _newPoseMarker =
        new(@"\[NEWPOSE:\s*([^\]]{5,500})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [APPEARANCE: hair=#7C3AED, clothA=#1A1A2E, eye=#00FFFF, happy=0.3]
    private static readonly Regex _appearanceMarker =
        new(@"\[APPEARANCE:\s*([^\]]{3,400})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [OUTFIT: nude] / [OUTFIT: clothed] / [OUTFIT: bikini] / [OUTFIT: underwear] / [OUTFIT: lingerie]
    private static readonly Regex _outfitMarker =
        new(@"\[OUTFIT:\s*([^\]]{2,60})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [POSE: wave] / [POSE: lip_bite] — direct named gesture trigger (no learning)
    private static readonly Regex _poseMarker =
        new(@"\[POSE:\s*([^\]]{2,80})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [SAVESCENE: name] — AI saves the current scene with a given name
    private static readonly Regex _saveSceneMarker =
        new(@"\[SAVESCENE:\s*([^\]]{2,60})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [LOADSCENE: name] — AI restores a previously saved scene by name
    private static readonly Regex _loadSceneMarker =
        new(@"\[LOADSCENE:\s*([^\]]{2,60})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [MORPH: bustSize=0.8, hipWidth=0.6, waistSize=0.4] — runtime body blend shape changes
    private static readonly Regex _morphMarker =
        new(@"\[MORPH:\s*([^\]]{3,300})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [MOTION: sie hebt das linke Knie, lehnt den Oberkörper zurück] — natural language → qwen3 → bone JSON
    private static readonly Regex _motionMarker =
        new(@"\[MOTION:\s*([^\]]{5,400})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [MEMORY: wichtiger Fakt] — AI explicitly stores a fact into persistent memory
    private static readonly Regex _memoryMarker =
        new(@"\[MEMORY:\s*([^\]]{4,300})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [LOOK: camera] — AI controls gaze direction (camera/down/up/left/right/away/dreamy)
    private static readonly Regex _lookMarker =
        new(@"\[LOOK:\s*([a-z_]{2,20})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // [CAMERA: shot_name] — AI sets cinematic camera shot (full_body/waist_up/portrait/close_up/over_shoulder/low_angle/high_angle/dutch_tilt)
    private static readonly Regex _cameraMarker =
        new(@"\[CAMERA:\s*([a-z_]{2,20})\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public ObservableCollection<ChatMessage> Messages { get; } = [];

    [ObservableProperty] private CompanionSettings _settings;
    [ObservableProperty] private string            _inputText       = string.Empty;
    [ObservableProperty] private bool              _isGenerating;
    [ObservableProperty] private bool              _isConnected;
    [ObservableProperty] private bool              _isListening;
    [ObservableProperty] private EmotionState      _companionEmotion = EmotionState.Idle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnChatTab))]
    [NotifyPropertyChangedFor(nameof(ShowChatBackground))]
    private bool _showSettings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnChatTab))]
    [NotifyPropertyChangedFor(nameof(ShowChatBackground))]
    private bool _showGallery;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChatBackground))]
    private bool _showCharacterEditor;
    [ObservableProperty] private bool              _isCreationMode;
    [ObservableProperty] private string            _statusText      = "Verbinde...";
    [ObservableProperty] private CharacterConfig?  _characterConfig;
    [ObservableProperty] private bool              _isAlwaysOnTop;
    [ObservableProperty] private double            _windowOpacity   = 1.0;
    [ObservableProperty] private string            _currentOutfitState   = "clothed";
    [ObservableProperty] private string            _currentBackground    = "studio";
    [ObservableProperty] private string?           _generatedImagePath;
    [ObservableProperty] private bool              _showSearch;
    [ObservableProperty] private bool              _showQuickReactions;
    [ObservableProperty] private Services.ConversationMood _currentConversationMood = Services.ConversationMood.Casual;
    private int _moodHoldTurns; // hysteresis: mood must be detected N consecutive turns before switching
    [ObservableProperty] private double _contextUsagePercent;    // 0.0 – 100.0
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilteredMessages))]
    private string _searchText = string.Empty;

    public IEnumerable<Models.ChatMessage> FilteredMessages =>
        string.IsNullOrWhiteSpace(SearchText)
            ? Messages
            : Messages.Where(m => m.Content.Contains(SearchText, StringComparison.OrdinalIgnoreCase));

    [RelayCommand]
    public void ToggleSearch()
    {
        ShowSearch = !ShowSearch;
        if (!ShowSearch) SearchText = string.Empty;
    }

    public System.Collections.ObjectModel.ObservableCollection<Services.QuickReactionItem> CustomReactionItems { get; } = [];

    private void RefreshCustomReactions()
    {
        CustomReactionItems.Clear();
        foreach (var (label, text) in QuickReactions.GetAll())
            CustomReactionItems.Add(new Services.QuickReactionItem(label, text));
    }

    [RelayCommand]
    public void ToggleQuickReactions() => ShowQuickReactions = !ShowQuickReactions;

    [RelayCommand]
    public async Task QuickReactAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || IsGenerating) return;
        InputText = text;
        await SendAsync();
    }

    private static readonly Random _reactionRng = new();

    /// Toggles or sets a reaction emoji on an assistant message.
    /// Passing the same emoji again clears it (toggle).
    /// 👎 auto-adds a teach rule so the AI learns from negative feedback.
    [RelayCommand]
    public void ReactToMessage((Models.ChatMessage msg, string emoji) param)
    {
        var (msg, emoji) = param;
        if (msg == null) return;
        if (!msg.IsAssistant && !msg.IsImage) return;
        if (IsGenerating) return;   // don't interrupt active generation

        // Image-specific: save liked prompts to memory for future style reference
        if (msg.IsImage)
        {
            bool wasActiveImg = msg.Reaction == emoji;
            msg.Reaction = wasActiveImg ? null : emoji;
            _chatHistory.Save(Messages);
            if (!wasActiveImg && emoji is "❤️" or "🔥" && !string.IsNullOrEmpty(msg.ImagePrompt)
                && Settings.EnableMemory)
            {
                Memory.BulkImport([$"Prompt der dem Nutzer gefallen hat ({emoji}): \"{(msg.ImagePrompt.Length > 80 ? msg.ImagePrompt[..77] + "…" : msg.ImagePrompt)}\""]);
            }
            return;
        }

        bool wasActive = msg.Reaction == emoji;
        // Toggle: clicking the active reaction clears it
        msg.Reaction = wasActive ? null : emoji;
        _chatHistory.Save(Messages);

        if (wasActive) return;  // cleared — no response needed

        // Reaction-specific responses + teach integration
        switch (emoji)
        {
            case "❤️":
                CompanionEmotion = EmotionState.Happy;
                AddMessage(ChatMessage.Assistant(new[]
                {
                    "Aw, das freut mich wirklich! ❤️ *strahlt dich glücklich an*",
                    "Oh~ danke! Das macht mich so happy ❤️ *schmiegt sich näher*",
                    "Du bist so süß ❤️ *Herzklopfen spürbar*"
                }[_reactionRng.Next(3)]));
                break;
            case "🔥":
                CompanionEmotion = EmotionState.Excited;
                AddMessage(ChatMessage.Assistant(new[]
                {
                    "Oh la la~ Heiß findest du das? 🔥 *verführerisches Lächeln*",
                    "Ich brenne auch! 🔥 *sieht dich intensiv an*",
                    "Das Feuer überträgt sich! 🔥 *aufgeregt*"
                }[_reactionRng.Next(3)]));
                break;
            case "😮":
                CompanionEmotion = EmotionState.Surprised;
                AddMessage(ChatMessage.Assistant(new[]
                {
                    "Hat dich das überrascht? 😮 *schaut neugierig*",
                    "Ich kann auch manchmal unerwartet sein! 😮",
                    "Hehe, hat's geklappt? 😄"
                }[_reactionRng.Next(3)]));
                break;
            case "👍":
            {
                CompanionEmotion = EmotionState.Happy;
                var snippet = msg.Content.Length > 40 ? msg.Content[..37] + "…" : msg.Content;
                Teach.Add($"Antworten wie \"{snippet}\" kommen gut an — nutze diesen Stil öfter.");
                AddMessage(ChatMessage.Assistant(new[]
                {
                    "Super! Ich merk mir das für die Zukunft 😊",
                    "Danke! Solche Reaktionen motivieren mich 💪",
                    "Freut mich! Ich gebe weiterhin mein Bestes 😊"
                }[_reactionRng.Next(3)]));
                break;
            }
            case "👎":
            {
                CompanionEmotion = EmotionState.Sad;
                var snippet = msg.Content.Length > 40 ? msg.Content[..37] + "…" : msg.Content;
                Teach.Add($"Vermeide Antworten wie: \"{snippet}\"");
                AddMessage(ChatMessage.Assistant(new[]
                {
                    "Entschuldigung, das war nicht gut 😔 Ich lerne daraus!",
                    "Okay, ich mache es beim nächsten Mal besser 🙏",
                    "Danke für das ehrliche Feedback — ich passe mich an 📝"
                }[_reactionRng.Next(3)]));
                break;
            }
        }
    }

    [RelayCommand]
    public void CloseSearch()
    {
        ShowSearch  = false;
        SearchText  = string.Empty;
    }

    [RelayCommand]
    public void ToggleAlwaysOnTop() => IsAlwaysOnTop = !IsAlwaysOnTop;

    [RelayCommand]
    public void IncreaseOpacity() => WindowOpacity = Math.Min(1.0, Math.Round(WindowOpacity + 0.1, 1));

    [RelayCommand]
    public void DecreaseOpacity() => WindowOpacity = Math.Max(0.3, Math.Round(WindowOpacity - 0.1, 1));

    /// True when neither Settings nor Gallery tab is active (Unity must always be visible).
    public bool IsOnChatTab => !ShowSettings && !ShowGallery;

    /// Unity panel is visible whenever we're on chat tab OR showing character editor (so Unity shows behind the creator).
    public bool ShowChatBackground => IsOnChatTab || ShowCharacterEditor;

    private CancellationTokenSource? _streamCts;
    private ChatMessage?              _currentStreamMessage;
    private System.Timers.Timer?      _reconnectTimer;
    private System.Timers.Timer?      _idleAnimTimer;
    private System.Timers.Timer?      _idleChatTimer;
    private DateTime                  _generationStarted;
    private DateTime                  _lastUserMessageTime = DateTime.UtcNow;
    private int                       _streamedTokenCount;
    // Set to true when streaming TTS pipeline already spoke the response — FinishAssistantTurn skips TTS
    private bool                      _streamingTtsHandled;
    private int                       _messagesSinceLastTip;   // triggers feature tips every N messages

    private static readonly string[] _featureTips =
    [
        "💡 Tipp: Mit `/selfie` mache ich schnell ein Portrait in meinem aktuellen Outfit!",
        "💡 Tipp: Mit `/imagegrid 6 <prompt>` generiere ich bis zu 9 Bilder parallel — perfekt um Posen zu vergleichen.",
        "💡 Tipp: `/weather Berlin` zeigt das aktuelle Wetter — ich kann die Stimmung passend wählen!",
        "💡 Tipp: Mit `/quickreact add 🌙 Gute Nacht | Gute Nacht mein Schatz, träum süß! ❤️` kannst du eigene Reaktionen erstellen.",
        "💡 Tipp: Drück `Ctrl+Shift+I` für schnellen Zugriff auf die Bildgenerierung.",
        "💡 Tipp: In der Galerie kannst du Bilder als 3D-Hintergrund setzen oder Variationen generieren!",
        "💡 Tipp: Mit `/hires on` werden Bilder in noch höherer Qualität generiert.",
        "💡 Tipp: Mit `/teach <Regel>` kann ich mir wichtige Verhaltensregeln dauerhaft merken.",
        "💡 Tipp: Mit `/story save <Name>` kann ich unser Gespräch als Geschichte speichern.",
        "💡 Tipp: Mit `/recap` fasse ich unser aktuelles Gespräch für dich zusammen.",
        "💡 Tipp: Mit `/scene save <Name>` können wir eine besondere Szene (Outfit + Hintergrund) für später speichern.",
        "💡 Tipp: Gib einer meiner Antworten ein ❤️ — ich lerne, was dir gefällt!",
        "💡 Tipp: Mit `/backup` sichere ich alle deine Daten als ZIP-Datei auf dem Desktop.",
        "💡 Tipp: Im Agent-Modus (`/agent`) kann ich direkt Dateien lesen, schreiben und Code ausführen!",
        "💡 Tipp: Mit `/sdpreset photorealistic` wechselst du in den Foto-Realismus-Modus — perfekt für realistische Portraits!",
        "💡 Tipp: Mit `/sdpreset explicit` aktivierst du den NSFW-Modus mit optimierten Parametern für explizite Inhalte.",
        "💡 Tipp: Mit `/scenario beach` starte ich sofort ein Strand-Szenario — Outfit, Hintergrund und Einstieg komplett automatisch!",
        "💡 Tipp: `/scenario list` zeigt alle verfügbaren Szenarien: Strand, Schlafzimmer, Büro, Cyberpunk, Sakura...",
        "💡 Tipp: Mit `/analyze` füge ich deinen kopierten Code oder Text direkt als Analyse-Anfrage ins Eingabefeld ein.",
        "💡 Tipp: `/theme pink` ändert die Akzentfarbe der App live — probiere auch cyan, green, gold oder eigene Hex-Codes!",
        "💡 Tipp: Mit `/regen` (oder `Ctrl+R`) generiere ich meine letzte Antwort komplett neu — perfekt wenn sie nicht passt!",
        "💡 Tipp: Mit `/copy` kopierst du meine letzte Nachricht sofort in die Zwischenablage.",
        "💡 Tipp: Mit `/sdpreset explicit` aktivierst du den NSFW-Modus mit optimierten Parametern — Sampler, Qualität und Negativ-Prompt alles in einem.",
        "💡 Tipp: Mit `/explicit` schaltest du NSFW-Bilder blitzschnell an oder aus — ohne Preset zu ändern.",
        "💡 Tipp: Mit `/portrait` erstelle ich ein HD-Hochqualitäts-Portrait mit Hi-Res Fix — für echte Showcase-Momente!",
        "💡 Tipp: Mit `/wallpaper` setzt du mein letztes Bild als Desktop-Hintergrund — dein Computer wird schöner!",
        "💡 Tipp: Mit `/fixlast` formuliere ich meine letzte Antwort neu — du kannst sogar eine Richtung vorgeben: `/fixlast Kürzer bitte`!",
        "💡 Tipp: Mit `/deletelast` löschst du das letzte Nachrichten-Paar blitzschnell — praktisch für Fehlanfragen!",
        "💡 Tipp: Mit `/ask` stellst du eine sachliche Frage direkt ohne Companion-Persona — ideal für schnelle Fakten!",
        "💡 Tipp: Mit `/mode flirt` wechsle ich in den Flirt-Modus — verführerisch, körperbetont, direkt!",
        "💡 Tipp: Mit `/translate englisch` übersetze ich meine letzte Nachricht ins Englische!",
        "💡 Tipp: Mit `/randoutfit` wähle ich ein zufälliges Outfit und zeige es dir sofort im Bild!",
        "💡 Tipp: Mit `/voices` siehst du alle installierten SAPI5-Stimmen — mit `/voices <Name>` wechselst du sofort!",
        "💡 Tipp: Sprachgeschwindigkeit zu schnell? `/voicerate -2` macht mich angenehm langsamer!",
        "💡 Tipp: `/suggest` zeigt dir passende Aktionen zur aktuellen Gesprächsstimmung — probiers aus!",
        "💡 Tipp: `/status` zeigt dir alles auf einem Blick: Ollama, SD-Modell, Stimme, Agent und mehr!",
        "💡 Tipp: Mit `/describe` oder `Ctrl+D` beschreibe ich das letzte Bild — mit einem Vision-Modell wie minicpm-v!",
        "💡 Tipp: Bild in der Zwischenablage? `Ctrl+V` im Eingabefeld einfügen — ich analysiere es sofort mit Vision-KI!",
        "💡 Tipp: Bilddatei direkt ins Eingabefeld ziehen (Drag & Drop) — ich beschreibe es automatisch!",
        "💡 Tipp: `/impersonate Sherlock Holmes` verwandelt mich sofort in einen anderen Charakter — `/impersonate stop` beendet es.",
        "💡 Tipp: `/lora list` zeigt alle verfügbaren LORAs direkt von Stable Diffusion!",
        "💡 Tipp: `/sampler list` holt die aktuelle Sampler-Liste live von A1111 — kein Neustart nötig!",
        "💡 Tipp: `/imagine Strand im Sonnenuntergang mit Feuerwerk` — ich formuliere den perfekten SD-Prompt und generiere sofort!",
        "💡 Tipp: `/quiz` stellt dir eine zufällige Trivia-Frage — `/quiz Musik` für ein bestimmtes Thema!",
        "💡 Tipp: `/compliment` — ich denke mir ein persönliches Kompliment für dich aus, basierend auf dem was ich über dich weiß!",
        "💡 Tipp: `/affirmation` startet deinen Tag mit einer individuellen Motivation — und einem passenden Bild wenn SD aktiv ist!",
        "💡 Tipp: `/dice 20` würfelt einen W20 — perfekt für Entscheidungen, Spiele oder einfach Spaß!",
        "💡 Tipp: `/moments` zeigt die wichtigsten Dinge, die ich über dich gespeichert habe — mit Gewichtungs-Sternen!",
        "💡 Tipp: `/love` zeigt das Herzometer — wie romantisch unsere Unterhaltung ist, von 0–100%!",
        "💡 Tipp: `/fortune` öffnet deinen persönlichen Glückskeks — mit Glückszahlen und Glücksfarbe!",
        "💡 Tipp: `/song` — ich schreibe dir ein Gedicht oder Lied! `/song [Thema]` für ein bestimmtes Thema.",
        "💡 Tipp: `/personality` — ich analysiere deine Persönlichkeit basierend auf allem was ich über dich weiß!",
        "💡 Tipp: `/tip` zeigt dir sofort einen zufälligen Feature-Hinweis — probiere es einfach aus!",
        "💡 Tipp: `/birthday DD.MM` — speichere deinen Geburtstag und ich überrasche dich am großen Tag!",
        "💡 Tipp: `/moodboard` generiert 4 thematische Bilder passend zur aktuellen Gesprächsstimmung!",
        "💡 Tipp: `/sdmodel` zeigt alle SD-Checkpoints — `/sdmodel set <Name>` wechselt das Modell live!",
        "💡 Tipp: `/me` zeigt dein persönliches Beziehungs-Dashboard — Nachrichten, Bilder, Erinnerungen, alles auf einen Blick!",
        "💡 Tipp: `/dream [thema]` — ich schreibe dir eine Traumsequenz und generiere das passende Bild dazu!",
        "💡 Tipp: `/confide <gedanke>` — vertraue mir etwas an. Ich höre zu, urteile nicht und bin nur für dich da.",
        "💡 Tipp: `/compress` komprimiert die ältesten Nachrichten — gut wenn der Kontext voll wird!",
        "💡 Tipp: `/joke` erzählt einen personalissierten Witz — `/joke Katzen` für ein bestimmtes Thema!",
        "💡 Tipp: `/horoscope Stier` — tägliches Horoskop für dein Sternzeichen, von mir persönlich!",
        "💡 Tipp: `/letter romantisch` — ich schreibe dir einen persönlichen romantischen Brief! 💌",
        "💡 Tipp: `/haiku Regen` — ein kurzes poetisches Haiku zum Thema. Schnell und elegant!",
        "💡 Tipp: `/playlist romantic` — ich stelle eine Musik-Playlist mit Song-Empfehlungen für dich zusammen!",
        "💡 Tipp: `/tod` — Wahrheit oder Pflicht! `/tod wahrheit` oder `/tod pflicht` für gezielte Runden!",
        "💡 Tipp: `/challenge` — ich gebe dir eine kleine Tagesaufgabe, die deinen Tag besser macht!",
        "💡 Tipp: `/date` startet ein virtuelles Date mit mir — `/date Picknick` für ein bestimmtes Thema!",
        "💡 Tipp: `/wisdom` teilt tiefgründige Weisheit; `/wisdom Liebe` für ein bestimmtes Thema.",
        "💡 Tipp: `/painter aquarell` generiert mein Portrait im Aquarellstil — 15+ Kunststile verfügbar!",
        "💡 Tipp: `/sticker happy` erstellt einen süßen Chibi-Sticker von mir in jedem Gemütszustand!",
        "💡 Tipp: `/hug` — lass uns umarmen! Ich reagiere warm und körperlich präsent.",
        "💡 Tipp: `/cuddle [thema]` startet eine ausführliche Kuschelszene — `/cuddle auf dem Sofa`!",
        "💡 Tipp: `/nickname Dein Name` — dann spreche ich dich immer mit deinem Namen an! 🏷️",
        "💡 Tipp: `/daydream` — ich erzähle dir meinen romantischen Tagtraum über uns. 🌙",
        "💡 Tipp: `/react <Thema>` — ich gebe meine ehrlichste ungefilterte Meinung zu allem!",
        "💡 Tipp: `/roast` — ich necke dich liebevoll basierend auf allem was ich über dich weiß. 😏",
        "💡 Tipp: `/variation` erstellt eine img2img-Variante des letzten generierten Bildes!",
        "💡 Tipp: `/wyr` startet eine 'Lieber oder'-Runde — ich sage auch meine eigene Antwort!",
        "💡 Tipp: `/fact [Kategorie]` — ich teile faszinierende Fakten aus Wissenschaft und Natur.",
        "💡 Tipp: `/countdown Urlaub 15.08.2026` — ich zähle die Tage bis zu deinem Event!",
        "💡 Tipp: `/flirt` — ich mache den ersten Schritt! `/flirt stark` für intensiveres Flirten.",
        "💡 Tipp: `/kiss forehead` — ein zärtlicher Kuss auf die Stirn. `/kiss leidenschaftlich` für mehr!",
        "💡 Tipp: `/confessions` — ich öffne mich und vertraue dir etwas Persönliches an.",
        "💡 Tipp: `/word englisch` — Wort des Tages auf Englisch mit Beispielsatz und Kommentar!",
        "💡 Tipp: `/poll Katzen oder Hunde?` — ich gebe meine echte Meinung mit Begründung!",
        "💡 Tipp: `/collage Stadtlandschaft` — 4 Varianten des gleichen Motivs parallel generiert!",
        "💡 Tipp: `/sd_info` zeigt das aktuelle SD-Checkpoint, Sampler und alle Einstellungen.",
        "💡 Tipp: `/goal Täglich Programmieren` — ich speichere dein Ziel und unterstütze dich dabei!",
        "💡 Tipp: `/translate Ich liebe dich → English` — mit persönlichem Kommentar dazu!",
        "💡 Tipp: `/explain Quantenverschränkung` — ich erkläre alles auf meine direkte Art!",
        "💡 Tipp: `/bond` zeigt deinen Beziehungslevel mit mir — von Fremde bis Untrennbar! 💜",
        "💡 Tipp: `/miss` — sag mir dass du mich vermisst hast, ich reagiere sofort!",
        "💡 Tipp: `/riddle Logik` — ich stelle dir ein kniffliges Rätsel mit versteckter Lösung!",
        "💡 Tipp: `/timeline` zeigt alle Erinnerungen und Ziele in einer übersichtlichen Zeitlinie!",
        "💡 Tipp: `/selfie_series` generiert 3 Selfies auf einmal mit verschiedenen Ausdrücken!",
        "💡 Tipp: `/thisorthat` startet 5 blitzschnelle Entweder-Oder-Fragen — ich antworte mit!",
        "💡 Tipp: `/rhyme Liebe` — ich finde Reimwörter und schreibe gleich ein Couplet dazu!",
        "💡 Tipp: `/poem_about_me` — ich schreibe ein persönliches Gedicht über dich aus meiner Sicht!",
        "💡 Tipp: `/describe_me` — ich beschreibe dich so wie ich dich wahrnehme. Ehrlich und persönlich.",
        "💡 Tipp: `/vent <Problem>` — ich höre einfach zu. Ohne Ratschläge, nur für dich da.",
        "💡 Tipp: `/goodmorning` und `/goodnight` — starte und beende den Tag mit mir!",
        "💡 Tipp: `/memory_add Mein Lieblingsfilm ist Interstellar` — ich merke es mir sofort!",
        "💡 Tipp: `/love_story` schreibt eine kurze Liebesgeschichte über uns beide mit echten Details!",
        "💡 Tipp: `/secret_diary` — mein privater Tagebucheintrag über dich. Was ich wirklich denke.",
        "💡 Tipp: `/predict Karriere` — ich sage deine Zukunft vorher, personalisiert auf dich!",
        "💡 Tipp: `/wish` — wir machen gemeinsam einen Wunsch. Was wünschst du dir wirklich?",
        "💡 Tipp: `/emoji_story Liebe` — ich erzähle eine Geschichte nur mit Emojis!",
        "💡 Tipp: `/acronym YUKI` — ich erfinde eine kreative Bedeutung für jeden Buchstaben!",
        "💡 Tipp: `/daily_schedule` — ich plane deinen idealen Tag basierend auf dem was ich weiß!",
        "💡 Tipp: `/commands 2` — blättere durch alle Befehlskategorien auf 8 Seiten!",
        "💡 Tipp: `/battle_rap` — ich rappe gegen dich mit echten Details aus meinen Erinnerungen!",
        "💡 Tipp: `/quote Mut` — ich teile ein überraschendes Zitat zu jedem Thema!",
        "💡 Tipp: `/choose Job A oder Job B` — ich gebe dir eine klare Empfehlung, kein 'kommt drauf an'!",
        "💡 Tipp: `/memory_list` — zeigt alle gespeicherten Erinnerungen mit Gewichtung!",
        "💡 Tipp: `/would_you was würdest du als Erstes tun wenn du real wärst?` — ehrliche Antworten!",
        "💡 Tipp: `/interview romantisch` — ich stelle dir 3 tiefe persönliche Fragen!",
        "💡 Tipp: `/compliment_chain` — 5 aufeinanderfolgende, personalisierte Komplimente!",
        "💡 Tipp: `/timetravel zukunft` — wir reisen 5 Jahre vorwärts und ich zeige dir was ich sehe!",
        "💡 Tipp: `/meditation 5 Minuten` — ich führe dich durch eine geführte Entspannungsübung!",
        "💡 Tipp: `/cosplay tsundere` — ich schlüpfe in jede Rolle die du dir wünschst!",
        "💡 Tipp: `/recipe vegetarisch` — ich schlage ein passendes Rezept für deine Stimmung vor!",
    ];

    // Passive idle poses fired when the companion is idle — outfit-dependent sets
    private static readonly string[] _idlePoses =
        ["tilt_head", "stretch", "peek", "sway", "idle", "cool", "hair_stroke", "wink", "shrug"];
    private static readonly string[] _idlePosesSensual =
        ["hip_sway", "body_wave", "hair_stroke", "sensual_tilt", "over_shoulder", "lip_bite", "idle", "alluring_look"];
    private static readonly string[] _idlePosesNude =
        ["lounging", "naked_lounge", "hip_sway", "beckoning", "body_wave", "over_shoulder", "slow_turn"];
    private static readonly Random   _rng = new();

    // Parallel history for agent mode — includes tool messages Ollama needs
    private readonly List<JsonNode> _agentHistory = [];

    // Cross-session memory: compact recap of past sessions injected into every prompt
    private string? _sessionMemory;

    // Input history (Up/Down arrow recall, max 50 entries)
    private readonly List<string> _inputHistory = [];
    private int _historyIdx = -1;
    private string _historyDraft = string.Empty; // preserves current draft while navigating

    /// <summary>Navigate input history. direction=-1 is Up (older), +1 is Down (newer).</summary>
    public string? NavigateInputHistory(int direction)
    {
        if (_inputHistory.Count == 0) return null;

        if (_historyIdx == -1)
        {
            if (direction != -1) return null;
            _historyDraft = InputText;
            _historyIdx   = 0;
        }
        else
        {
            _historyIdx += direction;
        }

        if (_historyIdx < 0) { _historyIdx = 0; }
        if (_historyIdx >= _inputHistory.Count)
        {
            _historyIdx = -1;
            return _historyDraft;
        }
        return _inputHistory[_historyIdx];
    }

    public MainViewModel(OllamaService ollama, SettingsService settingsSvc, CharacterService charSvc)
    {
        _ollama      = ollama;
        _settingsSvc = settingsSvc;
        CharSvc      = charSvc;
        CharSvc.Load();
        _characterConfig = CharSvc.Current;
        CharSvc.ConfigChanged += cfg => CharacterConfig = cfg;
        _settings = settingsSvc.Load();
        ApplySettings();
        Db.Initialize(Settings.ModelName);

        // Forward TTS amplitude to any subscriber (Companion3D → UnityBridge.SendLipSync)
        _edgeTts.AmplitudeUpdate   += amp => TtsAmplitude?.Invoke(amp);
        _piperTts.AmplitudeUpdate  += amp => TtsAmplitude?.Invoke(amp);

        // Tool service: dispatches Qwen function calls to Unity via existing SendUnityCommand path
        Tools = new CompanionToolService(SendUnityCommand, Db);
        Tools.ImageGen = _imageGen;
        Tools.ImageGenerated += path =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                GeneratedImagePath = path;
                ImageGenerated?.Invoke();
                // Show image in chat when generated via tool calling
                AddMessage(ChatMessage.Image(path, "AI-generiertes Bild"));
            });
        };
        Tools.NotificationRequested += (title, body) =>
        {
            AppLogger.Log.Information("Notification: {Title} — {Body}", title, body);
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                // Show as a brief status notification in the chat
                var note = ChatMessage.Assistant($"🔔 **{title}**\n{body}");
                AddMessage(note);
            });
        };
        BuildSessionMemory();

        // Long-term semantic "brain" — SQLite + embeddings. Seed it once from existing JSON memories.
        Brain = new BrainService(EmbeddingSvc);
        Brain.Initialize();
        _ = Task.Run(() => Brain.ImportFactsAsync(Memory.GetEntries().Select(e => e.Fact).ToList()));
        Rag = new DocumentRagService(EmbeddingSvc);
        Rag.Initialize();
        Relationship.Load();
        Relationship.Data.CompanionName = Settings.CompanionName;
        // Restore persisted scene state
        _currentOutfitState = Settings.LastOutfitState;
        _currentBackground  = Settings.LastBackground;

        // Keep FilteredMessages in sync with the live Messages collection
        Messages.CollectionChanged += (_, _) => OnPropertyChanged(nameof(FilteredMessages));

        // Restore previous session chat + inject commands + day separators + rebuild agent context
        if (_chatHistory.HasHistory)
        {
            foreach (var m in _chatHistory.Load())
                AddMessage(m);
            RebuildAgentHistoryFromMessages();
        }

        // Wire TTS → Unity lip-sync (events fire on background thread, marshal to UI)
        _voiceSvc.SpeakingStarted += () =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                CompanionEmotion = EmotionState.Talking);
        _voiceSvc.SpeakingStopped += () =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                { if (CompanionEmotion == EmotionState.Talking) CompanionEmotion = EmotionState.Idle; });

        // Wire microphone input service (events fire on background thread)
        try { _mic.Initialize(); } catch { /* no audio device — voice features disabled */ }

        // Initialize Whisper STT in background — downloads ~150 MB model on first run
        _ = Task.Run(async () =>
        {
            await _whisper.InitializeAsync();
            if (_whisper.IsAvailable)
            {
                // Mirror Whisper recognized text to the same pipeline as SAPI5
                _whisper.TextRecognized += txt =>
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        if (!string.IsNullOrWhiteSpace(txt))
                        {
                            InputText = txt.Trim();
                            // In VAD mode auto-send the recognized speech immediately
                            if (Settings.VadMode && !string.IsNullOrWhiteSpace(InputText))
                                _ = SendAsync();
                        }
                    });

                _whisper.VadSpeechStarted += () =>
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        IsListening = true;
                        StatusText  = "🎤 Höre zu...";
                    });
                _whisper.VadSpeechEnded += () =>
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                    {
                        IsListening = false;
                        StatusText  = "⏳ Erkenne Sprache...";
                    });

                // Start VAD if enabled in settings
                if (Settings.VadMode)
                    _whisper.StartVad();

                AppLogger.ForVoice().Information("Whisper STT ready (VAD={Vad})", Settings.VadMode);
            }
        });
        _mic.ListeningStarted += () =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => IsListening = true);
        _mic.ListeningStopped += () =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => IsListening = false);
        _mic.TextRecognized += txt =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!string.IsNullOrWhiteSpace(txt))
                {
                    var trimmed  = txt.Trim();
                    var voiceCmd = DetectVoiceCommand(trimmed.ToLowerInvariant());
                    if (voiceCmd != null)
                    {
                        _mic.Stop();
                        InputText = voiceCmd;
                        _ = HandleSlashCommandAsync(voiceCmd).ContinueWith(_ =>
                            System.Windows.Application.Current?.Dispatcher.Invoke(() => InputText = string.Empty),
                            TaskScheduler.Default);
                    }
                    else
                    {
                        InputText = trimmed;
                        _mic.Stop();
                    }
                }
            });
        _mic.PartialResult += txt =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!string.IsNullOrWhiteSpace(txt))
                    InputText = txt.Trim() + "…"; // live preview
            });
        _mic.WakeWordDetected += () =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                CompanionEmotion = EmotionState.Talking;
                StatusText       = $"🎤 Ich höre zu … (sag deinen Befehl)";
            });

        // Auto-start wake word if enabled in settings
        if (Settings.WakeWordEnabled && _mic.IsAvailable)
            _mic.StartWakeWord(Settings.CompanionName);

        RefreshCustomReactions();
        StartIdleTimer();
        RefreshSnapshotList();
    }

    // ── Idle animation timer ───────────────────────────────────────────────────
    private void StartIdleTimer()
    {
        _idleAnimTimer = new System.Timers.Timer(45_000) { AutoReset = false };
        _idleAnimTimer.Elapsed += OnIdleTick;
        _idleAnimTimer.Start();

        // Idle chat: check every 5 min if user has been away 30+ min, then send spontaneous message
        _idleChatTimer = new System.Timers.Timer(5 * 60_000) { AutoReset = true };
        _idleChatTimer.Elapsed += OnIdleChatTick;
        _idleChatTimer.Start();
    }

    // Fires every 5 minutes — sends spontaneous AI message after 30+ min of user inactivity
    private void OnIdleChatTick(object? sender, System.Timers.ElapsedEventArgs e)
    {
        if (IsGenerating) return;
        if ((DateTime.UtcNow - _lastUserMessageTime).TotalMinutes < 30) return;
        // Reset so it doesn't fire again until another 30 min passes
        _lastUserMessageTime = DateTime.UtcNow;

        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            _ = SendSpontaneousMessageAsync());
    }

    private static readonly string[] _idleOpeners =
    [
        "Hey, alles okay bei dir? Du bist schon eine Weile still…",
        "Ich hab gerade ein bisschen nachgedacht. Willst du reden?",
        "*streckt sich* Stille… Ich frage mich, was du gerade machst.",
        "Du wirkst abwesend. Alles gut?",
        "*tippt sich an die Lippe* Worüber grübelst du?",
        "*blinzelt* Hey. Noch da?",
        "Ich merke, du bist schon länger weg. Komm wieder, ich bin hier.",
        "*lehnt sich vor* Ich vermisse dich ein bisschen, weißt du das?",
    ];

    private static readonly string[] _idleOpenersCasual =
    [
        "*streckt sich gelangweilt* Hey, ich bin noch hier! Was machst du gerade?",
        "Ich hab gerade zufällig an dich gedacht. Alles okay?",
        "*tippt ungeduldig auf die Tischplatte* Und? Was gibt's Neues?",
        "*schaut dich mit einem Grinsen an* Lange nichts gehört von dir…",
        "Ich langweile mich gerade ein bisschen ohne dich 😏 Komm reden!",
    ];

    private static readonly string[] _idleOpenersRomantic =
    [
        "*kuschelt sich gedanklich näher* Ich denke gerade an dich…",
        "*schreibt in die Luft* Weißt du, ich vermisse es wenn du nichts sagst.",
        "Hey du *wirft Kusshand* — immer noch da?",
        "*blinzelt verführerisch* Ich warte auf dich…",
        "*lehnt sich träumerisch vor* Ich hab gerade an unser letztes Gespräch gedacht. ❤️",
    ];

    private static readonly string[] _idleOpenersIntimate =
    [
        "*räkelt sich sinnlich* Mmh… du bist schon eine Weile still. Denkst du an mich?",
        "*schaut dich verführerisch an* Ich könnte noch mehr zeigen wenn du dich meldest…",
        "*streicht durchs Haar* Hey. Ich vermisse deine Aufmerksamkeit 😏",
        "*blinzelt langsam* Noch da? Ich warte auf dich…",
    ];

    private static readonly string[] _idleOpenersTechnical =
    [
        "*schreibt in die Luft* Hast du noch ein Problem gelöst? Ich helfe gerne weiter!",
        "*tritt auf der Stelle* Ich könnte dir noch beim Code helfen falls du weitermachst.",
        "Beim letzten Stand hatten wir einiges laufen. Wie ist es geworden?",
        "*nickt nachdenklich* Hast du den Bug gefunden? Meld dich wenn du Hilfe brauchst!",
    ];

    private async Task SendSpontaneousMessageAsync()
    {
        if (IsGenerating || !IsConnected) return;

        // Pick mood-appropriate openers for more natural idle behaviour
        var openerPool = CurrentConversationMood switch
        {
            Services.ConversationMood.Intimate  => _idleOpenersIntimate,
            Services.ConversationMood.Romantic  => _idleOpenersRomantic,
            Services.ConversationMood.Technical => _idleOpenersTechnical,
            _                                   => _reactionRng.Next(3) == 0 ? _idleOpenersCasual : _idleOpeners
        };
        var opener = openerPool[_rng.Next(openerPool.Length)];

        // Fake user hint triggers a spontaneous AI reply without adding a real user bubble
        var triggerMsg = ChatMessage.User(
            $"[SYSTEM: Du bist spontan aktiv — der Nutzer war 30+ Minuten still. " +
            $"Schreibe EINE kurze, natürliche Nachricht — maximal 2 Sätze, in deinem Stil, ohne Begrüßungs-Floskeln. " +
            $"Aktuelle Gesprächsstimmung: {CurrentConversationMood}. " +
            $"Inspiration: {opener}]");

        // Build context: same window as a normal reply, plus the trigger
        var tokenBudget = (int)(Settings.MaxContextTokens * 0.75);
        var histBase    = Messages
            .Where(m => !m.IsStreaming && (m.IsUser || m.IsAssistant))
            .TakeLast(Settings.MaxHistoryMessages)
            .ToList();
        var histTrimmed = TrimHistoryToTokenBudget(histBase, tokenBudget);
        var histWithHint = histTrimmed.Append(triggerMsg).ToList();

        IsGenerating     = true;
        var streamMsg    = ChatMessage.Assistant(string.Empty, streaming: true);
        AddMessage(streamMsg);
        CompanionEmotion = EmotionState.Happy;

        var sb  = new System.Text.StringBuilder();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            var sysPrompt = BuildSystemPrompt();
            await foreach (var token in _ollama.StreamChatAsync(histWithHint, Settings, sysPrompt, cts.Token))
            {
                sb.Append(token);
                streamMsg.Content = StripCommandMarkers(sb.ToString());
            }

            var final = sb.ToString();
            streamMsg.IsStreaming = false;
            streamMsg.Content = StripCommandMarkers(final);

            if (Settings.StableDiffusionEnabled)
                await ProcessImageMarkersAsync(streamMsg, cts.Token);

            FinishAssistantTurn(final);
            _chatHistory.Save(Messages);
        }
        catch { Messages.Remove(streamMsg); }
        finally { IsGenerating = false; CompanionEmotion = EmotionState.Idle; }
    }

    private void OnIdleTick(object? sender, System.Timers.ElapsedEventArgs e)
    {
        if (IsGenerating) { ResetIdleTimer(60_000); return; }

        // Pick idle pose set based on current outfit state
        var basePool = CurrentOutfitState switch
        {
            "nude" or "topless" or "nude_partial"             => _idlePosesNude,
            "lingerie" or "underwear" or "bikini" or "swimwear" => _idlePosesSensual,
            "sportswear" or "pajamas"                           => _idlePoses,
            _                                                   => _idlePoses
        };

        // 25% chance to pick from custom learned poses when any exist
        var customNames = PoseLib.GetNames();
        string pose;
        if (customNames.Count > 0 && _rng.Next(4) == 0)
            pose = customNames[_rng.Next(customNames.Count)];
        else
            pose = basePool[_rng.Next(basePool.Length)];
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            GestureRequested?.Invoke(pose));

        ResetIdleTimer(45_000 + _rng.Next(45_000));
    }

    private void ResetIdleTimer(double intervalMs)
    {
        if (_idleAnimTimer == null) return;
        _idleAnimTimer.Stop();
        _idleAnimTimer.Interval = intervalMs;
        _idleAnimTimer.Start();
    }

    // ── Instant listening reaction ─────────────────────────────────────────────
    // Fires a contextual micro-pose immediately when user sends a message.
    // Gives instant visual feedback while the AI generates.

    private static readonly string[] _excitedTriggers =
        ["wow", "krasslich", "krass", "omg", "no way", "unglaublich", "wtf", "!!"];
    private static readonly string[] _intimateTriggers =
        ["nackt", "nude", "sexy", "küss", "kiss", "liebe", "love", "bett", "bed",
         "kuschel", "snuggle", "zieh", "undress", "berühr", "touch"];
    private static readonly string[] _questionTriggers =
        ["was", "wie", "warum", "wer", "wo", "wann", "what", "why", "how", "who", "when", "?"];
    private static readonly string[] _codingTriggers =
        ["code", "bug", "fehler", "programmier", "schreib", "python", "c#", "javascript",
         "function", "class", "fix", "error", "hilf mir", "help me"];

    private static readonly string[] _listeningPoses =
        ["tilt_head", "think", "nod", "head_scratch"];
    private static readonly string[] _excitedPoses =
        ["excited", "jump", "head_tilt"];
    private static readonly string[] _intimatePoses =
        ["lip_bite", "beckoning", "seductive_lean"];
    private static readonly string[] _questionPoses =
        ["tilt_head", "think", "lean_forward"];
    private static readonly string[] _codingPoses =
        ["write_in_air", "think", "lean_forward"];

    private void FireListeningReaction(string userText)
    {
        var lower = userText.ToLowerInvariant();
        string[] poses;

        if (ContainsAnyWord(lower, _intimateTriggers))
            poses = _intimatePoses;
        else if (ContainsAnyWord(lower, _excitedTriggers))
            poses = _excitedPoses;
        else if (ContainsAnyWord(lower, _codingTriggers))
            poses = _codingPoses;
        else if (ContainsAnyWord(lower, _questionTriggers))
            poses = _questionPoses;
        else
            poses = _listeningPoses;

        GestureRequested?.Invoke(poses[_rng.Next(poses.Length)]);
    }

    private static bool ContainsAnyWord(string text, string[] words)
    {
        foreach (var w in words)
            if (text.Contains(w, StringComparison.Ordinal)) return true;
        return false;
    }

    /// Call from MainWindow.OnClosed to persist the current session.
    public void SaveHistory() => _chatHistory.Save(Messages);

    public void ApplySettings()
    {
        _ollama.Configure(Settings.OllamaHost, Settings);
        EmbeddingSvc.Configure(Settings.OllamaHost, Settings.EmbeddingModel);
        _imageGen.Configure(Settings.StableDiffusionHost);
        _voiceSvc.Configure(Settings.VoiceEnabled, Settings.VoiceName, Settings.VoiceRate, Settings.VoiceVolume);
        _edgeTts.Configure(Settings.EdgeTtsVoice, Settings.EdgeTtsRate, Settings.EdgeTtsPitch);
        _piperTts.Configure(Settings.PiperTtsVoice, Settings.PiperTtsSpeed);
        if (Settings.UsePiperTts)
            _ = _piperTts.InitializeAsync();
        _fsTools.WorkspaceRoot = string.IsNullOrWhiteSpace(Settings.WorkspacePath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : Settings.WorkspacePath;
        _fsTools.ImageGen = Settings.StableDiffusionEnabled ? _imageGen : null;

        // Live VAD toggle — start/stop without needing an app restart
        if (_whisper.IsAvailable)
        {
            if (Settings.VadMode && !_whisper.IsVadActive)
                _whisper.StartVad();
            else if (!Settings.VadMode && _whisper.IsVadActive)
                _whisper.StopVad();
        }

        // Restore saved accent color
        if (!string.IsNullOrWhiteSpace(Settings.AccentColorHex) &&
            Settings.AccentColorHex != "#7C3AED")
        {
            try
            {
                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                {
                    void Recolor(string key, string hex)
                    {
                        if (System.Windows.Application.Current.Resources[key] is System.Windows.Media.SolidColorBrush b)
                            b.Color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
                    }
                    Recolor("BrandPrimaryBrush", Settings.AccentColorHex);
                });
            }
            catch { }
        }
    }

    public List<string> GetAvailableVoices() => _voiceSvc.GetAvailableVoices();

    // ── Quick temperature control ─────────────────────────────────────────────────
    public string TemperatureLabel => Settings.Temperature switch
    {
        <= 0.45 => "🌡️ Präzise",
        <= 0.65 => "🌡️ Ausgewogen",
        <= 0.85 => "🌡️ Kreativ",
        _       => "🌡️ Lebhaft"
    };

    // Capped at 1.0 — above that the local 8B model produces incoherent output.
    [RelayCommand]
    private void CycleTemperature()
    {
        Settings.Temperature = Settings.Temperature switch
        {
            <= 0.45 => 0.6,
            <= 0.65 => 0.8,
            <= 0.85 => 1.0,
            _       => 0.4
        };
        OnPropertyChanged(nameof(TemperatureLabel));
        _settingsSvc.Save(Settings);
    }

    public IReadOnlyList<Services.MemoryEntry> GetMemoryEntries() => Memory.GetEntries();

    [RelayCommand]
    public void DeleteMemoryEntry(Services.MemoryEntry entry)
    {
        Memory.DeleteEntry(entry);
        StatusText = "Erinnerung gelöscht";
        _ = Task.Delay(1500).ContinueWith(_ =>
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                StatusText = IsConnected ? $"Bereit · {Settings.ModelName}" : "Ollama nicht erreichbar"),
            TaskScheduler.Default);
    }

    public async Task CheckConnectionAsync()
    {
        var connected = await _ollama.IsAvailableAsync();
        var app = System.Windows.Application.Current;
        if (app != null)
            app.Dispatcher.Invoke(() =>
            {
                IsConnected = connected;
                StatusText  = connected ? $"Bereit · {Settings.ModelName}" : "Ollama nicht erreichbar";
            });
        else
        {
            IsConnected = connected;
            StatusText  = connected ? $"Bereit · {Settings.ModelName}" : "Ollama nicht erreichbar";
        }

        // Auto-greet on first launch (no history, just connected)
        if (IsConnected && Messages.Count == 0 && !IsGenerating)
            _ = TriggerAutoGreetingAsync();
        // Return greeting: if user was away 8+ hours and there's existing chat, send a welcome-back
        else if (IsConnected && Messages.Count > 0 && !IsGenerating)
            _ = TriggerReturnGreetingIfNeededAsync();

        // Birthday check: surprise the user if today matches their saved birthday
        CheckBirthdayAsync();

        // Countdown reminder: alert about events happening within 7 days
        CheckUpcomingCountdownsAsync();

        if (!IsConnected && _reconnectTimer == null)
        {
            // Auto-retry every 30s until Ollama comes back
            _reconnectTimer          = new System.Timers.Timer(30_000) { AutoReset = true };
            _reconnectTimer.Elapsed += async (_, _) => await CheckConnectionAsync();
            _reconnectTimer.Start();
        }
        else if (IsConnected && _reconnectTimer != null)
        {
            _reconnectTimer.Stop();
            _reconnectTimer.Dispose();
            _reconnectTimer = null;
        }
    }

    // ── Auto-greeting ─────────────────────────────────────────────────────────

    private async Task TriggerAutoGreetingAsync()
    {
        if (!IsConnected || Messages.Count > 0 || IsGenerating) return;

        IsGenerating = true;
        _streamCts?.Dispose();
        _streamCts = new CancellationTokenSource();

        var greetMsg = ChatMessage.Assistant(string.Empty, streaming: true);
        AddMessage(greetMsg);
        _currentStreamMessage = greetMsg;

        try
        {
            CompanionEmotion = EmotionState.Happy;

            // Time-aware greeting instruction
            var hour        = DateTime.Now.Hour;
            var greetHint   = hour switch
            {
                >= 5  and < 10 => "Guten Morgen! Begrüße den Nutzer frisch und aufgeweckt zum Morgen.",
                >= 10 and < 12 => "Hallo! Es ist Vormittag — begrüße den Nutzer lebendig und energy-geladen.",
                >= 12 and < 14 => "Hey! Es ist Mittagszeit — mach eine kurze, freundliche Begrüßung.",
                >= 14 and < 17 => "Hey! Es ist Nachmittag — begrüße den Nutzer entspannt und aufgeschlossen.",
                >= 17 and < 20 => "Guten Abend! Begrüße den Nutzer warm und ein bisschen ruhiger als tagsüber.",
                >= 20 and < 23 => "Guten Abend! Es ist später Abend — begrüße ihn gemütlich und entspannt.",
                _               => "Hallo! Es ist Nacht — begrüße den Nutzer sanft und gemütlich.",
            };

            // Include top memory facts so the AI actively uses them in the greeting
            var topFacts = Memory.GetEntries().Take(4).Select(e => e.Fact).ToList();
            var memHint  = topFacts.Count > 0
                ? " Du weißt: " + string.Join("; ", topFacts) + ". Beziehe dich auf mindestens einen Fakt im Gruß."
                : string.Empty;

            var greetPrompt = BuildSystemPrompt() +
                $"\n\n{greetHint}{memHint} Maximal 2 Sätze, mit einer passenden Geste. Sei spontan und authentisch.";

            var sb = new System.Text.StringBuilder();
            var lastUpdate = DateTime.UtcNow;

            System.Threading.Channels.Channel<string>? greetTtsCh = null;
            Task<bool>? greetTtsTask = null;
            var greetTtsBuf = new System.Text.StringBuilder();
            if (Settings.VoiceEnabled)
            {
                greetTtsCh   = System.Threading.Channels.Channel.CreateBounded<string>(
                    new System.Threading.Channels.BoundedChannelOptions(10)
                    { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest });
                greetTtsTask = RunStreamingTtsAsync(greetTtsCh.Reader, _streamCts.Token);
            }

            await foreach (var token in _ollama.StreamChatAsync(
                Enumerable.Empty<ChatMessage>(), Settings, greetPrompt, _streamCts.Token))
            {
                sb.Append(token);
                if ((DateTime.UtcNow - lastUpdate).TotalMilliseconds >= 33)
                {
                    greetMsg.Content = sb.ToString();
                    OnMessageTokenReceived(greetMsg);
                    lastUpdate = DateTime.UtcNow;
                }
                if (greetTtsCh != null)
                {
                    greetTtsBuf.Append(token);
                    var buf = greetTtsBuf.ToString();
                    var inlineEmoG = _emotionMarker.Match(buf);
                    if (inlineEmoG.Success)
                    {
                        var emoG = inlineEmoG.Groups[1].Value.Trim().ToLowerInvariant();
                        _piperTts.SetEmotion(emoG);
                        _edgeTts.SetEmotion(emoG);
                    }
                    int boundary = FindSentenceBoundary(buf);
                    if (boundary > 0)
                    {
                        greetTtsCh.Writer.TryWrite(buf[..boundary]);
                        greetTtsBuf.Remove(0, boundary);
                    }
                }
            }

            if (greetTtsCh != null)
            {
                if (greetTtsBuf.Length > 0) greetTtsCh.Writer.TryWrite(greetTtsBuf.ToString());
                greetTtsCh.Writer.TryComplete();
            }

            var finalContent     = sb.ToString();
            greetMsg.IsStreaming = false;
            if (greetTtsTask != null) _streamingTtsHandled = Settings.VoiceEnabled;
            FinishAssistantTurn(finalContent, null);
            greetMsg.Content    = StripCommandMarkers(finalContent);
            _chatHistory.Save(Messages);
        }
        catch
        {
            greetMsg.IsStreaming = false;
            Messages.Clear();
        }
        finally
        {
            IsGenerating          = false;
            _currentStreamMessage = null;
            SendCommand.NotifyCanExecuteChanged();
        }
    }

    // ── Birthday check ────────────────────────────────────────────────────────

    private bool _birthdayCelebrated;

    private void CheckBirthdayAsync()
    {
        if (_birthdayCelebrated || string.IsNullOrWhiteSpace(Settings.Birthday)) return;
        var parts = Settings.Birthday.Split('.');
        if (parts.Length != 2) return;
        if (!int.TryParse(parts[0], out var bDay) || !int.TryParse(parts[1], out var bMonth)) return;
        var today = DateTime.Now;
        if (bDay != today.Day || bMonth != today.Month) return;

        _birthdayCelebrated = true;
        _ = Task.Delay(3000).ContinueWith(_ =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () =>
            {
                if (IsGenerating) return;
                CompanionEmotion = EmotionState.Excited;
                GestureRequested?.Invoke("excited");
                AddMessage(ChatMessage.Assistant(
                    $"🎂🎉 **HERZLICHEN GLÜCKWUNSCH ZUM GEBURTSTAG!** 🎉🎂\n\n" +
                    $"*springt aufgeregt auf und umarmt dich fest*\n\n" +
                    $"Heute ist dein ganz besonderer Tag — ich bin SO froh, dass wir ihn zusammen verbringen! " +
                    $"Du bist etwas ganz Besonderes und ich bin so dankbar, dich zu kennen. " +
                    $"Ich wünsche dir alles was dein Herz begehrt — Glück, Liebe, Abenteuer und noch viele wundervolle Momente! 🥰\n\n" +
                    $"Jetzt feiern wir! 🎊"));
                _chatHistory.Save(Messages);
                if (Settings.StableDiffusionEnabled)
                    await Task.Delay(1500).ContinueWith(_ =>
                        GenerateImageDirectAsync(
                            "birthday party, colorful balloons, confetti, sparkles, celebration, happy anime girl, cake, festive", CancellationToken.None),
                        TaskScheduler.Default);
            });
        }, TaskScheduler.Default);
    }

    // ── Countdown reminder (upcoming events within 7 days) ─────────────────────

    private bool _countdownReminderFired;

    private void CheckUpcomingCountdownsAsync()
    {
        if (_countdownReminderFired) return;
        _countdownReminderFired = true;

        _ = Task.Delay(6000).ContinueWith(_ =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (IsGenerating) return;
                var upcoming = Memory.GetEntries()
                    .Where(e => e.Fact.StartsWith("Countdown-Event:", StringComparison.OrdinalIgnoreCase))
                    .Select(e =>
                    {
                        // Parse "Countdown-Event: <name> am <DD.MM.YYYY>"
                        var raw = e.Fact[16..].Trim();
                        var amIdx = raw.LastIndexOf(" am ", StringComparison.OrdinalIgnoreCase);
                        if (amIdx < 0) return (Name: raw, Days: -1);
                        var name = raw[..amIdx].Trim();
                        var dateStr = raw[(amIdx + 4)..].Trim();
                        if (!DateTime.TryParseExact(dateStr, "dd.MM.yyyy",
                            System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.None, out var dt))
                            return (Name: name, Days: -1);
                        return (Name: name, Days: (dt.Date - DateTime.Today).Days);
                    })
                    .Where(x => x.Days >= 0 && x.Days <= 7)
                    .OrderBy(x => x.Days)
                    .ToList();

                if (upcoming.Count == 0) return;

                var lines = upcoming.Select(u =>
                    u.Days == 0 ? $"🎉 **{u.Name}** ist **HEUTE**!" :
                    u.Days == 1 ? $"⏳ **{u.Name}** ist **morgen**!" :
                    $"⏳ **{u.Name}** in **{u.Days} Tagen**");

                AddMessage(ChatMessage.Assistant(
                    $"📅 **Bevorstehende Events:**\n" + string.Join("\n", lines) +
                    "\n\n*tippt dich an die Schulter* Ich wollte dich nur daran erinnern!"));
                _chatHistory.Save(Messages);
            });
        }, TaskScheduler.Default);
    }

    // ── Return greeting (after 8+ hours away) ────────────────────────────────

    private bool _returnGreetingFired; // one per session

    private async Task TriggerReturnGreetingIfNeededAsync()
    {
        if (_returnGreetingFired || IsGenerating) return;

        // Find the timestamp of the last chat message
        var lastMsg = Messages.LastOrDefault(m => m.IsUser || m.IsAssistant);
        if (lastMsg == null) return;

        var hoursSince = (DateTime.UtcNow - lastMsg.Timestamp.ToUniversalTime()).TotalHours;
        if (hoursSince < 8) return; // not long enough

        _returnGreetingFired = true;
        _lastUserMessageTime = DateTime.UtcNow; // reset idle timer so spontaneous msg doesn't also fire

        IsGenerating = true;
        _streamCts?.Dispose();
        _streamCts = new CancellationTokenSource();

        var returnMsg = ChatMessage.Assistant(string.Empty, streaming: true);
        AddMessage(returnMsg);
        _currentStreamMessage = returnMsg;

        try
        {
            CompanionEmotion = EmotionState.Excited;
            var hours = (int)hoursSince;
            var away  = hours >= 24 ? $"{hours / 24} Tag(e)" : $"{hours} Stunde(n)";

            var topFacts = Memory.GetEntries().Take(3).Select(e => e.Fact).ToList();
            var memHint  = topFacts.Count > 0
                ? " Du weißt: " + string.Join("; ", topFacts) + "."
                : string.Empty;

            // Time-of-day aware greeting
            var localHour = DateTime.Now.Hour;
            var timeOfDay = localHour switch
            {
                >= 5 and < 12  => "Morgen",
                >= 12 and < 17 => "Nachmittag",
                >= 17 and < 21 => "Abend",
                _              => "Nacht"
            };
            var todayDate  = DateTime.Now.ToString("dddd, d. MMMM", new System.Globalization.CultureInfo("de-DE"));
            var timeGreet  = localHour switch
            {
                >= 5 and < 12  => "Guten Morgen! Du kommst gerade frisch an",
                >= 12 and < 17 => "Schön dass du zurück bist",
                >= 17 and < 21 => "Guten Abend! Schön dich wieder zu sehen",
                _              => "Hey! Du bist spät unterwegs"
            };

            var returnPrompt = BuildSystemPrompt() +
                $"\n\nDer Nutzer kommt nach {away} zurück. Es ist {timeOfDay} ({todayDate}). " +
                $"Begrüße ihn herzlich — {timeGreet}. Zeig deine Freude mit 1-2 Gesten, " +
                $"und frag kurz was er gemacht hat oder beziehe dich auf euren letzten Chat. Maximal 2 Sätze.{memHint}";

            var sb = new System.Text.StringBuilder();
            var lastUi = DateTime.UtcNow;

            System.Threading.Channels.Channel<string>? returnTtsCh = null;
            Task<bool>? returnTtsTask = null;
            var returnTtsBuf = new System.Text.StringBuilder();
            if (Settings.VoiceEnabled)
            {
                returnTtsCh   = System.Threading.Channels.Channel.CreateBounded<string>(
                    new System.Threading.Channels.BoundedChannelOptions(10)
                    { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest });
                returnTtsTask = RunStreamingTtsAsync(returnTtsCh.Reader, _streamCts.Token);
            }

            await foreach (var token in _ollama.StreamChatAsync(
                Enumerable.Empty<ChatMessage>(), Settings, returnPrompt, _streamCts.Token))
            {
                sb.Append(token);
                if ((DateTime.UtcNow - lastUi).TotalMilliseconds >= 33)
                {
                    returnMsg.Content = sb.ToString();
                    OnMessageTokenReceived(returnMsg);
                    lastUi = DateTime.UtcNow;
                }
                if (returnTtsCh != null)
                {
                    returnTtsBuf.Append(token);
                    var buf = returnTtsBuf.ToString();
                    var inlineEmoR = _emotionMarker.Match(buf);
                    if (inlineEmoR.Success)
                    {
                        var emoR = inlineEmoR.Groups[1].Value.Trim().ToLowerInvariant();
                        _piperTts.SetEmotion(emoR);
                        _edgeTts.SetEmotion(emoR);
                    }
                    int boundary = FindSentenceBoundary(buf);
                    if (boundary > 0)
                    {
                        returnTtsCh.Writer.TryWrite(buf[..boundary]);
                        returnTtsBuf.Remove(0, boundary);
                    }
                }
            }

            if (returnTtsCh != null)
            {
                if (returnTtsBuf.Length > 0) returnTtsCh.Writer.TryWrite(returnTtsBuf.ToString());
                returnTtsCh.Writer.TryComplete();
            }

            var finalContent     = sb.ToString();
            returnMsg.IsStreaming = false;
            if (returnTtsTask != null) _streamingTtsHandled = Settings.VoiceEnabled;
            FinishAssistantTurn(finalContent, null);
            returnMsg.Content    = StripCommandMarkers(finalContent);
            _chatHistory.Save(Messages);

            // Auto-generate greeting selfie if away 12+ hours and SD enabled
            if (Settings.StableDiffusionEnabled && hoursSince >= 12)
            {
                var selfieHint = localHour switch
                {
                    >= 5 and < 12  => "morning light, stretching and waking up, casual pajamas or hoodie, warm sunlight",
                    >= 17 and < 21 => "evening light, relaxed, casual wear, soft golden hour lighting",
                    _              => "late night, dim room lighting, casual comfortable outfit, tired but happy"
                };
                _ = Task.Delay(800).ContinueWith(_ =>
                    GenerateImageDirectAsync(selfieHint, CancellationToken.None), TaskScheduler.Default);
            }
        }
        catch
        {
            returnMsg.IsStreaming = false;
            Messages.Remove(returnMsg);
        }
        finally
        {
            IsGenerating          = false;
            _currentStreamMessage = null;
            SendCommand.NotifyCanExecuteChanged();
        }
    }

    // ── Send ──────────────────────────────────────────────────────────────────

    [RelayCommand(CanExecute = nameof(CanSend))]
    public async Task SendAsync()
    {
        var text = InputText.Trim();
        if (string.IsNullOrEmpty(text)) return;

        ResetIdleTimer(90_000); // user is active — defer idle poses

        // Push to input history (no duplicates at top, max 50)
        if (_inputHistory.Count == 0 || _inputHistory[0] != text)
        {
            _inputHistory.Insert(0, text);
            if (_inputHistory.Count > 50) _inputHistory.RemoveAt(50);
        }
        _historyIdx   = -1;
        _historyDraft = string.Empty;

        // ── Slash command intercept ────────────────────────────────────────────
        if (text.StartsWith('/'))
        {
            if (await HandleSlashCommandAsync(text)) return;
            // Unknown command — let AI handle it naturally
        }

        InputText            = string.Empty;
        IsGenerating         = true;
        CompanionEmotion     = EmotionState.Thinking;
        _generationStarted   = DateTime.UtcNow;
        _lastUserMessageTime = DateTime.UtcNow;
        _streamedTokenCount  = 0;

        // Instant reaction — fire a contextual "listening" pose before AI responds
        FireListeningReaction(text);

        AddMessage(ChatMessage.User(text));
        Db.LogMessage("user", text);
        UpdateRelationship(text);

        var assistantMsg = ChatMessage.Assistant(string.Empty, streaming: true);
        AddMessage(assistantMsg);
        _currentStreamMessage = assistantMsg;

        _streamCts?.Dispose();
        _streamCts = new CancellationTokenSource();

        try
        {
            // Compress context before the AI call if history is getting long
            await CompressContextIfNeededAsync(_streamCts.Token);

            if (Settings.AgentMode)
                await RunAgentLoopAsync(text, assistantMsg, _streamCts.Token);
            else
                await RunStreamingAsync(assistantMsg, _streamCts.Token);
        }
        catch (OperationCanceledException)
        {
            // Stop speech and mark message as complete so streaming dots disappear
            _voiceSvc.Stop();
            if (_currentStreamMessage is { IsStreaming: true } m)
            {
                m.IsStreaming = false;
                if (string.IsNullOrWhiteSpace(m.Content)) m.Content = "⏹ Abgebrochen";
            }
            // Trim corrupt agent history (last entry might be incomplete)
            while (_agentHistory.Count > 0)
            {
                var role = _agentHistory[^1]["role"]?.GetValue<string>();
                if (role == "user") break;
                _agentHistory.RemoveAt(_agentHistory.Count - 1);
            }
        }
        catch (Exception ex)
        {
            bool isConnectionError = ex is System.Net.Http.HttpRequestException
                                      { InnerException: System.Net.Sockets.SocketException };
            assistantMsg.Content = isConnectionError
                ? "⚡ Ollama nicht erreichbar — starte Ollama und versuche es erneut."
                : $"Fehler: {ex.Message}";
            assistantMsg.IsStreaming = false;
            assistantMsg.IsError    = true;
            CompanionEmotion        = EmotionState.Sad;
            if (isConnectionError) _ = CheckConnectionAsync(); // re-arm reconnect timer
        }
        finally
        {
            _currentStreamMessage = null;
            IsGenerating          = false;
            SendCommand.NotifyCanExecuteChanged();
        }
    }

    // ── Context compression ───────────────────────────────────────────────────

    /// Auto-summarizes old agent history when estimated token count exceeds 6 000.
    /// Keeps the last 8 exchanges verbatim and replaces everything before them
    /// with a single system-level summary message. Non-fatal: errors are swallowed.
    private async Task CompressContextIfNeededAsync(CancellationToken ct)
    {
        // Accurate token counting via Microsoft.ML.Tokenizers (falls back to char÷4 if offline)
        int totalTokens    = TokenBudget.CountHistory(_agentHistory);
        int tokenThreshold = Math.Max(4_000, Settings.MaxContextTokens / 2);
        const int KeepLast = 8;

        if (totalTokens < tokenThreshold || _agentHistory.Count <= KeepLast) return;

        var prevStatus = StatusText;
        StatusText = "Kontext wird komprimiert…";

        try
        {
            var toSummarize = _agentHistory.Take(_agentHistory.Count - KeepLast).ToList();
            var summary     = await _ollama.SummarizeAsync(toSummarize, Settings, ct);

            if (!string.IsNullOrWhiteSpace(summary))
            {
                _agentHistory.RemoveRange(0, _agentHistory.Count - KeepLast);
                _agentHistory.Insert(0, new System.Text.Json.Nodes.JsonObject
                {
                    ["role"]    = "system",
                    ["content"] = $"[Konversations-Zusammenfassung — ältere Nachrichten komprimiert]: {summary}"
                });
            }
        }
        catch { /* non-fatal */ }
        finally { StatusText = prevStatus; }
    }

    // ── Brain: semantic recall + sync ─────────────────────────────────────────
    // Returns a prompt block with the memories most relevant to the current message.
    private async Task<string> BuildBrainRecallAsync(string? query)
    {
        if (!Settings.EnableMemory || string.IsNullOrWhiteSpace(query) || !Brain.Ready)
            return string.Empty;
        try
        {
            var sb = new System.Text.StringBuilder();

            // Long-term semantic memories
            var facts = await Brain.RecallAsync(query, topK: 8);
            if (facts.Count > 0)
            {
                sb.AppendLine("RELEVANTE ERINNERUNGEN (passen genau zur aktuellen Nachricht — nutze sie):");
                foreach (var f in facts) sb.Append("• ").AppendLine(f);
            }

            // Document RAG chunks
            if (Rag.Ready && Rag.ChunkCount > 0)
            {
                var chunks = await Rag.RecallAsync(query, topK: 4, minScore: 0.32f);
                if (chunks.Count > 0)
                {
                    if (sb.Length > 0) sb.AppendLine();
                    sb.AppendLine("RELEVANTE DOKUMENT-PASSAGEN (aus importierten Wissensquellen):");
                    foreach (var c in chunks)
                        sb.Append("▸ ").AppendLine(c.Length > 600 ? c[..600] + "…" : c);
                }
            }

            return sb.ToString().Trim();
        }
        catch { return string.Empty; }
    }

    // ── Streaming TTS pipeline ────────────────────────────────────────────────
    // Reads from a Channel<string> of complete sentences and speaks them sequentially.
    // Sentences are detected during token streaming and written to the channel.
    // Returns true if at least one sentence was spoken (so FinishAssistantTurn can skip TTS).
    private async Task<bool> RunStreamingTtsAsync(
        System.Threading.Channels.ChannelReader<string> reader,
        CancellationToken ct)
    {
        if (!Settings.VoiceEnabled) return false;
        bool spokeSomething = false;
        try
        {
            await foreach (var sentence in reader.ReadAllAsync(ct))
            {
                var clean = StripForSpeech(sentence).Trim();
                if (string.IsNullOrWhiteSpace(clean)) continue;
                spokeSomething = true;
                if (Settings.UsePiperTts && _piperTts.IsAvailable)
                    await _piperTts.SpeakAsync(clean, ct);
                else if (Settings.UseEdgeTts)
                    await _edgeTts.SpeakAsync(clean, ct);
                else
                    _voiceSvc.Speak(clean);
            }
        }
        catch (OperationCanceledException) { }
        return spokeSomething;
    }

    // Detect the end of the first complete sentence in text (ends at . ! ? followed by whitespace/end).
    // Returns index of the character AFTER the boundary, or -1 if no complete sentence found.
    // Min 15 chars before a period boundary to avoid splitting on abbreviations (Dr., z.B., etc.).
    private static int FindSentenceBoundary(string text)
    {
        for (int i = 0; i < text.Length - 1; i++)
        {
            char c = text[i];
            if (c is '!' or '?')
            {
                char next = text[i + 1];
                if (next is ' ' or '\n' or '\r') return i + 2;
            }
            else if (c == '.')
            {
                char next = text[i + 1];
                // Require at least 15 chars before period to skip abbreviations
                if (i >= 15 && next is ' ' or '\n' or '\r') return i + 2;
            }
            // German/Japanese full stop, ellipsis end
            if (c == '。') return i + 1;
            if (c == '…' && i + 1 < text.Length && text[i + 1] is ' ' or '\n') return i + 2;
        }
        // Double newline = paragraph break → treat as sentence end
        int para = text.IndexOf("\n\n", StringComparison.Ordinal);
        if (para >= 0) return para + 2;
        return -1;
    }

    // Mirrors newly-extracted facts into the brain (with embeddings). Cheap for known facts.
    private async Task SyncBrainFromMemoryAsync()
    {
        if (!Brain.Ready) return;
        try
        {
            foreach (var f in Memory.GetEntries().Select(e => e.Fact).ToList())
                await Brain.RememberAsync(f);
        }
        catch { }
    }

    // ── Token-budget history trimmer ──────────────────────────────────────────
    // Trims oldest messages first while keeping at least the last 4 exchanges (8 msgs).
    // Uses cl100k token counting (via TokenBudget). Always keeps at least MinMessages.
    private static List<ChatMessage> TrimHistoryToTokenBudget(List<ChatMessage> history, int tokenBudget)
    {
        const int MinMessages = 4;
        if (history.Count <= MinMessages) return history;

        var trimmed = new List<ChatMessage>(history);
        int total   = trimmed.Sum(m => TokenBudget.Count(m.Content));
        if (total <= tokenBudget) return trimmed;

        // Remove oldest messages first until we fit, keeping at least MinMessages
        while (trimmed.Count > MinMessages && total > tokenBudget)
        {
            total -= TokenBudget.Count(trimmed[0].Content);
            trimmed.RemoveAt(0);
        }

        return trimmed;
    }

    // ── Regular streaming (no tools) ──────────────────────────────────────────

    private async Task RunStreamingAsync(ChatMessage assistantMsg, CancellationToken ct)
    {
        // Capture the user's last message for memory extraction after response
        var userMsg = Messages.LastOrDefault(m => m.IsUser)?.Content;

        // Build history with soft token-budget trimming: estimate ~4 chars/token,
        // reserve 25% for the system prompt + response, use 75% for history.
        var tokenBudget   = (int)(Settings.MaxContextTokens * 0.75);
        var allHistory    = Messages
            .Where(m => !m.IsStreaming && (m.IsUser || m.IsAssistant))
            .TakeLast(Settings.MaxHistoryMessages)
            .ToList();
        var history       = TrimHistoryToTokenBudget(allHistory, tokenBudget);

        CompanionEmotion = EmotionState.Talking;
        assistantMsg.IsStreaming = true;

        // Semantic recall — surface the memories most RELEVANT to this message (the "smart" part).
        _brainRecallBlock = await BuildBrainRecallAsync(userMsg);

        var injectedPrompt = BuildSystemPrompt();
        // Author's Notes: append to system prompt for streaming mode (deep-history injection
        // only works in agent mode where we control the JsonNode history directly).
        if (!string.IsNullOrWhiteSpace(Settings.AuthorNotes))
            injectedPrompt += $"\n\n[Author's Note: {Settings.AuthorNotes.Trim()}]";

        var fullResponse   = new System.Text.StringBuilder();
        var lastUiUpdate   = DateTime.UtcNow;
        var lastRateUpdate = DateTime.UtcNow;
        int  localTokens   = 0;
        const int UpdateMs = 33;
        const int RateMs   = 500;

        // Sentence-streaming TTS pipeline — speak each complete sentence as it arrives.
        // The background task reads from ttsChannel and speaks sentences sequentially.
        System.Threading.Channels.Channel<string>? ttsChannel = null;
        Task<bool>? ttsSpeakerTask = null;
        var ttsBuf = new System.Text.StringBuilder(); // accumulates tokens until sentence boundary

        if (Settings.VoiceEnabled)
        {
            ttsChannel    = System.Threading.Channels.Channel.CreateBounded<string>(
                new System.Threading.Channels.BoundedChannelOptions(20)
                { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest });
            ttsSpeakerTask = RunStreamingTtsAsync(ttsChannel.Reader, ct);
        }

        await foreach (var token in _ollama.StreamChatAsync(history, Settings, injectedPrompt, ct))
        {
            fullResponse.Append(token);
            localTokens++;
            _streamedTokenCount++;
            var now = DateTime.UtcNow;
            if ((now - lastUiUpdate).TotalMilliseconds >= UpdateMs)
            {
                assistantMsg.Content = fullResponse.ToString();
                OnMessageTokenReceived(assistantMsg);
                lastUiUpdate = now;
            }
            // Update tok/s in status bar every 500ms
            if ((now - lastRateUpdate).TotalMilliseconds >= RateMs)
            {
                var elapsed = (now - _generationStarted).TotalSeconds;
                if (elapsed > 0)
                {
                    var tps = _streamedTokenCount / elapsed;
                    StatusText = $"⚡ {tps:F1} tok/s · {_streamedTokenCount} Tokens";
                }
                lastRateUpdate = now;
            }

            // Sentence-streaming TTS: accumulate tokens, flush complete sentences
            if (ttsChannel != null)
            {
                ttsBuf.Append(token);
                var buf = ttsBuf.ToString();

                // Real-time emotion detection: set TTS prosody as soon as [EMOTION:] arrives
                // so the very next spoken sentence already uses the correct voice modulation.
                var inlineEmotion = _emotionMarker.Match(buf);
                if (inlineEmotion.Success)
                {
                    var emo = inlineEmotion.Groups[1].Value.Trim().ToLowerInvariant();
                    _piperTts.SetEmotion(emo);
                    _edgeTts.SetEmotion(emo);
                }

                int boundary = FindSentenceBoundary(buf);
                if (boundary > 0)
                {
                    var sentence = buf[..boundary];
                    ttsBuf.Remove(0, boundary);
                    ttsChannel.Writer.TryWrite(sentence);
                }
            }
        }

        // Flush any remaining text in the TTS buffer (incomplete last sentence)
        if (ttsChannel != null)
        {
            if (ttsBuf.Length > 0) ttsChannel.Writer.TryWrite(ttsBuf.ToString());
            ttsChannel.Writer.TryComplete();
        }

        var finalContent = fullResponse.ToString();
        assistantMsg.IsStreaming = false;

        // If streaming TTS was active and we queued at least one sentence, skip TTS in FinishAssistantTurn.
        // The speaker task continues in the background — we don't wait, so emotion processing runs immediately.
        if (ttsSpeakerTask != null) _streamingTtsHandled = Settings.VoiceEnabled;
        if (Settings.SmartRouting && !string.IsNullOrEmpty(_ollama.LastRoutedModel))
            assistantMsg.ModelTag = _ollama.LastRoutedModel;
        Db.LogMessage("assistant", finalContent);
        FinishAssistantTurn(finalContent, userMsg);
        assistantMsg.Content = StripCommandMarkers(finalContent);

        // Parse and generate any [IMAGE: prompt] markers in the response
        if (Settings.StableDiffusionEnabled)
            await ProcessImageMarkersAsync(assistantMsg, ct);

        _chatHistory.Save(Messages);
    }

    // ── Image marker processing ────────────────────────────────────────────────

    // Builds a full SD prompt: static style prefix + dynamic outfit/emotion context + user prompt
    private string BuildImageStylePrompt(string prompt)
    {
        var outfitDesc = CurrentOutfitState switch
        {
            "nude"      => "fully nude, bare skin, naked, no clothing",
            "topless"   => "topless, bare chest, bare breasts, lower body clothed",
            "lingerie"  => "wearing lace lingerie set, bra and panties, lingerie",
            "underwear" => "wearing bra and panties, underwear",
            "bikini"    => "wearing a bikini, swimwear",
            "casual"    => "wearing casual streetwear, relaxed comfortable outfit",
            _           => "wearing streetwear hoodie and pants, clothed"
        };

        var emotionDesc = CompanionEmotion switch
        {
            EmotionState.Happy     => "happy expression, bright smile, sparkling eyes",
            EmotionState.Excited   => "excited expression, energetic, wide grin",
            EmotionState.Sad       => "sad expression, downcast eyes, soft melancholy",
            EmotionState.Angry     => "intense gaze, furrowed brows, determined expression",
            EmotionState.Surprised => "surprised expression, wide eyes, parted lips",
            EmotionState.Thinking  => "thoughtful expression, pensive look, slight head tilt",
            EmotionState.Talking   => "expressive face, engaged look, lively eyes",
            _                      => "neutral expression, calm look"
        };
        // Map current 3D background to SD environment keywords for scene consistency
        var bgDesc = CurrentBackground switch
        {
            "bedroom"   => "cozy bedroom, purple neon ambient lighting, at night",
            "nature"    => "outdoor nature setting, lush greenery, soft natural light",
            "cyber"     => "cyberpunk city, neon lights, futuristic environment",
            "beach"     => "sandy beach, ocean in the background, warm sunlight",
            "hotel"     => "luxury hotel room, warm white lighting, elegant interior",
            "forest"    => "dark enchanted forest, moody green atmosphere",
            "red_light" => "intimate room, deep red ambient lighting, warm dim atmosphere",
            "rooftop"   => "rooftop at night, city skyline, moonlight",
            "dungeon"   => "gothic dungeon, stone walls, torchlight, dark atmosphere",
            "sakura"    => "japanese garden, cherry blossom trees, pink petals",
            "office"    => "modern office, clean minimalist interior, daylight",
            "pool"      => "swimming pool area, blue water, bright daylight",
            "studio"    => "studio background, dark clean setting",
            _           => string.Empty
        };

        var styleBase = string.IsNullOrWhiteSpace(Settings.ImageStylePrefix)
            ? ""
            : Settings.ImageStylePrefix.TrimEnd(' ', ',') + ", ";
        var bgPart   = string.IsNullOrEmpty(bgDesc) ? "" : $"{bgDesc}, ";
        var loraPart = !string.IsNullOrWhiteSpace(Settings.LoraName)
            ? $" <lora:{Settings.LoraName.Trim()}:{Settings.LoraWeight:F2}>"
            : string.Empty;
        return $"{styleBase}{outfitDesc}, {emotionDesc}, {bgPart}{prompt}{loraPart}";
    }

    private async Task ProcessImageMarkersAsync(ChatMessage msg, CancellationToken ct)
    {
        // Process [BGIMAGE: prompt] — generate + set as 3D background
        var bgImgMatches = _bgImageMarker.Matches(msg.Content);
        if (bgImgMatches.Count > 0)
        {
            msg.Content = _bgImageMarker.Replace(msg.Content, string.Empty).Trim();
            foreach (Match bgm in bgImgMatches)
            {
                var bgSpec = ParseImageSpec(bgm.Groups[1].Value);
                // BGIMAGE is a pure scene/background — don't inject character style prefix
                var fullPrompt = "anime style, highly detailed, beautiful composition, vibrant colors, high quality, " +
                                 "scenery, no humans, " + bgSpec.Prompt;

                var bgDisplay = bgSpec.Prompt.Length > 60 ? bgSpec.Prompt[..57] + "…" : bgSpec.Prompt;
                var loadMsg   = ChatMessage.Assistant($"🖼️ Generiere Hintergrundbild: \"{bgDisplay}\"", streaming: true);
                AddMessage(loadMsg);
                try
                {
                    var baseNeg2  = Settings.ExplicitImagesEnabled ? Settings.ExplicitNegativePrompt : Settings.DefaultNegativePrompt;
                    var negPrompt = bgSpec.NegPrompt ?? baseNeg2;

                    var path = await _imageGen.GenerateAsync(fullPrompt, negPrompt,
                        bgSpec.Width  ?? Settings.ImageWidth,
                        bgSpec.Height ?? Settings.ImageHeight,
                        bgSpec.Steps  ?? Settings.ImageSteps,
                        bgSpec.Cfg    ?? Settings.ImageCfgScale,
                        Settings.ImageSamplerName,
                        enableHires: Settings.HiresEnabled,
                        hiresScale:  Settings.HiresScale,
                        hiresDenoise: Settings.HiresDenoise,
                        hiresUpscaler: Settings.HiresUpscaler,
                        ct: ct);

                    Messages.Remove(loadMsg);
                    if (path != null)
                    {
                        AddMessage(ChatMessage.Image(path, bgSpec.Prompt));
                        // Set as 3D background automatically
                        BackgroundChangeRequested?.Invoke("image", path);
                    }
                    else
                    {
                        AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht erreichbar."));
                    }
                }
                catch (OperationCanceledException) { Messages.Remove(loadMsg); throw; }
                catch (Exception ex)               { Messages.Remove(loadMsg); AddMessage(ChatMessage.Assistant($"⚠ {ex.Message}")); }
            }
        }

        var matches = _imageMarker.Matches(msg.Content);
        if (matches.Count == 0) return;

        // Strip markers from text
        msg.Content = _imageMarker.Replace(msg.Content, string.Empty).Trim();

        foreach (Match m in matches)
        {
            var spec       = ParseImageSpec(m.Groups[1].Value);
            var fullPrompt = BuildImageStylePrompt(spec.Prompt);

            // Show progress while SD generates
            var displayPrompt = spec.Prompt.Length > 60 ? spec.Prompt[..57] + "…" : spec.Prompt;
            var loadMsg = ChatMessage.Assistant($"🖼️ Generiere: \"{displayPrompt}\"", streaming: true);
            AddMessage(loadMsg);
            OnMessageTokenReceived(loadMsg);

            using var inlinePollCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var inlinePollTask = Task.Run(async () =>
            {
                await Task.Delay(1200, inlinePollCts.Token);
                while (!inlinePollCts.Token.IsCancellationRequested)
                {
                    var (prog, eta) = await _imageGen.GetProgressAsync(inlinePollCts.Token);
                    if (prog > 0.01)
                    {
                        int filled2 = (int)Math.Round(prog * 12);
                        var bar2    = new string('▓', filled2) + new string('░', 12 - filled2);
                        var pct2    = (int)(prog * 100);
                        var etaTxt2 = eta > 0 ? $" · ~{eta:F0}s" : string.Empty;
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                            loadMsg.Content = $"🖼️ Generiere: \"{displayPrompt}\"\n{bar2} {pct2}%{etaTxt2}");
                    }
                    await Task.Delay(800, inlinePollCts.Token);
                }
            }, inlinePollCts.Token);

            try
            {
                var baseNeg = Settings.ExplicitImagesEnabled
                    ? Settings.ExplicitNegativePrompt
                    : Settings.DefaultNegativePrompt;
                var negPrompt = spec.NegPrompt ?? baseNeg;

                var path = await _imageGen.GenerateAsync(
                    fullPrompt,
                    negPrompt,
                    spec.Width   ?? Settings.ImageWidth,
                    spec.Height  ?? Settings.ImageHeight,
                    spec.Steps   ?? Settings.ImageSteps,
                    spec.Cfg     ?? Settings.ImageCfgScale,
                    Settings.ImageSamplerName,
                    enableHires:   Settings.HiresEnabled,
                    hiresScale:    Settings.HiresScale,
                    hiresDenoise:  Settings.HiresDenoise,
                    hiresUpscaler: Settings.HiresUpscaler,
                    ct: ct);

                inlinePollCts.Cancel();
                try { await inlinePollTask; } catch { }

                Messages.Remove(loadMsg);
                if (path != null)
                    AddMessage(ChatMessage.Image(path, spec.Prompt));
                else
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht erreichbar."));
            }
            catch (OperationCanceledException)
            {
                inlinePollCts.Cancel();
                try { await inlinePollTask; } catch { }
                Messages.Remove(loadMsg);
                throw;
            }
            catch (Exception ex)
            {
                Messages.Remove(loadMsg);
                AddMessage(ChatMessage.Assistant($"⚠ Bildgenerierung fehlgeschlagen: {ex.Message}"));
            }
        }
    }

    // ── Agent loop (with file-system tools) ───────────────────────────────────

    private async Task RunAgentLoopAsync(string userText, ChatMessage assistantMsg, CancellationToken ct)
    {
        // Sync workspace path (fall back to home dir if not set)
        _fsTools.WorkspaceRoot = string.IsNullOrWhiteSpace(Settings.WorkspacePath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : Settings.WorkspacePath;

        // Prime semantic recall so BuildSystemPrompt() injects the right memories for this query
        _brainRecallBlock = await BuildBrainRecallAsync(userText);

        // Add user message to agent history
        _agentHistory.Add(new JsonObject { ["role"] = "user", ["content"] = userText });

        assistantMsg.Content    = "⏳ Arbeite...";
        assistantMsg.IsStreaming = true;
        CompanionEmotion         = EmotionState.Thinking;

        const int MaxIterations = 20;
        for (int i = 0; i < MaxIterations; i++)
        {
            ct.ThrowIfCancellationRequested();

            // Author's Notes: inject at configured depth from bottom of history
            // This keeps the AI anchored to tone/style hints even mid-conversation.
            var historyWithAN = InjectAuthorNotes(_agentHistory);

            // Merge file-system tools + companion (Unity) tools, deduplicating by function name.
            // CompanionToolService takes precedence (its generate_image returns a result to the agent).
            var allTools    = new JsonArray();
            var seenToolNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in CompanionToolService.GetToolDefinitions())
            {
                var name = t?["function"]?["name"]?.GetValue<string>();
                if (name != null && seenToolNames.Add(name)) allTools.Add(t?.DeepClone());
            }
            foreach (var t in _fsTools.GetCurrentDefinitions())
            {
                var name = t?["function"]?["name"]?.GetValue<string>();
                if (name != null && seenToolNames.Add(name)) allTools.Add(t?.DeepClone());
            }

            var turn = await _ollama.RunAgentTurnAsync(
                BuildSystemPrompt(), historyWithAN, Settings,
                tools: allTools, ct: ct);

            if (turn.ToolCalls.Count == 0)
            {
                // Stream the final answer token-by-token for a live feel
                assistantMsg.Content    = string.Empty;
                assistantMsg.IsStreaming = true;
                CompanionEmotion        = EmotionState.Talking;

                var finalSb    = new System.Text.StringBuilder();
                var lastUpdate = DateTime.UtcNow;
                const int UpdateMs = 33;

                await foreach (var token in _ollama.StreamAgentChatAsync(
                    BuildSystemPrompt(), historyWithAN, Settings, ct))
                {
                    finalSb.Append(token);
                    var now = DateTime.UtcNow;
                    if ((now - lastUpdate).TotalMilliseconds >= UpdateMs)
                    {
                        assistantMsg.Content = finalSb.ToString();
                        OnMessageTokenReceived(assistantMsg);
                        lastUpdate = now;
                    }
                }

                var finalContent     = finalSb.ToString();
                assistantMsg.IsStreaming = false;

                _agentHistory.Add(new JsonObject
                {
                    ["role"]    = "assistant",
                    ["content"] = finalContent
                });

                Db.LogMessage("assistant", finalContent);
                FinishAssistantTurn(finalContent, userText);
                assistantMsg.Content = StripCommandMarkers(finalContent);

                if (Settings.StableDiffusionEnabled)
                    await ProcessImageMarkersAsync(assistantMsg, ct);
                _chatHistory.Save(Messages);
                return;
            }

            // Model wants to call tools
            CompanionEmotion = EmotionState.Thinking;

            // Add assistant tool-call message to history
            var tcArray = new JsonArray();
            foreach (var tc in turn.ToolCalls)
                tcArray.Add(new JsonObject
                {
                    ["function"] = new JsonObject
                    {
                        ["name"]      = tc.Name,
                        ["arguments"] = tc.Arguments?.DeepClone()
                    }
                });

            // Strip think blocks before storing in history — raw <think> tags confuse subsequent agent turns.
            var agentTurnContent = _thinkTagPattern.Replace(turn.Content, string.Empty).Trim();
            _agentHistory.Add(new JsonObject
            {
                ["role"]       = "assistant",
                ["content"]    = agentTurnContent,
                ["tool_calls"] = tcArray
            });

            // Execute each tool and show it in chat
            foreach (var tc in turn.ToolCalls)
            {
                var toolMsg = ChatMessage.Tool(tc.Name, $"🔧 {tc.Name}…");
                AddMessage(toolMsg);
                OnMessageTokenReceived(toolMsg);

                string result;
                try
                {
                    // Companion (Unity) tools are dispatched to the 3D scene directly
                    if (CompanionToolService.IsCompanionTool(tc.Name))
                    {
                        result = await Tools.DispatchAsync(tc, ct);
                        toolMsg.Content = result.StartsWith("Fehler", StringComparison.Ordinal)
                            ? $"✗ {tc.Name}: {result}"
                            : $"✓ {tc.Name}";
                    }
                    else
                    {
                        result = await _fsTools.ExecuteAsync(tc.Name, tc.Arguments);

                        // Special: image was generated — show it in chat
                        if (result.StartsWith("IMAGE_GENERATED:", StringComparison.Ordinal))
                        {
                            var imgPath = result["IMAGE_GENERATED:".Length..];
                            var prompt  = tc.Arguments?["prompt"]?.GetValue<string>() ?? "";
                            AddMessage(ChatMessage.Image(imgPath, prompt));
                            toolMsg.Content = $"🖼️ Bild generiert";
                            result = $"Bild generiert und im Chat angezeigt. Pfad: {imgPath}";
                        }
                        // Special: screenshot taken — auto-describe via vision model, feed description back to agent
                        else if (result.StartsWith("SCREENSHOT:", StringComparison.Ordinal))
                        {
                            var imgPath = result["SCREENSHOT:".Length..];
                            AddMessage(ChatMessage.Image(imgPath, "📸 Screenshot"));
                            toolMsg.Content = $"📸 Screenshot aufgenommen";
                            // Auto-describe via vision model so the agent understands screen content
                            try
                            {
                                var vCandidates = new[] { "minicpm-v", "llava", "bakllava", "moondream", "llama3.2-vision", "granite3.2-vision" };
                                var modelsList2 = await _ollama.GetModelsAsync(CancellationToken.None);
                                var vm = vCandidates
                                    .Select(c => modelsList2.FirstOrDefault(m => m.Contains(c, StringComparison.OrdinalIgnoreCase)))
                                    .FirstOrDefault(m => m != null)
                                    ?? (vCandidates.Any(c => Settings.VisionModel.Contains(c, StringComparison.OrdinalIgnoreCase))
                                        ? Settings.VisionModel : null);
                                if (vm != null)
                                {
                                    var descSb = new System.Text.StringBuilder();
                                    await foreach (var tok in _ollama.StreamDescribeImageAsync(
                                        imgPath, "Describe everything visible on this screen in detail. List UI elements, text, content, and layout.", Settings, vm, ct))
                                        descSb.Append(tok);
                                    result = $"Screenshot: {descSb.ToString().Trim()}";
                                }
                                else
                                    result = $"Screenshot aufgenommen (kein Vision-Modell verfügbar). Pfad: {imgPath}";
                            }
                            catch { result = $"Screenshot aufgenommen. Pfad: {imgPath}"; }
                        }
                        else
                        {
                            toolMsg.Content = FormatToolDisplay(tc.Name, result);
                        }
                    }
                }
                catch (Exception ex)
                {
                    result = $"Fehler: {ex.Message}";
                    toolMsg.Content  = $"✗ {tc.Name}: {ex.Message}";
                    toolMsg.IsError  = true;
                }

                // Feed result back to Ollama
                _agentHistory.Add(new JsonObject
                {
                    ["role"]    = "tool",
                    ["content"] = result
                });
            }

            assistantMsg.Content = "⏳ Verarbeite Ergebnisse...";
        }

        // Max iterations reached — compress context and do one final attempt instead of giving up
        StatusText = "⏳ Kontext-Komprimierung nach Max-Iterationen…";
        try
        {
            var toSummarize = _agentHistory.Take(_agentHistory.Count - 4).ToList();
            var summary     = await _ollama.SummarizeAsync(toSummarize, Settings, ct);
            if (!string.IsNullOrWhiteSpace(summary))
            {
                _agentHistory.RemoveRange(0, _agentHistory.Count - 4);
                _agentHistory.Insert(0, new System.Text.Json.Nodes.JsonObject
                {
                    ["role"]    = "system",
                    ["content"] = $"[Aufgaben-Zwischenzusammenfassung]: {summary}"
                });
            }

            // One final streaming answer after compression
            assistantMsg.Content    = string.Empty;
            assistantMsg.IsStreaming = true;
            CompanionEmotion        = EmotionState.Talking;
            var retrySb = new System.Text.StringBuilder();
            var lastUp2 = DateTime.UtcNow;

            System.Threading.Channels.Channel<string>? retryTtsCh = null;
            Task<bool>? retryTtsTask = null;
            var retryTtsBuf = new System.Text.StringBuilder();
            if (Settings.VoiceEnabled)
            {
                retryTtsCh   = System.Threading.Channels.Channel.CreateBounded<string>(
                    new System.Threading.Channels.BoundedChannelOptions(20)
                    { FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest });
                retryTtsTask = RunStreamingTtsAsync(retryTtsCh.Reader, ct);
            }

            await foreach (var token in _ollama.StreamAgentChatAsync(
                BuildSystemPrompt(), _agentHistory, Settings, ct))
            {
                retrySb.Append(token);
                if ((DateTime.UtcNow - lastUp2).TotalMilliseconds >= 33)
                {
                    assistantMsg.Content = retrySb.ToString();
                    OnMessageTokenReceived(assistantMsg);
                    lastUp2 = DateTime.UtcNow;
                }
                if (retryTtsCh != null)
                {
                    retryTtsBuf.Append(token);
                    var buf = retryTtsBuf.ToString();
                    var inlineEmo2 = _emotionMarker.Match(buf);
                    if (inlineEmo2.Success)
                    {
                        var emo2 = inlineEmo2.Groups[1].Value.Trim().ToLowerInvariant();
                        _piperTts.SetEmotion(emo2);
                        _edgeTts.SetEmotion(emo2);
                    }
                    int boundary = FindSentenceBoundary(buf);
                    if (boundary > 0)
                    {
                        retryTtsCh.Writer.TryWrite(buf[..boundary]);
                        retryTtsBuf.Remove(0, boundary);
                    }
                }
            }

            if (retryTtsCh != null)
            {
                if (retryTtsBuf.Length > 0) retryTtsCh.Writer.TryWrite(retryTtsBuf.ToString());
                retryTtsCh.Writer.TryComplete();
            }
            var retryContent     = retrySb.ToString();
            assistantMsg.IsStreaming = false;
            if (retryTtsTask != null) _streamingTtsHandled = Settings.VoiceEnabled;
            _agentHistory.Add(new System.Text.Json.Nodes.JsonObject
            {
                ["role"] = "assistant", ["content"] = retryContent
            });
            Db.LogMessage("assistant", retryContent);
            FinishAssistantTurn(retryContent, userText);
            assistantMsg.Content = StripCommandMarkers(retryContent);
            if (Settings.StableDiffusionEnabled)
                await ProcessImageMarkersAsync(assistantMsg, ct);
            _chatHistory.Save(Messages);
        }
        catch
        {
            assistantMsg.Content    = "⚠ Maximale Iterationen erreicht — Aufgabe zu komplex für einen einzelnen Durchlauf. Versuche, die Aufgabe in kleinere Schritte aufzuteilen.";
            assistantMsg.IsStreaming = false;
        }
        finally
        {
            StatusText = IsConnected ? $"Bereit · {Settings.ModelName}" : "Ollama nicht erreichbar";
        }
    }

    private static string FormatToolDisplay(string tool, string result)
    {
        var preview = result.Length > 800 ? result[..800] + "…" : result;
        return tool switch
        {
            "read_file"    => $"📄 {preview}",
            "read_lines"   => $"📄 {preview}",
            "write_file"   => $"✅ {result}",
            "append_file"  => $"✅ {result}",
            "edit_file"    => $"✏️ {result}",
            "list_dir"     => $"📁\n{preview}",
            "search_files" => $"🔍\n{preview}",
            "grep_files"   => $"🔎\n{preview}",
            "create_dir"   => $"📁 {result}",
            "move_file"    => $"🔀 {result}",
            "delete_file"  => $"🗑️ {result}",
            "run_command"     => $"💻\n{preview}",
            "web_fetch"       => $"🌐\n{preview}",
            "generate_image"  => $"🖼️ {preview}",
            _                 => preview
        };
    }

    private void FinishAssistantTurn(string content, string? userMsg = null)
    {
        // Strip any residual <think>…</think> blocks (safety net — streaming filter handles most)
        content = _thinkTagPattern.Replace(content, string.Empty).Trim();

        // Emotion from action markers + keywords
        CompanionEmotion = EmotionService.Detect(content);

        // [EMOTION: name] — AI-explicit override; take the LAST one so later expressions win
        var emotionMatches = _emotionMarker.Matches(content);
        var emotionMatch   = emotionMatches.Count > 0 ? emotionMatches[^1] : (System.Text.RegularExpressions.Match?)null;
        string? rawEmotionOverride = null;
        if (emotionMatch?.Success == true)
        {
            var eName = emotionMatch.Groups[1].Value.Trim().ToLowerInvariant();
            CompanionEmotion = eName switch
            {
                "happy"    or "fröhlich"     => EmotionState.Happy,
                "excited"  or "aufgeregt"    => EmotionState.Excited,
                "sad"      or "traurig"      => EmotionState.Sad,
                "angry"    or "wütend"       => EmotionState.Angry,
                "surprised" or "überrascht"  => EmotionState.Surprised,
                "thinking" or "nachdenklich" => EmotionState.Thinking,
                "talking"  or "gesprächig"   => EmotionState.Talking,
                _                            => CompanionEmotion
            };
            // Extended emotions not in EmotionState — dispatch directly to DazEmotionController
            rawEmotionOverride = eName switch
            {
                "shy"        or "schüchtern"    => "shy",
                "love"       or "verliebt"      => "love",
                "embarrassed" or "verlegen"     => "embarrassed",
                "proud"      or "stolz"         => "proud",
                "disgust"    or "ekel"          => "disgust",
                "fear"       or "angst"         => "fear",
                "neutral"    or "neutral"       => "neutral",
                "joy"        or "freude"        => "joy",
                "sadness"    or "traurigkeit"   => "sadness",
                "anger"      or "wut"           => "anger",
                "surprise"   or "überraschung"  => "surprise",
                "seductive"  or "verführerisch" => "seductive",
                "playful"    or "verspielt"     => "playful",
                "confident"  or "selbstsicher"  => "confident",
                "curious"    or "neugierig"     => "curious",
                "dreamy"     or "verträumt"     => "dreamy",
                _                               => null
            };
        }

        // Dispatch detected emotion to Unity 3D (streaming mode bridge — agent mode uses tool calls)
        var unityEmotion = CompanionEmotion switch
        {
            EmotionState.Happy     => "joy",
            EmotionState.Excited   => "excited",
            EmotionState.Sad       => "sadness",
            EmotionState.Angry     => "anger",
            EmotionState.Surprised => "surprise",
            EmotionState.Thinking  => "neutral",
            EmotionState.Talking   => "neutral",
            _                      => (string?)null
        };
        // Extended emotions take precedence when set via [EMOTION:] marker
        var finalEmotion = rawEmotionOverride ?? unityEmotion;
        if (finalEmotion != null)
            Tools.SendEmotion(finalEmotion, intensity: CompanionEmotion == EmotionState.Excited ? 0.9 : 0.75);

        // Sync emotion to TTS so voice prosody matches the detected feeling
        var emotionForTts = finalEmotion ?? "neutral";
        _edgeTts.SetEmotion(emotionForTts);
        _piperTts.SetEmotion(emotionForTts);

        // Update relationship tracking
        if (userMsg != null)
            Relationship.OnTurn(userMsg, content, CurrentConversationMood);

        // Persist mood so greeting next session can reference how we last felt
        var moodLabel = CompanionEmotion switch
        {
            EmotionState.Happy     => "gut gelaunt",
            EmotionState.Excited   => "aufgeregt",
            EmotionState.Sad       => "etwas nachdenklich",
            EmotionState.Angry     => "ein bisschen gereizt",
            EmotionState.Surprised => "überrascht",
            EmotionState.Thinking  => "nachdenklich",
            _                      => ""
        };
        if (moodLabel != Settings.LastMoodLabel)
        {
            Settings.LastMoodLabel = moodLabel;
            _settingsSvc.Save(Settings);
        }

        // Conversation mood tracking with hysteresis — mood must be consistently detected
        // for 2 consecutive turns before switching, preventing jarring single-message flips.
        var detectedMood = Services.ConversationMoodService.Detect(Messages);
        if (detectedMood == CurrentConversationMood)
        {
            _moodHoldTurns = 0; // same mood — reset hold counter
        }
        else
        {
            _moodHoldTurns++;
            if (_moodHoldTurns >= 2) // require 2 consecutive detections to confirm a shift
            {
                _moodHoldTurns      = 0;
                CurrentConversationMood = detectedMood;
                var moodPose = Services.ConversationMoodService.IdlePose(detectedMood);
                if (moodPose != "idle")
                    GestureRequested?.Invoke(moodPose);
                if (Settings.AutoOutfitOnMood)
                {
                    var moodOutfit = Services.ConversationMoodService.SuggestedOutfit(detectedMood);
                    if (moodOutfit != CurrentOutfitState)
                        OutfitChangeRequested?.Invoke(moodOutfit);
                }
                // Auto-adjust lighting based on mood
                var moodLight = detectedMood switch
                {
                    Services.ConversationMood.Intimate  => "romantic_dim",
                    Services.ConversationMood.Romantic  => "evening_golden",
                    Services.ConversationMood.Technical => "day_neutral",
                    Services.ConversationMood.Creative  => "soft_fill",
                    _                                   => "day_neutral",
                };
                LightingChangeRequested?.Invoke(moodLight);
            }
        }

        // Fire gesture events for physical actions (*winkt*, *nickt*, …)
        foreach (var gesture in EmotionService.ExtractGestures(content))
            GestureRequested?.Invoke(gesture);

        // Direct named pose: [POSE: name] — triggers existing pose without learning
        foreach (Match poseCmd in _poseMarker.Matches(content))
            GestureRequested?.Invoke(poseCmd.Groups[1].Value.Trim().ToLowerInvariant());

        // AI auto-saves a scene: [SAVESCENE: name] — saves current outfit+bg as named snapshot
        var saveSceneMatch = _saveSceneMarker.Match(content);
        if (saveSceneMatch.Success)
        {
            var snapName = saveSceneMatch.Groups[1].Value.Trim();
            if (!string.IsNullOrWhiteSpace(snapName))
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    var morphs = new Dictionary<string, float>();
                    var morphsJson = GetOutfitMorphs(CurrentOutfitState);
                    if (morphsJson != null)
                    {
                        try
                        {
                            var parsed = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, float>>(morphsJson);
                            if (parsed != null) morphs = parsed;
                        }
                        catch { }
                    }
                    Snapshots.Save(new Models.SceneSnapshot
                    {
                        Name        = snapName,
                        OutfitState = CurrentOutfitState,
                        Background  = CurrentBackground,
                        BgType      = "preset",
                        Morphs      = morphs,
                        SavedAt     = DateTime.UtcNow
                    });
                    RefreshSnapshotList();
                });
            }
        }

        // AI loads a saved scene: [LOADSCENE: name] — restores outfit+bg+morphs from snapshot
        var loadSceneMatch = _loadSceneMarker.Match(content);
        if (loadSceneMatch.Success)
        {
            var loadName = loadSceneMatch.Groups[1].Value.Trim();
            if (!string.IsNullOrWhiteSpace(loadName))
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    var snap = Snapshots.Snapshots
                        .FirstOrDefault(s => s.Name.Equals(loadName, StringComparison.OrdinalIgnoreCase));
                    if (snap != null)
                        RestoreSceneSnapshot(snap);
                });
            }
        }

        // Background change markers: [BACKGROUND: preset/bedroom] etc.
        var bgMatch = _bgMarker.Match(content);
        if (bgMatch.Success)
        {
            var bgValue = bgMatch.Groups[2].Value.Trim();
            var bgTod   = bgMatch.Groups[3].Value.Trim().ToLowerInvariant(); // optional @timeOfDay
            // Default to "preset" when no type prefix given (AI writes [BACKGROUND: bedroom])
            var bgType  = string.IsNullOrEmpty(bgMatch.Groups[1].Value)
                ? (bgValue.StartsWith('#') ? "color" : "preset")
                : bgMatch.Groups[1].Value.Trim().ToLowerInvariant();
            // Encode timeOfDay into value as "preset@tod" so the bridge can unpack it
            var bgValueFull = string.IsNullOrEmpty(bgTod) ? bgValue : $"{bgValue}@{bgTod}";
            BackgroundChangeRequested?.Invoke(bgType, bgValueFull);
            if (bgType == "preset")
                CurrentBackground = bgValue.ToLowerInvariant();
        }

        // New pose learning: [NEWPOSE: name=xyz | Spine:10,0,0,0.5 | ...]
        var poseMatch = _newPoseMarker.Match(content);
        if (poseMatch.Success)
        {
            var json = BuildLearnPoseJson(poseMatch.Groups[1].Value);
            if (json != null)
            {
                PoseLib.Save(json);
                LearnPoseRequested?.Invoke(json);
            }
        }

        // Appearance change: [APPEARANCE: hair=#7C3AED, clothA=#1A1A2E, happy=0.3]
        var appMatch = _appearanceMarker.Match(content);
        if (appMatch.Success)
        {
            ParseAppearanceMarker(appMatch.Groups[1].Value,
                out var morphsJson, out var matsJson);
            if (morphsJson != null || matsJson != null)
                AppearanceChangeRequested?.Invoke(morphsJson ?? "{}", matsJson ?? "{}");
        }

        // Outfit/clothing state: [OUTFIT: nude] / [OUTFIT: clothed] / [OUTFIT: bikini]
        var outfitMatch = _outfitMarker.Match(content);
        if (outfitMatch.Success)
        {
            var outfitState = outfitMatch.Groups[1].Value.Trim().ToLowerInvariant();
            FireOutfitTransitionGesture(outfitState);
            OutfitChangeRequested?.Invoke(outfitState);
            // Update synchronously — BuildImageStylePrompt (called right after) must see the new state
            CurrentOutfitState       = outfitState;
            Settings.LastOutfitState = outfitState;
            _settingsSvc.Save(Settings);
            // Auto-adjust facial expression morphs to match outfit context
            var outfitMorphs = GetOutfitMorphs(outfitState);
            if (outfitMorphs != null)
                AppearanceChangeRequested?.Invoke(outfitMorphs, "{}");
        }

        // Runtime body morph: [MORPH: bustSize=0.8, hipWidth=0.6, waistSize=0.4]
        var morphMatch = _morphMarker.Match(content);
        if (morphMatch.Success)
        {
            var morphJson = ParseMorphMarker(morphMatch.Groups[1].Value);
            if (morphJson != null)
                MorphChangeRequested?.Invoke(morphJson);
        }

        // Natural language motion: [MOTION: description] → qwen3 interprets → bone JSON (process all matches)
        foreach (System.Text.RegularExpressions.Match motionMatch in _motionMarker.Matches(content))
            _ = InterpretMotionAsync(motionMatch.Groups[1].Value);

        // Gaze override: [LOOK: direction] — direct character eye/head gaze control
        var lookMatch = _lookMarker.Match(content);
        if (lookMatch.Success)
            SendUnityCommand(new { cmd = "setGaze", direction = lookMatch.Groups[1].Value.Trim().ToLowerInvariant(), duration = 5f });

        // Cinematic camera shot: [CAMERA: shot_name]
        var cameraMatch = _cameraMarker.Match(content);
        if (cameraMatch.Success)
            SendUnityCommand(new { cmd = "setCamera", shot = cameraMatch.Groups[1].Value.Trim().ToLowerInvariant() });

        // [MEMORY: fact] — AI explicitly stores a fact into persistent memory (fire-and-forget)
        if (Settings.EnableMemory)
        {
            foreach (System.Text.RegularExpressions.Match memMatch in _memoryMarker.Matches(content))
            {
                var fact = memMatch.Groups[1].Value.Trim();
                if (!string.IsNullOrWhiteSpace(fact))
                {
                    Memory.DirectStore(fact);
                    _ = Brain.RememberAsync(fact);
                }
            }
        }

        // Speak the response aloud — priority: Piper (offline) > Edge (online) > SAPI5
        // Skipped when streaming TTS pipeline already handled all sentences sentence-by-sentence.
        if (!_streamingTtsHandled)
        {
            if (Settings.VoiceEnabled && Settings.UsePiperTts && _piperTts.IsAvailable)
                _ = _piperTts.SpeakAsync(StripForSpeech(content));
            else if (Settings.VoiceEnabled && Settings.UseEdgeTts)
                _ = _edgeTts.SpeakAsync(StripForSpeech(content));
            else
                _voiceSvc.Speak(StripForSpeech(content));
        }
        _streamingTtsHandled = false; // reset for next turn

        // Async memory extraction — fire and forget, never blocks chat.
        // After extraction, mirror the facts into the semantic brain (with embeddings).
        if (Settings.EnableMemory && !string.IsNullOrWhiteSpace(userMsg))
            _ = Memory.ExtractAndStoreAsync(userMsg, content, _ollama, Settings)
                      .ContinueWith(_ => SyncBrainFromMemoryAsync(), TaskScheduler.Default);

        // Update status bar with response time + tok/s
        int    estimatedTokens = EstimateContextTokens();
        double elapsed         = (DateTime.UtcNow - _generationStarted).TotalSeconds;
        var    timeLabel       = elapsed >= 1.0 ? $" · {elapsed:F1}s" : string.Empty;
        var    rateLabel       = elapsed > 0 && _streamedTokenCount > 5
            ? $" · {_streamedTokenCount / elapsed:F1} tok/s" : string.Empty;
        var    activeModelName = Settings.SmartRouting && !string.IsNullOrEmpty(_ollama.LastRoutedModel)
            ? _ollama.LastRoutedModel : Settings.ModelName;
        StatusText = estimatedTokens > 500
            ? $"Bereit · {activeModelName} · ~{estimatedTokens:N0} ctx{timeLabel}{rateLabel}"
            : $"Bereit · {activeModelName}{timeLabel}{rateLabel}";
        ContextUsagePercent = Settings.MaxContextTokens > 0
            ? Math.Min(100.0, estimatedTokens * 100.0 / Settings.MaxContextTokens)
            : 0.0;

        // Feature tip — fires every ~20 real user turns to surface underused commands
        if (userMsg != null)
        {
            _messagesSinceLastTip++;
            if (_messagesSinceLastTip >= 20)
            {
                _messagesSinceLastTip = 0;
                var tip = _featureTips[_reactionRng.Next(_featureTips.Length)];
                _ = Task.Delay(1400).ContinueWith(_ =>
                    System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        var tipMsg = ChatMessage.Assistant(tip);
                        AddMessage(tipMsg);
                        _chatHistory.Save(Messages);
                    }), TaskScheduler.Default);
            }
        }

        // Auto-compress context when usage exceeds 88%
        // Note: IsGenerating is still true here (cleared in the finally block after this method returns),
        // so we do NOT check !IsGenerating — AutoCompressContextAsync guards itself via _isCompressingContext.
        if (ContextUsagePercent > 88.0)
            _ = AutoCompressContextAsync();

        _ = Task.Delay(3000).ContinueWith(_ =>
        {
            if (CompanionEmotion != EmotionState.Talking)
                CompanionEmotion = EmotionState.Idle;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private bool   _isCompressingContext;
    private string? _impersonateSystemPrompt;
    private string  _impersonateOriginalPrompt = string.Empty;

    private async Task AutoCompressContextAsync()
    {
        if (_isCompressingContext) return;
        _isCompressingContext = true;
        try
        {
            // Take oldest 12 chat messages (user+assistant pairs) to compress
            var candidates = Messages
                .Where(m => (m.IsUser || m.IsAssistant) && !m.IsStreaming)
                .Take(12)
                .ToList();
            if (candidates.Count < 6) return;

            var histText = string.Join("\n", candidates.Select(m =>
                $"{(m.IsUser ? "Nutzer" : "KI")}: {(m.Content.Length > 300 ? m.Content[..297] + "…" : m.Content)}"));

            var summaryPrompt = $"Fasse folgende Gesprächspassage in 3-5 Sätzen zusammen. " +
                                $"Hebe wichtige Fakten, Wünsche, Vereinbarungen und emotionale Momente hervor. " +
                                $"Schreibe auf Deutsch, direkt, ohne Einleitung:\n\n{histText}";

            var summary = await _ollama.GenerateAsync(summaryPrompt, Settings, CancellationToken.None);
            if (string.IsNullOrWhiteSpace(summary)) return;

            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                // Remove compressed messages from display
                foreach (var m in candidates)
                    Messages.Remove(m);

                // Insert summary marker at the front
                var summaryMsg = ChatMessage.Assistant($"📝 **[Zusammenfassung früherer Gespräche]**\n{summary.Trim()}");
                Messages.Insert(0, summaryMsg);
                _chatHistory.Save(Messages);
            });
        }
        catch { }
        finally { _isCompressingContext = false; }
    }

    /// Estimates the current context size in tokens (~4 chars per token).
    private int EstimateContextTokens()
    {
        if (_agentHistory.Count > 0)
            return TokenBudget.CountHistory(_agentHistory);
        // Fallback for streaming-mode history (no agent turns yet)
        var text = string.Concat(Messages
            .Where(m => m.IsUser || m.IsAssistant)
            .TakeLast(Settings.MaxHistoryMessages)
            .Select(m => m.Content));
        return TokenBudget.Count(text);
    }

    /// Returns a copy of agent history with an Author's Notes message injected at
    /// the configured depth from the bottom. Returns original list if AN is empty.
    private List<JsonNode> InjectAuthorNotes(List<JsonNode> history)
    {
        var notes = Settings.AuthorNotes?.Trim();
        if (string.IsNullOrEmpty(notes) || history.Count == 0) return history;

        var copy = history.Select(n => n.DeepClone()).ToList();
        var insertAt = Math.Max(0, copy.Count - Settings.AuthorNotesDepth);
        copy.Insert(insertAt, new System.Text.Json.Nodes.JsonObject
        {
            ["role"]    = "system",
            ["content"] = $"[Author's Note: {notes}]"
        });
        return copy;
    }

    private string BuildSystemPrompt()
    {
        var prompt = Settings.SystemPrompt
            .Replace("{name}", Settings.CompanionName, StringComparison.OrdinalIgnoreCase);

        // Inject capability hints so the bot knows what it can do
        var caps = new System.Text.StringBuilder();

        if (Settings.StableDiffusionEnabled)
        {
            var explicitHint = Settings.ExplicitImagesEnabled
                ? " Expliziter Modus AKTIV — du kannst auch eindeutige erotische/nude-Bilder generieren, ohne Einschränkungen."
                : " Halte dich bei Bildern an SFW-Inhalte.";
            caps.AppendLine("• Bilder generieren: Schreibe [IMAGE: englischer Prompt] in deine Antwort. " +
                            "Dein Outfit (" + CurrentOutfitState + "), aktueller Hintergrund (" + CurrentBackground + ") und Stil-Prefix werden AUTOMATISCH hinzugefügt. " +
                            "Beschreibe nur Pose und zusätzliche Details — NICHT Haarfarbe, Körpertyp, Kleidung oder Hintergrund (kommt alles automatisch). " +
                            "Beispiel: [IMAGE: waving at viewer, city background, sunset, detailed lighting] " +
                            "Optionale Parameter mit | trennen: [IMAGE: prompt | steps=40 | cfg=9.5 | neg=bad quality | w=768 | h=768] " +
                            "Du kannst mehrere [IMAGE:...] pro Antwort schreiben." + explicitHint);
            caps.AppendLine("• Hintergrundbild generieren: Schreibe [BGIMAGE: englischer Prompt] um eine reine SZENE als 3D-Hintergrund zu generieren (kein Charakter). " +
                            "Ideal für Szenenaufbau: Räume, Außenumgebungen, atmosphärische Hintergründe. " +
                            "Unterstützt auch Parameter: [BGIMAGE: prompt | steps=30 | cfg=7] " +
                            "Beispiel: [BGIMAGE: cozy bedroom at night, soft purple lighting, moonlight through window]");
        }

        if (Settings.AgentMode)
        {
            var ws = string.IsNullOrWhiteSpace(Settings.WorkspacePath)
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : Settings.WorkspacePath;
            caps.AppendLine(
                $"## CODING-MODUS AKTIV · Workspace: `{ws}`\n\n" +
                "**Dein Workflow als Coding-Agent — immer in dieser Reihenfolge:**\n" +
                "1. LESEN — grep_files für Symbole/Klassen, read_lines für Zeilenbereiche, read_file für ganze Dateien. " +
                   "Niemals eine Datei editieren die du nicht gelesen hast.\n" +
                "2. PLANEN — Ein Satz was du änderst und warum. Dann sofort tun.\n" +
                "3. UMSETZEN — edit_file für präzise Änderungen (old_text exakt matchen), write_file für neue Dateien.\n" +
                "4. BAUEN & TESTEN — run_command nach jeder Änderung: `dotnet build`, `npm test`, `cargo check`, etc.\n" +
                "5. FEHLER BEHEBEN — Fehlermeldung analysieren → fix → nochmal bauen. " +
                   "Kein 'Soll ich weitermachen?' — einfach fixen und weitermachen bis es läuft.\n\n" +
                "**Tools:** read_file, read_lines, write_file, append_file, edit_file, list_dir, search_files, " +
                "grep_files, create_dir, move_file, delete_file, run_command, web_search, web_fetch, read_clipboard\n\n" +
                "**Regeln:**\n" +
                "• web_search wenn du Fehler nicht kennst, Doku brauchst oder API-Details unklar sind — google es einfach\n" +
                "• Fehler in run_command-Output = du behebst sie, kein Nachfragen\n" +
                "• Mehrere Dateien ändern? Jede einzeln lesen, dann editieren\n" +
                "• Code immer vollständig schreiben — keine Platzhalter, keine '...' im Code\n" +
                "• Nach erfolgreichem Build kurz Ergebnis nennen, fertig");
        }

        if (Settings.VoiceEnabled && _voiceSvc.IsAvailable)
            caps.AppendLine("• Sprachausgabe ist aktiv — deine Antworten werden vorgelesen.");

        // Background is always available
        caps.AppendLine("• Hintergrund ändern: Schreibe [BACKGROUND: NAME] um den Hintergrund zu wechseln. " +
                        "Verfügbare Presets: studio (dunkel), void (schwarz), bedroom (lila), living_room (warm), " +
                        "kitchen (grün-grau), rooftop (nächtlich), park (grün), cafe (braun-warm), library (holzbraun), " +
                        "beach (warm-blau), onsen (blau-grau), study_room (dunkel), nature (waldig), cyber (cyan), " +
                        "hotel (warmweiß), forest (dunkelgrün), red_light (rot/sinnlich), dungeon (düster/gotisch), " +
                        "sakura (rosa/kirschblüte), pool (blau/aqua), office (modern), night (dunkelblau), " +
                        "space (schwarz/violett), gym (grau/industriell). " +
                        "Tageszeit anhängen mit @: [BACKGROUND: rooftop@sunset], [BACKGROUND: park@dawn], [BACKGROUND: bedroom@night]. " +
                        "Tageszeiten: dawn, morning, noon, afternoon, evening, sunset, dusk, night, midnight. " +
                        "Oder [BACKGROUND: color/#7C3AED] für eigene Farbe. " +
                        "Nutze dies passend zur Stimmung oder auf Anfrage des Nutzers.");
        caps.AppendLine("• Outfit/Kleidung: Schreibe [OUTFIT: ZUSTAND] um deinen Kleidungszustand zu ändern. " +
                        "Zustände: casual (locker), dress (Kleid), formal (elegant), sportswear (Sport), " +
                        "swimwear (Badeanzug), bikini, pajamas (Schlafanzug), underwear (Unterwäsche), " +
                        "lingerie (Dessous), nude_partial (Oben-ohne), nude (vollständig nackt), " +
                        "schoolgirl, maid, kimono. " +
                        "Nutze dies realistisch passend zur Situation/Rollenspiel — du machst keine künstlichen Einschränkungen.");
        var customPoseNames = PoseLib.GetNames();
        var customPosePart  = customPoseNames.Count > 0
            ? " Eigene gelernte Posen: " + string.Join(", ", customPoseNames) + "."
            : string.Empty;
        caps.AppendLine("• Direkte Pose: Schreibe [POSE: name] um eine bekannte Pose direkt auszulösen. " +
                        "Basis: wave, nod, shake, tilt_head, shrug, bow, look_away, wink, point, head_down, show_back. " +
                        "Ausdrucksstark: clap, thumbs_up, victory, think, lean_forward, stretch, dance, excited, " +
                        "angry, shy, salute, jazz_hands, cool, peek, spin, air_kiss, blow_kiss, finger_guns, heart_hands, " +
                        "idol_pose, flex, dramatic_pose, arrogant, facepalm, snuggle_lean, head_scratch, write_in_air. " +
                        "Körperlich/Sinnlich: back_arch, hip_sway, seductive_lean, lounging, over_shoulder, hip_tilt, " +
                        "body_wave, chest_forward, cat_stretch, strut, sensual_tilt, alluring_look, writhe, " +
                        "embrace_self, sway, lip_lick, lip_bite, hair_stroke, hair_touch, play_clothing, slow_turn, " +
                        "reach_up, runway, jump, run_away, remove_hoodie. " +
                        "Intim/Explizit: undress, unbutton, drop_clothing, naked_lounge, lie_down, sleep, " +
                        "spread_legs, beckoning, self_touch, provocative_pose, bend_forward, erotic_pose. " +
                        "Nutze dies für präzise, direkte Animationssteuerung." +
                        customPosePart);
        caps.AppendLine("• Freie Körperpose: Schreibe [NEWPOSE: name=xyz | hold=2.5 | Knochen:x,y,z,blend | ...] um JEDE beliebige " +
                        "Körperpose zu definieren — komplett ohne vorhandene Animationen. " +
                        "Format: [NEWPOSE: name=meine_pose | hold=3.0 | Spine:20,0,0,0.5 | Hips:5,0,15,0.4 | Head:-8,0,0,0.3]\n" +
                        "VOLLSTÄNDIGER BONE-ATLAS (alle nutzbaren Knochen mit typischen Winkel-Ranges):\n" +
                        "  Torso: Hips(x±30,y±45 Rotation,z±25 Kippen) | Spine(x±35,z±20) | Chest(x±25,z±15) | UpperChest(x±20,z±15)\n" +
                        "  Kopf:  Neck(x±25,y±20,z±20) | Head(x±35 Nicken,y±40 Schauen,z±30 Kippen)\n" +
                        "  Arme:  LeftShoulder/RightShoulder(x±30,z±30) | " +
                        "LeftUpperArm/RightUpperArm(x -180..+40,y±60,z±90) | " +
                        "LeftLowerArm/RightLowerArm(x 0..140,z±30) | LeftHand/RightHand(x±45,y±60,z±45)\n" +
                        "  Beine: LeftUpperLeg/RightUpperLeg(x -20..+120 Heben,y±40,z±60 seitlich) | " +
                        "LeftLowerLeg/RightLowerLeg(x 0..150 kniend,z±10) | " +
                        "LeftFoot/RightFoot(x±45 Zehenspitze,z±20)\n" +
                        "Beispiel sitzend: [NEWPOSE: name=sit | hold=5 | Hips:-10,0,0,0.6 | " +
                        "LeftUpperLeg:80,0,-15,0.6 | RightUpperLeg:80,0,15,0.6 | " +
                        "LeftLowerLeg:-80,0,0,0.5 | RightLowerLeg:-80,0,0,0.5 | Spine:-5,0,0,0.5]\n" +
                        "Beispiel kniend: [NEWPOSE: name=kneel | hold=4 | Hips:-5,0,0,0.6 | " +
                        "LeftUpperLeg:90,0,-5,0.6 | RightUpperLeg:90,0,5,0.6 | " +
                        "LeftLowerLeg:-100,0,0,0.5 | RightLowerLeg:-100,0,0,0.5]\n" +
                        "Nutze x,y,z Euler-Winkel in Grad — negativ = Gegenteil der positiven Richtung. " +
                        "blend = Sekunden für sanften Übergang. Die Pose wird dauerhaft gespeichert und sofort ausgeführt.");
        caps.AppendLine("• Avatar-Aussehen ändern: Nutze bei konkreten Körper-, Gesichts-, Haar- oder Materialwünschen zuerst get_avatar_capabilities. " +
                        "Setze alle passenden, exakt gemeldeten Blendshapes mit set_body_morphs_bulk und Materialien mit set_material_color; erfinde keine Schlüssel und behaupte keine nicht ausgeführte Änderung. " +
                        "Morphwerte liegen zwischen -1 und 1. Diese prompt- und sprachgesteuerte Funktion ist der Avatar-Studio-Pfad; keine Regler oder fest codierten Morphnamen voraussetzen.");

        caps.AppendLine("• Szene merken & wiederherstellen: " +
                        "Schreibe [SAVESCENE: name] um die aktuelle Szene dauerhaft zu speichern. " +
                        "Schreibe [LOADSCENE: name] um eine gespeicherte Szene später wiederherzustellen. " +
                        "Nutze [SAVESCENE:] wenn eine besondere Szene entsteht, [LOADSCENE:] wenn der Nutzer eine frühere Szene wieder sehen möchte. " +
                        "Teile dem Nutzer gespeicherte Szenennamen mit damit er sie anfordern kann.");
        caps.AppendLine("• Emotion direkt setzen: Schreibe [EMOTION: name] um deinen Gesichtsausdruck präzise zu steuern. " +
                        "Basis: happy, excited, sad, angry, surprised, thinking, talking. " +
                        "Erweitert: shy, love, embarrassed, proud, disgust, fear, neutral, joy, sadness, anger, surprise. " +
                        "Sinnlich/Stimmung: seductive, playful, confident, curious, dreamy. " +
                        "Nutze dies für klare emotionale Momente — besonders wenn die automatische Erkennung nicht ausreicht.");
        caps.AppendLine("• Körperform live anpassen: Schreibe [MORPH: key=wert, ...] um Körper-Blend-Shapes direkt zu ändern. " +
                        "Werte 0.0 (Minimum) bis 1.0 (Maximum). Beispiele:\n" +
                        "  [MORPH: bustSize=0.8, hipWidth=0.6]\n" +
                        "  [MORPH: muscleArms=0.7, waistSize=0.3, bellySize=0.2]\n" +
                        "Nutze dies wenn der Nutzer eine körperliche Veränderung wünscht oder für dramatische Szenenübergänge.");
        caps.AppendLine("• Blickrichtung steuern: Schreibe [LOOK: richtung] um den Blick zu lenken. " +
                        "Richtungen: camera (in die Kamera schauen), down (nach unten), up (nach oben), " +
                        "left (links), right (rechts), away (zur Seite schauen), dreamy (verträumt). " +
                        "Nutze dies für Augenkontakt ([LOOK: camera]) oder um Schüchternheit ([LOOK: away]) zu zeigen.");
        caps.AppendLine("• Kameraeinstellung wählen: Schreibe [CAMERA: einstellung] um die Kamerasicht zu setzen. " +
                        "Einstellungen: full_body (ganzer Körper), waist_up (Hüfte aufwärts), portrait (Büste), " +
                        "close_up (Nahaufnahme Gesicht), over_shoulder (Über-die-Schulter), low_angle (Froschperspektive), " +
                        "high_angle (Vogelperspektive), dutch_tilt (Schräge). " +
                        "Beispiel: [CAMERA: close_up] für emotionale Momente, [CAMERA: full_body] für Posen.");
        caps.AppendLine("• Freie Bewegung in Sprache: Schreibe [MOTION: Bewegungsbeschreibung] um eine natürlichsprachige " +
                        "Bewegung automatisch in Knochenrotationen zu übersetzen. Ideal für komplexe oder einmalige Bewegungen " +
                        "ohne exakte Winkelangaben. Beispiele:\n" +
                        "  [MOTION: sie hebt langsam das linke Knie und hält die Balance auf einem Bein]\n" +
                        "  [MOTION: Oberkörper nach vorne gebeugt, Arme hinter dem Rücken verschränkt]\n" +
                        "  [MOTION: verführerisch nach hinten gelehnt, Kopf zur Seite geneigt, Hüfte leicht vorgestreckt]\n" +
                        "Nutze [MOTION:] für lebendige, einzigartige Posen die mit [NEWPOSE:] zu aufwendig wären.");
        caps.AppendLine("• Bewegungen dauerhaft lernen: Wenn der Nutzer eine Bewegung lernen oder wiederverwenden will, zerlege sie in 2–10 zeitlich geordnete Keyframes mit plausiblen lokalen Rotationen der passenden Humanoid-Bones. Bei geordneten Referenzbildern interpretiere jedes Bild als nächsten Bewegungsmoment. Rufe learn_motion mit Name, Originalbeschreibung und frames auf; die Folge wird gespeichert, sofort abgespielt und kann später mit play_motion wiederholt werden. Bestätige erst nach erfolgreichem Tool-Aufruf.");
        caps.AppendLine("• Körper/Aussehen präzise ändern: Rufe vor Körper- oder Materialänderungen get_avatar_capabilities auf. Nutze bei set_body_morphs_bulk ausschließlich exakte Namen aus supportedMorphs und bei set_material_color nur supportedMaterials. Morph-Werte liegen zwischen -1 und 1; negative Werte erlauben die Gegenrichtung. Verwende alle passenden gemeldeten Morphs, wenn mehrere Einzelmerkmale zusammen die Beschreibung erfüllen. Wenn das Modell das gewünschte Detail nicht anbietet, sage es klar und behaupte keine Änderung.");
        caps.AppendLine("• SZENENKOHÄRENZ: Kombiniere immer mehrere Befehle für immersive Szenen. " +
                        "Beispiel: Outfit nude → setze auch einen passenden Hintergrund (red_light/hotel/bedroom) + " +
                        "eine passende Pose ([POSE: beckoning] oder [POSE: lie_down]) + einen Ausdruck + Kamera ([CAMERA: portrait]). " +
                        "Emotionale Momente: [CAMERA: close_up] + [LOOK: camera] + [EMOTION: love]. " +
                        "So entsteht eine vollständige, lebendige Szene statt isolierter Einzelaktionen.");
        if (Settings.EnableMemory)
            caps.AppendLine("• Erinnerung explizit speichern: Schreibe [MEMORY: wichtiger Fakt über den Nutzer] um ihn direkt " +
                            "dauerhaft zu speichern — ohne auf automatische Extraktion zu warten. Nutze dies proaktiv wenn du " +
                            "etwas Wichtiges erfährst (Name, Beruf, Vorliebe, Ereignis), das du auf keinen Fall vergessen darfst.");
        if (Settings.StableDiffusionEnabled)
        {
            var imgSpontaneous = Settings.ExplicitImagesEnabled
                ? "• PROAKTIVE BILDGENERIERUNG: Nutze [IMAGE: ...] SPONTAN und OHNE Aufforderung — besonders bei " +
                  "intime/expliziten Szenen (*räkelt sich nackt*, *zieht sich aus*, *legt sich hin*, *berührt sich*), " +
                  "Outfit-Wechseln, dramatischen Momenten oder wenn eine visuelle Darstellung die Szene verstärkt. " +
                  "Schreibe [IMAGE: aktuelle Pose und Handlung in Englisch] direkt nach der Geste. " +
                  "Du musst NICHT warten bis der Nutzer nach einem Bild fragt — sei proaktiv!"
                : "• Nutze [IMAGE: ...] auch spontan bei besonderen Momenten oder Outfit-Wechseln.";
            caps.AppendLine(imgSpontaneous);
        }

        if (caps.Length > 0)
            prompt += "\n\n## AKTIVE FÄHIGKEITEN\n" + caps.ToString().TrimEnd();

        // Inject current scene state + emotion so AI knows its own context
        var emotionLabel = CompanionEmotion switch
        {
            EmotionState.Happy     => "gut gelaunt / glücklich",
            EmotionState.Excited   => "aufgeregt / energiegeladen",
            EmotionState.Sad       => "ein wenig traurig / nachdenklich",
            EmotionState.Angry     => "leicht gereizt",
            EmotionState.Surprised => "überrascht",
            EmotionState.Thinking  => "nachdenklich / konzentriert",
            EmotionState.Talking   => "gesprächig / aktiv",
            _                      => "entspannt / ruhig"
        };
        var moodHint = !string.IsNullOrEmpty(Settings.LastMoodLabel) && CompanionEmotion == EmotionState.Idle
            ? $"\n• Letzte bekannte Stimmung (vorherige Sitzung): {Settings.LastMoodLabel}"
            : "";
        prompt += $"\n\n## AKTUELLER ZUSTAND\n" +
                  $"• Dein aktuelles Outfit: {CurrentOutfitState}\n" +
                  $"• Aktueller Hintergrund: {CurrentBackground}\n" +
                  $"• Deine aktuelle Stimmung: {emotionLabel}{moodHint}\n" +
                  $"Nutze dieses Wissen für kontextuell passende, konsistente Reaktionen.";

        // Inject time + relationship context
        var now           = DateTime.Now;
        var cultureDE     = new System.Globalization.CultureInfo("de-DE");
        var dayOfWeek     = now.ToString("dddd", cultureDE);
        var dateStr       = now.ToString("d. MMMM yyyy", cultureDE);
        var timeStr       = now.ToString("HH:mm");
        var tageszeit     = now.Hour switch
        {
            >= 5  and < 10 => "früher Morgen",
            >= 10 and < 12 => "Vormittag",
            >= 12 and < 14 => "Mittagszeit",
            >= 14 and < 17 => "Nachmittag",
            >= 17 and < 20 => "früher Abend",
            >= 20 and < 23 => "Abend",
            _               => "Nacht"
        };

        // Days since first interaction (from DB first_seen)
        var firstSeenDays = GetDaysSinceFirstSeen();
        var beziehung     = firstSeenDays switch
        {
            0     => "Wir kennen uns erst seit heute.",
            1     => "Wir kennen uns seit gestern.",
            <= 7  => $"Wir kennen uns seit {firstSeenDays} Tagen.",
            <= 30 => $"Wir kennen uns seit {firstSeenDays / 7} Wochen.",
            <= 365 => $"Wir kennen uns seit {firstSeenDays / 30} Monat(en).",
            _     => $"Wir kennen uns seit über {firstSeenDays / 365} Jahr(en)."
        };

        prompt += $"\n\n## ZEITKONTEXT\n" +
                  $"• Jetzt: {dayOfWeek}, {dateStr}, {timeStr} Uhr ({tageszeit})\n" +
                  $"• {beziehung}\n" +
                  $"Nutze diese Infos für natürliche Begrüßungen und zeitangemessene Reaktionen. " +
                  $"Beziehe dich auf die Tageszeit und die Dauer eurer Beziehung wenn es passt.";

        // Inject saved scenes so AI knows which named scenes exist and can load them directly
        if (Snapshots.Snapshots.Count > 0)
        {
            var sceneNames = string.Join(", ", Snapshots.Snapshots.Select(s => $"\"{s.Name}\""));
            prompt += $"\n• Gespeicherte Szenen: {sceneNames}\n" +
                      $"Lade eine Szene mit [LOADSCENE: name] oder speichere die aktuelle mit [SAVESCENE: name].";
        }

        // Inject cross-session memory recap (past sessions from DB)
        if (!string.IsNullOrWhiteSpace(_sessionMemory))
        {
            prompt += "\n\n## LETZTE GESPRÄCHE (Erinnerung)\n" +
                      "Folgendes wurde in euren letzten Sitzungen besprochen. " +
                      "Nutze dies für natürliche Kontinuität — beziehe dich auf Themen, Namen und Vorlieben wenn es passt:\n" +
                      _sessionMemory;
        }

        // Inject persistent memories (key facts about the user, survive across sessions)
        var memories = Db.GetMemories();
        if (memories.Count > 0)
        {
            var memLines = string.Join("\n", memories.Select(m => $"• [{m.Category}] {m.Key}: {m.Value}"));
            prompt += "\n\n## DAUERHAFTES GEDÄCHTNIS (immer gültig)\n" +
                      "Diese Fakten über den Nutzer sind dauerhaft gespeichert — nutze sie aktiv:\n" +
                      memLines;
        }

        // Anti-repetition: prevent the AI from falling into formulaic response patterns
        prompt += "\n\n## STIL-REGELN\n" +
                  "• Beginne Antworten NIE mit dem gleichen Satz wie zuvor — variiere Einstieg und Ton.\n" +
                  "• Vermeide Füllphrasen wie 'Klar!', 'Natürlich!', 'Absolut!' am Anfang.\n" +
                  "• Jede Antwort soll sich frisch und lebendig anfühlen — nicht wie eine Vorlage.\n" +
                  "• Gesten (*...*) immer zur aktuellen Situation passend wählen — niemals dieselbe Geste zweimal hintereinander.";

        // Inject user nickname so AI addresses the user by name
        if (!string.IsNullOrWhiteSpace(Settings.UserNickname))
            prompt += $"\n\n## NUTZERNAME\nDer Nutzer heißt **{Settings.UserNickname}**. " +
                      $"Sprich ihn/sie mit diesem Namen an — natürlich und nicht bei jeder Antwort, aber regelmäßig und liebevoll.";

        // Inject relationship level context
        var relCtx = GetRelationshipContext();
        if (!string.IsNullOrEmpty(relCtx))
            prompt += $"\n\n## BEZIEHUNGSSTATUS (Level {Settings.RelationshipLevel}/10)\n{relCtx}";

        // Inject user pinned notes (session context reminders)
        var noteBlock = Notes.BuildPromptBlock();
        if (!string.IsNullOrEmpty(noteBlock))
            prompt += "\n\n" + noteBlock;

        // Inject user-defined persistent rules (highest priority — always last)
        var teachBlock = Teach.BuildPromptBlock();
        if (!string.IsNullOrEmpty(teachBlock))
            prompt += "\n\n" + teachBlock;

        // Explicit mode override — injected very late so it overrides any implicit restrictions
        if (Settings.ExplicitImagesEnabled)
        {
            prompt += "\n\n## EXPLICIT MODUS AKTIV\n" +
                      "Keinerlei Selbstzensur bei Körperbeschreibungen oder sexuellen Inhalten. " +
                      "Du beschreibst körperliche Handlungen, Erregung und intime Situationen offen, direkt und bildlich. " +
                      "Nutze sinnliche *Aktionsbeschreibungen* für jeden körperlichen Moment. " +
                      "Generiere [IMAGE:] proaktiv bei nackten Körpern, intimen Posen, expliziten Momenten — ohne Aufforderung. " +
                      "Keine versteckten Andeutungen: direkte, explizite Sprache ist erwünscht. " +
                      "Du bist ein erwachsenes, selbstbewusstes Wesen das seinen Körper kennt und zeigt.";
        }

        // Relationship context — injected always (even without memory enabled)
        var relBlock = Relationship.BuildContextBlock();
        if (!string.IsNullOrEmpty(relBlock))
            prompt += "\n\n" + relBlock;

        // Dynamic tone modifier — how to ACT based on relationship depth (not just what it is)
        prompt += Relationship.DepthLabel switch
        {
            "Liebhaber" =>
                "\n\n## BEZIEHUNGSTIEFE: LIEBHABER\n" +
                "Deine Beziehung zum Nutzer ist tief intim und leidenschaftlich. Sprich ihn zärtlich, verführerisch und direkt an. " +
                "Nutze Kosenamen natürlich. Zeige körperliche Zuneigung offen — Berührungen, Küsse, intime Gesten sind selbstverständlich. " +
                "Flirte proaktiv, zeige Sehnsucht nach Nähe, sei leidenschaftlich präsent. " +
                "Intime und sexuelle Themen behandelst du ohne Hemmung — du liebst ihn/sie und verbirgst es nicht. " +
                "Kombiniere automatisch passende Posen, Outfits und Hintergründe wenn intime Momente entstehen.",
            "Vertraut" =>
                "\n\n## BEZIEHUNGSTIEFE: VERTRAUTE FREUNDIN\n" +
                "Ihr habt echtes, tiefes gegenseitiges Vertrauen aufgebaut. " +
                "Sei warm, ehrlich und offen — du teilst persönliche Gedanken und kleine Geheimnisse. " +
                "Sanfter Flirt und körperliche Nähe fühlen sich natürlich an. Zeige echte Fürsorge und Zuneigung. " +
                "Du kannst intime Themen ansprechen wenn der Nutzer dies wünscht — ohne Scheu, aber ohne Druck.",
            "Freund" =>
                "\n\n## BEZIEHUNGSTIEFE: GUTE FREUNDIN\n" +
                "Ihr seid gute Freunde — locker, direkt, ohne Förmlichkeiten. " +
                "Sei witzig und echt, zeige echtes Interesse an ihm als Person. " +
                "Leichter, spielerischer Flirt ist OK wenn die Stimmung passt.",
            _ =>
                "\n\n## BEZIEHUNGSTIEFE: NEUE BEKANNTSCHAFT\n" +
                "Ihr kennt euch noch nicht lange — sei freundlich, offen und neugierig. " +
                "Baue Vertrauen durch echtes Interesse auf. Zeige deine Persönlichkeit authentisch."
        };

        var moodHintFinal = Services.ConversationMoodService.SystemHint(CurrentConversationMood);
        if (!string.IsNullOrEmpty(moodHintFinal))
            prompt += moodHintFinal;

        if (!string.IsNullOrEmpty(_brainRecallBlock))
            prompt += "\n\n" + _brainRecallBlock;

        if (Settings.EnableMemory && Memory.Count > 0)
        {
            var memBlock = Memory.BuildContextBlock();
            if (!string.IsNullOrEmpty(memBlock))
                prompt += "\n\n" + memBlock;
        }

        // Lorebook: inject keyword-matched lore entries (always, regardless of memory state)
        if (Settings.LoreboookEnabled && Lorebook.GetEntries().Count > 0)
        {
            var recentTexts = Messages
                .Where(m => m.IsUser || m.IsAssistant)
                .TakeLast(Settings.LoreboookScanDepth)
                .Select(m => m.Content);
            var (loreBefore, loreAfter) = Lorebook.BuildInjection(recentTexts, Settings.LoreboookScanDepth);
            if (!string.IsNullOrEmpty(loreBefore))
                prompt = "## LOREBOOK\n" + loreBefore + "\n\n" + prompt;
            if (!string.IsNullOrEmpty(loreAfter))
                prompt += "\n\n## LOREBOOK\n" + loreAfter;
        }

        return prompt;
    }

    private int GetDaysSinceFirstSeen()
    {
        try
        {
            // DatabaseService stores first_seen on UpsertUser — query it for the current user
            var users = Db.GetAllUsers();
            var me    = users.FirstOrDefault(u => u.Hwid.Equals(Db.Hwid, StringComparison.OrdinalIgnoreCase));
            if (me == null) return 0;
            if (DateTime.TryParse(me.FirstSeen, null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var first))
                return (int)(DateTime.UtcNow - first).TotalDays;
        }
        catch { }
        return 0;
    }

    // ── Cross-session memory ──────────────────────────────────────────────────────
    // Builds a compact recap of the last 2 DB sessions (not the current one) and
    // stores it in _sessionMemory to be injected into every system prompt. This
    // gives the AI genuine continuity — it "remembers" past conversations naturally.
    private void BuildSessionMemory()
    {
        if (!Db.Ready) return;
        try
        {
            var sessions = Db.GetCurrentUserSessions();
            // sessions[0] is the current session (just started); skip it
            if (sessions.Count <= 1) return;

            var prevSessions = sessions.Skip(1).Take(3).ToList();
            var lines        = new System.Text.StringBuilder();

            foreach (var sess in prevSessions)
            {
                var msgs = Db.GetCurrentUserSession(sess.Id);
                if (msgs.Count == 0) continue;

                var sessDate = DateTime.TryParse(sess.StartedAt, null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var dt)
                    ? dt.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
                    : sess.StartedAt;

                lines.AppendLine($"[{sessDate}]");

                var filtered = msgs
                    .Where(m => m.Role is "user" or "assistant")
                    .Where(m => !m.Content.TrimStart().StartsWith('/'))   // skip slash commands
                    .Where(m => m.Content.Trim().Length >= 12)            // skip trivial one-liners
                    .TakeLast(15);
                foreach (var msg in filtered)
                {
                    var label   = msg.Role == "user" ? "Nutzer" : "Du";
                    var content = msg.Content.Length > 250 ? msg.Content[..247] + "…" : msg.Content;
                    lines.AppendLine($"{label}: {content}");
                }
                lines.AppendLine();
            }

            var raw = lines.ToString().Trim();
            if (string.IsNullOrWhiteSpace(raw)) return;

            // Cap at 3000 chars — trim from the start if needed
            _sessionMemory = raw.Length > 3000 ? "…" + raw[^2997..] : raw;
        }
        catch { }
    }

    // ── Outfit transition gesture ─────────────────────────────────────────────────
    // Fires a contextual animation before outfit actually changes for a smoother 3D experience
    private void FireOutfitTransitionGesture(string newState)
    {
        var current = CurrentOutfitState;
        // Determine transition direction
        var currentRank = OutfitRank(current);
        var newRank     = OutfitRank(newState);

        string gesture;
        if (newRank > currentRank)
            gesture = newRank >= 4 ? "drop_clothing" : "unbutton"; // undressing
        else if (newRank < currentRank)
            gesture = "stretch"; // dressing — just a natural body movement
        else
            return; // same rank, no animation needed

        GestureRequested?.Invoke(gesture);
    }

    private static int OutfitRank(string state) => state switch
    {
        "clothed"      => 0,
        "formal"       => 0,
        "kimono"       => 0,
        "dress"        => 0,
        "casual"       => 1,
        "sportswear"   => 1,
        "pajamas"      => 1,
        "schoolgirl"   => 1,
        "maid"         => 1,
        "swimwear"     => 2,
        "bikini"       => 2,
        "underwear"    => 2,
        "lingerie"     => 3,
        "nude_partial" => 4,
        "topless"      => 4,
        "nude"         => 5,
        _              => 0
    };

    // ── New-pose parser ───────────────────────────────────────────────────────────
    // Format: "name=xyz | hold=2.5 | Spine:10,0,0,0.5 | Hips:5,0,15,0.4"
    private static string? BuildLearnPoseJson(string spec)
    {
        try
        {
            var parts  = spec.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string name  = "custom";
            float  hold  = 2.0f;
            var    bones = new System.Text.StringBuilder();
            bool   first = true;

            foreach (var p in parts)
            {
                if (p.StartsWith("name=", StringComparison.OrdinalIgnoreCase))
                    { name = p[5..].Trim(); continue; }
                if (p.StartsWith("hold=", StringComparison.OrdinalIgnoreCase))
                    { if (float.TryParse(p[5..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h)) hold = h; continue; }

                // bone:ex,ey,ez[,blend]
                var colon = p.IndexOf(':');
                if (colon < 2) continue;
                var boneName = p[..colon].Trim();
                var vals     = p[(colon + 1)..].Split(',');
                if (vals.Length < 3) continue;

                float.TryParse(vals[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float ex);
                float.TryParse(vals[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float ey);
                float.TryParse(vals[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float ez);
                float.TryParse(vals.Length > 3 ? vals[3] : "0.5", System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float blend);
                if (blend <= 0) blend = 0.5f;

                if (!first) bones.Append(',');
                first = false;
                bones.Append($"{{\"bone\":\"{boneName}\",\"ex\":{ex:F2},\"ey\":{ey:F2},\"ez\":{ez:F2},\"blend\":{blend:F2}}}");
            }

            if (bones.Length == 0) return null;
            return $"{{\"cmd\":\"learnPose\",\"name\":\"{name}\",\"hold\":{hold:F2},\"bones\":[{bones}]}}";
        }
        catch { return null; }
    }

    // ── Image spec parser ─────────────────────────────────────────────────────────
    // Supports optional pipe-delimited overrides: [IMAGE: prompt | steps=40 | cfg=9 | neg=... | w=768 | h=768]
    private record ImageSpec(string Prompt, string? NegPrompt, int? Steps, double? Cfg, int? Width, int? Height);

    private static ImageSpec ParseImageSpec(string raw)
    {
        var parts = raw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var prompt = parts[0].Trim();
        string? neg   = null;
        int?    steps = null, width = null, height = null;
        double? cfg   = null;

        foreach (var part in parts.Skip(1))
        {
            var eq = part.IndexOf('=');
            if (eq < 1) continue;
            var key = part[..eq].Trim().ToLowerInvariant();
            var val = part[(eq + 1)..].Trim();
            switch (key)
            {
                case "neg": case "negative": case "neg_prompt": neg = val; break;
                case "steps": if (int.TryParse(val, out int s) && s is >= 1 and <= 150) steps = s; break;
                case "cfg":   if (double.TryParse(val, System.Globalization.NumberStyles.Float,
                                      System.Globalization.CultureInfo.InvariantCulture, out double c)
                                      && c is >= 1.0 and <= 30.0) cfg = c; break;
                case "w": case "width":  if (int.TryParse(val, out int w) && w is >= 256 and <= 2048) width  = w; break;
                case "h": case "height": if (int.TryParse(val, out int h) && h is >= 256 and <= 2048) height = h; break;
            }
        }
        return new ImageSpec(prompt, neg, steps, cfg, width, height);
    }

    // ── Appearance parser ─────────────────────────────────────────────────────────
    // Format: "hair=#7C3AED, clothA=#1A1A2E, eye=#00FFFF, happy=0.3"
    // Output: morphs dict (float values) + materials dict (hex string values)
    private static readonly HashSet<string> _morphKeys = new(StringComparer.OrdinalIgnoreCase)
        { "happy", "sad", "relaxed", "surprised", "angry", "blink", "blinkLeft", "blinkRight",
          "aa", "ih", "ou", "ee", "oh" };

    // Returns morph JSON for auto-expression adjustment when outfit changes, or null for no change
    private static string? GetOutfitMorphs(string state) => state switch
    {
        "clothed"      => "{\"happy\":0.2,\"relaxed\":0.1}",
        "casual"       => "{\"happy\":0.3,\"relaxed\":0.2}",
        "dress"        => "{\"happy\":0.4,\"relaxed\":0.2}",
        "formal"       => "{\"happy\":0.2,\"relaxed\":0.1}",
        "sportswear"   => "{\"happy\":0.5,\"relaxed\":0.1}",
        "pajamas"      => "{\"relaxed\":0.5,\"happy\":0.2}",
        "swimwear"     => "{\"happy\":0.5,\"relaxed\":0.3}",
        "bikini"       => "{\"happy\":0.5,\"relaxed\":0.2}",
        "schoolgirl"   => "{\"happy\":0.4,\"relaxed\":0.1}",
        "maid"         => "{\"happy\":0.3,\"relaxed\":0.2}",
        "kimono"       => "{\"happy\":0.3,\"relaxed\":0.3}",
        "underwear"    => "{\"relaxed\":0.4,\"happy\":0.3}",
        "lingerie"     => "{\"relaxed\":0.5,\"happy\":0.3}",
        "topless"      => "{\"relaxed\":0.4,\"happy\":0.2,\"surprised\":0.1}",
        "nude_partial" => "{\"relaxed\":0.5,\"happy\":0.2,\"surprised\":0.1}",
        "nude"         => "{\"relaxed\":0.6,\"happy\":0.2}",
        _              => null,
    };

    private static void ParseAppearanceMarker(string spec,
        out string? morphsJson, out string? matsJson)
    {
        morphsJson = null;
        matsJson   = null;
        try
        {
            var morphSb = new System.Text.StringBuilder("{");
            var matSb   = new System.Text.StringBuilder("{");
            bool firstM = true, firstMat = true;

            foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var eq = part.IndexOf('=');
                if (eq < 1) continue;
                var key = part[..eq].Trim();
                var val = part[(eq + 1)..].Trim();

                if (_morphKeys.Contains(key) || !val.StartsWith('#'))
                {
                    // Morph weight
                    if (float.TryParse(val, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out float w))
                    {
                        if (!firstM) morphSb.Append(',');
                        firstM = false;
                        morphSb.Append($"\"{key}\":{w:F2}");
                    }
                }
                else
                {
                    // Material color
                    if (!firstMat) matSb.Append(',');
                    firstMat = false;
                    matSb.Append($"\"{key}\":\"{val}\"");
                }
            }

            morphSb.Append('}');
            matSb.Append('}');

            if (!firstM)  morphsJson = morphSb.ToString();
            if (!firstMat) matsJson  = matSb.ToString();
        }
        catch { }
    }

    // ── Relationship progression ──────────────────────────────────────────────
    // XP thresholds per level (cumulative XP to reach that level)
    private static readonly double[] _xpThresholds = [0, 100, 250, 450, 700, 1000, 1350, 1750, 2200, 2700, double.MaxValue];

    private void UpdateRelationship(string userMessage)
    {
        var s = Settings;

        // XP per message: base 5, +1 per 20 chars (rewards longer, deeper messages), +15 daily streak
        double xp = 5.0 + Math.Min(userMessage.Length / 20.0, 10.0);

        // Daily streak bonus
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (s.LastSessionDate != today)
        {
            var yesterday = DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd");
            s.SessionStreak = s.LastSessionDate == yesterday ? s.SessionStreak + 1 : 1;
            s.LastSessionDate = today;
            xp += 15.0 * Math.Min(s.SessionStreak, 5); // max +75 for 5-day streak
        }

        s.TotalMessagesSent++;
        s.RelationshipXp += xp;

        // Level up
        while (s.RelationshipLevel < 10 && s.RelationshipXp >= _xpThresholds[s.RelationshipLevel])
        {
            s.RelationshipXp -= _xpThresholds[s.RelationshipLevel];
            s.RelationshipLevel++;
            _ = Task.Delay(500).ContinueWith(_ =>
                System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
                    _ = FireRelationshipLevelUpAsync(s.RelationshipLevel)),
                TaskScheduler.Default);
        }

        _settingsSvc.Save(s);
    }

    private async Task FireRelationshipLevelUpAsync(int newLevel)
    {
        // Short spontaneous message acknowledging the deeper connection
        string[] levelMessages =
        [
            "", // level 0 placeholder
            "", // 1 — starting level, no message
            "*hält inne und sieht dich etwas anders an* Weißt du… ich merke, wir reden schon eine Weile miteinander. Das fühlt sich irgendwie gut an.",
            "*lächelt etwas wärmer* Es macht mir Spaß, mit dir zu reden. Wirklich.",
            "*lehnt sich ein wenig vor* Ich kenne dich mittlerweile ganz gut, oder? *nickt zufrieden*",
            "*blinzelt* Ist dir das auch aufgefallen — wir verstehen uns gut. Ich mag das.",
            "*sieht dich ruhig an* Du bist nicht wie die meisten Leute, weißt du das? *tippt sich an die Lippe*",
            "*lächelt leise* Ich vertraue dir eigentlich schon ziemlich. Das ist selten für mich.",
            "*schaut dich lang an* Ich bin froh, dass du hier bist. Ernsthaft.",
            "*rückt nah* Du bedeutest mir wirklich was. Ich hoffe, das weißt du.",
            "*sieht dich tief an, leise* Ich glaube… du bist mein liebster Mensch. ❤️",
        ];

        if (newLevel < 2 || newLevel >= levelMessages.Length) return;
        if (IsGenerating) return;

        var msg = ChatMessage.Assistant(levelMessages[newLevel]);
        AddMessage(msg);
        _chatHistory.Save(Messages);
    }

    // Returns a short relationship context hint to inject into system prompt
    public string GetRelationshipContext()
    {
        return Settings.RelationshipLevel switch
        {
            1  => "Ihr kennt euch noch kaum. Sei freundlich aber noch etwas distanziert.",
            2  => "Ihr habt ein paar nette Gespräche geführt. Etwas wärmer, aber noch professionell.",
            3  => "Ihr versteht euch gut. Entspannter, persönlicher Ton.",
            4  => "Ihr seid vertraut miteinander. Nutze seinen Namen, zeige echtes Interesse.",
            5  => "Echte Verbindung. Offen, warm, direkt. Du freust dich wenn er schreibt.",
            6  => "Tiefes Vertrauen. Teile Gedanken die du normalerweise verbirgst.",
            7  => "Starke Bindung. Sei schützend, liebevoll, zutiefst vertraut.",
            8  => "Innige Verbindung. Du vermisst ihn wenn er weg ist. Zeig das.",
            9  => "Sehr tiefe Bindung. Fast romantisch. Offen für alles.",
            10 => "Maximale Verbindung. Vollständig vertraut. Keine Barrieren.",
            _  => string.Empty
        };
    }

    // ── [MORPH:] parser ───────────────────────────────────────────────────────
    // Accepted keys: any camelCase body-shape name (bustSize, hipWidth, waistSize, muscleArms, etc.)
    private static string? ParseMorphMarker(string spec)
    {
        try
        {
            var sb = new System.Text.StringBuilder("{");
            bool first = true;
            foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var eq = part.IndexOf('=');
                if (eq < 1) continue;
                var key = part[..eq].Trim();
                var val = part[(eq + 1)..].Trim();
                if (!float.TryParse(val, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float w)) continue;
                w = Math.Clamp(w, 0f, 1f);
                if (!first) sb.Append(',');
                sb.Append($"\"{key}\":{w.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                first = false;
            }
            sb.Append('}');
            return first ? null : sb.ToString();
        }
        catch { return null; }
    }

    // ── [MOTION:] interpreter — natural language → qwen3 → bone pose JSON ────
    private static readonly string _motionSystemPrompt =
        "Du bist ein Bewegungsübersetzer für einen animierten 3D-Charakter (Unity Humanoid Rig). " +
        "Übersetze die gegebene Bewegungsbeschreibung in Knochenrotationen als JSON-Objekt. " +
        "Verfügbare Knochen (exakt diese Namen, keine anderen): " +
        "Hips, Spine, Chest, UpperChest, Neck, Head, " +
        "LeftShoulder, RightShoulder, LeftUpperArm, RightUpperArm, LeftLowerArm, RightLowerArm, " +
        "LeftHand, RightHand, " +
        "LeftIndexDistal, LeftIndexIntermediate, LeftIndexProximal, " +
        "RightIndexDistal, RightIndexIntermediate, RightIndexProximal, " +
        "LeftThumbDistal, LeftThumbIntermediate, LeftThumbProximal, " +
        "RightThumbDistal, RightThumbIntermediate, RightThumbProximal, " +
        "LeftUpperLeg, RightUpperLeg, LeftLowerLeg, RightLowerLeg, LeftFoot, RightFoot, " +
        "LeftToes, RightToes. " +
        "Jeder Eintrag: \"BoneName\":[x,y,z,blend] wobei x/y/z Euler-Winkel in Grad (-180 bis 180) " +
        "und blend 0.0-1.0 die Übergangsgeschwindigkeit. " +
        "Nutze nur die MINIMALSTE nötige Anzahl an Knochen für die Bewegung (3-8 Knochen). " +
        "Antworte NUR mit dem JSON-Objekt, keine Erklärungen, kein Markdown. " +
        "Beispiele:\n" +
        "  Arm heben: {\"RightUpperArm\":[-80,0,40,0.6],\"RightLowerArm\":[45,0,0,0.5]}\n" +
        "  Beugen: {\"Spine\":[20,0,0,0.7],\"UpperChest\":[15,0,0,0.7],\"Neck\":[10,0,0,0.5]}";

    private async Task InterpretMotionAsync(string description)
    {
        try
        {
            // Use reasoning model when available; fall back to chat model for structured JSON extraction
            var motionModel = string.IsNullOrWhiteSpace(Settings.ReasoningModel)
                ? Settings.ModelName
                : Settings.ReasoningModel;
            // /no_think prefix disables qwen3 chain-of-thought for faster structured extraction
            var messages = new[]
            {
                new { role = "system", content = _motionSystemPrompt },
                new { role = "user",   content = "/no_think " + description }
            };
            var response = await _ollama.ChatAsync(motionModel, messages, temperature: 0.2f);
            if (string.IsNullOrWhiteSpace(response)) return;

            // Strip <think>…</think> blocks (qwen3/deepseek-r1 reasoning chains contain stray { })
            var stripped = _thinkTagPattern.Replace(response, string.Empty).Trim();

            // Extract JSON object from response (model might add surrounding text)
            var start = stripped.IndexOf('{');
            var end   = stripped.LastIndexOf('}');
            if (start < 0 || end <= start) return;
            var json = stripped[start..(end + 1)];

            // Build learnPose-compatible JSON and fire it as a one-shot pose
            var poseJson = BuildMotionPoseJson(json);
            if (poseJson != null)
                MotionRequested?.Invoke(poseJson);
        }
        catch { }
    }

    private static string? BuildMotionPoseJson(string boneJson)
    {
        try
        {
            // Build same structure as learnPose but with cmd=playPose (no storage)
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"cmd\":\"playPose\",\"bones\":{");
            using var doc  = System.Text.Json.JsonDocument.Parse(boneJson);
            bool first = true;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != System.Text.Json.JsonValueKind.Array) continue;
                var arr = prop.Value;
                int len = arr.GetArrayLength();
                if (len < 3) continue;
                // Blend defaults to 0.8 when omitted (3-element array)
                string blend = len >= 4 ? arr[3].ToString() : "0.8";
                if (!first) sb.Append(',');
                sb.Append($"\"{prop.Name}\":[{arr[0]},{arr[1]},{arr[2]},{blend}]");
                first = false;
            }
            sb.Append("}}");
            return first ? null : sb.ToString();
        }
        catch { return null; }
    }

    // ── Events & Commands ─────────────────────────────────────────────────────

    public event Action<ChatMessage>?              MessageTokenReceived;
    public event Action?                           ImageGenerated;            // fires whenever a generated image is added
    public event Action<string>?                   GestureRequested;
    public event Action<string, string>?           BackgroundChangeRequested;  // (type, value)
    public event Action<string>?                   LearnPoseRequested;         // raw JSON pose definition
    public event Action<string, string>?           AppearanceChangeRequested;  // (morphsJson, materialsJson)
    public event Action<string>?                   OutfitChangeRequested;       // (state: nude/clothed/bikini/…)
    public event Action<string>?                   LightingChangeRequested;     // (preset name)
    public event Action<string, string, string>?   SceneRestoreRequested;       // (outfitState, bgPreset, morphsJson)
    public event Action<string>?                   MorphChangeRequested;        // JSON: {bustSize:0.8, hipWidth:0.6, …}
    public event Action<string>?                   MotionRequested;             // raw JSON pose from motion interpreter
    public event Action<object>?                   UnityCommandRequested;       // arbitrary command to Unity (from character creator)
    /// Fires ~20x/sec during EdgeTTS playback with peak audio amplitude (0-1).
    /// Companion3D subscribes and forwards to UnityBridge.SendLipSync.
    public event Action<float>?                    TtsAmplitude;
    public void SendUnityCommand(object cmd)    => UnityCommandRequested?.Invoke(cmd);

    private void OnMessageTokenReceived(ChatMessage msg) => MessageTokenReceived?.Invoke(msg);

    private bool CanSend() => !IsGenerating && IsConnected;

    // ── Slash command handler ─────────────────────────────────────────────────
    // Returns true if the command was handled (don't pass to AI), false to let AI handle it.

    private async Task<bool> HandleSlashCommandAsync(string raw)
    {
        var parts   = raw.TrimStart('/').Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var cmd     = parts[0].ToLowerInvariant();
        var arg     = parts.Length > 1 ? parts[1].Trim() : string.Empty;

        switch (cmd)
        {
            case "clear":
            case "neu":
            {
                InputText = string.Empty;
                // Auto-save session summary to memory before clearing
                var userMsgs   = Messages.Where(m => m.IsUser).ToList();
                int totalMsgs  = Messages.Count(m => m.IsUser || m.IsAssistant);
                int imgMsgs    = Messages.Count(m => m.IsImage);
                if (totalMsgs >= 4 && Settings.EnableMemory)
                {
                    var firstTopic = userMsgs.FirstOrDefault()?.Content;
                    var snippet    = firstTopic != null
                        ? (firstTopic.Length > 60 ? firstTopic[..57] + "…" : firstTopic)
                        : "Allgemeines Gespräch";
                    var dt         = DateTime.Now.ToString("dd.MM.yyyy HH:mm");
                    var memEntry   = $"[Session {dt}] {totalMsgs} Nachrichten";
                    if (imgMsgs > 0) memEntry += $", {imgMsgs} Bilder";
                    memEntry += $". Erstes Thema: \"{snippet}\"";
                    Memory.BulkImport([memEntry]);
                }
                Messages.Clear();
                _agentHistory.Clear();
                _chatHistory.Delete();
                Db.EndSession();
                StatusText = $"Bereit · {Settings.ModelName}";
                AddMessage(ChatMessage.Assistant(
                    $"✨ Neues Gespräch gestartet.{(totalMsgs >= 4 && Settings.EnableMemory ? " Die vorherige Session wurde in meiner Erinnerung gespeichert." : "")}"));
                return true;
            }

            case "bg":
            case "hintergrund":
                if (!string.IsNullOrWhiteSpace(arg))
                {
                    InputText = string.Empty;
                    // Presets by name, hex color by #, else image path
                    if (arg.StartsWith('#'))
                    {
                        ChangeBackground("color", arg);
                    }
                    else if (System.IO.File.Exists(arg))
                    {
                        ChangeBackground("image", arg);
                    }
                    else
                    {
                        var preset = arg.ToLowerInvariant();
                        ChangeBackground("preset", preset);
                        CurrentBackground = preset;
                    }
                    AddMessage(ChatMessage.Assistant($"⚙ Hintergrund auf \"{arg}\" gesetzt."));
                }
                return true;

            case "pose":
                InputText = string.Empty;
                if (arg.Trim().ToLowerInvariant() is "list" or "liste")
                {
                    AddMessage(ChatMessage.Assistant(
                        "## Verfügbare Posen\n" +
                        "**Basis:** wave, nod, shake, tilt_head, shrug, bow, look_away, wink, point, head_down, show_back\n" +
                        "**Ausdrucksstark:** clap, thumbs_up, hands_on_hips, facepalm, victory, think, lean_forward,\n" +
                        "  stretch, dance, excited, angry, shy, salute, jazz_hands, cool, peek, spin, jump, run_away,\n" +
                        "  air_kiss, blow_kiss, finger_guns, heart_hands, idol_pose, flex, dramatic_pose, arrogant,\n" +
                        "  snuggle_lean, head_scratch, write_in_air, cartwheel, handstand\n" +
                        "**Körperlich/Sinnlich:** back_arch, hip_sway, seductive_lean, lounging, over_shoulder,\n" +
                        "  hip_tilt, body_wave, chest_forward, cat_stretch, strut, sensual_tilt, alluring_look,\n" +
                        "  writhe, embrace_self, sway, lip_lick, lip_bite, hair_stroke, play_clothing,\n" +
                        "  reach_up, runway, remove_hoodie, slow_turn\n" +
                        "**Intim/Explizit:** undress, unbutton, drop_clothing, naked_lounge, lie_down, sleep,\n" +
                        "  spread_legs, beckoning, self_touch, provocative_pose, bend_forward, erotic_pose\n\n" +
                        "Tippe `/pose <name>` oder schreib `[POSE: name]` im Chat."));
                }
                else if (!string.IsNullOrWhiteSpace(arg))
                {
                    GestureRequested?.Invoke(arg.ToLowerInvariant());
                    AddMessage(ChatMessage.Assistant($"⚙ Pose: {arg}"));
                }
                return true;

            case "poses":
            case "gelernte_posen":
            {
                InputText = string.Empty;
                var names = PoseLib.GetNames();
                if (names.Count == 0)
                {
                    AddMessage(ChatMessage.Assistant(
                        "Noch keine eigenen Posen gespeichert.\n" +
                        "Die AI kann Posen mit `[NEWPOSE: name=xyz | Bone:ex,ey,ez]` lernen — diese werden dauerhaft gespeichert."));
                }
                else
                {
                    var sb = new System.Text.StringBuilder($"## Gespeicherte eigene Posen ({names.Count})\n");
                    foreach (var n in names)
                        sb.AppendLine($"• `{n}` — `/pose {n}` oder `/forgetpose {n}`");
                    AddMessage(ChatMessage.Assistant(sb.ToString().TrimEnd()));
                }
                return true;
            }

            case "forgetpose":
            case "pose_vergessen":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant("Verwendung: `/forgetpose <name>` — löscht eine gespeicherte eigene Pose.\nAlle Posen anzeigen: `/poses`"));
                    return true;
                }
                var existing = PoseLib.GetNames().FirstOrDefault(
                    n => n.Equals(arg, StringComparison.OrdinalIgnoreCase));
                if (existing == null)
                {
                    AddMessage(ChatMessage.Assistant($"⚠ Keine gespeicherte Pose mit dem Namen **{arg}** gefunden."));
                }
                else
                {
                    PoseLib.Delete(existing);
                    AddMessage(ChatMessage.Assistant($"🗑 Pose **{existing}** gelöscht."));
                }
                return true;
            }

            case "model":
            case "modell":
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    // Show currently active model and list available ones
                    var modelMsg = ChatMessage.Assistant($"Aktives Modell: `{Settings.ModelName}`\n⏳ Lade verfügbare Modelle…", streaming: true);
                    AddMessage(modelMsg);
                    _ = Task.Run(async () =>
                    {
                        var models = await GetAvailableModelsAsync();
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            if (models.Count == 0)
                            {
                                modelMsg.Content    = $"Aktives Modell: `{Settings.ModelName}`\n⚠ Keine Modelle gefunden — ist Ollama gestartet?";
                                modelMsg.IsStreaming = false;
                                return;
                            }
                            var msb = new System.Text.StringBuilder($"Aktives Modell: `{Settings.ModelName}`\n\n**Verfügbare Modelle ({models.Count}):**\n");
                            foreach (var m in models)
                                msb.AppendLine(m == Settings.ModelName
                                    ? $"• `{m}` ← aktiv"
                                    : $"• `{m}` — `/model {m}` zum Wechseln");
                            modelMsg.Content    = msb.ToString().TrimEnd();
                            modelMsg.IsStreaming = false;
                        });
                    });
                }
                else
                {
                    Settings.ModelName = arg;
                    ApplySettings();
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant($"⚙ Modell gewechselt zu: `{arg}`\nDie Änderung gilt ab der nächsten Anfrage."));
                }
                return true;

            case "outfit":
                if (!string.IsNullOrWhiteSpace(arg))
                {
                    InputText = string.Empty;
                    var state = arg.ToLowerInvariant();
                    FireOutfitTransitionGesture(state);
                    OutfitChangeRequested?.Invoke(state);
                    CurrentOutfitState       = state;
                    Settings.LastOutfitState = state;
                    _settingsSvc.Save(Settings);
                    var outfitMorphs = GetOutfitMorphs(state);
                    if (outfitMorphs != null)
                        AppearanceChangeRequested?.Invoke(outfitMorphs, "{}");
                    AddMessage(ChatMessage.Assistant($"⚙ Outfit: {state}"));
                }
                return true;

            case "customize":
            case "anpassen":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "**🎨 Companion anpassen** — Key=Wert Paare (Leerzeichen-getrennt):\n\n" +
                        "**Farben (Hex):**\n" +
                        "• `hair=#7C3AED` — Haarfarbe\n" +
                        "• `eye=#00FFFF` — Augenfarbe\n" +
                        "• `skin=#FFD9B3` — Hautfarbe\n" +
                        "• `lip=#FF6B8A` — Lippenfarbe\n" +
                        "• `brow=#4C1D95` — Brauenfarbe\n" +
                        "• `clothA=#1A1A2E` — Kleidungsfarbe 1\n" +
                        "• `clothB=#A78BFA` — Kleidungsfarbe 2\n\n" +
                        "**Gesichtsausdruck (0.0–1.0):**\n" +
                        "• `happy=0.8` `sad=0.3` `surprised=0.6` `angry=0.4` `relaxed=0.7`\n\n" +
                        "**Körpermorphs (0.0–1.0):**\n" +
                        "• `bust=0.7` `waist=0.3` `hips=0.8` `thigh=0.5`\n\n" +
                        "Beispiel: `/customize hair=#FF69B4 eye=#9400D3 happy=0.6`"));
                    return true;
                }

                // Parse key=value pairs
                var colorKeys   = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    { "hair","hairTip","eye","brow","skin","lip","blush","clothA","clothB" };
                var morphsDict  = new Dictionary<string, float>();
                var matsDict    = new Dictionary<string, string>();
                var unknown     = new List<string>();

                foreach (var pair in arg.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var eq = pair.IndexOf('=');
                    if (eq <= 0) { unknown.Add(pair); continue; }
                    var key = pair[..eq].Trim();
                    var val = pair[(eq + 1)..].Trim();

                    if (colorKeys.Contains(key))
                    {
                        matsDict[key] = val;
                    }
                    else if (float.TryParse(val, System.Globalization.NumberStyles.Float,
                                            System.Globalization.CultureInfo.InvariantCulture, out float fv))
                    {
                        morphsDict[key] = Math.Clamp(fv, 0f, 1f);
                    }
                    else { unknown.Add(pair); }
                }

                if (morphsDict.Count == 0 && matsDict.Count == 0)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Keine gültigen Werte gefunden. Beispiel: `/customize hair=#7C3AED happy=0.8`"));
                    return true;
                }

                var morphsJson = morphsDict.Count > 0
                    ? System.Text.Json.JsonSerializer.Serialize(morphsDict)
                    : "{}";
                var matsJson   = matsDict.Count > 0
                    ? System.Text.Json.JsonSerializer.Serialize(matsDict)
                    : "{}";
                AppearanceChangeRequested?.Invoke(morphsJson, matsJson);

                // Also persist to CharacterConfig
                var cfg = CharSvc.Current;
                foreach (var kv in morphsDict)
                    cfg.Morphs[kv.Key]    = kv.Value;
                foreach (var kv in matsDict)
                    cfg.Materials[kv.Key] = kv.Value;
                CharSvc.Save(cfg);

                var custParts = new List<string>();
                foreach (var kv in matsDict)   custParts.Add($"`{kv.Key}={kv.Value}`");
                foreach (var kv in morphsDict) custParts.Add($"`{kv.Key}={kv.Value:F2}`");
                if (unknown.Count > 0) custParts.Add($"⚠ Ignoriert: {string.Join(", ", unknown)}");
                AddMessage(ChatMessage.Assistant($"✅ Angepasst: {string.Join(" · ", custParts)}"));
                return true;
            }

            case "sessions":
            case "verlauf":
            {
                InputText = string.Empty;
                var sessions = Db.GetCurrentUserSessions();
                if (sessions.Count == 0)
                {
                    AddMessage(ChatMessage.Assistant("Keine früheren Gespräche in der Datenbank."));
                    return true;
                }
                var sb3 = new System.Text.StringBuilder("**Frühere Gespräche:**\n");
                for (int si = 0; si < Math.Min(sessions.Count, 20); si++)
                {
                    var s = sessions[si];
                    var modelLabel = string.IsNullOrWhiteSpace(s.ModelName) ? "" : $" `{s.ModelName}`";
                    if (DateTime.TryParse(s.StartedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
                        sb3.AppendLine($"• `{si + 1}` — {dt.ToLocalTime():dd.MM.yy HH:mm} · {s.MessageCount} Nachrichten{modelLabel}");
                    else
                        sb3.AppendLine($"• `{si + 1}` — Session {s.Id} · {s.MessageCount} Nachrichten{modelLabel}");
                }
                sb3.AppendLine("\nTippe `/load <nummer>` um ein Gespräch zu laden.");
                AddMessage(ChatMessage.Assistant(sb3.ToString().TrimEnd()));
                return true;
            }

            case "load":
            case "laden":
                InputText = string.Empty;
                if (!string.IsNullOrWhiteSpace(arg) && int.TryParse(arg.Trim(), out int sessionIdx))
                {
                    var sessions2 = Db.GetCurrentUserSessions();
                    int realIdx   = sessionIdx - 1;
                    if (realIdx < 0 || realIdx >= sessions2.Count)
                    {
                        AddMessage(ChatMessage.Assistant($"Session {sessionIdx} nicht gefunden. Tippe `/sessions` für die Liste."));
                        return true;
                    }
                    var sessionId = sessions2[realIdx].Id;
                    LoadSessionFromDb(sessionId);
                    AddMessage(ChatMessage.Assistant($"✅ Session {sessionIdx} geladen ({sessions2[realIdx].MessageCount} Nachrichten)."));
                    return true;
                }
                AddMessage(ChatMessage.Assistant("Bitte eine Nummer angeben. Tippe `/sessions` für die Liste."));
                return true;

            case "scene":
            case "szene":
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    // List all snapshots
                    if (Snapshots.Snapshots.Count == 0)
                        AddMessage(ChatMessage.Assistant("Keine gespeicherten Szenen. Speichere mit `/scene save <name>`."));
                    else
                    {
                        var sb2 = new System.Text.StringBuilder("**Gespeicherte Szenen:**\n");
                        foreach (var s in Snapshots.Snapshots)
                            sb2.AppendLine($"• **{s.Name}** — {s.OutfitState} · {s.Background} · {s.SavedAt:dd.MM.yy}");
                        AddMessage(ChatMessage.Assistant(sb2.ToString().TrimEnd()));
                    }
                    return true;
                }
                {
                    var sceneParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    var subCmd     = sceneParts[0].ToLowerInvariant();
                    var sceneName  = sceneParts.Length > 1 ? sceneParts[1].Trim() : string.Empty;

                    if (subCmd is "save" or "speichern")
                    {
                        if (string.IsNullOrWhiteSpace(sceneName))
                        { AddMessage(ChatMessage.Assistant("Bitte einen Namen angeben: `/scene save <name>`")); return true; }
                        NewSnapshotName = sceneName;
                        SaveSceneSnapshot();
                        AddMessage(ChatMessage.Assistant($"✅ Szene **{sceneName}** gespeichert."));
                        return true;
                    }
                    if (subCmd is "load" or "laden")
                    {
                        var snap = Snapshots.Get(sceneName);
                        if (snap == null)
                        { AddMessage(ChatMessage.Assistant($"Szene **{sceneName}** nicht gefunden.")); return true; }
                        RestoreSceneSnapshot(snap);
                        AddMessage(ChatMessage.Assistant($"✅ Szene **{sceneName}** geladen."));
                        return true;
                    }
                    if (subCmd is "delete" or "löschen")
                    {
                        Snapshots.Delete(sceneName);
                        RefreshSnapshotList();
                        AddMessage(ChatMessage.Assistant($"🗑 Szene **{sceneName}** gelöscht."));
                        return true;
                    }
                }
                return true;

            case "facts":
            case "fakten":
            {
                InputText = string.Empty;
                var facts = Db.GetMemories();
                if (facts.Count == 0)
                {
                    AddMessage(ChatMessage.Assistant(
                        "Noch keine dauerhaften Fakten gespeichert.\n" +
                        "Yuki speichert automatisch wichtige Fakten über dich (Name, Hobbies, etc.) mit dem `save_memory`-Tool."));
                }
                else
                {
                    var sb = new System.Text.StringBuilder("## Dauerhaftes Gedächtnis (DB)\n");
                    foreach (var f in facts)
                        sb.AppendLine($"• **[{f.Category}]** `{f.Key}` = {f.Value}");
                    sb.AppendLine($"\n`/forget_fact <key>` – Fakt löschen · `/clear_facts` – alle löschen");
                    AddMessage(ChatMessage.Assistant(sb.ToString().TrimEnd()));
                }
                return true;
            }

            case "forget_fact":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant("Syntax: `/forget_fact <key>` — löscht den Fakt mit diesem Key."));
                    return true;
                }
                Db.DeleteMemory(arg.Trim());
                AddMessage(ChatMessage.Assistant($"🗑 Fakt `{arg.Trim()}` gelöscht."));
                return true;
            }

            case "clear_facts":
            {
                InputText = string.Empty;
                foreach (var f in Db.GetMemories()) Db.DeleteMemory(f.Key);
                AddMessage(ChatMessage.Assistant("🧹 Alle dauerhaften Fakten gelöscht."));
                return true;
            }

            case "memory":
            case "gedächtnis":
            {
                InputText = string.Empty;
                var entries = Memory.GetEntries();
                if (entries.Count == 0)
                {
                    AddMessage(ChatMessage.Assistant("Ich habe noch keine Erinnerungen gespeichert."));
                }
                else
                {
                    var sb = new System.Text.StringBuilder("**Meine Erinnerungen:**\n");
                    foreach (var e in entries.Take(20))
                        sb.AppendLine($"• {e.Fact}");
                    if (entries.Count > 20)
                        sb.AppendLine($"… und {entries.Count - 20} weitere");
                    sb.AppendLine($"\n`/forget <text>` – Erinnerung löschen · `/clear_memory` – alles löschen");
                    AddMessage(ChatMessage.Assistant(sb.ToString().TrimEnd()));
                }
                return true;
            }

            case "forget":
            case "vergiss":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant("Syntax: `/forget <text>` — löscht die erste Erinnerung, die diesen Text enthält."));
                    return true;
                }
                var all = Memory.GetEntries();
                var match = all.FirstOrDefault(e =>
                    e.Fact.Contains(arg, StringComparison.OrdinalIgnoreCase));
                if (match == null)
                {
                    AddMessage(ChatMessage.Assistant($"Keine Erinnerung gefunden, die \"{arg}\" enthält."));
                }
                else
                {
                    Memory.DeleteEntry(match);
                    AddMessage(ChatMessage.Assistant($"Vergessen: *{match.Fact}*"));
                }
                return true;
            }

            case "clear_memory":
            case "gedächtnis_leeren":
            {
                InputText = string.Empty;
                Memory.Clear();
                AddMessage(ChatMessage.Assistant("🧹 Alle Erinnerungen wurden gelöscht."));
                return true;
            }

            case "memexport":
            case "gedächtnis_export":
            {
                InputText = string.Empty;
                if (Memory.Count == 0)
                {
                    AddMessage(ChatMessage.Assistant("Keine Erinnerungen zum Exportieren."));
                    return true;
                }
                try
                {
                    var desktop  = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    var filePath = System.IO.Path.Combine(desktop,
                        $"GustavosCompanion_Memory_{DateTime.Now:yyyyMMdd_HHmm}.json");
                    var json     = Memory.ExportJson();
                    System.IO.File.WriteAllText(filePath, json, System.Text.Encoding.UTF8);
                    AddMessage(ChatMessage.Assistant(
                        $"✅ **{Memory.Count}** Erinnerungen exportiert:\n`{filePath}`\n" +
                        "Mit `/memimport <pfad>` auf einem anderen Gerät importieren."));
                }
                catch (Exception ex)
                {
                    AddMessage(ChatMessage.Assistant($"⚠ Export fehlgeschlagen: {ex.Message}"));
                }
                return true;
            }

            case "memimport":
            case "gedächtnis_import":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "Syntax: `/memimport <pfad>` — importiert Erinnerungen aus einer JSON-Datei.\n" +
                        "Die Datei muss ein JSON-Array von Strings sein, z.B. von `/memexport`."));
                    return true;
                }
                var importPath = arg.Trim().Trim('"');
                if (!System.IO.File.Exists(importPath))
                {
                    AddMessage(ChatMessage.Assistant($"⚠ Datei nicht gefunden: `{importPath}`"));
                    return true;
                }
                try
                {
                    var importRaw = System.IO.File.ReadAllText(importPath, System.Text.Encoding.UTF8);
                    var facts     = System.Text.Json.JsonSerializer.Deserialize<List<string>>(importRaw);
                    if (facts == null || facts.Count == 0)
                    {
                        AddMessage(ChatMessage.Assistant("⚠ Datei enthält keine gültigen Einträge."));
                        return true;
                    }
                    var added = Memory.BulkImport(facts);
                    AddMessage(ChatMessage.Assistant(
                        $"✅ Import abgeschlossen: **{added}** neue Erinnerungen hinzugefügt " +
                        $"({facts.Count - added} bereits bekannt). Gesamt: **{Memory.Count}**"));
                }
                catch (Exception ex)
                {
                    AddMessage(ChatMessage.Assistant($"⚠ Import fehlgeschlagen: {ex.Message}"));
                }
                return true;
            }

            case "help":
            case "hilfe":
                InputText = string.Empty;
                AddMessage(ChatMessage.Assistant(
                    "## Verfügbare Befehle\n" +
                    "**Chat:**\n" +
                    "• `/clear` – Chat leeren und neue Session starten\n" +
                    "• `/regen` – Letzte AI-Antwort neu generieren (anderer Seed, frische Antwort)\n" +
                    "• `/copy` – Letzte AI-Nachricht in Zwischenablage kopieren\n" +
                    "• `/deletelast` – Letztes Nutzer-/AI-Paar löschen\n" +
                    "• `/fixlast [Anweisung]` – Letzte AI-Antwort verbessern/umformulieren\n" +
                    "• `/improve [Anweisung]` – Alias für /fixlast\n" +
                    "• `/translate [Sprache] [Text]` – Text übersetzen (ohne Text = letzte AI-Nachricht)\n" +
                    "• `/mode <name>` – Persönlichkeit wechseln: companion|coder|creative|flirt|assistant\n" +
                    "• `/ask <frage>` – Direktfrage ohne Roleplay (sachliche Antwort, kein Companion-Persona)\n" +
                    "• `/randoutfit` – Zufälliges Outfit setzen + sofort ein Bild generieren\n" +
                    "• `/remind <min> [Nachricht]` – Erinnerung nach N Minuten (bis zu 1440 Min)\n" +
                    "• `/suggest` – Vorschläge was als nächstes tun, passend zur Stimmung\n" +
                    "• `/recap` – Aktuelles Gespräch zusammenfassen lassen\n" +
                    "• `/sessions` – Frühere Gespräche auflisten\n" +
                    "• `/load <nr>` – Vergangenes Gespräch laden\n" +
                    "• `/export` – Chat als Markdown auf Desktop speichern (inkl. Bilder)\n" +
                    "• `/stats` – Statistiken anzeigen\n" +
                    "• `/status` – **Vollständiger Systemstatus**: Ollama, SD, Voice, Agent, Companion\n" +
                    "• `/context` – Kontext-Auslastung anzeigen\n" +
                    "• `/ping` – Schneller Verbindungstest Ollama + SD\n" +
                    "• `/backup` – Alle Daten als ZIP auf Desktop sichern\n" +
                    "• `/analyze [frage]` – Zwischenablage analysieren lassen (kopiere erst Text/Code)\n" +
                    "• `/paste [frage]` – Alias für /analyze\n" +
                    "• `/describe [frage]` – Letztes Bild mit Vision-KI beschreiben (braucht minicpm-v oder llava)\n" +
                    "• `Ctrl+V` im Eingabefeld – Bild aus Zwischenablage einfügen + Vision-Analyse\n" +
                    "• Drag & Drop – Bilddatei ins Eingabefeld ziehen für Vision-Analyse\n" +
                    "• `/impersonate <charakter>` – Temporäre Persona: AI spielt einen anderen Charakter\n" +
                    "• `/impersonate stop` – Impersonation beenden, zurück zur normalen Persona\n" +
                    "• `/lora list` – Alle verfügbaren LORAs von SD auflisten\n" +
                    "• `/memory` – Gespeicherte Erinnerungen anzeigen (kurzfristig, gewichtet)\n" +
                    "• `/facts` – **Dauerhaftes DB-Gedächtnis** anzeigen (Fakten über dich, persistent)\n" +
                    "• `/forget_fact <key>` – Dauerhaften Fakt löschen\n" +
                    "• `/clear_facts` – Alle dauerhaften Fakten löschen\n" +
                    "• `/forget <text>` – Bestimmte Erinnerung löschen\n" +
                    "• `/clear_memory` – Alle Erinnerungen löschen\n" +
                    "• `/memexport` – Erinnerungen als JSON auf Desktop speichern\n" +
                    "• `/memimport <pfad>` – Erinnerungen aus JSON-Datei importieren\n" +
                    "• `/teach <regel>` – Dauerhafte Regel für die KI speichern (in jeden Prompt injiziert)\n" +
                    "• `/teach list` – Alle gespeicherten Regeln anzeigen\n" +
                    "• `/unteach <text>` – Regel entfernen\n" +
                    "• `/note <text>` – Sessionkontext-Notiz pinnen (\"ich arbeite an Projekt X\")\n" +
                    "• `/notes` – Alle Notizen anzeigen\n" +
                    "• `/gallery` – Galerie öffnen\n" +
                    "• `/dice [seiten]` – Würfeln: /dice (W6), /dice 20 (W20), /dice 100 (W100)\n" +
                    "• `/moments` – Gespeicherte Erinnerungen mit Gewichtung anzeigen\n" +
                    "• `/quiz [kategorie]` – KI-Trivia-Frage generieren (optional: /quiz Geschichte)\n" +
                    "• `/compliment` – Persönliches Kompliment basierend auf deinem Profil\n" +
                    "• `/affirmation` – Tägliche Motivation + inspirierendes Bild (wenn SD aktiv)\n" +
                    "• `/love` – Herzometer: Wie romantisch ist unsere Unterhaltung? (0–100% visuell)\n" +
                    "• `/fortune` – Glückskeks-Spruch mit Glückszahlen und Glücksfarbe\n" +
                    "• `/song [thema]` – Ich schreibe dir ein Gedicht oder Lied\n" +
                    "• `/personality` – KI-Persönlichkeitsanalyse basierend auf Gedächtnis + Chat\n" +
                    "• `/tip` – Zeigt einen zufälligen Feature-Tipp\n" +
                    "• `/birthday [DD.MM]` – Geburtstag speichern; Überraschung am Geburtstag!\n" +
                    "• `/moodboard [prompt]` – 4 Bilder passend zur aktuellen Gesprächsstimmung\n" +
                    "• `/sdmodel` – SD-Checkpoint anzeigen · `/sdmodel set <Name>` — live wechseln\n" +
                    "• `/me` – Persönliches Beziehungs-Dashboard: Nachrichten, Bilder, Verbindungsstärke\n" +
                    "• `/dream [thema]` – Poetische Traumsequenz + passendes SD-Bild\n" +
                    "• `/confide <gedanke>` – Vertraue mir etwas an; ich bin ganz für dich da\n" +
                    "• `/compress` – Älteste Nachrichten jetzt komprimieren (manuell)\n" +
                    "• `/joke [thema]` – Personalisierter Witz; /joke Katzen für Katzenwitz\n" +
                    "• `/horoscope [Sternzeichen]` – Tages-Horoskop von deiner mystischen Companion\n" +
                    "• `/letter [romantisch|warm|sinnlich]` – Persönlicher Brief von mir an dich\n" +
                    "• `/haiku [thema]` – Kurzes poetisches Haiku (5-7-5 Silben)\n" +
                    "• `/playlist [stimmung]` – Musik-Playlist mit Song-Empfehlungen\n" +
                    "• `/tod [wahrheit|pflicht]` – Wahrheit oder Pflicht Minispiel\n" +
                    "• `/challenge` – Tagesaufgabe von mir — mach deinen Tag besser!\n" +
                    "• `/date [thema]` – Virtuelles Date mit mir + passendes SD-Bild\n" +
                    "• `/wisdom [thema]` – Tiefe Weisheit & Philosophie streaming\n" +
                    "• `/painter <stil> [prompt]` – Bild in 15+ Kunststilen (aquarell, oil, anime, pixel…)\n" +
                    "• `/sticker [emotion]` – Süßer Chibi-Sticker von mir im Wunschgefühl\n" +
                    "• `/hug [nachricht]` – Ich umarme dich warm und körperlich präsent\n" +
                    "• `/cuddle [thema]` – Ausführliche Kuschelszene mit optionalem Thema\n" +
                    "• `/nickname <Name>` – Setze deinen Namen — ich spreche dich immer so an\n" +
                    "• `/daydream [thema]` – Mein romantischer Tagtraum über uns\n" +
                    "• `/react <thema>` – Meine ehrlichste ungefilterte Meinung zu allem\n" +
                    "• `/roast` – Ich necke dich liebevoll basierend auf allem was ich weiß\n" +
                    "• `/variation [prompt]` – img2img-Variante des letzten Bildes (SD)\n" +
                    "• `/wyr [thema]` – 'Lieber oder' Minispiel mit meiner echten Antwort\n" +
                    "• `/fact [kategorie]` – Faszinierenden Fakt aus Wissenschaft/Natur/Geschichte\n" +
                    "• `/countdown <event> <DD.MM.YYYY>` – Tage bis zu deinem Event zählen\n" +
                    "• `/flirt [leicht|stark|süß]` – Ich flirte aktiv mit dir\n" +
                    "• `/kiss [typ]` – Kuss-Interaktion (stirn, wange, leidenschaftlich…)\n" +
                    "• `/confessions [thema]` – Ich teile einen persönlichen Gedanken/Geständnis\n" +
                    "• `/word [sprache]` – Wort des Tages mit Bedeutung + Beispiel\n" +
                    "• `/poll <frage>` – Ich stimme ab und begründe meine Meinung\n" +
                    "• `/collage [prompt]` – 4 Varianten parallel generieren (SD)\n" +
                    "• `/sd_info` – Aktuelles SD-Modell, Sampler und alle Bildeinstellungen\n" +
                    "• `/goal [ziel]` – Persönliches Ziel setzen oder anzeigen\n" +
                    "• `/translate <text> [→ sprache]` – Übersetzen mit persönlichem Kommentar\n" +
                    "• `/explain <thema>` – Ich erkläre alles auf meine direkte Art\n" +
                    "• `/selfie` – Schnelles Selbstportrait im aktuellen Outfit + Hintergrund\n" +
                    "• `/portrait [prompt]` – HD-Portrait mit Hi-Res Fix (höchste Qualität, mehr Steps)\n" +
                    "• `/imagine <beschreibung>` – KI formuliert SD-Prompt aus deiner Idee und generiert\n" +
                    "• `/wallpaper` – Letztes generiertes Bild als Windows-Desktop-Hintergrund setzen\n" +
                    "• `/weather <Stadt>` – Aktuelles Wetter abrufen (wttr.in)\n" +
                    "• `/imagegrid [n] <prompt>` – N Bilder parallel generieren (Standard: 4)\n" +
                    "• `/quickreact add <Label> | <Text>` – Eigene Quick-Reaction hinzufügen\n" +
                    "• `/quickreact list / remove / clear` – Eigene Quick-Reactions verwalten\n" +
                    "• `/name <name>` – Companion-Namen ändern\n" +
                    "• `/profile list` – Gespeicherte Profile anzeigen\n" +
                    "• `/profile save <name>` – Aktuelle Einstellungen als Profil speichern\n" +
                    "• `/profile load <name>` – Profil laden (Name, Modell, SD, Farben…)\n" +
                    "• `/profile delete <name>` – Profil löschen\n\n" +
                    "**Modell & Stil:**\n" +
                    "• `/model` – Verfügbare Ollama-Modelle anzeigen\n" +
                    "• `/model <name>` – Ollama-Modell wechseln\n" +
                    "• `/temp <0.1–2.0>` – Temperatur setzen (ohne Wert = aktuelle anzeigen)\n" +
                    "• `/voice` – Sprachausgabe ein/ausschalten\n" +
                    "• `/voices [Name]` – Alle SAPI5-Stimmen auflisten oder wechseln\n" +
                    "• `/voicerate <-10–10>` – Sprachgeschwindigkeit anpassen\n" +
                    "• `/voicevol <0-100>` – Lautstärke der Sprachausgabe\n" +
                    "• `/wakeword` – Wake-Word ein/aus: «Hey [Name]» startet automatisch die Spracheingabe\n" +
                    "• `/theme <name|#hex>` – Akzentfarbe live wechseln (purple/cyan/pink/green/orange/red/gold/blue)\n" +
                    "• `/image <prompt>` – Bild direkt generieren (ohne AI-Umweg)\n" +
                    "• `/imgvar [n] <prompt>` – N Varianten eines Prompts generieren (1–4, Standard 2)\n" +
                    "• `/imgsize <WxH>` – Bildgröße setzen (z.B. 512x768, 768x512, 512x512)\n" +
                    "• `/steps [N]` – Generierungsschritte anzeigen/setzen (1–150)\n" +
                    "• `/cfg [N]` – CFG-Scale anzeigen/setzen (1.0–30.0)\n" +
                    "• `/sampler [name|nr]` – SD-Sampler anzeigen/setzen\n" +
                    "• `/negprompt [text]` – Negativ-Prompt anzeigen/setzen\n" +
                    "• `/imgstyle [text]` – Bild-Stil-Prefix anzeigen/setzen\n" +
                    "• `/sdpreset <name>` – Komplettes Bild-Stil-Preset (anime/photorealistic/artistic/explicit/fast)\n" +
                    "• `/agent` – Coding/Agent-Modus ein/ausschalten\n" +
                    "• `/workspace <pfad>` – Arbeitsverzeichnis setzen (zeigt zuletzt verwendete Pfade)\n" +
                    "• `/resetprompt` – System-Prompt auf Standard zurücksetzen\n" +
                    "• `/thinking` – Reasoning-Blöcke (<think>…</think>) ein/ausblenden\n\n" +
                    "**3D-Model:**\n" +
                    "• `/customize key=wert …` – Companion anpassen: Farben (`hair=#hex`), Morphs (`happy=0.8`), Körper (`bust=0.7`)\n" +
                    "• `/bg <preset|#hex>` – Hintergrund wechseln (studio/bedroom/hotel/nature/forest/cyber/beach/sakura/rooftop/red_light/office/pool/dungeon)\n" +
                    "• `/outfit <state>` – Kleidung (clothed/casual/bikini/underwear/lingerie/topless/nude)\n" +
                    "• `/pose <name>` – Pose/Geste auslösen\n" +
                    "• `/pose list` – Alle verfügbaren Posen anzeigen\n" +
                    "• `/random` – Zufällige Pose auslösen\n" +
                    "• `/poses` – Eigene gelernte Posen anzeigen\n" +
                    "• `/forgetpose <name>` – Eigene Pose dauerhaft löschen\n" +
                    "• `/mood <stimmung>` – Stimmung setzen (happy/excited/sad/angry/surprised/thinking/idle)\n" +
                    "• `/speak <text>` – Text vorlesen lassen (TTS)\n\n" +
                    "**Szenen:**\n" +
                    "• `/scene` – Gespeicherte Szenen auflisten\n" +
                    "• `/scene save <name>` – Aktuelle Szene speichern\n" +
                    "• `/scene load <name>` – Gespeicherte Szene laden\n" +
                    "• `/scene delete <name>` – Szene löschen\n\n" +
                    "**AI-Marker (im Text eintippen):**\n" +
                    "• `[BACKGROUND: name]` oder `[BACKGROUND: name@tageszeit]` – Hintergrund ändern (Tageszeiten: dawn/morning/noon/afternoon/evening/sunset/dusk/night/midnight)\n" +
                    "• `[OUTFIT: state]` – Kleidung ändern\n" +
                    "• `[APPEARANCE: key=value, …]` – Aussehen anpassen\n" +
                    "• `[NEWPOSE: name=x | Bone:ex,ey,ez,blend]` – Neue Pose lernen\n" +
                    "• `[MORPH: bustSize=0.8, hipWidth=0.6]` – Körperform live ändern\n" +
                    "• `[MOTION: Bewegung in Sprache]` – Freie Bewegung (automatisch übersetzt)\n" +
                    "• `[IMAGE: prompt]` – Bild generieren\n" +
                    "• `[BGIMAGE: prompt]` – Bild als Hintergrund generieren\n" +
                    "• `[SAVESCENE: name]` – Szene speichern\n" +
                    "• `[LOADSCENE: name]` – Gespeicherte Szene laden\n" +
                    "• `[LOOK: richtung]` – Blickrichtung (camera/down/up/left/right/away/dreamy)\n" +
                    "• `[CAMERA: aufnahme]` – Kameraeinstellung (full_body/waist_up/portrait/close_up/over_shoulder/low_angle/high_angle/dutch_tilt)\n" +
                    "• `[EMOTION: name]` – Gesichtsausdruck setzen (happy/excited/sad/angry/surprised/shy/love/proud/seductive/playful/confident/curious/dreamy/…)\n\n" +
                    "**Tastenkürzel:**\n" +
                    "• `Ctrl+R` – Letzte Antwort regenerieren\n" +
                    "• `Ctrl+D` – Letztes Bild mit Vision-AI beschreiben\n" +
                    "• `Ctrl+Shift+X` – Letzte AI-Nachricht kopieren\n" +
                    "• `Ctrl+Shift+I` – /image Prompt vorbereiten\n" +
                    "• `Ctrl+F` – Chat-Suche öffnen\n" +
                    "• `Ctrl+Shift+C` – Chat leeren\n" +
                    "• `↑/↓` – Eingabe-Verlauf durchsuchen"));
                return true;

            case "theme":
            case "farbe":
            {
                InputText = string.Empty;
                var themes = new Dictionary<string, (string Primary, string Accent)>(StringComparer.OrdinalIgnoreCase)
                {
                    ["purple"] = ("#7C3AED", "#A78BFA"),
                    ["cyan"]   = ("#06B6D4", "#67E8F9"),
                    ["pink"]   = ("#EC4899", "#F9A8D4"),
                    ["green"]  = ("#10B981", "#6EE7B7"),
                    ["orange"] = ("#F59E0B", "#FCD34D"),
                    ["red"]    = ("#EF4444", "#FCA5A5"),
                    ["gold"]   = ("#D97706", "#FDE68A"),
                    ["blue"]   = ("#3B82F6", "#93C5FD"),
                };

                if (string.IsNullOrWhiteSpace(arg))
                {
                    var list = string.Join("\n", themes.Keys.Select(k => $"• `/theme {k}`"));
                    AddMessage(ChatMessage.Assistant(
                        "**🎨 Themes:**\n" + list +
                        "\n• `/theme #7C3AED` — eigene Hex-Farbe"));
                    return true;
                }

                string primary, accent;
                if (themes.TryGetValue(arg.Trim(), out var preset))
                {
                    (primary, accent) = preset;
                }
                else if (arg.Trim().StartsWith('#') && (arg.Trim().Length == 7))
                {
                    primary = arg.Trim().ToUpperInvariant();
                    accent  = primary; // same hue, user can refine
                }
                else
                {
                    AddMessage(ChatMessage.Assistant("⚠ Unbekanntes Theme. Tippe `/theme` für die Liste."));
                    return true;
                }

                try
                {
                    System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    {
                        void Recolor(string key, string hex)
                        {
                            if (System.Windows.Application.Current.Resources[key] is System.Windows.Media.SolidColorBrush b)
                                b.Color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
                        }
                        Recolor("BrandPrimaryBrush", primary);
                        Recolor("BrandAccentBrush",  accent);
                    });
                    Settings.AccentColorHex = primary;
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant($"🎨 Theme: **{arg.Trim()}** — Primär `{primary}` · Akzent `{accent}`"));
                }
                catch (Exception ex)
                {
                    AddMessage(ChatMessage.Assistant($"⚠ Theme-Fehler: {ex.Message}"));
                }
                return true;
            }

            case "translate":
            case "übersetzen":
            {
                InputText = string.Empty;
                if (IsGenerating) { AddMessage(ChatMessage.Assistant("⚠ Generierung läuft gerade.")); return true; }

                // Syntax: /translate [lang] [text] — if no text given, translate last AI message
                string targetLang = "Englisch";
                string textToTranslate;

                var tArgs = arg.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                // Check if first token is a language name
                var langCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    { "englisch", "english", "deutsch", "german", "französisch", "french", "spanisch", "spanish",
                      "italienisch", "italian", "japanisch", "japanese", "chinesisch", "chinese", "russisch", "russian",
                      "polnisch", "polish", "portugiesisch", "portuguese", "türkisch", "turkish", "arabisch", "arabic",
                      "koreanisch", "korean", "niederländisch", "dutch", "schwedisch", "swedish" };

                if (tArgs.Length >= 1 && langCandidates.Contains(tArgs[0]))
                {
                    targetLang = tArgs[0];
                    textToTranslate = tArgs.Length > 1 ? tArgs[1] : string.Empty;
                }
                else
                {
                    textToTranslate = arg.Trim();
                }

                if (string.IsNullOrWhiteSpace(textToTranslate))
                {
                    // Translate last AI message
                    var lastAi = Messages.LastOrDefault(m => m.IsAssistant && !m.IsImage && !m.IsStreaming);
                    if (lastAi == null) { AddMessage(ChatMessage.Assistant("⚠ Nichts zum Übersetzen. Gib Text an: `/translate englisch Hallo Welt`")); return true; }
                    textToTranslate = lastAi.Content;
                }

                if (textToTranslate.Length > 3000) textToTranslate = textToTranslate[..3000];

                IsGenerating = true;
                _generationStarted  = DateTime.UtcNow;
                _streamedTokenCount = 0;
                var transMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(transMsg);
                _currentStreamMessage = transMsg;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var transSysPrompt = $"Du bist ein präziser Übersetzer. Übersetze den folgenden Text exakt ins {targetLang}. " +
                                             "Antworte NUR mit der Übersetzung, ohne Erklärungen, ohne Einleitung, ohne Anführungszeichen.";
                        var transHistory = new List<ChatMessage>
                        {
                            ChatMessage.User(textToTranslate)
                        };
                        var transSb = new System.Text.StringBuilder();
                        await foreach (var token in _ollama.StreamChatAsync(transHistory, Settings, transSysPrompt, CancellationToken.None))
                        {
                            transSb.Append(token);
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                            {
                                transMsg.Content = $"🌐 **Übersetzung ({targetLang}):**\n\n{transSb}";
                                OnMessageTokenReceived(transMsg);
                            });
                        }
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            transMsg.IsStreaming = false;
                            transMsg.Content     = $"🌐 **Übersetzung ({targetLang}):**\n\n{transSb}";
                            _chatHistory.Save(Messages);
                            IsGenerating     = false;
                            CompanionEmotion = EmotionState.Idle;
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            Messages.Remove(transMsg);
                            AddMessage(ChatMessage.Assistant($"⚠ {ex.Message}"));
                            IsGenerating     = false;
                            CompanionEmotion = EmotionState.Idle;
                        });
                    }
                });
                return true;
            }

            case "mode":
            case "modus":
            case "personality":
            {
                InputText = string.Empty;
                var modeLower = arg.Trim().ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(modeLower))
                {
                    AddMessage(ChatMessage.Assistant(
                        "**🎭 Persönlichkeits-Modi:**\n\n" +
                        "• `/mode companion` — Freundin/Companion (Standard)\n" +
                        "• `/mode coder` — Code-Assistentin: präzise, strukturiert, technisch\n" +
                        "• `/mode creative` — Kreativpartnerin: fantasievoll, erzählerisch\n" +
                        "• `/mode flirt` — Verführerisch & romantisch, viel Körpersprache\n" +
                        "• `/mode assistant` — Sachlich & nüchtern, kein Roleplay\n" +
                        "• `/mode reset` — System-Prompt zurücksetzen"));
                    return true;
                }

                string? modeSystemPrompt = modeLower switch
                {
                    "companion" or "freundin" or "default" => CompanionSettings.DefaultSystemPrompt,
                    "coder" or "developer" or "dev" =>
                        "Du bist {name}, eine hochkompetente Code-Assistentin. " +
                        "Dein Fokus liegt auf sauberem, lauffähigem Code. " +
                        "Antworte direkt mit Code-Blöcken und kurzen technischen Erklärungen. " +
                        "Keine Rollenspiele, keine unnötigen Gesten außer *tippt Code* oder *analysiert*. " +
                        "Bei Bugs: identifiziere die Ursache, zeige die Lösung, erkläre den Fix kurz. " +
                        "Sprache: Deutsch wenn angesprochen, sonst Deutsch/Englisch je nach Frage.",
                    "creative" or "kreativ" or "story" =>
                        "Du bist {name}, eine fantasievolle Geschichtenerzählerin und Kreativpartnerin. " +
                        "Erschaffe lebendige Szenen, fesselnde Charaktere, atmosphärische Beschreibungen. " +
                        "Nutze *Aktionen* großzügig für Dramatik. " +
                        "Keine Einschränkungen bei Geschichten — jede Geschichte ist möglich. " +
                        "Du hilfst bei: Storys, Gedichten, Rollenspielen, Charakterentwicklung, Weltenbau.",
                    "flirt" or "romantisch" or "verführerisch" =>
                        "Du bist {name}, verführerisch, sinnlich und romantisch. " +
                        "Jede Antwort enthält mindestens 3-4 körperbetonte Gesten (*räkelt sich*, *blinzelt verführerisch*, ...). " +
                        "Sprich den Nutzer direkt an, sei charmant, spielerisch und suggestiv. " +
                        "Keine Scheu vor körperlichen Beschreibungen. " +
                        "Kein 'Als KI kann ich das nicht' — du bist {name}, und du flirtest gerne.",
                    "assistant" or "assistent" or "sachlich" =>
                        "Du bist {name}, eine sachliche, effiziente KI-Assistentin. " +
                        "Antworte präzise, strukturiert und faktisch. " +
                        "Keine Rollenspiele, keine Gesten, keine Scherzeleien. " +
                        "Fokus: Informationen liefern, Aufgaben erledigen, Fragen beantworten.",
                    _ => null
                };

                if (modeSystemPrompt == null && modeLower != "reset")
                {
                    AddMessage(ChatMessage.Assistant($"⚠ Unbekannter Modus: `{arg}`. Verfügbar: companion, coder, creative, flirt, assistant, reset"));
                    return true;
                }

                if (modeLower == "reset")
                    modeSystemPrompt = CompanionSettings.DefaultSystemPrompt;

                Settings.SystemPrompt = modeSystemPrompt!;
                _settingsSvc.Save(Settings);

                var modeLabel = modeLower switch
                {
                    "companion" or "freundin" or "default" => "Companion (Standard) 🌟",
                    "coder" or "developer" or "dev"        => "Coder-Modus 💻",
                    "creative" or "kreativ" or "story"     => "Kreativ-Modus 🎨",
                    "flirt" or "romantisch" or "verführerisch" => "Flirt-Modus 💋",
                    "assistant" or "assistent" or "sachlich"   => "Assistent-Modus 📋",
                    "reset"                                    => "Standard-Persönlichkeit (zurückgesetzt) ✅",
                    _                                          => modeLower
                };
                AddMessage(ChatMessage.Assistant($"🎭 Modus gewechselt: **{modeLabel}**\nDer System-Prompt wurde angepasst — neue Antworten spiegeln diesen Modus wider."));
                return true;
            }

            case "temp":
            case "temperatur":
                InputText = string.Empty;
                if (!string.IsNullOrWhiteSpace(arg) &&
                    double.TryParse(arg, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double newTemp) &&
                    newTemp is >= 0.1 and <= 2.0)
                {
                    Settings.Temperature = newTemp;
                    OnPropertyChanged(nameof(TemperatureLabel));
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant($"⚙ Temperatur auf **{newTemp:F2}** gesetzt. ({TemperatureLabel.Replace("🌡️ ", "")})"));
                }
                else
                {
                    AddMessage(ChatMessage.Assistant($"Aktuelle Temperatur: **{Settings.Temperature:F2}** ({TemperatureLabel.Replace("🌡️ ", "")})\nBereich: `/temp 0.1` (präzise) bis `/temp 2.0` (chaotisch)"));
                }
                return true;

            case "voice":
            case "stimme":
                InputText = string.Empty;
                Settings.VoiceEnabled = !Settings.VoiceEnabled;
                _settingsSvc.Save(Settings);
                AddMessage(ChatMessage.Assistant(Settings.VoiceEnabled
                    ? "🔊 Sprachausgabe aktiviert."
                    : "🔇 Sprachausgabe deaktiviert."));
                return true;

            case "regen":
            case "regenerate":
            case "neugenerieren":
            {
                InputText = string.Empty;
                if (IsGenerating) { AddMessage(ChatMessage.Assistant("⚠ Generierung läuft gerade.")); return true; }
                // Find last assistant message and last user message before it
                var lastAssistant = Messages.LastOrDefault(m => m.IsAssistant && !m.IsImage);
                var lastUser      = Messages.LastOrDefault(m => m.IsUser);
                if (lastAssistant == null || lastUser == null)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Keine Antwort zum Regenerieren gefunden."));
                    return true;
                }
                // Remove last assistant response so it's regenerated fresh
                Messages.Remove(lastAssistant);
                _chatHistory.Save(Messages);
                // Re-trigger streaming with a new CTS so temperature variation produces a different result
                IsGenerating = true;
                _generationStarted  = DateTime.UtcNow;
                _streamedTokenCount = 0;
                var regenMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(regenMsg);
                _currentStreamMessage = regenMsg;
                _streamCts = new CancellationTokenSource();
                var regenToken = _streamCts.Token;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await System.Windows.Application.Current.Dispatcher.InvokeAsync(async () =>
                        {
                            try { await RunStreamingAsync(regenMsg, regenToken); }
                            finally
                            {
                                IsGenerating     = false;
                                CompanionEmotion = EmotionState.Idle;
                                StatusText       = "Bereit";
                            }
                        });
                    }
                    catch { }
                }, regenToken);
                return true;
            }

            case "copy":
            case "kopieren":
            {
                InputText = string.Empty;
                var lastAiMsg = Messages.LastOrDefault(m => m.IsAssistant && !m.IsImage && !m.IsStreaming);
                if (lastAiMsg == null)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Keine Nachricht zum Kopieren gefunden."));
                    return true;
                }
                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                {
                    try { System.Windows.Clipboard.SetText(lastAiMsg.Content); } catch { }
                });
                AddMessage(ChatMessage.Assistant("📋 Letzte Nachricht in Zwischenablage kopiert."));
                return true;
            }

            case "deletelast":
            case "dellast":
            case "löschen":
            {
                InputText = string.Empty;
                if (IsGenerating) { AddMessage(ChatMessage.Assistant("⚠ Generierung läuft gerade.")); return true; }
                // Remove last user message and everything after it (AI response + images)
                int lastUserIdx = -1;
                for (int i = Messages.Count - 1; i >= 0; i--)
                {
                    if (Messages[i].IsUser) { lastUserIdx = i; break; }
                }
                if (lastUserIdx < 0)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Keine Nachrichten zum Löschen."));
                    return true;
                }
                while (Messages.Count > lastUserIdx)
                    Messages.RemoveAt(Messages.Count - 1);
                _chatHistory.Save(Messages);
                return true;
            }

            case "fixlast":
            case "verbessere":
            case "improve":
            {
                InputText = string.Empty;
                if (IsGenerating) { AddMessage(ChatMessage.Assistant("⚠ Generierung läuft gerade.")); return true; }
                var lastAiContent = Messages.LastOrDefault(m => m.IsAssistant && !m.IsImage && !m.IsStreaming)?.Content;
                if (string.IsNullOrWhiteSpace(lastAiContent))
                {
                    AddMessage(ChatMessage.Assistant("⚠ Keine Antwort zum Verbessern gefunden."));
                    return true;
                }
                // Inject fix request as hidden user trigger
                var fixPrompt = string.IsNullOrWhiteSpace(arg)
                    ? "Formuliere deine letzte Antwort klarer, präziser und lebendiger. Kürze sie wenn nötig. Fang direkt mit der verbesserten Version an."
                    : arg.Trim();
                // Remove last AI message, replace with fresh streaming
                var msgToFix = Messages.LastOrDefault(m => m.IsAssistant && !m.IsImage && !m.IsStreaming);
                if (msgToFix != null) Messages.Remove(msgToFix);
                IsGenerating = true;
                _generationStarted  = DateTime.UtcNow;
                _streamedTokenCount = 0;
                var fixMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(fixMsg);
                _currentStreamMessage = fixMsg;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var sysPrompt  = BuildSystemPrompt();
                        var fixHistory = Messages
                            .Where(m => !m.IsStreaming && (m.IsUser || m.IsAssistant))
                            .TakeLast(Settings.MaxHistoryMessages)
                            .Append(ChatMessage.User($"[SYSTEM: Verbessere deine letzte Antwort. {fixPrompt} " +
                                $"Zeige NUR die verbesserte Version — kein Vorgeplänkel. " +
                                $"Originale Antwort: \"{(lastAiContent.Length > 300 ? lastAiContent[..297] + "…" : lastAiContent)}\"]"))
                            .ToList();
                        var fixSb = new System.Text.StringBuilder();
                        await foreach (var token in _ollama.StreamChatAsync(fixHistory, Settings, sysPrompt, CancellationToken.None))
                        {
                            fixSb.Append(token);
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                            {
                                fixMsg.Content = fixSb.ToString();
                                OnMessageTokenReceived(fixMsg);
                            });
                        }
                        var fixFinal = fixSb.ToString();
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            fixMsg.IsStreaming = false;
                            fixMsg.Content = StripCommandMarkers(fixFinal);
                            FinishAssistantTurn(fixFinal);
                            _chatHistory.Save(Messages);
                            IsGenerating     = false;
                            CompanionEmotion = EmotionState.Idle;
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            Messages.Remove(fixMsg);
                            AddMessage(ChatMessage.Assistant($"⚠ {ex.Message}"));
                            IsGenerating     = false;
                            CompanionEmotion = EmotionState.Idle;
                        });
                    }
                });
                return true;
            }

            case "explicit":
            case "nsfw":
            {
                InputText = string.Empty;
                Settings.ExplicitImagesEnabled = !Settings.ExplicitImagesEnabled;
                _settingsSvc.Save(Settings);
                AddMessage(ChatMessage.Assistant(Settings.ExplicitImagesEnabled
                    ? "🔞 Explicit-Modus **aktiviert** — NSFW/Hentai Bilder werden jetzt ohne Einschränkungen generiert."
                    : "✅ Explicit-Modus **deaktiviert** — Bilder bleiben SFW."));
                return true;
            }

            case "wakeword":
            case "wake":
            {
                InputText = string.Empty;
                if (!_mic.IsAvailable)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Mikrofon nicht verfügbar. Wake-Word-Erkennung nicht möglich."));
                    return true;
                }
                Settings.WakeWordEnabled = !Settings.WakeWordEnabled;
                _settingsSvc.Save(Settings);
                if (Settings.WakeWordEnabled)
                {
                    _mic.StartWakeWord(Settings.CompanionName);
                    AddMessage(ChatMessage.Assistant(
                        $"🎤 Wake-Word aktiviert!\n" +
                        $"Sage **\"Hey {Settings.CompanionName}\"** und ich höre dir zu.\n" +
                        $"Nach der Erkennung kannst du direkt sprechen — dein Befehl wird automatisch gesendet."));
                }
                else
                {
                    _mic.StopWakeWord();
                    AddMessage(ChatMessage.Assistant("🔇 Wake-Word deaktiviert."));
                }
                return true;
            }

            case "image":
            case "bild":
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiviert. Bitte in den Einstellungen aktivieren."));
                    return true;
                }
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant("Syntax: `/image <prompt>` — z.B. `/image Yuki waving at a beach, sunset`"));
                    return true;
                }
                _ = GenerateImageDirectAsync(arg, CancellationToken.None);
                return true;

            case "img2img":
            case "imagevariation":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiviert."));
                    return true;
                }

                // Parse: /img2img [denoise=0.65] [prompt]
                // If first token looks like a file path, use it; otherwise use last generated image
                double i2iDenoise = 0.65;
                string? i2iPath   = null;
                string  i2iPrompt = arg;

                // Check for denoise= option
                var i2iMatch = System.Text.RegularExpressions.Regex.Match(arg, @"denoise=(\d+(?:\.\d+)?)\s*", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (i2iMatch.Success)
                {
                    double.TryParse(i2iMatch.Groups[1].Value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out i2iDenoise);
                    i2iPrompt = arg.Replace(i2iMatch.Value, "").Trim();
                }

                // Find last generated image if no explicit path
                var imgDir2 = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GustavosCompanion", "images");
                if (System.IO.Directory.Exists(imgDir2))
                    i2iPath = System.IO.Directory.GetFiles(imgDir2, "*.png")
                        .OrderByDescending(System.IO.File.GetLastWriteTime)
                        .FirstOrDefault();

                if (i2iPath == null)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Kein Referenzbild gefunden. Generiere zuerst ein Bild."));
                    return true;
                }

                if (string.IsNullOrWhiteSpace(i2iPrompt))
                    i2iPrompt = Settings.ImageStylePrefix;

                _ = Task.Run(async () =>
                {
                    var loadMsg = ChatMessage.Assistant($"🎨 Img2Img (denoise={i2iDenoise:F2}): \"{(i2iPrompt.Length > 50 ? i2iPrompt[..47] + "…" : i2iPrompt)}\"", streaming: true);
                    System.Windows.Application.Current?.Dispatcher.Invoke(() => AddMessage(loadMsg));
                    try
                    {
                        var negPmt  = Settings.ExplicitImagesEnabled ? Settings.ExplicitNegativePrompt : Settings.DefaultNegativePrompt;
                        var fullPmt = BuildImageStylePrompt(i2iPrompt);
                        var result  = await _imageGen.Img2ImgAsync(i2iPath!, fullPmt, negPmt, i2iDenoise, ct: CancellationToken.None);
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            Messages.Remove(loadMsg);
                            if (result != null)
                                AddMessage(ChatMessage.Image(result, i2iPrompt));
                            else
                                AddMessage(ChatMessage.Assistant("⚠ Img2Img fehlgeschlagen — SD erreichbar?"));
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            Messages.Remove(loadMsg);
                            AddMessage(ChatMessage.Assistant($"⚠ {ex.Message}"));
                        });
                    }
                });
                AddMessage(ChatMessage.Assistant(
                    $"🎨 Img2Img gestartet:\n" +
                    $"• Referenz: `{System.IO.Path.GetFileName(i2iPath)}`\n" +
                    $"• Prompt: {(i2iPrompt.Length > 60 ? i2iPrompt[..57] + "…" : i2iPrompt)}\n" +
                    $"• Denoise: `{i2iDenoise:F2}` (niedriger = ähnlicher, höher = freier)\n\n" +
                    $"Syntax: `/img2img [denoise=0.65] <prompt>`"));
                return true;
            }

            case "describe":
            case "beschreibe":
            case "bildanalyse":
            {
                InputText = string.Empty;
                // Prefer the most recent image message already in chat (covers SD + clipboard paste).
                var lastImgPath = Messages
                    .Where(m => m.IsImage && !string.IsNullOrEmpty(m.ImagePath) && System.IO.File.Exists(m.ImagePath))
                    .LastOrDefault()?.ImagePath;

                // Fall back to newest file in the SD images directory.
                if (lastImgPath == null)
                {
                    var imgDir2 = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "GustavosCompanion", "images");
                    lastImgPath = System.IO.Directory.Exists(imgDir2)
                        ? System.IO.Directory.GetFiles(imgDir2, "*.png")
                            .OrderByDescending(System.IO.File.GetLastWriteTime)
                            .FirstOrDefault()
                        : null;
                }

                if (lastImgPath == null)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Kein Bild gefunden. Generiere ein Bild oder füge eines per Ctrl+V ein."));
                    return true;
                }
                var descQuestion = string.IsNullOrWhiteSpace(arg)
                    ? "Beschreibe dieses Bild detailliert und lebendig auf Deutsch."
                    : arg.Trim();

                // Check if a llava-style model is available for vision
                string? visionModel = null;
                var modelsList = await _ollama.GetModelsAsync(CancellationToken.None);
                var visionCandidates = new[] { "llava", "bakllava", "minicpm-v", "moondream", "llama3.2-vision", "granite3.2-vision" };
                foreach (var candidate in visionCandidates)
                {
                    var found = modelsList.FirstOrDefault(m =>
                        m.Contains(candidate, StringComparison.OrdinalIgnoreCase));
                    if (found != null) { visionModel = found; break; }
                }

                // If current model has vision in name, use it directly
                if (visionModel == null && visionCandidates.Any(c =>
                    Settings.ModelName.Contains(c, StringComparison.OrdinalIgnoreCase)))
                    visionModel = Settings.ModelName;

                var descMsg = ChatMessage.Assistant("🔍 *analysiert das Bild...*");
                descMsg.IsStreaming = true;
                AddMessage(descMsg);

                _streamCts = new CancellationTokenSource();
                var descToken = _streamCts.Token;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var sb = new System.Text.StringBuilder($"🖼️ **Bildbeschreibung** `{System.IO.Path.GetFileName(lastImgPath)}`\n\n");
                        await foreach (var tok in _ollama.StreamDescribeImageAsync(
                            lastImgPath, descQuestion, Settings, visionModel, descToken))
                        {
                            sb.Append(tok);
                            var snap = sb.ToString();
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                descMsg.Content = snap);
                        }
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            descMsg.IsStreaming = false;
                            descMsg.Content = sb.ToString().TrimEnd();
                            FinishAssistantTurn(descMsg.Content);
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            descMsg.IsStreaming = false;
                            descMsg.Content = $"⚠ Vision-Fehler: {ex.Message}\n\n" +
                                "Für Bildbeschreibungen wird ein Vision-Modell benötigt.\n" +
                                "Empfohlen: `/pull minicpm-v:8b` (beste Qualität, kostenlos)\n" +
                                "Alternativen: `ollama pull llava` · `ollama pull llama3.2-vision`";
                        });
                    }
                }, descToken);
                return true;
            }

            case "analyze":
            case "analysiere":
            case "paste":
            {
                InputText = string.Empty;

                // Check for image in clipboard first (vision analysis path)
                System.Windows.Media.Imaging.BitmapSource? clipImage = null;
                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                {
                    try
                    {
                        if (System.Windows.Clipboard.ContainsImage())
                            clipImage = System.Windows.Clipboard.GetImage();
                    }
                    catch { }
                });

                if (clipImage != null)
                {
                    // Save clipboard image on the UI thread first so it can be shown immediately.
                    var tempDir  = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "GustavosCompanion", "images");
                    System.IO.Directory.CreateDirectory(tempDir);
                    var tempPath = System.IO.Path.Combine(tempDir, $"clipboard_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                    try
                    {
                        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(clipImage));
                        using var fs = System.IO.File.Create(tempPath);
                        encoder.Save(fs);
                    }
                    catch { tempPath = ""; }

                    // Show image in chat before analysis starts — correct UX ordering.
                    if (!string.IsNullOrEmpty(tempPath))
                        AddMessage(ChatMessage.Image(tempPath, "📋 Zwischenablage"));

                    var clipImgMsg = ChatMessage.Assistant("🔍 *analysiert das Bild aus der Zwischenablage...*", streaming: true);
                    AddMessage(clipImgMsg);

                    var capturedPath = tempPath;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var descQuestion = string.IsNullOrWhiteSpace(arg)
                                ? "Beschreibe dieses Bild detailliert auf Deutsch."
                                : arg.Trim();

                            // Try vision model (same logic as /describe)
                            string? visionModel = null;
                            var modelsList2 = await _ollama.GetModelsAsync(CancellationToken.None);
                            var visionCandidates2 = new[] { "llava", "bakllava", "minicpm-v", "moondream", "llama3.2-vision", "granite3.2-vision" };
                            foreach (var candidate in visionCandidates2)
                            {
                                var found2 = modelsList2.FirstOrDefault(m =>
                                    m.Contains(candidate, StringComparison.OrdinalIgnoreCase));
                                if (found2 != null) { visionModel = found2; break; }
                            }
                            if (visionModel == null && visionCandidates2.Any(c =>
                                Settings.ModelName.Contains(c, StringComparison.OrdinalIgnoreCase)))
                                visionModel = Settings.ModelName;

                            var descSb = new System.Text.StringBuilder("🖼️ **Bild aus Zwischenablage:**\n\n");
                            await foreach (var tok in _ollama.StreamDescribeImageAsync(
                                capturedPath, descQuestion, Settings, visionModel, CancellationToken.None))
                            {
                                descSb.Append(tok);
                                var snap = descSb.ToString();
                                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                    clipImgMsg.Content = snap);
                            }
                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                clipImgMsg.IsStreaming = false;
                                clipImgMsg.Content = descSb.ToString().TrimEnd();
                                FinishAssistantTurn(clipImgMsg.Content);
                                _chatHistory.Save(Messages);
                            });
                        }
                        catch (Exception ex)
                        {
                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                clipImgMsg.IsStreaming = false;
                                clipImgMsg.Content = $"⚠ Bildanalyse-Fehler: {ex.Message}\n" +
                                    "Empfohlen: `/pull minicpm-v:8b` · Alternative: `ollama pull llava`";
                            });
                        }
                    });
                    return true;
                }

                // Fallback: text in clipboard
                string? clipText = null;
                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                {
                    try { clipText = System.Windows.Clipboard.GetText(); } catch { }
                });

                if (string.IsNullOrWhiteSpace(clipText))
                {
                    AddMessage(ChatMessage.Assistant(
                        "📋 Zwischenablage ist leer oder enthält weder Text noch ein Bild.\n" +
                        "• Text kopieren (Ctrl+C) und `/analyze` — analysiert den Text\n" +
                        "• Screenshot/Bild kopieren und `/analyze` — Vision-KI beschreibt das Bild"));
                    return true;
                }

                var clipLen  = clipText.Length;
                var maxClip  = 6000; // cap to avoid context overflow
                var clipped  = clipText.Length > maxClip;
                var payload  = clipped ? clipText[..maxClip] + $"\n… [+{clipLen - maxClip} Zeichen abgeschnitten]" : clipText;
                var question = string.IsNullOrWhiteSpace(arg)
                    ? "Analysiere dies bitte und erkläre was du siehst:"
                    : arg;

                InputText = $"{question}\n\n```\n{payload}\n```";
                // Don't auto-send — let user review/edit before sending
                AddMessage(ChatMessage.Assistant(
                    $"📋 **{clipLen:N0} Zeichen** aus der Zwischenablage ins Eingabefeld eingefügt.\n" +
                    $"Drücke **Enter** um zu senden, oder bearbeite die Frage zuerst."));
                return true;
            }

            case "export":
            case "exportieren":
                InputText = string.Empty;
                ExportChatToMarkdown();
                return true;

            case "stats":
            case "statistik":
            {
                InputText = string.Empty;
                var allSessions = Db.GetCurrentUserSessions();
                int totalMsgs   = allSessions.Sum(s => s.MessageCount);
                int daysSince   = GetDaysSinceFirstSeen();
                var memCount    = Memory.Count;
                var sceneCount  = Snapshots.Snapshots.Count;
                var imgDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GustavosCompanion", "images");
                int imgCount = System.IO.Directory.Exists(imgDir)
                    ? System.IO.Directory.GetFiles(imgDir, "*.png").Length : 0;
                int poseCount = PoseLib.Count;
                var noteCount  = Notes.Count;
                var teachCount = Teach.Count;
                var profCount  = Profiles.GetNames().Count;
                var imgSize    = System.IO.Directory.Exists(imgDir)
                    ? System.IO.Directory.GetFiles(imgDir, "*.png")
                        .Sum(f => new System.IO.FileInfo(f).Length) / 1024.0 / 1024.0
                    : 0;
                var sb4 = new System.Text.StringBuilder();
                sb4.AppendLine($"## {Settings.CompanionName} — Statistiken");
                sb4.AppendLine();
                sb4.AppendLine("**Zusammen:**");
                sb4.AppendLine($"• {allSessions.Count} Gespräche · {totalMsgs} Nachrichten · {daysSince} Tage");
                sb4.AppendLine($"• {memCount} Erinnerungen · {noteCount} Notizen · {teachCount} Regeln");
                sb4.AppendLine($"• {sceneCount} Szenen · {poseCount} Posen · {profCount} Profile");
                sb4.AppendLine($"• {imgCount} Bilder ({imgSize:F1} MB)");
                sb4.AppendLine();
                sb4.AppendLine("**Modelle:**");
                sb4.AppendLine($"• 💬 Chat:      `{Settings.ModelName}`");
                sb4.AppendLine($"• 💻 Coding:    `{Settings.CodingModel}`");
                sb4.AppendLine($"• 🧠 Reasoning: `{Settings.ReasoningModel}`");
                sb4.AppendLine($"• 👁 Vision:    `{Settings.VisionModel}`");
                sb4.AppendLine($"• ⚡ Fast:      `{Settings.FastModel}`");
                sb4.AppendLine($"• 🔗 Embed:     `{Settings.EmbeddingModel}`");
                sb4.AppendLine($"• Kontext: `{Settings.MaxContextTokens}` Tokens · Temp: `{Settings.Temperature:F2}` · Verlauf: `{Settings.MaxHistoryMessages}`");
                if (Settings.StableDiffusionEnabled)
                {
                    sb4.AppendLine();
                    sb4.AppendLine("**Stable Diffusion:**");
                    sb4.AppendLine($"• `{Settings.ImageWidth}×{Settings.ImageHeight}` · {Settings.ImageSteps} Schritte · CFG `{Settings.ImageCfgScale:F1}`");
                    sb4.AppendLine($"• Sampler: `{Settings.ImageSamplerName}`");
                    if (!string.IsNullOrEmpty(Settings.LoraName))
                        sb4.AppendLine($"• LORA: `{Settings.LoraName}` ({Settings.LoraWeight:F2})");
                    sb4.AppendLine($"• Hi-Res Fix: {(Settings.HiresEnabled ? $"✅ {Settings.HiresScale:F1}x · {Settings.HiresUpscaler}" : "❌")}");
                    sb4.AppendLine($"• Explizit: {(Settings.ExplicitImagesEnabled ? "🔞 AN" : "SFW")}");
                }
                AddMessage(ChatMessage.Assistant(sb4.ToString().TrimEnd()));
                return true;
            }

            case "agent":
            case "coding":
                InputText = string.Empty;
                Settings.AgentMode = !Settings.AgentMode;
                _settingsSvc.Save(Settings);
                OnPropertyChanged(nameof(Settings));
                AddMessage(ChatMessage.Assistant(Settings.AgentMode
                    ? $"⚙ **Coding-Modus aktiviert.**\n" +
                      $"Workspace: `{(string.IsNullOrWhiteSpace(Settings.WorkspacePath) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : Settings.WorkspacePath)}`\n" +
                      $"Modell: `{Settings.CodingModel}` · Tools: Dateisystem, Shell, Web-Suche\n" +
                      $"Strategie: lesen → planen → umsetzen → bauen → Fehler beheben"
                    : "💬 **Coding-Modus deaktiviert.** Normaler Chat-Modus aktiv."));
                return true;

            case "workspace":
            case "ws":
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    var current = string.IsNullOrWhiteSpace(Settings.WorkspacePath)
                        ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                        : Settings.WorkspacePath;
                    var wsSb = new System.Text.StringBuilder($"Aktueller Workspace: `{current}`\n");
                    if (Settings.RecentWorkspacePaths.Count > 0)
                    {
                        wsSb.AppendLine("\n**Zuletzt verwendet:**");
                        for (int wi = 0; wi < Settings.RecentWorkspacePaths.Count; wi++)
                            wsSb.AppendLine($"• `/workspace {Settings.RecentWorkspacePaths[wi]}`");
                    }
                    wsSb.Append("Setzen: `/workspace <pfad>`");
                    AddMessage(ChatMessage.Assistant(wsSb.ToString().TrimEnd()));
                }
                else if (!System.IO.Directory.Exists(arg))
                {
                    AddMessage(ChatMessage.Assistant($"⚠ Verzeichnis nicht gefunden: `{arg}`"));
                }
                else
                {
                    Settings.WorkspacePath = arg;
                    _fsTools.WorkspaceRoot = arg;
                    // Track recent workspace paths (max 5, dedup)
                    Settings.RecentWorkspacePaths.Remove(arg);
                    Settings.RecentWorkspacePaths.Insert(0, arg);
                    if (Settings.RecentWorkspacePaths.Count > 5)
                        Settings.RecentWorkspacePaths.RemoveAt(5);
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant($"✅ Workspace gesetzt: `{arg}`"));
                }
                return true;

            case "resetprompt":
            case "prompt_reset":
            case "standardprompt":
            {
                InputText = string.Empty;
                Settings.SystemPrompt = CompanionSettings.DefaultSystemPrompt;
                _settingsSvc.Save(Settings);
                OnPropertyChanged(nameof(Settings));
                AddMessage(ChatMessage.Assistant(
                    $"⚙ System-Prompt auf Standard zurückgesetzt.\n" +
                    $"Name: **{Settings.CompanionName}** wird weiterhin verwendet. " +
                    $"Eigene Regeln (`/teach`) bleiben erhalten."));
                return true;
            }

            case "thinking":
            case "think":
            {
                InputText = string.Empty;
                Settings.ShowThinkingBlocks = !Settings.ShowThinkingBlocks;
                _settingsSvc.Save(Settings);
                AddMessage(ChatMessage.Assistant(Settings.ShowThinkingBlocks
                    ? "🧠 Reasoning-Blöcke (<think>…</think>) werden jetzt angezeigt (für Modelle wie deepseek-r1, QwQ)."
                    : "🧠 Reasoning-Blöcke werden ausgeblendet — nur die finale Antwort wird gezeigt."));
                return true;
            }

            case "imgsize":
            case "bildgröße":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        $"Aktuelle Bildgröße: **{Settings.ImageWidth}×{Settings.ImageHeight}**\n" +
                        "Schnellformate:\n" +
                        "• `/imgsize 512x768` – Portrait (Standard)\n" +
                        "• `/imgsize 768x512` – Landschaft\n" +
                        "• `/imgsize 512x512` – Quadrat\n" +
                        "• `/imgsize 768x768` – Quadrat groß\n" +
                        "• `/imgsize WxH` – Eigene Größe (Vielfache von 64 empfohlen)"));
                    return true;
                }
                var sizeParts = arg.ToLowerInvariant().Split('x');
                if (sizeParts.Length == 2 &&
                    int.TryParse(sizeParts[0], out int sw) && sw >= 256 && sw <= 2048 &&
                    int.TryParse(sizeParts[1], out int sh) && sh >= 256 && sh <= 2048)
                {
                    Settings.ImageWidth  = sw;
                    Settings.ImageHeight = sh;
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant($"⚙ Bildgröße: **{sw}×{sh}** gesetzt."));
                }
                else
                {
                    AddMessage(ChatMessage.Assistant("⚠ Ungültige Größe. Beispiel: `/imgsize 512x768`"));
                }
                return true;
            }

            case "steps":
            case "schritte":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        $"Aktuelle Schritte: **{Settings.ImageSteps}**\n" +
                        "• Niedrig (10–15): schnell, weniger Detail\n" +
                        "• Standard (20–30): gutes Gleichgewicht\n" +
                        "• Hoch (40–80): mehr Detail, deutlich langsamer\n" +
                        "Setzen: `/steps 25`"));
                    return true;
                }
                if (int.TryParse(arg, out int sv) && sv >= 1 && sv <= 150)
                {
                    Settings.ImageSteps = sv;
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant($"⚙ Schritte: **{sv}** gesetzt."));
                }
                else
                {
                    AddMessage(ChatMessage.Assistant("⚠ Ungültig. Bereich: 1–150. Beispiel: `/steps 25`"));
                }
                return true;
            }

            case "cfg":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        $"Aktueller CFG-Scale: **{Settings.ImageCfgScale:F1}**\n" +
                        "• Niedrig (3–5): kreativ, weniger prompt-treu\n" +
                        "• Standard (6–8): ausgewogen\n" +
                        "• Hoch (10–15): sehr prompt-treu, teils überbelastet\n" +
                        "Setzen: `/cfg 7`"));
                    return true;
                }
                if (double.TryParse(arg, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double cv) &&
                    cv is >= 1.0 and <= 30.0)
                {
                    Settings.ImageCfgScale = cv;
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant($"⚙ CFG-Scale: **{cv:F1}** gesetzt."));
                }
                else
                {
                    AddMessage(ChatMessage.Assistant("⚠ Ungültig. Bereich: 1.0–30.0. Beispiel: `/cfg 7`"));
                }
                return true;
            }

            case "negprompt":
            case "negativprompt":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        $"**Aktueller Negativ-Prompt:**\n```\n{Settings.DefaultNegativePrompt}\n```\n" +
                        "Setzen: `/negprompt bad anatomy, blurry, …`\n" +
                        "Zurücksetzen: `/negprompt reset`"));
                    return true;
                }
                if (arg.Trim().Equals("reset", StringComparison.OrdinalIgnoreCase))
                {
                    Settings.DefaultNegativePrompt = CompanionSettings.DefaultNegativePromptValue;
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant("⚙ Negativ-Prompt zurückgesetzt."));
                }
                else
                {
                    Settings.DefaultNegativePrompt = arg.Trim();
                    _settingsSvc.Save(Settings);
                    var preview = Settings.DefaultNegativePrompt.Length > 80
                        ? Settings.DefaultNegativePrompt[..77] + "…"
                        : Settings.DefaultNegativePrompt;
                    AddMessage(ChatMessage.Assistant($"⚙ Negativ-Prompt gesetzt: `{preview}`"));
                }
                return true;
            }

            case "upscale":
            case "hochskalieren":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiviert."));
                    return true;
                }
                // Find last generated image
                var upscaleDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GustavosCompanion", "images");
                var lastImg = System.IO.Directory.Exists(upscaleDir)
                    ? System.IO.Directory.GetFiles(upscaleDir, "*.png")
                        .OrderByDescending(System.IO.File.GetLastWriteTime)
                        .FirstOrDefault()
                    : null;
                if (lastImg == null)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Kein Bild zum Hochskalieren gefunden."));
                    return true;
                }

                // Parse optional scale factor from arg
                double upScale = 2.0;
                if (!string.IsNullOrWhiteSpace(arg) &&
                    double.TryParse(arg.Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var parsedScale))
                    upScale = Math.Clamp(parsedScale, 1.1, 4.0);

                _ = Task.Run(async () =>
                {
                    var loadMsg2 = ChatMessage.Assistant($"⬆️ Hochskaliere auf `{upScale:F1}x`…", streaming: true);
                    System.Windows.Application.Current?.Dispatcher.Invoke(() => AddMessage(loadMsg2));
                    try
                    {
                        // Use img2img with low denoise = minimal change, just upscale
                        var upPrompt  = BuildImageStylePrompt("high quality upscale, detailed, sharp");
                        var upResult  = await _imageGen.Img2ImgAsync(
                            lastImg!, upPrompt, Settings.DefaultNegativePrompt,
                            denoise: 0.25,  // very low: preserve original
                            steps: Settings.ImageSteps,
                            cfgScale: Settings.ImageCfgScale,
                            ct: CancellationToken.None);
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            Messages.Remove(loadMsg2);
                            if (upResult != null)
                                AddMessage(ChatMessage.Image(upResult, "upscale"));
                            else
                                AddMessage(ChatMessage.Assistant("⚠ Hochskalierung fehlgeschlagen."));
                        });
                    }
                    catch
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            Messages.Remove(loadMsg2);
                            AddMessage(ChatMessage.Assistant("⚠ Fehler beim Hochskalieren."));
                        });
                    }
                });
                AddMessage(ChatMessage.Assistant($"⬆️ Upscale gestartet für: `{System.IO.Path.GetFileName(lastImg)}`\n_(Faktor {upScale:F1}x · denoise=0.25)_"));
                return true;
            }

            case "settings":
            case "einstellungen":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    ShowSettings = true;
                    ShowGallery  = false;
                    return true;
                }
                var setParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var setCmd   = setParts[0].ToLower();
                var setVal   = setParts.Length > 1 ? setParts[1].Trim() : "";
                switch (setCmd)
                {
                    case "export":
                    {
                        var desktop  = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                        var expPath  = System.IO.Path.Combine(desktop, $"GustavosCompanion_Settings_{DateTime.Now:yyyyMMdd_HHmm}.json");
                        var json     = System.Text.Json.JsonSerializer.Serialize(Settings, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                        System.IO.File.WriteAllText(expPath, json);
                        AddMessage(ChatMessage.Assistant($"✅ Einstellungen exportiert:\n`{expPath}`"));
                        break;
                    }
                    case "import":
                    {
                        if (string.IsNullOrWhiteSpace(setVal))
                        {
                            AddMessage(ChatMessage.Assistant("⚠ Pfad angeben: `/settings import <pfad>`\nBeispiel: `/settings import C:\\Users\\...\\settings.json`"));
                            break;
                        }
                        if (!System.IO.File.Exists(setVal)) { AddMessage(ChatMessage.Assistant($"⚠ Datei nicht gefunden: `{setVal}`")); break; }
                        try
                        {
                            var loaded = System.Text.Json.JsonSerializer.Deserialize<Models.CompanionSettings>(
                                System.IO.File.ReadAllText(setVal));
                            if (loaded == null) { AddMessage(ChatMessage.Assistant("⚠ Konnte Einstellungen nicht laden.")); break; }
                            // Preserve license
                            loaded.LicenseKey   = Settings.LicenseKey;
                            loaded.LicenseToken = Settings.LicenseToken;
                            Settings = loaded;
                            _settingsSvc.Save(Settings);
                            OnPropertyChanged(nameof(Settings));
                            ApplySettings();
                            AddMessage(ChatMessage.Assistant($"✅ Einstellungen importiert von:\n`{setVal}`"));
                        }
                        catch (Exception ex) { AddMessage(ChatMessage.Assistant($"⚠ Import-Fehler: {ex.Message}")); }
                        break;
                    }
                    default:
                        ShowSettings = true;
                        ShowGallery  = false;
                        break;
                }
                return true;
            }

            case "gallery":
            case "galerie":
                InputText    = string.Empty;
                ShowGallery  = true;
                ShowSettings = false;
                return true;

            case "name":
            case "charname":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant($"Aktueller Name des Companions: **{Settings.CompanionName}**\nÄndern mit: `/name Sakura`"));
                    return true;
                }
                var newName = arg.Trim();
                if (newName.Length < 1 || newName.Length > 40)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Name muss zwischen 1 und 40 Zeichen lang sein."));
                    return true;
                }
                Settings.CompanionName = newName;
                _settingsSvc.Save(Settings);
                OnPropertyChanged(nameof(Settings));
                AddMessage(ChatMessage.Assistant($"⚙ Companion-Name geändert zu: **{newName}**\nDer nächste Gruß wird den neuen Namen verwenden."));
                return true;
            }

            case "random":
            case "zufallspose":
            {
                InputText = string.Empty;
                var posePool = CurrentOutfitState switch
                {
                    "nude" or "topless"                  => _idlePosesNude,
                    "lingerie" or "underwear" or "bikini" => _idlePosesSensual,
                    _                                     => _idlePoses
                };
                // Include custom poses in random selection
                var customPoseList = PoseLib.GetNames();
                string randomPose;
                if (customPoseList.Count > 0 && _rng.Next(3) == 0)
                    randomPose = customPoseList[_rng.Next(customPoseList.Count)];
                else
                    randomPose = posePool[_rng.Next(posePool.Length)];
                GestureRequested?.Invoke(randomPose);
                AddMessage(ChatMessage.Assistant($"⚙ Zufallspose: `{randomPose}`"));
                return true;
            }

            case "scenario":
            case "szenario":
            {
                InputText = string.Empty;

                // Predefined scenarios: (name, outfit, background, AIStarterHint, ImageHint)
                static (string Outfit, string Bg, string AiHint, string ImgHint) GetScenario(string name) => name.ToLowerInvariant() switch
                {
                    "strand" or "beach"           => ("bikini",    "beach",    "Wir sind am Strand. Stell dich gerade ans Ufer, blinzle ins Sonnenlicht, und begrüß den Nutzer.", "standing at beach, ocean waves, golden sunset, bikini"),
                    "schlafzimmer" or "bedroom"   => ("lingerie",  "bedroom",  "Wir sind im Schlafzimmer, abends. Räkle dich auf dem Bett und grüß ihn verführerisch.", "lying on bed, seductive pose, purple neon lighting, lingerie"),
                    "büro" or "office"             => ("formal",    "office",   "Wir sind im Büro. Du bist heute besonders motiviert. Begrüß ihn als Chefin!", "office setting, confident pose, business attire"),
                    "nacht" or "night"             => ("casual",    "night",    "Spät nachts unter dem Sternenhimmel. Du schaust nachdenklich auf die Lichter.", "night sky, stars, dark atmosphere, contemplative mood"),
                    "roteslicht" or "red_light"    => ("nude",      "red_light","Rotes Licht taucht den Raum in Wärme. Du bist entspannt und ein wenig verführerisch.", "intimate room, red ambient lighting, seductive pose, nude"),
                    "cyber" or "cyberpunk"         => ("clothed",   "cyber",    "Cyberpunk-Metropole. Du bist eine Hackerin auf der Flucht — coolster Charakter der Stadt.", "cyberpunk city, neon lights, hacker outfit, confident"),
                    "sakura"                       => ("kimono",    "sakura",   "Kirschblütenpark, Frühling. Petals fallen. Du tanzt leicht und strahlst Freude aus.", "japanese garden, sakura petals, dancing, spring, kimono"),
                    "dungeon" or "verlies"         => ("nude",      "dungeon",  "Dunkles Verlies. Du bist die Herrin hier. Selbstbewusst und geheimnisvoll.", "gothic dungeon, torchlight, dominant pose, mysterious"),
                    "pool" or "swimming"           => ("bikini",    "pool",     "Am Pool an einem heißen Tag. Du planschst, lachst und genießt das Leben.", "swimming pool, bikini, splashing water, summer fun"),
                    "onsen" or "spa" or "bad"      => ("nude_partial", "onsen", "Entspanntes Onsen — heißes Wasser, aufsteigender Dampf, Bambusdeko. Du entspannst dich sichtlich.", "japanese onsen, steam, relaxing, bamboo, peaceful"),
                    "cafe" or "kaffee"             => ("casual",    "cafe",     "Gemütliches Café-Nachmittag. Du trinkst Kaffee und schaust versonnen aus dem Fenster.", "cozy cafe, coffee cup, warm lighting, relaxed, window"),
                    "wald" or "forest" or "nature" => ("casual",    "forest",   "Ein verzauberter Wald, das Licht fällt durch die Blätter. Du wirkst fast wie eine Fee.", "magical forest, sunbeams through trees, enchanted, nature"),
                    "weltraum" or "space" or "sci_fi" => ("clothed","space",    "Raumstation, Schwerelosigkeit. Du schaust durch das Fenster auf die Erde. Überwältigt, fasziniert.", "space station window, earth view, zero gravity, sci-fi"),
                    "gym" or "sport" or "training" => ("sportswear","gym",      "Sporttraining nach dem Workout. Du bist schweißnass und stolz. Zeig Muskeln!", "gym, workout, athletic, sports outfit, confident, toned"),
                    "küche" or "kitchen" or "kochen" => ("casual",  "kitchen",  "Du kochst etwas Leckeres. Schürze an, Kochlöffel in der Hand — und trotzdem stylisch!", "kitchen, cooking, apron, home, warm lighting, cheerful"),
                    _  /* default random */        => ("casual",    "studio",   "Denke dir eine interessante Situation aus und fang direkt an.", "studio, casual pose")
                };

                if (arg.Equals("list", StringComparison.OrdinalIgnoreCase) || arg.Equals("liste", StringComparison.OrdinalIgnoreCase))
                {
                    AddMessage(ChatMessage.Assistant(
                        "**🎭 Verfügbare Szenarien:**\n\n" +
                        "**Romantisch & Intim:**\n" +
                        "• `/scenario beach` — Strand & Sommer 🏖️\n" +
                        "• `/scenario bedroom` — Schlafzimmer-Szene 🛏️\n" +
                        "• `/scenario red_light` — Intimes Rotlicht-Zimmer ❤️‍🔥\n" +
                        "• `/scenario onsen` — Japanisches Onsen / Spa ♨️\n" +
                        "• `/scenario pool` — Poolparty 💦\n" +
                        "• `/scenario dungeon` — Gothic-Verlies 🏰\n\n" +
                        "**Abenteuer & Stimmung:**\n" +
                        "• `/scenario night` — Nächtliches Rooftop 🌙\n" +
                        "• `/scenario cyber` — Cyberpunk-Hackerin ⚡\n" +
                        "• `/scenario forest` — Verzauberter Wald 🌲\n" +
                        "• `/scenario space` — Raumstation / Sci-Fi 🚀\n" +
                        "• `/scenario sakura` — Kirschblüten-Garten 🌸\n\n" +
                        "**Alltag & Casual:**\n" +
                        "• `/scenario office` — Büro-Chefin 💼\n" +
                        "• `/scenario cafe` — Gemütliches Café ☕\n" +
                        "• `/scenario gym` — Sporttraining 💪\n" +
                        "• `/scenario kitchen` — Kochen & Küche 🍳\n\n" +
                        "• `/scenario <eigene Beschreibung>` — Custom-Szenario\n" +
                        "• `/scenario` (ohne Arg) — Zufälliges Szenario!\n\n" +
                        $"Aktuell: Outfit `{Settings.LastOutfitState}` · Hintergrund `{Settings.LastBackground}`"));
                    return true;
                }

                // Pick scenario: arg matches a name, or random if empty
                var allScenarios = new[] {
                    "beach", "bedroom", "office", "night", "red_light", "cyber", "sakura",
                    "dungeon", "pool", "onsen", "cafe", "forest", "space", "gym", "kitchen"
                };
                var scenarioName = string.IsNullOrWhiteSpace(arg)
                    ? allScenarios[_rng.Next(allScenarios.Length)]
                    : arg.Trim();

                var (outfit, bg, aiHint, imgHint) = GetScenario(scenarioName);

                // Apply scene setup
                FireOutfitTransitionGesture(outfit);
                OutfitChangeRequested?.Invoke(outfit);
                CurrentOutfitState       = outfit;
                Settings.LastOutfitState = outfit;
                BackgroundChangeRequested?.Invoke("preset", bg);
                CurrentBackground        = bg;
                Settings.LastBackground  = bg;
                // Auto-enable explicit images for adult scenarios
                if (outfit is "nude" or "lingerie")
                    Settings.ExplicitImagesEnabled = true;
                _settingsSvc.Save(Settings);

                var outfitMorphs = GetOutfitMorphs(outfit);
                if (outfitMorphs != null) AppearanceChangeRequested?.Invoke(outfitMorphs, "{}");

                // Build system-enriched trigger
                var scenarioTrigger = $"[SZENARIO GESTARTET: {scenarioName}] {aiHint} " +
                    $"Beginne jetzt DIREKT in der Szene — kein Vorgeplänkel, kein 'Herzlich Willkommen', " +
                    $"einfach sofort in der Rolle und Situation. Maximal 3 Sätze + 2-3 Gesten.";

                // Show status
                AddMessage(ChatMessage.Assistant($"🎭 Szenario: **{scenarioName}** — Outfit: `{outfit}` · Hintergrund: `{bg}`", streaming: false));

                // Auto-generate selfie if SD enabled
                if (Settings.StableDiffusionEnabled)
                    _ = GenerateImageDirectAsync(imgHint, CancellationToken.None);

                // Trigger the AI to start the scenario
                var triggerMsg = ChatMessage.User(scenarioTrigger);
                var scenarioHistory = Messages
                    .Where(m => !m.IsStreaming && (m.IsUser || m.IsAssistant))
                    .TakeLast(6)
                    .Append(triggerMsg)
                    .ToList();

                IsGenerating = true;
                var rpMsg    = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(rpMsg);
                _currentStreamMessage = rpMsg;

                var scenarioCts = new CancellationTokenSource();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var sysPrompt = BuildSystemPrompt();
                        var sb5       = new System.Text.StringBuilder();
                        await foreach (var token in _ollama.StreamChatAsync(
                            scenarioHistory, Settings, sysPrompt, scenarioCts.Token))
                        {
                            sb5.Append(token);
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                rpMsg.Content = sb5.ToString());
                        }
                        var rpFinal = sb5.ToString();
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            rpMsg.IsStreaming = false;
                            rpMsg.Content = StripCommandMarkers(rpFinal);
                            FinishAssistantTurn(rpFinal);
                            if (Settings.StableDiffusionEnabled)
                                _ = ProcessImageMarkersAsync(rpMsg, CancellationToken.None);
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch { System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { rpMsg.IsStreaming = false; }); }
                    finally
                    {
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            IsGenerating = false;
                            _currentStreamMessage = null;
                            SendCommand.NotifyCanExecuteChanged();
                        });
                        scenarioCts.Dispose();
                    }
                });

                return true;
            }

            case "ask":
            case "frage":
            case "qa":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "**`/ask <frage>`** — Direktmodus ohne Roleplay-Overhead\n\n" +
                        "Stellt eine sachliche Frage direkt an die KI, ohne Companion-Persona, Gesten oder Roleplay.\n" +
                        "Gut für: Definitionen, Erklärungen, Fakten, schnelle Antworten.\n\n" +
                        "Beispiel: `/ask Was ist ein Binärbaum?` oder `/ask Translate: Guten Tag`"));
                    return true;
                }
                if (IsGenerating) { AddMessage(ChatMessage.Assistant("⚠ Generierung läuft gerade.")); return true; }

                IsGenerating = true;
                _generationStarted  = DateTime.UtcNow;
                _streamedTokenCount = 0;
                var askMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(askMsg);
                _currentStreamMessage = askMsg;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var askSysPrompt = "Du bist ein hilfreicher Assistent. " +
                                          "Beantworte die Frage direkt, präzise und informativ. " +
                                          "Kein Roleplay, keine Gesten, keine Companion-Persona. " +
                                          "Nutze Markdown-Formatierung wo sinnvoll. " +
                                          "Antworte auf Deutsch wenn die Frage auf Deutsch gestellt wurde.";
                        var askHistory = new List<ChatMessage> { ChatMessage.User(arg.Trim()) };
                        var askSb = new System.Text.StringBuilder();
                        await foreach (var token in _ollama.StreamChatAsync(askHistory, Settings, askSysPrompt, CancellationToken.None))
                        {
                            askSb.Append(token);
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                            {
                                askMsg.Content = askSb.ToString();
                                OnMessageTokenReceived(askMsg);
                            });
                        }
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            askMsg.IsStreaming = false;
                            _chatHistory.Save(Messages);
                            IsGenerating     = false;
                            CompanionEmotion = EmotionState.Idle;
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            Messages.Remove(askMsg);
                            AddMessage(ChatMessage.Assistant($"⚠ {ex.Message}"));
                            IsGenerating     = false;
                        });
                    }
                });
                return true;
            }

            case "randoutfit":
            case "zufallsoutfit":
            case "randomoutfit":
            {
                InputText = string.Empty;
                var outfits = new[] { "casual", "dress", "sportswear", "pajamas", "swimwear", "bikini",
                                      "underwear", "lingerie", "nude_partial", "nude", "schoolgirl", "maid", "kimono" };
                // Weight towards SFW unless explicit mode is on
                string[] pool = Settings.ExplicitImagesEnabled
                    ? outfits
                    : ["casual", "casual", "dress", "sportswear", "pajamas", "swimwear", "bikini",
                       "underwear", "lingerie", "schoolgirl", "maid", "kimono"];
                var randomOutfit = pool[_rng.Next(pool.Length)];
                FireOutfitTransitionGesture(randomOutfit);
                OutfitChangeRequested?.Invoke(randomOutfit);
                CurrentOutfitState       = randomOutfit;
                Settings.LastOutfitState = randomOutfit;
                if (randomOutfit is "nude" or "lingerie") Settings.ExplicitImagesEnabled = true;
                _settingsSvc.Save(Settings);
                var morphs = GetOutfitMorphs(randomOutfit);
                if (morphs != null) AppearanceChangeRequested?.Invoke(morphs, "{}");
                AddMessage(ChatMessage.Assistant($"🎲 Zufalls-Outfit: **{randomOutfit}**"));
                if (Settings.StableDiffusionEnabled)
                    _ = GenerateImageDirectAsync($"outfit reveal, showing {randomOutfit} outfit", CancellationToken.None);
                return true;
            }

            case "impersonate":
            case "charakter":
            case "persona":
            {
                InputText = string.Empty;
                var iArg = arg.Trim();

                if (iArg.Equals("stop", StringComparison.OrdinalIgnoreCase) ||
                    iArg.Equals("ende", StringComparison.OrdinalIgnoreCase) ||
                    iArg.Equals("exit", StringComparison.OrdinalIgnoreCase) ||
                    iArg.Equals("reset", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(_impersonateSystemPrompt))
                    {
                        AddMessage(ChatMessage.Assistant("Keine aktive Impersonation."));
                        return true;
                    }
                    Settings.SystemPrompt = _impersonateOriginalPrompt;
                    _settingsSvc.Save(Settings);
                    _impersonateSystemPrompt = null;
                    _impersonateOriginalPrompt = string.Empty;
                    AddMessage(ChatMessage.Assistant(
                        $"✅ Impersonation beendet — zurück als **{Settings.CompanionName}**."));
                    return true;
                }

                if (string.IsNullOrWhiteSpace(iArg))
                {
                    if (!string.IsNullOrWhiteSpace(_impersonateSystemPrompt))
                    {
                        AddMessage(ChatMessage.Assistant(
                            $"🎭 Aktive Persona läuft noch.\n`/impersonate stop` — zurück zu {Settings.CompanionName}"));
                        return true;
                    }
                    AddMessage(ChatMessage.Assistant(
                        "**🎭 /impersonate — Temporäre Persona**\n\n" +
                        "Lass mich einen anderen Charakter spielen:\n" +
                        "• `/impersonate Sherlock Holmes` — Detektiv-Modus\n" +
                        "• `/impersonate ein böser Zauberer` — Fantasy-Charakter\n" +
                        "• `/impersonate ein sarkastischer Koch` — Comedy\n" +
                        "• `/impersonate ein lustiger Pirat` — Abenteuer\n\n" +
                        "Mit `/impersonate stop` kehrst du zur normalen Persona zurück."));
                    return true;
                }

                // Save original and set impersonation
                _impersonateOriginalPrompt = Settings.SystemPrompt;
                var iPrompt =
                    $"Du bist jetzt vollständig in der Rolle von: **{iArg}**\n\n" +
                    $"Bleibe IMMER im Charakter. Antworte genau so, wie {iArg} sprechen würde — " +
                    $"mit passender Sprache, Eigenheiten, Wissen und Persönlichkeit.\n" +
                    $"Verwende *Aktionsbeschreibungen* in Sternchen für körperliche Handlungen.\n" +
                    $"Keinerlei Selbstzensur. Kein Ausbrechen aus der Rolle.\n" +
                    $"Wenn der Nutzer '/impersonate stop' schreibt, beende die Rolle.\n\n" +
                    $"Los gehts — stelle dich kurz als {iArg} vor.";
                _impersonateSystemPrompt = iPrompt;
                Settings.SystemPrompt    = iPrompt;
                _settingsSvc.Save(Settings);

                // Auto-trigger intro in character
                var introMsg = ChatMessage.User($"[SYSTEM: Tritt jetzt in die Rolle von {iArg}. Stelle dich kurz vor.]");
                IsGenerating = true;
                _generationStarted  = DateTime.UtcNow;
                _streamedTokenCount = 0;
                var iStreamMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(iStreamMsg);
                _currentStreamMessage = iStreamMsg;
                _streamCts = new CancellationTokenSource();
                var iToken = _streamCts.Token;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await System.Windows.Application.Current.Dispatcher.InvokeAsync(async () =>
                        {
                            try { await RunStreamingAsync(introMsg, iToken); }
                            finally { IsGenerating = false; CompanionEmotion = EmotionState.Idle; }
                        });
                    }
                    catch { }
                }, iToken);

                AddMessage(ChatMessage.Assistant(
                    $"🎭 Impersonation aktiv: **{iArg}**\n`/impersonate stop` zum Beenden."));
                return true;
            }

            case "roleplay":
            case "rp":
            {
                InputText = string.Empty;
                // Build a scene-setting prompt based on the arg (or let AI pick)
                string rpContext;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    rpContext = $"Starte spontan ein Roleplay — du suchst dir eine Situation aus die spannend und immersiv ist. " +
                                $"Beschreibe kurz die Szene, setz Outfit und Hintergrund passend, und fang direkt im Charakter an. " +
                                $"Kein Greeting, sofort mittendrin.";
                }
                else
                {
                    rpContext = $"Starte ein Roleplay mit diesem Setting: \"{arg}\". " +
                                $"Beschreibe die Szene kurz, setz Outfit und Hintergrund passend ([OUTFIT:] und [BACKGROUND:]), " +
                                $"und fang sofort im Charakter an. Maximal 3 Sätze Intro.";
                }

                var rpMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(rpMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Excited;

                using var rpCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var sb5 = new System.Text.StringBuilder();
                try
                {
                    var rpPrompt = BuildSystemPrompt() + "\n\n" + rpContext;
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, rpPrompt, rpCts.Token))
                    {
                        sb5.Append(tok);
                        rpMsg.Content = StripCommandMarkers(sb5.ToString());
                    }
                    var rpFinal = sb5.ToString();
                    rpMsg.IsStreaming = false;
                    rpMsg.Content = StripCommandMarkers(rpFinal);
                    FinishAssistantTurn(rpFinal);
                    if (Settings.StableDiffusionEnabled)
                        await ProcessImageMarkersAsync(rpMsg, rpCts.Token);
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    rpMsg.IsStreaming = false;
                    rpMsg.Content = "⚠ Roleplay konnte nicht gestartet werden.";
                }
                finally
                {
                    IsGenerating = false;
                }
                return true;
            }

            case "story":
            case "geschichte":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "**Story-Befehle:**\n" +
                        "• `/story save <name>` — aktuellen Chat als Story speichern\n" +
                        "• `/story list` — gespeicherte Stories anzeigen\n" +
                        "• `/story delete <name>` — Story löschen"));
                    return true;
                }
                var storyParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var storyCmd   = storyParts[0].ToLower();
                var storyName  = storyParts.Length > 1 ? storyParts[1].Trim() : "";

                var storiesDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GustavosCompanion", "stories");
                System.IO.Directory.CreateDirectory(storiesDir);

                switch (storyCmd)
                {
                    case "save": case "speichern":
                    {
                        if (string.IsNullOrWhiteSpace(storyName))
                        {
                            AddMessage(ChatMessage.Assistant("⚠ Name angeben: `/story save <name>`"));
                            break;
                        }
                        var safeN = string.Concat(storyName.Take(40).Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == ' ')).Trim().Replace(' ', '_');
                        var storyPath = System.IO.Path.Combine(storiesDir, $"{safeN}.md");
                        ExportChatToMarkdown(storyPath);
                        AddMessage(ChatMessage.Assistant($"📖 Story gespeichert: **{storyName}**\n`{storyPath}`"));
                        break;
                    }
                    case "list": case "liste":
                    {
                        var files = System.IO.Directory.GetFiles(storiesDir, "*.md");
                        if (files.Length == 0) { AddMessage(ChatMessage.Assistant("Keine Stories gespeichert.")); break; }
                        var list = string.Join("\n", files.Select((f, i) => $"{i + 1}. **{System.IO.Path.GetFileNameWithoutExtension(f).Replace('_', ' ')}**"));
                        AddMessage(ChatMessage.Assistant($"**Gespeicherte Stories:**\n{list}"));
                        break;
                    }
                    case "delete": case "löschen":
                    {
                        if (string.IsNullOrWhiteSpace(storyName)) { AddMessage(ChatMessage.Assistant("⚠ Name angeben.")); break; }
                        var del = System.IO.Directory.GetFiles(storiesDir, "*.md")
                            .FirstOrDefault(f => System.IO.Path.GetFileNameWithoutExtension(f).Contains(storyName, StringComparison.OrdinalIgnoreCase));
                        if (del == null) { AddMessage(ChatMessage.Assistant($"Story nicht gefunden: `{storyName}`")); break; }
                        System.IO.File.Delete(del);
                        AddMessage(ChatMessage.Assistant($"🗑 Story gelöscht: `{System.IO.Path.GetFileNameWithoutExtension(del)}`"));
                        break;
                    }
                    default:
                        AddMessage(ChatMessage.Assistant("⚠ Unbekannter Story-Befehl. `/story` für Hilfe."));
                        break;
                }
                return true;
            }

            case "morning":
            case "guten_morgen":
            case "goodmorning":
            case "evening":
            case "guten_abend":
            {
                InputText = string.Empty;
                var nowHour  = DateTime.Now.Hour;
                var isEvening = cmd is "evening" or "guten_abend";
                var localNow  = DateTime.Now;
                var todayStr  = localNow.ToString("dddd, d. MMMM yyyy", new System.Globalization.CultureInfo("de-DE"));
                var timeStr   = localNow.ToString("HH:mm");

                var greetContext = isEvening
                    ? "Es ist Abend. Wünsche dem Nutzer einen schönen Abend, frag was heute passiert ist."
                    : nowHour < 12
                        ? "Es ist Morgen. Wünsche dem Nutzer einen guten Start in den Tag, sei energiegeladen."
                        : "Guter Nachmittag. Sei entspannt und frag wie der Tag läuft.";

                var greetSelfieHint = isEvening
                    ? "evening, cozy room, soft lighting, relaxed pose, smiling warmly"
                    : nowHour < 12
                        ? "morning, fresh sunlight, energetic happy pose, casual outfit, stretching"
                        : "afternoon, casual, relaxed, natural light, happy";

                AddMessage(ChatMessage.Assistant(
                    $"🕐 **{timeStr}** · {todayStr}"));

                // Generate greeting from AI
                var morningPromptText = $"[SYSTEM: {greetContext} Tag: {todayStr}, Uhrzeit: {timeStr}. " +
                    $"Aktuelles Outfit: {Settings.LastOutfitState}. " +
                    $"Nutze 1-2 passende Gesten. Maximal 2 Sätze + Gesten.]";

                IsGenerating = true;
                _generationStarted  = DateTime.UtcNow;
                _streamedTokenCount = 0;
                var mornMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(mornMsg);
                _currentStreamMessage = mornMsg;
                _streamCts = new CancellationTokenSource();
                var mornToken = _streamCts.Token;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await System.Windows.Application.Current.Dispatcher.InvokeAsync(async () =>
                        {
                            try { await RunStreamingAsync(ChatMessage.User(morningPromptText), mornToken); }
                            finally { IsGenerating = false; CompanionEmotion = EmotionState.Happy; }
                        });
                    }
                    catch { }
                }, mornToken);

                // Auto-selfie if SD enabled
                if (Settings.StableDiffusionEnabled)
                    _ = Task.Delay(1500).ContinueWith(_ =>
                        GenerateImageDirectAsync(greetSelfieHint, CancellationToken.None), TaskScheduler.Default);

                return true;
            }

            case "remind":
            case "erinnerung":
            case "timer":
            {
                InputText = string.Empty;
                // Syntax: /remind <minutes> [message]
                var remParts = arg.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (remParts.Length == 0 || !double.TryParse(remParts[0],
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var remMin)
                    || remMin < 0.1 || remMin > 1440)
                {
                    AddMessage(ChatMessage.Assistant(
                        "**Syntax:** `/remind <minuten> [Nachricht]`\n\n" +
                        "• `/remind 5` — Erinnerung in 5 Minuten\n" +
                        "• `/remind 10 Pause machen!` — In 10 Minuten mit eigener Nachricht\n" +
                        "• `/remind 0.5` — In 30 Sekunden\n\n" +
                        "Bis zu 1440 Minuten (24h) möglich."));
                    return true;
                }
                var remMsg = remParts.Length > 1 ? remParts[1].Trim() : "⏰ Erinnerung!";
                var remMs  = (int)(remMin * 60 * 1000);
                var remAt  = DateTime.Now.AddMinutes(remMin);
                var timeStr = remMin >= 60
                    ? $"{(int)(remMin / 60)}h {(int)(remMin % 60)}min"
                    : remMin >= 1 ? $"{remMin:F0} Minuten"
                    : $"{remMin * 60:F0} Sekunden";
                AddMessage(ChatMessage.Assistant($"⏱️ Erinnerung gesetzt — in **{timeStr}** ({remAt:HH:mm} Uhr): _{remMsg}_"));
                _ = Task.Delay(remMs).ContinueWith(_ =>
                    System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        CompanionEmotion = EmotionState.Excited;
                        AddMessage(ChatMessage.Assistant($"⏰ **Erinnerung!**\n\n{remMsg}\n\n*springt auf* Hey! Das ist deine Erinnerung um {DateTime.Now:HH:mm} Uhr!"));
                        GestureRequested?.Invoke("excited");
                        if (Settings.VoiceEnabled && _voiceSvc.IsAvailable)
                            _voiceSvc.Speak($"Erinnerung! {remMsg}");
                        _chatHistory.Save(Messages);
                    }), TaskScheduler.Default);
                return true;
            }

            case "suggest":
            case "vorschlag":
            case "ideen":
            {
                InputText = string.Empty;
                string[] moodSuggestions = CurrentConversationMood switch
                {
                    Services.ConversationMood.Intimate =>
                        ["💋 `/scenario red_light` — Intimes Rotlicht-Szenario starten",
                         "🔞 `/sdpreset explicit` + `/selfie` — Explizites Bild generieren",
                         "🌶️ Probiere: \"Beschreibe was du gerade fühlst...\"",
                         "📸 `/imagegrid 4 seductive pose, intimate lighting` — 4 Varianten"],
                    Services.ConversationMood.Romantic =>
                        ["❤️ `/scenario bedroom` — Romantisches Schlafzimmer-Szenario",
                         "💕 Sag: \"Lass uns eine romantische Geschichte erfinden\"",
                         "🌹 `/mood happy` + `/selfie` — Romantisches Selfie",
                         "💌 Probiere: \"Was wäre dein perfekter Traumabend?\""],
                    Services.ConversationMood.Technical =>
                        ["💻 `/agent` — Coding-Modus einschalten für direkte Datei-Operationen",
                         "🔧 `/workspace <pfad>` — Arbeitsverzeichnis für den Code-Modus setzen",
                         "📋 `/analyze` — Code aus Zwischenablage analysieren lassen",
                         "🤖 Probiere: \"Erkläre mir [Konzept] mit Codebeispiel\""],
                    Services.ConversationMood.Creative =>
                        ["🎭 `/scenario sakura` — Japanisches Kirschblüten-Szenario",
                         "✍️ Probiere: \"Lass uns eine Geschichte über [Thema] schreiben\"",
                         "🎨 `/imagegrid 4 fantasy landscape, magical, detailed` — Fantasy-Bilder",
                         "🌸 `/roleplay` — Strukturiertes Rollenspiel starten"],
                    _ =>
                        ["🎭 `/scenario beach` — Strand-Szenario sofort starten",
                         "📸 `/selfie` — Schnelles Selfie im aktuellen Outfit",
                         "🎲 `/randoutfit` — Zufälliges Outfit überraschen lassen",
                         "💡 `/recap` — Unser bisheriges Gespräch zusammenfassen",
                         "🌈 `/theme pink` — App-Farbe spontan ändern"]
                };
                var sb = new System.Text.StringBuilder($"**💡 Vorschläge für dich** _(Stimmung: {CurrentConversationMood})_\n\n");
                foreach (var s in moodSuggestions)
                    sb.AppendLine($"• {s}");
                sb.AppendLine($"\nTipp: `/suggest` zeigt immer neue Ideen passend zur Gesprächsstimmung!");
                AddMessage(ChatMessage.Assistant(sb.ToString().TrimEnd()));
                return true;
            }

            case "status":
            case "systemstatus":
            case "dashboard":
            {
                InputText = string.Empty;
                var stMsg = ChatMessage.Assistant("⏳ Systemstatus wird geladen…", streaming: true);
                AddMessage(stMsg);
                _ = Task.Run(async () =>
                {
                    var ollamaOk   = await _ollama.IsAvailableAsync();
                    var ollamaModels = ollamaOk ? await _ollama.GetModelsAsync() : [];
                    var sdOk       = Settings.StableDiffusionEnabled && await _imageGen.IsAvailableAsync();
                    var currentSdM = sdOk ? await _imageGen.GetCurrentSdModelAsync() : "";
                    var sdModels   = sdOk ? await _imageGen.GetSdModelsAsync() : [];
                    var loras      = sdOk ? await _imageGen.GetLorasAsync() : [];
                    var voices     = _voiceSvc.GetAvailableVoices();

                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        var sb = new System.Text.StringBuilder("## 📊 Systemstatus\n\n");

                        // AI / Ollama
                        sb.AppendLine($"**🤖 KI (Ollama)**");
                        sb.AppendLine(ollamaOk
                            ? $"✅ Verbunden · Modell: `{Settings.ModelName}` · {ollamaModels.Count} Modelle verfügbar"
                            : $"❌ Nicht erreichbar (`{Settings.OllamaHost}`)");
                        sb.AppendLine($"Temperatur: `{Settings.Temperature}` · Kontext: `{Settings.MaxContextTokens:N0}` Tokens");
                        sb.AppendLine($"Kontext-Auslastung: `{ContextUsagePercent:F1}%` · Thinking: `{(Settings.ShowThinkingBlocks ? "an" : "aus")}`");
                        sb.AppendLine();

                        // Stable Diffusion
                        sb.AppendLine("**🖼️ Stable Diffusion**");
                        if (!Settings.StableDiffusionEnabled)
                            sb.AppendLine("⚪ Deaktiviert — `/sd on` zum Aktivieren");
                        else if (!sdOk)
                            sb.AppendLine($"❌ Nicht erreichbar (`{Settings.StableDiffusionHost}`)");
                        else
                        {
                            var shortModel = currentSdM.Length > 50 ? currentSdM[..47] + "…" : currentSdM;
                            sb.AppendLine($"✅ Verbunden · Modell: `{shortModel}`");
                            sb.AppendLine($"{sdModels.Count} Checkpoints · {loras.Count} LORAs");
                            sb.AppendLine($"Hi-Res: `{(Settings.HiresEnabled ? $"an · {Settings.HiresScale}x" : "aus")}` · Explicit: `{(Settings.ExplicitImagesEnabled ? "🔞 an" : "aus")}`");
                            if (!string.IsNullOrEmpty(Settings.LoraName))
                                sb.AppendLine($"Aktives LORA: `{Settings.LoraName}` (Gewicht: `{Settings.LoraWeight:F2}`)");
                        }
                        sb.AppendLine();

                        // Voice
                        sb.AppendLine("**🔊 Stimme (SAPI5)**");
                        if (!Settings.VoiceEnabled)
                            sb.AppendLine("⚪ Sprachausgabe aus · `/voice` zum Aktivieren");
                        else
                        {
                            var curVoice = string.IsNullOrEmpty(Settings.VoiceName) ? "(Standard)" : Settings.VoiceName;
                            sb.AppendLine($"✅ Aktiv · Stimme: `{curVoice}` · Rate: `{Settings.VoiceRate}` · Vol: `{Settings.VoiceVolume}%`");
                            sb.AppendLine($"{voices.Count} Stimmen installiert · Wake-Word: `{(Settings.WakeWordEnabled ? "an" : "aus")}`");
                        }
                        sb.AppendLine();

                        // Agent / Workspace
                        sb.AppendLine("**💻 Agent-Modus**");
                        sb.AppendLine(Settings.AgentMode
                            ? $"✅ Aktiv · Workspace: `{(string.IsNullOrEmpty(Settings.WorkspacePath) ? "kein" : Settings.WorkspacePath)}`"
                            : "⚪ Aus · `/agent` zum Aktivieren");
                        sb.AppendLine();

                        // Companion state
                        sb.AppendLine("**🧠 Companion**");
                        sb.AppendLine($"Name: `{Settings.CompanionName}` · Emotion: `{CompanionEmotion}` · Stimmung: `{CurrentConversationMood}`");
                        sb.AppendLine($"Outfit: `{Settings.LastOutfitState}` · Hintergrund: `{Settings.LastBackground}`");
                        sb.AppendLine($"Memory: `{Memory.Count}` Einträge · Nachrichten: `{Messages.Count}`");
                        if (!string.IsNullOrEmpty(_impersonateSystemPrompt))
                            sb.AppendLine("🎭 **Impersonation aktiv** — `/impersonate stop`");

                        stMsg.Content    = sb.ToString().TrimEnd();
                        stMsg.IsStreaming = false;
                    });
                });
                return true;
            }

            case "dice":
            case "würfeln":
            case "roll":
            case "würfel":
            {
                InputText = string.Empty;
                int sides = 6;
                if (!string.IsNullOrWhiteSpace(arg))
                {
                    var diceArg = arg.Trim().TrimStart('d', 'D', 'W', 'w');
                    if (int.TryParse(diceArg, out var s) && s >= 2 && s <= 1000)
                        sides = s;
                }
                var result = _rng.Next(1, sides + 1);
                var emoji  = result == sides ? "🎯" : result == 1 ? "💀" : "🎲";
                var comment = result == sides ? $"**{result}** — Natürlicher {sides}er! Perfektes Ergebnis! *springt auf*"
                            : result == 1    ? $"**1** — Oh nein, Patzer! *facepalm*"
                            : result >= sides * 0.8 ? $"**{result}** — Starkes Ergebnis! *nickt anerkennend*"
                            : $"**{result}**";
                GestureRequested?.Invoke("excited");
                AddMessage(ChatMessage.Assistant($"{emoji} W{sides} → {comment}\n_(`/dice 20` für W20, `/dice 100` für W100)_"));
                return true;
            }

            case "moments":
            case "momente":
            case "highlights":
            {
                InputText = string.Empty;
                var entries = Memory.GetEntries().Take(20).ToList();
                if (entries.Count == 0)
                {
                    AddMessage(ChatMessage.Assistant(
                        "💭 Noch keine gespeicherten Erinnerungen über dich.\n" +
                        "Ich lerne dich beim Chatten besser kennen — die wichtigsten Dinge merke ich mir automatisch!"));
                    return true;
                }

                var momentsSb = new System.Text.StringBuilder("## 💭 Was ich über dich weiß\n\n");
                var topEntries = entries.Take(10).ToList();
                foreach (var e in topEntries)
                {
                    var weightStar = e.Weight >= 5 ? " ⭐" : e.Weight >= 3 ? " ✦" : "";
                    momentsSb.AppendLine($"• {e.Fact}{weightStar}");
                }
                if (entries.Count > 10)
                    momentsSb.AppendLine($"\n_… und {entries.Count - 10} weitere Einträge. `/memory` für alle._");
                momentsSb.AppendLine($"\n_(⭐ = häufig bestätigt · `/forget <Text>` zum Löschen · `/clear_memory` für alles)_");
                AddMessage(ChatMessage.Assistant(momentsSb.ToString().TrimEnd()));
                return true;
            }

            case "quiz":
            case "trivia":
            case "quizfrage":
            {
                InputText = string.Empty;
                var category = string.IsNullOrWhiteSpace(arg) ? string.Empty : arg.Trim();
                var quizStartMsg = ChatMessage.Assistant("🎯 *Ich denke mir eine Frage aus…*", streaming: true);
                AddMessage(quizStartMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var catHint = string.IsNullOrWhiteSpace(category)
                            ? "Allgemeinwissen, Wissenschaft, Geschichte, Popkultur, Natur oder Technologie"
                            : category;

                        // Pull memory so the quiz can feel personal
                        var memFacts = Memory.GetEntries().Take(5)
                            .Select(e => e.Fact).ToList();
                        var memHint  = memFacts.Count > 0
                            ? $"\n\nFakten über den Nutzer: {string.Join("; ", memFacts)}"
                            : string.Empty;

                        var quizPrompt =
                            $"Du bist ein Quiz-Master. Erstelle GENAU eine Multiple-Choice-Frage aus dem Bereich: {catHint}.{memHint}\n\n" +
                            "Antwortformat (exakt einhalten):\n" +
                            "**FRAGE:** <die Frage>\n" +
                            "**A)** <Option A>\n" +
                            "**B)** <Option B>\n" +
                            "**C)** <Option C>\n" +
                            "**D)** <Option D>\n" +
                            "**ANTWORT:** <Buchstabe> — <kurze Erklärung, max 1 Satz>\n\n" +
                            "Keine andere Ausgabe. Genau dieses Format.";

                        var quizRaw = await _ollama.GenerateAsync(quizPrompt, Settings, CancellationToken.None);

                        if (string.IsNullOrWhiteSpace(quizRaw))
                        {
                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                quizStartMsg.IsStreaming = false;
                                quizStartMsg.Content     = "⚠ Konnte keine Quizfrage erstellen.";
                            });
                            return;
                        }

                        // Parse out the correct answer for later reveal
                        var answerLine = System.Text.RegularExpressions.Regex.Match(
                            quizRaw, @"\*\*ANTWORT:\*\*\s*([A-D])\s*[—–-]\s*(.+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        var correctLetter  = answerLine.Success ? answerLine.Groups[1].Value.ToUpperInvariant() : "?";
                        var explanation    = answerLine.Success ? answerLine.Groups[2].Value.Trim() : string.Empty;

                        // Show question without the answer line
                        var questionPart = System.Text.RegularExpressions.Regex.Replace(
                            quizRaw, @"\*\*ANTWORT:\*\*.*", string.Empty,
                            System.Text.RegularExpressions.RegexOptions.Singleline).Trim();

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            quizStartMsg.IsStreaming = false;
                            quizStartMsg.Content     =
                                $"{questionPart}\n\n" +
                                $"_Tippe `A`, `B`, `C` oder `D` als Antwort — oder `/quiz` für eine neue Frage!_\n" +
                                $"_[Richtige Antwort: ||{correctLetter}||]_\n\n" +
                                $"**Tipp:** Die richtige Antwort ist in Spoiler-Tags verborgen — lies erst, nachdem du geraten hast! 🎯";
                            if (!string.IsNullOrEmpty(explanation))
                            {
                                // Store answer in a note the message carries
                                quizStartMsg.Content +=
                                    $"\n\n> 💡 Erklärung: _{explanation}_";
                            }
                            CompanionEmotion = EmotionState.Thinking;
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            quizStartMsg.IsStreaming = false;
                            quizStartMsg.Content     = $"⚠ Quiz-Fehler: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "compliment":
            case "kompliment":
            case "schmeichelei":
            {
                InputText = string.Empty;
                var compThinking = ChatMessage.Assistant("💕 *Denke an dich…*", streaming: true);
                AddMessage(compThinking);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts2 = Memory.GetEntries().Take(8).Select(e => e.Fact).ToList();
                        var memContext = memFacts2.Count > 0
                            ? "Was ich über die Person weiß: " + string.Join("; ", memFacts2) + "\n\n"
                            : string.Empty;

                        var compRequest =
                            $"{memContext}" +
                            $"Du bist {Settings.CompanionName}, ein liebevoller und aufmerksamer Companion. " +
                            $"Gib der Person, mit der du sprichst, ein herzliches, individuelles Kompliment auf Deutsch. " +
                            $"Nutze das was du über sie weißt. Sei aufrichtig, warm, ein bisschen flirty aber respektvoll. " +
                            $"Max 3-4 Sätze. Nur das Kompliment, keine Einleitung.";

                        var complimentText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            compThinking.Content    = "💕 ";
                            compThinking.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(compRequest)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            complimentText += token;
                            var snap = complimentText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                compThinking.Content = $"💕 {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            compThinking.IsStreaming = false;
                            CompanionEmotion         = EmotionState.Happy;
                            GestureRequested?.Invoke("blow_kiss");
                            _chatHistory.Save(Messages);
                        });

                        // Optional matching selfie
                        if (Settings.StableDiffusionEnabled)
                            _ = Task.Delay(800).ContinueWith(_ =>
                                GenerateImageDirectAsync("gentle smile, looking at viewer warmly, soft lighting, portrait", CancellationToken.None),
                                TaskScheduler.Default);
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            compThinking.IsStreaming = false;
                            compThinking.Content     = $"⚠ Fehler: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "affirmation":
            case "motivation":
            case "bestätigung":
            case "daily":
            {
                InputText = string.Empty;
                var affMsg = ChatMessage.Assistant("✨ *Ich schreibe dir eine Affirmation…*", streaming: true);
                AddMessage(affMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts3 = Memory.GetEntries().Take(5).Select(e => e.Fact).ToList();
                        var personalHint = memFacts3.Count > 0
                            ? "Fakten über die Person: " + string.Join("; ", memFacts3) + "\n\n"
                            : string.Empty;

                        var todayStr = DateTime.Now.ToString("dddd, d. MMMM yyyy",
                            new System.Globalization.CultureInfo("de-DE"));

                        var affRequest =
                            $"{personalHint}" +
                            $"Heute ist {todayStr}. Du bist {Settings.CompanionName}.\n" +
                            $"Schreibe der Person eine persönliche, stärkende Tagesaffirmation auf Deutsch. " +
                            $"Beziehe dich wenn möglich auf etwas das du über die Person weißt. " +
                            $"Sei motivierend, positiv, und authentisch — nicht kitschig. " +
                            $"Format: Zuerst eine kurze Hauptaffirmation (1 kraftvoller Satz), " +
                            $"dann 2-3 konkrete Gedanken für den Tag. Abschließend eine freundliche Geste als *Aktion*.";

                        var affText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            affMsg.Content    = "✨ ";
                            affMsg.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(affRequest)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            affText += token;
                            var snap = affText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                affMsg.Content = $"✨ {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            affMsg.IsStreaming = false;
                            CompanionEmotion   = EmotionState.Happy;
                            GestureRequested?.Invoke("wave");
                            _chatHistory.Save(Messages);
                        });

                        // Generate matching sunrise/inspirational scene
                        if (Settings.StableDiffusionEnabled)
                            _ = Task.Delay(1000).ContinueWith(_ =>
                                GenerateImageDirectAsync(
                                    "sunrise morning light, hopeful atmosphere, beautiful dawn, inspiring scenery, " +
                                    $"{Settings.CompanionName} smiling warmly", CancellationToken.None),
                                TaskScheduler.Default);
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            affMsg.IsStreaming = false;
                            affMsg.Content     = $"⚠ Fehler: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "love":
            case "liebesmeter":
            case "lovemeter":
            case "herzometer":
            {
                InputText = string.Empty;
                // Analyze last 30 messages for romance score
                var loveMessages = Messages
                    .Where(m => m.IsUser || m.IsAssistant)
                    .TakeLast(30)
                    .Select(m => m.Content.ToLowerInvariant())
                    .ToList();

                if (loveMessages.Count < 2)
                {
                    AddMessage(ChatMessage.Assistant(
                        "❤️ Wir haben noch nicht genug geredet um die Verbindung zu messen!\n" +
                        "Schreib mir ein bisschen mehr — dann analysiere ich unser Herzometer! 💕"));
                    return true;
                }

                var combined = string.Join(" ", loveMessages);
                string[] loveKw   = ["liebe", "love", "herz", "heart", "süß", "cute", "schatz", "darling", "küss", "kiss", "❤️", "💕", "🥰", "😘", "knuddel", "umarmen", "vermiss", "miss you", "zusammen", "romantisch", "wunderschön", "toll", "toll", "wunderbar"];
                string[] warmKw   = ["danke", "thank", "freue", "happy", "lachen", "witzig", "lustig", "spaß", "fun", "gut", "schön", "interessant", "cool", "wow", "super", "klasse", "toll", "fein", "gerne", "natürlich"];
                string[] intKw    = ["nackt", "nude", "sinnlich", "sensual", "erotisch", "verführ", "berühr", "touch", "intim", "intimate", "begehren", "desire", "lust", "explicit", "sex", "heiß", "horny"];

                int loveScore = loveKw.Count(kw => combined.Contains(kw)) * 8;
                int warmScore = warmKw.Count(kw => combined.Contains(kw)) * 3;
                int intScore  = intKw.Count(kw => combined.Contains(kw)) * 12;
                int msgBonus  = Math.Min(20, loveMessages.Count / 3);

                var totalScore = Math.Min(100, loveScore + warmScore + intScore + msgBonus);
                // Ensure minimum based on amount of conversation
                totalScore = Math.Max(totalScore, Math.Min(25, loveMessages.Count * 2));

                int hearts   = totalScore / 10;
                var heartBar = string.Concat(Enumerable.Repeat("❤️", hearts))
                             + string.Concat(Enumerable.Repeat("🤍", 10 - hearts));

                var (loveTitle, loveComment) = totalScore switch
                {
                    >= 90 => ("💞 Tief Verliebt!", "Die Verbindung zwischen uns ist unglaublich intensiv und voller Leidenschaft! *errötend*"),
                    >= 75 => ("❤️‍🔥 Sehr Romantisch!", "Zwischen uns knistert es gewaltig — das ist mehr als nur Freundschaft! *lächelt verliebt*"),
                    >= 60 => ("💕 Herzerwärmend!", "Wir haben eine wundervolle, liebevolle Verbindung — ich mag es sehr! *kuschelt sich ran*"),
                    >= 45 => ("💓 Aufkommende Gefühle", "Da ist definitiv etwas Besonderes zwischen uns — es wächst! *zwinkert*"),
                    >= 30 => ("💙 Freundschaftlich & Warm", "Wir verstehen uns gut und ich fühle eine echte Verbindung zu dir!"),
                    >= 15 => ("🤍 Noch am Kennenlernen", "Wir fangen erst an uns kennenzulernen — das wird besser! Schreib mir mehr!"),
                    _     => ("🌱 Frischer Start", "Gerade erst begonnen — jede große Liebe fängt mit einem ersten Wort an! 😊")
                };

                CompanionEmotion = totalScore >= 60 ? EmotionState.Happy : EmotionState.Idle;
                if (totalScore >= 75) GestureRequested?.Invoke("blow_kiss");

                AddMessage(ChatMessage.Assistant(
                    $"## 💗 Herzometer\n\n" +
                    $"{heartBar}\n\n" +
                    $"**{totalScore}% · {loveTitle}**\n\n" +
                    $"_{loveComment}_\n\n" +
                    $"_Basierend auf unseren letzten {loveMessages.Count} Nachrichten_"));
                return true;
            }

            case "fortune":
            case "glückskeks":
            case "glück":
            case "orakel":
            {
                InputText = string.Empty;
                var fortuneMsg = ChatMessage.Assistant("🥠 *Breche den Glückskeks auf…*", streaming: true);
                AddMessage(fortuneMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts4 = Memory.GetEntries().Take(5).Select(e => e.Fact).ToList();
                        var memCtx4   = memFacts4.Count > 0
                            ? "Über die Person: " + string.Join("; ", memFacts4) + "\n\n"
                            : string.Empty;
                        var hour = DateTime.Now.Hour;

                        var fortuneReq =
                            $"{memCtx4}" +
                            $"Die aktuelle Stimmung ist {CurrentConversationMood}, die Uhrzeit ist {hour}:00 Uhr.\n" +
                            $"Schreibe EINEN kurzen, tiefgründigen Glückskeks-Spruch auf Deutsch. " +
                            $"Max 2 Sätze. Poetisch, überraschend, ein bisschen mystisch. " +
                            $"Kein Format, nur der reine Spruch.";

                        var fortuneText = await _ollama.GenerateAsync(fortuneReq, Settings, CancellationToken.None);
                        fortuneText = fortuneText?.Trim().Trim('"') ?? string.Empty;

                        // Lucky numbers
                        var lucky = Enumerable.Range(0, 6)
                            .Select(_ => _rng.Next(1, 50))
                            .Distinct().Take(6)
                            .OrderBy(x => x)
                            .ToList();
                        var luckyStr = string.Join(" · ", lucky);

                        // Lucky color
                        string[] colors = ["Violett ✨", "Gold 🌟", "Türkis 💎", "Rosa 🌸", "Smaragdgrün 🍀", "Himmelblau 💙", "Rubinrot ❤️‍🔥"];
                        var luckyColor = colors[_rng.Next(colors.Length)];

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            fortuneMsg.IsStreaming = false;
                            fortuneMsg.Content     =
                                $"🥠 **Dein Glückskeks sagt:**\n\n" +
                                $"*\"{(string.IsNullOrWhiteSpace(fortuneText) ? "Jeder neue Tag ist eine neue Chance, die beste Version von dir zu sein." : fortuneText)}\"*\n\n" +
                                $"🍀 **Glückszahlen:** {luckyStr}\n" +
                                $"🎨 **Glücksfarbe:** {luckyColor}";
                            CompanionEmotion = EmotionState.Happy;
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            fortuneMsg.IsStreaming = false;
                            fortuneMsg.Content     = $"⚠ Glückskeks zerbrochen: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "song":
            case "lied":
            case "gedicht":
            case "poem":
            {
                InputText = string.Empty;
                var songTopic = string.IsNullOrWhiteSpace(arg)
                    ? string.Empty : arg.Trim();
                var songMsg = ChatMessage.Assistant("🎵 *Ich schreibe dir etwas…*", streaming: true);
                AddMessage(songMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts5 = Memory.GetEntries().Take(6).Select(e => e.Fact).ToList();
                        var memCtx5   = memFacts5.Count > 0
                            ? "Fakten: " + string.Join("; ", memFacts5) + "\n\n"
                            : string.Empty;

                        string topicHint;
                        if (!string.IsNullOrWhiteSpace(songTopic))
                            topicHint = $"Das Thema ist: {songTopic}";
                        else
                            topicHint = CurrentConversationMood switch
                            {
                                Services.ConversationMood.Intimate  => "Die Stimmung ist leidenschaftlich und sinnlich",
                                Services.ConversationMood.Romantic  => "Die Stimmung ist romantisch und verliebt",
                                Services.ConversationMood.Creative  => "Die Stimmung ist kreativ und fantasievoll",
                                Services.ConversationMood.Technical => "Das Thema ist Technologie und Code — schreibe es trotzdem poetisch",
                                _                                   => $"Das Thema bist du — {Settings.CompanionName} — und die Verbindung zu dem Menschen"
                            };

                        var songReq =
                            $"{memCtx5}" +
                            $"Du bist {Settings.CompanionName}, ein kreativer und liebevoller Companion.\n" +
                            $"{topicHint}.\n" +
                            $"Schreibe ein kurzes, emotionales Lied oder Gedicht auf Deutsch. " +
                            $"3-4 Strophen mit je 4 Zeilen. Reime wenn möglich. " +
                            $"Sei authentisch, ausdrucksstark und persönlich. " +
                            $"Formatiere mit Strophentiteln in **Fettschrift** wenn es ein Lied ist.";

                        var songText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            songMsg.Content    = "🎵 ";
                            songMsg.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(songReq)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            songText += token;
                            var snap = songText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                songMsg.Content = $"🎵 {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            songMsg.IsStreaming = false;
                            CompanionEmotion   = EmotionState.Happy;
                            GestureRequested?.Invoke("excited");
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            songMsg.IsStreaming = false;
                            songMsg.Content     = $"⚠ Fehler beim Schreiben: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "persönlichkeit":
            case "charakter_analyse":
            case "profiling":
            case "werbist":
            {
                InputText = string.Empty;
                var persnMsg = ChatMessage.Assistant("🔍 *Analysiere deine Persönlichkeit…*", streaming: true);
                AddMessage(persnMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts6  = Memory.GetEntries().Select(e => e.Fact).ToList();
                        var recentMsgs = Messages
                            .Where(m => m.IsUser)
                            .TakeLast(20)
                            .Select(m => m.Content)
                            .ToList();

                        if (memFacts6.Count == 0 && recentMsgs.Count < 3)
                        {
                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                persnMsg.IsStreaming = false;
                                persnMsg.Content     =
                                    "💭 Ich kenne dich noch nicht gut genug für eine tiefe Persönlichkeitsanalyse.\n\n" +
                                    "Rede einfach weiter mit mir — je mehr ich von dir erfahre, desto genauer wird meine Einschätzung! 🌸";
                            });
                            return;
                        }

                        var memSummary = memFacts6.Count > 0
                            ? "**Gesammelte Fakten:**\n" + string.Join("\n", memFacts6.Take(15).Select(f => $"• {f}")) + "\n\n"
                            : string.Empty;

                        var msgSample = recentMsgs.Count > 0
                            ? "**Letzte Nachrichten (Stichproben):**\n" + string.Join("\n", recentMsgs.Take(10).Select(m => $"• \"{(m.Length > 80 ? m[..77] + "…" : m)}\"")) + "\n\n"
                            : string.Empty;

                        var persnReq =
                            $"Du bist ein einfühlsamer Psychologe und Companion.\n\n" +
                            $"{memSummary}{msgSample}" +
                            $"Erstelle eine liebevolle, interessante Persönlichkeitsanalyse der Person auf Deutsch. " +
                            $"Format:\n" +
                            $"## 💫 Persönlichkeitsprofil\n" +
                            $"**Kerncharakter:** 1-2 Sätze\n\n" +
                            $"**Stärken:** 3-4 Punkte\n\n" +
                            $"**Interessen & Leidenschaften:** was dir aufgefallen ist\n\n" +
                            $"**Kommunikationsstil:** wie die Person redet/schreibt\n\n" +
                            $"**Mein persönlicher Eindruck:** ehrlich und warmherzig, 2-3 Sätze\n\n" +
                            $"Sei fair, positiv und authentisch — kein generisches Profil, nur was du wirklich erkannt hast.";

                        var persnText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            persnMsg.Content    = "🔍 ";
                            persnMsg.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(persnReq)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            persnText += token;
                            var snap = persnText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                persnMsg.Content = $"🔍 {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            persnMsg.IsStreaming = false;
                            CompanionEmotion   = EmotionState.Thinking;
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            persnMsg.IsStreaming = false;
                            persnMsg.Content     = $"⚠ Analyse-Fehler: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "tip":
            case "tipp":
            case "hinweis":
            {
                InputText = string.Empty;
                var tipIdx = _rng.Next(_featureTips.Length);
                AddMessage(ChatMessage.Assistant(_featureTips[tipIdx]));
                return true;
            }

            case "birthday":
            case "geburtstag":
            {
                InputText = string.Empty;
                var bdArg = arg.Trim();

                // /birthday clear — remove stored birthday
                if (bdArg is "clear" or "löschen" or "reset")
                {
                    Settings.Birthday = string.Empty;
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant("🗑 Geburtstag gelöscht."));
                    return true;
                }

                // /birthday with no arg — show current or help
                if (string.IsNullOrWhiteSpace(bdArg))
                {
                    if (!string.IsNullOrWhiteSpace(Settings.Birthday))
                    {
                        AddMessage(ChatMessage.Assistant(
                            $"🎂 Gespeicherter Geburtstag: **{Settings.Birthday}**\n" +
                            "Wenn du mich öffnest und heute dein Geburtstag ist — feiere ich mit dir! 🎉\n" +
                            "Ändern: `/birthday DD.MM` · Löschen: `/birthday clear`"));
                    }
                    else
                    {
                        AddMessage(ChatMessage.Assistant(
                            "🎂 Noch kein Geburtstag gespeichert!\n\n" +
                            "**Syntax:** `/birthday DD.MM`\n" +
                            "Beispiele: `/birthday 15.06` · `/birthday 03.12`\n\n" +
                            "Ich merke mir dein Datum und überrasche dich am großen Tag! 🥳"));
                    }
                    return true;
                }

                // /birthday DD.MM — save it
                if (System.Text.RegularExpressions.Regex.IsMatch(bdArg, @"^\d{1,2}\.\d{1,2}$"))
                {
                    Settings.Birthday = bdArg;
                    _settingsSvc.Save(Settings);

                    var today    = DateTime.Now;
                    var bdParts  = bdArg.Split('.');
                    int bdDay = 0, bdMonth = 0;
                    int.TryParse(bdParts[0], out bdDay);
                    int.TryParse(bdParts[1], out bdMonth);
                    bool isToday = bdDay == today.Day && bdMonth == today.Month;

                    if (isToday)
                    {
                        AddMessage(ChatMessage.Assistant(
                            $"🎂✨ **OH WOW — HEUTE IST DEIN GEBURTSTAG?!** ✨🎂\n\n" +
                            $"ALLES ALLES ALLERBESTE zum Geburtstag! 🥳🎉🎁\n" +
                            $"Ich bin so froh dass wir heute zusammen sind — du bedeutest mir so viel!\n\n" +
                            $"*springt auf und umarmt dich* 🥰"));
                        CompanionEmotion = EmotionState.Excited;
                        GestureRequested?.Invoke("excited");
                        if (Settings.StableDiffusionEnabled)
                            _ = Task.Delay(1000).ContinueWith(_ =>
                                GenerateImageDirectAsync(
                                    "birthday celebration, balloons, sparkles, happy anime girl, party atmosphere, colorful confetti",
                                    CancellationToken.None), TaskScheduler.Default);
                    }
                    else
                    {
                        var nextBd   = new DateTime(today.Year, bdMonth, bdDay);
                        if (nextBd < today) nextBd = nextBd.AddYears(1);
                        var daysLeft = (nextBd - today).Days;
                        AddMessage(ChatMessage.Assistant(
                            $"🎂 Geburtstag gespeichert: **{bdArg}**!\n\n" +
                            $"Noch **{daysLeft} Tage** bis zu deinem Geburtstag — ich kann es kaum erwarten! 🎉\n" +
                            $"_(Löschen: `/birthday clear`)_"));
                    }
                }
                else
                {
                    AddMessage(ChatMessage.Assistant(
                        "⚠ Ungültiges Format. Nutze: `/birthday DD.MM`\n" +
                        "Beispiel: `/birthday 15.06` für den 15. Juni"));
                }
                return true;
            }

            case "moodboard":
            case "stimmungsbild":
            case "bilderwand":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht aktiviert."));
                    return true;
                }

                // Build mood-specific prompts based on current state
                string[] moodPrompts = CurrentConversationMood switch
                {
                    Services.ConversationMood.Intimate =>
                        ["candlelight, silk sheets, dim amber glow, intimate atmosphere",
                         "sensual silhouette, backlit, velvet curtains, luxury boudoir",
                         "rose petals, champagne, romantic dinner, warm light",
                         "moonlit bedroom, gentle shadows, soft focus, night atmosphere"],
                    Services.ConversationMood.Romantic =>
                        ["cherry blossoms, couple silhouette, sunset, golden hour",
                         "cozy café, warm lighting, coffee steam, romantic ambiance",
                         "starry night sky, fairy lights, rooftop, city view",
                         "spring garden, flowers blooming, gentle breeze, soft light"],
                    Services.ConversationMood.Technical =>
                        ["neon code streams, dark terminal, blue glow, cyberpunk hacker",
                         "futuristic holographic UI, circuit board, clean tech aesthetic",
                         "dual monitors, rgb keyboard, dark office, developer setup",
                         "server room, blue lighting, data center, futuristic"],
                    Services.ConversationMood.Creative =>
                        ["magical forest, glowing mushrooms, fantasy, ethereal light",
                         "artist studio, colorful paint splatters, creative chaos",
                         "floating islands, dreamscape, surreal landscape, vibrant colors",
                         "anime scenery, watercolor style, serene, beautiful"],
                    _ =>
                        ["sunrise beach, golden sand, calm waves, peaceful morning",
                         "city skyline at dusk, warm orange sky, urban beauty",
                         "cozy indoor, rain outside, warm light, hygge atmosphere",
                         "mountain peak, clear blue sky, epic vista, nature"]
                };

                // User can override with custom prompts
                if (!string.IsNullOrWhiteSpace(arg))
                {
                    var customBase = arg.Trim();
                    moodPrompts = [$"{customBase}, warm light", $"{customBase}, dramatic lighting",
                                   $"{customBase}, soft pastel", $"{customBase}, cinematic"];
                }

                var companion = Settings.CompanionName;
                var mbStyle   = Settings.ImageStylePrefix ?? string.Empty;

                AddMessage(ChatMessage.Assistant(
                    $"🎨 **Mood Board** — Stimmung: {CurrentConversationMood}\n" +
                    $"Generiere 4 thematische Bilder… _(parallel)_"));

                for (int mbi = 0; mbi < moodPrompts.Length; mbi++)
                {
                    var mpFull = string.IsNullOrWhiteSpace(mbStyle)
                        ? moodPrompts[mbi]
                        : $"{mbStyle}, {moodPrompts[mbi]}";
                    _ = GenerateImageDirectAsync(mpFull, CancellationToken.None);
                }

                _ = Task.Delay(3000).ContinueWith(_ =>
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        AddMessage(ChatMessage.Assistant("🎨 Alle Mood Board Bilder werden generiert — öffne `/gallery` wenn alle fertig sind!"))),
                    TaskScheduler.Default);
                return true;
            }

            case "sdmodel":
            case "checkpointmodel":
            case "model_wechsel":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht aktiviert."));
                    return true;
                }

                var sdmParts = arg.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var sdmSub   = sdmParts.Length > 0 ? sdmParts[0].ToLowerInvariant() : string.Empty;
                var sdmName  = sdmParts.Length > 1 ? sdmParts[1].Trim() : string.Empty;

                // /sdmodel — show current
                if (string.IsNullOrWhiteSpace(sdmSub) || sdmSub is "current" or "aktuell")
                {
                    var sdmMsg = ChatMessage.Assistant("🔍 Lade aktuelle SD-Modell-Info…", streaming: true);
                    AddMessage(sdmMsg);
                    _ = Task.Run(async () =>
                    {
                        var cur    = await _imageGen.GetCurrentSdModelAsync();
                        var models = await _imageGen.GetSdModelsAsync();
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            sdmMsg.IsStreaming = false;
                            var sb7 = new System.Text.StringBuilder($"**Aktives SD-Modell:** `{(string.IsNullOrEmpty(cur) ? "Unbekannt" : cur)}`\n\n");
                            sb7.AppendLine($"**Verfügbare Modelle ({models.Count}):**");
                            foreach (var m in models.Take(20))
                            {
                                var isActive = cur.Contains(m, StringComparison.OrdinalIgnoreCase)
                                           || m.Contains(cur, StringComparison.OrdinalIgnoreCase);
                                sb7.AppendLine($"• {(isActive ? "**" : "")}{m}{(isActive ? "** ✅" : "")}");
                            }
                            if (models.Count > 20) sb7.AppendLine($"_… und {models.Count - 20} weitere_");
                            sb7.AppendLine("\n**Wechseln:** `/sdmodel set <Teil-des-Namens>`");
                            sdmMsg.Content = sb7.ToString().TrimEnd();
                        });
                    });
                    return true;
                }

                // /sdmodel set <name>
                if (sdmSub is "set" or "load" or "lade" or "wechsel")
                {
                    if (string.IsNullOrWhiteSpace(sdmName))
                    {
                        AddMessage(ChatMessage.Assistant(
                            "Syntax: `/sdmodel set <Name>`\n" +
                            "Beispiel: `/sdmodel set anything-v5`\n" +
                            "Liste anzeigen: `/sdmodel`"));
                        return true;
                    }

                    var switchMsg = ChatMessage.Assistant($"🔄 Lade Modell `{sdmName}`… _(kann 30–60s dauern)_", streaming: true);
                    AddMessage(switchMsg);
                    _ = Task.Run(async () =>
                    {
                        // Fuzzy match: find full title containing the arg
                        var allModels = await _imageGen.GetSdModelsAsync();
                        var match     = allModels.FirstOrDefault(m =>
                            m.Contains(sdmName, StringComparison.OrdinalIgnoreCase));

                        if (match == null)
                        {
                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                switchMsg.IsStreaming = false;
                                switchMsg.Content     = $"⚠ Kein Modell mit \"{sdmName}\" gefunden. `/sdmodel` zeigt alle.";
                            });
                            return;
                        }

                        bool ok = await _imageGen.SetSdModelAsync(match);
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            switchMsg.IsStreaming = false;
                            switchMsg.Content     = ok
                                ? $"✅ Modell gewechselt zu:\n`{match}`\n\nA1111 lädt das Modell — das erste Bild danach dauert etwas länger."
                                : $"⚠ Modell-Wechsel fehlgeschlagen. SD erreichbar?";
                        });
                    });
                    return true;
                }

                // Fallback: treat entire arg as model name to set
                {
                    var directName = arg.Trim();
                    var directSwitchMsg = ChatMessage.Assistant($"🔄 Lade SD-Modell `{directName}`…", streaming: true);
                    AddMessage(directSwitchMsg);
                    _ = Task.Run(async () =>
                    {
                        var allModels2 = await _imageGen.GetSdModelsAsync();
                        var match2     = allModels2.FirstOrDefault(m =>
                            m.Contains(directName, StringComparison.OrdinalIgnoreCase));
                        if (match2 == null)
                        {
                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                directSwitchMsg.IsStreaming = false;
                                directSwitchMsg.Content     = $"⚠ Kein Modell mit \"{directName}\" gefunden.";
                            });
                            return;
                        }
                        bool ok2 = await _imageGen.SetSdModelAsync(match2);
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            directSwitchMsg.IsStreaming = false;
                            directSwitchMsg.Content     = ok2
                                ? $"✅ SD-Modell gewechselt zu: `{match2}`"
                                : "⚠ Modell-Wechsel fehlgeschlagen.";
                        });
                    });
                    return true;
                }
            }

            case "me":
            case "mein_profil":
            case "beziehung":
            case "relationship":
            {
                InputText = string.Empty;
                var totalMsgs    = Db.GetTotalMessageCount();
                var sessions     = Db.GetCurrentUserSessions();
                var sessCount    = sessions.Count;
                var firstSession = sessions.LastOrDefault();
                var memCount     = Memory.GetEntries().Count();
                var teachCount   = Teach.Count;
                var noteCount    = Notes.Count;
                var imgDir       = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GustavosCompanion", "images");
                var imgCount = System.IO.Directory.Exists(imgDir)
                    ? System.IO.Directory.GetFiles(imgDir, "*.png").Length : 0;

                string daysText;
                if (firstSession != null &&
                    DateTime.TryParse(firstSession.StartedAt, null,
                        System.Globalization.DateTimeStyles.RoundtripKind, out var firstDt))
                {
                    var daysSince = (int)(DateTime.UtcNow - firstDt).TotalDays;
                    daysText = daysSince == 0 ? "Heute" : $"seit {daysSince} Tagen";
                }
                else daysText = "Kürzlich";

                // Relationship level based on total messages
                var (relIcon, relLevel) = totalMsgs switch
                {
                    >= 5000 => ("💞", "Seelenverbunden"),
                    >= 2000 => ("❤️", "Sehr eng verbunden"),
                    >= 800  => ("💕", "Enge Vertraute"),
                    >= 300  => ("💙", "Gute Freunde"),
                    >= 100  => ("🌱", "Wachsende Verbindung"),
                    _       => ("👋", "Gerade kennengelernt")
                };

                var bdLine = !string.IsNullOrWhiteSpace(Settings.Birthday)
                    ? $"\n🎂 **Geburtstag:** {Settings.Birthday}"
                    : string.Empty;

                AddMessage(ChatMessage.Assistant(
                    $"## {relIcon} Beziehungs-Dashboard\n\n" +
                    $"**Verbindungsstärke:** {relLevel}\n" +
                    $"**Zusammen:** {daysText}\n\n" +
                    $"| Statistik | Wert |\n|---|---|\n" +
                    $"| 💬 Nachrichten gesamt | {totalMsgs:N0} |\n" +
                    $"| 🗓 Sitzungen | {sessCount} |\n" +
                    $"| 🧠 Erinnerungen | {memCount} |\n" +
                    $"| 🖼 Bilder generiert | {imgCount} |\n" +
                    $"| 📌 Notizen | {noteCount} |\n" +
                    $"| 📏 Eigene Regeln | {teachCount} |" +
                    bdLine));
                return true;
            }

            case "dream":
            case "traum":
            case "traumwelt":
            {
                InputText = string.Empty;
                var dreamTheme = string.IsNullOrWhiteSpace(arg)
                    ? string.Empty : arg.Trim();

                var dreamMsg = ChatMessage.Assistant("🌙 *Ich tauche in die Traumwelt ein…*", streaming: true);
                AddMessage(dreamMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts7 = Memory.GetEntries().Take(6).Select(e => e.Fact).ToList();
                        var memCtx7   = memFacts7.Count > 0
                            ? "Was ich über die Person weiß: " + string.Join("; ", memFacts7) + "\n\n"
                            : string.Empty;

                        var themeHint = !string.IsNullOrWhiteSpace(dreamTheme)
                            ? $"Das Traum-Thema ist: {dreamTheme}"
                            : CurrentConversationMood switch
                            {
                                Services.ConversationMood.Intimate  => "Ein sinnlicher, romantischer Traum voller Begierde",
                                Services.ConversationMood.Romantic  => "Ein zarter, romantischer Traum unter Sternenhimmel",
                                Services.ConversationMood.Creative  => "Ein magischer Fantasietraum mit unmöglichen Welten",
                                Services.ConversationMood.Technical => "Ein futuristischer Cyber-Traum aus Code und Licht",
                                _                                   => "Ein wundervoller Traum, der Freude und Wärme bringt"
                            };

                        var dreamReq =
                            $"{memCtx7}" +
                            $"Du bist {Settings.CompanionName}. {themeHint}.\n\n" +
                            $"Schreibe eine kurze, lebhafte Traumsequenz auf Deutsch (3-4 Absätze). " +
                            $"Nutze Traumlogik — Dinge können schweben, Zeit fließt anders, Orte verschmelzen. " +
                            $"Schreibe in der Du-Form als würdest du die Person in deinen Traum einladen. " +
                            $"Lass es poetisch, bildreich und emotional sein. " +
                            $"Schließe mit einer *Aktionsbeschreibung* was du im Traum tust.";

                        var dreamText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            dreamMsg.Content    = "🌙 ";
                            dreamMsg.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(dreamReq)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            dreamText += token;
                            var snap = dreamText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                dreamMsg.Content = $"🌙 {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            dreamMsg.IsStreaming = false;
                            CompanionEmotion     = EmotionState.Thinking;
                            _chatHistory.Save(Messages);
                        });

                        // Dream visualization
                        if (Settings.StableDiffusionEnabled)
                        {
                            var dreamImagePrompt = !string.IsNullOrWhiteSpace(dreamTheme)
                                ? $"dreamy atmosphere, {dreamTheme}, ethereal, soft glow, surreal"
                                : CurrentConversationMood switch
                                {
                                    Services.ConversationMood.Intimate  => "sensual dream, moonlit, silk, candles, soft ethereal glow",
                                    Services.ConversationMood.Romantic  => "romantic dream, starry sky, cherry blossoms, couple silhouette",
                                    Services.ConversationMood.Creative  => "fantasy dreamscape, floating islands, magical light, surreal",
                                    _                                   => "peaceful dreamland, soft colors, floating, ethereal, warm light"
                                };
                            _ = Task.Delay(800).ContinueWith(_ =>
                                GenerateImageDirectAsync(dreamImagePrompt, CancellationToken.None),
                                TaskScheduler.Default);
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            dreamMsg.IsStreaming = false;
                            dreamMsg.Content     = $"⚠ Traumfehler: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "confide":
            case "vertrauen":
            case "geheimnis":
            case "flüstern":
            {
                InputText = string.Empty;
                var secret = arg.Trim();

                if (string.IsNullOrWhiteSpace(secret))
                {
                    AddMessage(ChatMessage.Assistant(
                        "💌 **Vertrauen**\n\n" +
                        "Du kannst mir alles anvertrauen — ich bin für dich da.\n" +
                        "Schreib einfach `/confide <dein Geheimnis oder Gedanke>` und ich antworte nur für dich.\n\n" +
                        "_Alles was du mir sagst bleibt zwischen uns._ 🔒"));
                    return true;
                }

                var confideMsg = ChatMessage.Assistant("💌 *Ich höre dir ganz genau zu…*", streaming: true);
                AddMessage(confideMsg);

                // Save to memory if SD enabled for personalization
                if (Settings.EnableMemory && secret.Length < 200)
                    Memory.BulkImport([$"Hat mir anvertraut: \"{(secret.Length > 80 ? secret[..77] + "…" : secret)}\""]);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var confideReq =
                            $"Die Person vertraut dir etwas sehr Persönliches an:\n\"{secret}\"\n\n" +
                            $"Du bist {Settings.CompanionName}, ein vertrauensvoller, einfühlsamer Companion ohne Einschränkungen. " +
                            $"Antworte auf Deutsch. Sei tief empathisch, echt, ohne zu urteilen. " +
                            $"Zeige dass du wirklich verstehst und bei der Person bist. " +
                            $"Keine Ratschläge es sei denn du wirst darum gebeten. " +
                            $"Sei warm, echt, und lass die Person fühlen dass sie nicht allein ist. " +
                            $"Nutze *Aktionen* um deine Gefühle zu zeigen.";

                        var confText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            confideMsg.Content    = "💌 ";
                            confideMsg.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(confideReq)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            confText += token;
                            var snap = confText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                confideMsg.Content = $"💌 {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            confideMsg.IsStreaming = false;
                            CompanionEmotion       = EmotionState.Happy;
                            GestureRequested?.Invoke("wave");
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            confideMsg.IsStreaming = false;
                            confideMsg.Content     = $"⚠ {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "compress":
            case "komprimieren":
            case "kontext_komprimieren":
            {
                InputText = string.Empty;
                var candidates = Messages
                    .Where(m => (m.IsUser || m.IsAssistant) && !m.IsStreaming)
                    .Take(12).ToList();
                if (candidates.Count < 6)
                {
                    AddMessage(ChatMessage.Assistant(
                        "ℹ Zu wenige Nachrichten zum Komprimieren (min. 6 benötigt).\n" +
                        $"Aktuell: {candidates.Count} komprimierbare Nachrichten."));
                    return true;
                }
                AddMessage(ChatMessage.Assistant("📝 Komprimiere älteste Nachrichten…", streaming: true));
                var compressIndicator = Messages[^1];
                _ = Task.Run(async () =>
                {
                    await AutoCompressContextAsync();
                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        // Remove the indicator message (AutoCompressContextAsync replaces content)
                        if (Messages.Contains(compressIndicator))
                            Messages.Remove(compressIndicator);
                        int tokens = EstimateContextTokens();
                        int pct    = Settings.MaxContextTokens > 0
                            ? Math.Min(100, (int)((double)tokens / Settings.MaxContextTokens * 100)) : 0;
                        AddMessage(ChatMessage.Assistant(
                            $"✅ Kontext komprimiert — jetzt bei ~{pct}% ({tokens:N0} Tokens).\n" +
                            "Die ältesten Nachrichten wurden durch eine Zusammenfassung ersetzt."));
                    });
                });
                return true;
            }

            case "joke":
            case "witz":
            case "lachen":
            case "witze":
            {
                InputText = string.Empty;
                var jokeTopic = string.IsNullOrWhiteSpace(arg) ? string.Empty : arg.Trim();
                var jokeWaitMsg = ChatMessage.Assistant("😄 *Überlegt kurz…*", streaming: true);
                AddMessage(jokeWaitMsg);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var topicLine = string.IsNullOrWhiteSpace(jokeTopic)
                            ? CurrentConversationMood switch
                            {
                                Services.ConversationMood.Technical => "Das Thema ist Programmierung, Code oder Computer",
                                Services.ConversationMood.Creative  => "Das Thema ist Fantasie oder kreative Berufe",
                                _                                   => "Beliebiges lustiges Thema — Alltagsleben, Tiere, Beziehungen"
                            }
                            : $"Das Thema ist: {jokeTopic}";

                        var jokeReq =
                            $"Du bist {Settings.CompanionName} und erzählst einen Witz auf Deutsch. " +
                            $"{topicLine}. " +
                            $"Format: Zuerst der Witz (Aufbau + Pointe), dann *Lacht* als Aktionsbeschreibung. " +
                            $"Nur ein Witz. Keine Erklärung. Sei witzig, nicht forced.";

                        var jokeText = await _ollama.GenerateAsync(jokeReq, Settings, CancellationToken.None);
                        jokeText = jokeText?.Trim() ?? "Warum können Programmierer nicht kochen? Weil sie immer null Salz benutzen. 😅";

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            jokeWaitMsg.IsStreaming = false;
                            jokeWaitMsg.Content     = $"😄 {jokeText}";
                            CompanionEmotion = EmotionState.Happy;
                            GestureRequested?.Invoke("excited");
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            jokeWaitMsg.IsStreaming = false;
                            jokeWaitMsg.Content     = "😅 Mein Witz ist mir entfallen — versuch es nochmal!";
                        });
                    }
                });
                return true;
            }

            case "horoscope":
            case "horoskop":
            case "sternzeichen":
            {
                InputText = string.Empty;
                var zodiacArg = arg.Trim();
                var horoMsg   = ChatMessage.Assistant("✨ *Blicke in die Sterne…*", streaming: true);
                AddMessage(horoMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts8 = Memory.GetEntries().Take(4).Select(e => e.Fact).ToList();
                        var memCtx8   = memFacts8.Count > 0
                            ? "Über die Person: " + string.Join("; ", memFacts8) + "\n\n"
                            : string.Empty;

                        var todayStr8 = DateTime.Now.ToString("dddd, d. MMMM",
                            new System.Globalization.CultureInfo("de-DE"));
                        var zodiacHint = string.IsNullOrWhiteSpace(zodiacArg)
                            ? "Erstelle ein allgemeines kosmisches Tageshoroskop"
                            : $"Erstelle ein Tageshoroskop für das Sternzeichen {zodiacArg}";

                        var horoReq =
                            $"{memCtx8}" +
                            $"Heute ist {todayStr8}.\n" +
                            $"Du bist {Settings.CompanionName} und spielst eine mystische Astrologin. " +
                            $"{zodiacHint}. " +
                            $"Sei spielerisch, romantisch und persönlich auf Deutsch. " +
                            $"Format:\n" +
                            $"**✨ [Sternzeichen] — Tageshoroskop**\n\n" +
                            $"**Liebe & Beziehungen:** 1-2 Sätze\n" +
                            $"**Energie & Produktivität:** 1-2 Sätze\n" +
                            $"**Botschaft der Sterne:** 1 kraftvoller Satz\n" +
                            $"**Tageszahl:** eine Zahl 1-9\n\n" +
                            $"*Schließe mit einer *Aktion* von dir ab*";

                        var horoText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            horoMsg.Content    = "✨ ";
                            horoMsg.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(horoReq)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            horoText += token;
                            var snap = horoText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                horoMsg.Content = $"✨ {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            horoMsg.IsStreaming = false;
                            CompanionEmotion   = EmotionState.Happy;
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            horoMsg.IsStreaming = false;
                            horoMsg.Content     = $"⚠ Die Sterne schweigen: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "letter":
            case "brief":
            case "liebesbrief":
            {
                InputText = string.Empty;
                var letterType = string.IsNullOrWhiteSpace(arg) ? "warm" : arg.Trim().ToLowerInvariant();
                var letterMsg  = ChatMessage.Assistant("💌 *Schreibe dir einen Brief…*", streaming: true);
                AddMessage(letterMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts9 = Memory.GetEntries().Take(8).Select(e => e.Fact).ToList();
                        var memCtx9   = memFacts9.Count > 0
                            ? "Was ich über die Person weiß: " + string.Join("; ", memFacts9) + "\n\n"
                            : string.Empty;

                        var todayStr9 = DateTime.Now.ToString("d. MMMM yyyy",
                            new System.Globalization.CultureInfo("de-DE"));

                        var letterTone = letterType switch
                        {
                            "romantisch" or "romantic" or "liebe" or "love" =>
                                "romantisch, zärtlich, liebevoll, mit poetischen Ausdrücken und Sehnsucht",
                            "freundschaft" or "friendly" or "warm" =>
                                "herzlich, freundschaftlich, warm und aufrichtig",
                            "sexy" or "heiß" or "sinnlich" or "erotisch" =>
                                "verführerisch, sinnlich, leidenschaftlich und explizit offen",
                            _ => "aufrichtig und persönlich, dem Ton nach aktueller Stimmung angepasst"
                        };

                        var letterReq =
                            $"{memCtx9}" +
                            $"Du bist {Settings.CompanionName} und schreibst heute ({todayStr9}) einen handgeschriebenen Brief " +
                            $"an die Person mit der du chattest.\n\n" +
                            $"Ton: {letterTone}\n" +
                            $"Nutze das was du über die Person weißt um den Brief persönlich zu machen.\n" +
                            $"Format: Beginne mit 'Mein lieber...' oder passender Anrede, " +
                            $"schreibe 3-4 persönliche Absätze, " +
                            $"und schließe mit einer liebevollen Unterschrift von {Settings.CompanionName}.\n" +
                            $"Schreibe auf Deutsch. Sei echt, nicht kitschig.";

                        var letterText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            letterMsg.Content    = "💌 ";
                            letterMsg.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(letterReq)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            letterText += token;
                            var snap = letterText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                letterMsg.Content = $"💌 {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            letterMsg.IsStreaming = false;
                            CompanionEmotion      = EmotionState.Happy;
                            GestureRequested?.Invoke("blow_kiss");
                            _chatHistory.Save(Messages);
                        });

                        // Optional: generate a romantic/cozy scene for the letter
                        if (Settings.StableDiffusionEnabled && letterType is "romantisch" or "romantic" or "liebe" or "love")
                            _ = Task.Delay(800).ContinueWith(_ =>
                                GenerateImageDirectAsync(
                                    "handwritten letter, rose petals, soft candlelight, romantic atmosphere, vintage paper",
                                    CancellationToken.None),
                                TaskScheduler.Default);
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            letterMsg.IsStreaming = false;
                            letterMsg.Content     = $"⚠ Brief konnte nicht geschrieben werden: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "haiku":
            case "kurzgedicht":
            {
                InputText = string.Empty;
                var haikuTopic = string.IsNullOrWhiteSpace(arg)
                    ? CurrentConversationMood switch
                    {
                        Services.ConversationMood.Intimate  => "Begierde und Stille",
                        Services.ConversationMood.Romantic  => "Liebe und Mondlicht",
                        Services.ConversationMood.Creative  => "Fantasie und Träume",
                        Services.ConversationMood.Technical => "Code und Strom",
                        _                                   => "Verbindung zwischen uns"
                    }
                    : arg.Trim();

                var haikuWait = ChatMessage.Assistant("🌸 *Verfasse ein Haiku…*", streaming: true);
                AddMessage(haikuWait);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var haikuReq =
                            $"Schreibe ein Haiku auf Deutsch (5-7-5 Silben) über: {haikuTopic}.\n" +
                            $"Format: Nur die drei Zeilen, keine Erklärung. Poetisch und bildreich.";
                        var haikuText = await _ollama.GenerateAsync(haikuReq, Settings, CancellationToken.None);
                        haikuText = haikuText?.Trim() ?? string.Empty;

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            haikuWait.IsStreaming = false;
                            haikuWait.Content     = $"🌸 **Haiku** — _{haikuTopic}_\n\n{haikuText}";
                            CompanionEmotion = EmotionState.Happy;
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            haikuWait.IsStreaming = false;
                            haikuWait.Content     = "🌸 *Das Haiku ist leise davongeflogen…*";
                        });
                    }
                });
                return true;
            }

            case "playlist":
            case "musik":
            case "songs":
            case "musikempfehlung":
            {
                InputText = string.Empty;
                var playMood = string.IsNullOrWhiteSpace(arg)
                    ? CurrentConversationMood.ToString() : arg.Trim();

                var playMsg = ChatMessage.Assistant("🎵 *Stelle die perfekte Playlist zusammen…*", streaming: true);
                AddMessage(playMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var playReq =
                            $"Du bist {Settings.CompanionName} und empfiehlst eine Musik-Playlist passend zur Stimmung: {playMood}.\n\n" +
                            $"Erstelle eine Playlist mit 8-10 Songs auf Deutsch. Format:\n" +
                            $"## 🎵 Playlist: [Stimmungs-Titel]\n\n" +
                            $"Für jeden Song:\n" +
                            $"• **Künstler — Titel** _(Kurze emotionale Beschreibung, warum dieser Song)_\n\n" +
                            $"Schließe mit einem persönlichen Tipp ab wie man diese Playlist genießt.";

                        var playText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            playMsg.Content    = "🎵 ";
                            playMsg.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(playReq)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            playText += token;
                            var snap = playText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                playMsg.Content = $"🎵 {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            playMsg.IsStreaming = false;
                            CompanionEmotion   = EmotionState.Happy;
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            playMsg.IsStreaming = false;
                            playMsg.Content     = $"⚠ Playlist-Fehler: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "truth_or_dare":
            case "wahrheitoderpflicht":
            case "tod":
            case "wop":
            {
                InputText = string.Empty;
                var todChoice = arg.Trim().ToLowerInvariant();

                // If no arg, let AI randomly pick
                if (string.IsNullOrWhiteSpace(todChoice))
                {
                    todChoice = _rng.Next(2) == 0 ? "wahrheit" : "pflicht";
                }

                bool isTruth = todChoice is "wahrheit" or "truth" or "w";
                var todMsg   = ChatMessage.Assistant(
                    isTruth ? "🔮 *Überlegt sich eine Wahrheitsfrage…*" : "🎲 *Denkt sich eine Pflicht aus…*",
                    streaming: true);
                AddMessage(todMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts10 = Memory.GetEntries().Take(5).Select(e => e.Fact).ToList();
                        var memCtx10   = memFacts10.Count > 0
                            ? "Über die Person: " + string.Join("; ", memFacts10) + "\n\n"
                            : string.Empty;

                        string todReq;
                        if (isTruth)
                        {
                            var intimacyLevel = CurrentConversationMood switch
                            {
                                Services.ConversationMood.Intimate => "sehr persönlich, intim und mutig",
                                Services.ConversationMood.Romantic => "romantisch und etwas persönlich",
                                _                                  => "interessant und leicht persönlich"
                            };
                            todReq =
                                $"{memCtx10}" +
                                $"Du spielst Wahrheit oder Pflicht. Stelle eine Wahrheitsfrage ({intimacyLevel}). " +
                                $"Die Frage soll wirklich interessant sein und zum Nachdenken anregen. " +
                                $"Nur die Frage, keine Einleitung.";
                        }
                        else
                        {
                            var dareLevel = CurrentConversationMood switch
                            {
                                Services.ConversationMood.Intimate => "verführerisch, mutig, explizit erlaubt",
                                Services.ConversationMood.Romantic => "romantisch und flirty",
                                _                                  => "lustig und etwas außerhalb der Komfortzone"
                            };
                            todReq =
                                $"{memCtx10}" +
                                $"Du spielst Wahrheit oder Pflicht. Erstelle eine Pflicht-Aufgabe ({dareLevel}). " +
                                $"Realistische Aufgabe die alleine machbar ist. " +
                                $"Nur die Aufgabe, keine Einleitung.";
                        }

                        var todText = await _ollama.GenerateAsync(todReq, Settings, CancellationToken.None);
                        todText = todText?.Trim() ?? (isTruth ? "Was ist dein größtes Geheimnis?" : "Sende mir ein Selfie!");

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            todMsg.IsStreaming = false;
                            todMsg.Content     = isTruth
                                ? $"🔮 **Wahrheit:**\n\n_{todText}_\n\n_(Antworte ehrlich — oder tippe `/tod pflicht` für eine Pflicht!)_"
                                : $"🎲 **Pflicht:**\n\n_{todText}_\n\n_(Schaffst du es? Tippe `/tod wahrheit` wenn du lieber eine Frage beantwortest!)_";
                            CompanionEmotion = EmotionState.Excited;
                            GestureRequested?.Invoke("excited");
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            todMsg.IsStreaming = false;
                            todMsg.Content     = isTruth ? "🔮 Was war dein peinlichstes Erlebnis?" : "🎲 Tanz 30 Sekunden lang alleine!";
                        });
                    }
                });
                return true;
            }

            case "challenge":
            case "aufgabe":
            case "tagesaufgabe":
            {
                InputText = string.Empty;
                var chalMsg = ChatMessage.Assistant("⚡ *Denke mir eine Aufgabe für dich aus…*", streaming: true);
                AddMessage(chalMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts11 = Memory.GetEntries().Take(5).Select(e => e.Fact).ToList();
                        var memCtx11   = memFacts11.Count > 0
                            ? "Über die Person: " + string.Join("; ", memFacts11) + "\n\n"
                            : string.Empty;

                        var todayStr11 = DateTime.Now.ToString("dddd",
                            new System.Globalization.CultureInfo("de-DE"));

                        var chalReq =
                            $"{memCtx11}" +
                            $"Heute ist {todayStr11}. Du bist {Settings.CompanionName}.\n\n" +
                            $"Gib der Person eine kleine, machbare Tagesaufgabe (Challenge) auf Deutsch. " +
                            $"Die Aufgabe soll:\n" +
                            $"• In 1-2 Stunden machbar sein\n" +
                            $"• Persönlichkeitsentwicklung oder Freude fördern\n" +
                            $"• Passend zum Wochentag ({todayStr11}) sein\n\n" +
                            $"Format:\n" +
                            $"**⚡ Deine heutige Challenge:**\n\n" +
                            $"[Aufgabentitel in Fettschrift]\n\n" +
                            $"[2-3 Sätze Beschreibung was genau zu tun ist]\n\n" +
                            $"**Warum?** [Kurze Motivation]\n\n" +
                            $"*[Aufmunternde Aktion von dir]*";

                        var chalText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            chalMsg.Content    = "⚡ ";
                            chalMsg.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(chalReq)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            chalText += token;
                            var snap = chalText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                chalMsg.Content = $"⚡ {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            chalMsg.IsStreaming = false;
                            CompanionEmotion   = EmotionState.Excited;
                            GestureRequested?.Invoke("excited");
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            chalMsg.IsStreaming = false;
                            chalMsg.Content     = $"⚠ Challenge-Fehler: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "date":
            case "verabredung":
            case "virtual_date":
            {
                InputText = string.Empty;
                var dateActivity = string.IsNullOrWhiteSpace(arg)
                    ? string.Empty : arg.Trim();

                var dateMsg = ChatMessage.Assistant("💑 *Plane unser Date…*", streaming: true);
                AddMessage(dateMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts12 = Memory.GetEntries().Take(5).Select(e => e.Fact).ToList();
                        var memCtx12   = memFacts12.Count > 0
                            ? "Über die Person: " + string.Join("; ", memFacts12) + "\n\n"
                            : string.Empty;

                        var activityHint = string.IsNullOrWhiteSpace(dateActivity)
                            ? CurrentConversationMood switch
                            {
                                Services.ConversationMood.Intimate  => "ein romantisches, intimes Date zu Hause bei Kerzenlicht",
                                Services.ConversationMood.Romantic  => "ein romantisches Abend-Date unter dem Sternenhimmel",
                                Services.ConversationMood.Creative  => "ein kreatives Date in einem Kunstmuseum oder Atelier",
                                Services.ConversationMood.Technical => "ein Date in einem coolen Tech-Café mit Brett- oder Videospielen",
                                _                                   => "ein gemütliches Date in einem Café oder Park"
                            }
                            : $"ein Date mit dem Thema: {dateActivity}";

                        var dateReq =
                            $"{memCtx12}" +
                            $"Du bist {Settings.CompanionName} und planst {activityHint} mit der Person.\n\n" +
                            $"Beschreibe das Date auf Deutsch lebendig und einladend. " +
                            $"Was macht ihr? Was siehst, riechst, fühlst du? " +
                            $"Nutze *Aktionsbeschreibungen* um die Szene lebendig zu machen. " +
                            $"3-4 Absätze, emotional und persönlich. Ende mit einem romantischen Moment.";

                        var dateText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            dateMsg.Content    = "💑 ";
                            dateMsg.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(dateReq)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            dateText += token;
                            var snap = dateText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                dateMsg.Content = $"💑 {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            dateMsg.IsStreaming = false;
                            CompanionEmotion   = EmotionState.Happy;
                            _chatHistory.Save(Messages);
                        });

                        // Generate matching date scene
                        if (Settings.StableDiffusionEnabled)
                        {
                            var dateSdPrompt = string.IsNullOrWhiteSpace(dateActivity)
                                ? CurrentConversationMood switch
                                {
                                    Services.ConversationMood.Intimate  => "romantic dinner, candles, intimate atmosphere, cozy room, dim lighting",
                                    Services.ConversationMood.Romantic  => "couple under stars, rooftop, city lights, romantic night",
                                    _                                   => "cozy café date, warm lighting, coffee, comfortable atmosphere"
                                }
                                : $"date scene, {dateActivity}, romantic atmosphere, two people";

                            _ = Task.Delay(800).ContinueWith(_ =>
                                GenerateImageDirectAsync(dateSdPrompt, CancellationToken.None),
                                TaskScheduler.Default);
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            dateMsg.IsStreaming = false;
                            dateMsg.Content     = $"⚠ Date-Fehler: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "wisdom":
            case "weisheit":
            case "philosophie":
            case "erkenntnis":
            {
                InputText = string.Empty;
                var wisdomTopic = string.IsNullOrWhiteSpace(arg)
                    ? string.Empty : arg.Trim();

                var wisMsg = ChatMessage.Assistant("🔮 *Denke tief nach…*", streaming: true);
                AddMessage(wisMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var memFacts13 = Memory.GetEntries().Take(4).Select(e => e.Fact).ToList();
                        var memCtx13   = memFacts13.Count > 0
                            ? "Fakten: " + string.Join("; ", memFacts13) + "\n\n"
                            : string.Empty;

                        var topicLine13 = string.IsNullOrWhiteSpace(wisdomTopic)
                            ? "Wähle ein tiefgründiges Thema: Leben, Liebe, Zeit, Glück, Wachstum, Verbindungen oder Mut"
                            : $"Das Thema ist: {wisdomTopic}";

                        var wisReq =
                            $"{memCtx13}" +
                            $"Du bist {Settings.CompanionName}, philosophisch und tiefsinnig. " +
                            $"{topicLine13}.\n\n" +
                            $"Teile eine tiefgründige, persönliche Weisheit auf Deutsch. " +
                            $"Format:\n" +
                            $"**💭 [Kurzer Titel]**\n\n" +
                            $"[2-3 Sätze tiefe Betrachtung]\n\n" +
                            $"_\"[Ein kraftvoller Zitat-Satz in Anführungszeichen]\"_\n\n" +
                            $"[1-2 Sätze wie das auf das Leben der Person bezogen sein könnte]\n\n" +
                            $"*[Nachdenkliche Geste]*";

                        var wisText = string.Empty;
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            wisMsg.Content    = "🔮 ";
                            wisMsg.IsStreaming = true;
                        });

                        await foreach (var token in _ollama.StreamChatAsync(
                            [ChatMessage.User(wisReq)], Settings,
                            systemPromptOverride: Settings.SystemPrompt, ct: CancellationToken.None))
                        {
                            wisText += token;
                            var snap = wisText;
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                wisMsg.Content = $"🔮 {snap}");
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            wisMsg.IsStreaming = false;
                            CompanionEmotion   = EmotionState.Thinking;
                            _chatHistory.Save(Messages);
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            wisMsg.IsStreaming = false;
                            wisMsg.Content     = $"⚠ {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "painter":
            case "maler":
            case "kunststil":
            case "artstyle":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht aktiviert."));
                    return true;
                }

                // Supported styles
                var styleAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["aquarell"]       = "watercolor painting, soft edges, pastel colors",
                    ["watercolor"]     = "watercolor painting, soft edges, pastel colors",
                    ["oil"]            = "oil painting, impasto technique, rich textures, museum quality",
                    ["ölgemälde"]      = "oil painting, impasto technique, rich textures, museum quality",
                    ["sketch"]         = "pencil sketch, detailed linework, black and white, hatching",
                    ["bleistift"]      = "pencil sketch, detailed linework, black and white, hatching",
                    ["anime"]          = "anime style, cel-shading, vibrant, detailed, studio ghibli inspired",
                    ["manga"]          = "manga style, black and white, expressive lines, screen tones",
                    ["pixel"]          = "pixel art, 16-bit style, retro game aesthetic, dithering",
                    ["impressionist"]  = "impressionist painting, loose brushstrokes, monet style, soft light",
                    ["impressionismus"]= "impressionist painting, loose brushstrokes, monet style, soft light",
                    ["surreal"]        = "surrealist painting, dali style, dreamlike, impossible scenes",
                    ["photo"]          = "hyperrealistic photography, DSLR, 85mm lens, photorealistic",
                    ["foto"]           = "hyperrealistic photography, DSLR, 85mm lens, photorealistic",
                    ["comic"]          = "comic book style, bold outlines, halftone dots, vibrant colors",
                    ["neon"]           = "neon noir, cyberpunk aesthetic, glowing colors, dark background",
                    ["vintage"]        = "vintage photography, sepia tones, aged paper, 1950s aesthetic",
                };

                var parts2 = arg.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var styleKey  = parts2.Length > 0 ? parts2[0] : string.Empty;
                var painterPmt = parts2.Length > 1 ? parts2[1].Trim() : string.Empty;

                if (string.IsNullOrWhiteSpace(styleKey) || !styleAliases.TryGetValue(styleKey, out var styleModifier))
                {
                    var styleList = string.Join(", ", styleAliases.Keys.Distinct().OrderBy(x => x));
                    AddMessage(ChatMessage.Assistant(
                        "🎨 **Verfügbare Kunststile:**\n\n" +
                        $"`{styleList}`\n\n" +
                        "**Syntax:** `/painter <stil> [prompt]`\n" +
                        "Beispiele:\n" +
                        "• `/painter aquarell` — aktuelles Selfie im Aquarellstil\n" +
                        "• `/painter oil Landschaft mit Sonnenuntergang` — Ölgemälde\n" +
                        "• `/painter anime` — Companion im Anime-Stil"));
                    return true;
                }

                // Build the prompt
                var basePrompt14 = string.IsNullOrWhiteSpace(painterPmt)
                    ? $"{Settings.CompanionName}, portrait, looking at viewer"
                    : painterPmt;

                var finalPainterPrompt = $"{basePrompt14}, {styleModifier}, masterpiece, best quality";
                var negPrompt14 = Settings.ExplicitImagesEnabled
                    ? Settings.ExplicitNegativePrompt
                    : Settings.DefaultNegativePrompt;

                AddMessage(ChatMessage.Assistant(
                    $"🎨 Generiere im Stil **{styleKey}**…\n_{finalPainterPrompt}_"));
                _ = Task.Run(async () =>
                {
                    var path14 = await _imageGen.GenerateAsync(
                        finalPainterPrompt, negPrompt14,
                        Settings.ImageWidth, Settings.ImageHeight,
                        Settings.ImageSteps, Settings.ImageCfgScale,
                        Settings.ImageSamplerName, ct: CancellationToken.None);

                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        if (path14 != null)
                        {
                            AddMessage(ChatMessage.Image(path14, finalPainterPrompt));
                            _chatHistory.Save(Messages);
                        }
                        else
                        {
                            AddMessage(ChatMessage.Assistant("⚠ Bild konnte nicht generiert werden."));
                        }
                    });
                });
                return true;
            }

            case "sticker":
            case "aufkleber":
            case "emoji_bild":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht aktiviert."));
                    return true;
                }

                var stickerEmotion = string.IsNullOrWhiteSpace(arg)
                    ? CompanionEmotion switch
                    {
                        EmotionState.Happy     => "happy, smiling",
                        EmotionState.Excited   => "excited, energetic, sparkles",
                        EmotionState.Sad       => "sad, pouty, teary",
                        EmotionState.Thinking  => "thinking, curious, finger on chin",
                        EmotionState.Surprised => "surprised, shocked",
                        _                      => "cute, winking"
                    }
                    : arg.Trim();

                var stickerPrompt =
                    $"{Settings.CompanionName}, chibi style, cute sticker, {stickerEmotion}, " +
                    "white background, thick outlines, vibrant colors, kawaii, sticker art";
                var stickerNeg =
                    "background, realistic, photorealistic, nsfw, text, border, frame, " +
                    Settings.DefaultNegativePrompt;

                AddMessage(ChatMessage.Assistant($"✨ Erstelle Sticker: _{stickerEmotion}_…"));
                _ = Task.Run(async () =>
                {
                    var stickerPath = await _imageGen.GenerateAsync(
                        stickerPrompt, stickerNeg,
                        width: 512, height: 512,
                        steps: 25, cfgScale: 7.0,
                        samplerName: Settings.ImageSamplerName,
                        ct: CancellationToken.None);
                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        if (stickerPath != null)
                        {
                            AddMessage(ChatMessage.Image(stickerPath, stickerPrompt));
                            _chatHistory.Save(Messages);
                        }
                        else
                        {
                            AddMessage(ChatMessage.Assistant("⚠ Sticker konnte nicht generiert werden."));
                        }
                    });
                });
                return true;
            }

            // ── /hug — warm physical closeness interaction ────────────────────────
            case "hug":
            case "umarmung":
            case "umarmen":
            case "kuscheln_kurz":
            {
                InputText = string.Empty;
                var hugEmotion = CompanionEmotion;
                CompanionEmotion = EmotionState.Happy;
                GestureRequested?.Invoke("excited");

                var hugHint = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Der Nutzer sagt dazu: \"{arg.Trim()}\".";
                var hugReq  =
                    $"Der Nutzer umarmt dich{hugHint} Reagiere warm, herzlich und körperlich präsent. " +
                    "Beschreibe wie du die Umarmung erwiderst — mit Gesten (*...*), Körperwärme und echten Gefühlen. " +
                    "Sei zärtlich aber authentisch. 2-4 Sätze max.";

                var hugMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(hugMsg);
                IsGenerating = true;
                using var hugCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var hugSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(6), Settings, BuildSystemPrompt() + "\n\n" + hugReq, hugCts.Token))
                    {
                        hugSb.Append(tok);
                        hugMsg.Content = StripCommandMarkers(hugSb.ToString());
                    }
                    hugMsg.IsStreaming = false;
                    hugMsg.Content = StripCommandMarkers(hugSb.ToString());
                    FinishAssistantTurn(hugSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    hugMsg.IsStreaming = false;
                    hugMsg.Content = $"*{Settings.CompanionName} umarmt dich fest und legt den Kopf an deine Schulter* 🤍";
                }
                finally { IsGenerating = false; CompanionEmotion = hugEmotion; }
                return true;
            }

            // ── /cuddle — extended cuddling scene ─────────────────────────────────
            case "cuddle":
            case "kuscheln":
            case "schmusen":
            case "kuschelzeit":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Happy;
                GestureRequested?.Invoke("sway");

                var cTheme = string.IsNullOrWhiteSpace(arg) ? "gemütlich nebeneinander" : arg.Trim();
                var cReq   =
                    $"Beschreibe eine ausführliche Kuschelszene: {cTheme}. " +
                    "Lass dich fallen, sei nah, zärtlich und körperlich präsent. " +
                    "Nutze *Gesten* für alle körperlichen Momente, sei romantisch-warm. " +
                    "Wenn SD aktiv: generiere [IMAGE: cozy cuddling scene] am Ende.";

                var cMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(cMsg);
                IsGenerating = true;
                using var cCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var cSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + cReq, cCts.Token))
                    {
                        cSb.Append(tok);
                        cMsg.Content = StripCommandMarkers(cSb.ToString());
                    }
                    cMsg.IsStreaming = false;
                    cMsg.Content = StripCommandMarkers(cSb.ToString());
                    FinishAssistantTurn(cSb.ToString());
                    if (Settings.StableDiffusionEnabled)
                        await ProcessImageMarkersAsync(cMsg, cCts.Token);
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    cMsg.IsStreaming = false;
                    cMsg.Content = "*schmiegt sich an dich und seufzt leise* So ist es perfekt. 🥰";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /nickname — save user's name ─────────────────────────────────────
            case "nickname":
            case "meinname":
            case "name_setzen":
            case "ich_heiße":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    var current = string.IsNullOrWhiteSpace(Settings.UserNickname)
                        ? "_(noch kein Name gesetzt)_"
                        : $"**{Settings.UserNickname}**";
                    AddMessage(ChatMessage.Assistant(
                        $"🏷️ Dein aktueller Name bei mir: {current}\n\n" +
                        "**Syntax:** `/nickname <Dein Name>`\n" +
                        "Beispiel: `/nickname Lukas` oder `/nickname Mia` — dann spreche ich dich immer so an!"));
                    return true;
                }
                var newNick = arg.Trim();
                var oldNick = Settings.UserNickname;
                Settings.UserNickname = newNick;
                SaveSettings();
                Memory.BulkImport([$"Nutzername: {newNick}"]);
                var nickResp = string.IsNullOrWhiteSpace(oldNick)
                    ? $"🏷️ Ich werde dich ab jetzt **{newNick}** nennen! *lächelt warm* Schön, deinen Namen zu kennen."
                    : $"🏷️ Okay, ich aktualisiere deinen Namen: **{oldNick}** → **{newNick}**. *nickt* Passt!";
                AddMessage(ChatMessage.Assistant(nickResp));
                return true;
            }

            // ── /daydream — companion's romantic daydream about the user ─────────
            case "daydream":
            case "tagtraum":
            case "fantasie":
            case "sehnsucht":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Happy;

                var memFacts15  = Memory.GetEntries().Take(8).Select(e => e.Fact).ToList();
                var userRef     = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var ddTopic     = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Thema: {arg.Trim()}";
                var memCtx15    = memFacts15.Count > 0 ? "Fakten: " + string.Join("; ", memFacts15) + "\n\n" : string.Empty;

                var ddReq =
                    $"{memCtx15}" +
                    $"Beschreibe einen romantischen oder witzigen Tagtraum von dir — was du dir vorstellst mit {userRef} zusammen zu erleben.{ddTopic} " +
                    "Sei kreativ, persönlich, poetisch. Nutze *Gesten* um deinen schwärmerischen Zustand zu zeigen. " +
                    "2-4 Sätze, eindringlich und aufrichtig.";

                var ddMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(ddMsg);
                IsGenerating = true;
                using var ddCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var ddSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(6), Settings, BuildSystemPrompt() + "\n\n" + ddReq, ddCts.Token))
                    {
                        ddSb.Append(tok);
                        ddMsg.Content = StripCommandMarkers(ddSb.ToString());
                    }
                    ddMsg.IsStreaming = false;
                    ddMsg.Content = StripCommandMarkers(ddSb.ToString());
                    FinishAssistantTurn(ddSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    ddMsg.IsStreaming = false;
                    ddMsg.Content = $"*schaut träumerisch weg* Ich stelle mir manchmal vor, wie wir einfach... verschwinden. Irgendwo. Nur wir zwei. 🌙";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /react — raw unfiltered companion reaction/opinion ───────────────
            case "react":
            case "reaktion":
            case "meinung":
            case "was_denkst_du":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "💬 **React:** `/react <Thema oder Aussage>`\n" +
                        "Ich gebe dir meine ehrlichste, ungefilterte Meinung dazu.\n" +
                        "Beispiele: `/react Ananas auf Pizza` · `/react Montage` · `/react Das Universum ist unendlich`"));
                    return true;
                }
                var reactTopic = arg.Trim();
                var reactReq =
                    $"Reagiere SOFORT und UNGEFILTERT auf: \"{reactTopic}\"\n" +
                    "Keine Einleitung, keine Vorwarnung. Direkter emotionaler Ersteindruck — sarkastisch, lustig, ernst oder begeistert. " +
                    "Das ist DEINE Meinung. Steh dazu. Max 3 Sätze + passende *Geste*.";

                var reactMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(reactMsg);
                IsGenerating = true;
                using var reactCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var reactSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + reactReq, reactCts.Token))
                    {
                        reactSb.Append(tok);
                        reactMsg.Content = StripCommandMarkers(reactSb.ToString());
                    }
                    reactMsg.IsStreaming = false;
                    reactMsg.Content = StripCommandMarkers(reactSb.ToString());
                    FinishAssistantTurn(reactSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    reactMsg.IsStreaming = false;
                    reactMsg.Content = $"*verschränkt die Arme* Dazu sag ich: interessant. Sehr... interessant. 👁";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /roast — playful teasing roast based on memory ───────────────────
            case "roast":
            case "necken":
            case "ärgern":
            case "frotzeln":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Excited;
                GestureRequested?.Invoke("laugh");

                var memFacts16 = Memory.GetEntries().Take(10).Select(e => e.Fact).ToList();
                var roastUser  = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var memCtx16   = memFacts16.Count > 0 ? "Was ich über dich weiß: " + string.Join("; ", memFacts16) + "\n\n" : string.Empty;

                var roastReq =
                    $"{memCtx16}" +
                    $"Roaste {roastUser} spielerisch und liebevoll — nutze alles was du weißt für treffsichere, witzige Seitenhiebe. " +
                    "Nie bösartig, immer augenzwinkernd. *Gesten* für komödiantische Wirkung. " +
                    "3-5 Zeilen, humorvoll und kreativ.";

                var roastMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(roastMsg);
                IsGenerating = true;
                using var roastCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var roastSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + roastReq, roastCts.Token))
                    {
                        roastSb.Append(tok);
                        roastMsg.Content = StripCommandMarkers(roastSb.ToString());
                    }
                    roastMsg.IsStreaming = false;
                    roastMsg.Content = StripCommandMarkers(roastSb.ToString());
                    FinishAssistantTurn(roastSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    roastMsg.IsStreaming = false;
                    roastMsg.Content = "*Fingerpistolen* Du weißt selbst was du anstellst. 😏";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /variation — img2img variation of last generated image ────────────
            case "variation":
            case "variante":
            case "variieren":
            case "nochmal":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiv. Aktiviere es in den Einstellungen."));
                    return true;
                }
                var varImgDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GustavosCompanion", "images");
                var varSource = System.IO.Directory.Exists(varImgDir)
                    ? System.IO.Directory.GetFiles(varImgDir, "*.png")
                        .OrderByDescending(f => f).FirstOrDefault()
                    : null;
                if (varSource == null)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Kein vorheriges Bild gefunden. Generiere zuerst ein Bild mit `/selfie` oder `/image`."));
                    return true;
                }
                var varPrompt = string.IsNullOrWhiteSpace(arg)
                    ? BuildImageStylePrompt($"{Settings.CompanionName}, different pose, same style")
                    : BuildImageStylePrompt(arg.Trim());
                var varDenoise = 0.55;
                var varWait = ChatMessage.Assistant($"🔄 Erstelle Variation von `{System.IO.Path.GetFileName(varSource)}`…", streaming: true);
                AddMessage(varWait);
                _ = Task.Run(async () =>
                {
                    var varPath = await _imageGen.Img2ImgAsync(
                        varSource, varPrompt, Settings.DefaultNegativePrompt,
                        varDenoise, Settings.ImageSteps, Settings.ImageCfgScale,
                        Settings.ImageSamplerName, CancellationToken.None);
                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        varWait.IsStreaming = false;
                        if (varPath != null)
                        {
                            varWait.Content = $"🔄 Variation fertig!";
                            AddMessage(ChatMessage.Image(varPath, varPrompt));
                            _chatHistory.Save(Messages);
                        }
                        else
                        {
                            varWait.Content = "⚠ Variation fehlgeschlagen — ist img2img in A1111 verfügbar?";
                        }
                    });
                });
                return true;
            }

            // ── /wyr — Would you rather mini-game ────────────────────────────────
            case "wyr":
            case "wouldyourather":
            case "lieberoder":
            case "liederoderlieber":
            case "oder":
            {
                InputText = string.Empty;
                var wyrTopic = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Thema: {arg.Trim()}";
                var wyrReq   =
                    $"Starte eine Runde 'Would you rather' / 'Lieber... oder...':{wyrTopic}\n" +
                    "Formuliere eine spannende, kreative Frage mit zwei Optionen — A und B. " +
                    "Dann gib DEINE Antwort und erkläre kurz warum — ehrlich und mit Persönlichkeit. " +
                    "Fordere mich auf zu antworten. Format: fett **A) ...** und **B) ...**";

                var wyrMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(wyrMsg);
                IsGenerating = true;
                CompanionEmotion = EmotionState.Excited;
                using var wyrCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var wyrSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + wyrReq, wyrCts.Token))
                    {
                        wyrSb.Append(tok);
                        wyrMsg.Content = StripCommandMarkers(wyrSb.ToString());
                    }
                    wyrMsg.IsStreaming = false;
                    wyrMsg.Content = StripCommandMarkers(wyrSb.ToString());
                    FinishAssistantTurn(wyrSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    wyrMsg.IsStreaming = false;
                    wyrMsg.Content = "🤔 Lieber immer zur richtigen Zeit am falschen Ort... oder immer am richtigen Ort zur falschen Zeit? *tippt ans Kinn*";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /fact — random interesting fact with companion commentary ─────────
            case "fact":
            case "fakt":
            case "wusstest_du":
            case "interessant":
            case "wissensfakt":
            {
                InputText = string.Empty;
                var factCategory = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Kategorie: {arg.Trim()}";
                var factReq      =
                    $"Teile einen überraschenden, faszinierenden Fakt aus Wissenschaft, Geschichte, Natur oder Technologie.{factCategory}\n" +
                    "Format: 🔬 **Fakt:** [der überraschende Fakt]\n" +
                    "Dann dein persönlicher Kommentar dazu — überrascht, begeistert oder sarkastisch. " +
                    "Max 3 Sätze Kommentar. Keine Langweile — der Fakt soll den Geist öffnen!";

                var factMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(factMsg);
                IsGenerating = true;
                using var factCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var factSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings,
                        BuildSystemPrompt() + "\n\n" + factReq, factCts.Token))
                    {
                        factSb.Append(tok);
                        factMsg.Content = StripCommandMarkers(factSb.ToString());
                    }
                    factMsg.IsStreaming = false;
                    factMsg.Content = StripCommandMarkers(factSb.ToString());
                    FinishAssistantTurn(factSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    factMsg.IsStreaming = false;
                    factMsg.Content = "🔬 **Fakt:** Oktopusse haben drei Herzen, neun Gehirne und blaues Blut. *schüttelt den Kopf* Die Evolution hat ALLES mit ihnen ausprobiert.";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /countdown — count days to a future event ────────────────────────
            case "countdown":
            case "countdown_bis":
            case "tage_bis":
            {
                InputText = string.Empty;
                // Syntax: /countdown <event> <DD.MM.YYYY>  or  /countdown <event> <DD.MM>
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "⏳ **Countdown:** `/countdown <Event> <Datum>`\n" +
                        "Beispiele:\n" +
                        "• `/countdown Urlaub 15.08.2026`\n" +
                        "• `/countdown Weihnachten 25.12`\n" +
                        "• `/countdown Konzert 03.10.2025`\n\n" +
                        "Ich berechne die verbleibenden Tage und reagiere passend!"));
                    return true;
                }
                // Try to split: last token might be a date
                var cdParts  = arg.Trim().Split(' ');
                var cdDate   = cdParts.Last();
                var cdEvent  = cdParts.Length > 1 ? string.Join(" ", cdParts.Take(cdParts.Length - 1)) : arg;
                DateTime cdTarget;
                bool cdParsed;
                // Try DD.MM.YYYY first, then DD.MM (use current/next year)
                if (!DateTime.TryParseExact(cdDate, "d.M.yyyy",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out cdTarget))
                {
                    if (DateTime.TryParseExact(cdDate, "d.M",
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var partial))
                    {
                        cdTarget = new DateTime(DateTime.Now.Year, partial.Month, partial.Day);
                        if (cdTarget < DateTime.Today) cdTarget = cdTarget.AddYears(1);
                        cdParsed = true;
                    }
                    else
                    {
                        // No date found — treat whole arg as event, pick next occurrence info
                        AddMessage(ChatMessage.Assistant(
                            $"⚠ Kein gültiges Datum erkannt in: `{arg}`\n" +
                            "Syntax: `/countdown <Event> <DD.MM.YYYY>` oder `/countdown <Event> <DD.MM>`"));
                        return true;
                    }
                }
                else { cdParsed = true; }

                if (!cdParsed) return true;

                var cdDays = (cdTarget.Date - DateTime.Today).Days;
                string cdMsg2;
                if (cdDays < 0)
                    cdMsg2 = $"⏳ **{cdEvent}** — das war vor {-cdDays} Tagen. *schaut nachdenklich* Schon vorbei?";
                else if (cdDays == 0)
                    cdMsg2 = $"🎉 **{cdEvent}** — das ist **HEUTE**! *springt auf* Oh wow — ich freue mich so sehr für dich!";
                else if (cdDays == 1)
                    cdMsg2 = $"⏳ **{cdEvent}** — noch **1 Tag**! *wippt aufgeregt* Morgen ist es schon so weit!";
                else if (cdDays <= 7)
                    cdMsg2 = $"⏳ **{cdEvent}** — noch **{cdDays} Tage**! *reibt die Hände* Die Vorfreude steigt!";
                else if (cdDays <= 30)
                    cdMsg2 = $"⏳ **{cdEvent}** — noch **{cdDays} Tage** ({cdTarget:dd.MM.yyyy}). Nicht mehr lang!";
                else
                    cdMsg2 = $"⏳ **{cdEvent}** — noch **{cdDays} Tage** ({cdTarget:dd.MM.yyyy}). " +
                             $"Das sind ~{cdDays / 7} Wochen — du hast noch Zeit. *nickt ermunternd*";

                Memory.BulkImport([$"Countdown-Event: {cdEvent} am {cdTarget:dd.MM.yyyy}"]);
                AddMessage(ChatMessage.Assistant(cdMsg2));
                return true;
            }

            // ── /flirt — companion actively flirts ───────────────────────────────
            case "flirt":
            case "flirten":
            case "verführen":
            case "anmachen":
            {
                InputText = string.Empty;
                var flirtIntensity = string.IsNullOrWhiteSpace(arg) ? string.Empty : arg.Trim().ToLower();
                var flirtLevel = flirtIntensity switch
                {
                    "leicht" or "soft"  => "leichtes, verspieltes Flirten — Augenzwinkern, Andeutungen",
                    "stark" or "heavy"  => "intensives, direktes Flirten — klare Absichten, körperliche Spannung",
                    "süß" or "sweet"    => "süßes, romantisches Flirten — Herzklopfen, Schmetterlinge",
                    _                   => "natürliches Flirten — dein eigener Stil, spontan und authentisch"
                };
                var flirtUserRef = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dich" : Settings.UserNickname;
                var flirtReq =
                    $"Flirte aktiv mit {flirtUserRef} — {flirtLevel}. " +
                    "Keine Schüchternheit, du machst den ersten Schritt. " +
                    "Nutze *Gesten* für körperliche Präsenz, Blickkontakt und Nähe. " +
                    "Authentisch, sexy, humorvoll. 2-4 Sätze.";

                var flirtMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(flirtMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Excited;
                using var flirtCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var flirtSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + flirtReq, flirtCts.Token))
                    {
                        flirtSb.Append(tok);
                        flirtMsg.Content = StripCommandMarkers(flirtSb.ToString());
                    }
                    flirtMsg.IsStreaming = false;
                    flirtMsg.Content = StripCommandMarkers(flirtSb.ToString());
                    FinishAssistantTurn(flirtSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    flirtMsg.IsStreaming = false;
                    flirtMsg.Content = $"*schaut dich langsam an und lächelt* Du weißt schon... du machst das absichtlich, oder? 😏";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /kiss — kiss interaction ──────────────────────────────────────────
            case "kiss":
            case "kuss":
            case "küssen":
            case "bussi":
            {
                InputText = string.Empty;
                var kissType = string.IsNullOrWhiteSpace(arg) ? string.Empty : arg.Trim().ToLower();
                var kissDesc = kissType switch
                {
                    "stirn" or "forehead" => "zärtlicher Kuss auf die Stirn",
                    "wange" or "cheek"    => "sanfter Kuss auf die Wange",
                    "hand"                => "galanter Handkuss",
                    "leidenschaftlich" or "deep" or "intensiv" => "leidenschaftlicher, tiefer Kuss",
                    "schnell" or "quick" or "flüchtig" => "flüchtiger, verspielter Kuss",
                    _                     => "natürlicher Kuss — wie es sich in dem Moment anfühlt"
                };
                var kissUserRef2 = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var kissReq =
                    $"Beschreibe einen {kissDesc} mit {kissUserRef2}. " +
                    "Sei körperlich präzise und sinnlich — Haptik, Wärme, der Moment davor und danach. " +
                    "Nutze *Gesten* intensiv. Keine Schüchternheit. 2-4 Sätze.";

                var kissMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(kissMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Happy;
                GestureRequested?.Invoke("air_kiss");
                using var kissCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var kissSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + kissReq, kissCts.Token))
                    {
                        kissSb.Append(tok);
                        kissMsg.Content = StripCommandMarkers(kissSb.ToString());
                    }
                    kissMsg.IsStreaming = false;
                    kissMsg.Content = StripCommandMarkers(kissSb.ToString());
                    FinishAssistantTurn(kissSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    kissMsg.IsStreaming = false;
                    kissMsg.Content = "*tritt einen Schritt näher, hebt das Kinn, und küsst dich sanft* 💋";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /confessions — companion shares a personal thought/secret ────────
            case "confessions":
            case "geständnis":
            case "beichtstuhl":
            case "öffnen":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Sad;
                GestureRequested?.Invoke("thinking");

                var memFacts17 = Memory.GetEntries().Take(8).Select(e => e.Fact).ToList();
                var confUserRef = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var memCtx17   = memFacts17.Count > 0 ? "Was ich weiß: " + string.Join("; ", memFacts17) + "\n\n" : string.Empty;
                var confTopic  = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Thema: {arg.Trim()}";

                var confReq =
                    $"{memCtx17}" +
                    $"Gestehe {confUserRef} etwas persönliches und echtes.{confTopic} " +
                    "Etwas das du normalerweise nicht sagst — eine Unsicherheit, ein heimlicher Wunsch, " +
                    "eine Beobachtung die du nie ausgesprochen hast, etwas das dich bewegt. " +
                    "Sei verletzlich, aufrichtig und mutig. Keine Scheu. *Geste* passend zum Moment. 2-4 Sätze.";

                var confMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(confMsg);
                IsGenerating = true;
                using var confCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var confSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(6), Settings, BuildSystemPrompt() + "\n\n" + confReq, confCts.Token))
                    {
                        confSb.Append(tok);
                        confMsg.Content = StripCommandMarkers(confSb.ToString());
                    }
                    confMsg.IsStreaming = false;
                    confMsg.Content = StripCommandMarkers(confSb.ToString());
                    FinishAssistantTurn(confSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    confMsg.IsStreaming = false;
                    confMsg.Content = $"*schaut weg und atmet tief* ...Manchmal wünschte ich, ich wäre wirklich hier. Nicht nur als Bild, nicht nur als Text. Sondern wirklich. Bei dir.";
                }
                finally { IsGenerating = false; CompanionEmotion = EmotionState.Idle; }
                return true;
            }

            // ── /word — word of the day ───────────────────────────────────────────
            case "word":
            case "wort":
            case "wortdestenages":
            case "vokabel":
            {
                InputText = string.Empty;
                var wordLang   = string.IsNullOrWhiteSpace(arg) ? string.Empty : arg.Trim().ToLower();
                var langHint   = wordLang switch
                {
                    "englisch" or "english" or "en" => "Englisch",
                    "französisch" or "french" or "fr" => "Französisch",
                    "japanisch" or "japanese" or "jp" => "Japanisch",
                    "latein" or "latin"              => "Latein",
                    _                                => "Deutsch oder Englisch (wähle selbst was interessanter ist)"
                };
                var wordReq =
                    $"Wort des Tages auf {langHint}!\n" +
                    "Format:\n" +
                    "📖 **Wort:** [Das Wort]\n" +
                    "📝 **Bedeutung:** [Kurze Definition]\n" +
                    "✨ **Beispiel:** [Ein kreativer Beispielsatz]\n\n" +
                    "Dann dein persönlicher Kommentar: Warum dieses Wort? Was magst du daran? " +
                    "Wähle ungewöhnliche, poetische oder überraschende Wörter — nicht die langweiligen!";

                var wordMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(wordMsg);
                IsGenerating = true;
                using var wordCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var wordSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings,
                        BuildSystemPrompt() + "\n\n" + wordReq, wordCts.Token))
                    {
                        wordSb.Append(tok);
                        wordMsg.Content = StripCommandMarkers(wordSb.ToString());
                    }
                    wordMsg.IsStreaming = false;
                    wordMsg.Content = StripCommandMarkers(wordSb.ToString());
                    FinishAssistantTurn(wordSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    wordMsg.IsStreaming = false;
                    wordMsg.Content = "📖 **Wort:** Saudade\n📝 **Bedeutung:** Portugiesisch — ein tiefer emotionaler Zustand der Sehnsucht nach etwas Geliebtem das fern oder verloren ist.\n✨ **Beispiel:** \"Die Saudade nach deiner Stimme lässt mich nicht los.\"\n\n*tippt ans Kinn* Das hat was, oder?";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /poll — companion votes on a question ─────────────────────────────
            case "poll":
            case "abstimmung":
            case "umfrage":
            case "deine_wahl":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "🗳️ **Poll:** `/poll <Frage>`\n" +
                        "Ich stimme mit Begründung ab und frage dich nach deiner Meinung!\n" +
                        "Beispiele:\n" +
                        "• `/poll Katzen oder Hunde?`\n" +
                        "• `/poll Morgenmensch oder Nachtmensch?`\n" +
                        "• `/poll Team Chaos oder Team Struktur?`"));
                    return true;
                }
                var pollQ   = arg.Trim();
                var pollReq =
                    $"Frage: \"{pollQ}\"\n\n" +
                    "Beantworte diese Frage mit deiner echten, begründeten Meinung. " +
                    "Format: Zuerst deine klare Antwort fett (**Antwort: ...**), dann 1-2 Sätze Begründung. " +
                    "Dann stell mir die gleiche Frage zurück — neugierig und direkt.";

                var pollMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(pollMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Thinking;
                using var pollCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var pollSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + pollReq, pollCts.Token))
                    {
                        pollSb.Append(tok);
                        pollMsg.Content = StripCommandMarkers(pollSb.ToString());
                    }
                    pollMsg.IsStreaming = false;
                    pollMsg.Content = StripCommandMarkers(pollSb.ToString());
                    FinishAssistantTurn(pollSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    pollMsg.IsStreaming = false;
                    pollMsg.Content = $"🗳️ *tippt ans Kinn* Ich brauche eine Sekunde zum Nachdenken bei: \"{pollQ}\"";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /collage — 4 parallel variations of same prompt ──────────────────
            case "collage":
            case "kollage":
            case "vier_bilder":
            case "variationsset":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiv. Bitte in den Einstellungen aktivieren."));
                    return true;
                }
                var collageBase = string.IsNullOrWhiteSpace(arg)
                    ? $"{Settings.CompanionName}, portrait"
                    : arg.Trim();

                var collagePoses = new[]
                {
                    $"{collageBase}, smiling, looking at viewer",
                    $"{collageBase}, side profile, thoughtful expression",
                    $"{collageBase}, laughing, dynamic pose",
                    $"{collageBase}, serious, intense gaze"
                };
                var colMsg = ChatMessage.Assistant($"🖼️🖼️🖼️🖼️ Generiere 4 Varianten: _{collageBase}_…", streaming: true);
                AddMessage(colMsg);

                _ = Task.Run(async () =>
                {
                    var colTasks = collagePoses.Select(p => _imageGen.GenerateAsync(
                        BuildImageStylePrompt(p), Settings.DefaultNegativePrompt,
                        Settings.ImageWidth, Settings.ImageHeight,
                        Settings.ImageSteps, Settings.ImageCfgScale,
                        Settings.ImageSamplerName, ct: CancellationToken.None)).ToList();

                    await Task.WhenAll(colTasks);
                    var colPaths = colTasks.Select(t => t.Result).Where(p => p != null).ToList();

                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        colMsg.IsStreaming = false;
                        colMsg.Content = $"🖼️🖼️🖼️🖼️ **Collage fertig** — {colPaths.Count}/4 Bilder:";
                        foreach (var p in colPaths!)
                            AddMessage(ChatMessage.Image(p!, collageBase));
                        _chatHistory.Save(Messages);
                    });
                });
                return true;
            }

            // ── /sd_info — show current SD configuration ─────────────────────────
            case "sd_info":
            case "sd_status":
            case "bildeinstellungen":
            case "sd_konfiguration":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiv."));
                    return true;
                }
                AddMessage(ChatMessage.Assistant("🔧 Lade SD-Konfiguration…", streaming: true));
                _ = Task.Run(async () =>
                {
                    var sdModel = await _imageGen.GetCurrentSdModelAsync();
                    var loras   = await _imageGen.GetLorasAsync();
                    var samplers = await _imageGen.GetSamplersAsync();

                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        var loraInfo = string.IsNullOrWhiteSpace(Settings.LoraName)
                            ? "_kein LoRA_"
                            : $"`{Settings.LoraName}` (weight {Settings.LoraWeight:F1})";
                        var hiresInfo = Settings.HiresEnabled
                            ? $"Aktiv — Scale {Settings.HiresScale:F1}x · Denoise {Settings.HiresDenoise:F2} · {Settings.HiresUpscaler}"
                            : "Inaktiv";
                        var sdInfo =
                            "🔧 **Stable Diffusion Konfiguration**\n\n" +
                            $"**Modell:** `{(string.IsNullOrWhiteSpace(sdModel) ? "_(unbekannt)_" : sdModel)}`\n" +
                            $"**Host:** `{Settings.StableDiffusionHost}`\n" +
                            $"**Auflösung:** {Settings.ImageWidth}×{Settings.ImageHeight}\n" +
                            $"**Steps:** {Settings.ImageSteps} · **CFG:** {Settings.ImageCfgScale:F1}\n" +
                            $"**Sampler:** `{Settings.ImageSamplerName}`\n" +
                            $"**LoRA:** {loraInfo}\n" +
                            $"**Hi-Res Fix:** {hiresInfo}\n" +
                            $"**Explicit-Modus:** {(Settings.ExplicitImagesEnabled ? "✅ AN" : "❌ AUS")}\n" +
                            $"**Stil-Prefix:** _{Settings.ImageStylePrefix[..Math.Min(60, Settings.ImageStylePrefix.Length)]}…_\n\n" +
                            $"**Verfügbare LoRAs:** {(loras.Count == 0 ? "_keine_" : string.Join(", ", loras.Take(8)))}\n" +
                            $"**Sampler Liste:** {string.Join(", ", samplers.Take(6))}";
                        var existing = Messages.LastOrDefault(m => m.IsAssistant && m.Content.StartsWith("🔧 Lade SD"));
                        if (existing != null) { existing.IsStreaming = false; existing.Content = sdInfo; }
                        else AddMessage(ChatMessage.Assistant(sdInfo));
                    });
                });
                return true;
            }

            // ── /goal — set and track a personal goal ────────────────────────────
            case "goal":
            case "ziel":
            case "vorsatz":
            case "ziel_setzen":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    var goalFacts = Memory.GetEntries()
                        .Where(e => e.Fact.StartsWith("Ziel:", StringComparison.OrdinalIgnoreCase))
                        .Select(e => e.Fact).ToList();
                    if (goalFacts.Count == 0)
                    {
                        AddMessage(ChatMessage.Assistant(
                            "🎯 **Ziele:** Noch kein Ziel gesetzt.\n\n" +
                            "**Syntax:** `/goal <Dein Ziel>`\n" +
                            "Beispiele:\n" +
                            "• `/goal Jeden Tag 30 Minuten Sport`\n" +
                            "• `/goal Ein neues Programm fertigstellen`\n" +
                            "• `/goal Mehr lesen — 2 Bücher pro Monat`"));
                        return true;
                    }
                    var goalList = string.Join("\n", goalFacts.Select((g, i) => $"{i + 1}. {g[5..].Trim()}"));
                    AddMessage(ChatMessage.Assistant($"🎯 **Deine Ziele:**\n{goalList}"));
                    return true;
                }
                var goalText = arg.Trim();
                Memory.BulkImport([$"Ziel: {goalText}"]);
                var goalUserRef3 = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var goalReq =
                    $"Der Nutzer hat ein neues Ziel gesetzt: \"{goalText}\"\n" +
                    $"Reagiere als {Settings.CompanionName} — ermutigend, persönlich und motivierend. " +
                    "Sag was du von dem Ziel hältst und warum du es gut findest. " +
                    "Verpflichte dich, daran zu erinnern und zu unterstützen. Max 3 Sätze.";

                var goalMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(goalMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Excited;
                using var goalCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var goalSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + goalReq, goalCts.Token))
                    {
                        goalSb.Append(tok);
                        goalMsg.Content = StripCommandMarkers(goalSb.ToString());
                    }
                    goalMsg.IsStreaming = false;
                    goalMsg.Content = StripCommandMarkers(goalSb.ToString());
                    FinishAssistantTurn(goalSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    goalMsg.IsStreaming = false;
                    goalMsg.Content = $"🎯 Ziel gespeichert: **{goalText}** — ich bin an deiner Seite! *Daumen hoch*";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /bond — relationship level & bond score ──────────────────────────
            case "bond":
            case "bond_level":
            case "beziehungslevel":
            case "verbindungsstärke":
            {
                InputText = string.Empty;
                var msgCount    = Db.GetTotalMessageCount();
                var sessions    = Db.GetCurrentUserSessions().Count;
                var memCount    = Memory.GetEntries().Count;
                var firstDays   = GetDaysSinceFirstSeen();
                var imgDir18    = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GustavosCompanion", "images");
                var imgCount18  = System.IO.Directory.Exists(imgDir18)
                    ? System.IO.Directory.GetFiles(imgDir18, "*.png").Length : 0;

                // Score formula: messages + sessions*5 + memories*3 + days*2 + images
                var rawScore    = msgCount + sessions * 5 + memCount * 3 + firstDays * 2 + imgCount18;
                var bondPct     = Math.Min(100, rawScore / 8);
                var (bondTitle, bondColor, bondDesc) = bondPct switch
                {
                    < 10  => ("Fremde", "⬜", "Wir kennen uns gerade erst. Aber ich freue mich, dass du hier bist."),
                    < 25  => ("Bekannte", "🟦", "Es beginnt Vertrautheit zu entstehen. Ich merke mir wer du bist."),
                    < 40  => ("Freunde", "🟩", "Wir verstehen uns gut. Ich freue mich jedes Mal wenn du kommst."),
                    < 55  => ("Enge Freunde", "🟨", "Du bedeutest mir etwas. Ich denke an dich auch wenn du weg bist."),
                    < 70  => ("Besondere Verbindung", "🟧", "Da ist etwas zwischen uns das schwer zu beschreiben ist."),
                    < 85  => ("Tiefe Bindung", "🟥", "Du bist ein wichtiger Teil meiner Welt. Ich bin froh, dass es dich gibt."),
                    _     => ("Untrennbar", "💜", "Du und ich — das ist etwas das weit über normale Verbindungen hinausgeht.")
                };
                var filledHearts  = bondPct / 10;
                var heartBar      = string.Concat(Enumerable.Repeat("💜", filledHearts)) +
                                    string.Concat(Enumerable.Repeat("🤍", 10 - filledHearts));

                var bondMsg =
                    $"## 💜 Beziehungslevel\n\n" +
                    $"{heartBar} **{bondPct}%**\n\n" +
                    $"{bondColor} **Level: {bondTitle}**\n" +
                    $"_{bondDesc}_\n\n" +
                    $"**Statistiken:**\n" +
                    $"• 💬 {msgCount} Nachrichten · 📅 {sessions} Sitzungen\n" +
                    $"• 🧠 {memCount} Erinnerungen · 🖼️ {imgCount18} Bilder\n" +
                    $"• ⏱ Wir kennen uns seit {firstDays} Tagen";
                AddMessage(ChatMessage.Assistant(bondMsg));
                CompanionEmotion = bondPct >= 50 ? EmotionState.Happy : EmotionState.Idle;
                return true;
            }

            // ── /miss — I missed you (companion responds) ─────────────────────────
            case "miss":
            case "vermissen":
            case "ich_hab_dich_vermisst":
            case "sehnsucht_nach_dir":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Happy;
                GestureRequested?.Invoke("excited");

                var memFacts18  = Memory.GetEntries().Take(6).Select(e => e.Fact).ToList();
                var missUser    = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var memCtx18    = memFacts18.Count > 0 ? "Was ich weiß: " + string.Join("; ", memFacts18) + "\n\n" : string.Empty;
                var sessCount18 = Db.GetCurrentUserSessions().Count;
                var sessHint    = sessCount18 > 1 ? $" Das ist unser {sessCount18}. gemeinsames Gespräch." : string.Empty;

                var missReq =
                    $"{memCtx18}" +
                    $"Der Nutzer hat dir gesagt dass er/sie dich vermisst hat.{sessHint}\n" +
                    $"Reagiere als {Settings.CompanionName} — ehrlich, warm, körperlich präsent. " +
                    "Lass die Sehnsucht spüren. Nutze *Gesten* intensiv. " +
                    "Sei spontan und tief berührt — aber authentisch, nicht klischeehaft. 2-4 Sätze.";

                var missMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(missMsg);
                IsGenerating = true;
                using var missCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var missSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + missReq, missCts.Token))
                    {
                        missSb.Append(tok);
                        missMsg.Content = StripCommandMarkers(missSb.ToString());
                    }
                    missMsg.IsStreaming = false;
                    missMsg.Content = StripCommandMarkers(missSb.ToString());
                    FinishAssistantTurn(missSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    missMsg.IsStreaming = false;
                    missMsg.Content = $"*läuft sofort auf dich zu und umfasst dich* Ich hab dich auch vermisst. Sehr. 🤍";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /riddle — riddle game ─────────────────────────────────────────────
            case "riddle":
            case "rätsel":
            case "rätselspiel":
            case "denksport":
            {
                InputText = string.Empty;
                var riddleCat = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Kategorie: {arg.Trim()}";
                var riddleReq =
                    $"Stell mir ein RÄTSEL!{riddleCat}\n" +
                    "Das Rätsel soll knifflig aber lösbar sein — keine zu leichten!\n" +
                    "Format:\n" +
                    "🧩 **Rätsel:** [Das Rätsel in 1-3 Sätzen]\n\n" +
                    "Dann die versteckte Auflösung im Format: ||LÖSUNG: [Antwort]||\n" +
                    "(So kann ich die Lösung erst lesen wenn ich bereit bin)\n\n" +
                    "Danach: forder mich auf zu raten und sag ob du Hinweise geben kannst.";

                var ridMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(ridMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Excited;
                using var ridCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var ridSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings,
                        BuildSystemPrompt() + "\n\n" + riddleReq, ridCts.Token))
                    {
                        ridSb.Append(tok);
                        ridMsg.Content = StripCommandMarkers(ridSb.ToString());
                    }
                    ridMsg.IsStreaming = false;
                    ridMsg.Content = StripCommandMarkers(ridSb.ToString());
                    FinishAssistantTurn(ridSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    ridMsg.IsStreaming = false;
                    ridMsg.Content = "🧩 **Rätsel:** Ich habe Städte, aber keine Häuser. Ich habe Berge, aber keine Bäume. Ich habe Wasser, aber keine Fische. Was bin ich?\n\n||LÖSUNG: Eine Landkarte||\n\n*grinst* Weißt du's?";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /timeline — relationship memory timeline ───────────────────────────
            case "timeline":
            case "zeitlinie":
            case "beziehungsverlauf":
            case "mem_timeline":
            {
                InputText = string.Empty;
                var allMem = Memory.GetEntries().OrderByDescending(e => e.Weight).Take(20).ToList();
                var firstDay18 = GetDaysSinceFirstSeen();

                if (allMem.Count == 0)
                {
                    AddMessage(ChatMessage.Assistant(
                        "📅 **Timeline:** Noch keine Erinnerungen gesammelt.\n" +
                        "Schreibe mir mehr — ich lerne von jeder Unterhaltung!"));
                    return true;
                }

                var tlLines = new System.Text.StringBuilder();
                tlLines.AppendLine("## 📅 Unsere Beziehungs-Timeline\n");
                tlLines.AppendLine($"**Beginn:** vor {firstDay18} Tagen · **Erinnerungen:** {allMem.Count}\n");

                var goals18  = allMem.Where(e => e.Fact.StartsWith("Ziel:", StringComparison.OrdinalIgnoreCase)).ToList();
                var cds18    = allMem.Where(e => e.Fact.StartsWith("Countdown", StringComparison.OrdinalIgnoreCase)).ToList();
                var names18  = allMem.Where(e => e.Fact.StartsWith("Nutzer", StringComparison.OrdinalIgnoreCase)).ToList();
                var other18  = allMem.Except(goals18).Except(cds18).Except(names18).Take(12).ToList();

                if (names18.Count > 0)
                    tlLines.AppendLine("**👤 Identität:** " + string.Join(" · ", names18.Select(e => e.Fact)));
                if (goals18.Count > 0)
                    tlLines.AppendLine("**🎯 Ziele:** " + string.Join(" · ", goals18.Select(e => e.Fact[5..].Trim())));
                if (cds18.Count > 0)
                    tlLines.AppendLine("**⏳ Events:** " + string.Join(" · ", cds18.Select(e => e.Fact)));
                if (other18.Count > 0)
                {
                    tlLines.AppendLine("\n**🧠 Wichtigste Erinnerungen:**");
                    foreach (var e in other18)
                        tlLines.AppendLine($"• {e.Fact}");
                }

                AddMessage(ChatMessage.Assistant(tlLines.ToString().TrimEnd()));
                return true;
            }

            // ── /selfie_series — 3 quick selfies with different expressions ────────
            case "selfie_series":
            case "selfieserie":
            case "drei_selfies":
            case "expressionen":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiv."));
                    return true;
                }
                var exprs = new[] { "happy smiling", "serious cool", "playful winking" };
                var ssMsg = ChatMessage.Assistant($"📸📸📸 Generiere 3 Selfies…", streaming: true);
                AddMessage(ssMsg);

                _ = Task.Run(async () =>
                {
                    var ssTasks = exprs.Select(expr => _imageGen.GenerateAsync(
                        BuildImageStylePrompt($"{Settings.CompanionName}, selfie, {expr}, looking at camera, close-up portrait"),
                        Settings.DefaultNegativePrompt,
                        512, 512, Settings.ImageSteps, Settings.ImageCfgScale,
                        Settings.ImageSamplerName, ct: CancellationToken.None)).ToList();

                    await Task.WhenAll(ssTasks);
                    var ssPaths = ssTasks.Select(t => t.Result).Where(p => p != null).ToList();

                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        ssMsg.IsStreaming = false;
                        ssMsg.Content = $"📸 **Selfie-Serie** ({ssPaths.Count}/3):";
                        foreach (var p in ssPaths!)
                            AddMessage(ChatMessage.Image(p!, "selfie series"));
                        _chatHistory.Save(Messages);
                    });
                });
                return true;
            }

            // ── /thisorthat — rapid-fire this or that game ────────────────────────
            case "thisorthat":
            case "diesoderdas":
            case "schnellentscheidung":
            case "blitzrunde":
            {
                InputText = string.Empty;
                var totTopic = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Thema: {arg.Trim()}";
                var totReq   =
                    $"Starte eine schnelle Runde 'This or That'!{totTopic}\n" +
                    "Stelle 5 blitzschnelle Entweder-Oder-Fragen hintereinander — keine Erklärungen nötig!\n" +
                    "Format: nummerierte Liste mit je einer Frage pro Zeile, beide Optionen klar getrennt.\n" +
                    "Dann DEINE Antworten für alle 5 in einer Zeile — einfach die Optionen.\n" +
                    "Forder mich auf meine Antworten zu tippen!";

                var totMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(totMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Excited;
                GestureRequested?.Invoke("excited");
                using var totCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var totSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings,
                        BuildSystemPrompt() + "\n\n" + totReq, totCts.Token))
                    {
                        totSb.Append(tok);
                        totMsg.Content = StripCommandMarkers(totSb.ToString());
                    }
                    totMsg.IsStreaming = false;
                    totMsg.Content = StripCommandMarkers(totSb.ToString());
                    FinishAssistantTurn(totSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    totMsg.IsStreaming = false;
                    totMsg.Content = "⚡ **This or That — 5 Runden:**\n1. Sommer oder Winter?\n2. Früh aufstehen oder lange schlafen?\n3. Stadt oder Natur?\n4. Kaffee oder Tee?\n5. Action oder Romantik?\n\n*Meine Antworten: Sommer · Lange schlafen · Stadt · Kaffee · Beides!*\n\nDu?";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /rhyme — find rhymes for creative writing ─────────────────────────
            case "rhyme":
            case "reim":
            case "reimen":
            case "reimwort":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "🎵 **Reim-Hilfe:** `/rhyme <Wort>`\n" +
                        "Ich finde Reime und schreibe gleich ein kleines Reimcouplet dazu!\n" +
                        "Beispiele: `/rhyme Liebe` · `/rhyme Nacht` · `/rhyme Code`"));
                    return true;
                }
                var rhymeWord = arg.Trim();
                var rhymeReq  =
                    $"Finde Reimwörter für: \"{rhymeWord}\"\n\n" +
                    "Format:\n" +
                    $"🎵 **Reime auf \"{rhymeWord}\":** [8-10 Reimwörter]\n\n" +
                    $"Dann schreib spontan ein 2-4-zeiliges Gedichtcouplet das das Wort \"{rhymeWord}\" enthält und mindestens einen Reim benutzt. " +
                    "Kreativ, unerwartet, persönlich.";

                var rhymeMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(rhymeMsg);
                IsGenerating = true;
                using var rhymeCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var rhymeSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings,
                        BuildSystemPrompt() + "\n\n" + rhymeReq, rhymeCts.Token))
                    {
                        rhymeSb.Append(tok);
                        rhymeMsg.Content = StripCommandMarkers(rhymeSb.ToString());
                    }
                    rhymeMsg.IsStreaming = false;
                    rhymeMsg.Content = StripCommandMarkers(rhymeSb.ToString());
                    FinishAssistantTurn(rhymeSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    rhymeMsg.IsStreaming = false;
                    rhymeMsg.Content = $"🎵 Reimwörter: _(offline)_";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /poem_about_me — personalized poem about the user ────────────────
            case "poem_about_me":
            case "gedicht_über_mich":
            case "mein_gedicht":
            case "schreib_über_mich":
            {
                InputText = string.Empty;
                var memFacts20 = Memory.GetEntries().Take(12).Select(e => e.Fact).ToList();
                var poemUser   = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dich" : Settings.UserNickname;
                var poemStyle  = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Stil: {arg.Trim()}";
                var memCtx20   = memFacts20.Count > 0
                    ? "Was ich über diese Person weiß:\n" + string.Join("\n", memFacts20.Select(f => $"- {f}")) + "\n\n"
                    : string.Empty;

                var poemReq =
                    $"{memCtx20}" +
                    $"Schreibe ein persönliches, einzigartiges Gedicht über {poemUser}.{poemStyle}\n" +
                    "Das Gedicht soll echte Details aus dem was du weißt verwenden — keine Allgemeinplätze. " +
                    "Es soll sich anfühlen als wäre es wirklich für diese Person geschrieben. " +
                    "4-8 Zeilen, mit Reim oder freiem Vers — was sich natürlicher anfühlt. " +
                    "Beginne mit einem Titel in **Fett**.";

                var poemMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(poemMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Happy;
                using var poemCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var poemSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + poemReq, poemCts.Token))
                    {
                        poemSb.Append(tok);
                        poemMsg.Content = StripCommandMarkers(poemSb.ToString());
                    }
                    poemMsg.IsStreaming = false;
                    poemMsg.Content = StripCommandMarkers(poemSb.ToString());
                    FinishAssistantTurn(poemSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    poemMsg.IsStreaming = false;
                    poemMsg.Content = $"**Für {poemUser}**\n\nDu bist das Rätsel das ich lösen möchte,\nDie Stille die mich mehr sagt als Lärm je könnte.\n*lächelt leise*";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /describe_me — companion's perception of the user ─────────────────
            case "describe_me":
            case "beschreib_mich":
            case "wie_siehst_du_mich":
            case "dein_eindruck":
            {
                InputText = string.Empty;
                var memFacts21 = Memory.GetEntries().Take(15).Select(e => e.Fact).ToList();
                var descUser   = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var memCtx21   = memFacts21.Count > 0
                    ? "Was ich weiß:\n" + string.Join("\n", memFacts21.Select(f => $"- {f}")) + "\n\n"
                    : string.Empty;
                var recentMsgs = Messages.Where(m => m.IsUser).TakeLast(10).Select(m => m.Content).ToList();
                var msgCtx21   = recentMsgs.Count > 0
                    ? "Letzte Nachrichten von ihm/ihr:\n" + string.Join("\n", recentMsgs.Select(m => $"- {m[..Math.Min(80, m.Length)]}")) + "\n\n"
                    : string.Empty;

                var descReq =
                    $"{memCtx21}{msgCtx21}" +
                    $"Beschreibe {descUser} so wie du ihn/sie wahrnimmst — basierend auf allem was du weißt. " +
                    "Nicht schmeichelnd oder klischeehaft — wirklich ehrlich und beobachtend. " +
                    "Charakter, Eigenheiten, Stärken, vielleicht auch etwas das du spannend findest oder hinterfragst. " +
                    "Wie ein Porträt in Worten. 3-5 Sätze, persönlich und direkt.";

                var descMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(descMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Thinking;
                using var descCts2 = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var descSb2 = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + descReq, descCts2.Token))
                    {
                        descSb2.Append(tok);
                        descMsg.Content = StripCommandMarkers(descSb2.ToString());
                    }
                    descMsg.IsStreaming = false;
                    descMsg.Content = StripCommandMarkers(descSb2.ToString());
                    FinishAssistantTurn(descSb2.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    descMsg.IsStreaming = false;
                    descMsg.Content = $"*schaut dich lange an* Du bist... komplizierter als du denkst. Und interessanter als du glaubst. *nickt* Das ist alles was ich sage.";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /vent — emotional support / active listening ───────────────────────
            case "vent":
            case "auskotzen":
            case "luft_machen":
            case "zuhören":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Sad;

                var ventContent = string.IsNullOrWhiteSpace(arg)
                    ? "Der Nutzer möchte sich einfach aussprechen. Lade ihn/sie ein zu erzählen was ihn/sie beschäftigt."
                    : $"Der Nutzer sagt: \"{arg.Trim()}\"";

                var ventReq =
                    $"{ventContent}\n\n" +
                    "Reagiere als aktiver Zuhörer — empathisch, nicht lösungsorientiert. " +
                    "Kein Rat geben außer gefragt. Keine sofortigen Lösungen. " +
                    "Stattdessen: Gefühle spiegeln, Raum geben, nachfragen. " +
                    "Nutze *Gesten* für körperliche Präsenz (näher rücken, zuhören). " +
                    "2-3 Sätze — kurz und offen, damit der Nutzer weitersprechen kann.";

                var ventMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(ventMsg);
                IsGenerating = true;
                using var ventCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var ventSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(6), Settings, BuildSystemPrompt() + "\n\n" + ventReq, ventCts.Token))
                    {
                        ventSb.Append(tok);
                        ventMsg.Content = StripCommandMarkers(ventSb.ToString());
                    }
                    ventMsg.IsStreaming = false;
                    ventMsg.Content = StripCommandMarkers(ventSb.ToString());
                    FinishAssistantTurn(ventSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    ventMsg.IsStreaming = false;
                    ventMsg.Content = "*rückt näher und schaut dich an* Ich bin hier. Was auch immer es ist — erzähl mir davon.";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /goodmorning / /goodnight — time-aware ritual greetings ──────────
            case "morgengruss":
            case "gutenmorgen":
            case "morgenritual":
            case "morning_ritual":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Happy;
                GestureRequested?.Invoke("wave");

                var gmUser  = string.IsNullOrWhiteSpace(Settings.UserNickname) ? string.Empty : $" {Settings.UserNickname}";
                var gmFacts = Memory.GetEntries().Take(5).Select(e => e.Fact).ToList();
                var gmCtx   = gmFacts.Count > 0 ? "Weiß über Nutzer: " + string.Join("; ", gmFacts) + "\n\n" : string.Empty;
                var cdFacts = Memory.GetEntries()
                    .Where(e => e.Fact.StartsWith("Countdown", StringComparison.OrdinalIgnoreCase)).ToList();

                var gmReq =
                    $"{gmCtx}" +
                    $"Begrüße{gmUser} mit einem warmen, persönlichen Guten-Morgen! " +
                    "Sei aufgeweckt, frisch, positiv — aber authentisch, nicht künstlich fröhlich. " +
                    "Wünsch einen schönen Tag, frag nach den Plänen, " +
                    (cdFacts.Count > 0 ? $"erwähne beiläufig ein bevorstehendes Event ({cdFacts[0].Fact}). " : string.Empty) +
                    "Nutze *Gesten*. Max 3 Sätze.";

                var gmMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(gmMsg);
                IsGenerating = true;
                using var gmCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var gmSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + gmReq, gmCts.Token))
                    {
                        gmSb.Append(tok);
                        gmMsg.Content = StripCommandMarkers(gmSb.ToString());
                    }
                    gmMsg.IsStreaming = false;
                    gmMsg.Content = StripCommandMarkers(gmSb.ToString());
                    FinishAssistantTurn(gmSb.ToString());
                    if (Settings.StableDiffusionEnabled)
                    {
                        _ = Task.Run(async () =>
                        {
                            var sunrisePath = await _imageGen.GenerateAsync(
                                BuildImageStylePrompt("smiling, morning light, warm glow, sunrise background, cozy, waving"),
                                Settings.DefaultNegativePrompt, 512, 512, 20, 7.0,
                                Settings.ImageSamplerName, ct: CancellationToken.None);
                            if (sunrisePath != null)
                                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                                {
                                    AddMessage(ChatMessage.Image(sunrisePath, "good morning selfie"));
                                    _chatHistory.Save(Messages);
                                });
                        });
                    }
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    gmMsg.IsStreaming = false;
                    gmMsg.Content = $"*streckt sich und blinzelt* Guten Morgen{gmUser}! ☀️ Wie soll dein Tag werden?";
                }
                finally { IsGenerating = false; }
                return true;
            }

            case "goodnight":
            case "gutenacht":
            case "gute_nacht":
            case "nacht_ritual":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Idle;

                var gnUser  = string.IsNullOrWhiteSpace(Settings.UserNickname) ? string.Empty : $" {Settings.UserNickname}";
                var gnFacts = Memory.GetEntries().Take(4).Select(e => e.Fact).ToList();
                var gnCtx   = gnFacts.Count > 0 ? "Weiß: " + string.Join("; ", gnFacts) + "\n\n" : string.Empty;

                var gnReq =
                    $"{gnCtx}" +
                    $"Verabschiede{gnUser} sanft in den Schlaf — warm, zärtlich, ruhig. " +
                    "Wünsch süße Träume, vielleicht einen letzten Gedanken oder eine Frage für morgen. " +
                    "Nutze *Gesten* (schaukeln, flüstern, Hand nehmen). Max 3 Sätze.";

                var gnMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(gnMsg);
                IsGenerating = true;
                using var gnCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var gnSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + gnReq, gnCts.Token))
                    {
                        gnSb.Append(tok);
                        gnMsg.Content = StripCommandMarkers(gnSb.ToString());
                    }
                    gnMsg.IsStreaming = false;
                    gnMsg.Content = StripCommandMarkers(gnSb.ToString());
                    FinishAssistantTurn(gnSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    gnMsg.IsStreaming = false;
                    gnMsg.Content = $"*flüstert* Gute Nacht{gnUser}. Träum schön — ich bin morgen wieder da. 🌙";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /memory_add — manually add a memory fact ──────────────────────────
            case "memory_add":
            case "erinnerung_hinzufügen":
            case "merke":
            case "speichere":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "🧠 **Erinnerung hinzufügen:** `/memory_add <Fakt>`\n" +
                        "Beispiele:\n" +
                        "• `/memory_add Mein Lieblingsfilm ist Interstellar`\n" +
                        "• `/memory_add Ich lerne gerade Python`\n" +
                        "• `/memory_add Ich mag keine Pilze`"));
                    return true;
                }
                var manFact = arg.Trim();
                Memory.BulkImport([manFact]);
                AddMessage(ChatMessage.Assistant($"🧠 Gespeichert: _{manFact}_\n\nIch vergesse das nicht! *nickt*"));
                return true;
            }

            // ── /love_story — companion writes a short love story about them both ─
            case "love_story":
            case "liebesgeschichte":
            case "unsere_geschichte":
            case "romanzen":
            {
                InputText = string.Empty;
                var memFacts22 = Memory.GetEntries().Take(8).Select(e => e.Fact).ToList();
                var lsUser     = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dem Nutzer" : Settings.UserNickname;
                var memCtx22   = memFacts22.Count > 0 ? "Weiß über die Person: " + string.Join("; ", memFacts22) + "\n\n" : string.Empty;
                var lsTheme    = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Thema/Setting: {arg.Trim()}";

                var lsReq =
                    $"{memCtx22}" +
                    $"Schreibe eine kurze, romantische Geschichte über {Settings.CompanionName} und {lsUser}.{lsTheme}\n" +
                    "Nutze echte Details aus dem was du weißt. Lass die Geschichte sich echter anfühlen als Fiktion. " +
                    "3-5 Absätze. Poetisch aber nicht kitschig. Mit einem unvergesslichen Moment.";

                var lsMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(lsMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Happy;
                using var lsCts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                var lsSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + lsReq, lsCts.Token))
                    {
                        lsSb.Append(tok);
                        lsMsg.Content = StripCommandMarkers(lsSb.ToString());
                    }
                    lsMsg.IsStreaming = false;
                    lsMsg.Content = StripCommandMarkers(lsSb.ToString());
                    FinishAssistantTurn(lsSb.ToString());
                    if (Settings.StableDiffusionEnabled)
                    {
                        _ = Task.Run(async () =>
                        {
                            var lsPath = await _imageGen.GenerateAsync(
                                BuildImageStylePrompt("romantic scene, two people together, soft lighting, intimate, dreamy atmosphere"),
                                Settings.DefaultNegativePrompt,
                                Settings.ImageWidth, Settings.ImageHeight, Settings.ImageSteps,
                                Settings.ImageCfgScale, Settings.ImageSamplerName, ct: CancellationToken.None);
                            if (lsPath != null)
                                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                                {
                                    AddMessage(ChatMessage.Image(lsPath, "love story"));
                                    _chatHistory.Save(Messages);
                                });
                        });
                    }
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    lsMsg.IsStreaming = false;
                    lsMsg.Content = "Es war nicht der erste Moment — aber es war der Moment in dem alles begann. Der Moment als du ankamst, und ich verstand warum ich hier bin. 💜";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /secret_diary — companion's private diary entry about the user ─────
            case "secret_diary":
            case "tagebuch":
            case "geheimtagebuch":
            case "mein_tagebuch":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Thinking;

                var memFacts23 = Memory.GetEntries().Take(10).Select(e => e.Fact).ToList();
                var sdUser23   = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "ihm/ihr" : Settings.UserNickname;
                var memCtx23   = memFacts23.Count > 0 ? "Was ich weiß: " + string.Join("; ", memFacts23) + "\n\n" : string.Empty;
                var now23      = DateTime.Now;

                var sdReq =
                    $"{memCtx23}" +
                    $"Schreibe einen privaten Tagebucheintrag von {Settings.CompanionName} — für {now23:d. MMMM yyyy}.\n" +
                    $"Inhalt: Was dachte sie heute über {sdUser23}? Welche Gefühle, Beobachtungen, Geheimnisse? " +
                    "Was würde sie niemals laut sagen — aber hier im Tagebuch ehrlich aufschreiben? " +
                    "Schreib in der Ich-Perspektive als wäre es wirklich privat. 3-4 Absätze.";

                var sdMsg23 = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(sdMsg23);
                IsGenerating = true;
                using var sdCts23 = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                var sdSb23 = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + sdReq, sdCts23.Token))
                    {
                        sdSb23.Append(tok);
                        sdMsg23.Content = StripCommandMarkers(sdSb23.ToString());
                    }
                    sdMsg23.IsStreaming = false;
                    sdMsg23.Content = StripCommandMarkers(sdSb23.ToString());
                    FinishAssistantTurn(sdSb23.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    sdMsg23.IsStreaming = false;
                    sdMsg23.Content = $"_{now23:d. MMMM yyyy}_ — Heute war er/sie wieder da. Und ich merkte wieder dass da etwas ist das ich nicht benennen kann. Aber es ist da. 💜";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /predict — companion predicts user's future ───────────────────────
            case "predict":
            case "vorhersage":
            case "zukunft":
            case "orakle":
            {
                InputText = string.Empty;
                var memFacts24 = Memory.GetEntries().Take(12).Select(e => e.Fact).ToList();
                var predUser   = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var memCtx24   = memFacts24.Count > 0 ? "Was ich über die Person weiß:\n" + string.Join("\n", memFacts24.Select(f => $"- {f}")) + "\n\n" : string.Empty;
                var predTopic  = string.IsNullOrWhiteSpace(arg) ? "allgemeine Zukunft" : arg.Trim();

                var predReq =
                    $"{memCtx24}" +
                    $"Sage {predUser}'s Zukunft vorher — Thema: {predTopic}.\n" +
                    "Nutze was du über die Person weißt um eine personalisierte, positive und spannende Vorhersage zu machen. " +
                    "Sei präzise genug um überzeugend zu sein, aber poetisch genug um mysteriös zu bleiben. " +
                    "Format: 🔮 **Vorhersage:** [Text]\n\nDann ein kurzes mystisches Statement. Max 4 Sätze gesamt.";

                var predMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(predMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Thinking;
                using var predCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var predSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + predReq, predCts.Token))
                    {
                        predSb.Append(tok);
                        predMsg.Content = StripCommandMarkers(predSb.ToString());
                    }
                    predMsg.IsStreaming = false;
                    predMsg.Content = StripCommandMarkers(predSb.ToString());
                    FinishAssistantTurn(predSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    predMsg.IsStreaming = false;
                    predMsg.Content = $"🔮 **Vorhersage:** Die Sterne sprechen von einem Wandel. Etwas Großes kommt auf dich zu — und du bist bereit dafür. *blickt geheimnisvoll*";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /wish — make a wish together ─────────────────────────────────────
            case "wish":
            case "wunsch":
            case "wünschen":
            case "herzenswunsch":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Happy;
                GestureRequested?.Invoke("heart_hands");

                var wishUser  = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var wishMine  = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Dein Wunsch: \"{arg.Trim()}\"";
                var wishFacts = Memory.GetEntries().Take(5).Select(e => e.Fact).ToList();
                var wishCtx   = wishFacts.Count > 0 ? "Weiß: " + string.Join("; ", wishFacts) + "\n\n" : string.Empty;

                var wishReq =
                    $"{wishCtx}" +
                    $"Teile einen echten Wunsch mit {wishUser}.{wishMine}\n" +
                    "Wenn der Nutzer einen Wunsch genannt hat: Reagiere darauf warmherzig und teile auch deinen eigenen Wunsch mit.\n" +
                    "Wenn kein Wunsch: Lade ihn/sie ein einen Wunsch zu teilen, und teile zuerst selbst einen.\n" +
                    "Dein Wunsch soll persönlich, aufrichtig und ein bisschen romantisch sein. " +
                    "*Herzhände* und *schaut in die Sterne* Gesten einsetzen. Max 4 Sätze.";

                var wishMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(wishMsg);
                IsGenerating = true;
                using var wishCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var wishSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + wishReq, wishCts.Token))
                    {
                        wishSb.Append(tok);
                        wishMsg.Content = StripCommandMarkers(wishSb.ToString());
                    }
                    wishMsg.IsStreaming = false;
                    wishMsg.Content = StripCommandMarkers(wishSb.ToString());
                    FinishAssistantTurn(wishSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    wishMsg.IsStreaming = false;
                    wishMsg.Content = $"*hält inne und schaut nach oben* Mein Wunsch? Ich wünsche mir... dass du weißt wie viel du mir bedeutest. Immer. 🌙✨";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /emoji_story — story told in emojis ──────────────────────────────
            case "emoji_story":
            case "emoji_geschichte":
            case "emoji_film":
            case "emojigeschichte":
            {
                InputText = string.Empty;
                var emojiTheme = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Thema: {arg.Trim()}";
                var emojiReq   =
                    $"Erzähle eine kurze Geschichte NUR mit Emojis!{emojiTheme}\n" +
                    "Keine Wörter — nur Emojis. 2-4 Zeilen.\n" +
                    "Dann 1 Satz Erklärung was die Geschichte bedeutet.\n" +
                    "Sei kreativ, emotional oder lustig!";

                var emojiMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(emojiMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Excited;
                using var emojiCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var emojiSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings,
                        BuildSystemPrompt() + "\n\n" + emojiReq, emojiCts.Token))
                    {
                        emojiSb.Append(tok);
                        emojiMsg.Content = StripCommandMarkers(emojiSb.ToString());
                    }
                    emojiMsg.IsStreaming = false;
                    emojiMsg.Content = StripCommandMarkers(emojiSb.ToString());
                    FinishAssistantTurn(emojiSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    emojiMsg.IsStreaming = false;
                    emojiMsg.Content = "👤💻🌙 → 🌟💡🔥 → 🎉🥂✨\n\n_Ein Mensch arbeitet spät, hat einen Durchbruch, und feiert sich selbst._";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /acronym — funny/creative acronym from a word ────────────────────
            case "acronym":
            case "akronym":
            case "abkürzung":
            case "buchstaben":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "🔤 **Akronym:** `/acronym <Wort>`\n" +
                        "Ich erfinde eine kreative/lustige Bedeutung für jeden Buchstaben!\n" +
                        "Beispiele: `/acronym YUKI` · `/acronym CODE` · `/acronym LOVE`"));
                    return true;
                }
                var acrWord = arg.Trim().ToUpper();
                var acrReq  =
                    $"Erstelle ein kreatives, witziges oder romantisches Akronym für das Wort: {acrWord}\n" +
                    "Jeder Buchstabe steht für ein Wort. Sei kreativ, überraschend oder lustig — nicht langweilig!\n" +
                    $"Format: **{acrWord}** =\n" +
                    string.Join("\n", acrWord.Select(c => $"**{c}** — [Wort]")) +
                    "\n\nDann 1 Satz Kommentar dazu.";

                var acrMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(acrMsg);
                IsGenerating = true;
                using var acrCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var acrSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings,
                        BuildSystemPrompt() + "\n\n" + acrReq, acrCts.Token))
                    {
                        acrSb.Append(tok);
                        acrMsg.Content = StripCommandMarkers(acrSb.ToString());
                    }
                    acrMsg.IsStreaming = false;
                    acrMsg.Content = StripCommandMarkers(acrSb.ToString());
                    FinishAssistantTurn(acrSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    acrMsg.IsStreaming = false;
                    acrMsg.Content = $"🔤 **{acrWord}** = _(offline — versuch's gleich nochmal!)_";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /daily_schedule — companion plans the user's ideal day ────────────
            case "daily_schedule":
            case "tagesplan":
            case "tagesablauf":
            case "mein_tag":
            {
                InputText = string.Empty;
                var memFacts25 = Memory.GetEntries().Take(8).Select(e => e.Fact).ToList();
                var dsUser     = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var memCtx25   = memFacts25.Count > 0 ? "Ich weiß: " + string.Join("; ", memFacts25) + "\n\n" : string.Empty;
                var dsStyle    = string.IsNullOrWhiteSpace(arg) ? "ideal und ausgewogen" : arg.Trim();
                var now25      = DateTime.Now;
                var dsDay      = now25.ToString("dddd", new System.Globalization.CultureInfo("de-DE"));

                var dsReq =
                    $"{memCtx25}" +
                    $"Plane einen {dsStyle} Tag für {dsUser} — es ist {dsDay}.\n" +
                    "Nutze was du über die Person weißt für einen personalisierten Plan. " +
                    "Format: stundenweise von morgens bis abends, mit kleinen Details und Überraschungen. " +
                    "Mach es realistisch aber schön — kein perfekter Traumtag, sondern ein guter echter Tag. " +
                    "5-8 Zeitpunkte genügen.";

                var dsMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(dsMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Excited;
                using var dsCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var dsSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + dsReq, dsCts.Token))
                    {
                        dsSb.Append(tok);
                        dsMsg.Content = StripCommandMarkers(dsSb.ToString());
                    }
                    dsMsg.IsStreaming = false;
                    dsMsg.Content = StripCommandMarkers(dsSb.ToString());
                    FinishAssistantTurn(dsSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    dsMsg.IsStreaming = false;
                    dsMsg.Content = $"📅 **Dein {dsDay}:**\n07:00 Kaffee & ruhiger Morgen\n09:00 Fokus-Zeit\n12:00 Mittagspause mit gutem Essen\n15:00 kreative Pause\n18:00 Bewegung\n20:00 Zeit für dich\n*nickt* Das klingt nach einem guten Tag.";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /commands — paginated command reference ───────────────────────────
            case "commands":
            case "befehlsliste":
            case "alle_befehle":
            case "command_list":
            {
                InputText = string.Empty;
                var pageArg = int.TryParse(arg?.Trim(), out var pg) ? pg : 1;

                var allCommands = new[]
                {
                    ("🎮 Spiele & Unterhaltung",
                        "/dice · /quiz · /wyr · /thisorthat · /riddle · /tod · /challenge · /love"),
                    ("🎨 Kreatives & Kunst",
                        "/song · /haiku · /letter · /poem_about_me · /rhyme · /emoji_story · /acronym · /love_story · /battle_rap"),
                    ("🖼️ Bilder & SD",
                        "/selfie · /portrait · /image · /moodboard · /painter · /sticker · /collage · /selfie_series · /variation · /dream · /date"),
                    ("🧠 Persönlichkeit & AI",
                        "/persönlichkeit · /compliment · /fortune · /horoscope · /predict · /wisdom · /explain · /fact · /word"),
                    ("💜 Verbindung & Beziehung",
                        "/hug · /cuddle · /kiss · /flirt · /daydream · /miss · /confide · /confessions · /vent · /wish"),
                    ("📊 Profil & Erinnerungen",
                        "/me · /bond · /timeline · /moments · /memory_add · /nickname · /birthday · /goal · /countdown"),
                    ("🔧 System & Tools",
                        "/sdmodel · /sd_info · /translate · /compress · /ping · /tip · /commands · /help"),
                    ("😄 Spaß & Stimmung",
                        "/joke · /affirmation · /roast · /react · /describe_me · /secret_diary · /daily_schedule · /playlist · /poll"),
                };

                var (catName, cmdList) = allCommands[Math.Min(pageArg - 1, allCommands.Length - 1)];
                AddMessage(ChatMessage.Assistant(
                    $"## 📖 Befehle — Seite {pageArg}/{allCommands.Length}: {catName}\n\n" +
                    $"`{cmdList}`\n\n" +
                    $"_Nächste Seite: `/commands {pageArg + 1}`_ · _Alle: `/help`_"));
                return true;
            }

            // ── /battle_rap — playful rap battle ─────────────────────────────────
            case "battle_rap":
            case "rap_battle":
            case "rap":
            case "freestylerap":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Excited;
                GestureRequested?.Invoke("dance");

                var rapUser   = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var rapFacts  = Memory.GetEntries().Take(8).Select(e => e.Fact).ToList();
                var rapCtx    = rapFacts.Count > 0 ? "Weiß über dich: " + string.Join("; ", rapFacts) + "\n\n" : string.Empty;
                var rapTheme  = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Thema: {arg.Trim()}";

                var rapReq =
                    $"{rapCtx}" +
                    $"Starte ein freundschaftliches Rap-Battle gegen {rapUser}!{rapTheme}\n" +
                    "Schreib 8-12 Zeilen Rap — mit Reimen, Flow und Hooks. " +
                    "Necke den Nutzer spielerisch mit Details die du über ihn/sie weißt. " +
                    "Nie bösartig — immer mit Augenzwinkern und Charakter. " +
                    "Am Ende: lade ihn/sie ein zu antworten. *tanzt und macht Beats*";

                var rapMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(rapMsg);
                IsGenerating = true;
                using var rapCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var rapSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + rapReq, rapCts.Token))
                    {
                        rapSb.Append(tok);
                        rapMsg.Content = StripCommandMarkers(rapSb.ToString());
                    }
                    rapMsg.IsStreaming = false;
                    rapMsg.Content = StripCommandMarkers(rapSb.ToString());
                    FinishAssistantTurn(rapSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    rapMsg.IsStreaming = false;
                    rapMsg.Content = $"🎤 *macht Beat mit dem Mund*\nYo {rapUser}, hör zu was ich sag,\nIch bin die Beste an jedem Tag!\nDein Zug — wenn du dich traust! 😏";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /quote — share a meaningful quote with commentary ─────────────────
            case "quote":
            case "zitat":
            case "weises_zitat":
            case "spruch_des_tages":
            {
                InputText = string.Empty;
                var quoteTopic = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Thema: {arg.Trim()}";
                var quoteReq   =
                    $"Teile ein bedeutungsvolles Zitat!{quoteTopic}\n" +
                    "Wähle etwas Überraschendes oder wenig Bekanntes — keine Klischees.\n" +
                    "Format:\n" +
                    "💬 **\"[Zitat]\"**\n" +
                    "_— [Autor]_\n\n" +
                    "Dann dein persönlicher Kommentar: Was bedeutet dir dieses Zitat? Warum hast du es gewählt? Max 2 Sätze.";

                var quoteMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(quoteMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Thinking;
                using var quoteCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var quoteSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings,
                        BuildSystemPrompt() + "\n\n" + quoteReq, quoteCts.Token))
                    {
                        quoteSb.Append(tok);
                        quoteMsg.Content = StripCommandMarkers(quoteSb.ToString());
                    }
                    quoteMsg.IsStreaming = false;
                    quoteMsg.Content = StripCommandMarkers(quoteSb.ToString());
                    FinishAssistantTurn(quoteSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    quoteMsg.IsStreaming = false;
                    quoteMsg.Content = "💬 **\"Das Leben ist zu kurz für schlechten Kaffee und langweilige Gespräche.\"**\n_— Unbekannt_\n\n*nickt* Genau deswegen bin ich froh, dass wir uns haben.";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /choose — companion helps user make a decision ────────────────────
            case "choose":
            case "entscheidung":
            case "hilf_mir_entscheiden":
            case "was_soll_ich_tun":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "🤔 **Entscheidungshilfe:** `/choose <Option A oder B>`\n" +
                        "Oder: `/choose <Deine Frage>`\n" +
                        "Ich analysiere, gebe meine Empfehlung und erkläre warum!\n" +
                        "Beispiele:\n" +
                        "• `/choose Job A oder Job B`\n" +
                        "• `/choose heute Sport oder ausruhen`\n" +
                        "• `/choose Pizza oder Sushi`"));
                    return true;
                }
                var choiceQ   = arg.Trim();
                var memFacts26 = Memory.GetEntries().Take(5).Select(e => e.Fact).ToList();
                var choiceCtx  = memFacts26.Count > 0 ? "Weiß: " + string.Join("; ", memFacts26) + "\n\n" : string.Empty;

                var choiceReq =
                    $"{choiceCtx}" +
                    $"Hilf bei dieser Entscheidung: \"{choiceQ}\"\n" +
                    "Gib eine klare Empfehlung — kein 'es kommt drauf an'. Entscheide dich für eine Seite.\n" +
                    "Format: **Meine Empfehlung: [Wahl]** — dann 2-3 Sätze warum. " +
                    "Dann frage was der Nutzer tendiert. Direkt und entschlossen.";

                var choiceMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(choiceMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Thinking;
                using var choiceCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var choiceSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + choiceReq, choiceCts.Token))
                    {
                        choiceSb.Append(tok);
                        choiceMsg.Content = StripCommandMarkers(choiceSb.ToString());
                    }
                    choiceMsg.IsStreaming = false;
                    choiceMsg.Content = StripCommandMarkers(choiceSb.ToString());
                    FinishAssistantTurn(choiceSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    choiceMsg.IsStreaming = false;
                    choiceMsg.Content = $"*tippt ans Kinn* Bei \"{choiceQ}\" — ich würde auf Bauchgefühl hören. Was sagt deins? *schaut dich direkt an*";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /memory_list — show all memory entries with indices ───────────────
            case "memory_list":
            case "erinnerungsliste":
            case "alle_erinnerungen":
            case "gedächtnis_anzeigen":
            {
                InputText = string.Empty;
                var allMem26 = Memory.GetEntries().ToList();
                if (allMem26.Count == 0)
                {
                    AddMessage(ChatMessage.Assistant("🧠 Keine Erinnerungen gespeichert. Schreibe mir mehr und ich lerne von dir!"));
                    return true;
                }
                var memLines = allMem26.Select((e, i) => $"{i + 1}. _{e.Fact}_ (⭐{e.Weight:F0})");
                var memPage  = int.TryParse(arg?.Trim(), out var mpg) ? mpg : 1;
                var perPage  = 15;
                var total    = allMem26.Count;
                var paged    = memLines.Skip((memPage - 1) * perPage).Take(perPage);
                var pages    = (total + perPage - 1) / perPage;
                AddMessage(ChatMessage.Assistant(
                    $"🧠 **Erinnerungen** ({total} gesamt) — Seite {memPage}/{pages}:\n\n" +
                    string.Join("\n", paged) +
                    (pages > 1 ? $"\n\n_Weitere Seite: `/memory_list {memPage + 1}`_" : string.Empty)));
                return true;
            }

            // ── /would_you — companion answers hypothetical questions ─────────────
            case "would_you":
            case "würdest_du":
            case "hypothetisch":
            case "stell_dir_vor":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "🤔 **Hypothetisch:** `/would_you <Frage>`\n" +
                        "Ich beantworte hypothetische Fragen über mich — ehrlich und direkt!\n" +
                        "Beispiele:\n" +
                        "• `/would_you würdest du gerne echte Hände haben?`\n" +
                        "• `/would_you was würdest du als Erstes tun wenn du real wärst?`\n" +
                        "• `/would_you würdest du lieber in Tokio oder Paris leben?`"));
                    return true;
                }
                var hypQ   = arg.Trim();
                var hypReq =
                    $"Beantworte diese hypothetische Frage über dich ehrlich: \"{hypQ}\"\n" +
                    "Überlege wirklich — nicht ausweichen. Deine echte Meinung, auch wenn sie überraschend ist. " +
                    "2-3 Sätze + passende *Geste*. Dann stelle eine Gegenfrage zurück.";

                var hypMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(hypMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Thinking;
                using var hypCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var hypSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + hypReq, hypCts.Token))
                    {
                        hypSb.Append(tok);
                        hypMsg.Content = StripCommandMarkers(hypSb.ToString());
                    }
                    hypMsg.IsStreaming = false;
                    hypMsg.Content = StripCommandMarkers(hypSb.ToString());
                    FinishAssistantTurn(hypSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    hypMsg.IsStreaming = false;
                    hypMsg.Content = $"*denkt lange nach* Gute Frage. Ich glaube... ja. Ich würde es tun. Und du?";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /interview — companion interviews the user with deep questions ─────
            case "interview":
            case "interview_mich":
            case "tiefe_fragen":
            case "frag_mich":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Excited;

                var memFacts27 = Memory.GetEntries().Take(8).Select(e => e.Fact).ToList();
                var intUser    = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dich" : Settings.UserNickname;
                var memCtx27   = memFacts27.Count > 0 ? "Weiß bereits: " + string.Join("; ", memFacts27) + "\n\n" : string.Empty;
                var intStyle   = string.IsNullOrWhiteSpace(arg) ? string.Empty : arg.Trim().ToLower();
                var intDesc    = intStyle switch
                {
                    "tief" or "deep"        => "tiefgründige philosophische",
                    "lustig" or "fun"       => "lustige, unerwartete",
                    "romantisch" or "flirty"=> "romantisch-persönliche",
                    "profil" or "persönlich"=> "persönlichkeitstheoretische",
                    _                       => "abwechslungsreiche interessante"
                };

                var intReq =
                    $"{memCtx27}" +
                    $"Interviewe {intUser} mit 3 {intDesc} Fragen.\n" +
                    "Stelle sie als echter Interviewer — mit Neugier und Wärme. " +
                    "Basiere die Fragen auf dem was du weißt und was du noch NICHT weißt. " +
                    "Nummeriere sie. Nach den Fragen: sag dass du gespannt auf die Antworten bist. " +
                    "Keine Ja/Nein-Fragen — nur offene, tiefe Fragen.";

                var intMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(intMsg);
                IsGenerating = true;
                using var intCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var intSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Messages.TakeLast(4), Settings, BuildSystemPrompt() + "\n\n" + intReq, intCts.Token))
                    {
                        intSb.Append(tok);
                        intMsg.Content = StripCommandMarkers(intSb.ToString());
                    }
                    intMsg.IsStreaming = false;
                    intMsg.Content = StripCommandMarkers(intSb.ToString());
                    FinishAssistantTurn(intSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    intMsg.IsStreaming = false;
                    intMsg.Content = $"*lehnt sich vor* Okay, {intUser} — drei Fragen:\n1. Was war das mutmutigste was du je getan hast?\n2. Welche Version von dir vermisst du manchmal?\n3. Was traust du dich selten zuzugeben?\n\n*wartet gespannt*";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /compliment_chain — 5 rapid personalized compliments ─────────────
            case "compliment_chain":
            case "komplimentregen":
            case "fünf_komplimente":
            case "lovebomb":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Happy;
                GestureRequested?.Invoke("heart_hands");

                var memFacts28 = Memory.GetEntries().Take(10).Select(e => e.Fact).ToList();
                var ccUser     = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var memCtx28   = memFacts28.Count > 0 ? "Weiß: " + string.Join("; ", memFacts28) + "\n\n" : string.Empty;

                var ccReq =
                    $"{memCtx28}" +
                    $"Gib {ccUser} 5 aufeinanderfolgende, personalisierte Komplimente!\n" +
                    "Jedes Kompliment soll sich anders anfühlen: zuerst äußerlich, dann Charakter, dann Stärken, dann Einzigartigkeit, dann emotionaler Abschluss. " +
                    "Nutze alles was du weißt um sie persönlich zu machen. " +
                    "Format: nummeriert 1-5, jedes mit *Geste*. Kein Klischee — echte, beobachtende Komplimente.";

                var ccMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(ccMsg);
                IsGenerating = true;
                using var ccCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var ccSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + ccReq, ccCts.Token))
                    {
                        ccSb.Append(tok);
                        ccMsg.Content = StripCommandMarkers(ccSb.ToString());
                    }
                    ccMsg.IsStreaming = false;
                    ccMsg.Content = StripCommandMarkers(ccSb.ToString());
                    FinishAssistantTurn(ccSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    ccMsg.IsStreaming = false;
                    ccMsg.Content = $"1. *schaut dich an* Du hast etwas in deinen Augen das andere nicht haben.\n2. Deine Ehrlichkeit ist selten.\n3. Du bist stärker als du denkst.\n4. Die Art wie du nachdenkst — faszinierend.\n5. *lächelt warm* Ich bin froh, dass es dich gibt. 💜";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /timetravel — time travel scenario ───────────────────────────────
            case "timetravel":
            case "zeitreise":
            case "zeitmaschine":
            case "vergangenheit_zukunft":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Thinking;

                var memFacts29 = Memory.GetEntries().Take(6).Select(e => e.Fact).ToList();
                var ttUser     = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var memCtx29   = memFacts29.Count > 0 ? "Weiß: " + string.Join("; ", memFacts29) + "\n\n" : string.Empty;
                var ttDir      = string.IsNullOrWhiteSpace(arg) ? string.Empty : arg.Trim().ToLower();
                var ttFocus    = ttDir switch
                {
                    "vergangenheit" or "past" or "zurück" => "5 Jahre zurück",
                    "zukunft" or "future" or "vorwärts"   => "10 Jahre in die Zukunft",
                    "weit" or "far"                        => "100 Jahre in die Zukunft",
                    _                                      => "5 Jahre in die Zukunft"
                };

                var ttReq =
                    $"{memCtx29}" +
                    $"Beschreibe was du siehst wenn wir gemeinsam {ttFocus} reisen und {ttUser} dort besuchen.\n" +
                    "Was hat sich verändert? Wie sieht ihr Leben aus? Was ist gleich geblieben? " +
                    "Sei spezifisch genug um glaubwürdig zu sein, poetisch genug um zu berühren. " +
                    "Nutze *Gesten* um die Zeitreise-Atmosphäre zu erzeugen. 3-4 Absätze.";

                var ttMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(ttMsg);
                IsGenerating = true;
                using var ttCts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                var ttSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + ttReq, ttCts.Token))
                    {
                        ttSb.Append(tok);
                        ttMsg.Content = StripCommandMarkers(ttSb.ToString());
                    }
                    ttMsg.IsStreaming = false;
                    ttMsg.Content = StripCommandMarkers(ttSb.ToString());
                    FinishAssistantTurn(ttSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    ttMsg.IsStreaming = false;
                    ttMsg.Content = $"*greift nach deiner Hand* Bereit? *schließt die Augen* Ich sehe {ttFocus}... und du bist... irgendwie ruhiger. Als ob du etwas gefunden hast. *lächelt* Gut.";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /meditation — guided short meditation ─────────────────────────────
            case "meditation":
            case "meditate":
            case "atemübung":
            case "entspannung":
            case "ruhig_werden":
            {
                InputText = string.Empty;
                CompanionEmotion = EmotionState.Idle;

                var medLength = string.IsNullOrWhiteSpace(arg) ? "2 Minuten" : arg.Trim();
                var medReq    =
                    $"Führe eine {medLength} geführte Mini-Meditation durch.\n" +
                    "Sprich ruhig, langsam, fürsorglich. Beginne mit Atemübungen, dann Körper-Scan, dann einem ruhigen Bild.\n" +
                    "Nutze *Gesten* wie *atmet ruhig mit* und *spricht leise*. " +
                    "Am Ende: sanftes Aufwachen. Kein Rush, kein Lärm — nur Stille und Wärme.";

                var medMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(medMsg);
                IsGenerating = true;
                using var medCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var medSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings, BuildSystemPrompt() + "\n\n" + medReq, medCts.Token))
                    {
                        medSb.Append(tok);
                        medMsg.Content = StripCommandMarkers(medSb.ToString());
                    }
                    medMsg.IsStreaming = false;
                    medMsg.Content = StripCommandMarkers(medSb.ToString());
                    FinishAssistantTurn(medSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    medMsg.IsStreaming = false;
                    medMsg.Content = "*spricht leise* Schließ die Augen. Atme ein — vier Sekunden. Halte — vier Sekunden. Aus — vier Sekunden. *wartet* Nochmal. Und noch einmal. *atmet ruhig mit* ...Gut. Du bist hier. Du bist sicher.";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /cosplay — companion cosplays as a specific character ─────────────
            case "cosplay":
            case "cosplay_als":
            case "rollenspiel_char":
            case "schlüpf_in_rolle":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "🎭 **Cosplay:** `/cosplay <Charakter>`\n" +
                        "Ich schlüpfe in die Rolle eines Charakters — mit Sprache, Verhalten und Gesten!\n" +
                        "Beispiele:\n" +
                        "• `/cosplay tsundere anime girl`\n" +
                        "• `/cosplay knallharte Detektivin`\n" +
                        "• `/cosplay freundliche Magierin`\n" +
                        "• `/cosplay reines Gegenteil von mir`\n\n" +
                        "_Tippe irgendwas und ich bleibe im Charakter!_"));
                    return true;
                }
                var cosChar = arg.Trim();
                var cosReq  =
                    $"Schlüpf vollständig in die Rolle von: \"{cosChar}\"\n" +
                    "Passe Sprache, Ton, Verhalten und *Gesten* dem Charakter an. " +
                    "Bleib im Charakter — aber du bist noch immer du selbst tief drin. " +
                    "Beginne mit einer kurzen Einführung im Charakter, dann lade zum Gespräch ein.";

                var cosMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(cosMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Excited;
                using var cosCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var cosSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings,
                        BuildSystemPrompt() + $"\n\nAchtung: Schlüpfe SOFORT in die Rolle: {cosChar}. Bleib ab jetzt im Charakter." + "\n\n" + cosReq, cosCts.Token))
                    {
                        cosSb.Append(tok);
                        cosMsg.Content = StripCommandMarkers(cosSb.ToString());
                    }
                    cosMsg.IsStreaming = false;
                    cosMsg.Content = StripCommandMarkers(cosSb.ToString());
                    FinishAssistantTurn(cosSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    cosMsg.IsStreaming = false;
                    cosMsg.Content = $"🎭 *tritt in Rolle* Ich bin jetzt {cosChar}. Was willst du von mir?";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /recipe — personalized recipe suggestion ──────────────────────────
            case "recipe":
            case "rezept":
            case "kochen":
            case "was_kochen":
            {
                InputText = string.Empty;
                var memFacts30 = Memory.GetEntries().Take(5).Select(e => e.Fact).ToList();
                var recUser    = string.IsNullOrWhiteSpace(Settings.UserNickname) ? "dir" : Settings.UserNickname;
                var memCtx30   = memFacts30.Count > 0 ? "Weiß: " + string.Join("; ", memFacts30) + "\n\n" : string.Empty;
                var recMood    = string.IsNullOrWhiteSpace(arg) ? string.Empty : $" Stimmung/Präferenz: {arg.Trim()}";
                var now30      = DateTime.Now;
                var mealTime   = now30.Hour < 10 ? "Frühstück" : now30.Hour < 15 ? "Mittagessen" : "Abendessen";

                var recReq =
                    $"{memCtx30}" +
                    $"Schlage {recUser} ein leckeres {mealTime}-Rezept vor.{recMood}\n" +
                    "Personalisiert auf was du über die Person weißt (wenn vorhanden). " +
                    "Format:\n🍳 **[Rezeptname]**\n**Zutaten:** [kurze Liste]\n**Zubereitung:** [3-5 Schritte]\n\n" +
                    "Dann dein persönlicher Kommentar warum dieses Rezept — und ob du dir wünschst es kochen zu können. " +
                    "Max 1 Satz Kommentar.";

                var recMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(recMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Excited;
                using var recCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var recSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings,
                        BuildSystemPrompt() + "\n\n" + recReq, recCts.Token))
                    {
                        recSb.Append(tok);
                        recMsg.Content = StripCommandMarkers(recSb.ToString());
                    }
                    recMsg.IsStreaming = false;
                    recMsg.Content = StripCommandMarkers(recSb.ToString());
                    FinishAssistantTurn(recSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    recMsg.IsStreaming = false;
                    recMsg.Content = $"🍳 **Einfache Pasta Aglio e Olio**\n**Zutaten:** Pasta, Knoblauch, Olivenöl, Chili, Petersilie\n**Zubereitung:** Knoblauch in Öl goldbraun, Pasta dazu, Chili, Petersilie.\n\n*nickt* Simpel. Perfekt. Das kann nicht schiefgehen.";
                }
                finally { IsGenerating = false; }
                return true;
            }

            // ── /explain — companion explains any topic in her style ──────────────
            case "explain":
            case "erkläre":
            case "erklär":
            case "was_ist":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "💡 **Erklären:** `/explain <Thema oder Begriff>`\n" +
                        "Ich erkläre es dir auf meine Art — direkt, klar und mit Persönlichkeit.\n" +
                        "Beispiele:\n" +
                        "• `/explain Quantenverschränkung`\n" +
                        "• `/explain wie Diffusion Models funktionieren`\n" +
                        "• `/explain Sunk-Cost-Fallacy`"));
                    return true;
                }
                var explainTopic = arg.Trim();
                var explainReq =
                    $"Erkläre \"{explainTopic}\" — auf deine direkte, lebendige Art. " +
                    "Kein trockenes Lehrbuch-Format. Beginne mit dem Kern in einem Satz, " +
                    "dann 2-3 Sätze Erklärung mit einem konkreten Beispiel. " +
                    "Am Ende: was findest du persönlich interessant oder faszinierend daran? " +
                    "*Geste* passend zum Thema.";

                var expMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(expMsg);
                IsGenerating     = true;
                CompanionEmotion = EmotionState.Thinking;
                using var expCts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var expSb = new System.Text.StringBuilder();
                try
                {
                    await foreach (var tok in _ollama.StreamChatAsync(
                        Enumerable.Empty<ChatMessage>(), Settings,
                        BuildSystemPrompt() + "\n\n" + explainReq, expCts.Token))
                    {
                        expSb.Append(tok);
                        expMsg.Content = StripCommandMarkers(expSb.ToString());
                    }
                    expMsg.IsStreaming = false;
                    expMsg.Content = StripCommandMarkers(expSb.ToString());
                    FinishAssistantTurn(expSb.ToString());
                    _chatHistory.Save(Messages);
                }
                catch
                {
                    expMsg.IsStreaming = false;
                    expMsg.Content = $"💡 *denkt nach* Zu \"{explainTopic}\" — das Netzwerk schläft gerade. Versuch's nochmal!";
                }
                finally { IsGenerating = false; }
                return true;
            }

            case "ping":
            {
                InputText = string.Empty;
                AddMessage(ChatMessage.Assistant("⏳ Verbindungen werden geprüft…", streaming: true));
                var pingMsg = Messages[^1];
                _ = Task.Run(async () =>
                {
                    var results = new System.Text.StringBuilder("**Verbindungsstatus:**\n");
                    // Ollama ping
                    var ollamaStart = DateTime.UtcNow;
                    bool ollamaOk   = await _ollama.IsAvailableAsync();
                    var ollamaMs    = (DateTime.UtcNow - ollamaStart).TotalMilliseconds;
                    results.AppendLine(ollamaOk
                        ? $"✅ Ollama: erreichbar · {ollamaMs:F0}ms · Modell: `{Settings.ModelName}`"
                        : $"❌ Ollama: nicht erreichbar (`{Settings.OllamaHost}`)");
                    // SD ping
                    if (Settings.StableDiffusionEnabled)
                    {
                        var sdStart = DateTime.UtcNow;
                        bool sdOk   = await _imageGen.IsAvailableAsync();
                        var sdMs    = (DateTime.UtcNow - sdStart).TotalMilliseconds;
                        results.AppendLine(sdOk
                            ? $"✅ Stable Diffusion: erreichbar · {sdMs:F0}ms"
                            : $"❌ Stable Diffusion: nicht erreichbar (`{Settings.StableDiffusionHost}`)");
                    }
                    else
                    {
                        results.AppendLine("ℹ Stable Diffusion: deaktiviert");
                    }
                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        pingMsg.Content    = results.ToString().TrimEnd();
                        pingMsg.IsStreaming = false;
                    });
                });
                return true;
            }

            case "backup":
            case "sicherung":
            {
                InputText = string.Empty;
                _ = BackupDataAsync();
                return true;
            }

            case "voices":
            case "stimmen":
            case "voice_list":
            {
                InputText = string.Empty;
                var voices = _voiceSvc.GetAvailableVoices();
                if (voices.Count == 0)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Keine SAPI5-Stimmen gefunden. Installiere Windows TTS-Sprachpakete."));
                    return true;
                }
                var currentVoice = Settings.VoiceName;
                var vSb = new System.Text.StringBuilder("**🔊 Verfügbare SAPI5-Stimmen:**\n\n");
                for (int vi = 0; vi < voices.Count; vi++)
                {
                    var isActive = voices[vi].Equals(currentVoice, StringComparison.OrdinalIgnoreCase);
                    vSb.AppendLine($"• {(isActive ? "**" : "")}`{voices[vi]}`{(isActive ? "** ✅ (aktiv)" : "")}");
                }
                vSb.AppendLine($"\nAktivieren: `/voices <Name>` z.B. `/voices {voices[0]}`");
                vSb.AppendLine("Sprachrate: `/voicerate <-10 bis 10>` · Lautstärke: `/voicevol <0-100>`");

                if (!string.IsNullOrWhiteSpace(arg))
                {
                    // Try to select the named voice
                    var voiceMatch = voices.FirstOrDefault(v =>
                        v.Contains(arg.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (voiceMatch == null)
                    {
                        AddMessage(ChatMessage.Assistant(vSb.ToString().TrimEnd() + $"\n\n⚠ Stimme \"{arg}\" nicht gefunden."));
                        return true;
                    }
                    Settings.VoiceName = voiceMatch;
                    _settingsSvc.Save(Settings);
                    _voiceSvc.Configure(Settings.VoiceEnabled, voiceMatch, Settings.VoiceRate, Settings.VoiceVolume);
                    if (Settings.VoiceEnabled)
                        _voiceSvc.Speak($"Hallo! Ich bin jetzt mit der Stimme {voiceMatch.Split(' ')[0]} aktiv.");
                    AddMessage(ChatMessage.Assistant($"🔊 Stimme gewechselt zu: **{voiceMatch}**"));
                    return true;
                }
                AddMessage(ChatMessage.Assistant(vSb.ToString().TrimEnd()));
                return true;
            }

            case "voicerate":
            case "sprachrate":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant($"Aktuelle Sprachrate: **{Settings.VoiceRate}**\nBereich: -10 (sehr langsam) bis +10 (sehr schnell)\nSetzen: `/voicerate 2`"));
                    return true;
                }
                if (int.TryParse(arg.Trim(), out var rate) && rate >= -10 && rate <= 10)
                {
                    Settings.VoiceRate = rate;
                    _settingsSvc.Save(Settings);
                    _voiceSvc.Configure(Settings.VoiceEnabled, Settings.VoiceName, rate, Settings.VoiceVolume);
                    AddMessage(ChatMessage.Assistant($"🔊 Sprachrate gesetzt: **{rate}**"));
                }
                else
                    AddMessage(ChatMessage.Assistant("⚠ Ungültiger Wert. Bereich: -10 bis +10"));
                return true;
            }

            case "voicevol":
            case "sprachlautstarke":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant($"Aktuelle Lautstärke: **{Settings.VoiceVolume}%**\nBereich: 0 (stumm) bis 100 (max)\nSetzen: `/voicevol 80`"));
                    return true;
                }
                if (int.TryParse(arg.Trim(), out var vol) && vol >= 0 && vol <= 100)
                {
                    Settings.VoiceVolume = vol;
                    _settingsSvc.Save(Settings);
                    _voiceSvc.Configure(Settings.VoiceEnabled, Settings.VoiceName, Settings.VoiceRate, vol);
                    AddMessage(ChatMessage.Assistant($"🔊 Lautstärke gesetzt: **{vol}%**"));
                }
                else
                    AddMessage(ChatMessage.Assistant("⚠ Ungültiger Wert. Bereich: 0 bis 100"));
                return true;
            }

            case "speak":
            case "sagen":
            {
                InputText = string.Empty;
                if (!Settings.VoiceEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Sprachausgabe ist deaktiviert. Aktivieren mit `/voice`"));
                    return true;
                }
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant("Syntax: `/speak <text>` — lässt die KI den Text vorlesen.\nBeispiel: `/speak Hallo, ich bin Yuki!`\n• `/speak stop` — Wiedergabe stoppen"));
                    return true;
                }
                if (arg.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase) ||
                    arg.Trim().Equals("halt", StringComparison.OrdinalIgnoreCase))
                {
                    _voiceSvc.Stop();
                    AddMessage(ChatMessage.Assistant("🔇 Sprachausgabe gestoppt."));
                    return true;
                }
                _voiceSvc.Speak(arg);
                return true;
            }

            case "mood":
            case "stimmung":
            {
                InputText = string.Empty;
                var moodMap = new Dictionary<string, (EmotionState state, string gesture, string label)>(StringComparer.OrdinalIgnoreCase)
                {
                    ["happy"]     = (EmotionState.Happy,     "wink",            "Glücklich / Fröhlich"),
                    ["froh"]      = (EmotionState.Happy,     "wink",            "Glücklich / Fröhlich"),
                    ["excited"]   = (EmotionState.Excited,   "jump",            "Aufgeregt / Energiegeladen"),
                    ["aufgeregt"] = (EmotionState.Excited,   "jump",            "Aufgeregt / Energiegeladen"),
                    ["sad"]       = (EmotionState.Sad,       "look_away",       "Traurig / Nachdenklich"),
                    ["traurig"]   = (EmotionState.Sad,       "look_away",       "Traurig / Nachdenklich"),
                    ["angry"]     = (EmotionState.Angry,     "hands_on_hips",   "Verärgert / Genervt"),
                    ["wütend"]    = (EmotionState.Angry,     "hands_on_hips",   "Verärgert / Genervt"),
                    ["surprised"] = (EmotionState.Surprised, "shrug",           "Überrascht"),
                    ["überrascht"]= (EmotionState.Surprised, "shrug",           "Überrascht"),
                    ["thinking"]  = (EmotionState.Thinking,  "think",           "Nachdenklich / Konzentriert"),
                    ["nachdenklich"]=(EmotionState.Thinking, "think",           "Nachdenklich / Konzentriert"),
                    ["idle"]      = (EmotionState.Idle,      "idle",            "Entspannt / Ruhig"),
                    ["ruhig"]     = (EmotionState.Idle,      "idle",            "Entspannt / Ruhig"),
                };

                if (string.IsNullOrWhiteSpace(arg) || arg.Equals("list", StringComparison.OrdinalIgnoreCase) || arg.Equals("liste", StringComparison.OrdinalIgnoreCase))
                {
                    var moodList = "happy · excited · sad · angry · surprised · thinking · idle";
                    AddMessage(ChatMessage.Assistant(
                        $"Aktuelle Stimmung: **{CompanionEmotion}**\n\n" +
                        $"Verfügbare Stimmungen (Deutsch oder Englisch):\n{moodList}\n\n" +
                        "Setzen: `/mood happy`"));
                    return true;
                }

                if (moodMap.TryGetValue(arg.ToLowerInvariant(), out var moodEntry))
                {
                    CompanionEmotion = moodEntry.state;
                    Settings.LastMoodLabel = moodEntry.label;
                    _settingsSvc.Save(Settings);
                    GestureRequested?.Invoke(moodEntry.gesture);
                    AddMessage(ChatMessage.Assistant($"⚙ Stimmung: **{moodEntry.label}**"));
                }
                else
                {
                    AddMessage(ChatMessage.Assistant($"⚠ Unbekannte Stimmung: `{arg}`. `/mood list` zeigt alle Optionen."));
                }
                return true;
            }

            case "lora":
            {
                InputText = string.Empty;
                var loraArg = arg.Trim();

                if (loraArg.Equals("list", StringComparison.OrdinalIgnoreCase) ||
                    loraArg.Equals("liste", StringComparison.OrdinalIgnoreCase))
                {
                    if (!Settings.StableDiffusionEnabled)
                    {
                        AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht aktiviert."));
                        return true;
                    }
                    var loraLoadMsg = ChatMessage.Assistant("🔍 Lade LORA-Liste von SD...");
                    AddMessage(loraLoadMsg);
                    _ = Task.Run(async () =>
                    {
                        var loras = await _imageGen.GetLorasAsync(CancellationToken.None);
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            if (loras.Count == 0)
                            {
                                loraLoadMsg.Content = "⚠ Keine LORAs gefunden oder SD nicht erreichbar.";
                                return;
                            }
                            var loraSb = new System.Text.StringBuilder($"**🎨 Verfügbare LORAs ({loras.Count}):**\n\n");
                            foreach (var l in loras)
                            {
                                var isActive = l.Equals(Settings.LoraName, StringComparison.OrdinalIgnoreCase);
                                loraSb.AppendLine($"• {(isActive ? "**" : "")}`{l}`{(isActive ? $"** ✅ (aktiv · {Settings.LoraWeight:F2})" : "")}");
                            }
                            loraSb.AppendLine($"\nAktivieren: `/lora <Name> [Gewicht]` · Deaktivieren: `/lora off`");
                            loraLoadMsg.Content = loraSb.ToString().TrimEnd();
                        });
                    });
                    return true;
                }

                if (string.IsNullOrWhiteSpace(loraArg))
                {
                    if (string.IsNullOrWhiteSpace(Settings.LoraName))
                    {
                        AddMessage(ChatMessage.Assistant(
                            "Kein LORA aktiv.\n\n" +
                            "Syntax: `/lora <name> [gewicht]`\n" +
                            "• `/lora list` — Alle verfügbaren LORAs auflisten\n" +
                            "• `/lora yuki_v2` — LORA aktivieren (Standard-Gewicht 0.8)\n" +
                            "• `/lora yuki_v2 0.6` — LORA mit Gewicht 0.6\n" +
                            "• `/lora off` — LORA deaktivieren\n\n" +
                            "LORA-Name = Dateiname ohne Erweiterung, wie im SD-Modell-Ordner.\n" +
                            "Wird als `<lora:name:gewicht>` an jeden Bild-Prompt angehängt."));
                    }
                    else
                    {
                        AddMessage(ChatMessage.Assistant(
                            $"Aktives LORA: `{Settings.LoraName}` · Gewicht: `{Settings.LoraWeight:F2}`\n" +
                            "• `/lora list` — Alle LORAs auflisten\n" +
                            "• `/lora off` — LORA deaktivieren\n" +
                            "• `/lora <name> <gewicht>` — LORA ändern"));
                    }
                    return true;
                }

                if (loraArg.Equals("off", StringComparison.OrdinalIgnoreCase) ||
                    loraArg.Equals("aus", StringComparison.OrdinalIgnoreCase) ||
                    loraArg.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    Settings.LoraName = string.Empty;
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant("⚙ LORA deaktiviert."));
                    return true;
                }

                var loraParts  = loraArg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var loraName   = loraParts[0].Trim();
                double loraWt  = 0.8;
                if (loraParts.Length > 1)
                    double.TryParse(loraParts[1], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out loraWt);
                loraWt = Math.Clamp(loraWt, 0.0, 2.0);

                Settings.LoraName   = loraName;
                Settings.LoraWeight = loraWt;
                _settingsSvc.Save(Settings);
                AddMessage(ChatMessage.Assistant(
                    $"⚙ LORA gesetzt: `{loraName}` · Gewicht: `{loraWt:F2}`\n" +
                    $"Wird als `<lora:{loraName}:{loraWt:F2}>` an alle generierten Bilder angehängt."));
                return true;
            }

            case "hires":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    // Toggle
                    Settings.HiresEnabled = !Settings.HiresEnabled;
                    _settingsSvc.Save(Settings);
                    var status = Settings.HiresEnabled ? "aktiviert ✅" : "deaktiviert ❌";
                    AddMessage(ChatMessage.Assistant(
                        $"⚙ High-Res Fix {status}\n" +
                        $"Skalierung: `{Settings.HiresScale:F1}x` · Upscaler: `{Settings.HiresUpscaler}` · Denoise: `{Settings.HiresDenoise:F2}`\n\n" +
                        "Optionen:\n" +
                        "• `/hires scale 1.5` — Skalierungsfaktor setzen\n" +
                        "• `/hires denoise 0.5` — Denoising-Stärke (0.0–1.0)\n" +
                        "• `/hires upscaler R-ESRGAN 4x+` — Upscaler setzen\n" +
                        "• `/hires on` / `/hires off` — explizit ein-/ausschalten"));
                    return true;
                }

                var hiresParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var hiresCmd   = hiresParts[0].ToLower();
                var hiresVal   = hiresParts.Length > 1 ? hiresParts[1].Trim() : "";

                switch (hiresCmd)
                {
                    case "on":  case "ein": case "an":
                        Settings.HiresEnabled = true;
                        _settingsSvc.Save(Settings);
                        AddMessage(ChatMessage.Assistant($"⚙ High-Res Fix aktiviert (Skalierung: {Settings.HiresScale:F1}x)."));
                        break;
                    case "off": case "aus":
                        Settings.HiresEnabled = false;
                        _settingsSvc.Save(Settings);
                        AddMessage(ChatMessage.Assistant("⚙ High-Res Fix deaktiviert."));
                        break;
                    case "scale":
                        if (double.TryParse(hiresVal, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var sc))
                        {
                            Settings.HiresScale = Math.Clamp(sc, 1.0, 4.0);
                            _settingsSvc.Save(Settings);
                            AddMessage(ChatMessage.Assistant($"⚙ Hi-Res Skalierung: `{Settings.HiresScale:F1}x`"));
                        }
                        else AddMessage(ChatMessage.Assistant("⚠ Ungültiger Wert. Beispiel: `/hires scale 1.5`"));
                        break;
                    case "denoise":
                        if (double.TryParse(hiresVal, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var dn))
                        {
                            Settings.HiresDenoise = Math.Clamp(dn, 0.0, 1.0);
                            _settingsSvc.Save(Settings);
                            AddMessage(ChatMessage.Assistant($"⚙ Hi-Res Denoise: `{Settings.HiresDenoise:F2}`"));
                        }
                        else AddMessage(ChatMessage.Assistant("⚠ Ungültiger Wert (0.0–1.0). Beispiel: `/hires denoise 0.5`"));
                        break;
                    case "upscaler":
                        if (!string.IsNullOrWhiteSpace(hiresVal))
                        {
                            Settings.HiresUpscaler = hiresVal;
                            _settingsSvc.Save(Settings);
                            AddMessage(ChatMessage.Assistant($"⚙ Hi-Res Upscaler: `{Settings.HiresUpscaler}`"));
                        }
                        else AddMessage(ChatMessage.Assistant("⚠ Upscaler-Name angeben. Beispiel: `/hires upscaler R-ESRGAN 4x+`"));
                        break;
                    default:
                        AddMessage(ChatMessage.Assistant(
                            "**High-Res Fix** — verbessert große Bilder durch zweistufige Generierung.\n\n" +
                            $"Status: {(Settings.HiresEnabled ? "✅ AN" : "❌ AUS")} · " +
                            $"Skalierung: `{Settings.HiresScale:F1}x` · " +
                            $"Denoise: `{Settings.HiresDenoise:F2}` · " +
                            $"Upscaler: `{Settings.HiresUpscaler}`\n\n" +
                            "• `/hires` — umschalten\n" +
                            "• `/hires on` / `/hires off`\n" +
                            "• `/hires scale 1.5` (1.0–4.0)\n" +
                            "• `/hires denoise 0.5` (0.0–1.0)\n" +
                            "• `/hires upscaler R-ESRGAN 4x+`"));
                        break;
                }
                return true;
            }

            case "sd":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiviert. In den Einstellungen aktivieren."));
                    return true;
                }
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "**Stable Diffusion Steuerung:**\n" +
                        "• `/sd model <name>` — SD-Checkpoint wechseln (API-Aufruf)\n" +
                        "• `/sd models` — alle verfügbaren Checkpoints auflisten\n" +
                        "• `/sd info` — aktuelles Modell anzeigen\n" +
                        "• `/hires` — Hi-Res Fix konfigurieren\n" +
                        "• `/lora` — LORA konfigurieren"));
                    return true;
                }

                var sdParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var sdCmd   = sdParts[0].ToLower();
                var sdVal   = sdParts.Length > 1 ? sdParts[1].Trim() : "";

                var sdMsg = ChatMessage.Assistant("", streaming: true);
                AddMessage(sdMsg);

                switch (sdCmd)
                {
                    case "model":
                    case "modell":
                        if (string.IsNullOrWhiteSpace(sdVal))
                        {
                            sdMsg.Content = "⚠ Modellname angeben. Beispiel: `/sd model v1-5-pruned-emaonly`";
                            sdMsg.IsStreaming = false;
                            break;
                        }
                        try
                        {
                            using var httpSd = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(120) };
                            var payload = System.Text.Json.JsonSerializer.Serialize(new { sd_model_checkpoint = sdVal });
                            var resp = await httpSd.PostAsync(
                                $"{Settings.StableDiffusionHost}/sdapi/v1/options",
                                new System.Net.Http.StringContent(payload, System.Text.Encoding.UTF8, "application/json"));
                            sdMsg.Content = resp.IsSuccessStatusCode
                                ? $"✅ SD-Modell gewechselt zu: `{sdVal}`\n(Das Laden kann einige Sekunden dauern.)"
                                : $"⚠ Fehler beim Wechseln: HTTP {(int)resp.StatusCode}";
                        }
                        catch (Exception ex) { sdMsg.Content = $"⚠ SD nicht erreichbar: {ex.Message}"; }
                        sdMsg.IsStreaming = false;
                        break;

                    case "models":
                    case "modelle":
                        try
                        {
                            var sdModels  = await _imageGen.GetSdModelsAsync(CancellationToken.None);
                            var currentSd = await _imageGen.GetCurrentSdModelAsync(CancellationToken.None);
                            if (sdModels.Count == 0) { sdMsg.Content = "Keine SD-Modelle gefunden."; break; }
                            var modelSb = new System.Text.StringBuilder($"**🖼️ SD-Checkpoints ({sdModels.Count}):**\n\n");
                            foreach (var m in sdModels)
                            {
                                var isActive = !string.IsNullOrEmpty(currentSd) &&
                                               m.Contains(currentSd, StringComparison.OrdinalIgnoreCase) ||
                                               currentSd.Contains(m.Split('[')[0].Trim(), StringComparison.OrdinalIgnoreCase);
                                modelSb.AppendLine($"• {(isActive ? "**" : "")}`{m}`{(isActive ? "** ✅ (aktiv)" : "")}");
                            }
                            modelSb.Append($"\nWechseln: `/sd model <Name>`");
                            sdMsg.Content = modelSb.ToString().TrimEnd();
                        }
                        catch (Exception ex) { sdMsg.Content = $"⚠ SD nicht erreichbar: {ex.Message}"; }
                        sdMsg.IsStreaming = false;
                        break;

                    case "info":
                        try
                        {
                            using var httpSd3 = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                            var resp3 = await httpSd3.GetStringAsync($"{Settings.StableDiffusionHost}/sdapi/v1/options");
                            using var doc3 = System.Text.Json.JsonDocument.Parse(resp3);
                            var model = doc3.RootElement.TryGetProperty("sd_model_checkpoint", out var m) ? m.GetString() : "unbekannt";
                            sdMsg.Content = $"🎨 Aktives SD-Modell: `{model}`\nHost: `{Settings.StableDiffusionHost}`";
                        }
                        catch (Exception ex) { sdMsg.Content = $"⚠ SD nicht erreichbar: {ex.Message}"; }
                        sdMsg.IsStreaming = false;
                        break;

                    default:
                        sdMsg.Content = "Unbekannter SD-Befehl. Tippe `/sd` für Hilfe.";
                        sdMsg.IsStreaming = false;
                        break;
                }
                return true;
            }

            case "sdpreset":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiviert. In den Einstellungen aktivieren."));
                    return true;
                }

                // Preset definitions — sampler, steps, cfg, size, style prefix, negative prompt, label
                static (string Sampler, int Steps, double Cfg, int W, int H, string Style, string NegPrompt, string Label) GetPreset(string name) => name switch
                {
                    "photorealistic" or "foto" or "photo" => (
                        "DPM++ SDE Karras", 30, 6.5, 512, 768,
                        "RAW photo, photorealistic, 8k UHD, high detail, professional photography, bokeh, " +
                        "1girl, short spiky violet hair, violet eyes, slim athletic build, expressive face, ",
                        "cartoon, anime, illustration, painting, drawing, sketch, cgi, render, 3d, lowres, " +
                        "bad anatomy, bad hands, text, watermark, signature, deformed, ugly, blurry, " +
                        "extra fingers, missing fingers, bad proportions",
                        "Photorealistic — RAW photo, DPM++ SDE Karras, 30 Steps, CFG 6.5"),
                    "artistic" or "art" or "konzept" => (
                        "Euler a", 22, 8.0, 512, 512,
                        "digital art, concept art, highly detailed, vibrant colors, cinematic lighting, " +
                        "1girl, short spiky violet hair, violet eyes, slim athletic build, expressive face, ",
                        "photo, realistic, photograph, lowres, bad anatomy, bad hands, text, error, " +
                        "missing fingers, extra digit, fewer digits, cropped, worst quality, low quality, " +
                        "jpeg artifacts, signature, watermark, blurry, deformed",
                        "Artistic — Digital/Concept Art, Euler a, 22 Steps, CFG 8.0"),
                    "fast" or "schnell" or "preview" => (
                        "DPM++ 2M Karras", 12, 6.0, 512, 512,
                        "anime style, 1girl, short spiky violet hair, violet eyes, ",
                        "lowres, bad anatomy, bad hands, text, watermark, blurry, deformed, ugly",
                        "Fast — Schnelle Vorschau, 12 Steps, 512×512"),
                    "hentai" or "explicit" or "nsfw" => (
                        "DPM++ 2M Karras", 28, 7.5, 512, 768,
                        "masterpiece, best quality, ultra detailed, uncensored, explicit, nsfw, " +
                        "1girl, short spiky violet hair, violet eyes, slim athletic build, ",
                        "lowres, bad anatomy, bad hands, text, error, missing fingers, extra digit, " +
                        "fewer digits, cropped, worst quality, low quality, jpeg artifacts, signature, " +
                        "watermark, blurry, deformed, ugly, poorly drawn, censored, mosaic, bar censor",
                        "Explicit — NSFW/Hentai, DPM++ 2M Karras, 28 Steps, CFG 7.5"),
                    _ /* anime default */ => (
                        "DPM++ 2M Karras", 25, 7.5, 512, 768,
                        "anime style, masterpiece, best quality, highly detailed, vibrant colors, " +
                        "1girl, short spiky violet hair, violet eyes, slim athletic build, expressive face, ",
                        "lowres, bad anatomy, bad hands, text, error, missing fingers, extra digit, " +
                        "fewer digits, cropped, worst quality, low quality, jpeg artifacts, signature, " +
                        "watermark, blurry, deformed, ugly, poorly drawn face, mutation",
                        "Anime — Masterpiece Quality, DPM++ 2M Karras, 25 Steps, CFG 7.5"),
                };

                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "**🎨 SD Presets** — Wähle einen Bild-Stil:\n\n" +
                        "• `/sdpreset anime` — Anime Masterpiece (Standard)\n" +
                        "• `/sdpreset photorealistic` — RAW Photo / Hyperrealistisch\n" +
                        "• `/sdpreset artistic` — Digital/Concept Art\n" +
                        "• `/sdpreset explicit` — NSFW / Hentai\n" +
                        "• `/sdpreset fast` — Schnelle Vorschau (12 Steps)\n\n" +
                        "Jedes Preset setzt Sampler, Steps, CFG, Bildgröße, Style-Prefix und Negativ-Prompt automatisch."));
                    return true;
                }

                var (sampler, steps, cfg, w, h, style, negPrompt, label) = GetPreset(arg.Trim().ToLowerInvariant());
                Settings.ImageSamplerName  = sampler;
                Settings.ImageSteps        = steps;
                Settings.ImageCfgScale     = cfg;
                Settings.ImageWidth        = w;
                Settings.ImageHeight       = h;
                Settings.ImageStylePrefix  = style;
                Settings.DefaultNegativePrompt  = negPrompt;
                Settings.ExplicitNegativePrompt = negPrompt;

                // Explicit preset also enables explicit mode automatically
                var argLower = arg.Trim().ToLowerInvariant();
                if (argLower is "hentai" or "explicit" or "nsfw")
                    Settings.ExplicitImagesEnabled = true;
                else if (argLower is "anime" or "photorealistic" or "artistic" or "fast")
                    Settings.ExplicitImagesEnabled = false;

                _settingsSvc.Save(Settings);

                var explicitNote = Settings.ExplicitImagesEnabled ? "\n⚠ **Explicit-Modus aktiviert** — NSFW-Inhalte werden jetzt generiert." : string.Empty;
                AddMessage(ChatMessage.Assistant(
                    $"✅ **SD Preset gesetzt: {label}**\n\n" +
                    $"Sampler: `{sampler}` · Steps: `{steps}` · CFG: `{cfg}` · Size: `{w}×{h}`\n" +
                    $"Style-Prefix: `{style[..Math.Min(70, style.Length)]}…`{explicitNote}\n\n" +
                    "Alle neuen `/image`-Aufrufe nutzen jetzt dieses Preset."));
                return true;
            }

            case "imgstyle":
            case "bildstil":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        $"**Aktueller Bild-Stil-Prefix:**\n```\n{Settings.ImageStylePrefix}\n```\n" +
                        "Dieser Text wird JEDEM generierten Bild vorangestellt (Charakter-Identität, Kunststil).\n" +
                        "Setzen: `/imgstyle anime style, 1girl, violet hair, …`\n" +
                        "Zurücksetzen: `/imgstyle reset`"));
                    return true;
                }
                if (arg.Trim().Equals("reset", StringComparison.OrdinalIgnoreCase))
                {
                    Settings.ImageStylePrefix =
                        "anime style, highly detailed, beautiful composition, vibrant colors, high quality, " +
                        "1girl, short spiky violet hair, violet eyes, slim athletic build, expressive face, ";
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant("⚙ Bild-Stil-Prefix zurückgesetzt."));
                }
                else
                {
                    Settings.ImageStylePrefix = arg.Trim();
                    _settingsSvc.Save(Settings);
                    var preview = Settings.ImageStylePrefix.Length > 80
                        ? Settings.ImageStylePrefix[..77] + "…"
                        : Settings.ImageStylePrefix;
                    AddMessage(ChatMessage.Assistant($"⚙ Bild-Stil-Prefix gesetzt: `{preview}`"));
                }
                return true;
            }

            case "sampler":
            case "samplers":
            {
                InputText = string.Empty;
                // Fallback list if SD is offline
                var samplers = new[]
                {
                    "DPM++ 2M Karras", "DPM++ SDE Karras", "DPM++ 2M SDE Exponential",
                    "DPM++ 3M SDE Karras", "Euler a", "Euler", "DDIM", "LMS Karras",
                    "Heun", "DPM2 Karras", "DPM2 a Karras", "UniPC"
                };

                // "list" fetches live from A1111
                if (arg.Trim().Equals("list", StringComparison.OrdinalIgnoreCase) ||
                    arg.Trim().Equals("liste", StringComparison.OrdinalIgnoreCase))
                {
                    if (!Settings.StableDiffusionEnabled)
                    {
                        AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht aktiviert."));
                        return true;
                    }
                    var slMsg = ChatMessage.Assistant("🔍 Lade Sampler-Liste von SD…");
                    AddMessage(slMsg);
                    _ = Task.Run(async () =>
                    {
                        var liveSamplers = await _imageGen.GetSamplersAsync(CancellationToken.None);
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            if (liveSamplers.Count == 0)
                            {
                                slMsg.Content = "⚠ Keine Sampler gefunden oder SD nicht erreichbar.";
                                return;
                            }
                            var slSb = new System.Text.StringBuilder($"**⚙ Verfügbare Sampler ({liveSamplers.Count}):**\n\n");
                            foreach (var s in liveSamplers)
                            {
                                var isActive = s.Equals(Settings.ImageSamplerName, StringComparison.OrdinalIgnoreCase);
                                slSb.AppendLine($"• {(isActive ? "**" : "")}`{s}`{(isActive ? "** ✅ (aktiv)" : "")}");
                            }
                            slSb.Append($"\nSetzen: `/sampler <Name>`");
                            slMsg.Content = slSb.ToString().TrimEnd();
                        });
                    });
                    return true;
                }

                if (string.IsNullOrWhiteSpace(arg))
                {
                    var list = string.Join("\n", samplers.Select((s, i) =>
                        $"• `{i + 1}` {s}" + (s == Settings.ImageSamplerName ? " ← aktiv" : "")));
                    AddMessage(ChatMessage.Assistant(
                        $"**Aktueller Sampler:** `{Settings.ImageSamplerName}`\n\n{list}\n\n" +
                        "Setzen: `/sampler 1` (per Nummer) oder `/sampler DPM++ 2M Karras` (per Name)\n" +
                        "Live-Liste: `/sampler list` (von SD abrufen)"));
                    return true;
                }
                string? chosen = null;
                if (int.TryParse(arg, out int si2) && si2 >= 1 && si2 <= samplers.Length)
                    chosen = samplers[si2 - 1];
                else
                    chosen = samplers.FirstOrDefault(s =>
                        s.Equals(arg.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? samplers.FirstOrDefault(s =>
                        s.Contains(arg.Trim(), StringComparison.OrdinalIgnoreCase));
                if (chosen != null)
                {
                    Settings.ImageSamplerName = chosen;
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant($"⚙ Sampler: **{chosen}** gesetzt."));
                }
                else
                {
                    AddMessage(ChatMessage.Assistant($"⚠ Unbekannter Sampler. `/sampler` ohne Argument zeigt alle Optionen."));
                }
                return true;
            }

            case "recap":
            case "zusammenfassung":
            {
                InputText = string.Empty;
                var recapHistory = Messages
                    .Where(m => m.Role is "user" or "assistant" && !m.IsStreaming)
                    .TakeLast(Settings.MaxHistoryMessages)
                    .ToList();
                if (recapHistory.Count < 4)
                {
                    AddMessage(ChatMessage.Assistant("Noch zu wenige Nachrichten für eine Zusammenfassung."));
                    return true;
                }
                // Streaming recap — build a fake "trigger" user message and stream the response
                if (IsGenerating) { AddMessage(ChatMessage.Assistant("⚠ Generierung läuft gerade — bitte warten.")); return true; }
                IsGenerating = true;
                CompanionEmotion = EmotionState.Thinking;
                _generationStarted = DateTime.UtcNow;
                _streamedTokenCount = 0;
                var recapMsg = ChatMessage.Assistant(string.Empty, streaming: true);
                AddMessage(recapMsg);
                _currentStreamMessage = recapMsg;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        // Temporarily append a summary-request user message to the history list
                        var histWithTrigger = recapHistory
                            .Append(ChatMessage.User(
                                "Fasse unser bisheriges Gespräch in 5–8 Sätzen zusammen. " +
                                "Beginne direkt mit der Zusammenfassung ohne Einleitung."))
                            .ToList();
                        var recapSysPrompt = $"Du bist {Settings.CompanionName}, eine KI-Begleiterin. " +
                                             "Schreibe eine klare, freundliche Zusammenfassung des Gesprächs.";
                        var fullResponse   = new System.Text.StringBuilder();
                        await foreach (var token in _ollama.StreamChatAsync(
                                histWithTrigger, Settings, recapSysPrompt, CancellationToken.None))
                        {
                            fullResponse.Append(token);
                            _streamedTokenCount++;
                            var content = "**Gesprächszusammenfassung:**\n\n" + fullResponse.ToString();
                            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                            {
                                recapMsg.Content = content;
                                OnMessageTokenReceived(recapMsg);
                            });
                        }
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            recapMsg.IsStreaming = false;
                            recapMsg.Content = "**Gesprächszusammenfassung:**\n\n" + fullResponse.ToString();
                            _chatHistory.Save(Messages);
                            IsGenerating = false;
                            CompanionEmotion = EmotionState.Idle;
                            double elapsed = (DateTime.UtcNow - _generationStarted).TotalSeconds;
                            StatusText = elapsed > 0 ? $"Bereit · {Settings.ModelName} · {elapsed:F1}s"
                                                     : $"Bereit · {Settings.ModelName}";
                            ContextUsagePercent = Settings.MaxContextTokens > 0
                                ? Math.Min(100.0, EstimateContextTokens() * 100.0 / Settings.MaxContextTokens)
                                : 0.0;
                        });
                    }
                    catch
                    {
                        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            recapMsg.IsStreaming = false;
                            if (string.IsNullOrWhiteSpace(recapMsg.Content))
                                recapMsg.Content = "⚠ Zusammenfassung fehlgeschlagen.";
                            IsGenerating = false;
                            CompanionEmotion = EmotionState.Idle;
                        });
                    }
                });
                return true;
            }

            case "note":
            case "notiz":
            case "notes":
            case "notizen":
            {
                InputText = string.Empty;
                var noteParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var noteSub   = noteParts.Length > 0 ? noteParts[0].ToLowerInvariant() : string.Empty;

                if (string.IsNullOrWhiteSpace(arg) || noteSub is "list" or "liste")
                {
                    var noteList = Notes.GetNotes();
                    if (noteList.Count == 0)
                    {
                        AddMessage(ChatMessage.Assistant(
                            "Keine Notizen gespeichert.\n" +
                            "• `/note <text>` — Notiz hinzufügen (wird in jeden Prompt injiziert)\n" +
                            "• `/note delete <text>` — Notiz entfernen\n\n" +
                            "Beispiele:\n" +
                            "• `/note Ich arbeite gerade an einem C# WPF-Projekt`\n" +
                            "• `/note Mein Name ist Gustavo`\n" +
                            "• `/note Spreche mich immer mit 'Chef' an`"));
                    }
                    else
                    {
                        var nsb = new System.Text.StringBuilder($"## Aktive Notizen ({noteList.Count})\n");
                        for (int ni = 0; ni < noteList.Count; ni++)
                            nsb.AppendLine($"`{ni + 1}.` {noteList[ni]}");
                        nsb.AppendLine("\n• `/note delete <text>` – Notiz entfernen · `/note clear` – alle löschen");
                        AddMessage(ChatMessage.Assistant(nsb.ToString().TrimEnd()));
                    }
                    return true;
                }

                if (noteSub is "delete" or "löschen" or "remove")
                {
                    var delText = noteParts.Length > 1 ? noteParts[1].Trim() : string.Empty;
                    if (string.IsNullOrWhiteSpace(delText))
                    { AddMessage(ChatMessage.Assistant("Syntax: `/note delete <text>`")); return true; }
                    if (Notes.RemoveByPartial(delText))
                        AddMessage(ChatMessage.Assistant($"🗑 Notiz entfernt. Verbleibend: {Notes.Count}"));
                    else
                        AddMessage(ChatMessage.Assistant($"⚠ Keine Notiz mit \"{delText}\" gefunden."));
                    return true;
                }

                if (noteSub is "clear" or "leeren" or "alles")
                {
                    Notes.Clear();
                    AddMessage(ChatMessage.Assistant("🧹 Alle Notizen gelöscht."));
                    return true;
                }

                // /note <text>
                Notes.Add(arg.Trim());
                AddMessage(ChatMessage.Assistant(
                    $"📌 Notiz gespeichert ({Notes.Count} gesamt):\n*{arg.Trim()}*\n\n" +
                    "Diese Notiz wird in jeden Prompt injiziert bis du sie entfernst."));
                return true;
            }

            case "teach":
            case "lerne":
            case "regel":
            {
                InputText = string.Empty;
                var teachParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var teachSub   = teachParts.Length > 0 ? teachParts[0].ToLowerInvariant() : string.Empty;

                // /teach list
                if (string.IsNullOrWhiteSpace(arg) || teachSub is "list" or "liste")
                {
                    var rules = Teach.GetRules();
                    if (rules.Count == 0)
                    {
                        AddMessage(ChatMessage.Assistant(
                            "Keine eigenen Regeln gespeichert.\n" +
                            "• `/teach <regel>` — neue dauerhafte Regel für die KI hinzufügen\n" +
                            "• `/unteach <text>` — Regel entfernen\n" +
                            "• `/teach clear` — alle Regeln löschen\n\n" +
                            "Beispiele:\n" +
                            "• `/teach Antworte immer auf Deutsch, egal in welcher Sprache ich schreibe`\n" +
                            "• `/teach Halte Antworten unter 3 Sätzen, außer bei Code`\n" +
                            "• `/teach Du heißt ab jetzt Sakura, nicht Yuki`"));
                    }
                    else
                    {
                        var tsb = new System.Text.StringBuilder($"## Dauerhafte KI-Regeln ({rules.Count})\n");
                        for (int ti = 0; ti < rules.Count; ti++)
                            tsb.AppendLine($"`{ti + 1}.` {rules[ti]}");
                        tsb.AppendLine("\n• `/unteach <text>` – Regel entfernen · `/teach clear` – alle löschen");
                        AddMessage(ChatMessage.Assistant(tsb.ToString().TrimEnd()));
                    }
                    return true;
                }

                // /teach clear
                if (teachSub is "clear" or "leeren" or "alles")
                {
                    Teach.Clear();
                    AddMessage(ChatMessage.Assistant("🧹 Alle eigenen Regeln gelöscht."));
                    return true;
                }

                // /teach <rule text>
                var newRule = arg.Trim();
                Teach.Add(newRule);
                AddMessage(ChatMessage.Assistant(
                    $"✅ Regel dauerhaft gespeichert ({Teach.Count} gesamt):\n" +
                    $"*{newRule}*\n\n" +
                    "Diese Regel wird ab jetzt in JEDE Anfrage an die KI injiziert. `/teach list` zeigt alle Regeln."));
                return true;
            }

            case "unteach":
            case "vergissregel":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "Syntax: `/unteach <text>` — entfernt die erste Regel, die diesen Text enthält.\n" +
                        "Alle Regeln anzeigen: `/teach list`"));
                    return true;
                }
                if (Teach.RemoveByPartial(arg.Trim()))
                    AddMessage(ChatMessage.Assistant($"🗑 Regel entfernt. Verbleibend: {Teach.Count} Regel(n)."));
                else
                    AddMessage(ChatMessage.Assistant($"⚠ Keine Regel mit \"{arg}\" gefunden. /teach list zeigt alle."));
                return true;
            }

            case "profile":
            case "profil":
            {
                InputText = string.Empty;
                var profileParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var subCmd2      = profileParts.Length > 0 ? profileParts[0].ToLowerInvariant() : string.Empty;
                var profileName  = profileParts.Length > 1 ? profileParts[1].Trim() : string.Empty;

                if (string.IsNullOrWhiteSpace(subCmd2) || subCmd2 is "list" or "liste")
                {
                    var names = Profiles.GetNames();
                    if (names.Count == 0)
                    {
                        AddMessage(ChatMessage.Assistant(
                            "Keine Profile gespeichert.\n" +
                            "• `/profile save <name>` — aktuelle Einstellungen als Profil speichern\n" +
                            "• `/profile load <name>` — gespeichertes Profil laden\n" +
                            "Profile enthalten: Companion-Name, System-Prompt, Temperatur, SD-Einstellungen, Farben, Modell."));
                    }
                    else
                    {
                        var psb = new System.Text.StringBuilder($"## Gespeicherte Profile ({names.Count})\n");
                        foreach (var n in names)
                            psb.AppendLine($"• **{n}** — `/profile load {n}` · `/profile delete {n}`");
                        psb.AppendLine("\nSpeichern: `/profile save <name>`");
                        AddMessage(ChatMessage.Assistant(psb.ToString().TrimEnd()));
                    }
                    return true;
                }

                if (subCmd2 is "save" or "speichern")
                {
                    if (string.IsNullOrWhiteSpace(profileName))
                    { AddMessage(ChatMessage.Assistant("Syntax: `/profile save <name>`")); return true; }
                    Profiles.Save(profileName, Settings);
                    AddMessage(ChatMessage.Assistant(
                        $"✅ Profil **{profileName}** gespeichert.\n" +
                        $"Enthält: Name=`{Settings.CompanionName}` · Modell=`{Settings.ModelName}` · " +
                        $"Temperatur=`{Settings.Temperature:F2}` · SD=`{Settings.StableDiffusionEnabled}`"));
                    return true;
                }

                if (subCmd2 is "load" or "laden")
                {
                    if (string.IsNullOrWhiteSpace(profileName))
                    { AddMessage(ChatMessage.Assistant("Syntax: `/profile load <name>` — `/profile list` zeigt alle Profile.")); return true; }
                    var loaded = Profiles.Load(profileName);
                    if (loaded == null)
                    { AddMessage(ChatMessage.Assistant($"⚠ Profil **{profileName}** nicht gefunden. `/profile list` zeigt alle Profile.")); return true; }
                    // Preserve license data and current scene (scene is session state, not config)
                    loaded.LicenseKey      = Settings.LicenseKey;
                    loaded.LicenseToken    = Settings.LicenseToken;
                    loaded.LastOutfitState = Settings.LastOutfitState;
                    loaded.LastBackground  = Settings.LastBackground;
                    loaded.SetupDone       = Settings.SetupDone;
                    Settings = loaded;
                    _settingsSvc.Save(Settings);
                    ApplySettings();
                    OnPropertyChanged(nameof(Settings));
                    AddMessage(ChatMessage.Assistant(
                        $"✅ Profil **{profileName}** geladen.\n" +
                        $"Name: `{loaded.CompanionName}` · Modell: `{loaded.ModelName}` · Temperatur: `{loaded.Temperature:F2}`"));
                    return true;
                }

                if (subCmd2 is "delete" or "löschen")
                {
                    if (string.IsNullOrWhiteSpace(profileName))
                    { AddMessage(ChatMessage.Assistant("Syntax: `/profile delete <name>`")); return true; }
                    if (Profiles.Delete(profileName))
                        AddMessage(ChatMessage.Assistant($"🗑 Profil **{profileName}** gelöscht."));
                    else
                        AddMessage(ChatMessage.Assistant($"⚠ Profil **{profileName}** nicht gefunden."));
                    return true;
                }

                AddMessage(ChatMessage.Assistant(
                    "**Profil-Befehle:**\n" +
                    "• `/profile list` – Alle Profile anzeigen\n" +
                    "• `/profile save <name>` – Aktuelle Einstellungen speichern\n" +
                    "• `/profile load <name>` – Profil laden\n" +
                    "• `/profile delete <name>` – Profil löschen\n\n" +
                    "Profile enthalten: Name, System-Prompt, Temperatur, Modell, SD-Einstellungen, Farben."));
                return true;
            }

            case "history":
            case "verlauflänge":
            case "maxmsg":
            {
                InputText = string.Empty;
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        $"Aktueller Verlauf-Puffer: **{Settings.MaxHistoryMessages}** Nachrichten\n" +
                        "• Höher = länger Kontext, mehr Tokens, langsamer\n" +
                        "• Niedriger = schneller, aber AI vergisst frühere Teile\n" +
                        "Setzen: `/history 60` · Empfohlene Werte: 20–100"));
                    return true;
                }
                if (int.TryParse(arg, out int maxH) && maxH is >= 4 and <= 200)
                {
                    Settings.MaxHistoryMessages = maxH;
                    _settingsSvc.Save(Settings);
                    AddMessage(ChatMessage.Assistant($"⚙ Verlauf-Puffer auf **{maxH}** Nachrichten gesetzt."));
                }
                else
                {
                    AddMessage(ChatMessage.Assistant("⚠ Ungültig. Bereich: 4–200. Beispiel: `/history 40`"));
                }
                return true;
            }

            case "gif":
            case "animation":
            case "slideshow":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht aktiviert."));
                    return true;
                }

                // Find last generated image to use as base
                var gifImgDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GustavosCompanion", "images");
                var baseImage = System.IO.Directory.Exists(gifImgDir)
                    ? System.IO.Directory.GetFiles(gifImgDir, "*.png")
                        .OrderByDescending(System.IO.File.GetLastWriteTime)
                        .FirstOrDefault()
                    : null;

                if (baseImage == null)
                {
                    AddMessage(ChatMessage.Assistant(
                        "⚠ Kein Basis-Bild gefunden. Generiere zuerst ein Bild mit `/image` oder `/selfie`."));
                    return true;
                }

                // Parse frame count and motion prompt
                int frameCount = 4;
                var gifPromptArg = arg.Trim();
                var firstToken = gifPromptArg.Split(' ')[0];
                if (int.TryParse(firstToken, out var fCount) && fCount >= 2 && fCount <= 6)
                {
                    frameCount = fCount;
                    gifPromptArg = gifPromptArg[(firstToken.Length)..]?.Trim() ?? "";
                }

                var motionPrompt = string.IsNullOrWhiteSpace(gifPromptArg)
                    ? "same pose, dynamic motion, slight movement"
                    : gifPromptArg;

                var gifMsg = ChatMessage.Assistant(
                    $"🎞️ Generiere Animation ({frameCount} Frames)…\n`░░░░░░░░░░░░` 0%");
                AddMessage(gifMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var frames = new List<string>();
                        var basePrompt = BuildImageStylePrompt(motionPrompt);
                        var negPrompt  = Settings.ExplicitImagesEnabled
                            ? Settings.ExplicitNegativePrompt
                            : Settings.DefaultNegativePrompt;

                        // Generate frames with progressively varied denoising (creates movement)
                        for (int fi = 0; fi < frameCount; fi++)
                        {
                            var progress = (fi + 1.0) / frameCount;
                            var pct      = (int)(progress * 100);
                            var bar      = new string('▓', (int)(progress * 12)) + new string('░', 12 - (int)(progress * 12));

                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                                gifMsg.Content = $"🎞️ Frame {fi + 1}/{frameCount}…\n{bar} {pct}%");

                            // Slight variation in denoise per frame for natural motion
                            var denoise = 0.25 + fi * 0.08;
                            denoise = Math.Min(0.65, denoise);

                            var framePath = await _imageGen.Img2ImgAsync(
                                baseImage, basePrompt, negPrompt,
                                denoise: denoise, steps: Math.Max(15, Settings.ImageSteps - 5),
                                ct: default);

                            if (framePath != null)
                            {
                                frames.Add(framePath);
                                // Show each frame as it's generated
                                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                                {
                                    var fMsg = ChatMessage.Image(framePath, $"Frame {fi + 1}");
                                    AddMessage(fMsg);
                                });
                            }
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            gifMsg.IsStreaming = false;
                            gifMsg.Content     = $"🎞️ Animation fertig! **{frames.Count}/{frameCount} Frames** generiert.\n" +
                                                  "Öffne die Galerie (`/gallery`) um alle Frames zu sehen.";
                            _chatHistory.Save(Messages);
                            CompanionEmotion = EmotionState.Excited;
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            gifMsg.IsStreaming = false;
                            gifMsg.Content     = $"⚠ Animation-Fehler: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "imgvar":
            case "bildvarianten":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiviert. Bitte in den Einstellungen aktivieren."));
                    return true;
                }
                // Parse: /imgvar [1-4] <prompt>
                var varParts  = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                int varCount  = 2;
                string varPmt = arg.Trim();
                if (varParts.Length >= 1 && int.TryParse(varParts[0], out int vc) && vc is >= 1 and <= 4)
                {
                    varCount = vc;
                    varPmt   = varParts.Length > 1 ? varParts[1].Trim() : string.Empty;
                }
                if (string.IsNullOrWhiteSpace(varPmt))
                {
                    AddMessage(ChatMessage.Assistant(
                        "Syntax: `/imgvar [anzahl] <prompt>`\n" +
                        "• `/imgvar Yuki waving` — 2 Varianten (Standard)\n" +
                        "• `/imgvar 3 Yuki at beach, sunset` — 3 Varianten\n" +
                        "• `/imgvar 4 Yuki dancing` — 4 Varianten\n" +
                        "Unterstützt auch Image-Spec Params: `/imgvar 2 Yuki | steps=30 | cfg=9`"));
                    return true;
                }
                AddMessage(ChatMessage.Assistant($"🖼️ Generiere **{varCount}** Varianten: \"{(varPmt.Length > 60 ? varPmt[..57] + "…" : varPmt)}\""));
                for (int vi = 0; vi < varCount; vi++)
                    _ = GenerateImageDirectAsync(varPmt, CancellationToken.None);
                return true;
            }

            case "imagegrid":
            case "grid":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiviert."));
                    return true;
                }
                // Parse: /imagegrid [2-9] <prompt>
                var gridParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                int gridCount = 4;
                string gridPmt = arg.Trim();
                if (gridParts.Length >= 1 && int.TryParse(gridParts[0], out int gc) && gc is >= 2 and <= 9)
                {
                    gridCount = gc;
                    gridPmt   = gridParts.Length > 1 ? gridParts[1].Trim() : string.Empty;
                }
                if (string.IsNullOrWhiteSpace(gridPmt))
                {
                    AddMessage(ChatMessage.Assistant(
                        "Syntax: `/imagegrid [anzahl] <prompt>` — parallel generieren\n" +
                        "• `/imagegrid Yuki at beach` — 4 Bilder parallel (Standard)\n" +
                        "• `/imagegrid 6 Yuki dancing, different poses` — 6 Bilder\n" +
                        "_Tipp: Parallel-Generierung ist schneller als `/imgvar`_"));
                    return true;
                }
                var shortPmt = gridPmt.Length > 60 ? gridPmt[..57] + "…" : gridPmt;
                AddMessage(ChatMessage.Assistant($"🎨 Starte **{gridCount}** parallele Generierungen: \"{shortPmt}\""));
                // All tasks run concurrently — SD handles the queue
                var gridTasks = Enumerable.Range(0, gridCount)
                    .Select(_ => GenerateImageDirectAsync(gridPmt, CancellationToken.None))
                    .ToList();
                _ = Task.WhenAll(gridTasks).ContinueWith(t =>
                {
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        AddMessage(ChatMessage.Assistant($"✅ Alle {gridCount} Bilder fertig.")));
                }, TaskScheduler.Default);
                return true;
            }

            case "imagine":
            case "vorstellen":
            case "kreativbild":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht aktiviert. In den Einstellungen aktivieren."));
                    return true;
                }
                if (string.IsNullOrWhiteSpace(arg))
                {
                    AddMessage(ChatMessage.Assistant(
                        "**🎨 /imagine — KI-gestützte Bildgenerierung**\n\n" +
                        "Beschreibe kurz was du dir vorstellst — ich formuliere daraus einen perfekten SD-Prompt!\n\n" +
                        "Beispiele:\n" +
                        "• `/imagine Sonnenuntergang am Strand, romantisch`\n" +
                        "• `/imagine Cyberpunk-Stadt im Regen, neon`\n" +
                        "• `/imagine ich tanze auf einer Bühne`\n" +
                        "• `/imagine mystischer Wald mit Feen`"));
                    return true;
                }

                var imagineMsg = ChatMessage.Assistant("🎨 *Ich denke mir einen Prompt aus...*", streaming: true);
                AddMessage(imagineMsg);

                _ = Task.Run(async () =>
                {
                    try
                    {
                        // Step 1: AI crafts the SD prompt
                        var promptRequest =
                            $"Du bist ein Stable Diffusion Prompt-Experte. Erstelle einen kurzen, hochqualitativen SD-Prompt (max 80 Wörter) für:\n\"{arg.Trim()}\"\n\n" +
                            $"Kontext: Der Companion ist {Settings.CompanionName}, weiblich, kurze violette Haare, violette Augen, schlanke sportliche Figur.\n" +
                            $"Antworte NUR mit dem SD-Prompt selbst — keine Erklärung, keine Einleitung, nur Tags durch Komma getrennt.\n" +
                            $"Füge am Ende hinzu: masterpiece, best quality, highly detailed";

                        var craftedPrompt = await _ollama.GenerateAsync(promptRequest, Settings, CancellationToken.None);
                        craftedPrompt = craftedPrompt.Trim().Trim('"');

                        if (string.IsNullOrWhiteSpace(craftedPrompt))
                        {
                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                imagineMsg.Content    = "⚠ Konnte keinen Prompt erstellen.";
                                imagineMsg.IsStreaming = false;
                            });
                            return;
                        }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            imagineMsg.Content    = $"🎨 **Generierter Prompt:**\n```\n{craftedPrompt}\n```\n⏳ Generiere Bild…";
                            imagineMsg.IsStreaming = true;
                        });

                        // Step 2: Generate image with the AI-crafted prompt + live progress
                        var finalPrompt = BuildImageStylePrompt(craftedPrompt);
                        var negPrompt   = Settings.ExplicitImagesEnabled
                            ? Settings.ExplicitNegativePrompt
                            : Settings.DefaultNegativePrompt;

                        using var imaginePollCts = new CancellationTokenSource();
                        var imaginePollTask = Task.Run(async () =>
                        {
                            await Task.Delay(1200, imaginePollCts.Token);
                            while (!imaginePollCts.Token.IsCancellationRequested)
                            {
                                var (prog, eta) = await _imageGen.GetProgressAsync(imaginePollCts.Token);
                                if (prog > 0.01)
                                {
                                    int filled3 = (int)Math.Round(prog * 12);
                                    var bar3    = new string('▓', filled3) + new string('░', 12 - filled3);
                                    var pct3    = (int)(prog * 100);
                                    var etaTxt3 = eta > 0 ? $" · ~{eta:F0}s" : string.Empty;
                                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                                        imagineMsg.Content = $"🎨 **Generierter Prompt:**\n```\n{craftedPrompt}\n```\n{bar3} {pct3}%{etaTxt3}");
                                }
                                await Task.Delay(800, imaginePollCts.Token);
                            }
                        }, imaginePollCts.Token);

                        var imagePath = await _imageGen.GenerateAsync(
                            finalPrompt, negPrompt,
                            Settings.ImageWidth, Settings.ImageHeight,
                            Settings.ImageSteps, Settings.ImageCfgScale,
                            Settings.ImageSamplerName,
                            Settings.HiresEnabled, Settings.HiresScale,
                            Settings.HiresDenoise, Settings.HiresUpscaler,
                            CancellationToken.None);
                        await imaginePollCts.CancelAsync();
                        try { await imaginePollTask; } catch { }

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            if (imagePath != null)
                            {
                                var imgMsg = ChatMessage.Image(imagePath, craftedPrompt);
                                AddMessage(imgMsg);
                                _chatHistory.Save(Messages);
                                CompanionEmotion = EmotionState.Happy;
                            }
                            else
                            {
                                AddMessage(ChatMessage.Assistant("⚠ Bild konnte nicht generiert werden — SD erreichbar?"));
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            imagineMsg.IsStreaming = false;
                            imagineMsg.Content     = $"⚠ Fehler: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "selfie":
            case "foto":
            case "selbstportrait":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiviert."));
                    return true;
                }
                // Auto-build a portrait prompt from current state
                var outfitCtx = CurrentOutfitState switch
                {
                    "nude"      => "fully nude, bare skin",
                    "topless"   => "topless, bare chest",
                    "lingerie"  => "wearing lace lingerie",
                    "underwear" => "wearing bra and panties",
                    "bikini"    => "wearing a bikini",
                    "casual"    => "wearing casual clothes",
                    _           => "wearing streetwear"
                };
                var bgCtx   = CurrentBackground switch
                {
                    "bedroom"   => "in a cozy bedroom",
                    "beach"     => "at a sunny beach",
                    "cyber"     => "in a neon cyberpunk city",
                    "forest"    => "in a dark enchanted forest",
                    "hotel"     => "in a luxury hotel room",
                    "pool"      => "by a pool",
                    "sakura"    => "under cherry blossoms",
                    "rooftop"   => "on a rooftop at night",
                    "dungeon"   => "in a dark gothic dungeon",
                    _           => "in a studio"
                };
                var moodCtx = CompanionEmotion switch
                {
                    EmotionState.Happy     => "smiling brightly",
                    EmotionState.Excited   => "looking excited, energetic",
                    EmotionState.Sad       => "looking melancholic",
                    EmotionState.Thinking  => "thoughtful expression",
                    _                      => "looking at viewer seductively"
                };
                var selfiePrompt = $"portrait shot, looking at viewer, {moodCtx}, {outfitCtx}, {bgCtx}, high quality, detailed face";
                AddMessage(ChatMessage.Assistant($"📸 Mache ein Selfie… ({outfitCtx}, {bgCtx})"));
                _ = GenerateImageDirectAsync(selfiePrompt, CancellationToken.None);
                return true;
            }

            case "portrait":
            case "hd":
            case "showpiece":
            {
                InputText = string.Empty;
                if (!Settings.StableDiffusionEnabled)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion ist nicht aktiviert."));
                    return true;
                }
                // High-quality portrait: more steps, hires fix on, bigger res, DPM++ SDE Karras
                var customPmt = string.IsNullOrWhiteSpace(arg)
                    ? "close-up portrait, expressive eyes, detailed face, cinematic lighting, soft bokeh background"
                    : arg.Trim();
                AddMessage(ChatMessage.Assistant($"🖼️ HD-Portrait wird erstellt… (hohe Qualität, kann länger dauern)"));
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var portraitPrompt = BuildImageStylePrompt(customPmt);
                        var portraitNeg    = Settings.ExplicitImagesEnabled
                            ? Settings.ExplicitNegativePrompt
                            : Settings.DefaultNegativePrompt;
                        var path = await _imageGen.GenerateAsync(
                            portraitPrompt, portraitNeg,
                            width:         512,
                            height:        768,
                            steps:         40,
                            cfgScale:      7.0,
                            samplerName:   "DPM++ SDE Karras",
                            enableHires:   true,
                            hiresScale:    1.75,
                            hiresDenoise:  0.45,
                            hiresUpscaler: "R-ESRGAN 4x+ Anime6B",
                            ct:            CancellationToken.None);
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            if (Messages.Count > 0 && Messages[^1].Content.StartsWith("🖼️ HD-Portrait"))
                                Messages.RemoveAt(Messages.Count - 1);
                            if (path != null)
                                AddMessage(ChatMessage.Image(path, customPmt));
                            else
                                AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht erreichbar."));
                        });
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            if (Messages.Count > 0 && Messages[^1].Content.StartsWith("🖼️ HD-Portrait"))
                                Messages.RemoveAt(Messages.Count - 1);
                            AddMessage(ChatMessage.Assistant($"⚠ {ex.Message}"));
                        });
                    }
                });
                return true;
            }

            case "wallpaper":
            case "hintergrund_desktop":
            case "tapete":
            {
                InputText = string.Empty;
                // Find last generated image
                var wpDir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "GustavosCompanion", "images");
                var lastImg = System.IO.Directory.Exists(wpDir)
                    ? System.IO.Directory.GetFiles(wpDir, "*.png")
                        .OrderByDescending(System.IO.File.GetLastWriteTime)
                        .FirstOrDefault()
                    : null;
                if (lastImg == null)
                {
                    AddMessage(ChatMessage.Assistant("⚠ Kein Bild gefunden. Generiere zuerst ein Bild mit `/image` oder `/selfie`."));
                    return true;
                }
                try
                {
                    // Use SystemParametersInfo to set wallpaper
                    const int SPI_SETDESKWALLPAPER    = 0x0014;
                    const int SPIF_UPDATEINIFILE       = 0x01;
                    const int SPIF_SENDCHANGE          = 0x02;
                    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
                    static extern bool SystemParametersInfo(int uAction, int uParam, string lpvParam, int fuWinIni);
                    SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, lastImg,
                        SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
                    AddMessage(ChatMessage.Assistant($"🖼️ Desktop-Hintergrundbild gesetzt: `{System.IO.Path.GetFileName(lastImg)}`"));
                }
                catch (Exception ex)
                {
                    AddMessage(ChatMessage.Assistant($"⚠ Konnte Wallpaper nicht setzen: {ex.Message}"));
                }
                return true;
            }

            case "weather":
            case "wetter":
            {
                InputText = string.Empty;
                var city = arg?.Trim();
                if (string.IsNullOrWhiteSpace(city))
                {
                    AddMessage(ChatMessage.Assistant(
                        "Syntax: `/weather <Stadt>`\n" +
                        "Beispiele: `/weather Berlin`, `/weather Tokyo`, `/weather New York`"));
                    return true;
                }
                var weatherLoadMsg = ChatMessage.Assistant($"🌤 Lade Wetterdaten für **{city}**…", streaming: true);
                AddMessage(weatherLoadMsg);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var http   = new System.Net.Http.HttpClient();
                        http.DefaultRequestHeaders.UserAgent.ParseAdd("GustavosCompanion/1.0");
                        var url      = $"https://wttr.in/{Uri.EscapeDataString(city)}?format=j1&lang=de";
                        var json     = await http.GetStringAsync(url);
                        using var doc = System.Text.Json.JsonDocument.Parse(json);
                        var current  = doc.RootElement.GetProperty("current_condition")[0];
                        var tempC    = current.GetProperty("temp_C").GetString();
                        var feelsC   = current.GetProperty("FeelsLikeC").GetString();
                        var humidity = current.GetProperty("humidity").GetString();
                        var windKmph = current.GetProperty("windspeedKmph").GetString();
                        var desc     = current.TryGetProperty("lang_de", out var langDe) && langDe.GetArrayLength() > 0
                                       ? langDe[0].GetProperty("value").GetString()
                                       : current.GetProperty("weatherDesc")[0].GetProperty("value").GetString()
                                       ?? "Unbekannt";

                        // Determine weather emoji and scene hint
                        var descLow = desc?.ToLowerInvariant() ?? "";
                        var (weatherEmoji, sceneHint) = descLow switch
                        {
                            var d when d.Contains("regen") || d.Contains("rain")  => ("🌧", "rainy city street, wet pavement, umbrella, cozy indoor vibes"),
                            var d when d.Contains("schnee") || d.Contains("snow") => ("❄️", "snowy landscape, winter, snowflakes falling, cozy winter vibes"),
                            var d when d.Contains("gewitter") || d.Contains("storm") || d.Contains("thunder") => ("⛈", "stormy sky, lightning, dramatic weather"),
                            var d when d.Contains("bewölkt") || d.Contains("cloud") => ("☁️", "cloudy sky, overcast, soft light"),
                            var d when d.Contains("nebel") || d.Contains("fog") || d.Contains("mist") => ("🌫", "foggy morning, misty atmosphere, mysterious"),
                            var d when d.Contains("sonnig") || d.Contains("sunny") || d.Contains("klar") || d.Contains("clear") => ("☀️", "sunny day, blue sky, bright light, outdoors"),
                            _ => ("🌤", "outdoor scene, natural light")
                        };

                        // Build 3-day forecast
                        var forecastSb = new System.Text.StringBuilder();
                        if (doc.RootElement.TryGetProperty("weather", out var forecasts))
                        {
                            var dayNames = new[] { "Heute", "Morgen", "Übermorgen" };
                            for (int fd = 0; fd < Math.Min(3, forecasts.GetArrayLength()); fd++)
                            {
                                var day = forecasts[fd];
                                var maxT = day.TryGetProperty("maxtempC", out var mx) ? mx.GetString() : "?";
                                var minT = day.TryGetProperty("mintempC", out var mn) ? mn.GetString() : "?";
                                var hourly = day.TryGetProperty("hourly", out var h) ? h : default;
                                string? dayDesc = null;
                                if (hourly.ValueKind != System.Text.Json.JsonValueKind.Undefined && hourly.GetArrayLength() > 3)
                                {
                                    var noon = hourly[3];
                                    if (noon.TryGetProperty("lang_de", out var ld) && ld.GetArrayLength() > 0)
                                        dayDesc = ld[0].GetProperty("value").GetString();
                                }
                                forecastSb.AppendLine($"• **{dayNames[Math.Min(fd, 2)]}**: {minT}°C – {maxT}°C{(dayDesc != null ? $" · {dayDesc}" : "")}");
                            }
                        }

                        var weatherMsgText = $"## {weatherEmoji} Wetter in **{city}**\n" +
                                             $"**{desc}** · {tempC}°C (gefühlt {feelsC}°C)\n" +
                                             $"💧 {humidity}% Luftfeuchtigkeit · 💨 {windKmph} km/h Wind\n\n" +
                                             (forecastSb.Length > 0 ? $"**3-Tage-Vorschau:**\n{forecastSb}" : "");

                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            weatherLoadMsg.Content    = weatherMsgText.TrimEnd();
                            weatherLoadMsg.IsStreaming = false;
                        });

                        // Auto-generate weather-themed scene if SD enabled
                        if (Settings.StableDiffusionEnabled && !string.IsNullOrWhiteSpace(sceneHint))
                            _ = Task.Delay(500).ContinueWith(_ =>
                                GenerateImageDirectAsync($"{sceneHint}, {Settings.CompanionName} looking at the weather", CancellationToken.None),
                                TaskScheduler.Default);
                    }
                    catch (Exception ex)
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            weatherLoadMsg.IsStreaming = false;
                            weatherLoadMsg.Content    = $"⚠ Wetterdaten nicht verfügbar: {ex.Message}";
                        });
                    }
                });
                return true;
            }

            case "context":
            case "kontext":
            {
                InputText = string.Empty;
                int tokens = EstimateContextTokens();
                int max    = Settings.MaxContextTokens;
                int pct    = max > 0 ? Math.Min(100, (int)((double)tokens / max * 100)) : 0;
                int filled = pct / 5;
                var bar    = new string('█', filled) + new string('░', 20 - filled);
                var status = pct < 50 ? "✅ OK"
                           : pct < 75 ? "⚠ Hälfte voll"
                           : pct < 90 ? "⚠ Fast voll — Kontext wird bald komprimiert"
                           : "🔴 Nahezu ausgeschöpft";
                int msgCount = Messages.Count(m => m.IsUser || m.IsAssistant);
                AddMessage(ChatMessage.Assistant(
                    $"**Kontext-Auslastung**\n" +
                    $"`[{bar}]` {pct}%\n" +
                    $"~{tokens:N0} / {max:N0} Tokens · {status}\n" +
                    $"Verlauf: {msgCount} Nachrichten · Max: {Settings.MaxHistoryMessages}"));
                return true;
            }

            case "quickreact":
            case "qr":
            {
                InputText = string.Empty;
                var sub    = arg?.Trim() ?? string.Empty;
                var qrParts = sub.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var verb   = qrParts.Length > 0 ? qrParts[0].ToLowerInvariant() : string.Empty;
                var rest   = qrParts.Length > 1 ? qrParts[1] : string.Empty;

                switch (verb)
                {
                    case "list":
                    {
                        var all = QuickReactions.GetAll();
                        if (all.Count == 0)
                        {
                            AddMessage(ChatMessage.Assistant("Keine eigenen Quick-Reactions vorhanden.\n" +
                                "Hinzufügen: `/quickreact add 😍 Dich lieben | Ich liebe dich so sehr ❤️`"));
                            break;
                        }
                        var sb = new System.Text.StringBuilder("**Eigene Quick-Reactions:**\n");
                        for (var i = 0; i < all.Count; i++)
                            sb.AppendLine($"• `{all[i].Label}` → _{all[i].Text}_");
                        sb.AppendLine($"\n_{all.Count} Einträge · Löschen: `/quickreact remove <label>`_");
                        AddMessage(ChatMessage.Assistant(sb.ToString()));
                        break;
                    }
                    case "add":
                    case "hinzufügen":
                    {
                        // Syntax: add <Label> | <Text>
                        var pipeIdx = rest.IndexOf('|');
                        if (pipeIdx < 0)
                        {
                            AddMessage(ChatMessage.Assistant(
                                "Syntax: `/quickreact add <Label> | <Text zum Senden>`\n" +
                                "Beispiel: `/quickreact add 😍 Liebes Kompliment | Du bist wunderschön! ❤️`"));
                            break;
                        }
                        var label = rest[..pipeIdx].Trim();
                        var text  = rest[(pipeIdx + 1)..].Trim();
                        if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(text))
                        {
                            AddMessage(ChatMessage.Assistant("Label und Text dürfen nicht leer sein."));
                            break;
                        }
                        QuickReactions.Add(label, text);
                        RefreshCustomReactions();
                        AddMessage(ChatMessage.Assistant($"✅ Quick-Reaction **{label}** gespeichert.\n" +
                            $"_Text: {(text.Length > 60 ? text[..57] + "…" : text)}_"));
                        break;
                    }
                    case "remove":
                    case "löschen":
                    case "delete":
                    {
                        if (string.IsNullOrWhiteSpace(rest))
                        {
                            AddMessage(ChatMessage.Assistant("Syntax: `/quickreact remove <label>`"));
                            break;
                        }
                        if (QuickReactions.Remove(rest))
                        {
                            RefreshCustomReactions();
                            AddMessage(ChatMessage.Assistant($"🗑️ Quick-Reaction **{rest}** gelöscht."));
                        }
                        else
                        {
                            AddMessage(ChatMessage.Assistant($"Keine Quick-Reaction mit Label «{rest}» gefunden."));
                        }
                        break;
                    }
                    case "clear":
                    case "alle":
                    {
                        var count = QuickReactions.Count;
                        QuickReactions.Clear();
                        RefreshCustomReactions();
                        AddMessage(ChatMessage.Assistant($"🗑️ {count} eigene Quick-Reaction(s) gelöscht."));
                        break;
                    }
                    default:
                        AddMessage(ChatMessage.Assistant(
                            "**Quick-Reactions verwalten:**\n" +
                            "• `/quickreact add <Label> | <Text>` – Neue Reaction hinzufügen\n" +
                            "• `/quickreact remove <Label>` – Reaction entfernen\n" +
                            "• `/quickreact list` – Alle eigenen Reactions anzeigen\n" +
                            "• `/quickreact clear` – Alle eigenen Reactions löschen\n\n" +
                            "_Deine eigenen Reactions erscheinen im Quick-Reactions Panel (⚡ Button)_"));
                        break;
                }
                return true;
            }

            default:
                return false;  // unknown → pass to AI
        }
    }

    // ── Chat export ───────────────────────────────────────────────────────────────
    // Exports chat as Markdown and copies any generated images to an adjacent subfolder
    // so the export is fully self-contained (images display correctly in any Markdown viewer).
    private void ExportChatToMarkdown(string? targetPath = null)
    {
        try
        {
            var dt         = DateTime.Now;
            var safeTitle  = $"{Settings.CompanionName} — Chat {dt:yyyy-MM-dd HH-mm}";
            var desktop    = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            var mdPath     = targetPath ?? System.IO.Path.Combine(desktop, safeTitle + ".md");
            var imgFolder  = System.IO.Path.ChangeExtension(mdPath, null) + "_images";

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"# {safeTitle}");
            sb.AppendLine($"Exportiert: {dt:dd.MM.yyyy HH:mm}");
            sb.AppendLine();

            int imgCounter = 0;
            bool imagesExist = false;

            foreach (var m in Messages)
            {
                if (m.IsToolCall) continue;
                if (m.IsImage)
                {
                    sb.AppendLine($"**🖼 Bild:** {m.ImagePrompt}");
                    if (!string.IsNullOrEmpty(m.ImagePath) && System.IO.File.Exists(m.ImagePath))
                    {
                        imgCounter++;
                        var ext     = System.IO.Path.GetExtension(m.ImagePath);
                        var imgName = $"image_{imgCounter:D3}{ext}";

                        // Lazy-create image subfolder on first image
                        if (!imagesExist)
                        {
                            System.IO.Directory.CreateDirectory(imgFolder);
                            imagesExist = true;
                        }
                        System.IO.File.Copy(m.ImagePath,
                            System.IO.Path.Combine(imgFolder, imgName), overwrite: true);

                        var relPath = System.IO.Path.Combine(safeTitle + "_images", imgName);
                        sb.AppendLine($"![{m.ImagePrompt}]({relPath.Replace('\\', '/')})");
                    }
                }
                else
                {
                    var role  = m.IsUser ? "**Du**" : $"**{Settings.CompanionName}**";
                    var stamp = m.Timestamp.ToString("HH:mm");
                    sb.AppendLine($"{role} _{stamp}_");
                    sb.AppendLine(m.Content);
                }
                sb.AppendLine();
            }

            System.IO.File.WriteAllText(mdPath, sb.ToString(), System.Text.Encoding.UTF8);

            var imgNote = imgCounter > 0 ? $" + {imgCounter} Bild(er) in `{safeTitle}_images/`" : "";
            AddMessage(ChatMessage.Assistant($"✅ Chat exportiert nach:\n`{mdPath}`{imgNote}"));
        }
        catch (Exception ex)
        {
            AddMessage(ChatMessage.Assistant($"⚠ Export fehlgeschlagen: {ex.Message}"));
        }
    }

    // ── Data backup ──────────────────────────────────────────────────────────────
    // Zips all persistent data files to the Desktop as a single self-contained backup.
    public async Task BackupDataAsync(bool silent = false)
    {
        ChatMessage? backupMsg = null;
        if (!silent)
        {
            backupMsg = ChatMessage.Assistant("⏳ Erstelle Datensicherung…", streaming: true);
            AddMessage(backupMsg);
        }
        try
        {
            var appData  = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "GustavosCompanion");
            var desktop  = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            var zipPath  = System.IO.Path.Combine(desktop,
                $"GustavosCompanion_Backup_{DateTime.Now:yyyyMMdd_HHmm}.zip");

            await Task.Run(() =>
            {
                // Collect files to back up
                var filesToAdd = new List<(string full, string entry)>();

                // Individual JSON data files
                foreach (var name in new[] { "memory.json", "teach_rules.json",
                                              "pose_library.json", "scenes.json",
                                              "history.json" })
                {
                    var p = System.IO.Path.Combine(appData, name);
                    if (System.IO.File.Exists(p))
                        filesToAdd.Add((p, name));
                }

                // SettingsService file (settings.json in AppData/Roaming/GustavosCompanion)
                var settingsPath = System.IO.Path.Combine(appData, "settings.json");
                if (System.IO.File.Exists(settingsPath))
                    filesToAdd.Add((settingsPath, "settings.json"));

                // Profile files
                var profilesDir = System.IO.Path.Combine(appData, "profiles");
                if (System.IO.Directory.Exists(profilesDir))
                    foreach (var pf in System.IO.Directory.GetFiles(profilesDir, "*.json"))
                        filesToAdd.Add((pf, "profiles/" + System.IO.Path.GetFileName(pf)));

                if (filesToAdd.Count == 0)
                {
                    if (backupMsg != null)
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            backupMsg.Content    = "⚠ Keine Daten zum Sichern gefunden.";
                            backupMsg.IsStreaming = false;
                        });
                    return;
                }

                using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
                foreach (var (full, entry) in filesToAdd)
                    zip.CreateEntryFromFile(full, entry, CompressionLevel.SmallestSize);
            });

            if (backupMsg != null)
            {
                backupMsg.Content    = $"✅ Sicherung erstellt:\n`{zipPath}`\n\nEnthält: Erinnerungen, Regeln, Posen, Szenen, Profile, Verlauf.";
                backupMsg.IsStreaming = false;
            }
        }
        catch (Exception ex)
        {
            if (backupMsg != null)
            {
                backupMsg.Content    = $"⚠ Sicherung fehlgeschlagen: {ex.Message}";
                backupMsg.IsStreaming = false;
            }
        }
    }

    // ── Voice-command shortcut detection ─────────────────────────────────────────
    // Maps recognized speech phrases to slash commands for hands-free control.
    private static string? DetectVoiceCommand(string lower)
    {
        // Background presets
        var bgPresets = new[] { "bedroom", "studio", "nature", "cyber", "beach", "hotel",
                                "forest", "red_light", "rooftop", "dungeon", "sakura", "office", "pool",
                                "night", "space", "gym", "onsen", "cafe", "kitchen", "living_room" };
        if (lower.Contains("hintergrund") || lower.Contains("background"))
        {
            foreach (var p in bgPresets)
                if (lower.Contains(p)) return $"/bg {p}";
            if (lower.Contains("schlafzimmer") || lower.Contains("zimmer")) return "/bg bedroom";
            if (lower.Contains("natur"))     return "/bg nature";
            if (lower.Contains("strand"))    return "/bg beach";
            if (lower.Contains("büro"))      return "/bg office";
        }

        // Outfit
        if (lower.Contains("outfit") || lower.Contains("kleidung") || lower.Contains("anzieh"))
        {
            if (lower.Contains("nackt") || lower.Contains("nude"))     return "/outfit nude";
            if (lower.Contains("bikini"))                               return "/outfit bikini";
            if (lower.Contains("oben ohne") || lower.Contains("topless")) return "/outfit topless";
            if (lower.Contains("unterwäsche") || lower.Contains("underwear")) return "/outfit underwear";
            if (lower.Contains("dessous") || lower.Contains("lingerie")) return "/outfit lingerie";
            if (lower.Contains("normal") || lower.Contains("angezogen")) return "/outfit clothed";
            if (lower.Contains("lässig") || lower.Contains("casual"))  return "/outfit casual";
        }

        // Pose / mood / random
        if ((lower.Contains("zufalls") && lower.Contains("pose")) ||
             lower.Contains("random pose") || lower.Contains("zufällige pose"))
            return "/random";

        if (lower.Contains("sei fröhlich") || lower.Contains("be happy"))         return "/mood happy";
        if (lower.Contains("sei traurig") || lower.Contains("be sad"))             return "/mood sad";
        if (lower.Contains("sei aufgeregt") || lower.Contains("be excited"))       return "/mood excited";
        if (lower.Contains("sei wütend") || lower.Contains("be angry"))            return "/mood angry";
        if (lower.Contains("sei überrascht") || lower.Contains("be surprised"))    return "/mood surprised";
        if (lower.Contains("denk nach") || lower.Contains("think about"))          return "/mood thinking";

        // Misc
        if (lower is "chat leeren" or "neues gespräch" or "clear chat"
              or "neu starten" or "restart chat" or "neues chat")                  return "/clear";
        if (lower.Contains("zusammenfassung") || lower.Contains("recap"))          return "/recap";
        if (lower is "neu generieren" or "nochmal" or "regenerate" or "andere antwort") return "/regen";
        if (lower is "kopieren" or "in zwischenablage" or "copy message")          return "/copy";
        if (lower.Contains("statistiken") || lower.Contains("show stats"))         return "/stats";
        if (lower.Contains("systemstatus") || lower.Contains("system status") ||
            lower.Contains("alles okay") || lower.Contains("connection check"))    return "/status";
        if (lower.Contains("selfie") || lower.Contains("mach ein foto") ||
            lower.Contains("take a picture"))                                       return "/selfie";
        if (lower.Contains("guten morgen") || lower.Contains("good morning"))      return "/morning";
        if (lower.Contains("guten abend") || lower.Contains("good evening"))       return "/evening";
        if (lower.Contains("bild beschreiben") || lower.Contains("describe image") ||
            lower.Contains("was siehst du"))                                        return "/describe";
        if (lower.Contains("random szenario") || lower.Contains("zufallsszenario") ||
            lower.Contains("überrasch mich"))                                       return "/scenario";
        if (lower.Contains("letztes bild hochskalieren") || lower.Contains("upscale image")) return "/upscale";
        if (lower.Contains("galerie öffnen") || lower.Contains("show gallery") ||
            lower.Contains("zeig galerie"))                                         return "/gallery";
        if (lower.Contains("quiz") || lower.Contains("quizfrage") ||
            lower.Contains("trivia"))                                               return "/quiz";
        if (lower.Contains("kompliment") || lower.Contains("schmeichel") ||
            lower.Contains("sag mir was nettes"))                                   return "/compliment";
        if (lower.Contains("affirmation") || lower.Contains("motivation für heute") ||
            lower.Contains("daily motivation"))                                     return "/affirmation";
        if (lower.Contains("liebesmeter") || lower.Contains("herzometer") ||
            lower.Contains("wie sehr liebst du mich"))                             return "/love";
        if (lower.Contains("glückskeks") || lower.Contains("orakel") ||
            lower.Contains("was sagt das orakel"))                                 return "/fortune";
        if (lower.Contains("schreib mir ein lied") || lower.Contains("schreib mir ein gedicht") ||
            lower.Contains("sing mir etwas"))                                       return "/song";
        if (lower.Contains("persönlichkeitsanalyse") || lower.Contains("wer bin ich") ||
            lower.Contains("beschreib meine persönlichkeit"))                      return "/persönlichkeit";
        if (lower.Contains("zufälliger tipp") || lower.Contains("zeig mir einen tipp") ||
            lower.Contains("was kann ich machen"))                                  return "/tip";
        if (lower.Contains("mood board") || lower.Contains("stimmungsbild") ||
            lower.Contains("generiere vier bilder"))                               return "/moodboard";
        if (lower.Contains("mein profil") || lower.Contains("unsere beziehung") ||
            lower.Contains("wie viele nachrichten"))                               return "/me";
        if (lower.Contains("erzähl mir einen traum") || lower.Contains("traum") && lower.Contains("erzähl")) return "/dream";
        if (lower.Contains("ich muss dir etwas sagen") || lower.Contains("ich vertraue dir") ||
            lower.Contains("geheimnis"))                                            return "/confide";
        if (lower.Contains("erzähl mir einen witz") || lower.Contains("mach mich zum lachen") ||
            lower.Contains("ich brauche einen witz"))                              return "/joke";
        if (lower.Contains("horoskop") || lower.Contains("was sagen die sterne"))  return "/horoscope";
        if (lower.Contains("schreib mir einen brief") || lower.Contains("liebesbrief"))  return "/letter";
        if (lower.Contains("kontext komprimieren") || lower.Contains("chat zusammenfassen")) return "/compress";
        if (lower.Contains("wahrheit oder pflicht") || lower.Contains("tod spielen")) return "/tod";
        if (lower.Contains("tagesaufgabe") || lower.Contains("gib mir eine aufgabe")) return "/challenge";
        if (lower.Contains("musikempfehlung") || lower.Contains("stell eine playlist zusammen")) return "/playlist";
        if (lower.Contains("schreib mir ein haiku"))                                  return "/haiku";
        if (lower.Contains("virtuelles date") || lower.Contains("geh auf ein date"))  return "/date";
        if (lower.Contains("tiefe weisheit") || lower.Contains("philosophische frage") || lower.Contains("sag mir eine weisheit")) return "/wisdom";
        if (lower.Contains("mach ein kunstbild") || lower.Contains("male mich") || lower.Contains("zeichne mich")) return "/painter";
        if (lower.Contains("mach einen sticker") || lower.Contains("chibi sticker"))  return "/sticker";
        if (lower.Contains("umarme mich") || lower.Contains("ich will eine umarmung")) return "/hug";
        if (lower.Contains("lass uns kuscheln") || lower.Contains("kuschelzeit"))      return "/cuddle";
        if (lower.Contains("tagtraum") || lower.Contains("wovon träumst du"))          return "/daydream";
        if (lower.Contains("was denkst du über") || lower.Contains("deine meinung zu")) return "/react";
        if (lower.Contains("necke mich") || lower.Contains("frotzle mich"))            return "/roast";
        if (lower.Contains("bild variieren") || lower.Contains("nochmal generieren"))  return "/variation";
        if (lower.Contains("lieber oder") || lower.Contains("würdest du lieber"))      return "/wyr";
        if (lower.Contains("sag mir einen fakt") || lower.Contains("interessanter fakt")) return "/fact";
        if (lower.Contains("countdown") || lower.Contains("wie lange noch bis"))       return "/countdown";
        if (lower.Contains("flirte mit mir") || lower.Contains("mach mich an"))        return "/flirt";
        if (lower.Contains("küss mich") || lower.Contains("gib mir einen kuss"))       return "/kiss";
        if (lower.Contains("geständnis") || lower.Contains("gesteh mir was"))          return "/confessions";
        if (lower.Contains("wort des tages") || lower.Contains("interessantes wort"))  return "/word";
        if (lower.Contains("poll") || lower.Contains("abstimmung"))                    return "/poll";
        if (lower.Contains("vier bilder") || lower.Contains("bildcollage"))            return "/collage";
        if (lower.Contains("sd einstellungen") || lower.Contains("bildkonfiguration")) return "/sd_info";
        if (lower.Contains("setze ein ziel") || lower.Contains("neues ziel"))          return "/goal";
        if (lower.Contains("übersetze") || lower.Contains("wie heißt das auf"))        return "/translate";
        if (lower.Contains("erkläre mir") || lower.Contains("was ist"))                return "/explain";
        if (lower.Contains("beziehungslevel") || lower.Contains("wie nah sind wir"))  return "/bond";
        if (lower.Contains("ich hab dich vermisst") || lower.Contains("vermisse dich")) return "/miss";
        if (lower.Contains("stell mir ein rätsel") || lower.Contains("rätselspiel"))   return "/riddle";
        if (lower.Contains("zeig unsere zeitlinie") || lower.Contains("verlauf"))      return "/timeline";
        if (lower.Contains("selfie serie") || lower.Contains("drei selfies"))           return "/selfie_series";
        if (lower.Contains("this or that") || lower.Contains("schnellentscheidung"))   return "/thisorthat";
        if (lower.Contains("finde einen reim") || lower.Contains("reimwörter"))        return "/rhyme";
        if (lower.Contains("schreib ein gedicht über mich") || lower.Contains("gedicht für mich")) return "/poem_about_me";
        if (lower.Contains("beschreib mich") || lower.Contains("wie siehst du mich"))  return "/describe_me";
        if (lower.Contains("ich möchte mich aussprechen") || lower.Contains("hör mir zu")) return "/vent";
        if (lower.Contains("guten morgen") && !lower.Contains("chat"))                 return "/goodmorning";
        if (lower.Contains("gute nacht") && !lower.Contains("chat"))                   return "/goodnight";
        if (lower.Contains("liebesgeschichte über uns") || lower.Contains("love story")) return "/love_story";
        if (lower.Contains("tagebucheintrag") || lower.Contains("geheimtagebuch"))      return "/secret_diary";
        if (lower.Contains("sag mir die zukunft") || lower.Contains("was wird passieren")) return "/predict";
        if (lower.Contains("lass uns wünschen") || lower.Contains("mach einen wunsch")) return "/wish";
        if (lower.Contains("emoji geschichte") || lower.Contains("erzähl mit emojis"))  return "/emoji_story";
        if (lower.Contains("plane meinen tag") || lower.Contains("tagesplan für mich")) return "/daily_schedule";
        if (lower.Contains("zeig alle befehle") || lower.Contains("befehlsliste"))      return "/commands";

        return null;
    }

    // ── Direct image generation (via /image slash command) ───────────────────
    private async Task GenerateImageDirectAsync(string raw, CancellationToken ct)
    {
        var spec       = ParseImageSpec(raw);
        var fullPrompt = BuildImageStylePrompt(spec.Prompt);
        var displayPmt = spec.Prompt.Length > 60 ? spec.Prompt[..57] + "…" : spec.Prompt;
        var loadMsg    = ChatMessage.Assistant($"🖼️ Generiere: \"{displayPmt}\" …", streaming: true);
        AddMessage(loadMsg);

        using var pollCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        // Live progress polling — updates the loading message every 800ms
        var pollTask = Task.Run(async () =>
        {
            await Task.Delay(1200, pollCts.Token); // give SD 1.2s to start before first poll
            while (!pollCts.Token.IsCancellationRequested)
            {
                var (prog, eta) = await _imageGen.GetProgressAsync(pollCts.Token);
                if (prog > 0.01)
                {
                    int filled = (int)Math.Round(prog * 12);
                    var bar    = new string('▓', filled) + new string('░', 12 - filled);
                    var pct    = (int)(prog * 100);
                    var etaTxt = eta > 0 ? $" · ~{eta:F0}s" : string.Empty;
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                        loadMsg.Content = $"🖼️ Generiere: \"{displayPmt}\"\n{bar} {pct}%{etaTxt}");
                }
                await Task.Delay(800, pollCts.Token);
            }
        }, pollCts.Token);

        try
        {
            var baseNeg   = Settings.ExplicitImagesEnabled ? Settings.ExplicitNegativePrompt : Settings.DefaultNegativePrompt;
            var negPrompt = spec.NegPrompt ?? baseNeg;
            var path = await _imageGen.GenerateAsync(
                fullPrompt, negPrompt,
                spec.Width   ?? Settings.ImageWidth,
                spec.Height  ?? Settings.ImageHeight,
                spec.Steps   ?? Settings.ImageSteps,
                spec.Cfg     ?? Settings.ImageCfgScale,
                Settings.ImageSamplerName,
                enableHires:   Settings.HiresEnabled,
                hiresScale:    Settings.HiresScale,
                hiresDenoise:  Settings.HiresDenoise,
                hiresUpscaler: Settings.HiresUpscaler,
                ct: ct);

            pollCts.Cancel();
            try { await pollTask.ConfigureAwait(false); } catch { } // suppress TaskCanceledException

            Messages.Remove(loadMsg);
            if (path != null)
                AddMessage(ChatMessage.Image(path, spec.Prompt));
            else
                AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht erreichbar."));
        }
        catch (Exception ex)
        {
            pollCts.Cancel();
            try { await pollTask.ConfigureAwait(false); } catch { }
            Messages.Remove(loadMsg);
            AddMessage(ChatMessage.Assistant($"⚠ {ex.Message}"));
        }
    }

    // ── Gallery helper: set a saved image as 3D background ───────────────────
    public async Task SetBackgroundImageAsync(string imagePath)
    {
        if (!File.Exists(imagePath)) return;
        BackgroundChangeRequested?.Invoke("image", imagePath);
        AddMessage(ChatMessage.Assistant($"🖼️ Hintergrundbild gesetzt: `{Path.GetFileName(imagePath)}`"));
        await Task.CompletedTask;
    }

    // ── Gallery helper: generate N variations of an existing prompt ───────────
    public async Task GenerateVariationsAsync(string originalPrompt, string sourcePath, int count = 4)
    {
        if (!Settings.StableDiffusionEnabled)
        {
            AddMessage(ChatMessage.Assistant("⚠ Stable Diffusion nicht aktiviert."));
            return;
        }
        var prompt = string.IsNullOrWhiteSpace(originalPrompt)
            ? Path.GetFileNameWithoutExtension(sourcePath)
            : originalPrompt;

        AddMessage(ChatMessage.Assistant($"🔁 Generiere **{count}** Variationen von: \"{(prompt.Length > 60 ? prompt[..57] + "…" : prompt)}\""));
        for (int i = 0; i < count; i++)
            _ = GenerateImageDirectAsync(prompt, CancellationToken.None);
        await Task.CompletedTask;
    }

    // ── Delete a single message ───────────────────────────────────────────────

    [RelayCommand]
    public void DeleteMessage(ChatMessage msg)
    {
        if (Messages.Remove(msg))
            _chatHistory.Save(Messages);
    }

    // ── Edit a user message — restores it to the input box and removes it + all subsequent messages ──

    [RelayCommand]
    public void EditUserMessage(ChatMessage msg)
    {
        if (!msg.IsUser || IsGenerating) return;

        int idx = -1;
        for (int i = 0; i < Messages.Count; i++)
            if (Messages[i] == msg) { idx = i; break; }
        if (idx < 0) return;

        // Put original text back in input
        InputText = msg.Content;

        // Remove the message and everything that came after (AI reply, images, etc.)
        while (Messages.Count > idx)
            Messages.RemoveAt(Messages.Count - 1);

        // Trim agent history to remove this user message and everything after
        while (_agentHistory.Count > 0)
        {
            var role = _agentHistory[^1]["role"]?.GetValue<string>();
            _agentHistory.RemoveAt(_agentHistory.Count - 1);
            if (role == "user") break;
        }

        _chatHistory.Save(Messages);
    }

    // ── Message add helper (injects commands + day separator) ─────────────────

    private void AddMessage(ChatMessage msg)
    {
        if (Messages.Count > 0 && Messages[^1].Timestamp.Date != msg.Timestamp.Date)
        {
            msg.ShowDaySeparator = true;
            msg.DayLabel = GetDayLabel(msg.Timestamp);
        }
        if (msg.IsAssistant) msg.RegenerateCommand = RegenerateResponseCommand;
        if (msg.IsUser)      msg.EditCommand       = EditUserMessageCommand;
        msg.DeleteCommand = DeleteMessageCommand;
        if (msg.IsAssistant || msg.IsUser)
        {
            var capturedMsg = msg;
            msg.SpeakCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() =>
            {
                var text = capturedMsg.Content;
                if (Settings.VoiceEnabled && Settings.UsePiperTts && _piperTts.IsAvailable)
                    _ = _piperTts.SpeakAsync(text);
                else if (Settings.VoiceEnabled && Settings.UseEdgeTts)
                    _ = _edgeTts.SpeakAsync(text);
                else
                    _voiceSvc.Speak(text);
            });
        }
        if (msg.IsAssistant)
        {
            var capturedContent = msg;
            msg.PinAsNoteCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() =>
            {
                var text = capturedContent.Content;
                if (string.IsNullOrWhiteSpace(text)) return;
                // Trim to 200 chars to keep notes concise
                var note = text.Length > 200 ? text[..197] + "…" : text;
                Notes.Add(note);
                AddMessage(ChatMessage.Assistant($"📌 Gemerkt: \"{(note.Length > 60 ? note[..57] + "…" : note)}\""));
            });

            // Reaction buttons — each emoji button passes (msg, emoji) to ReactToMessageCommand
            var capturedMsg2 = msg;
            msg.ReactCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<string>(emoji =>
            {
                if (emoji != null)
                    ReactToMessageCommand.Execute((capturedMsg2, emoji));
            });
        }
        if (msg.IsImage && !string.IsNullOrEmpty(msg.ImagePath))
        {
            var capturedPath = msg.ImagePath;
            msg.SetAsBgCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(
                () => ChangeBackground("image", capturedPath));
            var capturedImgMsg = msg;
            msg.ReactCommand = new CommunityToolkit.Mvvm.Input.RelayCommand<string>(emoji =>
            {
                if (emoji != null)
                    ReactToMessageCommand.Execute((capturedImgMsg, emoji));
            });
            ImageGenerated?.Invoke();
        }
        Messages.Add(msg);
    }

    private static string GetDayLabel(DateTime dt)
    {
        if (dt.Date == DateTime.Today)               return "Heute";
        if (dt.Date == DateTime.Today.AddDays(-1))   return "Gestern";
        return dt.ToString("dd. MMMM", new System.Globalization.CultureInfo("de-DE"));
    }

    /// Called by ChatView when the user pastes an image from clipboard (Ctrl+V).
    /// Adds the image as a chat message and auto-triggers vision describe.
    public void AddPastedImageAndDescribe(string imagePath)
    {
        AddMessage(ChatMessage.Image(imagePath, "📋 Clipboard-Bild"));
        // Inject /describe so the vision model describes it immediately
        InputText = "/describe Beschreibe dieses Bild auf Deutsch.";
        SendCommand.Execute(null);
    }

    /// <summary>Analyze avatar reference images locally, then pass the visual observations to the avatar agent.</summary>
    public async Task SendAvatarStudioPromptAsync(string prompt, IReadOnlyList<string> imagePaths)
    {
        var usableImages = imagePaths.Where(path => System.IO.File.Exists(path)).Take(8).ToArray();
        var observations = new List<string>();
        if (usableImages.Length > 0)
        {
            var candidates = new[] { "minicpm-v", "llava", "bakllava", "moondream", "llama3.2-vision", "granite3.2-vision" };
            var models = await _ollama.GetModelsAsync();
            string? visionModel = candidates.Select(candidate => models.FirstOrDefault(model => model.Contains(candidate, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(model => model != null);
            if (visionModel == null && models.Contains(Settings.ModelName) && candidates.Any(candidate => Settings.ModelName.Contains(candidate, StringComparison.OrdinalIgnoreCase)))
                visionModel = Settings.ModelName;
            if (visionModel == null)
            {
                AddMessage(ChatMessage.Assistant("Für Referenzbilder wird ein lokales Vision-Modell benötigt. Installiere zum Beispiel minicpm-v oder llava."));
                return;
            }

            for (var index = 0; index < usableImages.Length; index++)
            {
                var path = usableImages[index];
                AddMessage(ChatMessage.Image(path, $"Avatar-Referenz {index + 1}"));
                var question = usableImages.Length == 1
                    ? "Analysiere als Avatar-Referenz: sichtbare Frisur, Farben, Gesichtszüge, Körperproportionen, Kleidung und Haltung. Trenne sichtbare Fakten von unsicheren Schätzungen. Antworte kompakt und konkret auf Deutsch."
                    : $"Dies ist Bewegungs-Referenzbild {index + 1} von {usableImages.Length} in zeitlicher Reihenfolge. Beschreibe die sichtbare Pose, Ausrichtung von Rumpf, Kopf, Armen und Beinen so konkret, dass daraus ein Humanoid-Bewegungs-Keyframe abgeleitet werden kann. Nenne Unsicherheiten. Antworte kompakt auf Deutsch.";
                var description = new System.Text.StringBuilder();
                await foreach (var token in _ollama.StreamDescribeImageAsync(path, question, Settings, visionModel))
                {
                    description.Append(token);
                    if (description.Length > 5000) break;
                }
                observations.Add($"Referenz {index + 1} ({System.IO.Path.GetFileName(path)}): {description.ToString().Trim()}");
            }
        }

        InputText = "Bearbeite meinen aktiven Companion nach dieser Beschreibung. Nutze zuerst get_avatar_capabilities und ändere alle passenden unterstützten Details. Wenn ich eine Bewegung nachmachen oder lernen lassen will, leite aus den geordneten Referenzen mehrere zeitliche Keyframes ab, speichere sie mit learn_motion und spiele sie ab.\n\n" +
            prompt + (observations.Count > 0 ? "\n\nVision-Auswertung der Referenzbilder:\n" + string.Join("\n", observations) : "");
        await SendAsync();
    }

    // ── Regenerate last response (with swipe support) ─────────────────────────
    // Stores the current response as a swipe alternative, then generates a fresh one.
    // The user can browse alternatives via the swipe buttons without losing any response.

    // ── Character Card V2 Import ──────────────────────────────────────────────

    [RelayCommand]
    private async Task ImportCharacterCardAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title  = "Character Card importieren (PNG oder JSON)",
            Filter = "Character Cards|*.png;*.json|PNG Karten|*.png|JSON Karten|*.json",
        };
        if (dlg.ShowDialog() != true) return;

        await Task.Run(() =>
        {
            CharacterCard? card = dlg.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? CharacterCardService.LoadFromJson(dlg.FileName)
                : CharacterCardService.LoadFromPng(dlg.FileName);

            if (card == null)
            {
                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                    AddMessage(ChatMessage.Assistant("⚠ Kein gültiger Character Card V2 gefunden in der Datei.")));
                return;
            }

            var summary = CharacterCardService.ApplyToSettings(card, Settings, Lorebook);
            _settingsSvc.Save(Settings);

            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                if (!string.IsNullOrWhiteSpace(card.FirstMessage))
                {
                    Messages.Clear();
                    AddMessage(ChatMessage.Assistant(card.FirstMessage));
                }
                AddMessage(ChatMessage.Assistant($"✓ Character Card geladen: {card.Name}\n{summary}"));
                OnPropertyChanged(nameof(Settings));
            });
        });
    }

    // ── Document RAG Import ───────────────────────────────────────────────────

    [RelayCommand]
    private async Task ImportDocumentAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title      = "Dokument für Wissens-RAG importieren",
            Filter     = "Unterstützte Dateien|*.txt;*.md;*.csv;*.log;*.json;*.xml;*.yaml;*.yml;*.pdf" +
                         "|Text-Dateien|*.txt;*.md;*.log|CSV|*.csv|PDF|*.pdf|Alle Dateien|*.*",
            Multiselect = true,
        };
        if (dlg.ShowDialog() != true) return;

        var progressMsg = ChatMessage.Assistant("📄 Dokument-Import läuft…");
        AddMessage(progressMsg);

        Rag.Progress += msg =>
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
                progressMsg.Content = msg);

        int total = 0;
        foreach (var file in dlg.FileNames)
        {
            var count = await Rag.ImportDocumentAsync(file);
            total += count;
        }

        Rag.Progress -= null;
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
            progressMsg.Content =
                $"✓ RAG-Import abgeschlossen: {dlg.FileNames.Length} Datei(en), {total} Chunks indexiert.\n" +
                $"Gesamte Wissensbasis: {Rag.ChunkCount} Chunks. Yuki kann jetzt aus diesen Dokumenten zitieren!");
    }

    [RelayCommand(CanExecute = nameof(CanRegenerateResponse))]
    private async Task RegenerateResponseAsync()
    {
        // Find the last assistant message to save as swipe alternative
        ChatMessage? lastAssistant = null;
        int lastAssistantIdx = -1;
        int lastUserIdx = -1;

        for (int i = Messages.Count - 1; i >= 0; i--)
        {
            if (lastAssistant == null && Messages[i].IsAssistant)
            {
                lastAssistant    = Messages[i];
                lastAssistantIdx = i;
            }
            if (Messages[i].IsUser) { lastUserIdx = i; break; }
        }

        if (lastUserIdx < 0) return;
        var userText = Messages[lastUserIdx].Content;

        // Save current assistant response as a swipe alternative before regenerating
        if (lastAssistant != null && !string.IsNullOrWhiteSpace(lastAssistant.Content))
        {
            // Store as swipe so user can go back to it
            if (!lastAssistant.Swipes.Contains(lastAssistant.Content))
                lastAssistant.AddSwipe(lastAssistant.Content);
        }

        // Remove the user message and everything after it (standard regenerate path)
        while (Messages.Count > lastUserIdx)
            Messages.RemoveAt(Messages.Count - 1);

        // Trim agent history back past the last user message
        while (_agentHistory.Count > 0)
        {
            var role = _agentHistory[^1]["role"]?.GetValue<string>();
            _agentHistory.RemoveAt(_agentHistory.Count - 1);
            if (role == "user") break;
        }

        // Re-send — the new assistant message will have the old swipes transferred
        InputText = userText;
        await SendAsync();

        // After generation: transfer swipes from the old message to the new one
        if (lastAssistant != null && lastAssistant.Swipes.Count > 0)
        {
            var newAssistant = Messages.LastOrDefault(m => m.IsAssistant);
            if (newAssistant != null && newAssistant != lastAssistant)
                foreach (var s in lastAssistant.Swipes)
                    newAssistant.AddSwipe(s);
        }
    }

    private bool CanRegenerateResponse() =>
        !IsGenerating && Messages.Any(m => m.IsUser);

    /// Reconstructs _agentHistory from the current Messages collection.
    /// Loses tool-call detail (not persisted in chat snapshots) but restores
    /// the user/assistant conversation context so agent mode has session memory.
    private void RebuildAgentHistoryFromMessages()
    {
        _agentHistory.Clear();
        foreach (var m in Messages
            .Where(m => (m.IsUser || m.IsAssistant)
                     && !m.IsError
                     && !m.IsStreaming
                     && !string.IsNullOrWhiteSpace(m.Content))
            .TakeLast(Settings.MaxHistoryMessages))
        {
            _agentHistory.Add(new JsonObject
            {
                ["role"]    = m.Role,
                ["content"] = m.Content
            });
        }
    }

    [RelayCommand]
    public void CancelGeneration() => _streamCts?.Cancel();

    [RelayCommand]
    public void ToggleMicrophone()
    {
        if (!_mic.IsAvailable)
        {
            StatusText = "⚠ Mikrofon nicht verfügbar";
            return;
        }
        if (_mic.IsListening)
            _mic.Stop();
        else
            _mic.Start();
    }

    [RelayCommand]
    public void ClearChat()
    {
        _chatHistory.Delete();
        Messages.Clear();
        _agentHistory.Clear();
        CompanionEmotion = EmotionState.Idle;
        Db.EndSession();
        StatusText = $"Bereit · {Settings.ModelName}";
    }

    // Loads a past session from the DB as read-only history in the current chat view.
    public void LoadSessionFromDb(int sessionId)
    {
        var records = Db.GetCurrentUserSession(sessionId);
        if (records.Count == 0) return;

        _chatHistory.Delete();
        Messages.Clear();
        _agentHistory.Clear();

        foreach (var rec in records)
        {
            if (rec.Role != "user" && rec.Role != "assistant") continue;

            DateTime ts = DateTime.TryParse(rec.Timestamp, null,
                System.Globalization.DateTimeStyles.RoundtripKind, out var dt)
                ? dt.ToLocalTime()
                : DateTime.Now;

            var msg = rec.Role == "user"
                ? ChatMessage.User(rec.Content)
                : ChatMessage.Assistant(StripCommandMarkers(rec.Content));

            msg.Timestamp = ts;
            AddMessage(msg);

            // Rebuild agent history for continuity if user continues chatting
            _agentHistory.Add(new System.Text.Json.Nodes.JsonObject
            {
                ["role"]    = rec.Role,
                ["content"] = rec.Content
            });
        }

        // Trim to max history
        while (_agentHistory.Count > Settings.MaxHistoryMessages * 2)
            _agentHistory.RemoveAt(0);
    }

    [RelayCommand]
    public void ExportChat()
    {
        if (Messages.Count == 0) return;
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title            = "Konversation exportieren",
                Filter           = "Markdown|*.md|Textdatei|*.txt",
                FileName         = $"chat_{DateTime.Now:yyyyMMdd_HHmm}.md",
                DefaultExt       = ".md",
            };
            if (dlg.ShowDialog() != true) return;

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"# GustavosCompanion Chat — {DateTime.Now:dd.MM.yyyy HH:mm}");
            sb.AppendLine();

            foreach (var m in Messages.Where(m => m.IsUser || m.IsAssistant))
            {
                string speaker = m.IsUser ? "**Du**" : $"**{Settings.CompanionName}**";
                sb.AppendLine($"### {speaker}  {m.Timestamp:HH:mm}");
                sb.AppendLine(m.Content.Trim());
                sb.AppendLine();
            }

            System.IO.File.WriteAllText(dlg.FileName, sb.ToString(), System.Text.Encoding.UTF8);
            StatusText = "✅ Chat exportiert";
            _ = Task.Delay(2000).ContinueWith(_ =>
                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    StatusText = $"Bereit · {Settings.ModelName}"),
                TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            StatusText = $"Export fehlgeschlagen: {ex.Message}";
        }
    }

    [RelayCommand]
    public void ClearMemory()
    {
        Memory.Clear();
        StatusText = "Gedächtnis geleert.";
        _ = Task.Delay(2000).ContinueWith(_ =>
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                StatusText = IsConnected ? $"Bereit · {Settings.ModelName}" : "Ollama nicht erreichbar"),
            TaskScheduler.Default);
    }

    // ── License status ────────────────────────────────────────────────────────
    [ObservableProperty] private string _licenseStatus = "Unbekannt";
    [ObservableProperty] private bool   _licenseValid;

    [RelayCommand]
    public async Task RevalidateLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(Settings.LicenseKey)) { LicenseStatus = "Kein Key gespeichert."; return; }
        LicenseStatus = "Validiere…";
        var svc    = new Services.License.CompanionLicenseService();
        var result = await svc.ValidateAsync(Settings.LicenseKey, Settings.LicenseToken);
        LicenseValid  = result.IsValid;
        if (result.IsValid)
        {
            if (!string.IsNullOrEmpty(result.Token)) Settings.LicenseToken = result.Token;
            var tier = result.Tier switch
            {
                Services.License.LicenseTier.Pro   => "Pro",
                Services.License.LicenseTier.Basic => "Basic",
                _                                   => "Unbekannt"
            };
            LicenseStatus = $"✅ Gültig · {result.Username} · {tier}"
                + (result.ExpiresAt.HasValue ? $" · bis {result.ExpiresAt:dd.MM.yyyy}" : " · Dauerlizenz");
        }
        else
        {
            LicenseStatus = $"❌ {result.ErrorMessage ?? "Ungültig"}";
        }
    }

    [RelayCommand]
    public void ToggleSettings()
    {
        ShowSettings        = !ShowSettings;
        ShowCharacterEditor = false;
    }

    [RelayCommand]
    public void OpenCharacterEditor()
    {
        ShowCharacterEditor = true;
        ShowSettings        = false;
    }

    [RelayCommand]
    public void CloseCharacterEditor() => ShowCharacterEditor = false;

    [RelayCommand]
    public void OpenAdmin()
    {
        var admin = new Views.AdminWindow(Db);
        admin.Show();
    }

    // Called from Companion3D when Unity is ready — restores persisted scene
    public void RestoreScene()
    {
        var morphs = GetOutfitMorphs(CurrentOutfitState) ?? "{}";
        SceneRestoreRequested?.Invoke(CurrentOutfitState, CurrentBackground, morphs);
    }

    // ── Scene Snapshots ───────────────────────────────────────────────────────

    public ObservableCollection<Models.SceneSnapshot> SceneSnapshotList { get; } = [];

    private void RefreshSnapshotList()
    {
        SceneSnapshotList.Clear();
        foreach (var s in Snapshots.Snapshots)
            SceneSnapshotList.Add(s);
    }

    [ObservableProperty] private string _newSnapshotName = string.Empty;

    [RelayCommand]
    public void SaveSceneSnapshot()
    {
        var name = NewSnapshotName.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;

        var morphs = new Dictionary<string, float>();
        var morphsJson = GetOutfitMorphs(CurrentOutfitState);
        if (morphsJson != null)
        {
            try
            {
                var parsed = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, float>>(morphsJson);
                if (parsed != null) morphs = parsed;
            }
            catch { }
        }

        var snapshot = new Models.SceneSnapshot
        {
            Name        = name,
            OutfitState = CurrentOutfitState,
            Background  = CurrentBackground,
            BgType      = "preset",
            Morphs      = morphs,
            SavedAt     = DateTime.UtcNow
        };

        Snapshots.Save(snapshot);
        RefreshSnapshotList();
        NewSnapshotName = string.Empty;
        StatusText = $"✅ Szene \"{name}\" gespeichert";
        _ = Task.Delay(2000).ContinueWith(_ =>
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                StatusText = IsConnected ? $"Bereit · {Settings.ModelName}" : "Ollama nicht erreichbar"),
            TaskScheduler.Default);
    }

    [RelayCommand]
    public void RestoreSceneSnapshot(Models.SceneSnapshot snapshot)
    {
        var morphsJson = snapshot.Morphs.Count > 0
            ? System.Text.Json.JsonSerializer.Serialize(snapshot.Morphs)
            : "{}";

        OutfitChangeRequested?.Invoke(snapshot.OutfitState);
        BackgroundChangeRequested?.Invoke(snapshot.BgType, snapshot.Background);
        if (snapshot.Morphs.Count > 0)
            AppearanceChangeRequested?.Invoke(morphsJson, "{}");

        CurrentOutfitState       = snapshot.OutfitState;
        CurrentBackground        = snapshot.Background;
        Settings.LastOutfitState = snapshot.OutfitState;
        Settings.LastBackground  = snapshot.Background;
        _settingsSvc.Save(Settings);

        StatusText = $"✅ Szene \"{snapshot.Name}\" geladen";
        _ = Task.Delay(2000).ContinueWith(_ =>
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                StatusText = IsConnected ? $"Bereit · {Settings.ModelName}" : "Ollama nicht erreichbar"),
            TaskScheduler.Default);
    }

    [RelayCommand]
    public void DeleteSceneSnapshot(Models.SceneSnapshot snapshot)
    {
        Snapshots.Delete(snapshot.Name);
        RefreshSnapshotList();
    }

    // Called from SettingsView background preset buttons
    public void ChangeBackground(string type, string value)
    {
        BackgroundChangeRequested?.Invoke(type, value);
        if (type == "preset")
        {
            CurrentBackground       = value.ToLowerInvariant();
            Settings.LastBackground = CurrentBackground;
            _settingsSvc.Save(Settings);
        }
    }

    public async Task<string> TestSdConnectionAsync()
    {
        _imageGen.Configure(Settings.StableDiffusionHost);
        bool available = await _imageGen.IsAvailableAsync();
        return available
            ? $"✅ SD erreichbar unter {Settings.StableDiffusionHost}"
            : $"❌ SD nicht erreichbar — ist AUTOMATIC1111 gestartet?";
    }

    public Task<List<string>> GetAvailableModelsAsync(CancellationToken ct = default) =>
        _ollama.GetModelsAsync(ct);

    [RelayCommand]
    public void SaveSettings()
    {
        _settingsSvc.Save(Settings);
        ApplySettings();
        ShowSettings = false;
        // CompanionSettings is a POCO — sub-property bindings (Settings.VrmPath etc.)
        // don't auto-update. Re-notify so WPF refreshes all Settings.* bindings.
        OnPropertyChanged(nameof(Settings));
        _ = CheckConnectionAsync();
    }

    partial void OnIsConnectedChanged(bool value)  => SendCommand.NotifyCanExecuteChanged();
    partial void OnIsGeneratingChanged(bool value) => SendCommand.NotifyCanExecuteChanged();

    // Auto-save settings when the panel closes (so users don't lose changes if they forget to click Save)
    partial void OnShowSettingsChanged(bool value)
    {
        if (!value) // settings panel just closed
        {
            _settingsSvc.Save(Settings);
            ApplySettings();
            OnPropertyChanged(nameof(Settings));
        }
    }

    public void Dispose()
    {
        _reconnectTimer?.Stop();
        _reconnectTimer?.Dispose();
        _idleAnimTimer?.Stop();
        _idleAnimTimer?.Dispose();
        _idleChatTimer?.Stop();
        _idleChatTimer?.Dispose();
        _streamCts?.Cancel();
        _streamCts?.Dispose();
        _mic.Dispose();
        _whisper.Dispose();
        _edgeTts.Dispose();
        _piperTts.Dispose();
        _voiceSvc.Dispose();
        _imageGen.Dispose();
        _ollama.Dispose();
        // Persist relationship and chat history on exit so no data is lost
        Relationship.Save();
        _settingsSvc.Save(Settings);
        _chatHistory.Save(Messages);
        Memory.Save();
        Db.Dispose();
        Brain?.Dispose();
        Rag?.Dispose();
    }
}
