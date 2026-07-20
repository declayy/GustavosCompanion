using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace GustavosCompanion.App.Services;

/// Executes the filesystem tool calls the agent issues.
public class FileSystemTools
{
    public string WorkspaceRoot { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // Optional: wire up to enable generate_image in agent mode
    public ImageGenerationService? ImageGen { get; set; }

    private static readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(30),
        DefaultRequestHeaders = { { "User-Agent", "GustavosCompanion/1.0" } }
    };

    // Strips HTML tags — used by web_fetch to return readable text
    private static readonly Regex _htmlTagPattern  = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex _whitespaceMulti = new(@"\s{2,}", RegexOptions.Compiled);

    public async Task<string> ExecuteAsync(string toolName, JsonNode? args)
    {
        string Str(string key) => args?[key]?.GetValue<string>() ?? throw new ArgumentException($"Missing arg: {key}");
        string? StrOpt(string key) => args?[key]?.GetValue<string>();
        int IntArg(string key, int def = 1)
        {
            var n = args?[key]; if (n == null) return def;
            try { return n.GetValue<int>(); } catch { }
            return int.TryParse(n.GetValue<string?>(), out var v) ? v : def;
        }

        return toolName switch
        {
            "read_file"      => ReadFile(Str("path")),
            "write_file"     => WriteFile(Str("path"), Str("content")),
            "append_file"    => AppendFile(Str("path"), Str("content")),
            "list_dir"       => ListDir(StrOpt("path")),
            "search_files"   => SearchFiles(Str("pattern"), StrOpt("dir")),
            "edit_file"      => EditFile(Str("path"), Str("old_text"), Str("new_text")),
            "read_lines"     => ReadLines(Str("path"), IntArg("from_line", 1), IntArg("to_line", 50)),
            "grep_files"     => GrepFiles(Str("pattern"), StrOpt("dir"), StrOpt("file_pattern")),
            "create_dir"     => CreateDir(Str("path")),
            "move_file"      => MoveFile(Str("source"), Str("destination")),
            "delete_file"    => DeleteFileTool(Str("path")),
            "run_command"    => await RunCommand(Str("command")),
            "web_search"     => await WebSearch(Str("query"), IntArg("max_results", 5)),
            "web_fetch"      => await WebFetch(Str("url"), StrOpt("selector")),
            "read_clipboard"  => await ReadClipboard(),
            "write_clipboard"  => await WriteClipboard(Str("text")),
            "take_screenshot"  => await TakeScreenshotAsync(),
            "generate_image"   => await GenerateImageAsync(Str("prompt"), StrOpt("negative_prompt")),
            _ => throw new NotSupportedException($"Unbekanntes Tool: {toolName}")
        };
    }

    // ── Implementations ──────────────────────────────────────────────────────

    private string ReadFile(string path)
    {
        var full = Resolve(path);
        if (!File.Exists(full)) return $"Fehler: Datei nicht gefunden: {full}";
        var content = File.ReadAllText(full);
        const int MaxChars = 60_000;
        return content.Length > MaxChars
            ? content[..MaxChars] + $"\n\n[Datei abgeschnitten — {content.Length - MaxChars} weitere Zeichen]"
            : content;
    }

