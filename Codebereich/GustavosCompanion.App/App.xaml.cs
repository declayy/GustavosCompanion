using GustavosCompanion.App.Controls;
using GustavosCompanion.App.Models;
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

        AppLogger.Initialize();
        AppLogger.Log.Information("GustavosCompanion starting up (v{Version})",
            System.Reflection.Assembly.GetExecutingAssembly().GetName().Version);

        // ── Global crash logging ──────────────────────────────────────────────
        DispatcherUnhandledException += (_, ex) =>
        {
            AppLogger.Log.Fatal(ex.Exception, "Unhandled Dispatcher exception");
            LogCrash("Dispatcher", ex.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            AppLogger.Log.Fatal(ex.ExceptionObject as Exception, "Unhandled AppDomain exception");
            LogCrash("AppDomain", ex.ExceptionObject as Exception);
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            AppLogger.Log.Error(ex.Exception, "Unobserved Task exception");
            LogCrash("Task", ex.Exception);
        };

        ShowLicenseWindowThenContinue(new SettingsService());
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppLogger.Log.Information("GustavosCompanion shutting down");
        AppLogger.CloseAndFlush();
        base.OnExit(e);
    }

    private static void LogCrash(string source, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
            File.AppendAllText(CrashLogPath,
                $"\n===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} [{source}] =====\n{ex}\n");
        }
        catch { }
    }

    // ── License ───────────────────────────────────────────────────────────
    private void ShowLicenseWindowThenContinue(SettingsService settingsSvc)
    {
        var licWin = new LicenseWindow(settingsSvc);
        licWin.LicenseAccepted += _ => ContinueAfterLicense(settingsSvc);
        licWin.Show();
    }

    // ── Main entry point after license ───────────────────────────────────
    private void ContinueAfterLicense(SettingsService settingsSvc)
    {
        var settings = settingsSvc.Load();
        var charSvc  = new CharacterService();
        var ollama   = new OllamaService();
        var vm       = new MainViewModel(ollama, settingsSvc, charSvc);

        if (!settings.SetupDone)
        {
            // First-ever launch: Ollama setup → character creator → main
            ShowSetupWindow(vm, settingsSvc, settings, charSvc);
        }
        else if (!settings.CharacterCreationDone)
        {
            // Setup done but character never created (e.g. existing user after update)
            _ = EnsureOllamaRunningAsync(settingsSvc);
            ShowCharacterCreatorWindow(vm, settingsSvc, settings, charSvc);
        }
        else
        {
            // Normal launch — everything already configured
            _ = EnsureOllamaRunningAsync(settingsSvc);
            new MainWindow(vm).Show();
        }
    }

    // ── Step 1: Ollama setup ──────────────────────────────────────────────
    private static void ShowSetupWindow(
        MainViewModel vm, SettingsService settingsSvc,
        CompanionSettings settings, CharacterService charSvc)
    {
        var setupVm = new SetupViewModel(new SetupService());

        var win = new Window
        {
            Title                 = "Gustavos Companion — Einrichtung",
            Width                 = 680, Height                = 620,
            MinWidth              = 560, MinHeight             = 480,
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
            win.Close();
            ShowCharacterCreatorWindow(vm, settingsSvc, settings, charSvc);
        };

        win.Show();
    }

    // ── Step 2: Character creator (runs inside MainWindow — Unity visible from the start) ──
    private static void ShowCharacterCreatorWindow(
        MainViewModel vm, SettingsService settingsSvc,
        CompanionSettings settings, CharacterService charSvc)
    {
        charSvc.Load();

        var mainWin = new MainWindow(vm);

        mainWin.CharacterEditorControl.CreationComplete += config =>
        {
            settings.CharacterCreationDone = true;
            settingsSvc.Save(settings);
        };

        mainWin.Show();
        mainWin.StartCreationMode();
    }

    // ── Background Ollama check ───────────────────────────────────────────
    private static async Task EnsureOllamaRunningAsync(SettingsService settingsSvc)
    {
        try
        {
            var svc = new SetupService { OllamaHost = settingsSvc.Load().OllamaHost };
            if (await svc.IsOllamaRunningAsync()) return;

            var exe = svc.FindOllamaExe();
            if (exe == null) return;

            svc.StartOllama(exe);

            for (int i = 0; i < 20; i++)
            {
                await Task.Delay(500);
                if (await svc.IsOllamaRunningAsync()) return;
            }
        }
        catch { }
    }
}
