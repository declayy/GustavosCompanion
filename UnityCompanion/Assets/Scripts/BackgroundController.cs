using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

/// Manages the scene background (solid color, gradient, or custom image).
/// Receives IPC commands:
///   {cmd:"setBackground", type:"color",   value:"#0A0A1F"}
///   {cmd:"setBackground", type:"preset",  name:"bedroom|studio|nature|cyber|beach|void"}
///   {cmd:"setBackground", type:"image",   path:"C:/Users/.../bg.jpg"}
public class BackgroundController : MonoBehaviour
{
    static readonly Preset[] Presets = {
        // ── Original ───────────────────────────────────────────────────────────
        new("studio",      new Color(0.039f,0.039f,0.063f), new Color(0.08f, 0.05f, 0.16f)),
        new("void",        Color.black,                      Color.black),
        // ── CompanionToolService scenes ────────────────────────────────────────
        new("bedroom",     new Color(0.12f, 0.06f, 0.18f),  new Color(0.28f, 0.10f, 0.32f)),
        new("living_room", new Color(0.14f, 0.09f, 0.06f),  new Color(0.32f, 0.22f, 0.12f)),
        new("kitchen",     new Color(0.08f, 0.10f, 0.08f),  new Color(0.22f, 0.24f, 0.18f)),
        new("rooftop",     new Color(0.05f, 0.10f, 0.22f),  new Color(0.45f, 0.60f, 0.85f)),
        new("park",        new Color(0.05f, 0.18f, 0.05f),  new Color(0.30f, 0.55f, 0.25f)),
        new("cafe",        new Color(0.18f, 0.10f, 0.04f),  new Color(0.38f, 0.24f, 0.10f)),
        new("library",     new Color(0.10f, 0.07f, 0.04f),  new Color(0.24f, 0.18f, 0.10f)),
        new("beach",       new Color(0.60f, 0.75f, 0.90f),  new Color(0.98f, 0.80f, 0.50f)),
        new("onsen",       new Color(0.08f, 0.12f, 0.15f),  new Color(0.55f, 0.70f, 0.75f)),
        new("study_room",  new Color(0.06f, 0.06f, 0.10f),  new Color(0.18f, 0.16f, 0.22f)),
        // ── Legacy aliases ─────────────────────────────────────────────────────
        new("nature",      new Color(0.05f, 0.15f, 0.08f),  new Color(0.12f, 0.30f, 0.15f)),
        new("cyber",       new Color(0.00f, 0.05f, 0.12f),  new Color(0.00f, 0.30f, 0.35f)),
        // ── WPF/AI scenario presets ────────────────────────────────────────────
        new("hotel",       new Color(0.18f, 0.14f, 0.08f),  new Color(0.55f, 0.48f, 0.32f)),
        new("forest",      new Color(0.02f, 0.10f, 0.02f),  new Color(0.06f, 0.22f, 0.06f)),
        new("red_light",   new Color(0.22f, 0.02f, 0.02f),  new Color(0.50f, 0.05f, 0.05f)),
        new("dungeon",     new Color(0.05f, 0.04f, 0.02f),  new Color(0.18f, 0.10f, 0.04f)),
        new("sakura",      new Color(0.85f, 0.55f, 0.65f),  new Color(0.98f, 0.80f, 0.85f)),
        new("pool",        new Color(0.10f, 0.40f, 0.60f),  new Color(0.45f, 0.78f, 0.92f)),
        new("office",      new Color(0.10f, 0.10f, 0.12f),  new Color(0.28f, 0.28f, 0.32f)),
        new("night",       new Color(0.00f, 0.00f, 0.06f),  new Color(0.04f, 0.04f, 0.18f)),
        new("space",       new Color(0.00f, 0.00f, 0.02f),  new Color(0.05f, 0.02f, 0.15f)),
        new("gym",         new Color(0.08f, 0.08f, 0.08f),  new Color(0.22f, 0.22f, 0.22f)),
    };

    Camera    _cam;
    Renderer  _bgRenderer;
    Material  _bgMat;
    Texture2D _loadedTex;

    void Awake()
    {
        _cam = Camera.main;
        CreateBackgroundQuad();
    }

    void Start()
    {
        // Default: studio
        ApplyGradient(GetPreset("studio").bottom, GetPreset("studio").top);
    }

    // ── Public API ────────────────────────────────────────────────────────────

    public void SetBackground(string type, string value, string timeOfDay = null)
    {
        switch (type)
        {
            case "color":
                if (TryParseColor(value, out var c))
                    ApplySolid(c);
                break;

            case "preset":
                var p = GetPreset(value ?? "studio");
                var (bot, top) = ApplyTimeOfDay(p.bottom, p.top, timeOfDay);
                ApplyGradient(bot, top);
                break;

            case "image":
                if (!string.IsNullOrWhiteSpace(value) && File.Exists(value))
                    StartCoroutine(LoadImageAsync(value));
                break;
        }
    }

