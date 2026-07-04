using UnityEngine;
using UnityEditor;
using UnityEditor.Rendering;
using System.IO;

#if UNITY_EDITOR && USING_HDRP
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Rendering;

/// <summary>
/// One-click HDRP setup for GustavosCompanion.
/// Run via menu: GustavosCompanion → Setup HDRP
/// This upgrades Built-in materials to HDRP, configures the pipeline asset,
/// and sets up Digital Human settings for DAZ characters.
/// </summary>
public static class HdrpSetupWizard
{
    [MenuItem("GustavosCompanion/Setup HDRP (Run Once)")]
    public static void SetupHdrp()
    {
        if (!EditorUtility.DisplayDialog("HDRP Setup",
            "This will:\n" +
            "1. Create an HDRP Pipeline Asset\n" +
            "2. Create HDRP Volume with Digital Human settings\n" +
            "3. Upgrade all Built-in materials\n" +
            "4. Configure Quality Settings\n\n" +
            "Run only once! Proceed?", "Yes, Setup HDRP", "Cancel"))
            return;

        try
        {
            EditorUtility.DisplayProgressBar("HDRP Setup", "Creating HDRP Pipeline Asset…", 0.1f);
            var pipelineAsset = CreateHdrpAsset();

            EditorUtility.DisplayProgressBar("HDRP Setup", "Assigning to Graphics Settings…", 0.3f);
            GraphicsSettings.defaultRenderPipeline = pipelineAsset;
            QualitySettings.renderPipeline = pipelineAsset;

            EditorUtility.DisplayProgressBar("HDRP Setup", "Creating HDRP Volume…", 0.5f);
            CreateHdrpVolume();

            EditorUtility.DisplayProgressBar("HDRP Setup", "Upgrading materials…", 0.7f);
            RenderPipelineConverter.RunUpgradeAllAssetsCommand();

            EditorUtility.DisplayProgressBar("HDRP Setup", "Saving assets…", 0.9f);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            EditorUtility.ClearProgressBar();
            EditorUtility.DisplayDialog("HDRP Setup Complete",
                "HDRP is configured!\n\n" +
                "Next steps:\n" +
                "1. In scene: select the HDRP Volume and tweak Exposure / SSAO / SSR\n" +
                "2. Import your DAZ FBX and use the HDRP/Lit or HDRP/Eye shader\n" +
                "3. For Digital Human skin: assign HDRP/StackLit with Subsurface Scattering\n" +
                "4. Set up Area Lights for cinematic lighting\n\n" +
                "See StreamingAssets/YukiDaz/SETUP_GUIDE.txt for the full workflow.", "OK");
        }
        catch (System.Exception ex)
        {
            EditorUtility.ClearProgressBar();
            Debug.LogError($"[HDRP Setup] Failed: {ex}");
            EditorUtility.DisplayDialog("Error", $"HDRP setup failed:\n{ex.Message}", "OK");
        }
    }

