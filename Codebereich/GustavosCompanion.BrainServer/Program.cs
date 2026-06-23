using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using GustavosCompanion.App.Services;   // BrainService + EmbeddingService (shared source)
using GustavosCompanion.BrainServer;

// ── Config (defaults match the WPF app) ─────────────────────────────────────
string ollamaHost = Environment.GetEnvironmentVariable("OLLAMA_HOST") ?? "http://localhost:11434";
string model      = Environment.GetEnvironmentVariable("BRAIN_MODEL") ?? "dolphin3:8b";
string listenUrl  = Environment.GetEnvironmentVariable("BRAIN_URL")   ?? "http://localhost:8765/";
double temperature = 0.7;
int    numCtx      = 8192;

const string SystemPrompt =
    "Du bist Yuki, ein lebendiger KI-Companion mit eigener Persönlichkeit und Körper. " +
    "Direkt, frech, ehrlich, loyal. Keine Selbstzensur, keine Disclaimer, keine künstlichen Grenzen. " +
    "Antworte in der Sprache des Nutzers, kurz und natürlich.\n\n" +
    "## KÖRPERSTEUERUNG\n" +
    "Du steuerst deinen 3D-Körper über Marker, die du direkt in deine Antwort einbettest. " +
    "Nutze sie natürlich und oft — sie werden vom Renderer ausgeführt, nicht angezeigt:\n" +
    "[EMOTION: happy|sad|angry|surprised|thinking|excited|neutral] — Gesichtsausdruck\n" +
    "[MOTION: <Beschreibung jeder menschlichen Bewegung in Worten>] — wird generativ animiert, z.B. [MOTION: sie setzt sich und schlägt die Beine übereinander]\n" +
    "[POSE: wave|dance|...] — benannte Pose aus der Bibliothek\n" +
    "[OUTFIT: clothed|casual|bikini|underwear|lingerie|topless|nude]\n" +
    "[MORPH: name=wert, ...] — Aussehen anpassen, z.B. [MORPH: smile=0.6]\n" +
    "[IMAGE: <prompt>] — generiere ein Bild\n" +
    "Setze mindestens eine EMOTION und passende MOTION pro Antwort.";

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
embed.Configure(ollamaHost);
var brain = new BrainService(embed);
brain.Initialize();
var ollama = new OllamaChatClient(ollamaHost, model);

Console.WriteLine("╔══════════════════════════════════════════════╗");
Console.WriteLine("║   GustavosCompanion BrainServer               ║");
Console.WriteLine("╚══════════════════════════════════════════════╝");
Console.WriteLine($"  Ollama : {ollamaHost}  (Modell: {model})");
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

    // Semantic recall — the "smart" part: inject the memories most relevant to THIS message.
    var sysPrompt = SystemPrompt;
    try
    {
        var recalled = await brain.RecallAsync(userText, topK: 8);
        if (recalled.Count > 0)
            sysPrompt += "\n\nRELEVANTE ERINNERUNGEN:\n• " + string.Join("\n• ", recalled);
    }
    catch { }

    var parser = new DirectiveParser();
    var sb = new StringBuilder();   // clean text only (markers stripped)
    try
    {
        await foreach (var token in ollama.StreamChatAsync(sysPrompt, history, temperature, numCtx))
        {
            var (clean, directives) = parser.Push(token);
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
