using GustavosCompanion.App.Models;
using GustavosCompanion.App.Services;
using GustavosCompanion.App.ViewModels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GustavosCompanion.App.Controls;

/// <summary>Prompt and voice driven avatar studio. Avatar capabilities are resolved by the agent at runtime.</summary>
public partial class CharacterCreatorPanel : UserControl
{
    public event Action<CharacterConfig>? ConfigSaved;
    public event Action<CharacterConfig>? CreationComplete;

    private MainViewModel? _vm;
    private CharacterService? _charSvc;
    private bool _creationMode;
    private TextBox? _avatarPrompt;
    private readonly List<string> _referenceImages = new();
    private TextBlock? _referenceStatus;

    public CharacterCreatorPanel()
    {
        InitializeComponent();
        Loaded += (_, _) => BuildPromptStudio();
    }

    public void Init(MainViewModel vm, CharacterService charSvc)
    {
        _vm = vm;
        _charSvc = charSvc;
    }

    public void EnterCreationMode()
    {
        _creationMode = true;
        PanelTitle.Text = "Avatar Studio";
        PanelSubtitle.Text = "Erstelle und verändere deinen Companion mit Sprache oder Prompt.";
        BtnFinish.ToolTip = "Studio schließen und Avatar-Konfiguration speichern";
    }

    public void EnterEditMode()
    {
        _creationMode = false;
        PanelTitle.Text = "Avatar Studio";
        PanelSubtitle.Text = "Beschreibe Änderungen im Prompt oder im Companion-Chat.";
        if (BtnFinish.Content is TextBlock tb) tb.Text = "Speichern";
    }

    // Kept because the XAML tabs are still part of the window resource tree, but never show controls.
    private void Tab_Click(object sender, RoutedEventArgs e) => BuildPromptStudio();

    private void BuildPromptStudio()
    {
        if (!IsLoaded || ContentPanel == null) return;
        TabStrip.Visibility = Visibility.Collapsed;
        ContentPanel.Children.Clear();
        ContentPanel.Children.Add(new TextBlock
        {
            Text = "Beschreibe in normaler Sprache, was sich ändern soll. Körperdetails, Proportionen, Farben, Kleidung, Pose und Stimmung lassen sich gemeinsam anfragen.",
            TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB6, 0xD0)),
            FontSize = 12, Margin = new Thickness(0, 4, 0, 12)
        });
        ContentPanel.Children.Add(new TextBlock
        {
            Text = "Die KI fragt das aktive Modell nach seinen verfügbaren Morphs, Materialien und Outfit-Teilen. Änderungen werden gespeichert; fehlende Modellfähigkeiten werden klar gemeldet.",
            TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xA7, 0x8B, 0xFA)),
            FontSize = 10, Margin = new Thickness(0, 0, 0, 12)
        });
        _avatarPrompt = new TextBox
        {
            MinHeight = 110, MaxHeight = 220, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0A, 0x14)),
            Foreground = new SolidColorBrush(Color.FromRgb(0xF1, 0xF0, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x4E)),
            BorderThickness = new Thickness(1), Padding = new Thickness(9),
            FontSize = 12, ToolTip = "Änderung für den Companion beschreiben"
        };
        ContentPanel.Children.Add(_avatarPrompt);
        var selectReferences = new Button
        {
            Content = "Referenzbilder / Bewegungsframes hinzufügen",
            Style = (Style)FindResource("PresetBtnStyle"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(10, 8, 10, 8)
        };
        selectReferences.Click += SelectReferences_Click;
        ContentPanel.Children.Add(selectReferences);
        _referenceStatus = new TextBlock
        {
            Text = "Ein Bild für das Aussehen oder mehrere nummerierte Bilder in Bewegungsreihenfolge auswählen.",
            TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x6A, 0x8A)),
            FontSize = 10, Margin = new Thickness(0, 4, 0, 4)
        };
        ContentPanel.Children.Add(_referenceStatus);
        var send = new Button
        {
            Content = "Prompt an Companion senden", Style = (Style)FindResource("PresetBtnStyle"),
            HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(10, 9, 10, 9)
        };
        send.Click += SendPrompt_Click;
        ContentPanel.Children.Add(send);
        ContentPanel.Children.Add(new TextBlock
        {
            Text = "Für Spracheingabe das Mikrofon im GC-Chat verwenden. Bewegungen können beschrieben und auf Wunsch dauerhaft gelernt werden.",
            TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x6A, 0x8A)),
            FontSize = 10, Margin = new Thickness(0, 12, 0, 0)
        });
    }

    private void SelectReferences_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Avatar-Referenzbilder oder Bewegungsframes auswählen",
            Filter = "Bilder|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif",
            Multiselect = true
        };
        if (dialog.ShowDialog() != true) return;
        _referenceImages.Clear();
        _referenceImages.AddRange(dialog.FileNames.OrderBy(path => System.IO.Path.GetFileName(path), StringComparer.OrdinalIgnoreCase).Take(8));
        if (_referenceStatus != null)
            _referenceStatus.Text = $"{_referenceImages.Count} Bild(er) gewählt. Mehrere Bilder werden alphabetisch nach Dateiname als Bewegungsfolge analysiert.";
    }

    private async void SendPrompt_Click(object sender, RoutedEventArgs e)
    {
        var prompt = _avatarPrompt?.Text.Trim();
        if (string.IsNullOrWhiteSpace(prompt) || _vm == null) return;
        _vm.ShowCharacterEditor = false;
        await _vm.SendAvatarStudioPromptAsync(prompt, _referenceImages);
    }

    private void Finish_Click(object sender, RoutedEventArgs e)
    {
        var config = _charSvc?.Current ?? new CharacterConfig();
        var candidates = new[]
        {
            System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "yuki.vrm"),
            System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "base.vrm"),
            System.IO.Path.Combine(AppContext.BaseDirectory, "yuki.vrm"),
        };
        foreach (var candidate in candidates)
            if (string.IsNullOrWhiteSpace(config.VrmPath) && System.IO.File.Exists(candidate))
            { config.VrmPath = candidate; break; }
        _charSvc?.Save(config);
        if (_creationMode) CreationComplete?.Invoke(config);
        else ConfigSaved?.Invoke(config);
    }
}
