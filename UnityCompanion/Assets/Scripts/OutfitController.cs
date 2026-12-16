using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Outfit switching for DAZ Genesis 9 characters.
/// Activates/deactivates mesh objects by name pattern and optionally
/// adjusts body morphs (e.g. hide underwear when naked, show bra only).
///
/// Usage via IPC: {cmd:"setOutfit", outfit:"naked|casual|lingerie|swimwear|..."}
///
/// Works with DAZ exports where each outfit piece is a separate SkinnedMeshRenderer
/// on a child GameObject named after the garment.
/// </summary>
[DefaultExecutionOrder(6)]
public class OutfitController : MonoBehaviour
{
    static readonly string[] GarmentKeywords =
    {
        "shirt", "top", "dress", "skirt", "pant", "trouser", "bra", "panty", "underwear",
        "lingerie", "swimwear", "bikini", "jacket", "coat", "shoe", "sock", "boot", "glove", "hat",
        "sport", "gym", "legging", "pajama", "pyjama", "nightwear", "formal", "gown", "suit",
        "kimono", "yukata", "apron", "stocking"
    };
    // ── Outfit definitions ────────────────────────────────────────────────────
    // Each outfit entry lists mesh name substrings to SHOW. Everything not listed = hidden.
    // "body" group is always shown (skin/anatomy renderers).

    static readonly Dictionary<string, OutfitDef> OutfitDefs = new(System.StringComparer.OrdinalIgnoreCase)
    {
        ["naked"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth", "tongue",
                           "nail", "genitalia", "nipple", "breast", "buttock" },
            hide:  new[] { "cloth", "shirt", "top", "dress", "skirt", "pant", "trouser",
                           "bra", "panty", "underwear", "lingerie", "swimwear", "bikini",
                           "jacket", "coat", "shoe", "sock", "boot", "glove", "hat" }),

