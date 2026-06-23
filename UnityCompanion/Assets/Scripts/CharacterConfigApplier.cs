using System.Collections.Generic;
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

    Vrm10Instance _vrm;

    public void SetVrm(Vrm10Instance vrm) => _vrm = vrm;

    public void ApplyConfig(Dictionary<string, float> morphs, Dictionary<string, string> materials)
    {
        if (_vrm == null) return;
        ApplyMorphs(morphs);
        ApplyMaterials(materials);
    }

    void ApplyMorphs(Dictionary<string, float> morphs)
    {
        if (morphs == null || morphs.Count == 0) return;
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

        // Also attempt raw mesh morph targets (for custom VRM shapes)
        foreach (var smr in _vrm.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (smr.sharedMesh?.blendShapeCount == 0) continue;
            for (int i = 0; i < smr.sharedMesh.blendShapeCount; i++)
            {
                var shapeName = smr.sharedMesh.GetBlendShapeName(i).ToLower();
                foreach (var (key, val) in morphs)
                {
                    if (shapeName.Contains(key.ToLower()))
                        smr.SetBlendShapeWeight(i, val * 100f);
                }
            }
        }
    }

    void ApplyMaterials(Dictionary<string, string> materials)
    {
        if (materials == null || materials.Count == 0) return;

        foreach (var smr in _vrm.GetComponentsInChildren<SkinnedMeshRenderer>())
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
