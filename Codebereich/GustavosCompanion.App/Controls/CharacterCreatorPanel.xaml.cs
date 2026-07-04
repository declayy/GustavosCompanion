using GustavosCompanion.App.Models;
using GustavosCompanion.App.Services;
using GustavosCompanion.App.ViewModels;
using Newtonsoft.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GustavosCompanion.App.Controls;

public partial class CharacterCreatorPanel : UserControl
{
    public event Action<CharacterConfig>? ConfigSaved;
    public event Action<CharacterConfig>? CreationComplete;

    private MainViewModel? _vm;
    private CharacterService? _charSvc;
    private bool _creationMode;
    private string _activeTab = "Gesicht";

    private readonly CharacterConfig _config = new()
    {
        Materials = new()
        {
            ["skin"]    = "#E9C8B0",
            ["lip"]     = "#E8707A",
            ["blush"]   = "#FFB3BA",
            ["hair"]    = "#4C1D95",
            ["hairTip"] = "#A78BFA",
            ["eye"]     = "#7C3AED",
            ["brow"]    = "#2D1B4E",
            ["clothA"]  = "#1E1B4B",
            ["clothB"]  = "#A78BFA",
        }
    };

    public CharacterCreatorPanel()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ActivateTab("Gesicht");
            ApplyCurrentConfig();
        };
    }

    public void Init(MainViewModel vm, CharacterService charSvc)
    {
        _vm      = vm;
        _charSvc = charSvc;

        // Load existing config if any
        if (charSvc.Current is { } cfg)
        {
            if (cfg.Materials?.Count > 0) foreach (var kv in cfg.Materials) _config.Materials[kv.Key] = kv.Value;
            if (cfg.Morphs?.Count   > 0) foreach (var kv in cfg.Morphs)    _config.Morphs[kv.Key]    = kv.Value;
            if (!string.IsNullOrWhiteSpace(cfg.VrmPath)) _config.VrmPath = cfg.VrmPath;
        }
    }

    public void EnterCreationMode()
    {
        _creationMode = true;
        PanelTitle.Text    = "Companion erstellen";
        PanelSubtitle.Text = "Gestalte deinen Charakter — du kannst ihn später jederzeit ändern.";
        BtnFinish.ToolTip  = "Charakter speichern und starten";
    }

    public void EnterEditMode()
    {
        _creationMode = false;
        PanelTitle.Text    = "Charakter anpassen";
        PanelSubtitle.Text = "Änderungen werden sofort übernommen.";

        if (BtnFinish.Content is TextBlock tb) tb.Text = "💾 Speichern";
    }

    // ── Tab switching ─────────────────────────────────────────────────────

    private void Tab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tab)
            ActivateTab(tab);
    }

    private void ActivateTab(string tab)
    {
        _activeTab = tab;
        UpdateTabStyles();
        ContentPanel.Children.Clear();
        switch (tab)
        {
            case "Gesicht":  BuildGesichtTab();  break;
            case "Koerper":  BuildKoerperTab();  break;
            case "Farben":   BuildFarbenTab();   break;
            case "Haare":    BuildHaareTab();    break;
        }
    }

    private void UpdateTabStyles()
    {
        foreach (var btn in new[] { TabBtnGesicht, TabBtnKoerper, TabBtnFarben, TabBtnHaare })
        {
            bool active = btn.Tag as string == _activeTab;
            btn.Foreground   = new SolidColorBrush(active ? Color.FromRgb(0xA7, 0x8B, 0xFA) : Color.FromRgb(0x6B, 0x6A, 0x8A));
            btn.BorderBrush  = active ? new SolidColorBrush(Color.FromRgb(0x7C, 0x3A, 0xED)) : Brushes.Transparent;
            btn.BorderThickness = new Thickness(0, 0, 0, active ? 2 : 0);
        }
    }

    // ── Gesicht tab ───────────────────────────────────────────────────────

    private void BuildGesichtTab()
    {
        AddSectionTitle("Gesichtsausdruck");
        AddExpressionPresets();

        AddSectionTitle("Augenform");
        AddMorphSlider("eyeWide",    "Augen – Größe");
        AddMorphSlider("eyeSquint",  "Augen – Kneifen");
        AddMorphSlider("lookUp",     "Blick nach oben");
        AddMorphSlider("lookDown",   "Blick nach unten");

        AddSectionTitle("Mund");
        AddMorphSlider("jawOpen",      "Kiefer öffnen");
        AddMorphSlider("mouthSmile",   "Lächeln");
        AddMorphSlider("aa",  "Vokal A");
        AddMorphSlider("oh",  "Vokal O");

        AddSectionTitle("Wangen");
        AddMorphSlider("cheekPuff",  "Wangen aufblasen");
    }

    private void AddExpressionPresets()
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var (label, morph, val) in new[]
        {
            ("😊 Froh",      "happy",     1f),
            ("😢 Traurig",   "sad",       1f),
            ("😮 Überrascht","surprised", 1f),
            ("😠 Wütend",    "angry",     1f),
            ("😐 Neutral",   "",          0f),
        })
        {
            var captured = (morph, val);
            var btn = new Button { Content = label, Style = (Style)FindResource("PresetBtnStyle") };
            btn.Click += (_, _) =>
            {
                if (string.IsNullOrEmpty(captured.morph))
                    SendMorphs(new Dictionary<string, float> { ["happy"]=0, ["sad"]=0, ["surprised"]=0, ["angry"]=0 });
                else
                    SendMorphs(new Dictionary<string, float>
                    {
                        ["happy"]=0, ["sad"]=0, ["surprised"]=0, ["angry"]=0,
                        [captured.morph] = captured.val
                    });
            };
            panel.Children.Add(btn);
        }
        ContentPanel.Children.Add(panel);
    }

    // ── Körper tab ────────────────────────────────────────────────────────

    private void BuildKoerperTab()
    {
        AddSectionTitle("Proportionen");
        AddMorphSlider("bustSize",       "Brust");
        AddMorphSlider("bustShape",      "Brustform");
        AddMorphSlider("hipWidth",       "Hüftbreite");
        AddMorphSlider("shoulderWidth",  "Schulterbreite");

        AddSectionTitle("Statur");
        AddMorphSlider("bodyHeight",  "Körpergröße");
        AddMorphSlider("muscular",    "Muskulös");
        AddMorphSlider("thin",        "Schlank");
        AddMorphSlider("legLength",   "Beinlänge");
    }

    // ── Farben tab ────────────────────────────────────────────────────────

    private static readonly (string Key, string Label, string[] Swatches)[] _colorDefs =
    [
        ("skin",    "Hautfarbe",   ["#F5DEB3","#E9C8B0","#D4A27A","#C68642","#A0522D","#8B4513","#5C3317","#3B1A08"]),
        ("hair",    "Haarfarbe",   ["#1A0A00","#3B1A08","#6B3A2A","#A0522D","#C8A050","#F5D060","#F0F0F0","#E0E0FF","#FF69B4","#CC44CC","#4444DD","#006644"]),
        ("eye",     "Augenfarbe",  ["#7C3AED","#2563EB","#059669","#B45309","#6B7280","#374151","#92400E","#BE185D"]),
        ("lip",     "Lippenfarbe", ["#E8707A","#C0392B","#FF8C94","#FF6B6B","#D63031","#FADBD8"]),
        ("clothA",  "Outfit oben", ["#1E1B4B","#1A1A2E","#0F172A","#7F1D1D","#14532D","#1E3A5F","#4C1D95","#FFFFFF"]),
        ("clothB",  "Outfit unten",["#A78BFA","#818CF8","#34D399","#F59E0B","#EC4899","#6366F1","#374151","#FFFFFF"]),
        ("blush",   "Wangenfarbe", ["#FFB3BA","#FF9999","#FF6699","#FFCCCC","#F08080"]),
    ];

    private void BuildFarbenTab()
    {
        foreach (var (key, label, swatches) in _colorDefs)
        {
            AddSectionTitle(label);

            // Current color preview
            var curHex = _config.Materials.TryGetValue(key, out var h) ? h : "#888888";
            var previewRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            var preview = new Border
            {
                Width = 36, Height = 20, CornerRadius = new CornerRadius(4),
                Background = HexBrush(curHex), BorderBrush = Brushes.White, BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 0)
            };
            previewRow.Children.Add(preview);
            previewRow.Children.Add(new TextBlock { Text = curHex, Foreground = new SolidColorBrush(Color.FromRgb(0x9B, 0x99, 0xC4)), FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
            ContentPanel.Children.Add(previewRow);

            // Swatch row
            var swatchPanel = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var hex in swatches)
            {
                var capturedHex = hex;
                var capturedKey = key;
                var sw = new Button
                {
                    Style      = (Style)FindResource("SwatchStyle"),
                    Background = HexBrush(capturedHex),
                    ToolTip    = capturedHex,
                };
                sw.Click += (_, _) =>
                {
                    _config.Materials[capturedKey] = capturedHex;
                    preview.Background = HexBrush(capturedHex);
                    if (previewRow.Children[1] is TextBlock tb) tb.Text = capturedHex;
                    SendMaterialColor(capturedKey, capturedHex);
                };
                swatchPanel.Children.Add(sw);
            }
            ContentPanel.Children.Add(swatchPanel);
        }
    }

    // ── Haare tab ─────────────────────────────────────────────────────────

    private void BuildHaareTab()
    {
        AddSectionTitle("Frisur");

        var grid = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var (icon, label, style) in new[]
        {
            ("💇","Lang & offen",    "long_open"),
            ("💁","Schulterlang",    "shoulder"),
            ("👩","Zopf",           "ponytail"),
            ("🎀","Twintails",      "twintails"),
            ("✂️","Kurz",           "short"),
            ("🌸","Bob",            "bob"),
            ("🌊","Wellig",         "wavy"),
            ("⭐","Hochgesteckt",   "updo"),
        })
        {
            var capturedStyle = style;
            var btn = new Button { Style = (Style)FindResource("PresetBtnStyle") };
            btn.Content = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = icon, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = label, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0,2,0,0) },
                }
            };
            btn.Width  = 76;
            btn.Height = 64;
            btn.Click += (_, _) => SendToUnity(new { cmd = "setHairStyle", style = capturedStyle });
            grid.Children.Add(btn);
        }
        ContentPanel.Children.Add(grid);

        AddSectionTitle("Haarphysik");
        AddSlider("Federung", 0.0, 1.0, 0.5, v => SendToUnity(new { cmd = "setHairPhysics", value = v }));
        AddSlider("Steifheit", 0.0, 1.0, 0.5, v => SendToUnity(new { cmd = "setHairStiffness", value = v }));
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private void AddSectionTitle(string title)
    {
        ContentPanel.Children.Add(new TextBlock
        {
            Text       = title.ToUpper(),
            FontSize   = 9,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x6A, 0x8A)),
            Margin     = new Thickness(0, 10, 0, 4),
        });
    }

    private void AddMorphSlider(string morphKey, string label)
    {
        float current = _config.Morphs.TryGetValue(morphKey, out var v) ? v : 0f;
        AddSlider(label, 0.0, 1.0, current, val =>
        {
            _config.Morphs[morphKey] = (float)val;
            SendMorphs(new Dictionary<string, float> { [morphKey] = (float)val });
        });
    }

    private void AddSlider(string label, double min, double max, double value, Action<double> onChange)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var lbl = new TextBlock { Text = label, Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB6, 0xD0)), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        var valLabel = new TextBlock { Text = value.ToString("F2"), Foreground = new SolidColorBrush(Color.FromRgb(0x7C, 0x3A, 0xED)), FontSize = 10, Width = 32, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6,0,0,0) };

        Grid.SetColumn(lbl, 0);
        Grid.SetColumn(valLabel, 1);
        row.Children.Add(lbl);
        row.Children.Add(valLabel);
        ContentPanel.Children.Add(row);

        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = value,
            Margin  = new Thickness(0, 2, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(0x7C, 0x3A, 0xED)),
        };
        slider.ValueChanged += (_, e) =>
        {
            valLabel.Text = e.NewValue.ToString("F2");
            onChange(e.NewValue);
        };
        ContentPanel.Children.Add(slider);
    }

    private void ApplyCurrentConfig()
    {
        // Send current config to Unity on load
        foreach (var kv in _config.Materials)
            SendMaterialColor(kv.Key, kv.Value);
        if (_config.Morphs.Count > 0)
            SendMorphs(_config.Morphs);
    }

    private void SendMorphs(Dictionary<string, float> morphs)
        => SendToUnity(new { cmd = "setBodyMorphs", morphs = JsonConvert.SerializeObject(morphs) });

    private void SendMaterialColor(string key, string hex)
        => SendToUnity(new { cmd = "setMaterialColor", key, hex });

    private void SendToUnity(object cmd)
        => _vm?.SendUnityCommand(cmd);

    private static SolidColorBrush HexBrush(string hex)
    {
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            return new SolidColorBrush(color);
        }
        catch { return Brushes.Gray; }
    }

    // ── Actions ───────────────────────────────────────────────────────────

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _config.Morphs.Clear();
        _config.Materials = new()
        {
            ["skin"]    = "#E9C8B0",
            ["lip"]     = "#E8707A",
            ["blush"]   = "#FFB3BA",
            ["hair"]    = "#4C1D95",
            ["hairTip"] = "#A78BFA",
            ["eye"]     = "#7C3AED",
            ["brow"]    = "#2D1B4E",
            ["clothA"]  = "#1E1B4B",
            ["clothB"]  = "#A78BFA",
        };
        ApplyCurrentConfig();
        ActivateTab(_activeTab);
    }

    private void Finish_Click(object sender, RoutedEventArgs e)
    {
        // Set VRM path if bundled VRM exists
        var vrmCandidates = new[]
        {
            System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "yuki.vrm"),
            System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "base.vrm"),
            System.IO.Path.Combine(AppContext.BaseDirectory, "yuki.vrm"),
        };
        foreach (var c in vrmCandidates)
            if (System.IO.File.Exists(c)) { _config.VrmPath = c; break; }

        _charSvc?.Save(_config);

        if (_creationMode) CreationComplete?.Invoke(_config);
        else               ConfigSaved?.Invoke(_config);
    }
}
