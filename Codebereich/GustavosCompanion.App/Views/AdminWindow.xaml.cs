using GustavosCompanion.App.Services;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GustavosCompanion.App.Views;

public partial class AdminWindow : Window
{
    private readonly DatabaseService _db;
    private int _selectedUserId    = -1;
    private int _selectedSessionId = -1;
    private List<DatabaseService.UserRecord>    _users    = [];
    private List<DatabaseService.SessionRecord> _sessions = [];
    private List<DatabaseService.MessageRecord> _messages = [];

    public AdminWindow(DatabaseService db)
    {
        InitializeComponent();
        _db = db;
        DbPathLabel.Text = _db.GetDbPath();
        LoadGlobalStats();
        LoadUsers();
    }

    // ── Data loading ──────────────────────────────────────────────────────────

    private void LoadGlobalStats()
    {
        var users    = _db.GetAllUsers();
        var totalMsg = _db.GetTotalMessageCount();
        GlobalStatsLabel.Text =
            $"Gesamt: {users.Count} Benutzer · {totalMsg} Nachrichten · DB: {_db.GetDbPath()}";
    }

    private void LoadUsers()
    {
        UserListPanel.Children.Clear();
        _users = _db.GetAllUsers();
        UserCountLabel.Text = $"{_users.Count} Benutzer";

        foreach (var user in _users)
            UserListPanel.Children.Add(BuildUserCard(user));
    }

