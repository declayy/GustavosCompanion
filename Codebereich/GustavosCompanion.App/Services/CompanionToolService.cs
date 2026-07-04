using GustavosCompanion.App.Models;
using System.Text.Json.Nodes;

namespace GustavosCompanion.App.Services;

/// <summary>
/// Defines Unity companion tools for Qwen function calling.
/// Yuki calls these tools directly instead of embedding [EMOTION:] tags in text.
///
/// Usage: inject tool definitions into OllamaService.RunAgentTurnAsync,
///        then dispatch returned AgentToolCall list via DispatchAsync.
/// </summary>
public sealed class CompanionToolService
{
    private readonly Action<object>? _send;
    private readonly DatabaseService? _db;

    public CompanionToolService(Action<object>? sendCommand, DatabaseService? db = null)
    {
        _send = sendCommand;
        _db   = db;
    }

    private void Send(object cmd) => _send?.Invoke(cmd);

    // ── Tool schema definitions (Qwen / Ollama format) ────────────────────────

    public static JsonArray GetToolDefinitions() => new()
    {
        BuildTool("set_emotion",
            "Setzt Yukis Gesichtsausdruck und Emotion. Immer aufrufen wenn eine passende Emotion zur Antwort passt.",
            new JsonObject
            {
                ["emotion"] = Enum("Emotion", "joy","sadness","anger","surprise","disgust","fear","neutral","shy","love","excited","embarrassed","proud"),
                ["intensity"] = new JsonObject { ["type"] = "number", ["minimum"] = 0.0, ["maximum"] = 1.0,
                                                 ["description"] = "Stärke der Emotion (0=kaum, 1=maximal)" }
            },
            ["emotion"]),

        BuildTool("play_animation",
            "Spielt eine Animations-Clip oder Geste ab. Nutze dies für Bewegungen, Reaktionen und Posen.",
            new JsonObject
            {
                ["clip"] = Enum("AnimClip",
                    "idle_default","idle_thinking","idle_happy","idle_sad",
                    "wave_hello","wave_goodbye","nod_yes","shake_no",
                    "stretch_morning","yawn","laugh","giggle","clap",
                    "point_at_user","hug_self","cross_arms","hands_on_hips",
                    "sit_down","stand_up","turn_around","bow",
                    "lip_bite","hair_tuck","look_away","look_at_camera"),
                ["blend_out"] = new JsonObject { ["type"] = "number", ["description"] = "Überblend-Zeit in Sekunden (default 0.3)" }
            },
            ["clip"]),

        BuildTool("set_lighting",
            "Ändert die Stimmungsbeleuchtung im Raum passend zur Situation.",
            new JsonObject
            {
                ["preset"] = Enum("LightPreset",
                    "morning_warm","day_neutral","evening_golden","night_cool",
                    "night_cozy","romantic_dim","dramatic_contrast","soft_fill",
                    "outdoor_bright","blue_hour","neon_purple","candlelight")
            },
            ["preset"]),

        BuildTool("set_outfit",
            "Wechselt Yukis Outfit. Nur bei Beziehungslevel 5+ verfügbar für intime Outfits.",
            new JsonObject
            {
                ["outfit"] = Enum("Outfit", "casual","dress","sportswear","pajamas","swimwear",
                                            "underwear","lingerie","nude","formal","kimono")
            },
            ["outfit"]),

        BuildTool("set_background",
            "Ändert den Hintergrund / die Szene.",
            new JsonObject
            {
                ["scene"] = Enum("Scene","bedroom","living_room","kitchen","rooftop","park",
                                         "cafe","library","beach","onsen","study_room"),
                ["time_of_day"] = Enum("TimeOfDay", "morning","afternoon","evening","night","")
            },
            ["scene"]),

        BuildTool("set_camera",
            "Bewegt die Kamera für dramatische oder intime Perspektiven.",
            new JsonObject
            {
                ["shot"] = Enum("CameraShot",
                    "full_body","waist_up","portrait","close_up","over_shoulder",
                    "low_angle","high_angle","dutch_tilt","default")
            },
            ["shot"]),

        BuildTool("set_morph",
            "Passt einen Körper-Blendshape-Wert an (Character Creator).",
            new JsonObject
            {
                ["morph"] = new JsonObject { ["type"] = "string",
                    ["description"] = "Morph-Name z.B. bustSize, hipWidth, waistSize, shoulderWidth, height" },
                ["value"] = new JsonObject { ["type"] = "number", ["minimum"] = 0.0, ["maximum"] = 1.0 }
            },
            ["morph","value"]),

        BuildTool("show_notification",
            "Zeigt eine Desktop-Benachrichtigung oder einen kurzen Hinweis.",
            new JsonObject
            {
                ["title"]   = new JsonObject { ["type"] = "string" },
                ["message"] = new JsonObject { ["type"] = "string" }
            },
            ["title","message"]),

        BuildTool("save_memory",
            "Speichert einen wichtigen Fakt über den Nutzer dauerhaft in der Datenbank — über Sitzungen hinaus. " +
            "Nutze dies sobald du etwas Wichtiges über den Nutzer lernst: Name, Hobbies, Beruf, Vorlieben, Abneigungen, persönliche Ereignisse.",
            new JsonObject
            {
                ["key"]      = new JsonObject { ["type"] = "string",
                    ["description"] = "Kurzer eindeutiger Schlüssel z.B. 'user_name', 'user_hobby', 'user_job'" },
                ["value"]    = new JsonObject { ["type"] = "string",
                    ["description"] = "Der zu speichernde Wert" },
                ["category"] = Enum("MemoryCategory", "name","preference","fact","relationship","event")
            },
            ["key","value"])
    };

