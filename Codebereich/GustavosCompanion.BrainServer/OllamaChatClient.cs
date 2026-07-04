using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GustavosCompanion.BrainServer;

/// Lean Ollama client for the BrainServer — streaming chat + one-shot generate.
/// Independent of the WPF app's OllamaService (no model coupling).
public sealed class OllamaChatClient
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private readonly string _host;
    private readonly string _chatModel;
    private readonly string _codingModel;
    private readonly string _fastModel;

    public OllamaChatClient(string host, string chatModel,
        string? codingModel = null, string? fastModel = null)
    {
        _host        = host.TrimEnd('/');
        _chatModel   = chatModel;
        _codingModel = codingModel ?? chatModel;
        _fastModel   = fastModel   ?? chatModel;
    }

    public sealed record Msg(string Role, string Content);

    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        try { return (await _http.GetAsync($"{_host}/api/tags", ct)).IsSuccessStatusCode; }
        catch { return false; }
    }

    public async IAsyncEnumerable<string> StreamChatAsync(
        string systemPrompt, IEnumerable<Msg> history, double temperature, int numCtx,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var messages = new List<object>();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            messages.Add(new { role = "system", content = systemPrompt });
        foreach (var m in history)
            messages.Add(new { role = m.Role, content = m.Content });

        var payload = new
        {
            model = _chatModel,
            messages,
            stream = true,
            options = new { temperature, num_ctx = numCtx, repeat_penalty = 1.1, top_p = 0.9, top_k = 50 }
        };

        var body = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var req  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/api/chat") { Content = body };
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);

        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line == null) break;
            if (string.IsNullOrEmpty(line)) continue;

            string? token = null;
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (doc.RootElement.TryGetProperty("message", out var msg) &&
                    msg.TryGetProperty("content", out var c))
                    token = c.GetString();
            }
            catch { continue; }

            if (!string.IsNullOrEmpty(token)) yield return token;
        }
    }

    public sealed record ToolCall(string Name, JsonNode? Arguments);
    public sealed record AgentTurn(string Content, List<ToolCall> ToolCalls);

    /// Non-streaming call with tool support — returns the assistant message + any tool calls.
    public async Task<AgentTurn> RunToolTurnAsync(
        string systemPrompt,
        IEnumerable<JsonNode> history,
        double temperature,
        int numCtx,
        JsonArray tools,
        CancellationToken ct = default)
    {
        var messages = new JsonArray();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            messages.Add(new JsonObject { ["role"] = "system", ["content"] = systemPrompt });
        foreach (var m in history)
            messages.Add(m.DeepClone());

        var payload = new JsonObject
        {
            ["model"]    = _codingModel,
            ["messages"] = messages,
            ["tools"]    = tools.DeepClone(),
            ["stream"]   = false,
            ["options"]  = new JsonObject
            {
                ["temperature"]    = temperature,
                ["num_ctx"]        = numCtx,
                ["repeat_penalty"] = 1.1,
                ["top_p"]          = 0.9
            }
        };

        var body = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
        using var req  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/api/chat") { Content = body };
        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return new AgentTurn("", []);

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc  = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var msg = doc.RootElement.GetProperty("message");

        var content   = msg.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
        var toolCalls = new List<ToolCall>();

        if (msg.TryGetProperty("tool_calls", out var tcs))
        {
            foreach (var tc in tcs.EnumerateArray())
            {
                if (!tc.TryGetProperty("function", out var fn)) continue;
                var name = fn.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                JsonNode? argsNode = null;
                if (fn.TryGetProperty("arguments", out var argsEl))
                    argsNode = argsEl.ValueKind == JsonValueKind.String
                        ? JsonNode.Parse(argsEl.GetString()!)
                        : JsonNode.Parse(argsEl.GetRawText());
                toolCalls.Add(new ToolCall(name, argsNode));
            }
        }

        return new AgentTurn(content, toolCalls);
    }

    /// One-shot, non-streaming generation (used for memory-fact extraction).
    public async Task<string> GenerateAsync(string prompt, double temperature, CancellationToken ct = default)
    {
        try
        {
            var payload = new { model = _fastModel, prompt, stream = false, options = new { temperature } };
            var body = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync($"{_host}/api/generate", body, ct);
            if (!resp.IsSuccessStatusCode) return "";
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            return doc.RootElement.TryGetProperty("response", out var r) ? r.GetString() ?? "" : "";
        }
        catch { return ""; }
    }
}
