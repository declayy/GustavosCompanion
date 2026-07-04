using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GustavosCompanion.BrainServer;

/// Minimal web tool executor for the BrainServer (no filesystem, no WPF dependencies).
internal sealed class WebTools
{
    private static readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(30),
        DefaultRequestHeaders = { { "User-Agent", "GustavosCompanion/1.0" } }
    };

    private static readonly Regex _tags       = new(@"<[^>]+>",  RegexOptions.Compiled);
    private static readonly Regex _whitespace  = new(@"\s{2,}",  RegexOptions.Compiled);

    public async Task<string> ExecuteAsync(string toolName, JsonNode? args)
    {
        string Str(string key) => args?[key]?.GetValue<string>() ?? throw new ArgumentException($"Missing arg: {key}");
        string? StrOpt(string key) => args?[key]?.GetValue<string>();
        int IntArg(string key, int def)
        {
            var n = args?[key]; if (n == null) return def;
            try { return n.GetValue<int>(); } catch { }
            return int.TryParse(n.GetValue<string?>(), out var v) ? v : def;
        }

        return toolName switch
        {
            "web_search" => await WebSearch(Str("query"), IntArg("max_results", 5)),
            "web_fetch"  => await WebFetch(Str("url"), StrOpt("selector")),
            _ => $"Unbekanntes Tool: {toolName}"
        };
    }

    private async Task<string> WebSearch(string query, int maxResults = 5)
    {
        if (string.IsNullOrWhiteSpace(query)) return "Fehler: Suchanfrage darf nicht leer sein.";
        maxResults = Math.Clamp(maxResults, 1, 10);
        try
        {
            var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["q"]  = query,
                ["kl"] = "de-de",
                ["ia"] = "web"
            });
            var resp = await _http.PostAsync("https://html.duckduckgo.com/html/", form);
            if (!resp.IsSuccessStatusCode)
                return $"Suche nicht verfügbar (HTTP {(int)resp.StatusCode}).";

            var html = await resp.Content.ReadAsStringAsync();

            var titleMatches   = Regex.Matches(html,
                @"class=""result__a[^""]*""\s+href=""[^""]*?uddg=([^&""]+)[^""]*"">(.+?)</a>",
                RegexOptions.Singleline);
            var snippetMatches = Regex.Matches(html,
                @"class=""result__snippet[^""]*"">(.+?)</a>",
                RegexOptions.Singleline);

            int count = Math.Min(maxResults, titleMatches.Count);
            if (count == 0) return $"Keine Suchergebnisse für \"{query}\" gefunden.";

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Suchergebnisse für \"{query}\":");
            for (int i = 0; i < count; i++)
            {
                var url     = Uri.UnescapeDataString(titleMatches[i].Groups[1].Value);
                var title   = System.Net.WebUtility.HtmlDecode(
                                  _tags.Replace(titleMatches[i].Groups[2].Value, "").Trim());
                var snippet = i < snippetMatches.Count
                    ? System.Net.WebUtility.HtmlDecode(
                          _tags.Replace(snippetMatches[i].Groups[1].Value, "").Trim())
                    : "";
                sb.AppendLine($"\n{i + 1}. {title}\n   {url}\n   {snippet}");
            }
            return sb.ToString();
        }
        catch (Exception ex) { return $"Fehler bei der Websuche: {ex.Message}"; }
    }

    private async Task<string> WebFetch(string url, string? selector)
    {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return "Fehler: URL muss mit http:// oder https:// beginnen.";
        try
        {
            var html = await _http.GetStringAsync(url);
            html = Regex.Replace(html, @"<(script|style|head)[^>]*>[\s\S]*?</\1>",
                string.Empty, RegexOptions.IgnoreCase);

            if (!string.IsNullOrWhiteSpace(selector))
            {
                var m = Regex.Match(html,
                    $@"<[^>]*(?:id=""{Regex.Escape(selector)}""|class=""[^""]*{Regex.Escape(selector)}[^""]*""|<{Regex.Escape(selector)})[^>]*>([\s\S]*?)</{Regex.Escape(selector)}>",
                    RegexOptions.IgnoreCase);
                if (m.Success) html = m.Groups[1].Value;
            }

            var text = _tags.Replace(html, " ");
            text     = System.Net.WebUtility.HtmlDecode(text);
            text     = _whitespace.Replace(text, " ").Trim();

            const int MaxChars = 12_000;
            if (text.Length > MaxChars)
                text = text[..MaxChars] + $"\n\n[Inhalt abgeschnitten — {text.Length - MaxChars} weitere Zeichen]";

            return $"URL: {url}\n\n{text}";
        }
        catch (HttpRequestException ex) { return $"Fehler beim Abrufen der URL: {ex.Message}"; }
        catch (TaskCanceledException)   { return "Fehler: Zeitüberschreitung (>30s)."; }
    }
}
