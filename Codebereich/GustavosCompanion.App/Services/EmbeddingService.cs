using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace GustavosCompanion.App.Services;

/// Turns text into embedding vectors via Ollama (nomic-embed-text) for semantic memory.
/// Engine-independent — used by the brain regardless of the front-end (WPF/Unreal).
public sealed class EmbeddingService
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private string _host  = "http://localhost:11434";
    private string _model = "mxbai-embed-large"; // 1024-dim, SOTA retrieval model (2024)

    // Avoids re-embedding the same text multiple times within a session (e.g. repeated queries).
    private readonly ConcurrentDictionary<string, float[]> _cache = new(StringComparer.Ordinal);
    private const int CacheMaxEntries = 512;

    public void Configure(string host, string? model = null)
    {
        if (!string.IsNullOrWhiteSpace(host)) _host = host.TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(model)) _model = model!;
    }

    /// Returns the embedding vector for the given text, or null on any failure.
    public async Task<float[]?> EmbedAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (_cache.TryGetValue(text, out var cached)) return cached;
        try
        {
            var payload = new { model = _model, input = text };
            var body = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync($"{_host}/api/embed", body, ct);
            if (!resp.IsSuccessStatusCode) return null;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            // /api/embed → { "embeddings": [[...]] }
            if (doc.RootElement.TryGetProperty("embeddings", out var embs) &&
                embs.ValueKind == JsonValueKind.Array && embs.GetArrayLength() > 0)
            {
                var first = embs[0];
                var vec = new float[first.GetArrayLength()];
                int i = 0;
                foreach (var v in first.EnumerateArray()) vec[i++] = v.GetSingle();
                // Evict oldest 64 entries when cap is reached
                if (_cache.Count >= CacheMaxEntries)
                {
                    int toRemove = 64;
                    foreach (var k in _cache.Keys.Take(toRemove))
                        _cache.TryRemove(k, out _);
                }
                _cache[text] = vec;
                return vec;
            }
            return null;
        }
        catch { return null; }
    }

    /// Quick availability probe — true if the embedding model responds.
    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
        => await EmbedAsync("ping", ct) != null;
}