        ["casual"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth", "tongue",
                           "nail", "shirt", "top", "pant", "trouser", "shoe", "sock" },
            hide:  new[] { "bra", "panty", "underwear", "lingerie", "swimwear", "bikini",
                           "dress", "skirt", "jacket", "coat", "genitalia", "nipple" }),

        ["dress"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth",
                           "nail", "dress", "shoe", "bra", "panty" },
            hide:  new[] { "shirt", "top", "pant", "trouser", "jacket", "coat",
                           "swimwear", "bikini", "genitalia", "nipple" }),

        ["lingerie"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth",
                           "nail", "bra", "panty", "underwear", "lingerie", "stocking" },
            hide:  new[] { "shirt", "top", "pant", "trouser", "dress", "skirt",
                           "jacket", "coat", "shoe", "genitalia", "nipple" }),

        ["bikini"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth",
                           "nail", "bikini", "swimwear" },
            hide:  new[] { "shirt", "top", "pant", "trouser", "dress", "skirt",
                           "jacket", "coat", "bra", "panty", "lingerie", "genitalia", "nipple" }),

        ["swimwear"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth",
                           "nail", "swimwear", "bikini" },
            hide:  new[] { "shirt", "top", "pant", "trouser", "dress",
                           "jacket", "coat", "genitalia", "nipple" }),

        ["schoolgirl"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth",
                           "nail", "skirt", "shirt", "top", "sock", "shoe", "bra", "panty" },
            hide:  new[] { "pant", "trouser", "dress", "jacket", "coat",
                           "swimwear", "bikini", "genitalia", "nipple" }),

        ["maid"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth",
                           "nail", "dress", "apron", "sock", "shoe", "bra", "panty" },
            hide:  new[] { "shirt", "pant", "trouser", "jacket", "coat",
                           "swimwear", "bikini", "genitalia", "nipple" }),

        ["nude_partial"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth",
                           "nail", "panty", "underwear" },
            hide:  new[] { "shirt", "top", "pant", "trouser", "dress", "skirt",
                           "jacket", "coat", "bra", "swimwear", "genitalia" }),

        ["sportswear"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth",
                           "nail", "sport", "gym", "legging", "top", "shoe", "sock", "bra" },
            hide:  new[] { "dress", "skirt", "jacket", "coat", "pant", "trouser",
                           "swimwear", "bikini", "genitalia", "nipple" }),

        ["pajamas"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth",
                           "nail", "pajama", "pyjama", "nightwear", "shirt", "top", "pant" },
            hide:  new[] { "dress", "skirt", "jacket", "coat", "swimwear",
                           "bikini", "shoe", "boot", "genitalia", "nipple" }),

        ["formal"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth",
                           "nail", "dress", "formal", "gown", "suit", "jacket", "shoe", "bra" },
            hide:  new[] { "shirt", "pant", "trouser", "swimwear", "bikini",
                           "casual", "genitalia", "nipple" }),

        ["kimono"] = new OutfitDef(
            show:  new[] { "body", "skin", "face", "head", "hair", "eye", "teeth",
                           "nail", "kimono", "yukata", "obi", "tabi", "geta" },
            hide:  new[] { "shirt", "top", "pant", "trouser", "dress", "shoe",
                           "swimwear", "bikini", "jacket", "coat", "genitalia", "nipple" }),
    };

    // ── State ─────────────────────────────────────────────────────────────────

    // All child renderers found on SetCharacter, grouped by name-keyword
    readonly List<(string key, GameObject go)> _meshes = [];

    GameObject _character;
    string     _currentOutfit = "casual";

    public string CurrentOutfit => _currentOutfit;

    public string[] GetSupportedOutfits()
    {
        bool hasGarments = _meshes.Any(mesh => GarmentKeywords.Any(keyword => mesh.key.Contains(keyword)));
        if (!hasGarments) return System.Array.Empty<string>();
        return OutfitDefs
        .Where(pair => pair.Key is "naked" or "nude_partial" || _meshes.Any(mesh =>
            pair.Value.ShowKeywords.Any(keyword => mesh.key.Contains(keyword)) &&
            GarmentKeywords.Any(keyword => mesh.key.Contains(keyword))))
        .Select(pair => pair.Key == "naked" ? "nude" : pair.Key)
        .OrderBy(name => name, System.StringComparer.OrdinalIgnoreCase)
        .ToArray();
    }

    // ── Public API ────────────────────────────────────────────────────────────

    public void SetCharacter(GameObject character)
    {
        _character = character;
        _meshes.Clear();

        foreach (var smr in character.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive: true))
        {
            _meshes.Add((smr.gameObject.name.ToLowerInvariant(), smr.gameObject));
        }
        foreach (var mr in character.GetComponentsInChildren<MeshRenderer>(includeInactive: true))
        {
            _meshes.Add((mr.gameObject.name.ToLowerInvariant(), mr.gameObject));
        }

        Debug.Log($"[OutfitController] Indexed {_meshes.Count} mesh objects on {character.name}");
        ApplyOutfit(_currentOutfit);
    }

    public void SetOutfit(string outfitName)
    {
        if (string.IsNullOrEmpty(outfitName)) return;
        _currentOutfit = outfitName.ToLowerInvariant();
        ApplyOutfit(_currentOutfit);
    }

    // ── Outfit application ────────────────────────────────────────────────────

    void ApplyOutfit(string name)
    {
        if (!OutfitDefs.TryGetValue(name, out var def))
        {
            Debug.LogWarning($"[OutfitController] Unknown outfit '{name}' — showing all");
            foreach (var (_, go) in _meshes) go.SetActive(true);
            return;
        }

        foreach (var (key, go) in _meshes)
        {
            bool shouldShow = def.ShowKeywords.Any(k => key.Contains(k));
            bool shouldHide = def.HideKeywords.Any(k => key.Contains(k));

            if (shouldHide && !shouldShow)
                go.SetActive(false);
            else
                go.SetActive(true);
        }

        Debug.Log($"[OutfitController] Applied outfit '{name}'");
    }

    readonly struct OutfitDef
    {
        public readonly string[] ShowKeywords;
        public readonly string[] HideKeywords;
        public OutfitDef(string[] show, string[] hide)
        {
            ShowKeywords = show;
            HideKeywords = hide;
        }
    }
}
