using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Lorebook: keyword-triggered lore injection into the system prompt.
/// Inspired by SillyTavern's World Info / Lorebook system (the #1 killer feature for
/// AI companions and roleplay). Each entry has keywords — when any keyword appears in
/// the recent chat, the entry's content is injected into the system prompt automatically.
///
/// Use cases:
///   - Character facts ("Yukis Augen sind violett, ihr Haar schwarz-lila")
///   - World lore ("Die Stadt Nexus liegt in 2089 Neo-Tokyo")
///   - Relationship events ("Erster Kuss war am Strand von Kamakura")
///   - User facts that require more context ("Gustav ist Software-Entwickler bei X")
///
/// Persists to %AppData%\GustavosCompanion\lorebook.json (per installation).
/// Each character can have its own lorebook via CharacterId field.
/// </summary>
public sealed class LoreboookService
{
    // ── Entry model ───────────────────────────────────────────────────────────

    public sealed class LoreEntry
    {
        [JsonPropertyName("id")]       public string Id          { get; set; } = Guid.NewGuid().ToString("N")[..8];
        [JsonPropertyName("name")]     public string Name        { get; set; } = "";
        [JsonPropertyName("keys")]     public List<string> Keys  { get; set; } = [];
        [JsonPropertyName("content")]  public string Content     { get; set; } = "";
        [JsonPropertyName("enabled")]  public bool Enabled       { get; set; } = true;
        [JsonPropertyName("priority")] public int Priority       { get; set; } = 100;
        [JsonPropertyName("charId")]   public string? CharacterId { get; set; }
        // Scan strategy: "any" = trigger on any key match, "all" = all keys must match
        [JsonPropertyName("match")]    public string Match       { get; set; } = "any";
        // Where to insert in system prompt: "before" (top) or "after" (bottom)
        [JsonPropertyName("position")] public string Position    { get; set; } = "after";
    }

    // ── State ─────────────────────────────────────────────────────────────────

    private static readonly string DefaultPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "lorebook.json");

    private readonly string _path;
    private List<LoreEntry> _entries = [];
    private readonly object _lock = new();

    private static readonly JsonSerializerOptions _opts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public LoreboookService(string? path = null)
    {
        _path = path ?? DefaultPath;
        Load();
    }

    // ── Public API ────────────────────────────────────────────────────────────

    public IReadOnlyList<LoreEntry> GetEntries()
    {
        lock (_lock) return [.. _entries];
    }

    public void AddOrUpdate(LoreEntry entry)
    {
        lock (_lock)
        {
            var idx = _entries.FindIndex(e => e.Id == entry.Id);
            if (idx >= 0) _entries[idx] = entry;
            else          _entries.Add(entry);
        }
        Save();
    }

    public void Remove(string id)
    {
        lock (_lock) { _entries.RemoveAll(e => e.Id == id); }
        Save();
    }

    public void Clear()
    {
        lock (_lock) { _entries.Clear(); }
        Save();
    }

    /// <summary>
    /// Scans the last <paramref name="scanDepth"/> messages for keyword matches.
    /// Returns two prompt blocks (before/after) to be injected into the system prompt.
    /// Entries are sorted by Priority descending (higher = injected first / more important).
    /// </summary>
    public (string Before, string After) BuildInjection(
        IEnumerable<string> recentMessages,
        int scanDepth = 30,
        string? characterId = null)
    {
        List<LoreEntry> entries;
        lock (_lock) { entries = [.. _entries]; }

        if (entries.Count == 0) return (string.Empty, string.Empty);

        // Build scan corpus from recent messages
        var corpus = string.Join(" ", recentMessages.TakeLast(scanDepth)).ToLowerInvariant();

        var matched = new List<LoreEntry>();
        foreach (var entry in entries)
        {
            if (!entry.Enabled) continue;
            if (characterId != null && entry.CharacterId != null && entry.CharacterId != characterId)
                continue;
            if (entry.Keys.Count == 0 || string.IsNullOrWhiteSpace(entry.Content))
                continue;

            bool matches = entry.Match == "all"
                ? entry.Keys.All(k => MatchesKeyword(corpus, k))
                : entry.Keys.Any(k => MatchesKeyword(corpus, k));

            if (matches) matched.Add(entry);
        }

        if (matched.Count == 0) return (string.Empty, string.Empty);

        var before = new StringBuilder();
        var after  = new StringBuilder();

        foreach (var e in matched.OrderByDescending(e => e.Priority))
        {
            var target = e.Position == "before" ? before : after;
            target.AppendLine(e.Content);
        }

        return (
            before.Length > 0 ? before.ToString().TrimEnd() : string.Empty,
            after.Length  > 0 ? after.ToString().TrimEnd()  : string.Empty
        );
    }

    /// <summary>
    /// Shortcut: checks if a specific keyword appears in recent messages.
    /// Used by the AI to decide if lore is currently relevant.
    /// </summary>
    public bool IsKeywordActive(string keyword, IEnumerable<string> recentMessages, int depth = 20)
    {
        var corpus = string.Join(" ", recentMessages.TakeLast(depth)).ToLowerInvariant();
        return MatchesKeyword(corpus, keyword);
    }

    // ── Persistence ───────────────────────────────────────────────────────────

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var json = File.ReadAllText(_path);
            lock (_lock)
                _entries = JsonSerializer.Deserialize<List<LoreEntry>>(json, _opts) ?? [];
        }
        catch { lock (_lock) { _entries = []; } }
    }

    private void Save()
    {
        try
        {
            List<LoreEntry> snapshot;
            lock (_lock) { snapshot = [.. _entries]; }
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, _opts));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static bool MatchesKeyword(string corpus, string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return false;
        var lower = keyword.ToLowerInvariant().Trim();
        // Whole-word match when keyword has no spaces; substring match for phrases
        if (!lower.Contains(' '))
        {
            // Use word boundary check: char before/after must be non-word or start/end
            int idx = corpus.IndexOf(lower, StringComparison.Ordinal);
            while (idx >= 0)
            {
                bool prevOk = idx == 0 || !char.IsLetterOrDigit(corpus[idx - 1]);
                bool nextOk = idx + lower.Length >= corpus.Length || !char.IsLetterOrDigit(corpus[idx + lower.Length]);
                if (prevOk && nextOk) return true;
                idx = corpus.IndexOf(lower, idx + 1, StringComparison.Ordinal);
            }
            return false;
        }
        // Phrase match: simple contains
        return corpus.Contains(lower, StringComparison.Ordinal);
    }
}
