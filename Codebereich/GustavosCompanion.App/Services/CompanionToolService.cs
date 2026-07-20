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
    public ImageGenerationService? ImageGen { get; set; }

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
                ["emotion"] = Enum("Emotion", "joy","sadness","anger","surprise","disgust","fear","neutral","shy","love","excited","embarrassed","proud","seductive","playful","confident","curious","dreamy"),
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
                ["outfit"] = Enum("Outfit",
                    "casual","dress","sportswear","pajamas","swimwear","bikini",
                    "lingerie","nude","nude_partial","formal","kimono","schoolgirl","maid")
            },
            ["outfit"]),

        BuildTool("set_background",
            "Ändert den Hintergrund / die Szene.",
            new JsonObject
            {
                ["scene"] = Enum("Scene",
                    "bedroom","living_room","kitchen","rooftop","park",
                    "cafe","library","beach","onsen","study_room",
                    "hotel","forest","red_light","dungeon","sakura",
                    "pool","office","night","space","gym",
                    "nature","cyber","studio","void"),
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
            ["key","value"]),

        BuildTool("play_pose",
            "Spielt eine benannte Pose aus der vollständigen Pose-Bibliothek (75+ Posen). Für präzise Körperposen besser als play_animation.",
            new JsonObject
            {
                ["name"] = Enum("PoseName",
                    // basic
                    "idle","cool","wave","nod","shake","think","excited","shy","alluring_look",
                    "arms_crossed","hands_on_hips","point","clap","bow","spin","stretch","stretch_back",
                    "jazz_hands","peace_sign","idol_pose","look_away","embrace_self",
                    // romantic/intimate
                    "hip_sway","hip_pop","seductive_lean","chest_forward","lounging","sprawl",
                    "kneel","present_self","hands_behind_back","over_shoulder_glance",
                    "crossed_legs_sit","pillow_hug","peek_behind","hair_flip","touch_lips",
                    // expressive
                    "thinking_chin","head_tilt","facepalm","hands_up_surprised","hand_on_cheek",
                    "prayer_hands","victory_pose","thumbs_up","air_guitar","disco_point",
                    // dynamic
                    "blow_kiss","head_down","show_back","reach_up","sleep","snuggle_lean",
                    "head_scratch","write_in_air","remove_hoodie","runway","jump","run_away",
                    "cartwheel","handstand"),
                ["hold"] = new JsonObject { ["type"] = "number", ["description"] = "Haltezeit der Pose in Sekunden (default: auto)" }
            },
            ["name"]),

        BuildTool("set_body_morphs_bulk",
            "Setzt mehrere Körper-Morphs gleichzeitig. Effizienter als mehrere set_morph Aufrufe.",
            new JsonObject
            {
                ["morphs"] = new JsonObject
                {
                    ["type"]        = "object",
                    ["description"] = "Morph-Name → Wert (0-1). Bekannte Morphs: bustSize, hipWidth, waistSize, shoulderWidth, height, bodyFat, muscular, slender"
                }
            },
            ["morphs"]),

        BuildTool("generate_image",
            "Generiert ein Bild per Stable Diffusion (AUTOMATIC1111 lokal). Gibt den Dateipfad des generierten Bildes zurück.",
            new JsonObject
            {
                ["prompt"]          = new JsonObject { ["type"] = "string", ["description"] = "Positiver Prompt auf Englisch" },
                ["negative_prompt"] = new JsonObject { ["type"] = "string", ["description"] = "Negativer Prompt (optional)" },
                ["width"]           = new JsonObject { ["type"] = "integer", ["description"] = "Breite in Pixel (default 512)" },
                ["height"]          = new JsonObject { ["type"] = "integer", ["description"] = "Höhe in Pixel (default 768)" },
                ["steps"]           = new JsonObject { ["type"] = "integer", ["description"] = "Samplingschritte (default 20)" }
            },
            ["prompt"])
    };

    // ── Dispatch: execute tool call → Unity command ────────────────────────────

    public async Task<string> DispatchAsync(AgentToolCall call, CancellationToken ct = default)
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
                        type      = "preset",
                        value     = call.Arguments?["scene"]?.GetValue<string>() ?? "bedroom",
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
                        return $"Erinnerung gespeichert: [{memCat}] {memKey} = {memVal}";
                    }
                    return "Erinnerung konnte nicht gespeichert werden (fehlende Felder).";


                case "play_pose":
                    var poseName = call.Arguments?["name"]?.GetValue<string>() ?? "";
                    if (!string.IsNullOrWhiteSpace(poseName))
                    {
                        var poseHoldNode = call.Arguments?["hold"];
                        if (poseHoldNode != null)
                            Send(new { cmd = "playPose", name = poseName, hold = poseHoldNode.GetValue<double>() });
                        else
                            Send(new { cmd = "playPose", name = poseName });
                    }
                    break;

                case "set_body_morphs_bulk":
                    var bulkMorphNode = call.Arguments?["morphs"];
                    if (bulkMorphNode != null)
                    {
                        var morphJson = bulkMorphNode.ToJsonString();
                        Send(new { cmd = "setBodyMorphs", morphs = morphJson });
                    }
                    break;

                case "generate_image":
                    if (ImageGen != null)
                    {
                        var imgPrompt = call.Arguments?["prompt"]?.GetValue<string>()          ?? "";
                        var imgNeg    = call.Arguments?["negative_prompt"]?.GetValue<string>() ?? "";
                        int imgW      = call.Arguments?["width"]?.GetValue<int>()              ?? 512;
                        int imgH      = call.Arguments?["height"]?.GetValue<int>()             ?? 768;
                        int imgSteps  = call.Arguments?["steps"]?.GetValue<int>()              ?? 20;
                        var imgPath   = await ImageGen.GenerateAsync(imgPrompt, imgNeg, imgW, imgH, imgSteps, ct: ct);
                        if (imgPath != null)
                        {
                            ImageGenerated?.Invoke(imgPath);
                            log.Information("Image generated: {Path}", imgPath);
                            return $"Bild generiert und im Chat angezeigt. Pfad: {imgPath}";
                        }
                        log.Warning("Image generation failed for prompt: {Prompt}", imgPrompt);
                        return "Bilderstellung fehlgeschlagen (Stable Diffusion nicht erreichbar oder Fehler).";
                    }
                    return "Bilderstellung nicht verfügbar (kein ImageGen-Dienst konfiguriert).";


                default:
                    log.Warning("Unknown tool call: {Name}", call.Name);
                    return $"Unbekannter Tool-Aufruf: {call.Name}";
            }
        }
        catch (Exception ex)
        {
            log.Error(ex, "Tool dispatch failed for {Name}", call.Name);
            return $"Fehler beim Ausführen von {call.Name}: {ex.Message}";
        }

        return "ok";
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

    /// Raised when the LLM generates an image — arg is the absolute file path.
    public event Action<string>? ImageGenerated;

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
        "set_background","set_camera","set_morph","show_notification","save_memory",
        "play_pose","set_body_morphs_bulk","generate_image"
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
