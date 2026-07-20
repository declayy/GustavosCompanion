using System.Collections.Generic;
using UnityEngine;

/// Controls facial expressions on a DAZ Genesis 9 character via BlendShapes.
/// Replaces VrmEmotionController for realistic characters from DAZ Studio.
///
/// DAZ Genesis 9 BlendShape naming conventions:
///   Expressions: "eCTRL" prefix  — e.g. eCTRLSmile, eCTRLFrown, eCTRLSurprise
///   Visemes:     "v" prefix      — e.g. vAA, vOH, vIH (for lip sync)
///   Eye blink:   "eCTRLEyesClose", "eCTRLEyesClosedL/R"
///   Body morphs: "Breast", "Hip", "Waist", "Height" etc.
///
/// BlendShape weight range in DAZ→Unity: 0–100 (Unity convention).
[DefaultExecutionOrder(5)]
public class DazEmotionController : MonoBehaviour
{
    // ── Emotion presets — maps emotion name → (shapeName, targetWeight 0-100) ──

    static readonly Dictionary<string, (string shape, float weight)[]> Presets = new()
    {
        ["idle"] = new[]
        {
            ("eCTRLSmile",         2f),
            ("eCTRLEyesNarrow",    0f),
        },
        ["happy"] = new[]
        {
            ("eCTRLSmile",         85f),
            ("eCTRLCheekPuff",     20f),
            ("eCTRLEyesNarrow",    15f),
        },
        ["joy"] = new[]
        {
            ("eCTRLSmile",         95f),
            ("eCTRLCheekPuff",     30f),
            ("eCTRLEyesNarrow",    25f),
        },
        ["sad"] = new[]
        {
            ("eCTRLFrown",         80f),
            ("eCTRLBrowInnerUp",   60f),
            ("eCTRLLipStretch",    20f),
        },
        ["sadness"] = new[]
        {
            ("eCTRLFrown",         90f),
            ("eCTRLBrowInnerUp",   70f),
            ("eCTRLLipCornerDown", 40f),
        },
        ["angry"] = new[]
        {
            ("eCTRLBrowDown",      90f),
            ("eCTRLNostrilFlare",  30f),
            ("eCTRLLipStretch",    40f),
        },
        ["anger"] = new[]
        {
            ("eCTRLBrowDown",      100f),
            ("eCTRLNostrilFlare",  50f),
            ("eCTRLFrown",         40f),
        },
        ["surprised"] = new[]
        {
            ("eCTRLBrowUp",        80f),
            ("eCTRLMouthOpen",     55f),
            ("eCTRLEyesWide",      70f),
        },
        ["surprise"] = new[]
        {
            ("eCTRLBrowUp",        90f),
            ("eCTRLMouthOpen",     65f),
            ("eCTRLEyesWide",      80f),
        },
        ["disgust"] = new[]
        {
            ("eCTRLNostrilFlare",  60f),
            ("eCTRLLipCornerDown", 50f),
            ("eCTRLCheekSneer",    70f),
        },
        ["fear"] = new[]
        {
            ("eCTRLBrowUp",        70f),
            ("eCTRLEyesWide",      85f),
            ("eCTRLLipStretch",    60f),
        },
        ["neutral"] = new[]
        {
            ("eCTRLSmile",         0f),
            ("eCTRLFrown",         0f),
            ("eCTRLBrowDown",      0f),
            ("eCTRLMouthOpen",     0f),
        },
        ["shy"] = new[]
        {
            ("eCTRLSmile",         40f),
            ("eCTRLEyesNarrow",    30f),
            ("eCTRLBrowInnerUp",   20f),
        },
        ["love"] = new[]
        {
            ("eCTRLSmile",         70f),
            ("eCTRLEyesNarrow",    40f),
            ("eCTRLCheekPuff",     15f),
        },
        ["excited"] = new[]
        {
            ("eCTRLSmile",         90f),
            ("eCTRLBrowUp",        50f),
            ("eCTRLEyesWide",      40f),
            ("eCTRLCheekPuff",     25f),
        },
        ["embarrassed"] = new[]
        {
            ("eCTRLSmile",         30f),
            ("eCTRLBrowInnerUp",   40f),
            ("eCTRLEyesNarrow",    20f),
        },
        ["proud"] = new[]
        {
            ("eCTRLSmile",         60f),
            ("eCTRLBrowUp",        30f),
            ("eCTRLLipStretch",    20f),
        },
        ["talking"] = new[]
        {
            ("eCTRLSmile",         15f),
        },
        ["seductive"] = new[]
        {
            ("eCTRLSmile",         45f),
            ("eCTRLEyesNarrow",    55f),
            ("eCTRLLipStretch",    15f),
        },
        ["playful"] = new[]
        {
            ("eCTRLSmile",         75f),
            ("eCTRLBrowUp",        35f),
            ("eCTRLCheekPuff",     20f),
            ("eCTRLEyesNarrow",    10f),
        },
        ["confident"] = new[]
        {
            ("eCTRLSmile",         55f),
            ("eCTRLBrowUp",        20f),
            ("eCTRLLipStretch",    10f),
        },
        ["curious"] = new[]
        {
            ("eCTRLBrowUp",        45f),
            ("eCTRLEyesWide",      30f),
            ("eCTRLBrowInnerUp",   25f),
        },
        ["dreamy"] = new[]
        {
            ("eCTRLSmile",         35f),
            ("eCTRLEyesNarrow",    45f),
            ("eCTRLBrowInnerUp",   15f),
        },
    };

