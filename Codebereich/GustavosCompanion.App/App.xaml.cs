using GustavosCompanion.App.Services;
using GustavosCompanion.App.Services.License;
using GustavosCompanion.App.ViewModels;
using GustavosCompanion.App.Views;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace GustavosCompanion.App;

public partial class App : Application
{
    private static readonly string CrashLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "crash.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // ── Global crash logging — capture every unhandled exception to a file ──
        DispatcherUnhandledException        += (_, ex) => LogCrash("Dispatcher", ex.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => LogCrash("AppDomain", ex.ExceptionObject as Exception);
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, ex) => LogCrash("Task", ex.Exception);

        var settingsSvc = new SettingsService();
        var settings    = settingsSvc.Load();

        // ── License gate (always validates — never skips) ──────────────────────
        // LicenseWindow auto-validates on Loaded if a key is already saved and
        // dismisses itself instantly on success. A user who edits the settings JSON
        // still hits the network validator.
        ShowLicenseWindowThenContinue(settingsSvc);
    }

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
            var entry = $"\n===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} [{source}] =====\n{ex}\n";
            File.AppendAllText(CrashLogPath, entry);
        }
        catch { }
    }

    private void ShowLicenseWindowThenContinue(SettingsService settingsSvc)
    {
        var licWin = new LicenseWindow(settingsSvc);
        licWin.LicenseAccepted += _ => ContinueAfterLicense(settingsSvc);
        licWin.Show();
    }

    private void ContinueAfterLicense(SettingsService settingsSvc)
    {
        var settings = settingsSvc.Load();
        var charSvc  = new CharacterService();
        var ollama   = new OllamaService();
        var vm       = new MainViewModel(ollama, settingsSvc, charSvc);

        if (!settings.SetupDone)
            ShowSetupThenMain(vm, settingsSvc, settings);
        else
            new MainWindow(vm).Show();
    }

    private static void ShowSetupThenMain(
        MainViewModel vm, SettingsService settingsSvc,
        Models.CompanionSettings settings)
    {
        var setupSvc = new SetupService();
        var setupVm  = new SetupViewModel(setupSvc);

        var setupWindow = new Window
        {
            Title                 = "Gustavos Companion — Einrichtung",
            Width                 = 680,
            Height                = 620,
            MinWidth              = 560,
            MinHeight             = 480,
            WindowStyle           = WindowStyle.None,
            ResizeMode            = ResizeMode.CanResizeWithGrip,
            AllowsTransparency    = true,
            Background            = System.Windows.Media.Brushes.Transparent,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content               = new SetupView { DataContext = setupVm }
        };

        setupVm.SetupComplete += () =>
        {
            settings.SetupDone = true;
            settingsSvc.Save(settings);
            new MainWindow(vm).Show();
            setupWindow.Close();
        };

        setupWindow.Show();
    }
}
