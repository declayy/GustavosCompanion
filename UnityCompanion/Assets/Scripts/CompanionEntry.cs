using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UniVRM10;
using UnityEngine;

/// Root MonoBehaviour — wires all systems together and handles WPF commands.
/// Supports two character modes:
///   VRM  — anime/semi-realistic via UniVRM (existing)
///   DAZ  — photorealistic Genesis 9 FBX via Daz to Unity Bridge (new)
[RequireComponent(typeof(MainThreadDispatcher))]
[RequireComponent(typeof(PipeServer))]
[RequireComponent(typeof(VrmLoader))]
[RequireComponent(typeof(DazCharacterLoader))]
[RequireComponent(typeof(EmotionController))]
[RequireComponent(typeof(DazEmotionController))]
[RequireComponent(typeof(IdleAnimator))]
[RequireComponent(typeof(DazIdleAnimator))]
[RequireComponent(typeof(CharacterConfigApplier))]
[RequireComponent(typeof(BoneAnimator))]
[RequireComponent(typeof(BackgroundController))]
[RequireComponent(typeof(OutfitController))]
[RequireComponent(typeof(DazPhysicsSetup))]
public class CompanionEntry : MonoBehaviour
{
    PipeServer             _pipe;
    VrmLoader              _vrmLoader;
    DazCharacterLoader     _dazLoader;
    EmotionController      _emotion;
    DazEmotionController   _dazEmotion;
    IdleAnimator           _idle;
    DazIdleAnimator        _dazIdle;
    CharacterConfigApplier _config;
    BoneAnimator           _boneAnim;
    BackgroundController   _background;
    OutfitController       _outfit;
    DazPhysicsSetup        _physics;
    OrbitController        _orbit;
    Camera                 _cam;
    Transform              _orbitPivot;
    Light                  _keyLight, _fillLight, _rimLight;

    bool _isDazMode = false;
    Coroutine _learnedMotionCoroutine;

    void Awake()
    {
        _pipe       = GetComponent<PipeServer>();
        _vrmLoader  = GetComponent<VrmLoader>();
        _dazLoader  = GetComponent<DazCharacterLoader>();
        _emotion    = GetComponent<EmotionController>();
        _dazEmotion = GetComponent<DazEmotionController>();
        _idle       = GetComponent<IdleAnimator>();
        _dazIdle    = GetComponent<DazIdleAnimator>();
        _config     = GetComponent<CharacterConfigApplier>();
        _boneAnim   = GetComponent<BoneAnimator>();
        _background = GetComponent<BackgroundController>();
        _outfit     = GetComponent<OutfitController>();
        _physics    = GetComponent<DazPhysicsSetup>();

        _pipe.LineReceived += OnCommand;

        // VRM events
        _vrmLoader.VrmLoaded += OnVrmLoaded;
        _vrmLoader.VrmError  += msg => _pipe.Send($"{{\"event\":\"vrmError\",\"message\":{JsonConvert.SerializeObject(msg)}}}");

        // DAZ events
        _dazLoader.CharacterLoaded += OnDazLoaded;
        _dazLoader.CharacterError  += msg => _pipe.Send($"{{\"event\":\"dazError\",\"message\":{JsonConvert.SerializeObject(msg)}}}");
    }

    void Start()
    {
        // 30fps is plenty for an idle companion — saves CPU/GPU when embedded in WPF
        Application.targetFrameRate = 30;
        QualitySettings.vSyncCount  = 0; // disable vsync so targetFrameRate takes effect

        SetupCamera();
        SetupLights();

        // Auto-load DAZ character or VRM fallback
        TryLoadBundledCharacter();
    }

    void TryLoadBundledCharacter()
    {
        // DAZ character takes priority — check StreamingAssets/YukiDaz/ first
        var dazPath = System.IO.Path.Combine(Application.streamingAssetsPath, "YukiDaz");
        if (System.IO.Directory.Exists(dazPath))
        {
            var bundles = System.IO.Directory.GetFiles(dazPath, "*.bundle");
            if (bundles.Length > 0)
            {
                Debug.Log($"[CompanionEntry] Auto-loading DAZ character: {bundles[0]}");
                _dazLoader.LoadCharacter(bundles[0]);
                return;
            }
        }

        // Fall back to VRM
        var vrmCandidates = new[]
        {
            System.IO.Path.Combine(Application.streamingAssetsPath, "yuki.vrm"),
            System.IO.Path.Combine(Application.dataPath, "yuki.vrm"),
        };
        foreach (var path in vrmCandidates)
        {
            if (System.IO.File.Exists(path))
            {
                Debug.Log($"[CompanionEntry] Auto-loading bundled VRM: {path}");
                _vrmLoader.LoadVrm(path);
                return;
            }
        }
    }

