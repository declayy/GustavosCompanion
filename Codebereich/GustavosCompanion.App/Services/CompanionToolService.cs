using GustavosCompanion.App.Models;
using Newtonsoft.Json.Linq;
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
    private static readonly HttpClient _avatarStatusClient = new() { Timeout = TimeSpan.FromSeconds(2) };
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
        BuildTool("get_avatar_capabilities",
            "Liest aus, welche Morphs, Materialgruppen und Outfits der gerade aktive Avatar tatsächlich unterstützt. Vor jeder vom Modell abhängigen Körper- oder Aussehensänderung aufrufen.",
            new JsonObject(),
            []),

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
            "Passt einen vom aktiven Avatar tatsächlich unterstützten Blendshape-Wert an. Erst die Avatar-Fähigkeiten abfragen; keine Morph-Namen erfinden.",
            new JsonObject
            {
                ["morph"] = new JsonObject { ["type"] = "string",
                    ["description"] = "Morph-Name z.B. bustSize, hipWidth, waistSize, shoulderWidth, height" },
                ["value"] = new JsonObject { ["type"] = "number", ["minimum"] = -1.0, ["maximum"] = 1.0,
                    ["description"] = "Normalisierter Blendshape-Wert; negative Werte sind für Morphs mit Gegenrichtung erlaubt." }
            },
            ["morph","value"]),

        BuildTool("set_material_color",
            "Ändert eine vom aktiven Avatar unterstützte Materialfarbe. Erst die Avatar-Fähigkeiten abfragen; nur gemeldete Materialgruppen verwenden.",
            new JsonObject
            {
                ["key"] = new JsonObject { ["type"] = "string", ["description"] = "Exakter Schlüssel aus supportedMaterials der aktuellen Avatar-Fähigkeiten." },
                ["color"] = new JsonObject { ["type"] = "string", ["pattern"] = "^#[0-9A-Fa-f]{6}$", ["description"] = "Farbe im Format #RRGGBB" }
            },
            ["key", "color"]),

        BuildTool("set_avatar_model",
            "Lädt ein vorhandenes VRM-Modell (.vrm) oder einen vorbereiteten DAZ/Unity AssetBundle-Charakter (.bundle/.unity3d) aus einem absoluten lokalen Dateipfad. Nur ausführen, wenn der Nutzer ein Modell nennt oder auswählt.",
            new JsonObject
            {
                ["path"] = new JsonObject { ["type"] = "string", ["description"] = "Absoluter Pfad zu einer vorhandenen .vrm-, .bundle- oder .unity3d-Datei" }
            },
            ["path"]),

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
            "Spielt eine vorhandene eingebaute oder gelernte statische Pose ab.",
            new JsonObject
            {
                ["name"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 64 },
                ["hold"] = new JsonObject { ["type"] = "number", ["description"] = "Haltezeit der Pose in Sekunden (default: auto)" }
            },
            ["name"]),

        BuildTool("play_motion",
            "Spielt eine zuvor gelernte mehrteilige Bewegung über ihre gespeicherten Keyframes erneut ab.",
            new JsonObject { ["name"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 64 } },
            ["name"]),

        BuildTool("learn_motion",
            "Lernt eine beschriebene Bewegung als dauerhafte Keyframe-Folge und spielt sie sofort ab. Zerlege den Bewegungsablauf in 2–10 zeitlich geordnete Schlüsselmomente, jeweils mit lokaler Euler-Rotation für passende Humanoid-Bones. Nutze plausible Winkel und Zeitspannen; die Bewegung ist danach über play_motion mit demselben Namen wiederverwendbar.",
            new JsonObject
            {
                ["name"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 64, ["pattern"] = "^[A-Za-z0-9_-]+$" },
                ["description"] = new JsonObject { ["type"] = "string", ["minLength"] = 5, ["maxLength"] = 400 },
                ["frames"] = new JsonObject
                {
                    ["type"] = "array", ["minItems"] = 2, ["maxItems"] = 10,
                    ["description"] = "Zeitlich geordnete Keyframes; Summe der Dauer höchstens 60 Sekunden.",
                    ["items"] = LearnedMotionFrameSchema()
                }
            },
            ["name", "description", "frames"]),

        BuildTool("set_body_morphs_bulk",
            "Setzt beliebig viele Körper-Morphs gleichzeitig. Vorher get_avatar_capabilities aufrufen und ausschließlich die dort exakt gemeldeten supportedMorphs verwenden. Werte: -1 bis 1; negative Werte erlauben die Gegenrichtung eines Morphs.",
            new JsonObject
            {
                ["morphs"] = new JsonObject
                {
                    ["type"]        = "object",
                    ["description"] = "Exakte Namen aus supportedMorphs → Wert (-1 bis 1); die verfügbaren Namen unterscheiden sich pro Avatar."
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
                case "get_avatar_capabilities":
                    var capabilities = await GetAvatarCapabilitiesAsync(ct);
                    return capabilities?.ToString(Newtonsoft.Json.Formatting.None) ?? "Avatar-Fähigkeiten nicht verfügbar. 3D-Ansicht starten und Avatar laden.";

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
                    var outfit = call.Arguments?["outfit"]?.GetValue<string>() ?? "casual";
                    var outfitCapabilities = await GetAvatarCapabilitiesAsync(ct);
                    if (outfitCapabilities == null || !ContainsCapability(outfitCapabilities, "supportedOutfits", outfit))
                        return $"Outfit '{outfit}' wird vom aktiven Avatar nicht unterstützt. Rufe get_avatar_capabilities auf und wähle ein gemeldetes Outfit.";
                    Send(new
                    {
                        cmd    = "setOutfit",
                        outfit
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
                    var morphName = call.Arguments?["morph"]?.GetValue<string>() ?? "";
                    var morphValue = call.Arguments?["value"]?.GetValue<double>() ?? 0.5;
                    var morphCapabilities = await GetAvatarCapabilitiesAsync(ct);
                    if (morphCapabilities == null || !ContainsCapability(morphCapabilities, "supportedMorphs", morphName))
                        return $"Morph '{morphName}' wird vom aktiven Avatar nicht unterstützt. Rufe get_avatar_capabilities auf und verwende einen gemeldeten Namen.";
                    if (!double.IsFinite(morphValue) || morphValue is < -1 or > 1)
                        return "Morph-Wert muss zwischen -1 und 1 liegen.";
                    Send(new
                    {
                        cmd = "setMorph", morph = morphName, value = morphValue
                    });
                    break;

                case "set_material_color":
                    var materialKey = call.Arguments?["key"]?.GetValue<string>() ?? "";
                    var materialColor = call.Arguments?["color"]?.GetValue<string>() ?? "";
                    if (!System.Text.RegularExpressions.Regex.IsMatch(materialColor, "^#[0-9A-Fa-f]{6}$"))
                        return "Ungültige Farbe. Erwartet #RRGGBB.";
                    var materialCapabilities = await GetAvatarCapabilitiesAsync(ct);
                    if (materialCapabilities == null || !ContainsCapability(materialCapabilities, "supportedMaterials", materialKey))
                        return $"Materialgruppe '{materialKey}' wird vom aktiven Avatar nicht unterstützt. Rufe get_avatar_capabilities auf.";
                    Send(new { cmd = "setMaterialColor", key = materialKey, hex = materialColor });
                    break;

                case "set_avatar_model":
                    var modelPath = call.Arguments?["path"]?.GetValue<string>() ?? "";
                    var extension = Path.GetExtension(modelPath);
                    if (modelPath.Length > 2048 || !Path.IsPathFullyQualified(modelPath) || !File.Exists(modelPath))
                        return "Modell nicht gefunden. Bitte einen absoluten Pfad zu einer vorhandenen VRM- oder DAZ-Bundle-Datei angeben.";
                    if (string.Equals(extension, ".vrm", StringComparison.OrdinalIgnoreCase))
                        Send(new { cmd = "loadVrm", path = modelPath });
                    else if (string.Equals(extension, ".bundle", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(extension, ".unity3d", StringComparison.OrdinalIgnoreCase))
                        Send(new { cmd = "loadDaz", path = modelPath });
                    else
                        return "Nicht unterstütztes Modellformat. Erwartet .vrm, .bundle oder .unity3d.";
                    return "Modell wird geladen. Die tatsächlich verfügbaren Morphs, Materialien und Outfits werden anschließend neu erkannt.";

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

                case "play_motion":
                    var motionName = call.Arguments?["name"]?.GetValue<string>()?.Trim() ?? "";
                    if (!System.Text.RegularExpressions.Regex.IsMatch(motionName, "^[A-Za-z0-9_-]{1,64}$"))
                        return "Ungültiger Bewegungsname.";
                    Send(new { cmd = "playLearnedMotion", name = motionName });
                    return $"Bewegung '{motionName}' wurde zum Abspielen gesendet.";

                case "learn_motion":
                    var learnedName = call.Arguments?["name"]?.GetValue<string>()?.Trim() ?? "";
                    var movement = call.Arguments?["description"]?.GetValue<string>()?.Trim() ?? "";
                    var frameInput = call.Arguments?["frames"] as JsonArray;
                    if (!System.Text.RegularExpressions.Regex.IsMatch(learnedName, "^[A-Za-z0-9_-]{1,64}$") ||
                        movement.Length is < 5 or > 400 || frameInput == null || frameInput.Count is < 2 or > 10)
                        return "Bewegung konnte nicht gelernt werden: Name, Beschreibung oder Keyframe-Folge ungültig.";
                    var learnedFrames = new List<object>();
                    var totalDuration = 0d;
                    foreach (var frameNode in frameInput)
                    {
                        if (frameNode is not JsonObject frame || frame["bones"] is not JsonArray bones || bones.Count is < 1 or > 32 ||
                            !TryNumber(frame["duration"], out var duration) || duration is < 0.1 or > 10)
                            return "Bewegung konnte nicht gelernt werden: ein Keyframe ist ungültig.";
                        totalDuration += duration;
                        var learnedBones = new List<object>();
                        foreach (var boneNode in bones)
                        {
                            if (boneNode is not JsonObject bone)
                                return "Bewegung konnte nicht gelernt werden: jeder Knochen muss ein Objekt sein.";
                            var boneName = bone["bone"]?.GetValue<string>() ?? "";
                            if (!LearnableBones.Contains(boneName) ||
                                !TryAngle(bone["x"], out var x) || !TryAngle(bone["y"], out var y) ||
                                !TryAngle(bone["z"], out var z))
                                return $"Bewegung konnte nicht gelernt werden: ungültiger Bone oder Winkel bei {boneName}.";
                            var blend = TryNumber(bone["blend"], out var blendValue)
                                ? Math.Clamp(blendValue, 0.05, 1.5) : 0.5;
                            learnedBones.Add(new { bone = boneName, ex = x, ey = y, ez = z, blend });
                        }
                        learnedFrames.Add(new { duration, bones = learnedBones });
                    }
                    if (totalDuration > 60) return "Die gesamte Bewegung darf höchstens 60 Sekunden dauern.";
                    Send(new
                    {
                        cmd = "learnMotion", name = learnedName, description = movement,
                        frames = learnedFrames
                    });
                    return $"Bewegung '{learnedName}' mit {learnedFrames.Count} Keyframes gelernt und zum Abspielen gesendet.";

                case "set_body_morphs_bulk":
                    var bulkMorphNode = call.Arguments?["morphs"];
                    if (bulkMorphNode != null)
                    {
                        if (bulkMorphNode is not JsonObject bulkMorphObject)
                            return "Morphs müssen als Objekt mit Morph-Namen und Zahlenwerten übergeben werden.";
                        var requestedMorphs = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                        foreach (var item in bulkMorphObject)
                        {
                            if (!TryNumber(item.Value, out var value))
                                return $"Ungültiger Zahlenwert für Morph '{item.Key}'.";
                            requestedMorphs[item.Key] = value;
                        }
                        var bulkCapabilities = await GetAvatarCapabilitiesAsync(ct);
                        if (bulkCapabilities == null)
                            return "Avatar-Fähigkeiten nicht verfügbar. 3D-Ansicht starten und Avatar laden.";
                        var unsupported = requestedMorphs.Keys
                            .Where(name => !ContainsCapability(bulkCapabilities, "supportedMorphs", name)).ToArray();
                        if (unsupported.Length > 0)
                            return "Diese Morphs unterstützt der aktive Avatar nicht: " + string.Join(", ", unsupported);
                        if (requestedMorphs.Values.Any(value => !double.IsFinite(value) || value is < -1 or > 1))
                            return "Morph-Werte müssen zwischen -1 und 1 liegen.";
                        var morphJson = System.Text.Json.JsonSerializer.Serialize(requestedMorphs);
                        Send(new { cmd = "setBodyMorphs", morphs = morphJson });
                        return $"{requestedMorphs.Count} Körperdetails aktualisiert.";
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
        "get_avatar_capabilities","set_emotion","play_animation","set_lighting","set_outfit",
        "set_background","set_camera","set_morph","show_notification","save_memory",
        "set_material_color","set_avatar_model","play_pose","play_motion","learn_motion","set_body_morphs_bulk","generate_image"
    };

    public static bool IsCompanionTool(string name) => _companionToolNames.Contains(name);

    private static readonly HashSet<string> LearnableBones = new(StringComparer.OrdinalIgnoreCase)
    {
        "Hips","Spine","Chest","UpperChest","Neck","Head","LeftShoulder","RightShoulder",
        "LeftUpperArm","RightUpperArm","LeftLowerArm","RightLowerArm","LeftHand","RightHand",
        "LeftIndexDistal","LeftIndexIntermediate","LeftIndexProximal","RightIndexDistal","RightIndexIntermediate","RightIndexProximal",
        "LeftThumbDistal","LeftThumbIntermediate","LeftThumbProximal","RightThumbDistal","RightThumbIntermediate","RightThumbProximal",
        "LeftUpperLeg","RightUpperLeg","LeftLowerLeg","RightLowerLeg","LeftFoot","RightFoot","LeftToes","RightToes"
    };

    private static bool TryAngle(JsonNode? node, out double value)
    {
        value = 0;
        return TryNumber(node, out value) && value is >= -180 and <= 180;
    }

    private static bool TryNumber(JsonNode? node, out double value) =>
        double.TryParse(node?.ToJsonString(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static async Task<JObject?> GetAvatarCapabilitiesAsync(CancellationToken ct)
    {
        try
        {
            using var response = await _avatarStatusClient.GetAsync("http://127.0.0.1:8378/status", ct);
            if (!response.IsSuccessStatusCode) return null;
            var value = JObject.Parse(await response.Content.ReadAsStringAsync(ct));
            return (bool?)value["connected"] == true ? value : null;
        }
        catch { return null; }
    }

    private static bool ContainsCapability(JObject capabilities, string key, string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        (capabilities[key] as JArray)?.Values<string>().Any(item =>
            string.Equals(item, value, StringComparison.OrdinalIgnoreCase)) == true;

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

    private static JsonObject LearnedMotionFrameSchema() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["duration"] = new JsonObject { ["type"] = "number", ["minimum"] = 0.1, ["maximum"] = 10 },
            ["bones"] = new JsonObject
            {
                ["type"] = "array", ["minItems"] = 1, ["maxItems"] = 32,
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["bone"] = Enum("Humanoid bone", "Hips","Spine","Chest","UpperChest","Neck","Head",
                            "LeftShoulder","RightShoulder","LeftUpperArm","RightUpperArm","LeftLowerArm","RightLowerArm",
                            "LeftHand","RightHand","LeftIndexDistal","LeftIndexIntermediate","LeftIndexProximal",
                            "RightIndexDistal","RightIndexIntermediate","RightIndexProximal","LeftThumbDistal",
                            "LeftThumbIntermediate","LeftThumbProximal","RightThumbDistal","RightThumbIntermediate",
                            "RightThumbProximal","LeftUpperLeg","RightUpperLeg","LeftLowerLeg","RightLowerLeg",
                            "LeftFoot","RightFoot","LeftToes","RightToes"),
                        ["x"] = new JsonObject { ["type"] = "number", ["minimum"] = -180, ["maximum"] = 180 },
                        ["y"] = new JsonObject { ["type"] = "number", ["minimum"] = -180, ["maximum"] = 180 },
                        ["z"] = new JsonObject { ["type"] = "number", ["minimum"] = -180, ["maximum"] = 180 },
                        ["blend"] = new JsonObject { ["type"] = "number", ["minimum"] = 0.05, ["maximum"] = 1.5 }
                    },
                    ["required"] = new JsonArray("bone", "x", "y", "z"),
                    ["additionalProperties"] = false
                }
            }
        },
        ["required"] = new JsonArray("duration", "bones"),
        ["additionalProperties"] = false
    };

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
