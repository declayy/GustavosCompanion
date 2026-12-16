using System.Collections.Generic;
using System.Collections;
using System.Linq;
using UniVRM10;
using UnityEngine;

/// Applies morph targets and material color overrides from CharacterConfig.
public class CharacterConfigApplier : MonoBehaviour
{
    static readonly Dictionary<string, string[]> MatRules = new()
    {
        ["skin"]    = new[] { "skin","body","face","flesh" },
        ["lip"]     = new[] { "lip","mouth" },
        ["blush"]   = new[] { "blush","cheek" },
        ["hair"]    = new[] { "hair","hairs" },
        ["hairTip"] = new[] { "hairtip","hair_tip","highlight" },
        ["eye"]     = new[] { "eye","iris","pupil" },
        ["brow"]    = new[] { "brow","eyebrow" },
        ["clothA"]  = new[] { "cloth","outfit","top","shirt","dress","jacket" },
        ["clothB"]  = new[] { "cloth2","outfit2","bottom","skirt","pant","trouser" },
    };

    Vrm10Instance        _vrm;
    SkinnedMeshRenderer[] _dazRenderers; // set when DAZ character is active

    public void SetVrm(Vrm10Instance vrm)
    {
        _vrm          = vrm;
        _dazRenderers = null;
    }

    /// Set the SkinnedMeshRenderers of a DAZ Genesis 9 character.
    public void SetDazRenderers(SkinnedMeshRenderer[] renderers)
    {
        _dazRenderers = renderers;
        _vrm          = null;
    }

    IEnumerable<SkinnedMeshRenderer> ActiveRenderers =>
        _dazRenderers != null
            ? _dazRenderers
            : _vrm?.GetComponentsInChildren<SkinnedMeshRenderer>()
              ?? System.Linq.Enumerable.Empty<SkinnedMeshRenderer>();