    // Viseme targets for lip sync (0-100)
    static readonly (string shape, float weight)[] VisemeAA = { ("vAA", 80f), ("eCTRLMouthOpen", 50f) };
    static readonly (string shape, float weight)[] VisemeIH = { ("vIH", 60f) };
    static readonly (string shape, float weight)[] VisemeOU = { ("vOH", 55f), ("eCTRLLipsPucker", 30f) };

    // All shape names we ever touch — used to reset to 0
    static readonly HashSet<string> AllShapeNames = new()
    {
        "eCTRLSmile","eCTRLFrown","eCTRLBrowDown","eCTRLBrowUp","eCTRLBrowInnerUp",
        "eCTRLEyesNarrow","eCTRLEyesWide","eCTRLMouthOpen","eCTRLCheekPuff",
        "eCTRLCheekSneer","eCTRLNostrilFlare","eCTRLLipCornerDown","eCTRLLipStretch",
        "eCTRLLipsPucker","vAA","vIH","vOH",
    };

    // Per-shape: current weight (lerp state), target weight
    readonly Dictionary<string, float> _current = new();
    readonly Dictionary<string, float> _targets  = new();

    // Shape-name → (SMR index, blendshape index) cache — built on SetCharacter
    readonly Dictionary<string, (SkinnedMeshRenderer smr, int idx)> _shapeMap = new();

    SkinnedMeshRenderer[] _renderers = Array.Empty<SkinnedMeshRenderer>();

    public bool  IsTalking { get; private set; }
    public float TalkPhase { get; private set; }

    // Micro-expression state — tiny momentary muscle activations for life-like face
    float _microTimer;
    string _microShape = "";
    float  _microWeight;
    float  _microDuration;

    // Emotion intensity modifier (0-1), for "slightly happy" vs "very happy"
    float _intensity = 1.0f;

    // Audio-driven lip sync: WPF sends real amplitude (0-1) every ~50ms via pipe.
    // Decays quickly so the sine-wave fallback kicks in if no data arrives.
    float _lipAmp;
    const float LipAmpDecay = 12f; // units/sec — drains in ~83ms without new data

    // ── Public API ────────────────────────────────────────────────────────────

    /// Set emotion with optional intensity (0.0-1.0, default 1.0).
    public void SetEmotionIntensity(string name, float intensity)
    {
        _intensity = Mathf.Clamp01(intensity);
        SetEmotion(name);
    }

    public void SetCharacter(GameObject character)
    {
        _renderers = character.GetComponentsInChildren<SkinnedMeshRenderer>();
        _shapeMap.Clear();
        _current.Clear();
        _targets.Clear();

        // Build shape lookup map
        foreach (var smr in _renderers)
        {
            if (smr.sharedMesh == null) continue;
            for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
            {
                var name = smr.sharedMesh.GetBlendShapeName(i);
                if (!_shapeMap.ContainsKey(name))
                    _shapeMap[name] = (smr, i);

                // Also index common aliases (some exports differ slightly)
                var lower = name.ToLower();
                if (!_shapeMap.ContainsKey(lower))
                    _shapeMap[lower] = (smr, i);
            }
        }

        Debug.Log($"[DazEmotionController] Mapped {_shapeMap.Count} BlendShapes across {_renderers.Length} renderers");
        SetEmotion("idle");
    }

    /// Called by CompanionEntry with real audio amplitude (0-1) from WPF NAudio metering.
    /// Overrides the sine-wave lip flap while audio data is arriving; decays on silence.
    public void SetLipAmp(float amp) => _lipAmp = Mathf.Clamp01(amp);

    public void SetEmotion(string name)
    {
        IsTalking = name == "talking";

        _targets.Clear();
        foreach (var s in AllShapeNames) _targets[s] = 0f;

        if (Presets.TryGetValue(name, out var preset))
            foreach (var (shape, weight) in preset)
                _targets[shape] = weight * _intensity;

        _intensity = 1.0f; // reset after use
    }

    // ── Unity Update ──────────────────────────────────────────────────────────

