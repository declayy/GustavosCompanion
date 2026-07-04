using GustavosCompanion.App.ViewModels;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace GustavosCompanion.App;

public partial class MainWindow : Window
{
    // P/Invoke for taskbar flash (3 blinks when AI finishes while window is unfocused)
    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO pfwi);

    // DWM rounded corners (Windows 11) — gives the borderless window soft corners
    // without AllowsTransparency (which is incompatible with the embedded Unity HwndHost).
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWCP_ROUND = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;   // FLASHW_TRAY=2 | FLASHW_TIMERNOFG=12
        public uint uCount;
        public uint dwTimeout;
    }

    private bool _wasGenerating;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;

        // Wire up character creator panel
        CharacterEditorControl.Init(vm, vm.CharSvc);
        CharacterEditorControl.ConfigSaved += _ =>
        {
            vm.ShowCharacterEditor = false;
        };
        CharacterEditorControl.CreationComplete += config =>
        {
            vm.IsCreationMode      = false;
            vm.ShowCharacterEditor = false;
        };

        // Flash taskbar when AI finishes while window is unfocused
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.IsGenerating)) return;
            if (!vm.IsGenerating && _wasGenerating && !IsActive)
                Dispatcher.BeginInvoke(FlashTaskbar);
            _wasGenerating = vm.IsGenerating;
        };

        // Extra flash when image is generated while minimized (images are fire-and-forget, not tracked by IsGenerating)
        vm.ImageGenerated += () =>
        {
            if (!IsActive)
                Dispatcher.BeginInvoke(FlashTaskbar);
        };

        SourceInitialized += (_, _) =>
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { /* pre-Win11 — square corners, no problem */ }
        };

        Loaded  += async (_, _) => await vm.CheckConnectionAsync();
        Closing += async (_, e) =>
        {
            e.Cancel = true; // defer close until backup finishes
            vm.SaveHistory();
            try { await vm.BackupDataAsync(silent: true).WaitAsync(TimeSpan.FromSeconds(8)); } catch { }
            vm.Dispose();
            System.Windows.Application.Current.Shutdown();
        };
    }

    private void FlashTaskbar()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var info = new FLASHWINFO
        {
            cbSize    = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd      = hwnd,
            dwFlags   = 2 | 12, // FLASHW_TRAY | FLASHW_TIMERNOFG
            uCount    = 3,
            dwTimeout = 0
        };
        FlashWindowEx(ref info);
    }

    public void StartCreationMode()
    {
        if (DataContext is MainViewModel vm)
        {
            vm.IsCreationMode      = true;
            vm.ShowCharacterEditor = true;
            vm.ShowSettings        = false;
            vm.ShowGallery         = false;
        }
        CharacterEditorControl.EnterCreationMode();
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void NavChat_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.ShowSettings        = false;
            vm.ShowGallery         = false;
            vm.ShowCharacterEditor = false;
        }
    }

    private void NavCharacter_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm) vm.OpenCharacterEditorCommand.Execute(null);
    }

    private void NavGallery_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.ShowGallery         = true;
            vm.ShowSettings        = false;
            vm.ShowCharacterEditor = false;
        }
    }

    private void NavSettings_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.ShowSettings        = true;
            vm.ShowGallery         = false;
            vm.ShowCharacterEditor = false;
        }
    }
}