    // ── DAZ character loaded ───────────────────────────────────────────────
    void OnDazLoaded(GameObject character)
    {
        _isDazMode = true;

        _dazEmotion.SetCharacter(character);
        _dazIdle.SetCharacter(character);
        _dazIdle.Emotion = _dazEmotion;
        _boneAnim.SetAnimator(character.GetComponent<Animator>());

        // DAZ body morphs (anatomy) — apply via DazEmotionController BlendShape map
        // CharacterConfigApplier needs the SkinnedMeshRenderer reference for material colors
        _config.SetDazRenderers(_dazLoader.Renderers);

        _outfit.SetCharacter(character);
        _physics.SetCharacter(character);

        AutoFitCamera(character);
        _pipe.Send(JsonConvert.SerializeObject(new
        {
            @event = "dazLoaded",
            mode = "DAZ_Genesis9",
            supportedMorphs = _config.GetBlendShapeNames(),
            supportedMaterials = _config.GetSupportedMaterialKeys(),
            supportedOutfits = _outfit.GetSupportedOutfits()
        }));
        Debug.Log("[CompanionEntry] DAZ Genesis 9 character loaded — HDRP photorealistic mode active");
    }

    // ── VRM loaded ────────────────────────────────────────────────────────
    void OnVrmLoaded(Vrm10Instance instance)
    {
        _isDazMode = false;

        _emotion.SetVrm(instance);
        _idle.SetVrm(instance);
        _idle.Emotion = _emotion;
        _config.SetVrm(instance);
        _boneAnim.SetVrm(instance);
        _outfit.SetCharacter(instance.gameObject);

        AutoFitCamera(instance.gameObject);
        _pipe.Send(JsonConvert.SerializeObject(new
        {
            @event = "vrmLoaded",
            mode = "VRM",
            supportedMorphs = _config.GetBlendShapeNames(),
            supportedMaterials = _config.GetSupportedMaterialKeys(),
            supportedOutfits = _outfit.GetSupportedOutfits()
        }));
    }

    void AutoFitCamera(GameObject vrmObj)
    {
        var bounds = ComputeBounds(vrmObj);
        float h    = bounds.size.y;
        var target = new Vector3(bounds.center.x, bounds.min.y + h * 0.55f, bounds.center.z);

        _cam.transform.position = target + new Vector3(0f, 0f, h * 1.85f);
        _cam.transform.LookAt(target);

        if (_orbit != null)
        {
            if (_orbitPivot == null)
            {
                _orbitPivot = new GameObject("OrbitPivot").transform;
            }
            _orbitPivot.position = target;
            _orbit.SetTarget(_orbitPivot, h * 1.85f);
        }
    }

