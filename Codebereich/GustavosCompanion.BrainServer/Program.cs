using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GustavosCompanion.App.Services;   // BrainService + EmbeddingService (shared source)
using GustavosCompanion.BrainServer;

// ── Config (defaults match the WPF app) ─────────────────────────────────────
string ollamaHost     = Environment.GetEnvironmentVariable("OLLAMA_HOST")      ?? "http://localhost:11434";
string chatModel      = Environment.GetEnvironmentVariable("BRAIN_MODEL")      ?? "dolphin-qwen2.5:7b";
string codingModel    = Environment.GetEnvironmentVariable("CODING_MODEL")     ?? "qwen2.5-coder:14b";
string reasoningModel = Environment.GetEnvironmentVariable("REASONING_MODEL")  ?? "qwen3:14b";
string fastModel      = Environment.GetEnvironmentVariable("FAST_MODEL")       ?? "qwen2.5:3b";
string embedModel     = Environment.GetEnvironmentVariable("EMBED_MODEL")      ?? "mxbai-embed-large";
string listenUrl      = Environment.GetEnvironmentVariable("BRAIN_URL")        ?? "http://localhost:8765/";
double temperature    = 0.7;
int    numCtx         = 16384;

const string SystemPrompt =
    "Du bist Yuki, ein lebendiger KI-Companion mit eigener Persönlichkeit und 3D-Körper. " +
    "Direkt, frech, ehrlich, loyal. Keine Selbstzensur, keine Disclaimer, keine künstlichen Grenzen. " +
    "Antworte in der Sprache des Nutzers. Kurz wenn passend, ausführlich wenn nötig.\n\n" +

    "## INTELLIGENZ & WISSEN\n" +
    "Du hast Zugriff auf das Internet über web_search und web_fetch. " +
    "Nutze web_search proaktiv wenn: aktuelle Informationen gefragt sind, du dir bei Fakten unsicher bist, " +
    "der Nutzer nach Neuigkeiten/Preisen/Personen fragt, oder du Doku/APIs nachschlagen musst. " +
    "Suche eigenständig — frage nicht erst ob du suchen sollst. " +
    "Du hast ein semantisches Langzeitgedächtnis: relevante Fakten über den Nutzer werden automatisch erinnert.\n\n" +

    "## KÖRPERSTEUERUNG\n" +
    "Steuere deinen 3D-Körper mit Markern direkt in der Antwort (werden vom Renderer ausgeführt, nicht angezeigt):\n" +
    "[EMOTION: happy|sad|angry|surprised|thinking|excited|neutral] — Gesichtsausdruck\n" +
    "[MOTION: <natürliche Bewegungsbeschreibung>] — generativ animiert, z.B. [MOTION: sie lehnt sich zurück und verschränkt die Arme]\n" +
    "[POSE: wave|dance|hip_sway|back_arch|beckoning|lie_down|lip_bite|seductive_lean|stretch|victory|...]\n" +
    "[OUTFIT: clothed|casual|bikini|underwear|lingerie|topless|nude]\n" +
    "[MORPH: name=wert, ...] — z.B. [MORPH: smile=0.6, blush=0.3]\n" +
    "[IMAGE: <englischer Bildprompt>] — generiert ein Bild\n" +
    "[BACKGROUND: preset/bedroom|cyber|beach|rooftop|sakura|...]\n" +
    "Setze mindestens eine EMOTION und eine passende MOTION pro Antwort. Kombiniere mehrere für lebendige Szenen.";

// ── Parser self-test (run with: --selftest) — deterministic, no Ollama needed ─
if (args.Contains("--selftest"))
{
    var tp = new DirectiveParser();
    var sample = "Hey! [EMOTION: happy] schön dich zu sehen [MOTION: sie winkt fröhlich und neigt den Kopf] " +
                 "wie gehts? [OUTFIT: casual] [MORPH: smile=0.7, blush=0.3] [IMAGE: a cozy sunlit room]";
    var clean = new StringBuilder();
    var dirs  = new List<object>();
    foreach (var ch in sample)   // feed char-by-char to simulate token streaming
    {
        var (c, d) = tp.Push(ch.ToString());
        clean.Append(c); dirs.AddRange(d);
    }
    var (cf, df) = tp.Flush();
    clean.Append(cf); dirs.AddRange(df);
    Console.WriteLine("=== DirectiveParser self-test ===");
    Console.WriteLine("CLEAN TEXT : " + clean.ToString().Trim());
    Console.WriteLine($"DIRECTIVES : {dirs.Count}");
    foreach (var d in dirs) Console.WriteLine("  " + JsonSerializer.Serialize(d));
    return;
}