    // Shift gradient colors based on time of day for realism
    static (Color bottom, Color top) ApplyTimeOfDay(Color bottom, Color top, string tod)
    {
        if (string.IsNullOrEmpty(tod)) return (bottom, top);
        switch (tod.ToLowerInvariant())
        {
            case "dawn":       // pink-orange sunrise tint
                return (Tint(bottom, new Color(0.3f,0.1f,0.05f), 0.35f),
                        Tint(top,    new Color(0.6f,0.25f,0.1f), 0.4f));
            case "morning":    // warm yellow-white
                return (Tint(bottom, new Color(0.2f,0.15f,0.05f), 0.25f),
                        Tint(top,    new Color(0.4f,0.35f,0.15f), 0.3f));
            case "noon":       // brightest, slight blue sky
                return (Tint(bottom, new Color(0.1f,0.1f,0.15f), 0.15f),
                        Tint(top,    new Color(0.3f,0.35f,0.4f),  0.2f));
            case "afternoon":  // warm golden
                return (Tint(bottom, new Color(0.25f,0.12f,0.02f), 0.25f),
                        Tint(top,    new Color(0.5f,0.3f,0.05f),   0.3f));
            case "evening":    // golden hour orange
                return (Tint(bottom, new Color(0.4f,0.15f,0.0f), 0.4f),
                        Tint(top,    new Color(0.7f,0.3f,0.05f),  0.45f));
            case "sunset":     // deep orange-red
                return (Tint(bottom, new Color(0.5f,0.1f,0.0f), 0.5f),
                        Tint(top,    new Color(0.8f,0.25f,0.05f), 0.55f));
            case "dusk":       // purple twilight
                return (Tint(bottom, new Color(0.15f,0.05f,0.2f), 0.45f),
                        Tint(top,    new Color(0.3f,0.1f,0.4f),   0.5f));
            case "night":      // dark blue-black
                return (Tint(bottom, new Color(0.0f,0.0f,0.1f),  0.5f),
                        Tint(top,    new Color(0.02f,0.02f,0.12f),0.55f));
            case "midnight":   // near black
                return (Color.Lerp(bottom, Color.black, 0.75f),
                        Color.Lerp(top,    Color.black, 0.7f));
            default:
                return (bottom, top);
        }
    }

    static Color Tint(Color base_, Color tint, float strength) =>
        Color.Lerp(base_, tint, strength);

    // ── Implementations ───────────────────────────────────────────────────────

    void ApplySolid(Color c)
    {
        ApplyGradient(c, c);
        _cam.backgroundColor = c;
    }

    void ApplyGradient(Color bottom, Color top)
    {
        UnloadTex();
        // Build a 1×2 vertical gradient texture — works with any Unlit shader.
        // UV row 0 = bottom vertex, UV row 1 = top vertex.
        _loadedTex = new Texture2D(1, 2, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode   = TextureWrapMode.Clamp,
        };
        _loadedTex.SetPixel(0, 0, bottom);
        _loadedTex.SetPixel(0, 1, top);
        _loadedTex.Apply();
        _bgMat.mainTexture   = _loadedTex;
        _bgMat.color         = Color.white;
        _cam.backgroundColor = Color.Lerp(bottom, top, 0.5f);
    }

    IEnumerator LoadImageAsync(string path)
    {
        var url = "file:///" + path.Replace('\\', '/');
        using var req = UnityWebRequestTexture.GetTexture(url);
        yield return req.SendWebRequest();

        if (req.result == UnityWebRequest.Result.Success)
        {
            UnloadTex();
            _loadedTex           = DownloadHandlerTexture.GetContent(req);
            _bgMat.mainTexture   = _loadedTex;
            _bgMat.color         = Color.white;
            _cam.backgroundColor = Color.black;
        }
        else
        {
            Debug.LogWarning($"[BG] Failed to load image: {req.error}");
        }
    }

    // ── Quad setup ────────────────────────────────────────────────────────────

    void CreateBackgroundQuad()
    {
        var go   = new GameObject("BackgroundQuad");
        var mf   = go.AddComponent<MeshFilter>();
        _bgRenderer = go.AddComponent<MeshRenderer>();

        // Large quad behind the character — z=-18 keeps it behind far-clip=200 and character
        var mesh = new Mesh { name = "BgQuad" };
        mesh.vertices  = new[] {
            new Vector3(-30f, -18f, 0f),
            new Vector3(-30f,  18f, 0f),
            new Vector3( 30f,  18f, 0f),
            new Vector3( 30f, -18f, 0f),
        };
        mesh.uv        = new[] { new Vector2(0,0), new Vector2(0,1), new Vector2(1,1), new Vector2(1,0) };
        mesh.triangles = new[] { 0,1,2, 0,2,3 };
        mesh.RecalculateNormals();
        mf.mesh = mesh;

        // Position the quad behind and centered on the viewport
        go.transform.position   = new Vector3(0f, 0f, -10f);
        go.transform.localScale = Vector3.one;

        _bgMat = new Material(Shader.Find("Unlit/Texture") ?? Shader.Find("Standard"));
        // Inject gradient via shader keywords if available, else fallback to solid
        _bgMat.enableInstancing = false;
        _bgRenderer.material    = _bgMat;
        _bgRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _bgRenderer.receiveShadows    = false;

        // Ensure quad renders behind everything else
        _bgRenderer.sortingOrder = -100;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    static Preset GetPreset(string name)
    {
        foreach (var p in Presets)
            if (p.name == name) return p;
        return Presets[0]; // fallback: studio
    }

    static bool TryParseColor(string hex, out Color color)
    {
        color = Color.black;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        return ColorUtility.TryParseHtmlString(hex, out color);
    }

    void UnloadTex()
    {
        if (_loadedTex != null) { Destroy(_loadedTex); _loadedTex = null; }
    }

    void OnDestroy() => UnloadTex();

    readonly struct Preset
    {
        public readonly string name;
        public readonly Color  bottom;
        public readonly Color  top;
        public Preset(string n, Color b, Color t) { name = n; bottom = b; top = t; }
    }
}
