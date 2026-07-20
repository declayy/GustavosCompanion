using GustavosCompanion.App.Models;
using Polly;
using Polly.CircuitBreaker;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace GustavosCompanion.App.Services;

// Minimal types for fast streaming deserialization
file sealed class OllamaStreamChunk
{
    [JsonPropertyName("message")] public OllamaMsg? Message { get; set; }
    [JsonPropertyName("done")]    public bool       Done    { get; set; }
}
file sealed class OllamaMsg
{
    [JsonPropertyName("content")] public string? Content { get; set; }
}

public sealed record AgentToolCall(string Name, JsonNode? Arguments);
public sealed record AgentTurn(string Content, List<AgentToolCall> ToolCalls);

public class OllamaService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private string _host          = "http://localhost:11434";
    private string _chatModel     = "dolphin-qwen2.5:7b";
    private string _codingModel   = "qwen2.5-coder:14b";
    private string _reasoningModel= "qwen3:14b";
    private string _visionModel   = "minicpm-v:8b";
    private string _fastModel     = "qwen2.5:3b";

    private readonly ResiliencePipeline _resilience;
    public bool IsCircuitOpen { get; private set; }
    /// Last model selected by smart routing — readable by UI after each response
    public string LastRoutedModel { get; private set; } = string.Empty;

    public OllamaService()
    {
        _resilience = new ResiliencePipelineBuilder()
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                FailureRatio      = 0.5,
                MinimumThroughput = 3,
                SamplingDuration  = TimeSpan.FromSeconds(30),
                BreakDuration     = TimeSpan.FromSeconds(30),
                OnOpened = _ =>
                {
                    IsCircuitOpen = true;
                    AppLogger.Log.Warning("Ollama circuit breaker OPEN — pausing for 30s");
                    return ValueTask.CompletedTask;
                },
                OnClosed = _ =>
                {
                    IsCircuitOpen = false;
                    AppLogger.Log.Information("Ollama circuit breaker CLOSED — resuming");
                    return ValueTask.CompletedTask;
                }
            })
            .AddRetry(new Polly.Retry.RetryStrategyOptions
            {
                MaxRetryAttempts = 2,
                Delay            = TimeSpan.FromSeconds(1),
                BackoffType      = DelayBackoffType.Exponential,
                ShouldHandle     = new PredicateBuilder().Handle<HttpRequestException>()
            })
            .Build();
    }

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNameCaseInsensitive = false,
        DefaultIgnoreCondition      = JsonIgnoreCondition.WhenWritingNull
    };

    public void Configure(string host, string model)
    {
        _host      = host.TrimEnd('/');
        _chatModel = model;
    }

    public void Configure(string host, CompanionSettings s)
    {
        _host          = host.TrimEnd('/');
        _chatModel     = s.ModelName;
        _codingModel   = s.CodingModel;
        _reasoningModel= s.ReasoningModel;
        _visionModel   = s.VisionModel;
        _fastModel     = s.FastModel;
    }

    // ── Smart model routing ───────────────────────────────────────────────────
    // Detects the intent of the last user message and selects the best local model.

    public enum ChatIntent { Chat, Coding, Reasoning, Fast }

    public string RouteModel(string userMessage)
    {
        if (string.IsNullOrWhiteSpace(userMessage)) return _chatModel;
        var msg = userMessage.ToLowerInvariant();

        // Coding signals: keywords, code block, file extensions
        bool isCoding = msg.Contains("```")
            || msg.Contains("code")      || msg.Contains("funktion")   || msg.Contains("function")
            || msg.Contains("script")    || msg.Contains("programm")   || msg.Contains("klasse")
            || msg.Contains("class")     || msg.Contains("fehler")     || msg.Contains("error")
            || msg.Contains("bug")       || msg.Contains("kompilier")  || msg.Contains("compile")
            || msg.Contains(".cs")       || msg.Contains(".py")        || msg.Contains(".ts")
            || msg.Contains(".js")       || msg.Contains(".json")      || msg.Contains("algorithm")
            || msg.Contains("debug")     || msg.Contains("refactor")   || msg.Contains("implement")
            || msg.Contains("methode")   || msg.Contains("variable")   || msg.Contains("schleife")
            || msg.Contains("array")     || msg.Contains("struct")     || msg.Contains("interface")
            || msg.Contains("enum")      || msg.Contains("namespace")  || msg.Contains("csharp")
            || msg.Contains("syntax")    || msg.Contains("exception")  || msg.Contains("ausnahme");

        // Reasoning signals: complex logic, math, planning
        bool isReasoning = msg.Contains("warum")      || msg.Contains("why")      || msg.Contains("erkläre")
            || msg.Contains("explain")    || msg.Contains("analyze")    || msg.Contains("analysiere")
            || msg.Contains("vergleiche") || msg.Contains("compare")    || msg.Contains("unterschied")
            || msg.Contains("difference") || msg.Contains("strategie")  || msg.Contains("strategy")
            || msg.Contains("plan")       || msg.Contains("berechne")   || msg.Contains("calculate")
            || msg.Contains("philosophi") || msg.Contains("hypothes");

        // Fast path: very short queries, greetings, simple yes/no
        bool isFast = userMessage.Length < 30
            && (msg.StartsWith("ja") || msg.StartsWith("nein") || msg.StartsWith("ok")
             || msg.StartsWith("yes") || msg.StartsWith("no")  || msg.Contains("danke")
             || msg.Contains("thanks") || msg.Contains("hallo") || msg.Contains("hello"));

        if (isCoding)    return _codingModel;
        if (isReasoning && !isCoding) return _reasoningModel;
        if (isFast)      return _fastModel;
        return _chatModel;
    }

    public ChatIntent DetectIntent(string userMessage)
    {
        var model = RouteModel(userMessage);
        if (model == _codingModel)    return ChatIntent.Coding;
        if (model == _reasoningModel) return ChatIntent.Reasoning;
        if (model == _fastModel)      return ChatIntent.Fast;
        return ChatIntent.Chat;
    }

    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        try { return (await _http.GetAsync($"{_host}/api/tags", ct)).IsSuccessStatusCode; }
        catch { return false; }
    }

    /// Ensures an optional model is present before use — pulls it silently if missing.
    /// Reports progress via the callback (null = silent). No-op if already pulled.
    public async Task EnsureModelReadyAsync(string model, Action<string>? onProgress = null, CancellationToken ct = default)
    {
        try
        {
            var svc = new SetupService { OllamaHost = _host };
            await svc.EnsureModelAsync(model, onProgress, ct);
        }
        catch { }
    }

    public async Task<List<string>> GetModelsAsync(CancellationToken ct = default)
    {
        try
        {
            var resp = await _http.GetAsync($"{_host}/api/tags", ct);
            if (!resp.IsSuccessStatusCode) return [];
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("models", out var models)) return [];
            var result = new List<string>();
            foreach (var m in models.EnumerateArray())
                if (m.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                    result.Add(name);
            return result;
        }
        catch { return []; }
    }

    // ── Simple one-shot completion (no streaming) ────────────────────────────
    public async Task<string?> ChatAsync(
        string model,
        IEnumerable<object> messages,
        float temperature = 0.3f,
        CancellationToken ct = default)
    {
        try
        {
            return await _resilience.ExecuteAsync(async token =>
            {
                var body = JsonSerializer.Serialize(new { model, messages, stream = false, options = new { temperature } });
                var resp = await _http.PostAsync($"{_host}/api/chat",
                    new StringContent(body, Encoding.UTF8, "application/json"), token);
                if (!resp.IsSuccessStatusCode) return null;
                await using var stream = await resp.Content.ReadAsStreamAsync(token);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token);
                return doc.RootElement
                          .TryGetProperty("message", out var msg) &&
                       msg.TryGetProperty("content", out var content)
                    ? content.GetString()
                    : null;
            }, ct);
        }
        catch (BrokenCircuitException)
        {
            AppLogger.Log.Warning("ChatAsync skipped — circuit breaker open");
            return null;
        }
        catch { return null; }
    }

    // ── Structured output: forces JSON schema compliance via Ollama format= ───
    // T must be deserializable from the response JSON.
    public async Task<T?> ChatStructuredAsync<T>(
        string model,
        IEnumerable<object> messages,
        JsonNode formatSchema,
        float temperature = 0f,
        CancellationToken ct = default) where T : class
    {
        var corrId = Guid.NewGuid().ToString("N")[..8];
        var log    = AppLogger.ForLlm(corrId);
        try
        {
            return await _resilience.ExecuteAsync(async token =>
            {
                var payload = new JsonObject
                {
                    ["model"]   = model,
                    ["messages"] = JsonSerializer.SerializeToNode(messages),
                    ["stream"]  = false,
                    ["format"]  = formatSchema.DeepClone(),
                    ["options"] = new JsonObject { ["temperature"] = temperature }
                };
                var body = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
                using var request  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/api/chat") { Content = body };
                using var response = await _http.SendAsync(request, token);
                if (!response.IsSuccessStatusCode) return null;

                await using var stream = await response.Content.ReadAsStreamAsync(token);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: token);
                var contentStr = doc.RootElement
                    .TryGetProperty("message", out var msg) &&
                    msg.TryGetProperty("content", out var c)
                    ? c.GetString() : null;

                if (string.IsNullOrWhiteSpace(contentStr)) return null;
                log.Debug("Structured response: {Content}", contentStr);
                return JsonSerializer.Deserialize<T>(contentStr, _jsonOpts);
            }, ct);
        }
        catch (BrokenCircuitException)
        {
            log.Warning("ChatStructuredAsync skipped — circuit breaker open");
            return null;
        }
        catch (Exception ex)
        {
            log.Error(ex, "ChatStructuredAsync failed");
            return null;
        }
    }

    // ── Friendly error factory ────────────────────────────────────────────────

    private async Task<string> ReadErrorBodyAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        try { return await resp.Content.ReadAsStringAsync(ct); }
        catch { return string.Empty; }
    }

    private static string FriendlyHttpError(HttpResponseMessage resp, string body, string model)
    {
        if (resp.StatusCode == HttpStatusCode.NotFound ||
            (body.Contains("model") && body.Contains("not found")))
            return $"Modell \"{model}\" nicht gefunden — führe 'ollama pull {model}' aus.";
        if (resp.StatusCode == HttpStatusCode.InternalServerError && body.Contains("CUDA"))
            return "Ollama-Fehler: GPU-Speicher voll — versuche ein kleineres Modell oder restart Ollama.";
        return $"Ollama Fehler {(int)resp.StatusCode}: {body[..Math.Min(200, body.Length)]}";
    }

    // ── Regular streaming chat (no tools) ─────────────────────────────────────

    public async IAsyncEnumerable<string> StreamChatAsync(
        IEnumerable<ChatMessage> history,
        CompanionSettings settings,
        string? systemPromptOverride = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var corrId = Guid.NewGuid().ToString("N")[..8];
        var log    = AppLogger.ForLlm(corrId);
        var sw     = System.Diagnostics.Stopwatch.StartNew();

        var sysPrompt = systemPromptOverride ?? settings.SystemPrompt;
        var messages  = BuildMessages(sysPrompt, history);
        var numKeep   = TokenBudget.Count(sysPrompt) + 4; // preserve system prompt in KV cache

        // Smart routing: pick the best model for the detected intent
        var lastUserMsg = history.LastOrDefault(m => m.Role == "user")?.Content ?? string.Empty;
        var activeModel = settings.SmartRouting ? RouteModel(lastUserMsg) : _chatModel;
        LastRoutedModel = activeModel;

        var payload   = new { model = activeModel, messages, stream = true,
                              options = new { temperature    = settings.Temperature,
                                              repeat_penalty = 1.1,
                                              top_p          = 0.9,
                                              top_k          = 50,
                                              min_p          = 0.05,
                                              num_ctx        = settings.MaxContextTokens,
                                              num_keep       = numKeep } };

        var body = new StringContent(JsonSerializer.Serialize(payload, _jsonOpts), Encoding.UTF8, "application/json");
        using var request  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/api/chat") { Content = body };

        HttpResponseMessage? response = null;
        bool circuitOpen = false;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (BrokenCircuitException)
        {
            log.Warning("StreamChatAsync skipped — circuit breaker open");
            circuitOpen = true;
        }

        if (circuitOpen)
        {
            yield return "⚠ Ich bin gerade nicht erreichbar. Bitte kurz warten...";
            yield break;
        }

        if (!response!.IsSuccessStatusCode)
        {
            var errBody = await ReadErrorBodyAsync(response, ct);
            log.Error("StreamChat HTTP {Status}: {Body}", (int)response.StatusCode, errBody[..Math.Min(200, errBody.Length)]);
            throw new InvalidOperationException(FriendlyHttpError(response, errBody, _chatModel));
        }

        var tokenCount = 0;
        // Filter <think>…</think> blocks emitted by reasoning models — unless the user
        // explicitly enabled ShowThinkingBlocks in settings to see the chain-of-thought.
        bool isReasoningModel = activeModel == _reasoningModel
            || activeModel.Contains("qwen3",       StringComparison.OrdinalIgnoreCase)
            || activeModel.Contains("deepseek-r1", StringComparison.OrdinalIgnoreCase)
            || activeModel.Contains("qwq",         StringComparison.OrdinalIgnoreCase);
        bool filterThink = isReasoningModel && !settings.ShowThinkingBlocks;
        bool inThink     = false;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);

        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line == null) break;
            if (string.IsNullOrEmpty(line)) continue;
            string token;
            try
            {
                var chunk = JsonSerializer.Deserialize<OllamaStreamChunk>(line, _jsonOpts);
                token = chunk?.Message?.Content ?? string.Empty;
            }
            catch { continue; }
            if (string.IsNullOrEmpty(token)) continue;

            if (filterThink)
            {
                // <think> and </think> arrive as dedicated tokens in qwen3/deepseek-r1
                if (token.Contains("<think>",  StringComparison.OrdinalIgnoreCase)) { inThink = true;  continue; }
                if (token.Contains("</think>", StringComparison.OrdinalIgnoreCase)) { inThink = false; continue; }
                if (inThink) continue;
            }

            tokenCount++;
            yield return token;
        }

        log.Information("StreamChat done: {Tokens} tokens in {Ms}ms (model={Model})",
            tokenCount, sw.ElapsedMilliseconds, activeModel);
        response.Dispose();
    }

    // ── Agent turn: one non-streaming call with tool support ──────────────────

    public async Task<AgentTurn> RunAgentTurnAsync(
        string systemPrompt,
        List<JsonNode> apiHistory,
        CompanionSettings settings,
        JsonArray? tools = null,
        Action<string>? onModelPull = null,
        CancellationToken ct = default)
    {
        await EnsureModelReadyAsync(_codingModel, onModelPull, ct);
        var messages = new JsonArray();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            messages.Add(new JsonObject { ["role"] = "system", ["content"] = systemPrompt });
        foreach (var m in apiHistory)
            messages.Add(m.DeepClone());

        var numKeep = TokenBudget.Count(systemPrompt) + 4;
        var payload = new JsonObject
        {
            ["model"]   = _codingModel,
            ["messages"] = messages,
            ["tools"]   = tools ?? FileSystemTools.GetDefinitionsStatic(),
            ["stream"]  = false,
            ["options"] = new JsonObject
            {
                ["temperature"]    = settings.Temperature,
                ["repeat_penalty"] = 1.1,
                ["top_p"]          = 0.9,
                ["top_k"]          = 50,
                ["min_p"]          = 0.05,
                ["num_ctx"]        = settings.MaxContextTokens,
                ["num_keep"]       = numKeep
            }
        };

        var body = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
        using var request  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/api/chat") { Content = body };
        using var response = await _http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();

        await using var respStream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(respStream, cancellationToken: ct);
        var msg = doc.RootElement.GetProperty("message");

        var content   = msg.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
        var toolCalls = new List<AgentToolCall>();

        if (msg.TryGetProperty("tool_calls", out var tcs))
        {
            foreach (var tc in tcs.EnumerateArray())
            {
                var fn   = tc.GetProperty("function");
                var name = fn.GetProperty("name").GetString() ?? "";
                // arguments may arrive as object or as a JSON string
                JsonNode? argsNode = null;
                if (fn.TryGetProperty("arguments", out var argsEl))
                {
                    argsNode = argsEl.ValueKind == JsonValueKind.String
                        ? JsonNode.Parse(argsEl.GetString()!)
                        : JsonNode.Parse(argsEl.GetRawText());
                }
                toolCalls.Add(new AgentToolCall(name, argsNode));
            }
        }

        return new AgentTurn(content, toolCalls);
    }

    // ── Single non-streaming generation (used by memory extraction) ──────────

    public async Task<string> GenerateAsync(
        string prompt,
        CompanionSettings settings,
        CancellationToken ct = default)
    {
        var payload = new
        {
            model    = _fastModel,
            messages = new[] { new { role = "user", content = prompt } },
            stream   = false,
            options  = new { temperature = 0.2 }   // low temp for fact extraction
        };
        var body = new StringContent(JsonSerializer.Serialize(payload, _jsonOpts), Encoding.UTF8, "application/json");
        using var request  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/api/chat") { Content = body };
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return string.Empty;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return doc.RootElement
            .GetProperty("message")
            .TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
    }

    // ── Vision: describe an image using a multimodal Ollama model ────────────

    /// Sends a local image to Ollama as base64 and streams the description.
    /// Uses the current model if it supports vision (llava, bakllava, minicpm-v, etc.),
    /// or falls back to the specified visionModel if provided.
    public async IAsyncEnumerable<string> StreamDescribeImageAsync(
        string imagePath,
        string userQuestion,
        CompanionSettings settings,
        string? visionModelOverride = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var modelToUse = visionModelOverride ?? _visionModel;
        var imageBytes = await System.IO.File.ReadAllBytesAsync(imagePath, ct);
        var base64     = Convert.ToBase64String(imageBytes);

        // Ollama multimodal: images go in the message's "images" array
        var payload = new
        {
            model    = modelToUse,
            messages = new[]
            {
                new {
                    role    = "user",
                    content = string.IsNullOrWhiteSpace(userQuestion)
                        ? "Beschreibe dieses Bild detailliert und lebendig auf Deutsch."
                        : userQuestion,
                    images  = new[] { base64 }
                }
            },
            stream  = true,
            options = new { temperature = settings.Temperature, num_ctx = settings.MaxContextTokens }
        };

        var body = new StringContent(JsonSerializer.Serialize(payload, _jsonOpts), Encoding.UTF8, "application/json");
        using var request  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/api/chat") { Content = body };
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            var err = await ReadErrorBodyAsync(response, ct);
            yield return $"⚠ Vision-Fehler: {FriendlyHttpError(response, err, modelToUse)}";
            yield break;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line == null) break;
            if (string.IsNullOrEmpty(line)) continue;
            string token;
            try
            {
                var chunk = JsonSerializer.Deserialize<OllamaStreamChunk>(line, _jsonOpts);
                token = chunk?.Message?.Content ?? string.Empty;
            }
            catch { continue; }
            if (!string.IsNullOrEmpty(token)) yield return token;
        }
    }

    // ── Agent final-answer streaming ──────────────────────────────────────────

    /// Like StreamChatAsync but takes the raw JSON API history (for agent mode).
    public async IAsyncEnumerable<string> StreamAgentChatAsync(
        string systemPrompt,
        List<JsonNode> apiHistory,
        CompanionSettings settings,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var messages = new JsonArray();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            messages.Add(new JsonObject { ["role"] = "system", ["content"] = systemPrompt });
        foreach (var m in apiHistory)
            messages.Add(m.DeepClone());

        var numKeepStream = TokenBudget.Count(systemPrompt) + 4;
        var payload = new JsonObject
        {
            ["model"]    = _codingModel,
            ["messages"] = messages,
            ["stream"]   = true,
            ["options"]  = new JsonObject
            {
                ["temperature"]    = settings.Temperature,
                ["repeat_penalty"] = 1.1,
                ["top_p"]          = 0.9,
                ["top_k"]          = 50,
                ["min_p"]          = 0.05,
                ["num_ctx"]        = settings.MaxContextTokens,
                ["num_keep"]       = numKeepStream
            }
        };

        var body = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
        using var request  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/api/chat") { Content = body };
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
        {
            var errBody = await ReadErrorBodyAsync(response, ct);
            throw new InvalidOperationException(FriendlyHttpError(response, errBody, _codingModel));
        }

        bool isAgentReasoningModel = _codingModel.Contains("qwen3", StringComparison.OrdinalIgnoreCase)
                                  || _codingModel.Contains("deepseek-r1", StringComparison.OrdinalIgnoreCase)
                                  || _codingModel.Contains("qwq", StringComparison.OrdinalIgnoreCase);
        bool filterAgentThink = isAgentReasoningModel && !settings.ShowThinkingBlocks;
        bool agentInThink = false;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line == null) break;
            if (string.IsNullOrEmpty(line)) continue;
            string token;
            try
            {
                var chunk = JsonSerializer.Deserialize<OllamaStreamChunk>(line, _jsonOpts);
                token = chunk?.Message?.Content ?? string.Empty;
            }
            catch { continue; }
            if (string.IsNullOrEmpty(token)) continue;

            if (filterAgentThink)
            {
                if (token.Contains("<think>",  StringComparison.OrdinalIgnoreCase)) { agentInThink = true;  continue; }
                if (token.Contains("</think>", StringComparison.OrdinalIgnoreCase)) { agentInThink = false; continue; }
                if (agentInThink) continue;
            }

            yield return token;
        }
    }

    // ── Context summarization ─────────────────────────────────────────────────

    /// Summarizes a slice of the API history into a single paragraph.
    /// Returns empty string on failure (caller can silently skip compression).
    public async Task<string> SummarizeAsync(
        IEnumerable<JsonNode> messages,
        CompanionSettings settings,
        CancellationToken ct = default)
    {
        var summarizePayload = new JsonArray();
        foreach (var m in messages)
            summarizePayload.Add(m.DeepClone());
        summarizePayload.Add(new JsonObject
        {
            ["role"]    = "user",
            ["content"] = "Fasse die obige Unterhaltung in 5–8 Sätzen zusammen. Nur die Zusammenfassung, kein anderer Text."
        });

        var payload = new JsonObject
        {
            ["model"]    = _fastModel,
            ["messages"] = summarizePayload,
            ["stream"]   = false,
            ["options"]  = new JsonObject
            {
                ["temperature"] = 0.3,
                ["num_ctx"]     = settings.MaxContextTokens
            }
        };

        try
        {
            var body = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
            using var request  = new HttpRequestMessage(HttpMethod.Post, $"{_host}/api/chat") { Content = body };
            using var response = await _http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return string.Empty;

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            return doc.RootElement
                .GetProperty("message")
                .TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
        }
        catch { return string.Empty; }
    }

    // ── Helper ────────────────────────────────────────────────────────────────

    private static List<object> BuildMessages(string systemPrompt, IEnumerable<ChatMessage> history)
    {
        var msgs = new List<object>();
        if (!string.IsNullOrWhiteSpace(systemPrompt))
            msgs.Add(new { role = "system", content = systemPrompt });
        foreach (var m in history.Where(m => m.IsUser || m.IsAssistant))
            msgs.Add(new { role = m.Role, content = m.Content });
        return msgs;
    }

    public void Dispose() => _http.Dispose();
}