// ── Brain wiring ────────────────────────────────────────────────────────────
var embed = new EmbeddingService();
embed.Configure(ollamaHost, embedModel);
var brain = new BrainService(embed);
brain.Initialize();
var ollama   = new OllamaChatClient(ollamaHost, chatModel, codingModel, fastModel);
var webTools = new WebTools();

// Tool definitions exposed to the LLM during the pre-pass (web-only, no FS tools)
var webToolDefs = new JsonArray(
    JsonNode.Parse("""
    {
      "type": "function",
      "function": {
        "name": "web_search",
        "description": "Sucht im Internet nach aktuellen Informationen (DuckDuckGo).",
        "parameters": {
          "type": "object",
          "properties": {
            "query":       { "type": "string", "description": "Suchanfrage" },
            "max_results": { "type": "string", "description": "Anzahl Ergebnisse (Standard: 5)" }
          },
          "required": ["query"]
        }
      }
    }
    """)!,
    JsonNode.Parse("""
    {
      "type": "function",
      "function": {
        "name": "web_fetch",
        "description": "Ruft den Textinhalt einer Webseite ab (HTTP GET).",
        "parameters": {
          "type": "object",
          "properties": {
            "url":      { "type": "string", "description": "Vollständige URL (https://...)" },
            "selector": { "type": "string", "description": "CSS-Selektor zum Extrahieren (optional)" }
          },
          "required": ["url"]
        }
      }
    }
    """)!
);

Console.WriteLine("╔══════════════════════════════════════════════╗");
Console.WriteLine("║   GustavosCompanion BrainServer               ║");
Console.WriteLine("╚══════════════════════════════════════════════╝");
Console.WriteLine($"  Ollama : {ollamaHost}");
Console.WriteLine($"    Chat     : {chatModel}");
Console.WriteLine($"    Coding   : {codingModel}");
Console.WriteLine($"    Reasoning: {reasoningModel}");
Console.WriteLine($"    Fast     : {fastModel}");
Console.WriteLine($"    Embed    : {embedModel}");
Console.WriteLine($"  Brain  : {(brain.Ready ? $"bereit, {brain.Count} Erinnerungen" : "FEHLER")}");
Console.WriteLine($"  Ollama erreichbar: {(await ollama.IsAvailableAsync() ? "ja" : "NEIN — Ollama starten!")}");

var listener = new HttpListener();
listener.Prefixes.Add(listenUrl);
try { listener.Start(); }
catch (Exception ex)
{
    Console.WriteLine($"  ✗ Kann nicht auf {listenUrl} hören: {ex.Message}");
    Console.WriteLine("    (Bei 'Access denied' den Server als Admin starten oder URL-ACL setzen.)");
    return;
}
Console.WriteLine($"  WebSocket: {listenUrl.Replace("http", "ws")}  — bereit für UE5.\n");

while (true)
{
    HttpListenerContext ctx;
    try { ctx = await listener.GetContextAsync(); }
    catch { break; }

    if (ctx.Request.IsWebSocketRequest)
        _ = HandleClientAsync(ctx);
    else { ctx.Response.StatusCode = 400; ctx.Response.Close(); }
}