    // ── WPF command dispatcher ────────────────────────────────────────────
    void OnCommand(string json)
    {
        JObject msg;
        try { msg = JObject.Parse(json); }
        catch { return; }

        string cmd   = msg["cmd"]?.Value<string>() ?? "";
        string msgId = msg["msgId"]?.Value<string>() ?? "";

        switch (cmd)
        {
            case "lipSync":
                // Real-time amplitude from WPF NAudio metering (0-1 peak level, ~50ms cadence)
                var amp = msg["amp"]?.Value<float>() ?? 0f;
                if (_isDazMode) _dazEmotion.SetLipAmp(amp);
                return; // high-frequency, no ack needed
            case "loadVrm":
                _isDazMode = false;
                _vrmLoader.LoadVrm(msg["path"]!.Value<string>()!);
                break;

            case "loadDaz":
                _dazLoader.LoadCharacter(msg["path"]?.Value<string>() ?? "YukiDaz");
                break;

            case "setEmotion":
                var emotionName      = msg["emotion"]?.Value<string>()  ?? "idle";
                var emotionIntensity = msg["intensity"]?.Value<float>() ?? 1.0f;
                if (_isDazMode)
                {
                    if (emotionIntensity < 0.99f)
                        _dazEmotion.SetEmotionIntensity(emotionName, emotionIntensity);
                    else
                        _dazEmotion.SetEmotion(emotionName);
                }
                else _emotion.SetEmotion(emotionName);
                break;

            case "loadConfig":
                var morphs    = msg["morphs"]?.ToObject<Dictionary<string,float>>()  ?? new();
                var materials = msg["materials"]?.ToObject<Dictionary<string,string>>() ?? new();
                _config.ApplyConfig(morphs, materials);
                break;

            case "resetCamera":
                if (_isDazMode && _dazLoader.CurrentCharacter != null)
                    AutoFitCamera(_dazLoader.CurrentCharacter);
                else if (_vrmLoader.CurrentInstance != null)
                    AutoFitCamera(_vrmLoader.CurrentInstance.gameObject);
                _orbit?.ResetView();
                break;

            case "setLight":
                SetLightIntensity("KeyLight",  msg["key"]?.Value<float>()  ?? 1.4f);
                SetLightIntensity("FillLight", msg["fill"]?.Value<float>() ?? 0.5f);
                SetLightIntensity("RimLight",  msg["rim"]?.Value<float>()  ?? 0.6f);
                break;

            case "gesture":
            case "playPose":
                var poseName = msg["name"]?.Value<string>() ?? "";
                float hold   = msg.ContainsKey("hold")
                    ? (msg["hold"]?.Value<float>() ?? PoseLibrary.GetHold(poseName))
                    : PoseLibrary.GetHold(poseName);
                // Named pose from library
                if (!string.IsNullOrEmpty(poseName))
                {
                    _boneAnim?.PlayPose(poseName, hold);  // VRM path
                    if (_isDazMode)
                    {
                        // Try built-in DAZ pose first; fall back to learned pose inline
                        if (DazPoseLibrary.AllPoseNames.Contains(poseName, System.StringComparer.OrdinalIgnoreCase))
                        {
                            _dazIdle?.SetPose(poseName);
                        }
                        else if (LearnedPoseStore.TryGetPose(poseName, out var learnedBones, out float learnedHold))
                        {
                            var inlineObj = new Newtonsoft.Json.Linq.JObject();
                            foreach (var lb in learnedBones)
                            {
                                var euler = lb.LocalRotation.eulerAngles;
                                // BlendSeconds is a duration (VRM), not a 0-1 weight (DAZ).
                                // Use 0.9 so learned poses apply fully with a slight idle-breathing mix.
                                inlineObj[lb.Bone.ToString()] = new Newtonsoft.Json.Linq.JArray(euler.x, euler.y, euler.z, 0.9f);
                            }
                            _dazIdle?.PlayInlinePose(inlineObj, learnedHold);
                        }
                        else
                        {
                            _dazIdle?.SetPose(poseName);  // try anyway (silent no-op if missing)
                        }
                    }
                }
                // [MOTION:] inline bone dict: {cmd:"playPose", bones:{BoneName:[x,y,z,blend],...}}
                else if (msg["bones"] is Newtonsoft.Json.Linq.JObject inlineBones)
                {
                    float inlineHold = msg["hold"]?.Value<float>() ?? 3.0f;
                    _boneAnim?.PlayInlinePose(inlineBones, inlineHold);  // VRM path
                    _dazIdle?.PlayInlinePose(inlineBones, inlineHold);   // DAZ path
                }
                break;

            case "setBodyMorphs":
                // {cmd:"setBodyMorphs", morphs:"{\"bustSize\":0.8,\"hipWidth\":0.6}"}
                var morphsStr = msg["morphs"]?.Value<string>() ?? "{}";
                _config?.ApplyBodyMorphs(morphsStr);
                break;

            case "setBackground":
                var bgType    = msg["type"]?.Value<string>()  ?? "preset";
                var bgValue   = msg["value"]?.Value<string>()
                             ?? msg["name"]?.Value<string>()
                             ?? msg["path"]?.Value<string>()
                             ?? "studio";
                var bgTod     = msg["timeOfDay"]?.Value<string>();
                _background?.SetBackground(bgType, bgValue, bgTod);
                break;

            case "learnPose":
                // {cmd:"learnPose", name:"xyz", hold:2.5, bones:[{bone:"Spine",ex:10,ey:0,ez:0,blend:0.5},...]}
                var poseTok = msg["bones"] as Newtonsoft.Json.Linq.JArray;
                if (poseTok != null && msg["name"] != null)
                {
                    var entry = new LearnedPoseEntry
                    {
                        name  = msg["name"]!.Value<string>()!,
                        description = msg["description"]?.Value<string>() ?? "",
                        hold  = msg["hold"]?.Value<float>() ?? 2.0f,
                        bones = poseTok.ToObject<List<LearnedBone>>() ?? new(),
                    };
                    LearnedPoseStore.Learn(entry);
                    // Immediately play the new pose so the user sees it
                    _boneAnim?.PlayPose(entry.name, entry.hold);  // VRM path
                    // DAZ path: convert LearnedBone[] → inline JObject and play
                    if (_isDazMode && _dazIdle != null)
                    {
                        var inlineObj = new Newtonsoft.Json.Linq.JObject();
                        foreach (var lb in entry.bones)
                            inlineObj[lb.bone] = new Newtonsoft.Json.Linq.JArray(lb.ex, lb.ey, lb.ez, lb.blend);
                        _dazIdle.PlayInlinePose(inlineObj, entry.hold);
                    }
                    _pipe.Send($"{{\"event\":\"poselearned\",\"name\":{JsonConvert.SerializeObject(entry.name)}}}");
                }
                break;

            case "learnMotion":
                var motionEntry = msg.ToObject<LearnedMotionEntry>();
                if (IsValidLearnedMotion(motionEntry) && LearnedMotionStore.Learn(motionEntry))
                {
                    StartLearnedMotion(motionEntry);
                    _pipe.Send($"{{\"event\":\"motionlearned\",\"name\":{JsonConvert.SerializeObject(motionEntry.name)}}}");
                }
                break;

            case "playLearnedMotion":
                var motionName = msg["name"]?.Value<string>() ?? "";
                if (LearnedMotionStore.TryGet(motionName, out var savedMotion))
                    StartLearnedMotion(savedMotion);
                break;

            case "listLearnedPoses":
                var learnedNames = string.Join(",",
                    System.Linq.Enumerable.Select(
                        LearnedPoseStore.GetNames(),
                        n => JsonConvert.SerializeObject(n)));
                _pipe.Send($"{{\"event\":\"learnedposes\",\"names\":[{learnedNames}]}}");
                break;

            // ── CompanionToolService commands ─────────────────────────────────
            case "playClip":
                // WPF sends clip names from the tool schema — map to pose library
                var clipName = msg["clip"]?.Value<string>() ?? "idle_default";
                var mappedPose = MapClipNameToPose(clipName);
                float clipBlend = msg["blendOut"]?.Value<float>() ?? PoseLibrary.GetHold(mappedPose);
                if (!string.IsNullOrEmpty(mappedPose))
                {
                    _boneAnim?.PlayPose(mappedPose, clipBlend);   // VRM path
                    _dazIdle?.SetPose(mappedPose);                // DAZ path
                }
                break;

            case "setLighting":
                var lightPreset = msg["preset"]?.Value<string>() ?? "day_neutral";
                ApplyLightingPreset(lightPreset);
                break;

            case "setCamera":
                var shotName = msg["shot"]?.Value<string>() ?? "default";
                ApplyCameraShot(shotName);
                break;

            case "setMorph":
                var singleMorphName = msg["morph"]?.Value<string>() ?? "";
                var singleMorphVal  = msg["value"]?.Value<float>()  ?? 0.5f;
                if (!string.IsNullOrEmpty(singleMorphName))
                    _config?.ApplySingleMorph(singleMorphName, singleMorphVal);
                break;

            case "setMaterialColor":
                var materialKey = msg["key"]?.Value<string>() ?? "";
                var materialHex = msg["hex"]?.Value<string>() ?? "";
                if (!string.IsNullOrEmpty(materialKey) && ColorUtility.TryParseHtmlString(materialHex, out _))
                    _config?.ApplyMaterialColor(materialKey, materialHex);
                break;

            case "setGaze":
                var gazeDir      = msg["direction"]?.Value<string>() ?? "camera";
                var gazeDuration = msg["duration"]?.Value<float>()   ?? 4f;
                _dazIdle?.SetGaze(gazeDir, gazeDuration);
                _idle?.SetGaze(gazeDir, gazeDuration);
                break;

            case "setOutfit":
                var outfitRaw  = msg["outfit"]?.Value<string>() ?? "casual";
                // Map WPF state names → Unity OutfitController names
                var outfitName = outfitRaw switch
                {
                    "nude"         => "naked",
                    "clothed"      => "casual",
                    "topless"      => "nude_partial",
                    "underwear"    => "lingerie",
                    _              => outfitRaw,
                };
                _outfit?.SetOutfit(outfitName);
                _pipe.Send($"{{\"event\":\"outfitChanged\",\"outfit\":{JsonConvert.SerializeObject(outfitName)}}}");
                break;
        }

        // Send ack so WPF SendAndWaitAckAsync resolves for any command that included a msgId
        if (!string.IsNullOrEmpty(msgId))
            _pipe.Send($"{{\"ack\":{JsonConvert.SerializeObject(msgId)}}}");
    }