    private string WriteFile(string path, string content)
    {
        var full = Resolve(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return $"Geschrieben: {full}";
    }

    private string AppendFile(string path, string content)
    {
        var full = Resolve(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.AppendAllText(full, content);
        return $"Angehängt an: {full}";
    }

    private string CreateDir(string path)
    {
        var full = Resolve(path);
        Directory.CreateDirectory(full);
        return $"Verzeichnis erstellt: {full}";
    }

    private string MoveFile(string source, string destination)
    {
        var srcFull  = Resolve(source);
        var destFull = Resolve(destination);
        if (!File.Exists(srcFull) && !Directory.Exists(srcFull))
            return $"Fehler: Quelle nicht gefunden: {srcFull}";
        Directory.CreateDirectory(Path.GetDirectoryName(destFull)!);
        if (File.Exists(srcFull))
            File.Move(srcFull, destFull, overwrite: true);
        else
            Directory.Move(srcFull, destFull);
        return $"Verschoben: {srcFull} → {destFull}";
    }

    private string DeleteFileTool(string path)
    {
        var full = Resolve(path);
        if (!File.Exists(full)) return $"Fehler: Datei nicht gefunden: {full}";
        File.Delete(full);
        return $"Gelöscht: {full}";
    }

    private string ListDir(string? path)
    {
        var full = Resolve(path ?? ".");
        if (!Directory.Exists(full)) return $"Fehler: Verzeichnis nicht gefunden: {full}";

        var dirs  = Directory.GetDirectories(full).Select(d => "📁 " + Path.GetFileName(d));
        var files = Directory.GetFiles(full).Select(f => "📄 " + Path.GetFileName(f));
        var all   = dirs.Concat(files).OrderBy(e => e).Take(200);
        return string.Join("\n", all);
    }

    private string SearchFiles(string pattern, string? dir)
    {
        var root = Resolve(dir ?? ".");
        if (!Directory.Exists(root)) return $"Fehler: Verzeichnis nicht gefunden: {root}";

        try
        {
            var files = Directory.GetFiles(root, pattern, SearchOption.AllDirectories)
                .Take(100)
                .Select(f => Path.GetRelativePath(WorkspaceRoot, f));
            var result = string.Join("\n", files);
            return result.Length > 0 ? result : "Keine Dateien gefunden.";
        }
        catch (Exception ex)
        {
            return $"Fehler beim Suchen: {ex.Message}";
        }
    }

    private string ReadLines(string path, int fromLine, int toLine)
    {
        var full = Resolve(path);
        if (!File.Exists(full)) return $"Fehler: Datei nicht gefunden: {full}";

        var lines = File.ReadAllLines(full);
        int start = Math.Max(0, fromLine - 1);
        int end   = Math.Min(lines.Length, toLine);

        if (start >= lines.Length) return $"Fehler: Datei hat nur {lines.Length} Zeilen.";
        var sb = new System.Text.StringBuilder();
        for (int i = start; i < end; i++)
            sb.Append($"{i + 1,6}: {lines[i]}\n");
        return sb.ToString();
    }

    private string GrepFiles(string pattern, string? dir, string? filePattern)
    {
        var root = Resolve(dir ?? ".");
        if (!Directory.Exists(root)) return $"Fehler: Verzeichnis nicht gefunden: {root}";

        System.Text.RegularExpressions.Regex rx;
        try
        {
            rx = new System.Text.RegularExpressions.Regex(
                pattern,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                System.Text.RegularExpressions.RegexOptions.Compiled);
        }
        catch
        {
            rx = new System.Text.RegularExpressions.Regex(
                System.Text.RegularExpressions.Regex.Escape(pattern),
                System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                System.Text.RegularExpressions.RegexOptions.Compiled);
        }

        var hits = new List<string>();
        try
        {
            var files = Directory.GetFiles(root, filePattern ?? "*", SearchOption.AllDirectories);
            foreach (var file in files)
            {
                if (hits.Count >= 300) break;
                try
                {
                    var lines = File.ReadAllLines(file);
                    var rel   = Path.GetRelativePath(WorkspaceRoot, file);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (rx.IsMatch(lines[i]))
                        {
                            hits.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                            if (hits.Count >= 300) break;
                        }
                    }
                }
                catch { }
            }
        }
        catch (Exception ex) { return $"Fehler beim Suchen: {ex.Message}"; }

        return hits.Count > 0 ? string.Join("\n", hits) : "Keine Treffer gefunden.";
    }

    private string EditFile(string path, string oldText, string newText)
    {
        var full = Resolve(path);
        if (!File.Exists(full)) return $"Fehler: Datei nicht gefunden: {full}";

        var content = File.ReadAllText(full);
        if (!content.Contains(oldText, StringComparison.Ordinal))
            return $"Fehler: Text nicht gefunden in {path}.\nSuche nach: {oldText[..Math.Min(100, oldText.Length)]}";

        var updated = content.Replace(oldText, newText, StringComparison.Ordinal);
        File.WriteAllText(full, updated);
        return $"Bearbeitet: {full}";
    }

    private async Task<string> GenerateImageAsync(string prompt, string? negativePrompt)
    {
        if (ImageGen == null)
            return "Fehler: Bildgenerierung deaktiviert. Aktiviere Stable Diffusion in den Einstellungen.";
        try
        {
            var path = await ImageGen.GenerateAsync(prompt, negativePrompt ?? string.Empty);
            if (path == null)
                return "Fehler: Stable Diffusion nicht erreichbar oder Bild konnte nicht generiert werden.";
            return $"IMAGE_GENERATED:{path}";
        }
        catch (Exception ex)
        {
            return $"Fehler bei der Bildgenerierung: {ex.Message}";
        }
    }

    private async Task<string> RunCommand(string command)
    {
        try
        {
            // Use PowerShell for ps1 scripts or commands starting with common PS verbs;
            // fall back to cmd.exe for everything else.
            bool usePs = command.TrimStart().StartsWith("powershell", StringComparison.OrdinalIgnoreCase)
                      || command.EndsWith(".ps1",   StringComparison.OrdinalIgnoreCase)
                      || command.Contains("Get-",   StringComparison.OrdinalIgnoreCase)
                      || command.Contains("Set-",   StringComparison.OrdinalIgnoreCase)
                      || command.Contains("New-",   StringComparison.OrdinalIgnoreCase)
                      || command.Contains("Remove-",StringComparison.OrdinalIgnoreCase);

            string exe  = usePs ? "powershell.exe" : "cmd.exe";
            // Use -EncodedCommand (base64 Unicode) to avoid all quoting/injection issues in PS mode
            string args = usePs
                ? $"-NoProfile -NonInteractive -EncodedCommand {Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(command))}"
                : $"/c {command}";

            var psi = new System.Diagnostics.ProcessStartInfo(exe, args)
            {
                WorkingDirectory       = WorkspaceRoot,
                RedirectStandardOutput = true,
                RedirectStandardError  = true,
                UseShellExecute        = false,
                CreateNoWindow         = true,
            };
            using var proc    = System.Diagnostics.Process.Start(psi)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderrTask = proc.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await proc.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return "Fehler: Befehl hat 30 Sekunden überschritten und wurde abgebrochen.";
            }
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            var output = (stdout + stderr).Trim();
            const int MaxOut = 20_000;
            if (output.Length > MaxOut) output = output[..MaxOut] + "\n[abgeschnitten]";
            return string.IsNullOrEmpty(output) ? $"Exitcode: {proc.ExitCode}" : output;
        }
        catch (Exception ex)
        {
            return $"Fehler: {ex.Message}";
        }
    }