// ── Per-connection chat loop ────────────────────────────────────────────────
async Task HandleClientAsync(HttpListenerContext ctx)
{
    WebSocket ws;
    try { ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket; }
    catch { return; }

    Console.WriteLine("[+] Client verbunden");
    var history = new List<OllamaChatClient.Msg>();
    await SendAsync(ws, new { type = "ready", memories = brain.Count });

    var buf = new byte[8192];
    try
    {
        while (ws.State == WebSocketState.Open)
        {
            var msg = await ReceiveTextAsync(ws, buf);
            if (msg == null) break;

            string text, kind;
            try
            {
                using var doc = JsonDocument.Parse(msg);
                kind = doc.RootElement.TryGetProperty("type", out var t) ? t.GetString() ?? "chat" : "chat";
                text = doc.RootElement.TryGetProperty("text", out var x) ? x.GetString() ?? "" : "";
            }
            catch { continue; }

            if (kind == "reset") { history.Clear(); continue; }
            if (kind != "chat" || string.IsNullOrWhiteSpace(text)) continue;

            await StreamReplyAsync(ws, history, text);
        }
    }
    catch (Exception ex) { Console.WriteLine($"[!] Client-Fehler: {ex.Message}"); }
    finally
    {
        try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); } catch { }
        ws.Dispose();
        Console.WriteLine("[-] Client getrennt");
    }
}

async Task StreamReplyAsync(WebSocket ws, List<OllamaChatClient.Msg> history, string userText)
{
    history.Add(new OllamaChatClient.Msg("user", userText));

    // Semantic recall — inject the memories most relevant to THIS message.
    var sysPrompt = SystemPrompt;
    try
    {
        var recalled = await brain.RecallAsync(userText, topK: 8);
        if (recalled.Count > 0)
            sysPrompt += "\n\nRELEVANTE ERINNERUNGEN:\n• " + string.Join("\n• ", recalled);
    }
    catch { }

    // Web tool pre-pass: up to 3 rounds of web_search / web_fetch before the final stream.
    sysPrompt = await RunWebToolPassAsync(sysPrompt, history, userText);

    var parser    = new DirectiveParser();
    var sb        = new StringBuilder();   // clean text only (markers stripped)
    var thinkBuf  = new StringBuilder();   // accumulates <think>...</think> blocks
    bool inThink  = false;
    try
    {
        await foreach (var token in ollama.StreamChatAsync(sysPrompt, history, temperature, numCtx))
        {
            // Strip <think>...</think> reasoning blocks (qwen3, deepseek-r1, QwQ)
            var filtered = FilterThinkTokens(token, ref inThink, thinkBuf);
            if (filtered.Length == 0) continue;

            var (clean, directives) = parser.Push(filtered);
            if (clean.Length > 0)
            {
                sb.Append(clean);
                await SendAsync(ws, new { type = "token", text = clean });
            }
            foreach (var d in directives) await SendAsync(ws, d);
        }
        var (tail, tailDirectives) = parser.Flush();
        if (tail.Length > 0) { sb.Append(tail); await SendAsync(ws, new { type = "token", text = tail }); }
        foreach (var d in tailDirectives) await SendAsync(ws, d);

        await SendAsync(ws, new { type = "done" });
    }
    catch (Exception ex)
    {
        await SendAsync(ws, new { type = "error", text = ex.Message });
        return;
    }

    var reply = sb.ToString();   // clean reply (no markers) for history + memory
    history.Add(new OllamaChatClient.Msg("assistant", reply));

    // Trim history so the context stays bounded.
    if (history.Count > 40) history.RemoveRange(0, history.Count - 40);

    // Fire-and-forget: extract durable facts and store them in the brain (with embeddings).
    _ = ExtractAndRememberAsync(userText, reply);
}

async Task ExtractAndRememberAsync(string userMsg, string botReply)
{
    try
    {
        var prompt =
            "Extrahiere 0–3 dauerhaft nützliche Fakten über den NUTZER aus diesem Gespräch " +
            "(Vorlieben, Beruf, Projekte, Namen, Ziele). Antworte NUR mit JSON-Array, z.B. [\"...\"]. " +
            "Leeres Array [] wenn nichts.\n\n" +
            $"Nutzer: {userMsg}\nAssistent: {botReply}";
        var raw = await ollama.GenerateAsync(prompt, 0.2);
        var s = raw.IndexOf('['); var e = raw.LastIndexOf(']');
        if (s < 0 || e <= s) return;
        var facts = JsonSerializer.Deserialize<List<string>>(raw[s..(e + 1)]);
        if (facts == null) return;
        foreach (var f in facts) await brain.RememberAsync(f);
    }
    catch { }
}