    /// <summary>Actual blend-shape names for the active model; UI/agent must never assume generic morphs exist.</summary>
    public string[] GetBlendShapeNames() => ActiveRenderers
        .Where(smr => smr != null && smr.sharedMesh != null)
        .SelectMany(smr => Enumerable.Range(0, smr.sharedMesh.blendShapeCount)
            .Select(index => smr.sharedMesh.GetBlendShapeName(index)))
        .Where(name => !string.IsNullOrWhiteSpace(name))
        .Distinct(System.StringComparer.OrdinalIgnoreCase)
        .OrderBy(name => name, System.StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public string[] GetSupportedMaterialKeys()
    {
        var names = ActiveRenderers.Where(smr => smr != null)
            .SelectMany(smr => smr.sharedMaterials ?? System.Array.Empty<Material>())
            .Where(material => material != null)
            .Select(material => material.name.ToLowerInvariant().Replace(" (instance)", ""))
            .ToArray();
        return MatRules.Where(rule => names.Any(name => rule.Value.Any(name.Contains)))
            .Select(rule => rule.Key).OrderBy(key => key, System.StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public void ApplyMaterialColor(string key, string hex)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(hex)) return;
        ApplyMaterials(new Dictionary<string, string> { [key] = hex });
    }

    public void ApplyConfig(Dictionary<string, float> morphs, Dictionary<string, string> materials)
    {
        if (_vrm == null && _dazRenderers == null) return;
        ApplyMorphs(morphs);
        ApplyMaterials(materials);
    }

    void ApplyMorphs(Dictionary<string, float> morphs)
    {
        if (morphs == null || morphs.Count == 0) return;

        // VRM expression weights (only when VRM is active)
        if (_vrm != null)
        {
            var expr = _vrm.Runtime.Expression;
            foreach (var (key, val) in morphs)
            {
                var ek = key switch
                {
                    "happy"      => ExpressionKey.Happy,
                    "sad"        => ExpressionKey.Sad,
                    "relaxed"    => ExpressionKey.Relaxed,
                    "surprised"  => ExpressionKey.Surprised,
                    "angry"      => ExpressionKey.Angry,
                    "blink"      => ExpressionKey.Blink,
                    "blinkLeft"  => ExpressionKey.BlinkLeft,
                    "blinkRight" => ExpressionKey.BlinkRight,
                    "aa"         => ExpressionKey.Aa,
                    "ih"         => ExpressionKey.Ih,
                    "ou"         => ExpressionKey.Ou,
                    "ee"         => ExpressionKey.Ee,
                    "oh"         => ExpressionKey.Oh,
                    _            => ExpressionKey.CreateCustom(key),
                };
                expr.SetWeight(ek, val);
            }
        }

        // Raw mesh BlendShapes — works for both VRM custom shapes and DAZ morphs
        foreach (var smr in ActiveRenderers)
        {
            if (smr.sharedMesh?.blendShapeCount == 0) continue;
            for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
            {
                var shapeName = smr.sharedMesh.GetBlendShapeName(i).ToLower();
                foreach (var (key, val) in morphs)
                {
                    if (string.Equals(shapeName, key, System.StringComparison.OrdinalIgnoreCase))
                        smr.SetBlendShapeWeight(i, Mathf.Clamp(val, -1f, 1f) * 100f);
                }
            }
        }
    }

    /// Apply runtime body morph changes from [MORPH:] directive.
    /// morphsJson: "{\"bustSize\":0.8,\"hipWidth\":0.6,...}"
    /// Works for both VRM custom shapes and DAZ Genesis 9 body morphs.
    public void ApplyBodyMorphs(string morphsJson)
    {
        if (string.IsNullOrWhiteSpace(morphsJson)) return;
        try
        {
            var dict = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, float>>(morphsJson);
            if (dict == null || dict.Count == 0) return;

            foreach (var smr in ActiveRenderers)
            {
                if (smr.sharedMesh?.blendShapeCount == 0) continue;
                for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
                {
                    var shapeName = smr.sharedMesh.GetBlendShapeName(i).ToLower();
                    foreach (var (key, val) in dict)
                    {
                        if (string.Equals(shapeName, key, System.StringComparison.OrdinalIgnoreCase))
                            smr.SetBlendShapeWeight(i, Mathf.Clamp(val, -1f, 1f) * 100f);
                    }
                }
            }
        }
        catch { }
    }

    /// Apply a single body morph target by name and 0-1 value.
    /// Works for both VRM custom shapes and DAZ Genesis 9 body morphs.
    public void ApplySingleMorph(string name, float value)
    {
        if (string.IsNullOrEmpty(name)) return;
        foreach (var smr in ActiveRenderers)
        {
            if (smr.sharedMesh?.blendShapeCount == 0) continue;
            for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
            {
                if (string.Equals(smr.sharedMesh.GetBlendShapeName(i), name, System.StringComparison.OrdinalIgnoreCase))
                    smr.SetBlendShapeWeight(i, Mathf.Clamp(value, -1f, 1f) * 100f);
            }
        }
    }

    void ApplyMaterials(Dictionary<string, string> materials)
    {
        if (materials == null || materials.Count == 0) return;

        foreach (var smr in ActiveRenderers)
        {
            var mats = smr.materials;
            bool changed = false;

            for (int i = 0; i < mats.Length; i++)
            {
                var nm = mats[i].name.ToLower().Replace(" (instance)", "");
                foreach (var (key, keywords) in MatRules)
                {
                    if (!materials.TryGetValue(key, out var hex)) continue;
                    if (!keywords.Any(kw => nm.Contains(kw))) continue;
                    if (!ColorUtility.TryParseHtmlString(hex, out var color)) break;

                    var mat = mats[i];
                    if      (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
                    else if (mat.HasProperty("_Color"))     mat.SetColor("_Color",     color);
                    changed = true;
                    break;
                }
            }

            if (changed) smr.materials = mats;
        }
    }
}