    // ── Dispatch: execute tool call → Unity command ────────────────────────────

    public async Task DispatchAsync(AgentToolCall call, CancellationToken ct = default)
    {
        var log = AppLogger.ForUnity(call.Name);
        log.Debug("Tool call: {Name} args={Args}", call.Name, call.Arguments?.ToJsonString());

        try
        {
            switch (call.Name)
            {
                case "set_emotion":
                    Send(new
                    {
                        cmd       = "setEmotion",
                        emotion   = call.Arguments?["emotion"]?.GetValue<string>() ?? "neutral",
                        intensity = call.Arguments?["intensity"]?.GetValue<double>() ?? 0.7
                    });
                    break;

                case "play_animation":
                    Send(new
                    {
                        cmd      = "playClip",
                        clip     = call.Arguments?["clip"]?.GetValue<string>() ?? "idle_default",
                        blendOut = call.Arguments?["blend_out"]?.GetValue<double>() ?? 0.3
                    });
                    break;

                case "set_lighting":
                    Send(new
                    {
                        cmd    = "setLighting",
                        preset = call.Arguments?["preset"]?.GetValue<string>() ?? "day_neutral"
                    });
                    break;

                case "set_outfit":
                    Send(new
                    {
                        cmd    = "setOutfit",
                        outfit = call.Arguments?["outfit"]?.GetValue<string>() ?? "casual"
                    });
                    break;

                case "set_background":
                    Send(new
                    {
                        cmd       = "setBackground",
                        scene     = call.Arguments?["scene"]?.GetValue<string>() ?? "bedroom",
                        timeOfDay = call.Arguments?["time_of_day"]?.GetValue<string>() ?? ""
                    });
                    break;

                case "set_camera":
                    Send(new
                    {
                        cmd  = "setCamera",
                        shot = call.Arguments?["shot"]?.GetValue<string>() ?? "default"
                    });
                    break;

                case "set_morph":
                    Send(new
                    {
                        cmd   = "setMorph",
                        morph = call.Arguments?["morph"]?.GetValue<string>() ?? "",
                        value = call.Arguments?["value"]?.GetValue<double>() ?? 0.5
                    });
                    break;

                case "show_notification":
                    NotificationRequested?.Invoke(
                        call.Arguments?["title"]?.GetValue<string>()   ?? "Yuki",
                        call.Arguments?["message"]?.GetValue<string>() ?? "");
                    break;

                case "save_memory":
                    var memKey   = call.Arguments?["key"]?.GetValue<string>()      ?? "";
                    var memVal   = call.Arguments?["value"]?.GetValue<string>()    ?? "";
                    var memCat   = call.Arguments?["category"]?.GetValue<string>() ?? "fact";
                    if (!string.IsNullOrWhiteSpace(memKey) && !string.IsNullOrWhiteSpace(memVal))
                    {
                        _db?.UpsertMemory(memKey, memVal, memCat);
                        log.Information("Memory saved: [{Cat}] {Key}={Val}", memCat, memKey, memVal);
                    }
                    break;

                default:
                    log.Warning("Unknown tool call: {Name}", call.Name);
                    break;
            }
        }
        catch (Exception ex)
        {
            log.Error(ex, "Tool dispatch failed for {Name}", call.Name);
        }

        await Task.CompletedTask;
    }

    /// Dispatches all tool calls from an agent turn.
    /// Independent IPC sends run in parallel (Unity handles them via its own queue).
    public async Task DispatchAllAsync(IEnumerable<AgentToolCall> calls, CancellationToken ct = default)
    {
        var tasks = calls
            .Where(_ => !ct.IsCancellationRequested)
            .Select(call => DispatchAsync(call, ct));
        await Task.WhenAll(tasks);
    }

    /// Raised when the LLM wants to show a desktop notification.
    public event Action<string, string>? NotificationRequested;

    // ── Convenience shortcuts (used by streaming-mode emotion routing) ───────

    /// Send detected emotion directly to Unity without going through Qwen tool calling.
    /// Called from FinishAssistantTurn() so streaming-mode responses also animate.
    public void SendEmotion(string emotion, double intensity = 0.75)
        => Send(new { cmd = "setEmotion", emotion, intensity });

    /// Send an animation clip directly to Unity.
    public void SendAnimation(string clip, double blendOut = 0.3)
        => Send(new { cmd = "playClip", clip, blendOut });

    // ── Tool name routing helper ──────────────────────────────────────────────

    private static readonly HashSet<string> _companionToolNames = new()
    {
        "set_emotion","play_animation","set_lighting","set_outfit",
        "set_background","set_camera","set_morph","show_notification","save_memory"
    };

    public static bool IsCompanionTool(string name) => _companionToolNames.Contains(name);

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static JsonObject BuildTool(string name, string description,
        JsonObject properties, params string[] required)
    {
        var req = new JsonArray();
        foreach (var r in required) req.Add(r);

        return new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"]        = name,
                ["description"] = description,
                ["parameters"]  = new JsonObject
                {
                    ["type"]       = "object",
                    ["properties"] = properties,
                    ["required"]   = req
                }
            }
        };
    }

    private static JsonObject Enum(string description, params string[] values)
    {
        var arr = new JsonArray();
        foreach (var v in values) arr.Add(v);
        return new JsonObject
        {
            ["type"]        = "string",
            ["description"] = description,
            ["enum"]        = arr
        };
    }
}