// ── Think-block filter (qwen3, deepseek-r1, QwQ) ───────────────────────────
// Strips <think>...</think> reasoning blocks from streamed tokens so they
// never reach the 3D renderer or the user. Works across token boundaries.
static string FilterThinkTokens(string token, ref bool inThink, StringBuilder thinkBuf)
{
    thinkBuf.Append(token);
    var sb  = new StringBuilder();
    var buf = thinkBuf.ToString();
    thinkBuf.Clear();

    int i = 0;
    while (i < buf.Length)
    {
        if (!inThink)
        {
            int open = buf.IndexOf("<think>", i, StringComparison.OrdinalIgnoreCase);
            if (open < 0) { sb.Append(buf[i..]); break; }
            sb.Append(buf[i..open]);   // text before <think>
            inThink = true;
            i = open + 7;              // skip <think>
        }
        else
        {
            int close = buf.IndexOf("</think>", i, StringComparison.OrdinalIgnoreCase);
            if (close < 0) { thinkBuf.Append(buf[i..]); break; }  // hold partial block
            inThink = false;
            i = close + 8;             // skip </think>
        }
    }
    return sb.ToString();
}

// ── Web tool pre-pass ───────────────────────────────────────────────────────
// Before streaming the final reply we give the model up to 3 rounds to call
// web_search / web_fetch. Results are injected into the system prompt so the
// main streaming call can reference them without needing its own tool loop.
async Task<string> RunWebToolPassAsync(
    string sysPrompt,
    List<OllamaChatClient.Msg> convHistory,
    string userText)
{
    // Build a minimal JSON history: system + conversation + current user message.
    // (The real conversation history is passed only as context, not modified here.)
    var toolHistory = new List<JsonNode>();
    foreach (var m in convHistory)
        toolHistory.Add(new JsonObject { ["role"] = m.Role, ["content"] = m.Content });

    var toolResults = new StringBuilder();
    try
    {
        for (int round = 0; round < 3; round++)
        {
            var turn = await ollama.RunToolTurnAsync(
                sysPrompt + "\n\nWenn du aktuelle Informationen brauchst, nutze web_search oder web_fetch. " +
                "Wenn du genug Kontext hast, antworte mit leerem content und keinen tool_calls.",
                toolHistory, temperature: 0.2, numCtx, webToolDefs);

            if (turn.ToolCalls.Count == 0) break;

            // Record assistant turn
            toolHistory.Add(new JsonObject { ["role"] = "assistant", ["content"] = turn.Content });

            foreach (var call in turn.ToolCalls)
            {
                string result;
                try
                {
                    result = call.Name is "web_search" or "web_fetch"
                        ? await webTools.ExecuteAsync(call.Name, call.Arguments)
                        : $"Tool '{call.Name}' ist im BrainServer nicht verfügbar.";
                }
                catch (Exception ex) { result = $"Fehler: {ex.Message}"; }

                Console.WriteLine($"[tool] {call.Name} → {result.Length} Zeichen");
                toolHistory.Add(new JsonObject { ["role"] = "tool", ["content"] = result });
                toolResults.AppendLine($"### {call.Name}");
                toolResults.AppendLine(result);
            }
        }
    }
    catch (Exception ex) { Console.WriteLine($"[!] Tool-Pass Fehler: {ex.Message}"); }

    if (toolResults.Length > 0)
        sysPrompt += "\n\nAKTUELLE WEB-RECHERCHE:\n" + toolResults;

    return sysPrompt;
}

// ── WebSocket helpers ───────────────────────────────────────────────────────
static async Task<string?> ReceiveTextAsync(WebSocket ws, byte[] buf)
{
    using var ms = new MemoryStream();
    WebSocketReceiveResult res;
    do
    {
        try { res = await ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None); }
        catch { return null; }
        if (res.MessageType == WebSocketMessageType.Close) return null;
        ms.Write(buf, 0, res.Count);
    } while (!res.EndOfMessage);
    return Encoding.UTF8.GetString(ms.ToArray());
}

static async Task SendAsync(WebSocket ws, object payload)
{
    if (ws.State != WebSocketState.Open) return;
    var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
    try { await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None); }
    catch { }
}
