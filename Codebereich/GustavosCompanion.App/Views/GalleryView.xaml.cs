using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GustavosCompanion.App.ViewModels;

namespace GustavosCompanion.App.Views;

public record GalleryItem(string Path, string DisplayDate, string Prompt = "");

public partial class GalleryView : UserControl
{
    private static readonly string ImagesDir = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "images");

    private List<GalleryItem> _allItems = [];

    private MainViewModel? VM => DataContext as MainViewModel;

    public GalleryView()
    {
        InitializeComponent();
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
            LoadImages();
    }

    private void LoadImages()
    {
        if (!Directory.Exists(ImagesDir))
        {
            _allItems = [];
            ApplyFilter();
            return;
        }

        _allItems = Directory.GetFiles(ImagesDir, "*.png")
            .OrderByDescending(File.GetLastWriteTime)
            .Select(p =>
            {
                var prompt  = "";
                var sidecar = System.IO.Path.ChangeExtension(p, ".json");
                if (File.Exists(sidecar))
                {
                    try
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(sidecar));
                        prompt = doc.RootElement.TryGetProperty("prompt", out var pe)
                            ? pe.GetString() ?? "" : "";
                    }
                    catch { }
                }
                return new GalleryItem(p, FormatDate(File.GetLastWriteTime(p)), prompt);
            })
            .ToList();

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var query = SearchBox?.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(query)
            ? _allItems
            : _allItems.Where(i =>
                i.Prompt.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                i.DisplayDate.Contains(query, StringComparison.OrdinalIgnoreCase))
              .ToList();

        if (filtered.Count == 0)
        {
            ShowEmpty(string.IsNullOrWhiteSpace(query) ? null : $"Keine Bilder gefunden: \"{query}\"");
            return;
        }

        GalleryItems.ItemsSource = filtered;
        var total = _allItems.Count;
        CountLabel.Text = filtered.Count == total
            ? $"· {total} Bild{(total == 1 ? "" : "er")}"
            : $"· {filtered.Count} / {total} Bilder";
        EmptyPanel.Visibility    = Visibility.Collapsed;
        GalleryScroll.Visibility = Visibility.Visible;
    }

    private void ShowEmpty(string? reason = null)
    {
        GalleryItems.ItemsSource = null;
        CountLabel.Text          = string.Empty;
        if (reason != null && FindName("EmptyPanel") is StackPanel sp)
        {
            // Update placeholder text when a filter yields no results
            foreach (var tb in sp.Children.OfType<TextBlock>())
            {
                if (tb.FontSize >= 14) { tb.Text = reason; break; }
            }
        }
        EmptyPanel.Visibility    = Visibility.Visible;
        GalleryScroll.Visibility = Visibility.Collapsed;
    }

    private static string FormatDate(DateTime dt) =>
        dt.ToString("dd.MM.yyyy HH:mm");

    // ── Event handlers ──────────────────────────────────────────────────────

    private void Refresh_Click(object sender, RoutedEventArgs e) => LoadImages();

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // Toggle placeholder visibility
        if (SearchPlaceholder != null)
            SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
                ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilter();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ImagesDir);
        Process.Start(new ProcessStartInfo(ImagesDir) { UseShellExecute = true });
    }

    private int _lightboxIndex = -1;
    private List<GalleryItem> _lightboxItems => _allItems;

    private void Card_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (sender is FrameworkElement fe && fe.DataContext is GalleryItem item)
            OpenLightbox(item);
    }

    private void OpenLightbox(GalleryItem item)
    {
        var idx = _lightboxItems.IndexOf(item);
        if (idx < 0) return;
        ShowLightboxAt(idx);
    }

    private void ShowLightboxAt(int idx)
    {
        if (idx < 0 || idx >= _lightboxItems.Count) return;
        _lightboxIndex = idx;
        var item = _lightboxItems[idx];
        if (!File.Exists(item.Path)) return;

        LightboxImage.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(item.Path));
        var caption = $"{idx + 1} / {_lightboxItems.Count}";
        if (!string.IsNullOrEmpty(item.Prompt))
            caption += $"\n{(item.Prompt.Length > 120 ? item.Prompt[..117] + "…" : item.Prompt)}";
        LightboxCaption.Text = caption;
        LightboxOverlay.Visibility = Visibility.Visible;
    }

    private void Lightbox_Close(object sender, RoutedEventArgs e)
    {
        LightboxOverlay.Visibility = Visibility.Collapsed;
        LightboxImage.Source = null;
        _lightboxIndex = -1;
    }

    // Allow keyboard navigation and Escape close while lightbox is open
    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (LightboxOverlay.Visibility == Visibility.Visible)
        {
            if (e.Key == System.Windows.Input.Key.Escape ||
                e.Key == System.Windows.Input.Key.Space)
            {
                LightboxOverlay.Visibility = Visibility.Collapsed;
                LightboxImage.Source = null;
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Left ||
                     e.Key == System.Windows.Input.Key.Up)
            {
                if (_lightboxIndex > 0) ShowLightboxAt(_lightboxIndex - 1);
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Right ||
                     e.Key == System.Windows.Input.Key.Down)
            {
                if (_lightboxIndex < _lightboxItems.Count - 1) ShowLightboxAt(_lightboxIndex + 1);
                e.Handled = true;
            }
        }
        base.OnPreviewKeyDown(e);
    }

    private void Lightbox_Prev(object sender, RoutedEventArgs e)
    {
        if (_lightboxIndex > 0)
            ShowLightboxAt(_lightboxIndex - 1);
    }

    private void Lightbox_Next(object sender, RoutedEventArgs e)
    {
        if (_lightboxIndex < _lightboxItems.Count - 1)
            ShowLightboxAt(_lightboxIndex + 1);
    }

    private void DeleteImage_Click(object sender, RoutedEventArgs e)
    {
        var path = (sender as FrameworkElement)?.Tag as string;
        if (path == null) return;
        try
        {
            if (File.Exists(path)) File.Delete(path);
            var sidecar = System.IO.Path.ChangeExtension(path, ".json");
            if (File.Exists(sidecar)) File.Delete(sidecar);
            LoadImages();
        }
        catch { /* file in use — ignore */ }
    }

    private void Card_RightClick(object sender, MouseButtonEventArgs e) => e.Handled = false;

    private void CM_Open_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string path && File.Exists(path))
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private void CM_CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string path)
            Clipboard.SetText(path);
    }

    private void CM_SetBackground_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string path && VM != null)
            _ = VM.SetBackgroundImageAsync(path);
    }

    private void CM_GenVariations_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is GalleryItem item && VM != null)
            _ = VM.GenerateVariationsAsync(item.Prompt, item.Path, count: 4);
    }
}
