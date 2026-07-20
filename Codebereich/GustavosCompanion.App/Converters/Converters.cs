using GustavosCompanion.App.Models;
using GustavosCompanion.App.Services;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GustavosCompanion.App.Converters;

// int → Visibility: 0 = Visible, >0 = Collapsed  (for empty-state panels)
[ValueConversion(typeof(int), typeof(Visibility))]
public class ZeroToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is int i && i == 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

[ValueConversion(typeof(bool), typeof(Visibility))]
public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        value is Visibility.Visible;
}

[ValueConversion(typeof(bool), typeof(Visibility))]
public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        value is not Visibility.Visible;
}

[ValueConversion(typeof(bool), typeof(bool))]
public class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is not true;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => value is not true;
}

// True = user message → HorizontalAlignment.Right
[ValueConversion(typeof(bool), typeof(HorizontalAlignment))]
public class IsUserToAlignConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is true ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

// True = user message → purple brush / False = ai → card brush
[ValueConversion(typeof(bool), typeof(Brush))]
public class IsUserToBubbleBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush UserBrush  = new(Color.FromRgb(0x7C, 0x3A, 0xED));
    private static readonly SolidColorBrush AiBrush    = new(Color.FromRgb(0x1A, 0x1A, 0x2E));

    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is true ? UserBrush : AiBrush;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

[ValueConversion(typeof(bool), typeof(Brush))]
public class IsUserToTextBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush UserBrush = new(Color.FromRgb(0xF1, 0xF0, 0xFF));
    private static readonly SolidColorBrush AiBrush   = new(Color.FromRgb(0xE0, 0xDE, 0xFF));

    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is true ? UserBrush : AiBrush;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

[ValueConversion(typeof(bool), typeof(Thickness))]
public class IsUserToMarginConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is true ? new Thickness(80, 4, 12, 4) : new Thickness(12, 4, 80, 4);

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

[ValueConversion(typeof(SetupStatus), typeof(string))]
public class SetupStatusToIconConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is SetupStatus s ? s switch
        {
            SetupStatus.Ok       => "✅",
            SetupStatus.Failed   => "❌",
            SetupStatus.Checking => "⏳",
            SetupStatus.Fixing   => "🔧",
            _                    => "⬜"
        } : "⬜";

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

[ValueConversion(typeof(SetupStatus), typeof(Visibility))]
public class SetupStatusFailedToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is SetupStatus.Failed ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

[ValueConversion(typeof(string), typeof(Visibility))]
public class NonEmptyStringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is string s && !string.IsNullOrEmpty(s) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

/// Converts an absolute file path string to a frozen BitmapImage (for Image.Source binding).
[ValueConversion(typeof(string), typeof(ImageSource))]
public class PathToImageSourceConverter : IValueConverter
{
    public object? Convert(object value, Type t, object p, CultureInfo c)
    {
        if (value is not string path || !File.Exists(path)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource    = new Uri(path, UriKind.Absolute);
            bmp.CacheOption  = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

/// DateTime → smart German time string ("gerade" / "vor Xm" / "HH:mm" / "Gestern HH:mm" / "DD. MMM")
[ValueConversion(typeof(DateTime), typeof(string))]
public class SmartTimestampConverter : IValueConverter
{
    private static readonly CultureInfo _de = new("de-DE");

    public object Convert(object value, Type t, object p, CultureInfo c)
    {
        if (value is not DateTime dt) return string.Empty;
        var diff = DateTime.Now - dt;
        if (diff.TotalMinutes < 1)                        return "gerade";
        if (diff.TotalMinutes < 60)                       return $"vor {(int)diff.TotalMinutes} Min";
        if (dt.Date == DateTime.Today)                    return dt.ToString("HH:mm");
        if (dt.Date == DateTime.Today.AddDays(-1))        return "Gestern " + dt.ToString("HH:mm");
        return dt.ToString("dd. MMM HH:mm", _de);
    }

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

/// True → TaskbarItemProgressState.Indeterminate (pulsing bar while AI generates); False → None.
[ValueConversion(typeof(bool), typeof(System.Windows.Shell.TaskbarItemProgressState))]
public class BoolToTaskbarProgressConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is true
            ? System.Windows.Shell.TaskbarItemProgressState.Indeterminate
            : System.Windows.Shell.TaskbarItemProgressState.None;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

/// Maps EmotionState → a colored SolidColorBrush for the companion panel glow border.
[ValueConversion(typeof(EmotionState), typeof(Brush))]
public class EmotionToGlowBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush _happy     = Freeze(0xFF, 0xC8, 0x00); // warm gold
    private static readonly SolidColorBrush _thinking  = Freeze(0x00, 0xCC, 0xFF); // cyan
    private static readonly SolidColorBrush _talking   = Freeze(0x34, 0xD3, 0x99); // teal-green
    private static readonly SolidColorBrush _sad       = Freeze(0x66, 0x88, 0xBB); // steel blue
    private static readonly SolidColorBrush _angry     = Freeze(0xFF, 0x44, 0x44); // red
    private static readonly SolidColorBrush _excited   = Freeze(0xFF, 0x77, 0x00); // orange
    private static readonly SolidColorBrush _surprised = Freeze(0xFF, 0xBB, 0x33); // amber
    private static readonly SolidColorBrush _idle      = Freeze(0x3D, 0x3A, 0x6B); // idle purple

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var b2 = new SolidColorBrush(Color.FromRgb(r, g, b));
        b2.Freeze();
        return b2;
    }

    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is EmotionState e ? e switch
        {
            EmotionState.Happy     => _happy,
            EmotionState.Thinking  => _thinking,
            EmotionState.Talking   => _talking,
            EmotionState.Sad       => _sad,
            EmotionState.Angry     => _angry,
            EmotionState.Excited   => _excited,
            EmotionState.Surprised => _surprised,
            _                      => _idle,
        } : Brushes.Transparent;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

/// Returns 1.0 opacity when the reaction string matches the converter parameter, 0.3 otherwise.
/// Used to dim un-selected reaction buttons while keeping the active one bright.
[ValueConversion(typeof(string), typeof(double))]
public class ReactionOpacityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c)
    {
        var current  = value as string;
        var target   = p as string;
        if (string.IsNullOrEmpty(current)) return 0.35;  // no reaction yet → all dim
        return current == target ? 1.0 : 0.25;           // active → bright, others → very dim
    }
    public object ConvertBack(object v, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}

/// Like PathToImageSourceConverter but decodes at 160px width — memory-efficient for gallery thumbnails.
[ValueConversion(typeof(string), typeof(ImageSource))]
public class PathToThumbnailConverter : IValueConverter
{
    public object? Convert(object value, Type t, object p, CultureInfo c)
    {
        if (value is not string path || !File.Exists(path)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource       = new Uri(path, UriKind.Absolute);
            bmp.CacheOption     = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 160;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        throw new NotSupportedException();
}
