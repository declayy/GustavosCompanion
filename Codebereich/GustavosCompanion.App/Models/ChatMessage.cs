using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GustavosCompanion.App.Helpers;

namespace GustavosCompanion.App.Models;

public partial class ChatMessage : ObservableObject
{
    public string Role { get; set; } = "user";
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string? ToolName   { get; set; }
    public string? ImagePath  { get; set; }
    public string? ImagePrompt { get; set; }

    [ObservableProperty] private string _content = string.Empty;
    [ObservableProperty] private bool _isStreaming;
    [ObservableProperty] private bool _isError;

    // Tool call expand/collapse (collapsed by default in agent mode)
    [ObservableProperty] private bool _isToolExpanded;

    [RelayCommand]
    private void ToggleToolExpanded() => IsToolExpanded = !IsToolExpanded;

    public bool IsUser      => Role == "user";
    public bool IsAssistant => Role == "assistant";
    public bool IsToolCall  => Role == "tool_call";
    public bool IsImage     => Role == "image";
    // Convenience: regular text bubble (not tool, not image)
    public bool IsContent   => !IsToolCall && !IsImage;

    // ── Formatted rendering (code blocks + gesture annotations) ────────────
    private IReadOnlyList<MessageSegment>? _segments;

    // True when the content contains anything worth formatting
    public bool HasFormatting =>
        Content.Contains("```") || Content.Contains('*') ||
        Content.Contains("# ")  || Content.Contains("- ") ||
        Content.Contains("**")  || Content.Contains('`') ||
        System.Text.RegularExpressions.Regex.IsMatch(Content, @"^\d+\. ", System.Text.RegularExpressions.RegexOptions.Multiline);

    // Show the segment-based view only after streaming completes
    public bool ShowFormatted => HasFormatting && !IsStreaming;

    public IReadOnlyList<MessageSegment> Segments =>
        _segments ??= MessageFormatter.Parse(Content);

    // True while the model is still "thinking" (no tokens have arrived yet)
    public bool IsThinking => IsStreaming && string.IsNullOrEmpty(Content);

    partial void OnContentChanged(string value)
    {
        _segments = null;
        OnPropertyChanged(nameof(Segments));
        OnPropertyChanged(nameof(HasFormatting));
        OnPropertyChanged(nameof(ShowFormatted));
        OnPropertyChanged(nameof(WordCount));
        OnPropertyChanged(nameof(IsThinking));
    }

    partial void OnIsStreamingChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowFormatted));
        OnPropertyChanged(nameof(IsThinking));
    }

    partial void OnSwipeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SwipeLabel));
        OnPropertyChanged(nameof(CanSwipeLeft));
        OnPropertyChanged(nameof(HasSwipes));
    }

    public static ChatMessage User(string content) =>
        new() { Role = "user", Content = content };

    public static ChatMessage Assistant(string content, bool streaming = false) =>
        new() { Role = "assistant", Content = content, IsStreaming = streaming };

    public static ChatMessage Tool(string toolName, string preview) =>
        new() { Role = "tool_call", ToolName = toolName, Content = preview };

    public static ChatMessage Image(string path, string prompt = "") =>
        new() { Role = "image", ImagePath = path, ImagePrompt = prompt, Content = prompt };

    // ── Message swipes (SillyTavern-style alternative responses) ─────────────────
    // Stores alternatives generated via the Regenerate command so the user can browse them.
    // SwipeIndex=0 = original content (_originalContent), SwipeIndex=N = Swipes[N-1].
    public List<string> Swipes          { get; } = [];
    [ObservableProperty] private int _swipeIndex; // 0 = original; >0 = alternatives
    private string? _originalContent; // saved when first navigating away from index 0

    public bool HasSwipes    => Swipes.Count > 0;
    public bool CanSwipeLeft  => SwipeIndex > 0;
    public bool CanSwipeRight => true; // always allow (generates new alternative)
    public string SwipeLabel  => Swipes.Count > 0 ? $"{SwipeIndex + 1}/{Swipes.Count + 1}" : string.Empty;

    public void AddSwipe(string alternative)
    {
        Swipes.Add(alternative);
        OnPropertyChanged(nameof(HasSwipes));
        OnPropertyChanged(nameof(SwipeLabel));
        OnPropertyChanged(nameof(CanSwipeLeft));
    }

    /// Navigate to a previous stored alternative.
    public bool SwipeLeft()
    {
        if (SwipeIndex <= 0) return false;
        SwipeIndex--;
        // Index 0 restores the original content (saved before we first navigated right).
        Content = SwipeIndex == 0 ? (_originalContent ?? Content) : Swipes[SwipeIndex - 1];
        return true;
    }

    /// Navigate to next stored alternative, or trigger new generation via RegenerateCommand.
    public bool SwipeRight()
    {
        // Save original content before navigating away from it for the first time.
        if (SwipeIndex == 0 && _originalContent == null)
            _originalContent = Content;

        if (SwipeIndex < Swipes.Count)
        {
            SwipeIndex++;
            Content = Swipes[SwipeIndex - 1];
            return true;
        }
        // No more stored — caller should trigger RegenerateCommand
        return false;
    }

    // ── Message reaction ─────────────────────────────────────────────────────────
    [ObservableProperty] private string? _reaction;   // null = no reaction, else emoji string

    // ── Day separator (set by MainViewModel when date changes between messages) ───
    public bool   ShowDaySeparator { get; set; }
    public string DayLabel         { get; set; } = string.Empty;

    // ── Smart routing tag — which Ollama model generated this response ───────────
    [ObservableProperty] private string? _modelTag;

    // ── Live word counter (updates as tokens stream in) ──────────────────────────
    public int WordCount => string.IsNullOrWhiteSpace(Content)
        ? 0
        : Content.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    // Injected by MainViewModel so the DataTemplate can call back without cross-binding hacks
    public System.Windows.Input.ICommand? RegenerateCommand    { get; set; }
    public System.Windows.Input.ICommand? DeleteCommand        { get; set; }
    public System.Windows.Input.ICommand? SetAsBgCommand       { get; set; }
    public System.Windows.Input.ICommand? EditCommand          { get; set; }
    public System.Windows.Input.ICommand? SpeakCommand         { get; set; }
    public System.Windows.Input.ICommand? PinAsNoteCommand     { get; set; }
    public System.Windows.Input.ICommand? ReactCommand         { get; set; }

    [RelayCommand]
    public void CopyContent()
    {
        try
        {
            if (!string.IsNullOrEmpty(Content))
                System.Windows.Clipboard.SetText(Content);
        }
        catch { }
    }

    [RelayCommand]
    public void SaveImage()
    {
        if (string.IsNullOrEmpty(ImagePath) || !System.IO.File.Exists(ImagePath)) return;
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title      = "Bild speichern",
                Filter     = "PNG Bild|*.png",
                FileName   = System.IO.Path.GetFileName(ImagePath),
            };
            if (dlg.ShowDialog() == true)
                System.IO.File.Copy(ImagePath, dlg.FileName, overwrite: true);
        }
        catch { }
    }
}
