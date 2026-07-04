using UnityEngine;
using UnityEditor;
using System.IO;
using System.Linq;

/// <summary>
/// Automatically upgrades DAZ Genesis 9 materials to HDRP Lit / StackLit on FBX import.
/// Detects skin/eye/hair meshes by name and applies the appropriate HDRP shader.
///
/// Trigger: select any DAZ FBX in the Project window → right-click →
///          GustavosCompanion → Upgrade DAZ Materials to HDRP
/// </summary>
public static class DazHdrpMaterialUpgrader
{
    [MenuItem("Assets/GustavosCompanion/Upgrade DAZ Materials to HDRP", true)]
    private static bool ValidateUpgrade() =>
        Selection.activeObject is GameObject || Selection.activeObject is DefaultAsset;

    [MenuItem("Assets/GustavosCompanion/Upgrade DAZ Materials to HDRP")]
    public static void UpgradeDazMaterials()
    {
        var target = Selection.activeObject;
        if (target == null) return;

        var path = AssetDatabase.GetAssetPath(target);
        var materials = AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<Material>()
            .ToList();

        if (materials.Count == 0)
        {
            EditorUtility.DisplayDialog("No Materials",
                "No materials found in the selected asset. Select a DAZ FBX file.", "OK");
            return;
        }

        int count = 0;
        foreach (var mat in materials)
        {
            var upgraded = UpgradeMaterial(mat);
            if (upgraded) count++;
        }

        AssetDatabase.SaveAssets();
        EditorUtility.DisplayDialog("DAZ HDRP Upgrade",
            $"Upgraded {count}/{materials.Count} materials to HDRP shaders.", "OK");
    }

    public static bool UpgradeMaterial(Material mat)
    {
        if (mat == null) return false;

        var name = mat.name.ToLowerInvariant();
        string shaderName;
        bool   enableSss    = false;
        float  smoothness   = 0.35f;
        bool   enableAlpha  = false;

        // Classify material by DAZ material name conventions
        if (name.Contains("skin") || name.Contains("face") || name.Contains("body") ||
            name.Contains("torso") || name.Contains("limb") || name.Contains("hand") ||
            name.Contains("arm")   || name.Contains("leg")  || name.Contains("neck") ||
            name.Contains("genitalia") || name.Contains("vagina") || name.Contains("penis") ||
            name.Contains("buttocks")  || name.Contains("breast"))
        {
            shaderName  = "HDRP/StackLit";
            enableSss   = true;
            smoothness  = 0.3f;
        }
        else if (name.Contains("eye") || name.Contains("cornea") || name.Contains("sclera") ||
                 name.Contains("iris") || name.Contains("pupil"))
        {
            shaderName  = "HDRP/Eye";
            smoothness  = 0.95f;
        }
        else if (name.Contains("hair") || name.Contains("brow") || name.Contains("lash"))
        {
            shaderName  = "HDRP/Hair";
            enableAlpha = true;
            smoothness  = 0.6f;
        }
        else if (name.Contains("cloth") || name.Contains("fabric") || name.Contains("shirt") ||
                 name.Contains("pant")   || name.Contains("dress")  || name.Contains("bra")  ||
                 name.Contains("under"))
        {
            shaderName  = "HDRP/Lit";
            smoothness  = 0.4f;
        }
        else if (name.Contains("nail"))
        {
            shaderName  = "HDRP/Lit";
            smoothness  = 0.8f;
        }
        else if (name.Contains("teeth") || name.Contains("mouth") || name.Contains("tongue"))
        {
            shaderName  = "HDRP/Lit";
            smoothness  = 0.5f;
        }
        else
        {
            shaderName  = "HDRP/Lit";
            smoothness  = 0.35f;
        }

        var shader = Shader.Find(shaderName);
        if (shader == null)
        {
            Debug.LogWarning($"[DazHdrp] Shader '{shaderName}' not found for '{mat.name}'. Is HDRP installed?");
            return false;
        }

        // Preserve texture maps before shader switch
        var albedo   = mat.mainTexture;
        var albedoUv = mat.mainTextureOffset;
        var albedoSc = mat.mainTextureScale;
        Texture normalMap = null, roughnessMap = null, specMap = null;
        if (mat.HasProperty("_BumpMap"))       normalMap    = mat.GetTexture("_BumpMap");
        if (mat.HasProperty("_MetallicGlossMap")) roughnessMap = mat.GetTexture("_MetallicGlossMap");
        if (mat.HasProperty("_SpecGlossMap"))  specMap      = mat.GetTexture("_SpecGlossMap");

        // Apply HDRP shader
        mat.shader = shader;
        mat.mainTexture       = albedo;
        mat.mainTextureOffset = albedoUv;
        mat.mainTextureScale  = albedoSc;

        if (normalMap   != null && mat.HasProperty("_NormalMap"))    mat.SetTexture("_NormalMap", normalMap);
        if (roughnessMap != null && mat.HasProperty("_MaskMap"))     mat.SetTexture("_MaskMap", roughnessMap);
        if (specMap      != null && mat.HasProperty("_SpecularColorMap")) mat.SetTexture("_SpecularColorMap", specMap);

        // HDRP property setup
        if (mat.HasProperty("_Smoothness"))  mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Metallic"))    mat.SetFloat("_Metallic", 0f);

        if (enableSss && shaderName == "HDRP/StackLit")
        {
            if (mat.HasProperty("_MaterialID"))          mat.SetFloat("_MaterialID", 1f);   // SSS
            if (mat.HasProperty("_SubsurfaceMask"))      mat.SetFloat("_SubsurfaceMask", 1f);
            if (mat.HasProperty("_Smoothness1"))         mat.SetFloat("_Smoothness1", smoothness);
        }

        if (enableAlpha)
        {
            if (mat.HasProperty("_AlphaCutoffEnable"))  mat.SetFloat("_AlphaCutoffEnable", 1f);
            if (mat.HasProperty("_AlphaCutoff"))        mat.SetFloat("_AlphaCutoff", 0.3f);
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        }

        EditorUtility.SetDirty(mat);
        Debug.Log($"[DazHdrp] {mat.name} → {shaderName} (SSS:{enableSss})");
        return true;
    }

    /// Auto-upgrade on re-import of known DAZ FBX files in YukiDaz folder.
    private class DazImportProcessor : AssetPostprocessor
    {
        private void OnPostprocessMeshHierarchy(GameObject go)
        {
            if (!assetPath.Contains("YukiDaz")) return;
            var mats = go.GetComponentsInChildren<Renderer>()
                         .SelectMany(r => r.sharedMaterials)
                         .Distinct()
                         .Where(m => m != null);
            foreach (var mat in mats)
                UpgradeMaterial(mat);
        }
    }
}