    private void LoadSessions(int userId)
    {
        SessionListPanel.Children.Clear();
        _sessions = _db.GetSessionsForUser(userId);

        if (_sessions.Count == 0)
        {
            SessionListPanel.Children.Add(new TextBlock
            {
                Text      = "Keine Sessions",
                Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)),
                FontSize   = 11,
                Margin     = new Thickness(10, 12, 0, 0),
            });
            return;
        }

        // "All sessions" entry
        SessionListPanel.Children.Add(BuildSessionCard(
            new DatabaseService.SessionRecord(-1, "Alle", null, _sessions.Sum(s => s.MessageCount)),
            isAll: true));

        foreach (var s in _sessions)
            SessionListPanel.Children.Add(BuildSessionCard(s));
    }

    private void LoadMessages(int userId, int sessionId)
    {
        _selectedSessionId = sessionId;
        List<DatabaseService.MessageRecord> msgs;

        if (sessionId == -1)
        {
            msgs = _db.GetMessagesForUser(userId, limit: 1000);
            msgs = [.. msgs.AsEnumerable().Reverse()];
        }
        else
        {
            msgs = _db.GetMessagesForSession(sessionId);
        }

        _messages = msgs;
        ApplySearchFilter();

        var user = _users.FirstOrDefault(u => u.Id == userId);
        ChatHeaderLabel.Text = $"HWID: {user?.Hwid ?? "?"}";

        var sessLabel = sessionId == -1
            ? $"Alle Sessions ({_sessions.Count})"
            : $"Session #{sessionId}";

        ChatStatsLabel.Text = $"{msgs.Count} Nachrichten · {sessLabel}";
    }

    private void ApplySearchFilter()
    {
        var term = SearchBox.Text.Trim();
        var filtered = string.IsNullOrEmpty(term)
            ? _messages
            : _messages.Where(m => m.Content.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();

        ChatLogPanel.Children.Clear();
        foreach (var msg in filtered)
            ChatLogPanel.Children.Add(BuildMessageBubble(msg, term));

        Dispatcher.BeginInvoke(() => ChatScroller.ScrollToEnd(),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ── UI builders ───────────────────────────────────────────────────────────

    private Border BuildUserCard(DatabaseService.UserRecord user)
    {
        bool selected = user.Id == _selectedUserId;

        var card = new Border
        {
            Background      = new SolidColorBrush(selected
                ? Color.FromRgb(0x1A, 0x14, 0x30)
                : Color.FromRgb(0x0D, 0x0D, 0x1A)),
            BorderBrush     = new SolidColorBrush(selected
                ? Color.FromRgb(0x7C, 0x3A, 0xED)
                : Color.FromRgb(0x1E, 0x1E, 0x2E)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding         = new Thickness(10, 8, 10, 8),
            Cursor          = Cursors.Hand,
            Tag             = user.Id,
        };

        var panel = new StackPanel();

        panel.Children.Add(new TextBlock
        {
            Text       = user.Hwid.Length > 22 ? "…" + user.Hwid[^20..] : user.Hwid,
            Foreground = new SolidColorBrush(selected
                ? Color.FromRgb(0xA7, 0x8B, 0xFA)
                : Color.FromRgb(0xE0, 0xDE, 0xFF)),
            FontSize   = 11,
            FontFamily = new FontFamily("Consolas"),
            FontWeight = FontWeights.SemiBold,
        });

        panel.Children.Add(new TextBlock
        {
            Text       = $"{user.MessageCount} Msgs · {user.SessionCount} Sessions · {FormatDate(user.LastSeen)}",
            Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)),
            FontSize   = 10,
            Margin     = new Thickness(0, 2, 0, 0),
        });

        card.Child = panel;

        card.MouseLeftButtonDown += (_, _) =>
        {
            _selectedUserId = user.Id;
            LoadUsers();
            LoadSessions(user.Id);
        };

        return card;
    }

    private Border BuildSessionCard(DatabaseService.SessionRecord session, bool isAll = false)
    {
        bool selected = session.Id == _selectedSessionId;

        var card = new Border
        {
            Background      = new SolidColorBrush(selected
                ? Color.FromRgb(0x0A, 0x1A, 0x2E)
                : Color.FromRgb(0x0A, 0x0A, 0x14)),
            BorderBrush     = new SolidColorBrush(selected
                ? Color.FromRgb(0x06, 0xB6, 0xD4)
                : Color.FromRgb(0x1E, 0x1E, 0x2E)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding         = new Thickness(10, 7, 10, 7),
            Cursor          = Cursors.Hand,
        };

        var panel = new StackPanel();

        panel.Children.Add(new TextBlock
        {
            Text       = isAll ? "📋 Alle Sessions" : $"Session #{session.Id}",
            Foreground = new SolidColorBrush(selected
                ? Color.FromRgb(0x06, 0xB6, 0xD4)
                : Color.FromRgb(0xE0, 0xDE, 0xFF)),
            FontSize   = 11,
            FontWeight = isAll ? FontWeights.SemiBold : FontWeights.Normal,
        });

        if (!isAll)
        {
            panel.Children.Add(new TextBlock
            {
                Text       = $"{FormatDate(session.StartedAt)} · {session.MessageCount} Msgs",
                Foreground = new SolidColorBrush(Color.FromRgb(0x4B, 0x55, 0x63)),
                FontSize   = 10,
                Margin     = new Thickness(0, 1, 0, 0),
            });
        }
        else
        {
            panel.Children.Add(new TextBlock
            {
                Text       = $"{session.MessageCount} Nachrichten gesamt",
                Foreground = new SolidColorBrush(Color.FromRgb(0x4B, 0x55, 0x63)),
                FontSize   = 10,
                Margin     = new Thickness(0, 1, 0, 0),
            });
        }

        card.Child = panel;

        card.MouseLeftButtonDown += (_, _) =>
        {
            if (_selectedUserId < 0) return;
            LoadMessages(_selectedUserId, session.Id);
            LoadSessions(_selectedUserId); // refresh selection highlight
        };

        return card;
    }

    private static Border BuildMessageBubble(DatabaseService.MessageRecord msg, string highlight = "")
    {
        bool isUser = msg.Role == "user";

        var bubble = new Border
        {
            Background   = new SolidColorBrush(isUser
                ? Color.FromRgb(0x1E, 0x14, 0x38)
                : Color.FromRgb(0x11, 0x11, 0x22)),
            CornerRadius = new CornerRadius(7),
            Margin       = new Thickness(isUser ? 36 : 0, 2, isUser ? 0 : 36, 2),
            Padding      = new Thickness(10, 6, 10, 6),
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
        header.Children.Add(new TextBlock
        {
            Text       = isUser ? "👤 User" : "🤖 AI",
            Foreground = new SolidColorBrush(isUser
                ? Color.FromRgb(0x7C, 0x3A, 0xED)
                : Color.FromRgb(0x06, 0xB6, 0xD4)),
            FontSize   = 10,
            FontWeight = FontWeights.Bold,
            Margin     = new Thickness(0, 0, 8, 0),
        });
        header.Children.Add(new TextBlock
        {
            Text       = FormatDate(msg.Timestamp),
            Foreground = new SolidColorBrush(Color.FromRgb(0x4B, 0x55, 0x63)),
            FontSize   = 10,
        });
        if (msg.TokensEst > 0)
            header.Children.Add(new TextBlock
            {
                Text       = $" · ~{msg.TokensEst} Tok",
                Foreground = new SolidColorBrush(Color.FromRgb(0x37, 0x3C, 0x46)),
                FontSize   = 10,
            });

        // Content — highlight search term if present
        var content = BuildContentBlock(msg.Content, highlight,
            isUser ? Color.FromRgb(0xC4, 0xB5, 0xFD) : Color.FromRgb(0xD1, 0xD5, 0xDB));

        Grid.SetRow(header,  0);
        Grid.SetRow(content, 1);
        grid.Children.Add(header);
        grid.Children.Add(content);

        bubble.Child = grid;
        return bubble;
    }

    private static UIElement BuildContentBlock(string text, string highlight, Color fg)
    {
        if (string.IsNullOrEmpty(highlight))
            return new TextBlock
            {
                Text         = text,
                Foreground   = new SolidColorBrush(fg),
                FontSize     = 11,
                TextWrapping = TextWrapping.Wrap,
            };

        // Split text around search term for highlighting
        var tb    = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
        int start = 0;
        int idx;
        while ((idx = text.IndexOf(highlight, start, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            if (idx > start)
                tb.Inlines.Add(new System.Windows.Documents.Run(text[start..idx])
                    { Foreground = new SolidColorBrush(fg) });

            tb.Inlines.Add(new System.Windows.Documents.Run(text.Substring(idx, highlight.Length))
            {
                Background = new SolidColorBrush(Color.FromRgb(0xCA, 0xA1, 0x04)),
                Foreground = new SolidColorBrush(Colors.Black),
            });
            start = idx + highlight.Length;
        }
        if (start < text.Length)
            tb.Inlines.Add(new System.Windows.Documents.Run(text[start..])
                { Foreground = new SolidColorBrush(fg) });

        return tb;
    }

    // ── Event handlers ────────────────────────────────────────────────────────

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        LoadGlobalStats();
        LoadUsers();
        if (_selectedUserId >= 0)
            LoadSessions(_selectedUserId);
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedUserId < 0)
        {
            MessageBox.Show("Bitte zuerst einen Benutzer auswählen.", "Kein Benutzer", MessageBoxButton.OK);
            return;
        }

        var msgs = _selectedSessionId == -1
            ? _db.GetMessagesForUser(_selectedUserId, limit: 100_000)
            : _db.GetMessagesForSession(_selectedSessionId);

        var user = _users.FirstOrDefault(u => u.Id == _selectedUserId);
        var sb   = new StringBuilder();
        sb.AppendLine("timestamp,role,tokens_est,content");

        foreach (var m in msgs)
        {
            var escaped = $"\"{m.Content.Replace("\"", "\"\"")}\"";
            sb.AppendLine($"{m.Timestamp},{m.Role},{m.TokensEst},{escaped}");
        }

        var suffix = user?.Hwid is { Length: > 8 } h ? h[^8..] : "unknown";
        var path   = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            $"gc_chat_{suffix}_{DateTime.Now:yyyyMMdd_HHmm}.csv");

        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        MessageBox.Show($"Exportiert nach:\n{path}", "CSV Export", MessageBoxButton.OK);
    }

    private void DeleteUser_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedUserId < 0)
        {
            MessageBox.Show("Bitte zuerst einen Benutzer auswählen.", "Kein Benutzer", MessageBoxButton.OK);
            return;
        }
        var user = _users.FirstOrDefault(u => u.Id == _selectedUserId);
        var ans  = MessageBox.Show(
            $"Alle Daten für HWID …{user?.Hwid[^12..]} DAUERHAFT löschen?\n\nDiese Aktion kann nicht rückgängig gemacht werden.",
            "Benutzer löschen", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (ans == MessageBoxResult.Yes)
        {
            _db.DeleteUser(_selectedUserId);
            _selectedUserId    = -1;
            _selectedSessionId = -1;
            _messages          = [];
            _sessions          = [];
            ChatLogPanel.Children.Clear();
            SessionListPanel.Children.Clear();
            ChatHeaderLabel.Text = "← Benutzer & Session auswählen";
            ChatStatsLabel.Text  = "";
            LoadGlobalStats();
            LoadUsers();
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_messages.Count > 0)
            ApplySearchFilter();
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = "";
        SearchBox.Focus();
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string FormatDate(string iso)
    {
        if (DateTime.TryParse(iso, out var dt))
            return dt.ToLocalTime().ToString("dd.MM.yy HH:mm");
        return iso;
    }
}