    // SearXNG public instances — tried in order, first success wins.
    // These require no API key and return proper aggregated web results (Google/Bing quality).
    private static readonly string[] SearxInstances =
    [
        "https://searx.be",
        "https://search.bus-hit.me",
        "https://searxng.world",
        "https://paulgo.io",
    ];

    private async Task<string> WebSearch(string query, int maxResults = 5)
    {
        if (string.IsNullOrWhiteSpace(query)) return "Fehler: Suchanfrage darf nicht leer sein.";
        maxResults = Math.Clamp(maxResults, 1, 10);

        // Primary: SearXNG (aggregates Google/Bing/DDG — proper web results, no API key needed)
        var searxResult = await TrySearxAsync(query, maxResults);
        if (searxResult != null) return searxResult;

        // Fallback 1: DuckDuckGo JSON Instant Answer API (featured snippets / Wikipedia)
        try
        {
            var apiUrl  = $"https://api.duckduckgo.com/?q={Uri.EscapeDataString(query)}&format=json&no_html=1&skip_disambig=1&kl=de-de";
            var apiResp = await _http.GetStringAsync(apiUrl);
            var json    = JsonDocument.Parse(apiResp).RootElement;

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Suchergebnisse für \"{query}\":");

            var abstractText = json.TryGetProperty("AbstractText", out var at) ? at.GetString() : null;
            var abstractUrl  = json.TryGetProperty("AbstractURL",  out var au) ? au.GetString() : null;
            var abstractSrc  = json.TryGetProperty("AbstractSource", out var asrc) ? asrc.GetString() : null;
            if (!string.IsNullOrWhiteSpace(abstractText))
            {
                sb.AppendLine($"\n[Featured] {abstractSrc ?? "Zusammenfassung"}");
                sb.AppendLine($"   {abstractUrl ?? ""}");
                sb.AppendLine($"   {abstractText}");
            }

            int added = 0;
            if (json.TryGetProperty("RelatedTopics", out var topics))
            {
                foreach (var topic in topics.EnumerateArray())
                {
                    if (added >= maxResults) break;
                    if (!topic.TryGetProperty("Text", out var txt)) continue;
                    var text = txt.GetString() ?? "";
                    var href = topic.TryGetProperty("FirstURL", out var fu) ? fu.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    sb.AppendLine($"\n{++added}. {text.Split(" - ").FirstOrDefault()?.Trim() ?? text}");
                    sb.AppendLine($"   {href}");
                    var rest = text.Contains(" - ") ? text[(text.IndexOf(" - ") + 3)..].Trim() : "";
                    if (!string.IsNullOrEmpty(rest)) sb.AppendLine($"   {rest}");
                }
            }

            if (!string.IsNullOrWhiteSpace(abstractText) || added > 0)
                return sb.ToString().TrimEnd();
        }
        catch { }

