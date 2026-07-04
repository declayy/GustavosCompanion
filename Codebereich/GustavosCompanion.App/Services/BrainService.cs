using Microsoft.Data.Sqlite;
using System.IO;

namespace GustavosCompanion.App.Services;

/// Long-term semantic memory — the AI's "brain".
/// Stores facts with embeddings in SQLite (brain.db) and recalls the most RELEVANT ones
/// for a given query via cosine similarity. Unlike the recency-based MemoryService, this
/// surfaces what actually matters to the current message — the core of "getting smarter".
/// Engine-independent: survives the WPF→Unreal move (the front-end just calls Recall/Remember).
public sealed class BrainService : IDisposable
{
    private static readonly string DbPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "brain.db");

    private readonly SqliteConnection _conn;
    private readonly EmbeddingService _embed;
    private bool _ready;
    private bool _disposed;

    // In-memory mirror of (id, fact, vector, weight) for fast cosine scan.
    private readonly List<(long Id, string Fact, float[] Vec, int Weight)> _cache = [];
    private readonly object _lock = new();

    public bool Ready => _ready;
    public int  Count { get { lock (_lock) { return _cache.Count; } } }

    public BrainService(EmbeddingService embed)
    {
        _embed = embed;
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        _conn = new SqliteConnection($"Data Source={DbPath};");
    }

    public void Initialize()
    {
        try
        {
            _conn.Open();
            using (var wal = _conn.CreateCommand())
            {
                wal.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
                wal.ExecuteNonQuery();
            }
            using (var cmd = _conn.CreateCommand())
            {
                cmd.CommandText = @"
                    CREATE TABLE IF NOT EXISTS memories (
                        id        INTEGER PRIMARY KEY,
                        fact      TEXT NOT NULL,
                        embedding BLOB,
                        weight    INTEGER NOT NULL DEFAULT 1,
                        created   TEXT NOT NULL,
                        last_used TEXT
                    );";
                cmd.ExecuteNonQuery();
            }
            LoadCache();
            _ready = true;
        }
        catch { _ready = false; }
    }

    private void LoadCache()
    {
        lock (_lock)
        {
            _cache.Clear();
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "SELECT id, fact, embedding, weight FROM memories";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(2)) continue;
                var blob = (byte[])r["embedding"];
                _cache.Add((r.GetInt64(0), r.GetString(1), BytesToFloats(blob), r.GetInt32(3)));
            }
        }
    }

    /// Embed + store a fact. Reinforces (and skips) a near-duplicate (cosine ≥ 0.93).
    /// Returns true if a genuinely new memory was added.
    public async Task<bool> RememberAsync(string fact, CancellationToken ct = default)
    {
        if (!_ready) return false;
        fact = fact?.Trim() ?? "";
        if (fact.Length < 4) return false;

        // Cheap pre-check: already stored verbatim → skip the embedding call entirely.
        lock (_lock)
        {
            if (_cache.Any(m => string.Equals(m.Fact, fact, StringComparison.OrdinalIgnoreCase)))
                return false;
        }

        var vec = await _embed.EmbedAsync(fact, ct);
        if (vec == null) return false;

        lock (_lock)
        {
            foreach (var m in _cache)
            {
                if (Cosine(m.Vec, vec) >= 0.93f) { ReinforceDb(m.Id); return false; }
            }
        }

        var now = DateTime.UtcNow.ToString("O");
        long id;
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText =
                "INSERT INTO memories (fact, embedding, weight, created, last_used) " +
                "VALUES ($f,$e,1,$c,$c); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$f", fact);
            cmd.Parameters.AddWithValue("$e", FloatsToBytes(vec));
            cmd.Parameters.AddWithValue("$c", now);
            id = Convert.ToInt64(cmd.ExecuteScalar());
        }
        catch { return false; }

        lock (_lock) { _cache.Add((id, fact, vec, 1)); }
        return true;
    }

    /// Recall the top-K most semantically relevant facts for a query.
    /// minScore filters out weakly-related memories so the prompt stays focused.
    public async Task<List<string>> RecallAsync(
        string query, int topK = 8, float minScore = 0.35f, CancellationToken ct = default)
    {
        if (!_ready || string.IsNullOrWhiteSpace(query)) return [];
        var qvec = await _embed.EmbedAsync(query, ct);
        if (qvec == null) return [];

        List<(string Fact, float Score, long Id)> scored;
        lock (_lock)
        {
            scored = _cache
                .Select(m => (m.Fact, Score: Cosine(m.Vec, qvec) + (m.Weight - 1) * 0.01f, m.Id))
                .Where(x => x.Score >= minScore)
                .OrderByDescending(x => x.Score)
                .Take(topK)
                .ToList();
        }
        foreach (var s in scored) ReinforceDb(s.Id);
        return scored.Select(s => s.Fact).ToList();
    }

    /// One-time migration: pull existing facts from the JSON MemoryService into the brain.
    public async Task ImportFactsAsync(IEnumerable<string> facts, CancellationToken ct = default)
    {
        foreach (var f in facts)
        {
            if (ct.IsCancellationRequested) return;
            await RememberAsync(f, ct);
        }
    }

    private void ReinforceDb(long id)
    {
        try
        {
            using var cmd = _conn.CreateCommand();
            cmd.CommandText = "UPDATE memories SET weight = MIN(weight + 1, 100), last_used = $t WHERE id = $id";
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        catch { }
        lock (_lock)
        {
            for (int i = 0; i < _cache.Count; i++)
                if (_cache[i].Id == id)
                { var c = _cache[i]; _cache[i] = (c.Id, c.Fact, c.Vec, Math.Min(c.Weight + 1, 100)); break; }
        }
    }

    // ── Vector helpers ──────────────────────────────────────────────────────────
    private static float Cosine(float[] a, float[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return 0f;
        double dot = 0, na = 0, nb = 0;
        for (int i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        if (na == 0 || nb == 0) return 0f;
        return (float)(dot / (Math.Sqrt(na) * Math.Sqrt(nb)));
    }

    private static byte[] FloatsToBytes(float[] v)
    {
        var b = new byte[v.Length * 4];
        Buffer.BlockCopy(v, 0, b, 0, b.Length);
        return b;
    }

    private static float[] BytesToFloats(byte[] b)
    {
        var v = new float[b.Length / 4];
        Buffer.BlockCopy(b, 0, v, 0, b.Length);
        return v;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _conn.Dispose(); } catch { }
    }
}
