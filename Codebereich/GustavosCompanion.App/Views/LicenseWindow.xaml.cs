using GustavosCompanion.App.Services;
using GustavosCompanion.App.Services.License;
using System.Windows;
using System.Windows.Input;

namespace GustavosCompanion.App.Views;

public partial class LicenseWindow : Window
{
    private readonly SettingsService          _settingsSvc;
    private readonly CompanionLicenseService  _license = new();

    public LicenseWindow(SettingsService settingsSvc)
    {
        _settingsSvc = settingsSvc;
        InitializeComponent();

        // Show HWID so user can send it for manual activation
        HwidText.Text = CompanionLicenseService.GetHwid() ?? "nicht verfügbar";

        // Pre-fill saved key
        var settings = _settingsSvc.Load();
        if (!string.IsNullOrWhiteSpace(settings.LicenseKey))
        {
            KeyBox.Text = settings.LicenseKey;
            Loaded += async (_, _) => await TryAutoLoginAsync();
        }

        KeyBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Return) Activate_Click(this, new RoutedEventArgs());
        };
    }

    private async Task TryAutoLoginAsync()
    {
        var settings = _settingsSvc.Load();
        SetLoading(true);
        var result = await _license.ValidateAsync(settings.LicenseKey, settings.LicenseToken);
        if (result.IsValid)
        {
            PersistAndContinue(settings.LicenseKey, result);
        }
        else
        {
            SetLoading(false);
            ShowError(result.ErrorMessage ?? "Gespeicherte Lizenz ist nicht mehr gültig.");
        }
    }

    private async void Activate_Click(object sender, RoutedEventArgs e)
    {
        var key = KeyBox.Text.Trim();
        if (string.IsNullOrEmpty(key)) { ShowError("Bitte gib deinen Lizenz-Key ein."); return; }

        SetLoading(true);
        var result = await _license.ValidateAsync(key);
        SetLoading(false);

        if (result.IsValid)
        {
            PersistAndContinue(key, result);
        }
        else
        {
            ShowError(result.ErrorMessage ?? "Lizenz ungültig.");
        }
    }

    private void PersistAndContinue(string key, LicenseResult result)
    {
        var settings       = _settingsSvc.Load();
        settings.LicenseKey = key;
        if (!string.IsNullOrEmpty(result.Token))
            settings.LicenseToken = result.Token;
        _settingsSvc.Save(settings);

        // Signal the App that license was accepted, then open main window
        LicenseAccepted?.Invoke(result);
        Close();
    }

    public event Action<LicenseResult>? LicenseAccepted;

    private void ShowError(string msg)
    {
        ErrorText.Text = msg;
        ErrorBorder.Visibility = Visibility.Visible;
    }

    private void SetLoading(bool loading)
    {
        ActivateBtn.IsEnabled        = !loading;
        LoadingPanel.Visibility      = loading ? Visibility.Visible : Visibility.Collapsed;
        ErrorBorder.Visibility       = Visibility.Collapsed;
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) =>
        System.Windows.Application.Current.Shutdown();
}