        // Fallback 2: DuckDuckGo HTML scraper
        try
        {
            var formData = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["q"] = query, ["kl"] = "de-de", ["ia"] = "web"
            });
            var htmlResp = await _http.PostAsync("https://html.duckduckgo.com/html/", formData);
            if (htmlResp.IsSuccessStatusCode)
            {
                var html = await htmlResp.Content.ReadAsStringAsync();
                var titleMatches   = Regex.Matches(html,
                    @"class=""result__a[^""]*""\s+href=""[^""]*?uddg=([^&""]+)[^""]*"">(.+?)</a>",
                    RegexOptions.Singleline);
                var snippetMatches = Regex.Matches(html,
                    @"class=""result__snippet[^""]*"">(.+?)</a>",
                    RegexOptions.Singleline);

                int count = Math.Min(maxResults, titleMatches.Count);
                if (count > 0)
                {
                    var sb2 = new System.Text.StringBuilder($"Suchergebnisse für \"{query}\":");
                    for (int i = 0; i < count; i++)
                    {
                        var url     = Uri.UnescapeDataString(titleMatches[i].Groups[1].Value);
                        var title   = System.Net.WebUtility.HtmlDecode(
                                          _htmlTagPattern.Replace(titleMatches[i].Groups[2].Value, "").Trim());
                        var snippet = i < snippetMatches.Count
                            ? System.Net.WebUtility.HtmlDecode(
                                  _htmlTagPattern.Replace(snippetMatches[i].Groups[1].Value, "").Trim())
                            : "";
                        sb2.AppendLine($"\n{i + 1}. {title}\n   {url}\n   {snippet}");
                    }
                    return sb2.ToString();
                }
            }
        }
        catch { }

        return $"Keine Suchergebnisse für \"{query}\" gefunden.";
    }

    private async Task<string?> TrySearxAsync(string query, int maxResults)
    {
        var q = Uri.EscapeDataString(query);
        foreach (var instance in SearxInstances)
        {
            try
            {
                using var cts  = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                var url  = $"{instance}/search?q={q}&format=json&language=de-DE&categories=general&safesearch=0";
                var resp = await _http.GetAsync(url, cts.Token);
                if (!resp.IsSuccessStatusCode) continue;

                var body    = await resp.Content.ReadAsStringAsync(cts.Token);
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("results", out var results)) continue;

                var sb  = new System.Text.StringBuilder($"Suchergebnisse für \"{query}\" (via SearXNG):\n");
                int cnt = 0;

                // Infobox / answer (Wikipedia-style featured result)
                if (doc.RootElement.TryGetProperty("infoboxes", out var boxes))
                {
                    foreach (var box in boxes.EnumerateArray())
                    {
                        var title   = box.TryGetProperty("infobox",  out var t) ? t.GetString() : null;
                        var content = box.TryGetProperty("content",  out var c) ? c.GetString() : null;
                        var src     = box.TryGetProperty("urls",     out var u) && u.ValueKind == JsonValueKind.Array
                            ? u.EnumerateArray().FirstOrDefault().TryGetProperty("url", out var uu) ? uu.GetString() : null : null;
                        if (!string.IsNullOrWhiteSpace(content))
                        {
                            sb.AppendLine($"\n[Infobox] {title ?? "Zusammenfassung"}");
                            if (src != null) sb.AppendLine($"   {src}");
                            sb.AppendLine($"   {content}");
                        }
                        break;
                    }
                }

                foreach (var r in results.EnumerateArray())
                {
                    if (cnt >= maxResults) break;
                    var title   = r.TryGetProperty("title",   out var tt) ? tt.GetString() : "";
                    var url2    = r.TryGetProperty("url",     out var uu) ? uu.GetString() : "";
                    var snippet = r.TryGetProperty("content", out var cc) ? cc.GetString() : "";
                    if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(snippet)) continue;
                    sb.AppendLine($"\n{++cnt}. {title}\n   {url2}\n   {snippet}");
                }

                if (cnt > 0) return sb.ToString().TrimEnd();
            }
            catch { }
        }
        return null;
    }

    private static readonly Regex _titlePattern       = new(@"<title[^>]*>([^<]+)</title>",           RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex _metaDescPattern    = new(@"<meta[^>]+name=""description""[^>]+content=""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex _metaDescPattern2   = new(@"<meta[^>]+content=""([^""]+)""[^>]+name=""description""", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex _mainContentPattern = new(@"<(?:main|article)[^>]*>([\s\S]*?)</(?:main|article)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private async Task<string> WebFetch(string url, string? selector)
    {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return "Fehler: URL muss mit http:// oder https:// beginnen.";
        try
        {
            var html = await _http.GetStringAsync(url);

            // Extract metadata before stripping head
            var titleMatch  = _titlePattern.Match(html);
            var descMatch   = _metaDescPattern.Match(html);
            if (!descMatch.Success) descMatch = _metaDescPattern2.Match(html);
            var title = titleMatch.Success ? System.Net.WebUtility.HtmlDecode(titleMatch.Groups[1].Value.Trim()) : "";
            var desc  = descMatch.Success  ? System.Net.WebUtility.HtmlDecode(descMatch.Groups[1].Value.Trim())  : "";

            // Strip scripts, styles, nav, footer — keep semantic content
            html = Regex.Replace(html, @"<(script|style|nav|footer|header|aside)[^>]*>[\s\S]*?</\1>",
                string.Empty, RegexOptions.IgnoreCase);

            // Try to extract main/article content for cleaner result
            string body = html;
            if (!string.IsNullOrWhiteSpace(selector))
            {
                var tagMatch = Regex.Match(html,
                    $@"<[^>]*(?:id=""{Regex.Escape(selector)}""|class=""[^""]*{Regex.Escape(selector)}[^""]*"")[^>]*>([\s\S]*?)</{Regex.Escape(selector)}>",
                    RegexOptions.IgnoreCase);
                if (tagMatch.Success) body = tagMatch.Groups[1].Value;
            }
            else
            {
                // Prefer <main> or <article> content when present
                var mainMatch = _mainContentPattern.Match(html);
                if (mainMatch.Success) body = mainMatch.Groups[1].Value;
            }

            // Strip remaining tags and collapse whitespace
            var text = _htmlTagPattern.Replace(body, " ");
            text     = System.Net.WebUtility.HtmlDecode(text);
            text     = _whitespaceMulti.Replace(text, " ").Trim();

            const int MaxChars = 15_000;
            if (text.Length > MaxChars)
                text = text[..MaxChars] + $"\n\n[Inhalt abgeschnitten — {text.Length - MaxChars} weitere Zeichen]";

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"URL: {url}");
            if (!string.IsNullOrWhiteSpace(title)) sb.AppendLine($"Titel: {title}");
            if (!string.IsNullOrWhiteSpace(desc))  sb.AppendLine($"Beschreibung: {desc}");
            sb.AppendLine();
            sb.Append(text);
            return sb.ToString();
        }
        catch (HttpRequestException ex)
        {
            return $"Fehler beim Abrufen der URL: {ex.Message}";
        }
        catch (TaskCanceledException)
        {
            return "Fehler: Zeitüberschreitung beim Abrufen der URL (>30s).";
        }
    }

    // ── Clipboard access ─────────────────────────────────────────────────────

    private async Task<string> ReadClipboard()
    {
        string? text = null;
        await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
        {
            try { text = System.Windows.Clipboard.GetText(); } catch { }
        });
        if (string.IsNullOrEmpty(text)) return "Zwischenablage ist leer oder enthält keinen Text.";
        const int Max = 8_000;
        if (text.Length > Max)
            text = text[..Max] + $"\n[{text.Length - Max} weitere Zeichen abgeschnitten]";
        return $"Zwischenablage-Inhalt:\n\n{text}";
    }

    private async Task<string> WriteClipboard(string text)
    {
        await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
        {
            try { System.Windows.Clipboard.SetText(text); } catch { }
        });
        return $"In Zwischenablage kopiert ({text.Length} Zeichen).";
    }

    private async Task<string> TakeScreenshotAsync()
    {
        try
        {
            var dir  = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                    "GustavosCompanion", "screenshots");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"screen_{DateTime.Now:yyyyMMdd_HHmmss}.png");

            await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var bounds = System.Windows.SystemParameters.WorkArea;
                int w = (int)bounds.Width;
                int h = (int)bounds.Height;

                using var bmp = new System.Drawing.Bitmap(w, h);
                using var g   = System.Drawing.Graphics.FromImage(bmp);
                g.CopyFromScreen(0, 0, 0, 0, new System.Drawing.Size(w, h));
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            });

            ScreenshotCaptured?.Invoke(path);
            return $"SCREENSHOT:{path}";
        }
        catch (Exception ex)
        {
            return $"Fehler beim Screenshot: {ex.Message}";
        }
    }

    /// Fired when a screenshot is captured — wired up by VM to pass image to vision model.
    public event Action<string>? ScreenshotCaptured;

    // ── Path safety ───────────────────────────────────────────────────────────

    private string Resolve(string path)
    {
        if (!Path.IsPathRooted(path))
            path = Path.Combine(WorkspaceRoot, path);

        var full    = Path.GetFullPath(path);
        var rootSep = WorkspaceRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                      + Path.DirectorySeparatorChar;

        if (!full.StartsWith(rootSep, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(full, WorkspaceRoot, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException($"Pfad außerhalb des Workspace: {path}");

        return full;
    }

    // ── Tool schema (Ollama native format) ────────────────────────────────────

    // Returns current tool list — generate_image is included only when ImageGen is wired up.
    public JsonArray GetCurrentDefinitions()
    {
        var defs = new JsonArray(
            ToolDef("read_file",   "Liest den Inhalt einer Datei",
                Req("path", "Dateipfad (absolut oder relativ zum Workspace)")),

            ToolDef("write_file",  "Erstellt oder überschreibt eine Datei",
                Req("path",    "Dateipfad"),
                Req("content", "Inhalt der Datei")),

            ToolDef("list_dir",    "Listet Dateien und Ordner in einem Verzeichnis",
                Opt("path", "Verzeichnispfad (Standard: Workspace-Root)")),

            ToolDef("search_files","Sucht Dateien nach einem Glob-Muster",
                Req("pattern", "Glob-Muster, z.B. *.cs oder **/*.json"),
                Opt("dir",     "Suchverzeichnis (Standard: Workspace-Root)")),

            ToolDef("edit_file",   "Ersetzt einen exakten Text in einer Datei",
                Req("path",     "Dateipfad"),
                Req("old_text", "Zu ersetzender Text (exakt)"),
                Req("new_text", "Ersetzungstext")),

            ToolDef("read_lines",  "Liest einen bestimmten Zeilenbereich einer Datei (mit Zeilennummern)",
                Req("path",      "Dateipfad"),
                Req("from_line", "Erste Zeile (1-basiert)"),
                Req("to_line",   "Letzte Zeile (exklusiv)")),

            ToolDef("grep_files",  "Sucht nach einem Regex-Muster in Dateiinhalten und gibt Treffer mit Zeilennummern zurück",
                Req("pattern",      "Suchausdruck (Regex oder Literaltext)"),
                Opt("dir",          "Suchverzeichnis (Standard: Workspace-Root)"),
                Opt("file_pattern", "Datei-Glob-Filter, z.B. *.cs oder *.json (Standard: alle)")),

            ToolDef("append_file",  "Hängt Text an das Ende einer Datei an (erstellt sie wenn nicht vorhanden)",
                Req("path",    "Dateipfad"),
                Req("content", "Anzuhängender Inhalt")),

            ToolDef("create_dir",  "Erstellt ein Verzeichnis (inkl. übergeordneter Verzeichnisse)",
                Req("path", "Verzeichnispfad")),

            ToolDef("move_file",   "Verschiebt oder benennt eine Datei oder ein Verzeichnis um",
                Req("source",      "Quellpfad"),
                Req("destination", "Zielpfad")),

            ToolDef("delete_file", "Löscht eine Datei",
                Req("path", "Dateipfad")),

            ToolDef("run_command", "Führt einen Shell-Befehl im Workspace aus",
                Req("command", "Befehl (z.B. dotnet build, git status)")),

            ToolDef("web_search",    "Sucht im Internet nach Informationen (DuckDuckGo) und gibt Titel, URL und Snippet zurück",
                Req("query",         "Suchanfrage"),
                Opt("max_results",   "Maximale Anzahl Ergebnisse (Standard: 5, max: 10)")),

            ToolDef("web_fetch",     "Ruft den Textinhalt einer Webseite ab (HTTP GET, gibt bereinigten Text zurück)",
                Req("url",           "Vollständige URL (https://...)"),
                Opt("selector",      "CSS-Selektor oder HTML-Tag-Name zum Extrahieren (optional)")),

            ToolDef("read_clipboard", "Liest den aktuellen Text aus der Zwischenablage (Clipboard) des Nutzers"),

            ToolDef("write_clipboard","Schreibt Text in die Zwischenablage des Nutzers — nützlich um Code, Ergebnisse oder Texte direkt einzufügen",
                Req("text", "Text der in die Zwischenablage geschrieben werden soll")),

            ToolDef("take_screenshot","Macht einen Screenshot des gesamten Bildschirms — zum Analysieren was der Nutzer sieht, Fehler zu erkennen oder den Desktop zu beschreiben")
        );

        if (ImageGen != null)
            defs.Add(ToolDef("generate_image", "Generiert ein Bild mit Stable Diffusion (AUTOMATIC1111)",
                Req("prompt",          "Bildprompt auf Englisch, detailliert"),
                Opt("negative_prompt", "Was im Bild NICHT sein soll")));

        return defs;
    }

    // Kept for backward compatibility when no instance is available
    public static JsonArray GetDefinitionsStatic() => new(
        ToolDef("read_file",   "Liest den vollständigen Inhalt einer Datei",
            Req("path", "Dateipfad (absolut oder relativ zum Workspace)")),

        ToolDef("write_file",  "Erstellt oder überschreibt eine Datei mit dem angegebenen Inhalt",
            Req("path",    "Dateipfad"),
            Req("content", "Inhalt der Datei")),

        ToolDef("append_file", "Hängt Text an eine bestehende Datei an (erstellt sie falls nötig)",
            Req("path",    "Dateipfad"),
            Req("content", "Anzuhängender Text")),

        ToolDef("list_dir",    "Listet Dateien und Ordner in einem Verzeichnis",
            Opt("path", "Verzeichnispfad (Standard: Workspace-Root)")),

        ToolDef("create_dir",  "Erstellt ein Verzeichnis (inkl. Elternverzeichnisse)",
            Req("path", "Verzeichnispfad")),

        ToolDef("search_files","Sucht Dateien nach einem Glob-Muster",
            Req("pattern", "Glob-Muster, z.B. *.cs oder **/*.json"),
            Opt("dir",     "Suchverzeichnis (Standard: Workspace-Root)")),

        ToolDef("edit_file",   "Ersetzt einen exakten Textabschnitt in einer Datei (erfordert vorherigen read_file-Aufruf)",
            Req("path",     "Dateipfad"),
            Req("old_text", "Zu ersetzender Text (exakt, wie in der Datei)"),
            Req("new_text", "Ersetzungstext")),

        ToolDef("read_lines",  "Liest einen bestimmten Zeilenbereich einer Datei (mit Zeilennummern)",
            Req("path",      "Dateipfad"),
            Req("from_line", "Erste Zeile (1-basiert)"),
            Req("to_line",   "Letzte Zeile (exklusiv)")),

        ToolDef("grep_files",  "Sucht nach einem Regex-Muster in Dateiinhalten und gibt Treffer mit Zeilennummern zurück",
            Req("pattern",      "Suchausdruck (Regex oder Literaltext)"),
            Opt("dir",          "Suchverzeichnis (Standard: Workspace-Root)"),
            Opt("file_pattern", "Datei-Glob-Filter, z.B. *.cs oder *.json (Standard: alle)")),

        ToolDef("move_file",   "Verschiebt oder benennt eine Datei/einen Ordner um",
            Req("source",      "Quellpfad"),
            Req("destination", "Zielpfad")),

        ToolDef("delete_file", "Löscht eine Datei (nicht wiederherstellbar!)",
            Req("path", "Dateipfad der zu löschenden Datei")),

        ToolDef("run_command", "Führt einen Shell-Befehl im Workspace aus (PowerShell oder CMD)",
            Req("command", "Befehl, z.B. dotnet build, git status, npm install")),

        ToolDef("web_search",  "Sucht im Internet (SearXNG/DuckDuckGo) — gibt Titel, URL und Snippet zurück. Für aktuelle Infos, Fehlersuche oder Dokumentation.",
            Req("query",       "Suchanfrage"),
            Opt("max_results", "Maximale Anzahl Ergebnisse (Standard: 5, max: 10)")),

        ToolDef("web_fetch",   "Ruft den Textinhalt einer Webseite ab — für Dokumentation, GitHub, Stack Overflow etc.",
            Req("url",         "Vollständige URL (muss mit http:// oder https:// beginnen)"),
            Opt("selector",    "CSS-Selektor oder ID für einen bestimmten Seitenabschnitt (optional)")),

        ToolDef("generate_image", "Generiert ein Bild mit Stable Diffusion (AUTOMATIC1111) — nur wenn SD aktiviert",
            Req("prompt",          "Bildprompt auf Englisch, detailliert"),
            Opt("negative_prompt", "Was im Bild NICHT sein soll")),

        ToolDef("read_clipboard", "Liest den aktuellen Text aus der Zwischenablage des Nutzers"),

        ToolDef("write_clipboard", "Schreibt Text in die Zwischenablage des Nutzers",
            Req("text", "Einzufügender Text")),

        ToolDef("take_screenshot", "Macht einen Screenshot des gesamten Bildschirms und gibt den Pfad zurück")
    );

    private static JsonNode ToolDef(string name, string desc, params JsonNode[] props)
    {
        var properties = new JsonObject();
        var required   = new JsonArray();
        foreach (var p in props)
        {
            var pname = p["_name"]!.GetValue<string>();
            properties[pname] = new JsonObject
            {
                ["type"]        = "string",
                ["description"] = p["desc"]!.GetValue<string>()
            };
            if (p["req"]!.GetValue<bool>())
                required.Add(pname);
        }
        return new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"]        = name,
                ["description"] = desc,
                ["parameters"]  = new JsonObject
                {
                    ["type"]       = "object",
                    ["properties"] = properties,
                    ["required"]   = required
                }
            }
        };
    }

    private static JsonNode Req(string name, string desc) =>
        new JsonObject { ["_name"] = name, ["desc"] = desc, ["req"] = true };

    private static JsonNode Opt(string name, string desc) =>
        new JsonObject { ["_name"] = name, ["desc"] = desc, ["req"] = false };
}