    static bool IsValidLearnedMotion(LearnedMotionEntry motion)
    {
        if (motion == null || string.IsNullOrWhiteSpace(motion.name) || motion.name.Length > 64 ||
            string.IsNullOrWhiteSpace(motion.description) || motion.description.Length > 400 ||
            motion.frames == null || motion.frames.Count is < 2 or > 10) return false;
        float duration = 0;
        foreach (var frame in motion.frames)
        {
            if (frame == null || frame.duration is < 0.1f or > 10f || frame.bones == null || frame.bones.Count is < 1 or > 32) return false;
            duration += frame.duration;
            foreach (var bone in frame.bones)
                if (bone == null || !Enum.TryParse<HumanBodyBones>(bone.bone, true, out var id) || id == HumanBodyBones.LastBone ||
                    Mathf.Abs(bone.ex) > 180 || Mathf.Abs(bone.ey) > 180 || Mathf.Abs(bone.ez) > 180) return false;
        }
        return duration <= 60f;
    }

    void StartLearnedMotion(LearnedMotionEntry motion)
    {
        if (_learnedMotionCoroutine != null) StopCoroutine(_learnedMotionCoroutine);
        _learnedMotionCoroutine = StartCoroutine(PlayLearnedMotion(motion));
    }

    IEnumerator PlayLearnedMotion(LearnedMotionEntry motion)
    {
        foreach (var frame in motion.frames)
        {
            var pose = new JObject();
            foreach (var bone in frame.bones)
                pose[bone.bone] = new JArray(bone.ex, bone.ey, bone.ez, Mathf.Clamp(bone.blend, 0.05f, 1.5f));
            if (_isDazMode) _dazIdle?.PlayInlinePose(pose, frame.duration);
            else _boneAnim?.PlayInlinePose(pose, frame.duration);
            yield return new WaitForSeconds(frame.duration);
        }
        _learnedMotionCoroutine = null;
    }

