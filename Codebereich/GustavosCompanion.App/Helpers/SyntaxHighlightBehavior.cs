using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace GustavosCompanion.App.Helpers;

/// Attached behavior that rebuilds a TextBlock's Inlines with syntax-colored Runs.
/// Multi-line code automatically gets left-aligned line number gutter.
/// Usage: helpers:SyntaxHighlightBehavior.Code="{Binding Text}"
///        helpers:SyntaxHighlightBehavior.Lang="{Binding Language}"
public static class SyntaxHighlightBehavior
{
    public static readonly DependencyProperty CodeProperty =
        DependencyProperty.RegisterAttached(
            "Code", typeof(string), typeof(SyntaxHighlightBehavior),
            new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty LangProperty =
        DependencyProperty.RegisterAttached(
            "Lang", typeof(string), typeof(SyntaxHighlightBehavior),
            new PropertyMetadata(string.Empty, OnChanged));

    public static string GetCode(TextBlock t) => (string)t.GetValue(CodeProperty);
    public static void   SetCode(TextBlock t, string v) => t.SetValue(CodeProperty, v);
    public static string GetLang(TextBlock t) => (string)t.GetValue(LangProperty);
    public static void   SetLang(TextBlock t, string v) => t.SetValue(LangProperty, v);

    // Dim purple for line number gutter — frozen once at startup
    static readonly SolidColorBrush _lineNumBrush;
    static SyntaxHighlightBehavior()
    {
        var c = (Color)ColorConverter.ConvertFromString("#3A3560");
        _lineNumBrush = new SolidColorBrush(c);
        _lineNumBrush.Freeze();
    }

    static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs _)
    {
        if (d is not TextBlock tb) return;
        var code = GetCode(tb);
        var lang = GetLang(tb) ?? string.Empty;
        if (code is null) return;

        tb.Inlines.Clear();

        var spans      = SyntaxHighlighter.Highlight(code, lang);
        bool multiline = code.Contains('\n');

        if (multiline)
        {
            int line = 1;
            tb.Inlines.Add(new Run(LinePrefix(line)) { Foreground = _lineNumBrush });

            foreach (var span in spans)
            {
                var parts = span.Text.Split('\n');
                var brush = Brush(span.Color);
                for (int i = 0; i < parts.Length; i++)
                {
                    if (parts[i].Length > 0)
                        tb.Inlines.Add(new Run(parts[i]) { Foreground = brush });
                    if (i < parts.Length - 1)
                    {
                        line++;
                        tb.Inlines.Add(new Run('\n' + LinePrefix(line)) { Foreground = _lineNumBrush });
                    }
                }
            }
        }
        else
        {
            foreach (var span in spans)
                tb.Inlines.Add(new Run(span.Text) { Foreground = Brush(span.Color) });
        }
    }

    static string LinePrefix(int n) => $"{n,3} │ ";

    // Frozen brush cache — created once per color hex, shared across all code blocks
    static readonly Dictionary<string, SolidColorBrush> _cache = new();

    static SolidColorBrush Brush(string hex)
    {
        if (!_cache.TryGetValue(hex, out var b))
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            b = new SolidColorBrush(c);
            b.Freeze();
            _cache[hex] = b;
        }
        return b;
    }
}
