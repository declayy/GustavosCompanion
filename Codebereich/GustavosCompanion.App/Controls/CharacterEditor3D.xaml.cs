using GustavosCompanion.App.Models;
using GustavosCompanion.App.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using Newtonsoft.Json;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace GustavosCompanion.App.Controls;

public partial class CharacterEditor3D : UserControl
{
    // Fired when user saves (regular edit mode)
    public event Action<CharacterConfig>? ConfigSaved;

    // Fired when user clicks "Fertig â†’" in creation mode
    public event Action<CharacterConfig>? CreationComplete;

    private CharacterService? _charSvc;
    private bool _ready;
    private bool _creationMode;

    public CharacterEditor3D()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public void Init(CharacterService charSvc) => _charSvc = charSvc;

    /// <summary>
    /// Enter first-run creation mode: hides VRM picker, changes header,
    /// shows "Weiter â†’" button instead of regular Save.
    /// </summary>
    public void EnterCreationMode()
    {
        _creationMode = true;
        if (_ready) PostCreationMode();
    }

    // â”€â”€ Init â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await WebView.EnsureCoreWebView2Async();

        var core = WebView.CoreWebView2;

        // Serve app assets (includes base.vrm from Assets/)
        core.SetVirtualHostNameToFolderMapping(
            "companion-app", AppContext.BaseDirectory,
            CoreWebView2HostResourceAccessKind.DenyCors);

        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = true;
        core.Settings.IsStatusBarEnabled = false;

        core.WebMessageReceived += OnMessage;
        core.Navigate("https://companion-app/Assets/character_editor.html");
    }

    // â”€â”€ Message from JS â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var raw = e.TryGetWebMessageAsString();
            if (raw == null) return;

            using var doc  = System.Text.Json.JsonDocument.Parse(raw);
            var root = doc.RootElement;

            var ev  = root.TryGetProperty("event", out var evEl)  ? evEl.GetString()  : null;
            var cmd = root.TryGetProperty("cmd",   out var cmdEl)  ? cmdEl.GetString() : null;

            if (ev == "editorReady")
            {
                _ready = true;
                SendCurrentConfig();
                SendParts();

                // Auto-load VRM â€” prefer bundled base model, fall back to saved VrmPath
                var vrmPath = FindBundledVrm() ?? _charSvc?.Current?.VrmPath;
                if (!string.IsNullOrWhiteSpace(vrmPath) && File.Exists(vrmPath))
                    SendLoadVrm(vrmPath);

                if (_creationMode) PostCreationMode();
                return;
            }

            switch (cmd)
            {
                case "pickVrm":
                    Dispatcher.Invoke(PickVrmFile);
                    break;

                case "saveConfig":
                    if (root.TryGetProperty("config", out var cfgEl))
                        HandleSave(cfgEl.GetRawText(), creation: false);
                    break;

                case "creationComplete":
                    if (root.TryGetProperty("config", out var ccEl))
                        HandleSave(ccEl.GetRawText(), creation: true);
                    break;
            }
        }
        catch { }
    }

    private void HandleSave(string configJson, bool creation)
    {
        var config = JsonConvert.DeserializeObject<CharacterConfig>(configJson);
        if (config == null || _charSvc == null) return;

        // If bundled VRM is in use, set VrmPath to bundled location so Unity can load it
        if (string.IsNullOrWhiteSpace(config.VrmPath))
            config.VrmPath = FindBundledVrm() ?? string.Empty;

        _charSvc.Save(config);

        if (creation) CreationComplete?.Invoke(config);
        else          ConfigSaved?.Invoke(config);
    }

    // â”€â”€ Outbound messages â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    private void Post(object msg)
    {
        if (!_ready) return;
        try { WebView.CoreWebView2.PostWebMessageAsString(JsonConvert.SerializeObject(msg)); }
        catch { }
    }

    private void PostCreationMode() =>
        Post(new { cmd = "enterCreationMode" });

    private void SendCurrentConfig()
    {
        var cfg = _charSvc?.Current ?? new CharacterConfig();
        Post(new { cmd = "loadConfig", config = cfg });
    }

    private void SendParts()
    {
        if (_charSvc == null) return;
        var parts = _charSvc.ScanParts();
        Post(new { cmd = "loadParts", parts = new {
            hair    = parts.Hair,
            tops    = parts.Tops,
            bottoms = parts.Bottoms,
            acc     = parts.Acc
        }});
    }

    private void SendLoadVrm(string path)
    {
        if (!File.Exists(path)) return;
        var dir  = Path.GetDirectoryName(path)!;
        var file = Path.GetFileName(path);
        WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
            "companion-vrm", dir, CoreWebView2HostResourceAccessKind.Allow);
        Post(new { cmd = "loadVrm", url = $"https://companion-vrm/{file}", path });
    }

    // â”€â”€ Bundled VRM discovery â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    private static string? FindBundledVrm()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Assets",  "base.vrm"),
            Path.Combine(AppContext.BaseDirectory, "Assets",  "yuki.vrm"),
            Path.Combine(AppContext.BaseDirectory, "base.vrm"),
            Path.Combine(AppContext.BaseDirectory, "yuki.vrm"),
        };
        return Array.Find(candidates, File.Exists);
    }

    // â”€â”€ VRM file picker (fallback / advanced) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
    private void PickVrmFile()
    {
        var dlg = new OpenFileDialog
        {
            Title  = "VRM Modell wÃ¤hlen",
            Filter = "VRM Modelle|*.vrm|Alle Dateien|*.*",
            InitialDirectory = _charSvc?.Current?.VrmPath is { Length: > 0 } p
                ? Path.GetDirectoryName(p)
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        if (dlg.ShowDialog() != true) return;

        var path = dlg.FileName;
        if (_charSvc != null)
        {
            _charSvc.Current.VrmPath = path;
            _charSvc.Save(_charSvc.Current);
        }
        SendLoadVrm(path);
    }
}

