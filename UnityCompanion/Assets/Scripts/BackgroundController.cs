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
        new("studio",  new Color(0.039f, 0.039f, 0.063f), new Color(0.08f,  0.05f,  0.16f)),
        new("bedroom", new Color(0.12f,  0.06f,  0.18f),  new Color(0.25f,  0.10f,  0.30f)),
        new("nature",  new Color(0.05f,  0.15f,  0.08f),  new Color(0.12f,  0.30f,  0.15f)),
        new("cyber",   new Color(0.00f,  0.05f,  0.12f),  new Color(0.00f,  0.30f,  0.35f)),
        new("beach",   new Color(0.60f,  0.75f,  0.90f),  new Color(0.98f,  0.80f,  0.50f)),
        new("void",    Color.black,                        Color.black),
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

    public void SetBackground(string type, string value)
    {
        switch (type)
        {
            case "color":
                if (TryParseColor(value, out var c))
                    ApplySolid(c);
                break;

            case "preset":
                var p = GetPreset(value ?? "studio");
                ApplyGradient(p.bottom, p.top);
                break;

            case "image":
                if (!string.IsNullOrWhiteSpace(value) && File.Exists(value))
                    StartCoroutine(LoadImageAsync(value));
                break;
        }
    }

    // ── Implementations ───────────────────────────────────────────────────────

    void ApplySolid(Color c)
    {
        UnloadTex();
        _bgMat.mainTexture = null;
        _bgMat.SetColor("_Color1", c);
        _bgMat.SetColor("_Color2", c);
        _cam.backgroundColor = c;
    }

    void ApplyGradient(Color bottom, Color top)
    {
        UnloadTex();
        _bgMat.mainTexture = null;
        _bgMat.SetColor("_Color1", bottom);
        _bgMat.SetColor("_Color2", top);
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
            _loadedTex = DownloadHandlerTexture.GetContent(req);
            _bgMat.mainTexture   = _loadedTex;
            _bgMat.SetColor("_Color1", Color.white);
            _bgMat.SetColor("_Color2", Color.white);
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
