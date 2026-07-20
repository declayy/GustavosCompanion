using GustavosCompanion.App.Models;
using GustavosCompanion.App.ViewModels;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace GustavosCompanion.App.Views;

public partial class ChatView : UserControl
{
    private MainViewModel? _vm;
    private bool _scrollPending;

    public ChatView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
    {
        if (_vm != null) _vm.MessageTokenReceived -= OnTokenReceived;

        _vm = e.NewValue as MainViewModel;
        if (_vm != null)
        {
            _vm.MessageTokenReceived += OnTokenReceived;
            _vm.Messages.CollectionChanged += (_, _) => RequestScroll();
            _vm.PropertyChanged += (_, pe) =>
            {
                if (pe.PropertyName == nameof(MainViewModel.IsCreationMode))
                    CompanionCol.Width = _vm.IsCreationMode
                        ? new System.Windows.GridLength(1, System.Windows.GridUnitType.Star)
                        : new System.Windows.GridLength(300);
                if (pe.PropertyName == nameof(MainViewModel.ShowSearch) && _vm.ShowSearch)
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,
                        () => SearchBox.Focus());
            };
        }
    }

    private void OnTokenReceived(ChatMessage _) => RequestScroll();

    // Coalesce rapid scroll requests into one per render frame
    private void RequestScroll()
    {
        if (_scrollPending) return;
        _scrollPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _scrollPending = false;
            MessagesScroll.ScrollToBottom();
        });
    }

    private void InputBox_KeyDown(object sender, KeyEventArgs e)
    {
        // Ctrl+V with image in clipboard → paste image into chat for vision analysis
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control
            && System.Windows.Clipboard.ContainsImage())
        {
            e.Handled = true;
            PasteImageFromClipboard();
            return;
        }
        // Ctrl+F opens search
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _vm?.ToggleSearchCommand.Execute(null);
            e.Handled = true;
            return;
        }
        // Ctrl+L — clear input box
        if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (_vm != null) _vm.InputText = string.Empty;
            e.Handled = true;
            return;
        }
        // Ctrl+Shift+C — clear chat history
        if (e.Key == Key.C && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            _vm?.ClearChatCommand.Execute(null);
            e.Handled = true;
            return;
        }
        // Ctrl+Shift+I — quick image prompt
        if (e.Key == Key.I && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (_vm != null) _vm.InputText = "/image ";
            if (sender is System.Windows.Controls.TextBox tb2)
                tb2.CaretIndex = tb2.Text.Length;
            e.Handled = true;
            return;
        }
        // Ctrl+D — describe last image with vision AI
        if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (_vm != null)
            {
                _vm.InputText = "/describe";
                _vm.SendCommand.Execute(null);
            }
            e.Handled = true;
            return;
        }
        // Ctrl+R — regenerate last AI response
        if (e.Key == Key.R && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (_vm != null)
            {
                _vm.InputText = "/regen";
                _vm.SendCommand.Execute(null);
            }
            e.Handled = true;
            return;
        }
        // Ctrl+Shift+X — copy last AI message to clipboard
        if (e.Key == Key.X && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            if (_vm != null)
            {
                _vm.InputText = "/copy";
                _vm.SendCommand.Execute(null);
            }
            e.Handled = true;
            return;
        }
        // Enter sends; Shift+Enter inserts a newline (AcceptsReturn handles it when e.Handled stays false)
        if (e.Key == Key.Return && Keyboard.Modifiers != ModifierKeys.Shift)
        {
            e.Handled = true;
            _vm?.SendCommand.Execute(null);
            return;
        }
        // Tab / Escape while autocomplete popup is open
        if (CommandPopup.IsOpen)
        {
            if (e.Key == Key.Tab || e.Key == Key.Return)
            {
                AcceptSelectedCommand();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Escape)
            {
                CommandPopup.IsOpen = false;
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Down)
            {
                if (CommandList.SelectedIndex < CommandList.Items.Count - 1)
                    CommandList.SelectedIndex++;
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Up)
            {
                if (CommandList.SelectedIndex > 0)
                    CommandList.SelectedIndex--;
                e.Handled = true;
                return;
            }
        }

        // Up/Down arrow: navigate input history (only when caret is on first/last line)
        if (_vm != null && e.Key is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (sender is not System.Windows.Controls.TextBox tb) return;
            // Only intercept when caret is on the first line (Up) or last line (Down)
            var line = tb.GetLineIndexFromCharacterIndex(tb.CaretIndex);
            if (e.Key == Key.Up && line != 0) return;
            if (e.Key == Key.Down && line != tb.LineCount - 1) return;

            var recalled = _vm.NavigateInputHistory(e.Key == Key.Up ? -1 : 1);
            if (recalled != null)
            {
                _vm.InputText = recalled;
                Dispatcher.BeginInvoke(() => { tb.CaretIndex = tb.Text.Length; });
                e.Handled = true;
            }
        }
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            _vm?.CloseSearchCommand.Execute(null);
    }

    private void MessagesScroll_ScrollChanged(object sender, System.Windows.Controls.ScrollChangedEventArgs e)
    {
        // Show button when scrolled more than 150px from the bottom
        var atBottom = MessagesScroll.ScrollableHeight - MessagesScroll.VerticalOffset < 150;
        ScrollToBottomBtn.Visibility = atBottom ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    }

    private void ScrollToBottom_Click(object sender, System.Windows.RoutedEventArgs e) =>
        MessagesScroll.ScrollToBottom();

    private void QuickStart_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (_vm == null) return;
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string text)
        {
            _vm.InputText = text;
            _vm.SendCommand.Execute(null);
        }
    }

    private async void CopyCode_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string code) return;
        System.Windows.Clipboard.SetText(code);

        if (btn.Content is TextBlock tb)
        {
            var prev = tb.Text;
            tb.Text = "✓";
            await Task.Delay(1200);
            if (btn.IsLoaded) tb.Text = prev;
        }
    }

    // ── Slash command autocomplete ────────────────────────────────────────────

    private static readonly (string cmd, string hint)[] _allCommands =
    [
        ("/help",        "Alle Befehle anzeigen"),
        ("/image",       "Bild generieren: /image <prompt>"),
        ("/imgvar",      "Bildvariationen: /imgvar [n] <prompt>"),
        ("/imagegrid",   "N Bilder parallel: /imagegrid [2-9] <prompt>"),
        ("/img2img",     "Img2Img Variation: /img2img [denoise=0.65] <prompt>"),
        ("/hires",       "Hi-Res Fix ein/aus / konfigurieren"),
        ("/sd",          "Stable Diffusion Steuerung: /sd models | /sd model <name>"),
        ("/bg",          "Hintergrund: /bg bedroom|studio|cyber|…"),
        ("/outfit",      "Outfit: /outfit nude|clothed|bikini|lingerie|…"),
        ("/pose",        "Pose: /pose wave|dance|hip_sway|…"),
        ("/mood",        "Stimmung: /mood happy|sad|excited|…"),
        ("/emotion",     "Emotion direkt: /emotion happy|excited|…"),
        ("/scene",       "Szenen: /scene list|save|load|delete"),
        ("/profile",     "Profile: /profile list|save|load|delete <name>"),
        ("/model",       "Ollama-Modell: /model [name] oder /model list"),
        ("/voice",       "Sprachausgabe ein/aus"),
        ("/speak",       "Vorlesen: /speak <text> | /speak stop"),
        ("/note",        "Notizen: /note <text> | /note list | /note delete"),
        ("/teach",       "Regeln: /teach <regel> | /teach list"),
        ("/unteach",     "Regel löschen: /unteach <teiltext>"),
        ("/memory",      "Erinnerungen anzeigen"),
        ("/forget",      "Erinnerung löschen: /forget <text>"),
        ("/clear_memory","Alle Erinnerungen löschen"),
        ("/thinking",    "<think>-Blöcke ein/aus"),
        ("/context",     "Kontext-Auslastung anzeigen"),
        ("/history",     "Letzte N Nachrichten: /history [n]"),
        ("/clear",       "Chatverlauf löschen"),
        ("/export",      "Chat exportieren (Markdown)"),
        ("/backup",      "Datensicherung als ZIP erstellen"),
        ("/ping",        "Verbindungstest Ollama + SD"),
        ("/stats",       "Statistiken anzeigen"),
        ("/workspace",   "Agent-Workspace setzen: /workspace <pfad>"),
        ("/agent",       "Coding-Modus ein/aus"),
        ("/name",        "Companion-Name ändern: /name <name>"),
        ("/temp",        "Temperatur: /temp 0.85"),
        ("/imgstyle",    "Bild-Stil-Prefix setzen"),
        ("/roleplay",    "Roleplay starten: /roleplay [setting]"),
        ("/rp",          "Roleplay starten (kurz): /rp [setting]"),
        ("/story",       "Story speichern/laden: /story save|list|delete <name>"),
        ("/gallery",     "Galerie öffnen"),
        ("/settings",    "Einstellungen öffnen"),
        ("/quickreact",  "Quick-Reactions: /quickreact add <Label> | <Text>  list  remove  clear"),
        ("/qr",          "Quick-Reaction (kurz): /qr add <Label> | <Text>"),
        ("/selfie",      "Selfie generieren: aktuelles Outfit + Hintergrund"),
        ("/portrait",    "HD-Portrait generieren: /portrait [prompt] — hohe Qualität mit Hi-Res Fix"),
        ("/wallpaper",   "Letztes Bild als Desktop-Hintergrund setzen"),
        ("/weather",     "Wetter: /weather <Stadt>  z.B. /weather Berlin"),
        ("/sdpreset",    "Bild-Stil-Preset: /sdpreset anime|photorealistic|artistic|explicit|fast"),
        ("/wakeword",    "Wake-Word ein/aus: «Hey [Name]» startet Spracheingabe"),
        ("/customize",   "Companion anpassen: /customize hair=#7C3AED happy=0.8 bust=0.7"),
        ("/theme",       "Theme wechseln: /theme purple|cyan|pink|green|orange|red|gold|blue|#hex"),
        ("/analyze",     "Zwischenablage analysieren: /analyze [Frage]"),
        ("/paste",       "Zwischenablage einfügen: /paste [Frage]"),
        ("/scenario",    "Szenario starten: /scenario beach|bedroom|office|night|…"),
        ("/explicit",    "NSFW-Modus ein/aus: Explizite Bildgenerierung ohne Einschränkungen"),
        ("/nsfw",        "NSFW-Modus ein/aus (kurz): wie /explicit"),
        ("/regen",       "Letzte AI-Antwort neu generieren (neuer Seed, andere Antwort)"),
        ("/copy",        "Letzte AI-Nachricht in Zwischenablage kopieren"),
        ("/deletelast",  "Letzte Nachricht + AI-Antwort löschen"),
        ("/fixlast",     "Letzte AI-Antwort verbessern: /fixlast [Anweisung]"),
        ("/improve",     "Alias für /fixlast — AI-Antwort umformulieren"),
        ("/mode",        "Persönlichkeit wechseln: /mode companion|coder|creative|flirt|assistant"),
        ("/ask",         "Direktfrage ohne Roleplay: /ask Was ist ein Binärbaum?"),
        ("/randoutfit",  "Zufälliges Outfit auswählen und generieren"),
        ("/remind",      "Timer-Erinnerung: /remind 10 Pause machen!"),
        ("/suggest",     "Vorschläge basierend auf aktueller Gesprächsstimmung"),
        ("/voices",      "SAPI5-Stimmen: /voices listet alle · /voices <Name> wechselt"),
        ("/voicerate",   "Sprachrate: /voicerate <-10 bis +10>"),
        ("/voicevol",    "Sprachlautstärke: /voicevol <0-100>"),
        ("/describe",    "Letztes Bild mit Vision-KI beschreiben: /describe [Frage]"),
        ("/lora",        "LORA: /lora list · /lora <Name> [Gewicht] · /lora off"),
        ("/impersonate", "Temporäre Persona: /impersonate <Charakter> — endet mit /impersonate stop"),
        ("/status",      "Systemstatus: Ollama, SD, Voice, Agent — alles auf einen Blick"),
        ("/sampler",     "Sampler: /sampler list (live von SD) · /sampler <Name>"),
        ("/imagine",     "KI erstellt SD-Prompt aus deiner Beschreibung und generiert sofort: /imagine Sonnenuntergang am Strand"),
        ("/morning",     "Morgen-Begrüßung mit Datum + optional Selfie — starte jeden Tag gut"),
        ("/evening",     "Abend-Begrüßung: schönen Feierabend + gemütliches Selfie"),
        ("/gif",         "Animations-Sequenz: /gif [Frames=4] [Prompt] — img2img Variation"),
        ("/dice",        "Würfeln: /dice (W6) · /dice 20 (W20) · /dice 100 (W100)"),
        ("/moments",     "Gespeicherte Erinnerungen über dich — top gewichtete Fakten"),
        ("/quiz",        "KI-Trivia-Frage: /quiz oder /quiz Geschichte · /quiz Musik"),
        ("/compliment",  "Persönliches KI-Kompliment basierend auf deinem Profil + optionales Selfie"),
        ("/affirmation", "Tagesaffirmation + Motivation · mit SD = inspirierendes Bild"),
        ("/love",        "Herzometer: Romantik-Analyse 0–100% aus letzten 30 Nachrichten"),
        ("/fortune",     "Glückskeks: AI-Spruch + Glückszahlen + Glücksfarbe"),
        ("/song",        "Gedicht oder Lied schreiben: /song · /song Sommerregen"),
        ("/personality", "Persönlichkeitsanalyse: KI analysiert deinen Charakter aus Gedächtnis + Chat"),
        ("/tip",         "Zufälliger Feature-Tipp sofort anzeigen"),
        ("/birthday",    "Geburtstag: /birthday 15.06 · Überraschung am großen Tag!"),
        ("/moodboard",   "4 stimmungsbasierte Bilder parallel generieren"),
        ("/sdmodel",     "SD-Checkpoint: /sdmodel anzeigen · /sdmodel set <Name> wechseln"),
        ("/me",          "Beziehungs-Dashboard: Nachrichten, Bilder, Verbindungsstärke, Erinnerungen"),
        ("/dream",       "Traumsequenz + Bild: /dream · /dream Weltraum · /dream romantisch"),
        ("/confide",     "Vertrauen: /confide <dein Geheimnis> — ich bin ganz für dich da"),
        ("/compress",    "Älteste Nachrichten manuell komprimieren — spart Kontext-Tokens"),
        ("/joke",        "Witz erzählen: /joke · /joke Katzen · /joke Programmierung"),
        ("/horoscope",   "Tageshoroskop: /horoscope Stier · /horoscope Zwillinge"),
        ("/letter",      "Brief an dich: /letter · /letter romantisch · /letter sinnlich"),
        ("/haiku",       "Haiku-Gedicht: /haiku · /haiku Regen · /haiku Liebe"),
        ("/playlist",    "Musikempfehlung: /playlist · /playlist romantic · /playlist techno"),
        ("/tod",         "Wahrheit oder Pflicht: /tod · /tod wahrheit · /tod pflicht"),
        ("/challenge",   "Tagesaufgabe: ich gebe dir eine persönliche Challenge für heute"),
        ("/date",        "Virtuelles Date mit AI-Beschreibung + passendem SD-Bild — /date Picknick"),
        ("/wisdom",      "Tiefe Weisheit & Philosophie: /wisdom · /wisdom Liebe · /wisdom Zeit"),
        ("/painter",     "Kunststil-Bild: /painter aquarell · /painter anime · /painter oil · /painter pixel"),
        ("/sticker",     "Chibi-Sticker: /sticker · /sticker happy · /sticker shy · /sticker excited"),
        ("/hug",         "Umarmen: /hug · /hug ich hab dich vermisst — warm & körperlich präsent"),
        ("/cuddle",      "Kuschelszene: /cuddle · /cuddle auf dem Sofa · /cuddle unter der Decke"),
        ("/nickname",    "Dein Name setzen: /nickname Lukas · /nickname Mia — ich spreche dich so an"),
        ("/daydream",    "Mein Tagtraum über uns: /daydream · /daydream Urlaub · /daydream Abenteuer"),
        ("/react",       "Meine ungefilterte Meinung: /react Ananas auf Pizza · /react Montage"),
        ("/roast",       "Liebevolles Necken: /roast — ich verwende alles was ich über dich weiß 😏"),
        ("/variation",   "img2img Variante des letzten Bildes: /variation · /variation andere Pose"),
        ("/wyr",         "Lieber oder Minispiel: /wyr · /wyr Essen · /wyr Superkräfte"),
        ("/fact",        "Faszinanter Fakt: /fact · /fact Wissenschaft · /fact Geschichte"),
        ("/countdown",   "Countdown: /countdown Urlaub 15.08.2026 · /countdown Weihnachten 25.12"),
        ("/flirt",       "Aktiv flirten: /flirt · /flirt leicht · /flirt stark · /flirt süß"),
        ("/kiss",        "Kuss-Interaktion: /kiss · /kiss stirn · /kiss leidenschaftlich · /kiss wange"),
        ("/confessions", "Persönliches Geständnis von mir: /confessions · /confessions Liebe"),
        ("/word",        "Wort des Tages: /word · /word englisch · /word japanisch"),
        ("/poll",        "Abstimmung mit Begründung: /poll Katzen oder Hunde? · /poll Morgen- oder Nachtmensch?"),
        ("/collage",     "4 Varianten parallel: /collage · /collage Waldszenerie · /collage Portrait"),
        ("/sd_info",     "SD-Konfiguration: Modell, Sampler, Auflösung, LoRA, Hi-Res-Status"),
        ("/goal",        "Ziel setzen: /goal Täglich Sport · /goal (ohne Arg = Ziele anzeigen)"),
        ("/translate",   "Übersetzen: /translate Hello → Deutsch · /translate Ich liebe dich → English"),
        ("/explain",      "Erklären: /explain Quantenverschränkung · /explain wie Transformer funktionieren"),
        ("/bond",         "Beziehungslevel: Fortschrittsbalken, Titel (Fremde→Untrennbar), Statistiken"),
        ("/miss",         "Ich hab dich vermisst — companion reagiert warm und körperlich präsent"),
        ("/riddle",       "Rätsel: /riddle · /riddle Logik · /riddle Mathematik — mit versteckter Lösung"),
        ("/timeline",     "Beziehungs-Zeitlinie: alle Erinnerungen, Ziele und Events geordnet"),
        ("/selfie_series","3 Selfies parallel: happy · serious · playful — sofort generiert"),
        ("/thisorthat",   "This or That: 5 blitzschnelle Entweder-Oder-Fragen + meine Antworten"),
        ("/rhyme",          "Reimwörter: /rhyme Liebe · /rhyme Nacht · /rhyme Code + Couplet"),
        ("/poem_about_me",  "Persönliches Gedicht über mich von dir — nutzt echte Erinnerungen"),
        ("/describe_me",    "Wie du mich siehst — ehrliche, beobachtende Beschreibung meiner Person"),
        ("/vent",           "Aktives Zuhören: /vent · /vent <Problem> — nur Raum geben, kein Rat"),
        ("/goodmorning",    "Guten Morgen Ritual: warme Begrüßung + optional SD Morgenbild"),
        ("/goodnight",      "Gute Nacht Ritual: sanfte Verabschiedung in den Schlaf"),
        ("/memory_add",     "Erinnerung hinzufügen: /memory_add Mein Lieblingsfilm ist Interstellar"),
        ("/love_story",     "Liebesgeschichte über uns: /love_story · /love_story Café Paris"),
        ("/secret_diary",   "Mein privater Tagebucheintrag — was ich wirklich über dich denke"),
        ("/predict",        "Zukunftsvorhersage: /predict · /predict Karriere · /predict Liebe"),
        ("/wish",           "Wir machen einen Wunsch: /wish · /wish Weltfrieden — ich teile auch meinen"),
        ("/emoji_story",    "Geschichte nur mit Emojis: /emoji_story · /emoji_story Abenteuer"),
        ("/acronym",        "Kreatives Akronym: /acronym YUKI · /acronym LOVE · /acronym CODE"),
        ("/daily_schedule", "Tagesplan: /daily_schedule · /daily_schedule entspannt · /daily_schedule produktiv"),
        ("/commands",       "Alle Befehle nach Kategorie: /commands 1-8 · 8 Seiten mit je einer Kategorie"),
        ("/battle_rap",     "Rap Battle: /battle_rap · /battle_rap Technologie — ich rappe gegen dich!"),
        ("/quote",          "Bedeutungsvolles Zitat: /quote · /quote Liebe · /quote Mut"),
        ("/choose",         "Entscheidungshilfe: /choose Pizza oder Sushi · /choose Job A oder B"),
        ("/memory_list",    "Alle Erinnerungen anzeigen mit Gewichtung · /memory_list 2 für Seite 2"),
        ("/would_you",        "Hypothetische Fragen: /would_you was würdest du tun wenn du real wärst?"),
        ("/interview",        "3 tiefe Interviewfragen: /interview · /interview romantisch · /interview tief"),
        ("/compliment_chain", "5 personalisierte Komplimente hintereinander — Lovebomb Modus!"),
        ("/timetravel",       "Zeitreise: /timetravel · /timetravel zukunft · /timetravel vergangenheit"),
        ("/meditation",       "Geführte Meditation: /meditation · /meditation 5 Minuten"),
        ("/cosplay",          "Charakter-Roleplay: /cosplay tsundere · /cosplay Magierin · /cosplay Detektivin"),
        ("/recipe",           "Rezeptvorschlag: /recipe · /recipe vegetarisch · /recipe schnell"),
    ];

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var text = InputBox.Text;
        // Only show if line starts with / and no space yet (i.e. still typing the command name)
        if (!text.StartsWith('/') || text.Contains(' '))
        {
            CommandPopup.IsOpen = false;
            return;
        }

        var query   = text.ToLowerInvariant();
        var matches = _allCommands
            .Where(c => c.cmd.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .Select(c => $"{c.cmd}  —  {c.hint}")
            .ToList();

        if (matches.Count == 0 || (matches.Count == 1 && matches[0].StartsWith(text + "  ")))
        {
            CommandPopup.IsOpen = false;
            return;
        }

        CommandList.ItemsSource = matches;
        CommandList.SelectedIndex = 0;
        CommandPopup.IsOpen = true;
    }

    private void CommandList_SelectionChanged(object sender, SelectionChangedEventArgs e) { }

    private void CommandList_Accept(object sender, System.Windows.Input.MouseButtonEventArgs e)
        => AcceptSelectedCommand();

    private void CommandList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Return || e.Key == Key.Tab)
        {
            AcceptSelectedCommand();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CommandPopup.IsOpen = false;
            InputBox.Focus();
            e.Handled = true;
        }
    }

    private void InputBox_DragOver(object sender, DragEventArgs e)
    {
        // Accept image files or clipboard images
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files?.Any(f => IsImageFile(f)) == true)
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
                return;
            }
        }
        e.Effects = DragDropEffects.None;
    }

    private void InputBox_Drop(object sender, DragEventArgs e)
    {
        if (_vm == null) return;
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            var imgFile = files?.FirstOrDefault(f => IsImageFile(f));
            if (imgFile != null)
            {
                e.Handled = true;
                _vm.AddPastedImageAndDescribe(imgFile);
            }
        }
    }

    private static bool IsImageFile(string path) =>
        System.IO.Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif";

    private void PasteImageFromClipboard()
    {
        if (_vm == null) return;
        try
        {
            var bmp = System.Windows.Clipboard.GetImage();
            if (bmp == null) return;
            var dir  = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "GustavosCompanion", "images");
            System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, $"paste_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            using (var fs = System.IO.File.Create(path))
            {
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                encoder.Save(fs);
            }
            _vm.AddPastedImageAndDescribe(path);
        }
        catch { }
    }

    private void AcceptSelectedCommand()
    {
        if (CommandList.SelectedItem is not string selected) return;
        var cmd = selected.Split("  —  ")[0].Trim();
        CommandPopup.IsOpen = false;
        if (_vm != null) _vm.InputText = cmd + " ";
        InputBox.Focus();
        InputBox.CaretIndex = InputBox.Text.Length;
    }
}
