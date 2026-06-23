using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GustavosCompanion.App.Services;

namespace GustavosCompanion.App.ViewModels;

public partial class SetupViewModel : ObservableObject
{
    private readonly SetupService _svc;
    public event Action? SetupComplete;

    // ── Step status ───────────────────────────────────────────────────────────
    [ObservableProperty] private SetupStatus _ollamaInstallStatus = SetupStatus.Pending;
    [ObservableProperty] private SetupStatus _ollamaRunStatus     = SetupStatus.Pending;
    [ObservableProperty] private SetupStatus _modelStatus         = SetupStatus.Pending;
    [ObservableProperty] private SetupStatus _unityStatus         = SetupStatus.Pending;

    [ObservableProperty] private string _ollamaInstallNote = string.Empty;
    [ObservableProperty] private string _ollamaRunNote     = string.Empty;
    [ObservableProperty] private string _modelNote         = "Wird nach Ollama-Start geprüft";
    [ObservableProperty] private string _unityNote         = string.Empty;
    [ObservableProperty] private string _modelProgress     = string.Empty;

    [ObservableProperty] private bool   _isRunning;
    [ObservableProperty] private bool   _allDone;
    [ObservableProperty] private bool   _canProceedWithoutUnity;

    private string? _ollamaExe;

    public SetupViewModel(SetupService svc)
    {
        _svc = svc;
    }

    // ── Entry point ───────────────────────────────────────────────────────────

    [RelayCommand]
    public async Task RunSetupAsync()
    {
        IsRunning = true;
        AllDone   = false;

        await CheckOllamaInstallAsync();
        if (OllamaInstallStatus == SetupStatus.Ok)
        {
            await CheckOllamaRunningAsync();
            if (OllamaRunStatus == SetupStatus.Ok)
            {
                await CheckModelAsync();
            }
        }
        CheckUnityPlayer();
        EvaluateCompletion();

        IsRunning = false;
    }

    // ── Step 1: Ollama installed ──────────────────────────────────────────────

    private async Task CheckOllamaInstallAsync()
    {
        OllamaInstallStatus = SetupStatus.Checking;
        OllamaInstallNote   = "Suche Ollama...";
        await Task.Delay(300);

        _ollamaExe = _svc.FindOllamaExe();
        if (_ollamaExe != null)
        {
            OllamaInstallStatus = SetupStatus.Ok;
            OllamaInstallNote   = _ollamaExe;
        }
        else
        {
            OllamaInstallStatus = SetupStatus.Failed;
            OllamaInstallNote   = "Nicht gefunden — bitte von ollama.com herunterladen";
        }
    }

    // ── Step 2: Ollama running ────────────────────────────────────────────────

    private async Task CheckOllamaRunningAsync()
    {
        OllamaRunStatus = SetupStatus.Checking;
        OllamaRunNote   = "Verbinde...";

        if (await _svc.IsOllamaRunningAsync())
        {
            OllamaRunStatus = SetupStatus.Ok;
            OllamaRunNote   = "Läuft";
            return;
        }

        // Try to start it automatically
        OllamaRunStatus = SetupStatus.Fixing;
        OllamaRunNote   = "Starte Ollama...";

        if (_ollamaExe != null) _svc.StartOllama(_ollamaExe);

        // Wait up to 8 seconds for it to come up
        for (int i = 0; i < 16; i++)
        {
            await Task.Delay(500);
            if (await _svc.IsOllamaRunningAsync())
            {
                OllamaRunStatus = SetupStatus.Ok;
                OllamaRunNote   = "Automatisch gestartet ✓";
                return;
            }
        }

        OllamaRunStatus = SetupStatus.Failed;
        OllamaRunNote   = "Konnte Ollama nicht starten — bitte manuell starten";
    }

    // ── Step 3: Model ─────────────────────────────────────────────────────────

    private async Task CheckModelAsync()
    {
        ModelStatus = SetupStatus.Checking;
        ModelNote   = "Prüfe Modell...";

        if (await _svc.IsModelPulledAsync())
        {
            ModelStatus = SetupStatus.Ok;
            ModelNote   = $"{_svc.ModelName} vorhanden ✓";
            return;
        }

        // Auto-pull
        ModelStatus    = SetupStatus.Fixing;
        ModelNote      = $"Lade {_svc.ModelName} herunter...";
        ModelProgress  = "";

        try
        {
            await _svc.PullModelAsync(line =>
            {
                ModelProgress = line.Length > 80 ? line[..80] : line;
            });
            ModelStatus   = SetupStatus.Ok;
            ModelNote     = $"{_svc.ModelName} heruntergeladen ✓";
            ModelProgress = "";
        }
        catch (Exception ex)
        {
            ModelStatus   = SetupStatus.Failed;
            ModelNote     = $"Fehler: {ex.Message}";
            ModelProgress = "";
        }
    }

    // ── Step 4: Unity player ──────────────────────────────────────────────────

    private void CheckUnityPlayer()
    {
        UnityStatus = SetupStatus.Checking;
        if (_svc.IsUnityPlayerBuilt())
        {
            UnityStatus = SetupStatus.Ok;
            UnityNote   = "GustavosCompanion3D.exe gefunden ✓";
        }
        else
        {
            UnityStatus = SetupStatus.Failed;
            UnityNote   = "Noch nicht gebaut — siehe Anleitung unten";
        }
    }

    // ── Completion ────────────────────────────────────────────────────────────

    private void EvaluateCompletion()
    {
        bool chatReady  = OllamaInstallStatus == SetupStatus.Ok
                       && OllamaRunStatus     == SetupStatus.Ok
                       && ModelStatus         == SetupStatus.Ok;
        bool unityReady = UnityStatus == SetupStatus.Ok;

        AllDone               = chatReady && unityReady;
        CanProceedWithoutUnity = chatReady && !unityReady;
    }

    [RelayCommand]
    public void Proceed() => SetupComplete?.Invoke();

    [RelayCommand]
    public void OpenOllamaWebsite() =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName        = "https://ollama.com/download",
            UseShellExecute = true
        });
}
