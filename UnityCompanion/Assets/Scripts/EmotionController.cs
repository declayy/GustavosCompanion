using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

/// Lerps VRM 1.0 expression weights toward target presets.
public class EmotionController : MonoBehaviour
{
    static readonly Dictionary<string, Dictionary<string, float>> Presets = new()
    {
        ["idle"]      = new() { ["happy"]=0f,   ["sad"]=0f,   ["relaxed"]=0.05f, ["surprised"]=0f, ["angry"]=0f },
        ["happy"]     = new() { ["happy"]=0.9f, ["relaxed"]=0.2f },
        ["sad"]       = new() { ["sad"]=0.85f },
        ["thinking"]  = new() { ["relaxed"]=0.3f, ["sad"]=0.1f },
        ["surprised"] = new() { ["surprised"]=0.9f },
        ["angry"]     = new() { ["angry"]=0.85f, ["sad"]=0.1f },
        ["excited"]   = new() { ["happy"]=0.7f, ["surprised"]=0.5f },
        ["talking"]   = new() { ["happy"]=0.15f, ["relaxed"]=0.1f },
    };

    static readonly string[] AllKeys = { "happy", "sad", "relaxed", "surprised", "angry" };

    // Pre-built map: string → ExpressionKey so Update() never runs a switch per frame
    static readonly Dictionary<string, ExpressionKey> _keyMap = new()
    {
        ["happy"]     = ExpressionKey.Happy,
        ["sad"]       = ExpressionKey.Sad,
        ["relaxed"]   = ExpressionKey.Relaxed,
        ["surprised"] = ExpressionKey.Surprised,
        ["angry"]     = ExpressionKey.Angry,
    };

    Vrm10Instance                    _vrm;
    readonly Dictionary<string,float> _targets = new();
    readonly Dictionary<string,float> _current = new();

    public bool  IsTalking  { get; private set; }
    public float TalkPhase  { get; private set; }

    public void SetVrm(Vrm10Instance vrm)
    {
        _vrm = vrm;
        SetEmotion("idle");
    }

    public void SetEmotion(string name)
    {
        IsTalking = name == "talking";
        _targets.Clear();
        if (Presets.TryGetValue(name, out var preset))
            foreach (var kv in preset) _targets[kv.Key] = kv.Value;
    }

    void Update()
    {
        if (_vrm == null) return;

        var expr  = _vrm.Runtime.Expression;
        float spd = Time.deltaTime * 3f;

        foreach (var key in AllKeys)
        {
            float target = _targets.TryGetValue(key, out var t) ? t : 0f;
            float cur    = _current.TryGetValue(key, out var c) ? c : 0f;
            float next   = Mathf.Lerp(cur, target, spd);
            _current[key] = next;

            var ek = _keyMap.TryGetValue(key, out var mapped)
                ? mapped
                : ExpressionKey.CreateCustom(key);
            expr.SetWeight(ek, next);
        }

        // Lip-flap when talking — three overlapping phoneme waves for natural feel
        if (IsTalking)
        {
            // Variable speed: 3.5–6.5 Hz, driven by a slow wobble
            TalkPhase += Time.deltaTime * (5f + Mathf.Sin(TalkPhase * 0.25f) * 1.5f);
            float aa = Mathf.Max(0f, Mathf.Sin(TalkPhase))                * 0.55f;
            float ih = Mathf.Max(0f, Mathf.Sin(TalkPhase * 1.7f  + 1.2f)) * 0.22f;
            float ou = Mathf.Max(0f, Mathf.Sin(TalkPhase * 0.85f + 2.4f)) * 0.18f;
            expr.SetWeight(ExpressionKey.Aa, aa);
            expr.SetWeight(ExpressionKey.Ih, ih);
            expr.SetWeight(ExpressionKey.Ou, ou);
        }
        else
        {
            expr.SetWeight(ExpressionKey.Aa, 0f);
            expr.SetWeight(ExpressionKey.Ih, 0f);
            expr.SetWeight(ExpressionKey.Ou, 0f);
        }
    }
}