    // ── Clip name → pose library mapping ─────────────────────────────────────
    static string MapClipNameToPose(string clip) => clip switch
    {
        "idle_default"     => "cool",
        "idle_thinking"    => "think",
        "idle_happy"       => "excited",
        "idle_sad"         => "shy",
        "wave_hello"       => "wave",
        "wave_goodbye"     => "wave",
        "nod_yes"          => "nod",
        "shake_no"         => "shake",
        "stretch_morning"  => "stretch",
        "yawn"             => "stretch_back",
        "laugh"            => "excited",
        "giggle"           => "jazz_hands",
        "clap"             => "clap",
        "point_at_user"    => "point",
        "hug_self"         => "embrace_self",
        "cross_arms"       => "arms_crossed",
        "hands_on_hips"    => "hands_on_hips",
        "sit_down"         => "lounging",
        "stand_up"         => "stretch",
        "turn_around"      => "spin",
        "bow"              => "bow",
        "lip_bite"         => "alluring_look",
        "hair_tuck"        => "shy",
        "look_away"        => "look_away",
        "look_at_camera"   => "idol_pose",
        _                  => clip,
    };

    // ── Lighting presets ───────────────────────────────────────────────────────
    static readonly System.Collections.Generic.Dictionary<string, (Color key, float ki, Color fill, float fi, Color rim, float ri, Color ambient)>
        LightPresets = new(System.StringComparer.OrdinalIgnoreCase)
    {
        ["morning_warm"]      = (new Color(1.00f,0.90f,0.75f), 1.2f, new Color(0.60f,0.55f,0.90f), 0.35f, new Color(0.10f,0.65f,0.80f), 0.40f, new Color(0.20f,0.18f,0.14f)),
        ["day_neutral"]       = (new Color(1.00f,0.98f,0.95f), 1.4f, new Color(0.65f,0.54f,0.98f), 0.50f, new Color(0.02f,0.71f,0.83f), 0.60f, new Color(0.15f,0.14f,0.22f)),
        ["evening_golden"]    = (new Color(1.00f,0.72f,0.35f), 1.6f, new Color(0.50f,0.35f,0.85f), 0.30f, new Color(0.05f,0.45f,0.65f), 0.45f, new Color(0.18f,0.12f,0.08f)),
        ["night_cool"]        = (new Color(0.55f,0.65f,1.00f), 0.8f, new Color(0.30f,0.25f,0.60f), 0.25f, new Color(0.00f,0.30f,0.55f), 0.50f, new Color(0.05f,0.06f,0.15f)),
        ["night_cozy"]        = (new Color(0.90f,0.60f,0.30f), 0.9f, new Color(0.50f,0.30f,0.60f), 0.20f, new Color(0.80f,0.30f,0.10f), 0.30f, new Color(0.12f,0.06f,0.04f)),
        ["romantic_dim"]      = (new Color(1.00f,0.40f,0.55f), 0.7f, new Color(0.60f,0.20f,0.40f), 0.20f, new Color(0.90f,0.30f,0.50f), 0.40f, new Color(0.10f,0.04f,0.07f)),
        ["dramatic_contrast"] = (new Color(1.00f,0.95f,0.90f), 2.0f, new Color(0.10f,0.08f,0.20f), 0.10f, new Color(0.00f,0.50f,0.70f), 0.80f, new Color(0.05f,0.04f,0.08f)),
        ["soft_fill"]         = (new Color(1.00f,0.97f,0.92f), 1.0f, new Color(0.80f,0.75f,1.00f), 0.70f, new Color(0.50f,0.80f,0.90f), 0.50f, new Color(0.20f,0.20f,0.25f)),
        ["outdoor_bright"]    = (new Color(1.00f,1.00f,0.95f), 1.8f, new Color(0.50f,0.70f,1.00f), 0.60f, new Color(0.20f,0.60f,0.80f), 0.40f, new Color(0.22f,0.25f,0.30f)),
        ["blue_hour"]         = (new Color(0.40f,0.50f,0.90f), 0.6f, new Color(0.20f,0.15f,0.50f), 0.30f, new Color(0.10f,0.30f,0.80f), 0.60f, new Color(0.06f,0.07f,0.18f)),
        ["neon_purple"]       = (new Color(0.80f,0.10f,1.00f), 1.0f, new Color(0.10f,0.80f,1.00f), 0.50f, new Color(1.00f,0.10f,0.60f), 0.70f, new Color(0.05f,0.02f,0.12f)),
        ["candlelight"]       = (new Color(1.00f,0.55f,0.15f), 0.8f, new Color(0.60f,0.25f,0.10f), 0.15f, new Color(0.90f,0.40f,0.05f), 0.25f, new Color(0.10f,0.05f,0.02f)),
    };

