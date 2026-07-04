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
            "read_clipboard" => await ReadClipboard(),
            "generate_image" => await GenerateImageAsync(Str("prompt"), StrOpt("negative_prompt")),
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
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c {command}")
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

    private async Task<string> WebSearch(string query, int maxResults = 5)
    {
        if (string.IsNullOrWhiteSpace(query)) return "Fehler: Suchanfrage darf nicht leer sein.";
        maxResults = Math.Clamp(maxResults, 1, 10);

        try
        {
            var formData = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["q"]  = query,
                ["kl"] = "de-de",
                ["ia"] = "web"
            });
            var resp = await _http.PostAsync("https://html.duckduckgo.com/html/", formData);
            if (!resp.IsSuccessStatusCode)
                return $"Suche nicht verfügbar (HTTP {(int)resp.StatusCode}).";

            var html = await resp.Content.ReadAsStringAsync();

            // Extract result titles and redirect-URLs (uddg= param holds the real URL)
            var titleMatches   = Regex.Matches(html,
                @"class=""result__a[^""]*""\s+href=""[^""]*?uddg=([^&""]+)[^""]*"">(.+?)</a>",
                RegexOptions.Singleline);
            var snippetMatches = Regex.Matches(html,
                @"class=""result__snippet[^""]*"">(.+?)</a>",
                RegexOptions.Singleline);

            int count = Math.Min(maxResults, titleMatches.Count);
            if (count == 0)
                return $"Keine Suchergebnisse für \"{query}\" gefunden.";

            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Suchergebnisse für \"{query}\":");
            for (int i = 0; i < count; i++)
            {
                var url     = Uri.UnescapeDataString(titleMatches[i].Groups[1].Value);
                var title   = System.Net.WebUtility.HtmlDecode(
                                  _htmlTagPattern.Replace(titleMatches[i].Groups[2].Value, "").Trim());
                var snippet = i < snippetMatches.Count
                    ? System.Net.WebUtility.HtmlDecode(
                          _htmlTagPattern.Replace(snippetMatches[i].Groups[1].Value, "").Trim())
                    : "";
                sb.AppendLine($"\n{i + 1}. {title}\n   {url}\n   {snippet}");
            }
            return sb.ToString();
        }
        catch (Exception ex)
        {
            return $"Fehler bei der Websuche: {ex.Message}";
        }
    }

    private async Task<string> WebFetch(string url, string? selector)
    {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return "Fehler: URL muss mit http:// oder https:// beginnen.";
        try
        {
            var html = await _http.GetStringAsync(url);

            // Strip scripts, styles, head first
            html = Regex.Replace(html, @"<(script|style|head)[^>]*>[\s\S]*?</\1>",
                string.Empty, RegexOptions.IgnoreCase);

            // Apply CSS-selector-like body extraction (very simple: look for matching tag/id/class)
            if (!string.IsNullOrWhiteSpace(selector))
            {
                var tagMatch = Regex.Match(html,
                    $@"<[^>]*(?:id=""{Regex.Escape(selector)}""|class=""[^""]*{Regex.Escape(selector)}[^""]*""|<{Regex.Escape(selector)})[^>]*>([\s\S]*?)</{Regex.Escape(selector)}>",
                    RegexOptions.IgnoreCase);
                if (tagMatch.Success)
                    html = tagMatch.Groups[1].Value;
            }

            // Strip remaining tags and collapse whitespace
            var text = _htmlTagPattern.Replace(html, " ");
            text     = System.Net.WebUtility.HtmlDecode(text);
            text     = _whitespaceMulti.Replace(text, " ").Trim();

            const int MaxChars = 12_000;
            if (text.Length > MaxChars)
                text = text[..MaxChars] + $"\n\n[Inhalt abgeschnitten — {text.Length - MaxChars} weitere Zeichen]";

            return $"URL: {url}\n\n{text}";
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

            ToolDef("read_clipboard","Liest den aktuellen Text aus der Zwischenablage (Clipboard) des Nutzers")
        );

        if (ImageGen != null)
            defs.Add(ToolDef("generate_image", "Generiert ein Bild mit Stable Diffusion (AUTOMATIC1111)",
                Req("prompt",          "Bildprompt auf Englisch, detailliert"),
                Opt("negative_prompt", "Was im Bild NICHT sein soll")));

        return defs;
    }

    // Kept for backward compatibility when no instance is available
    public static JsonArray GetDefinitionsStatic() => new(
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

        ToolDef("run_command", "Führt einen Shell-Befehl im Workspace aus",
            Req("command", "Befehl (z.B. dotnet build, git status)")),

        ToolDef("web_search",    "Sucht im Internet nach Informationen (DuckDuckGo) und gibt Titel, URL und Snippet zurück",
            Req("query",         "Suchanfrage"),
            Opt("max_results",   "Maximale Anzahl Ergebnisse (Standard: 5, max: 10)")),

        ToolDef("generate_image", "Generiert ein Bild mit Stable Diffusion (AUTOMATIC1111)",
            Req("prompt",          "Bildprompt auf Englisch, detailliert"),
            Opt("negative_prompt", "Was im Bild NICHT sein soll"))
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
