using GustavosCompanion.App.Models;
using GustavosCompanion.App.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using Newtonsoft.Json;
using System.Windows;
using System.Windows.Controls;

namespace GustavosCompanion.App.Controls;

public partial class CharacterEditor3D : UserControl
{
    public event Action<CharacterConfig>? ConfigSaved;

    private CharacterService? _charSvc;
    private bool _ready;

    public CharacterEditor3D()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public void Init(CharacterService charSvc) => _charSvc = charSvc;

    // ── Init ─────────────────────────────────────────────
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await WebView.EnsureCoreWebView2Async();

        var core = WebView.CoreWebView2;

        // Serve app assets
        core.SetVirtualHostNameToFolderMapping(
            "companion-app", AppContext.BaseDirectory,
            CoreWebView2HostResourceAccessKind.DenyCors);

        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;

        core.WebMessageReceived += OnMessage;
        core.Navigate("https://companion-app/Assets/character_editor.html");
    }

    // ── Message from JS ───────────────────────────────────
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
                var cfg = _charSvc?.Current;
                if (cfg != null && !string.IsNullOrWhiteSpace(cfg.VrmPath))
                    SendLoadVrm(cfg.VrmPath);
                return;
            }

            switch (cmd)
            {
                case "pickVrm":
                    Dispatcher.Invoke(PickVrmFile);
                    break;

                case "saveConfig":
                    if (root.TryGetProperty("config", out var cfgEl))
                    {
                        var config = JsonConvert.DeserializeObject<CharacterConfig>(cfgEl.GetRawText());
                        if (config != null && _charSvc != null)
                        {
                            _charSvc.Save(config);
                            ConfigSaved?.Invoke(config);
                        }
                    }
                    break;
            }
        }
        catch { }
    }

    // ── Outbound messages ─────────────────────────────────
    private void Post(object msg)
    {
        if (!_ready) return;
        try { WebView.CoreWebView2.PostWebMessageAsString(JsonConvert.SerializeObject(msg)); }
        catch { }
    }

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
        if (!System.IO.File.Exists(path)) return;
        var dir  = System.IO.Path.GetDirectoryName(path)!;
        var file = System.IO.Path.GetFileName(path);
        WebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
            "companion-vrm", dir, CoreWebView2HostResourceAccessKind.Allow);
        Post(new { cmd = "loadVrm", url = $"https://companion-vrm/{file}", path });
    }

    // ── VRM file picker ───────────────────────────────────
    private void PickVrmFile()
    {
        var dlg = new OpenFileDialog
        {
            Title  = "VRM Modell wählen",
            Filter = "VRM Modelle|*.vrm|Alle Dateien|*.*",
            InitialDirectory = _charSvc?.Current?.VrmPath is { Length: > 0 } p
                ? System.IO.Path.GetDirectoryName(p)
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
