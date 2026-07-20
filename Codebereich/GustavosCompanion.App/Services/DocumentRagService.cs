using Microsoft.Data.Sqlite;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace GustavosCompanion.App.Services;

/// <summary>
/// RAG (Retrieval-Augmented Generation) pipeline for documents.
/// Loads TXT / MD / CSV / LOG files, splits into overlapping chunks,
/// embeds via mxbai-embed-large (Ollama), stores in SQLite.
/// On each user message the top-K most relevant chunks are injected
/// into the system context — giving the AI access to an unlimited
/// knowledge base at $0 cost.
///
/// PDF support: place PdfPig.dll in the app dir — the service detects it
/// at runtime; plain text extraction works out of the box otherwise.
/// </summary>
public sealed class DocumentRagService : IDisposable
{
    private static readonly string DbPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "rag_docs.db");

    private const int ChunkSize    = 800;  // characters per chunk
    private const int ChunkOverlap = 150;  // overlap to preserve sentence context

    private readonly SqliteConnection _conn;
    private readonly EmbeddingService _embed;
    private bool _ready;
    private bool _disposed;

    // Fast recall cache: (docId, chunkIdx, text, vector)
    private readonly List<(long Id, string Text, float[] Vec)> _cache = [];
    private readonly SemaphoreSlim _lock = new(1, 1);

    public bool Ready => _ready;
    public int  ChunkCount { get; private set; }

    public event Action<string>? Progress;

    public DocumentRagService(EmbeddingService embed)
    {
        _embed = embed;
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        _conn = new SqliteConnection($"Data Source={DbPath};");
    }

    // ── Init ──────────────────────────────────────────────────────────────────

    public void Initialize()
    {
        try
        {
            _conn.Open();
            ExecNonQuery("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
            ExecNonQuery(@"
                CREATE TABLE IF NOT EXISTS documents (
                    id          INTEGER PRIMARY KEY,
                    path        TEXT NOT NULL,
                    filename    TEXT NOT NULL,
                    imported_at TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS chunks (
                    id          INTEGER PRIMARY KEY,
                    doc_id      INTEGER NOT NULL REFERENCES documents(id) ON DELETE CASCADE,
                    chunk_idx   INTEGER NOT NULL,
                    text        TEXT NOT NULL,
                    embedding   BLOB
                );
                CREATE INDEX IF NOT EXISTS idx_chunks_doc ON chunks(doc_id);");
            LoadCache();
            _ready = true;
        }
        catch (Exception ex)
        {
            AppLogger.ForLlm("rag").Warning(ex, "DocumentRagService: init failed");
            _ready = false;
        }
    }

    // ── Import ────────────────────────────────────────────────────────────────

    /// Import a document file. Returns number of new chunks stored.
    public async Task<int> ImportDocumentAsync(string filePath, CancellationToken ct = default)
    {
        if (!_ready || !File.Exists(filePath)) return 0;

        var ext      = Path.GetExtension(filePath).ToLowerInvariant();
        var filename = Path.GetFileName(filePath);

        // Read text
        string? text = ext switch
        {
            ".txt" or ".md" or ".log" or ".csv" or ".json" or ".xml" or ".yaml" or ".yml"
                => await File.ReadAllTextAsync(filePath, Encoding.UTF8, ct),
            ".pdf" => TryReadPdf(filePath),
            _      => null,
        };

        if (string.IsNullOrWhiteSpace(text))
        {
            Progress?.Invoke($"⚠ Datei nicht lesbar oder leer: {filename}");
            return 0;
        }

        // Remove duplicate document (re-import = full refresh)
        await RemoveDocumentAsync(filePath, ct);

        // Insert document record
        long docId;
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText =
                "INSERT INTO documents (path, filename, imported_at) VALUES ($p,$n,$t); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$p", filePath);
            cmd.Parameters.AddWithValue("$n", filename);
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O"));
            docId = Convert.ToInt64(cmd.ExecuteScalar());
        }

        // Chunk + embed
        var chunks  = SplitIntoChunks(text);
        int stored  = 0;

        for (int i = 0; i < chunks.Count && !ct.IsCancellationRequested; i++)
        {
            var chunk = chunks[i];
            Progress?.Invoke($"📄 {filename}: Chunk {i + 1}/{chunks.Count} …");

            var vec = await _embed.EmbedAsync(chunk, ct);

            using var cmd = _conn.CreateCommand();
            cmd.CommandText =
                "INSERT INTO chunks (doc_id, chunk_idx, text, embedding) VALUES ($d,$i,$t,$e); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$d", docId);
            cmd.Parameters.AddWithValue("$i", i);
            cmd.Parameters.AddWithValue("$t", chunk);
            cmd.Parameters.AddWithValue("$e", vec != null ? FloatsToBytes(vec) : DBNull.Value);
            var chunkId = Convert.ToInt64(cmd.ExecuteScalar());

            if (vec != null)
            {
                await _lock.WaitAsync(ct);
                try { _cache.Add((chunkId, chunk, vec)); }
                finally { _lock.Release(); }
            }
            stored++;
        }

        ChunkCount = _cache.Count;
        Progress?.Invoke($"✓ {filename}: {stored} Chunks importiert, {chunks.Count} gesamt.");
        return stored;
    }

    /// Remove all chunks for a given file path (for re-import).
    public async Task RemoveDocumentAsync(string filePath, CancellationToken ct = default)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id FROM documents WHERE path = $p";
        cmd.Parameters.AddWithValue("$p", filePath);
        var ids = new List<long>();
        using (var r = cmd.ExecuteReader())
            while (r.Read()) ids.Add(r.GetInt64(0));

        foreach (var id in ids)
        {
            ExecNonQuery($"DELETE FROM chunks WHERE doc_id = {id}");
            ExecNonQuery($"DELETE FROM documents WHERE id = {id}");
        }

        await _lock.WaitAsync(ct);
        try
        {
            // Remove from cache by looking up doc's chunk ids — just reload fully
            LoadCache();
        }
        finally { _lock.Release(); }
    }

    /// List all imported documents.
    public List<(string Path, string Filename, string ImportedAt, int ChunkCount)> ListDocuments()
    {
        var result = new List<(string, string, string, int)>();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = @"
            SELECT d.path, d.filename, d.imported_at, COUNT(c.id) as cnt
            FROM documents d
            LEFT JOIN chunks c ON c.doc_id = d.id
            GROUP BY d.id ORDER BY d.imported_at DESC";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            result.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3)));
        return result;
    }

    // ── Recall ────────────────────────────────────────────────────────────────

    /// Return top-K most relevant document chunks for a query.
    /// Returns empty list if no documents are imported or query is empty.
    public async Task<List<string>> RecallAsync(
        string query, int topK = 5, float minScore = 0.30f, CancellationToken ct = default)
    {
        if (!_ready || string.IsNullOrWhiteSpace(query)) return [];

        await _lock.WaitAsync(ct);
        int cacheCount;
        try { cacheCount = _cache.Count; }
        finally { _lock.Release(); }

        if (cacheCount == 0) return [];

        var qvec = await _embed.EmbedAsync(query, ct);
        if (qvec == null) return [];

        await _lock.WaitAsync(ct);
        try
        {
            return _cache
                .Select(c => (c.Text, Score: Cosine(c.Vec, qvec)))
                .Where(x => x.Score >= minScore)
                .OrderByDescending(x => x.Score)
                .Take(topK)
                .Select(x => x.Text)
                .ToList();
        }
        finally { _lock.Release(); }
    }

    // ── Chunking ──────────────────────────────────────────────────────────────

    private static List<string> SplitIntoChunks(string text)
    {
        // Normalize whitespace
        text = Regex.Replace(text, @"\r\n|\r", "\n");
        text = Regex.Replace(text, @"\n{3,}", "\n\n");

        // Split on double-newline (paragraph) boundaries first
        var paragraphs = text.Split(["\n\n"], StringSplitOptions.RemoveEmptyEntries);
        var chunks      = new List<string>();
        var current     = new StringBuilder();

        foreach (var para in paragraphs)
        {
            var trimmed = para.Trim();
            if (trimmed.Length == 0) continue;

            if (current.Length + trimmed.Length + 2 > ChunkSize && current.Length > 0)
            {
                chunks.Add(current.ToString().Trim());
                // Keep last ChunkOverlap chars for context continuity
                var tail = current.ToString();
                current.Clear();
                if (tail.Length > ChunkOverlap)
                    current.Append(tail[^ChunkOverlap..]);
            }
            if (current.Length > 0) current.Append("\n\n");
            current.Append(trimmed);
        }

        if (current.Length > 0) chunks.Add(current.ToString().Trim());

        // If a single paragraph is very long, split it on sentence boundaries
        var result = new List<string>();
        foreach (var chunk in chunks)
        {
            if (chunk.Length <= ChunkSize * 1.5)
            { result.Add(chunk); continue; }

            var sentences    = Regex.Split(chunk, @"(?<=[.!?])\s+");
            var sub          = new StringBuilder();
            string lastSent  = "";
            foreach (var s in sentences)
            {
                if (sub.Length + s.Length > ChunkSize && sub.Length > 0)
                {
                    result.Add(sub.ToString().Trim());
                    sub.Clear();
                    // Carry last sentence as overlap so the next chunk has context
                    if (!string.IsNullOrWhiteSpace(lastSent))
                        sub.Append(lastSent).Append(' ');
                }
                else if (sub.Length > 0)
                {
                    sub.Append(' ');
                }
                sub.Append(s);
                lastSent = s;
            }
            if (sub.Length > 0) result.Add(sub.ToString().Trim());
        }

        return result.Where(c => c.Length > 20).ToList();
    }

    // ── PDF (optional) ────────────────────────────────────────────────────────

    private static string? TryReadPdf(string path)
    {
        // Attempt runtime reflection to PdfPig if present — zero hard dependency
        try
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == "PdfPig");
            if (asm == null) return null;

            var pdfDocType  = asm.GetType("UglyToad.PdfPig.PdfDocument");
            var openMethod  = pdfDocType?.GetMethod("Open", [typeof(string)]);
            using dynamic? doc = openMethod?.Invoke(null, [path]);
            if (doc == null) return null;

            var sb = new StringBuilder();
            foreach (var page in doc.GetPages())
                sb.AppendLine(page.Text);
            return sb.ToString();
        }
        catch { return null; }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private void LoadCache()
    {
        _cache.Clear();
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT id, text, embedding FROM chunks WHERE embedding IS NOT NULL";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r.IsDBNull(2)) continue;
            var blob = (byte[])r["embedding"];
            _cache.Add((r.GetInt64(0), r.GetString(1), BytesToFloats(blob)));
        }
        ChunkCount = _cache.Count;
    }

    private void ExecNonQuery(string sql)
    {
        using var cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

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
        _lock.Dispose();
        try { _conn.Dispose(); } catch { }
    }
}
