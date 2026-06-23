using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UniVRM10;
using UnityEngine;

/// Root MonoBehaviour — wires all systems together and handles WPF commands.
[RequireComponent(typeof(MainThreadDispatcher))]
[RequireComponent(typeof(PipeServer))]
[RequireComponent(typeof(VrmLoader))]
[RequireComponent(typeof(EmotionController))]
[RequireComponent(typeof(IdleAnimator))]
[RequireComponent(typeof(CharacterConfigApplier))]
[RequireComponent(typeof(BoneAnimator))]
[RequireComponent(typeof(BackgroundController))]
public class CompanionEntry : MonoBehaviour
{
    PipeServer             _pipe;
    VrmLoader              _vrmLoader;
    EmotionController      _emotion;
    IdleAnimator           _idle;
    CharacterConfigApplier _config;
    BoneAnimator           _boneAnim;
    BackgroundController   _background;
    OrbitController        _orbit;
    Camera                 _cam;
    Transform              _orbitPivot;
    Light                  _keyLight, _fillLight, _rimLight;

    void Awake()
    {
        _pipe       = GetComponent<PipeServer>();
        _vrmLoader  = GetComponent<VrmLoader>();
        _emotion    = GetComponent<EmotionController>();
        _idle       = GetComponent<IdleAnimator>();
        _config     = GetComponent<CharacterConfigApplier>();
        _boneAnim   = GetComponent<BoneAnimator>();
        _background = GetComponent<BackgroundController>();

        _pipe.LineReceived  += OnCommand;
        _vrmLoader.VrmLoaded += OnVrmLoaded;
        _vrmLoader.VrmError  += msg => _pipe.Send($"{{\"event\":\"vrmError\",\"message\":{JsonConvert.SerializeObject(msg)}}}");
    }

    void Start()
    {
        // 30fps is plenty for an idle companion — saves CPU/GPU when embedded in WPF
        Application.targetFrameRate = 30;
        QualitySettings.vSyncCount  = 0; // disable vsync so targetFrameRate takes effect

        SetupCamera();
        SetupLights();
    }

    // ── VRM loaded ────────────────────────────────────────────────────────
    void OnVrmLoaded(Vrm10Instance instance)
    {
        _emotion.SetVrm(instance);
        _idle.SetVrm(instance);
        _idle.Emotion = _emotion;
        _config.SetVrm(instance);
        _boneAnim.SetVrm(instance);

        AutoFitCamera(instance.gameObject);
        _pipe.Send("{\"event\":\"vrmLoaded\"}");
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

        string cmd = msg["cmd"]?.Value<string>() ?? "";

        switch (cmd)
        {
            case "loadVrm":
                _vrmLoader.LoadVrm(msg["path"]!.Value<string>()!);
                break;

            case "setEmotion":
                _emotion.SetEmotion(msg["emotion"]?.Value<string>() ?? "idle");
                break;

            case "loadConfig":
                var morphs    = msg["morphs"]?.ToObject<Dictionary<string,float>>()  ?? new();
                var materials = msg["materials"]?.ToObject<Dictionary<string,string>>() ?? new();
                _config.ApplyConfig(morphs, materials);
                break;

            case "resetCamera":
                if (_vrmLoader.CurrentInstance != null)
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
                // Use per-pose recommended hold time; caller may override with "hold" field
                float hold = msg.ContainsKey("hold")
                    ? (msg["hold"]?.Value<float>() ?? PoseLibrary.GetHold(poseName))
                    : PoseLibrary.GetHold(poseName);
                if (!string.IsNullOrEmpty(poseName))
                    _boneAnim?.PlayPose(poseName, hold);
                break;

            case "setBackground":
                var bgType  = msg["type"]?.Value<string>()  ?? "preset";
                var bgValue = msg["value"]?.Value<string>()
                           ?? msg["name"]?.Value<string>()
                           ?? msg["path"]?.Value<string>()
                           ?? "studio";
                _background?.SetBackground(bgType, bgValue);
                break;

            case "learnPose":
                // {cmd:"learnPose", name:"xyz", hold:2.5, bones:[{bone:"Spine",ex:10,ey:0,ez:0,blend:0.5},...]}
                var poseTok = msg["bones"] as Newtonsoft.Json.Linq.JArray;
                if (poseTok != null && msg["name"] != null)
                {
                    var entry = new LearnedPoseEntry
                    {
                        name  = msg["name"]!.Value<string>()!,
                        hold  = msg["hold"]?.Value<float>() ?? 2.0f,
                        bones = poseTok.ToObject<List<LearnedBone>>() ?? new(),
                    };
                    LearnedPoseStore.Learn(entry);
                    // Immediately play the new pose so the user sees it
                    _boneAnim?.PlayPose(entry.name, entry.hold);
                    _pipe.Send($"{{\"event\":\"poselearned\",\"name\":{JsonConvert.SerializeObject(entry.name)}}}");
                }
                break;

            case "listLearnedPoses":
                var learnedNames = string.Join(",",
                    System.Linq.Enumerable.Select(
                        LearnedPoseStore.GetNames(),
                        n => JsonConvert.SerializeObject(n)));
                _pipe.Send($"{{\"event\":\"learnedposes\",\"names\":[{learnedNames}]}}");
                break;
        }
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
