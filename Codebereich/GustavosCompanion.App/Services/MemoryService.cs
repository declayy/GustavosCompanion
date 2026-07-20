using GustavosCompanion.App.Models;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GustavosCompanion.App.Services;

public sealed class MemoryEntry
{
    [JsonPropertyName("f")] public string Fact      { get; set; } = "";
    [JsonPropertyName("t")] public DateTime When    { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("w")] public int Weight       { get; set; } = 1;
}

public sealed class MemoryService
{
    private readonly string _path;
    private List<MemoryEntry> _entries = [];
    private readonly object _lock = new();
    private static readonly JsonSerializerOptions _opts = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public MemoryService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GustavosCompanion");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "memory.json");
        Load();
    }

    // ── Public API ────────────────────────────────────────────────────────────

    public int Count { get { lock (_lock) { return _entries.Count; } } }

    /// <summary>
    /// Inject the most recent memories as a system-prompt block.
    /// Returns empty string when no memories exist yet.
    /// </summary>
    public string BuildContextBlock(int maxEntries = 30)
    {
        List<MemoryEntry> snapshot;
        lock (_lock) { snapshot = [.. _entries]; }

        if (snapshot.Count == 0) return string.Empty;

        // Prune: entries older than 90 days with weight=1 are considered stale
        var cutoff = DateTime.UtcNow.AddDays(-90);

        var recent = snapshot
            .Where(e => e.Weight > 1 || e.When > cutoff)
            .OrderByDescending(e => e.Weight * 2.0 - (DateTime.UtcNow - e.When).TotalDays * 0.1)
            .Take(maxEntries);

        var sb = new StringBuilder("GEDÄCHTNIS (was du über den Nutzer weißt):\n");
        foreach (var e in recent)
            sb.Append("• ").AppendLine(e.Fact);
        return sb.ToString();
    }

    /// <summary>
    /// After a conversation turn: let the LLM extract new facts and store them.
    /// Fire-and-forget — never throws, never blocks the chat.
    /// </summary>
    public async Task ExtractAndStoreAsync(
        string userMsg,
        string botResponse,
        OllamaService ollama,
        CompanionSettings settings,
        CancellationToken ct = default)
    {
        try
        {
            var prompt =
                "Extrahiere 0–3 wichtige, dauerhaft nützliche Fakten über den NUTZER aus diesem Gespräch.\n" +
                "Merke: Hobbys, Beruf, Projekte, Vorlieben, Abneigungen, Gewohnheiten, Ziele, Namen, Orte.\n" +
                "NICHT merken: allgemeine Wissensfragen, Wetterinfos, triviale Smalltalk-Passagen.\n" +
                "Formuliere jeden Fakt als vollständigen Satz über den Nutzer.\n" +
                "Antworte NUR mit einem JSON-Array, z.B. [\"Arbeitet als C#-Entwickler\",\"Mag keine Spoiler\"]. " +
                "Leeres Array [] wenn wirklich keine neuen Nutzereigenschaften erkennbar.\n\n" +
                $"Nutzer: {userMsg}\nAssistent: {botResponse}";

            var raw = await ollama.GenerateAsync(prompt, settings, ct);
            if (string.IsNullOrWhiteSpace(raw)) return;

            // Extract JSON array from raw response (model may wrap it in text)
            var start = raw.IndexOf('[');
            var end   = raw.LastIndexOf(']');
            if (start < 0 || end <= start) return;

            var json  = raw[start..(end + 1)];
            var facts = JsonSerializer.Deserialize<List<string>>(json);
            if (facts == null || facts.Count == 0) return;

            lock (_lock)
            {
                foreach (var fact in facts)
                {
                    var trimmed = fact.Trim();
                    if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length < 4) continue;

                    // Reinforce existing similar memories instead of duplicating
                    var existing = FindSimilarNoLock(trimmed);
                    if (existing != null)
                    {
                        existing.Weight = Math.Min(10, existing.Weight + 1);
                        existing.When   = DateTime.UtcNow;
                        continue;
                    }
                    _entries.Add(new MemoryEntry { Fact = trimmed, When = DateTime.UtcNow, Weight = 1 });
                }

                // Cap at 200 entries — remove lowest-weight oldest first
                if (_entries.Count > 200)
                    _entries = [.. _entries.OrderByDescending(e => e.Weight).ThenByDescending(e => e.When).Take(200)];
            }

            Save();
        }
        catch { /* memory extraction must never crash */ }
    }

    public IReadOnlyList<MemoryEntry> GetEntries()
    {
        lock (_lock)
            return [.. _entries.OrderByDescending(e => e.Weight * 2 - (DateTime.UtcNow - e.When).TotalDays * 0.05)];
    }

    /// Immediately stores a fact without LLM extraction — used for [MEMORY: ...] inline commands.
    public void DirectStore(string fact)
    {
        fact = fact.Trim();
        if (string.IsNullOrWhiteSpace(fact) || fact.Length < 4) return;
        lock (_lock)
        {
            var existing = FindSimilarNoLock(fact);
            if (existing != null) { existing.Weight = Math.Min(10, existing.Weight + 1); existing.When = DateTime.UtcNow; }
            else _entries.Add(new MemoryEntry { Fact = fact, When = DateTime.UtcNow, Weight = 2 }); // weight=2 = explicitly tagged
        }
        Save();
    }

    public void DeleteEntry(MemoryEntry entry)
    {
        lock (_lock) { _entries.Remove(entry); }
        Save();
    }

    public void Clear()
    {
        lock (_lock) { _entries.Clear(); }
        Save();
    }

    /// <summary>
    /// Merges a list of facts into memory. Existing similar facts are reinforced, new ones are added.
    /// Returns the number of new entries added.
    /// </summary>
    public int BulkImport(IEnumerable<string> facts)
    {
        int added = 0;
        lock (_lock)
        {
            foreach (var fact in facts)
            {
                var trimmed = fact.Trim();
                if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length < 4) continue;
                var existing = FindSimilarNoLock(trimmed);
                if (existing != null)
                {
                    existing.Weight = Math.Min(10, existing.Weight + 1);
                    continue;
                }
                _entries.Add(new MemoryEntry { Fact = trimmed, When = DateTime.UtcNow, Weight = 1 });
                added++;
            }
            if (added > 0 && _entries.Count > 200)
                _entries = [.. _entries.OrderByDescending(e => e.Weight).ThenByDescending(e => e.When).Take(200)];
        }
        if (added > 0) Save();
        return added;
    }

    /// <summary>Export all entries as a JSON array of fact strings.</summary>
    public string ExportJson()
    {
        var facts = _entries
            .OrderByDescending(e => e.Weight)
            .ThenByDescending(e => e.When)
            .Select(e => e.Fact)
            .ToList();
        return JsonSerializer.Serialize(facts, new JsonSerializerOptions { WriteIndented = true });
    }

    // ── Private ───────────────────────────────────────────────────────────────

    private MemoryEntry? FindSimilarNoLock(string fact)
    {
        var lower = fact.ToLowerInvariant();
        var words = lower.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var e in _entries)
        {
            var el = e.Fact.ToLowerInvariant();
            if (el == lower) return e;
            // ≥80% word overlap → treat as the same fact
            if (words.Length > 1)
            {
                int hits = words.Count(w => el.Contains(w));
                if (hits >= words.Length * 0.8) return e;
            }
        }
        return null;
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var json = File.ReadAllText(_path);
            lock (_lock)
                _entries = JsonSerializer.Deserialize<List<MemoryEntry>>(json, _opts) ?? [];
        }
        catch { lock (_lock) { _entries = []; } }
    }

    public void Save()
    {
        try
        {
            List<MemoryEntry> snapshot;
            lock (_lock) { snapshot = [.. _entries]; }
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, _opts));
            File.Move(tmp, _path, overwrite: true);
        }
        catch { }
    }
}