    [MenuItem("GustavosCompanion/Configure Digital Human Skin")]
    public static void ConfigureDigitalHumanSkin()
    {
        var selected = Selection.activeGameObject;
        if (selected == null)
        {
            EditorUtility.DisplayDialog("No Selection", "Select a DAZ character GameObject first.", "OK");
            return;
        }

        var renderers = selected.GetComponentsInChildren<SkinnedMeshRenderer>();
        int count = 0;
        foreach (var smr in renderers)
        {
            foreach (var mat in smr.sharedMaterials)
            {
                if (mat == null) continue;
                SetupDigitalHumanMaterial(mat);
                count++;
            }
        }

        EditorUtility.DisplayDialog("Digital Human Setup",
            $"Configured {count} material(s) on {selected.name} for photorealistic skin.", "OK");
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    private static HDRenderPipelineAsset CreateHdrpAsset()
    {
        const string assetPath = "Assets/Settings/HDRPAsset.asset";
        Directory.CreateDirectory("Assets/Settings");

        var existing = AssetDatabase.LoadAssetAtPath<HDRenderPipelineAsset>(assetPath);
        if (existing != null) return existing;

        var asset = ScriptableObject.CreateInstance<HDRenderPipelineAsset>();

        // High-quality settings for photorealism
        asset.currentPlatformRenderPipelineSettings = HighQualitySettings(asset);

        AssetDatabase.CreateAsset(asset, assetPath);
        return asset;
    }

    private static RenderPipelineSettings HighQualitySettings(HDRenderPipelineAsset asset)
    {
        var s = asset.currentPlatformRenderPipelineSettings;

        // Enable all high-quality features
        s.supportSSAO             = true;
        s.supportSSR              = true;
        s.supportSubsurfaceScattering = true;
        s.supportVolumetrics      = true;
        s.supportDistortion       = true;
        s.supportTransparentBackface = true;

        // Shadow quality
        s.hdShadowInitParams.maxShadowRequests        = 128;
        s.hdShadowInitParams.directionalShadowsDepthBits = 32;
        s.hdShadowInitParams.punctualShadowsDepthBits    = 16;
        s.hdShadowInitParams.areaShadowsDepthBits        = 32;

        return s;
    }

    private static void CreateHdrpVolume()
    {
        // Find existing or create new global volume
        var volumeGo = GameObject.Find("HDRP_GlobalVolume")
                       ?? new GameObject("HDRP_GlobalVolume");
        volumeGo.layer = LayerMask.NameToLayer("Default");

        var volume = volumeGo.GetComponent<Volume>() ?? volumeGo.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 0f;

        if (volume.profile == null)
        {
            const string profilePath = "Assets/Settings/HDRPGlobalProfile.asset";
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();

            // Exposure — auto exposure for natural lighting
            var exposure = profile.Add<Exposure>();
            exposure.mode.value           = ExposureMode.Automatic;
            exposure.luminanceSource.value = LuminanceSource.LightMeter;

            // SSAO — screen space ambient occlusion for depth
            var ssao = profile.Add<AmbientOcclusion>();
            ssao.intensity.value   = 1.2f;
            ssao.radius.value      = 0.5f;

            // SSR — screen space reflections (skin/eyes)
            var ssr = profile.Add<ScreenSpaceReflection>();
            ssr.enabled.value       = true;

            // Bloom — subtle for skin glow
            var bloom = profile.Add<Bloom>();
            bloom.intensity.value  = 0.35f;
            bloom.threshold.value  = 0.9f;

            // Color grading — cinematic warm tones
            var color = profile.Add<ColorAdjustments>();
            color.colorFilter.value       = new Color(1.0f, 0.97f, 0.93f);
            color.postExposure.value      = 0.1f;
            color.saturation.value        = 8f;
            color.contrast.value          = 5f;

            // Chromatic aberration — subtle realism
            var ca = profile.Add<ChromaticAberration>();
            ca.intensity.value = 0.02f;

            // Depth of field — portrait mode
            var dof = profile.Add<DepthOfField>();
            dof.focusMode.value   = DepthOfFieldMode.UsePhysicalCamera;

            // Vignette — subtle frame darkening
            var vignette = profile.Add<Vignette>();
            vignette.intensity.value  = 0.2f;
            vignette.smoothness.value = 0.4f;

            AssetDatabase.CreateAsset(profile, profilePath);
            volume.profile = profile;
        }

        EditorUtility.SetDirty(volumeGo);
        Debug.Log("[HDRP] Global volume created with Digital Human profile.");
    }

    private static void SetupDigitalHumanMaterial(Material mat)
    {
        // Switch to HDRP/StackLit for digital human skin (best SSS)
        var stackLitShader = Shader.Find("HDRP/StackLit");
        if (stackLitShader == null) return;

        mat.shader = stackLitShader;

        // Enable Subsurface Scattering for realistic skin
        mat.SetFloat("_MaterialID", 1f); // 1 = SSS
        mat.SetFloat("_SubsurfaceMask", 1f);
        mat.SetFloat("_EnableSubsurfaceScattering", 1f);

        // Slightly specular skin
        mat.SetFloat("_Smoothness1", 0.4f);
        mat.SetFloat("_Metallic", 0f);

        EditorUtility.SetDirty(mat);
    }
}
#else
// Stub when HDRP package is not yet installed — shows helpful message
public static class HdrpSetupWizard
{
    [UnityEditor.MenuItem("GustavosCompanion/Setup HDRP (Install Package First)")]
    public static void SetupHdrp()
    {
        UnityEditor.EditorUtility.DisplayDialog(
            "HDRP Not Installed",
            "The HDRP package is being downloaded.\n\n" +
            "Wait for Unity to finish importing com.unity.render-pipelines.high-definition,\n" +
            "then this menu item will become fully functional.\n\n" +
            "If it doesn't appear, open Window → Package Manager → Install High Definition RP.",
            "OK");
    }
}
#endif