    void ApplyLightingPreset(string preset)
    {
        if (!LightPresets.TryGetValue(preset, out var p))
        {
            if (!LightPresets.TryGetValue("day_neutral", out p)) return;
        }
        _keyLight.color      = p.key;   _keyLight.intensity   = p.ki;
        _fillLight.color     = p.fill;  _fillLight.intensity  = p.fi;
        _rimLight.color      = p.rim;   _rimLight.intensity   = p.ri;
        RenderSettings.ambientLight = p.ambient;
    }

    // ── Camera shot presets ────────────────────────────────────────────────────
    void ApplyCameraShot(string shot)
    {
        // Resolve which character to compute bounds for
        GameObject? targetObj = _isDazMode
            ? _dazLoader.CurrentCharacter
            : _vrmLoader.CurrentInstance?.gameObject;
        if (targetObj == null) return;

        var bounds = ComputeBounds(targetObj);
        float h    = bounds.size.y;
        var center = bounds.center;

        // (pivotY as fraction of height, distanceMultiplier, fov)
        var (pivotFrac, dist, fov) = shot switch
        {
            "full_body"      => (0.50f, 1.85f, 28f),
            "waist_up"       => (0.70f, 1.10f, 28f),
            "portrait"       => (0.83f, 0.80f, 28f),
            "close_up"       => (0.92f, 0.55f, 35f),
            "over_shoulder"  => (0.80f, 1.20f, 45f),
            "low_angle"      => (0.25f, 1.60f, 22f),
            "high_angle"     => (0.75f, 1.60f, 35f),
            "dutch_tilt"     => (0.55f, 1.85f, 30f),
            _                => (0.55f, 1.85f, 28f),
        };

        var target = new Vector3(center.x, bounds.min.y + h * pivotFrac, center.z);
        _cam.fieldOfView = fov;

        if (shot == "over_shoulder")
        {
            _cam.transform.position = target + new Vector3(-0.3f, 0f, h * dist);
            _cam.transform.LookAt(target + Vector3.right * 0.5f);
            if (_orbit != null) _orbit.SetTarget(_orbitPivot ?? _cam.transform, h * dist);
            return;
        }

        _cam.transform.rotation = Quaternion.identity;
        _cam.transform.position = target + new Vector3(0f, 0f, h * dist);
        _cam.transform.LookAt(target);

        if (shot == "dutch_tilt")
        {
            // Apply roll AFTER LookAt — LookAt zeros the z-rotation, so tilt must come after.
            var e = _cam.transform.eulerAngles;
            _cam.transform.eulerAngles = new Vector3(e.x, e.y, 12f);
        }

        if (_orbit != null) _orbit.SetTarget(_orbitPivot ?? _cam.transform, h * dist);
    }

