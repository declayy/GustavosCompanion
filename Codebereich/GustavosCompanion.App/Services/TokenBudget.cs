using Microsoft.ML.Tokenizers;
using System.Text.Json.Nodes;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Accurate token counting for LLM context management using Microsoft.ML.Tokenizers.
/// Uses cl100k_base (GPT-4 / Llama family encoding) — best proxy for Ollama models.
/// Falls back to char÷4 heuristic if tokenizer initialization fails (e.g. missing vocab).
/// </summary>
public static class TokenBudget
{
    private static readonly Tokenizer? _tok;
    private static bool _useFallback;

    static TokenBudget()
    {
        try
        {
            _tok = TiktokenTokenizer.CreateForModel("gpt-4o");
        }
        catch
        {
            // Vocab file not available (first run, offline, etc.) — use heuristic
            _useFallback = true;
        }
    }

    /// Count tokens in a single string.
    public static int Count(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        if (_useFallback || _tok == null) return text.Length / 4;
        try { return _tok.CountTokens(text); }
        catch { return text.Length / 4; }
    }

    /// Count total tokens across a list of agent history messages (JsonObject list).
    public static int CountHistory(IEnumerable<JsonNode> history)
    {
        int total = 0;
        foreach (var node in history)
        {
            var content = node["content"]?.GetValue<string>();
            if (content != null) total += Count(content);
            // Tool calls add overhead — approximate as 12 tokens per tool call
            var toolCalls = node["tool_calls"]?.AsArray();
            if (toolCalls != null) total += toolCalls.Count * 12;
        }
        return total;
    }

    /// Returns true if the history is approaching the given token limit.
    /// Uses 80% threshold to leave room for the response.
    public static bool IsNearLimit(IEnumerable<JsonNode> history, int maxTokens)
        => CountHistory(history) >= maxTokens * 0.80;

    /// Approximate cost of a single string in tokens (used for prompt engineering budget).
    public static int CountPrompt(string systemPrompt, string userMessage)
        => Count(systemPrompt) + Count(userMessage) + 4; // 4 = message wrapper overhead
}