    // Micro-expression shape pool — tiny involuntary face movements
    static readonly (string shape, float weight, float duration)[] MicroExpressions =
    {
        ("eCTRLSmile",       12f,  0.4f),
        ("eCTRLBrowInnerUp", 18f,  0.3f),
        ("eCTRLEyesNarrow",  22f,  0.5f),
        ("eCTRLNostrilFlare",15f,  0.35f),
        ("eCTRLLipStretch",  10f,  0.3f),
        ("eCTRLCheekPuff",   8f,   0.45f),
    };

    void Update()
    {
        if (_renderers.Length == 0) return;

        float spd = Time.deltaTime * 4f; // lerp speed

        // Lerp all tracked shapes toward targets
        foreach (var (name, target) in _targets)
        {
            float cur = _current.TryGetValue(name, out var c) ? c : 0f;
            float next = Mathf.Lerp(cur, target, spd);
            _current[name] = next;
            SetShape(name, next);
        }

        // Micro-expressions — fire randomly, add to current shape weight briefly
        _microTimer -= Time.deltaTime;
        if (_microTimer <= 0f)
        {
            // Start new micro-expression
            var me = MicroExpressions[UnityEngine.Random.Range(0, MicroExpressions.Length)];
            _microShape    = me.shape;
            _microWeight   = me.weight;
            _microDuration = me.duration;
            _microTimer    = UnityEngine.Random.Range(2.5f, 6f); // next fire in 2.5-6s
        }
        if (_microDuration > 0f && !string.IsNullOrEmpty(_microShape))
        {
            _microDuration -= Time.deltaTime;
            float base_  = _current.TryGetValue(_microShape, out var bw) ? bw : 0f;
            float micro  = Mathf.Sin((_microDuration / 0.5f) * Mathf.PI) * _microWeight;
            SetShape(_microShape, base_ + micro);
            if (_microDuration <= 0f) _microShape = "";
        }

        // Lip-flap visemes during talking.
        // If real audio amplitude is arriving (SetLipAmp called from WPF), use it.
        // Otherwise fall back to organic sine-wave so offline TTS still animates.
        _lipAmp = Mathf.MoveTowards(_lipAmp, 0f, Time.deltaTime * LipAmpDecay);

        if (IsTalking)
        {
            float aa, ih, ou;
            if (_lipAmp > 0.02f)
            {
                // Audio-driven: amplitude directly maps to mouth open
                float a = _lipAmp;
                aa = a * 85f;
                ih = Mathf.Max(0f, Mathf.Sin(TalkPhase * 1.7f + 1.2f)) * a * 45f;
                ou = Mathf.Max(0f, Mathf.Sin(TalkPhase * 0.85f + 2.4f)) * a * 40f;
                TalkPhase += Time.deltaTime * (4f + a * 4f);
            }
            else
            {
                // Sine-wave fallback (Piper/SAPI or no amp data)
                TalkPhase += Time.deltaTime * (5f + Mathf.Sin(TalkPhase * 0.25f) * 1.5f);
                aa = Mathf.Max(0f, Mathf.Sin(TalkPhase))                * 80f;
                ih = Mathf.Max(0f, Mathf.Sin(TalkPhase * 1.7f  + 1.2f)) * 40f;
                ou = Mathf.Max(0f, Mathf.Sin(TalkPhase * 0.85f + 2.4f)) * 35f;
            }
            SetShape("vAA",              aa);
            SetShape("eCTRLMouthOpen",   aa * 0.6f);
            SetShape("vIH",              ih);
            SetShape("vOH",              ou);
            SetShape("eCTRLLipsPucker",  ou * 0.4f);
        }
        else
        {
            SetShape("vAA",             0f);
            SetShape("vIH",             0f);
            SetShape("vOH",             0f);
            SetShape("eCTRLMouthOpen",  0f);
            SetShape("eCTRLLipsPucker", 0f);
            TalkPhase = 0f;
        }
    }

    // ── BlendShape setter — tries primary name, then lowercase fallback ───────

    void SetShape(string name, float weight)
    {
        if (_shapeMap.TryGetValue(name, out var entry))
        {
            entry.smr.SetBlendShapeWeight(entry.idx, Mathf.Clamp(weight, 0f, 100f));
            return;
        }
        // Try lowercase
        if (_shapeMap.TryGetValue(name.ToLower(), out var lower))
            lower.smr.SetBlendShapeWeight(lower.idx, Mathf.Clamp(weight, 0f, 100f));
    }

    // ── Direct blink control (called by DazIdleAnimator) ─────────────────────

    public void SetBlinkWeight(float value)
    {
        SetShape("eCTRLEyesClose",    value * 100f);
        SetShape("eCTRLEyesClosedL",  value * 100f);
        SetShape("eCTRLEyesClosedR",  value * 100f);
    }
}