    // ── Scene setup ───────────────────────────────────────────────────────
    void SetupCamera()
    {
        _cam = Camera.main;
        if (_cam == null)
        {
            var go = new GameObject("Main Camera");
            go.tag = "MainCamera";
            _cam   = go.AddComponent<Camera>();
        }

        _cam.clearFlags        = CameraClearFlags.Color;
        _cam.backgroundColor   = new Color(0.039f, 0.039f, 0.063f);
        _cam.fieldOfView       = 28f;
        _cam.nearClipPlane     = 0.1f;
        _cam.farClipPlane      = 200f;
        _cam.transform.position = new Vector3(0f, 1.35f, 3.2f);
        _cam.transform.LookAt(Vector3.up * 1.0f);
        // 2x MSAA is sufficient for a 300px companion window (saves GPU vs default 8x)
        _cam.allowMSAA         = true;
        QualitySettings.antiAliasing = 2;

        _orbit = _cam.gameObject.AddComponent<OrbitController>();
    }

    void SetupLights()
    {
        _keyLight  = AddDirLight("KeyLight",  new Color(1.00f, 0.93f, 0.86f), 1.4f, new Vector3(45f, -30f, 0f));
        _fillLight = AddDirLight("FillLight", new Color(0.65f, 0.54f, 0.98f), 0.5f, new Vector3(30f, 150f, 0f));
        _rimLight  = AddDirLight("RimLight",  new Color(0.02f, 0.71f, 0.83f), 0.6f, new Vector3(-10f, 180f, 0f));

        RenderSettings.ambientMode      = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight     = new Color(0.15f, 0.14f, 0.22f);
        RenderSettings.ambientIntensity = 0.3f;
    }

    static Light AddDirLight(string name, Color color, float intensity, Vector3 euler)
    {
        var go = new GameObject(name);
        var l  = go.AddComponent<Light>();
        l.type      = LightType.Directional;
        l.color     = color;
        l.intensity = intensity;
        go.transform.rotation = Quaternion.Euler(euler);
        return l;
    }

    void SetLightIntensity(string name, float intensity)
    {
        var l = name switch
        {
            "KeyLight"  => _keyLight,
            "FillLight" => _fillLight,
            "RimLight"  => _rimLight,
            _           => null,
        };
        if (l != null) l.intensity = intensity;
    }

    static Bounds ComputeBounds(GameObject go)
    {
        var b = new Bounds(go.transform.position, Vector3.zero);
        foreach (var r in go.GetComponentsInChildren<Renderer>())
            b.Encapsulate(r.bounds);
        return b;
    }
}
