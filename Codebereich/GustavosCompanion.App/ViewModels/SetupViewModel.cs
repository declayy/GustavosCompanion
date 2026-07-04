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
    [ObservableProperty] private string _modelNote         = "Wird geprüft...";
    [ObservableProperty] private string _modelProgress     = string.Empty;
    [ObservableProperty] private string _unityNote         = string.Empty;

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _allDone;
    [ObservableProperty] private bool _canProceedWithoutUnity;

    private string? _ollamaExe;

    public SetupViewModel(SetupService svc)
    {
        _svc = svc;
        // Auto-start setup immediately — no button press needed
        _ = RunSetupAsync();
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
                await CheckAndPullAllModelsAsync();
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
        await Task.Delay(200);

        _ollamaExe = _svc.FindOllamaExe();
        if (_ollamaExe != null)
        {
            var isBundled = _ollamaExe.Equals(_svc.BundledOllamaPath, StringComparison.OrdinalIgnoreCase);
            OllamaInstallStatus = SetupStatus.Ok;
            OllamaInstallNote   = isBundled ? "Bundled ✓" : _ollamaExe;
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
            OllamaRunNote   = "Läuft ✓";
            return;
        }

        OllamaRunStatus = SetupStatus.Fixing;
        OllamaRunNote   = "Starte Ollama automatisch...";

        if (_ollamaExe != null) _svc.StartOllama(_ollamaExe);

        for (int i = 0; i < 20; i++)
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

    // ── Step 3: All required models ───────────────────────────────────────────

    private async Task CheckAndPullAllModelsAsync()
    {
        ModelStatus = SetupStatus.Checking;
        ModelNote   = "Prüfe Modelle...";
        ModelProgress = "";

        List<string> missing;
        try { missing = await _svc.GetMissingRequiredModelsAsync(); }
        catch { missing = [.. SetupService.RequiredModels]; }

        if (missing.Count == 0)
        {
            ModelStatus = SetupStatus.Ok;
            ModelNote   = $"Alle {SetupService.RequiredModels.Length} Modelle vorhanden ✓";
            return;
        }

        ModelStatus = SetupStatus.Fixing;
        var total = missing.Count;
        var errors = new List<string>();

        for (int i = 0; i < missing.Count; i++)
        {
            var model = missing[i];
            ModelNote     = $"Lade Modell {i + 1}/{total}: {model}";
            ModelProgress = "";

            try
            {
                await _svc.PullModelAsync(model, line =>
                {
                    ModelProgress = line.Length > 90 ? line[..90] : line;
                });
            }
            catch (Exception ex)
            {
                errors.Add($"{model}: {ex.Message}");
            }
        }

        ModelProgress = "";
        if (errors.Count == 0)
        {
            ModelStatus = SetupStatus.Ok;
            ModelNote   = $"Alle {total} Modelle heruntergeladen ✓";
        }
        else
        {
            ModelStatus = SetupStatus.Failed;
            ModelNote   = $"Fehler: {string.Join(", ", errors)}";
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
            UnityNote   = "3D-Körper nicht vorhanden — Chat funktioniert ohne ihn";
        }
    }

    // ── Completion ────────────────────────────────────────────────────────────

    private void EvaluateCompletion()
    {
        bool chatReady  = OllamaInstallStatus == SetupStatus.Ok
                       && OllamaRunStatus     == SetupStatus.Ok
                       && ModelStatus         == SetupStatus.Ok;
        bool unityReady = UnityStatus == SetupStatus.Ok;

        AllDone                = chatReady && unityReady;
        CanProceedWithoutUnity = chatReady && !unityReady;

        // Auto-proceed when everything is ready
        if (AllDone) Proceed();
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
