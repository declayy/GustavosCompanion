// BuildSetup.cs — runs via:
//   Unity.exe -batchmode -nographics -projectPath <path> -executeMethod BuildSetup.BuildAll -quit
// Called automatically by the PowerShell build script after packages are imported.

using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class BuildSetup
{
    const string ScenePath  = "Assets/Scenes/Companion.unity";
    const string BuildExe   = @"D:\GHub\GustavosCompanion\Codebereich\GustavosCompanion.App\UnityPlayer\GustavosCompanion3D.exe";

    // ── Entry point ────────────────────────────────────────────────────────
    [MenuItem("Gustavos/Build Companion")]
    public static void BuildAll()
    {
        try
        {
            Log("=== GustavosCompanion Unity Build ===");
            SetupScene();
            ConfigurePlayerSettings();
            Build();
        }
        catch (Exception ex)
        {
            Debug.LogError($"[BuildSetup] FATAL: {ex}");
            EditorApplication.Exit(1);
        }
    }

    // ── 1. Create and save the Companion scene ─────────────────────────────
    static void SetupScene()
    {
        Log("Creating scene...");
        Directory.CreateDirectory(Path.GetDirectoryName(Application.dataPath + "/" + ScenePath.Substring("Assets/".Length))!);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // CompanionManager — one GameObject, all scripts attached
        var go = new GameObject("CompanionManager");
        go.AddComponent<MainThreadDispatcher>();
        go.AddComponent<PipeServer>();
        go.AddComponent<VrmLoader>();
        go.AddComponent<EmotionController>();
        go.AddComponent<IdleAnimator>();
        go.AddComponent<CharacterConfigApplier>();
        go.AddComponent<CompanionEntry>();

        // Camera (CompanionEntry creates it at runtime too, but Unity needs one in-scene)
        var camGo  = new GameObject("Main Camera");
        camGo.tag  = "MainCamera";
        var cam    = camGo.AddComponent<Camera>();
        cam.clearFlags      = CameraClearFlags.Color;
        cam.backgroundColor = new Color(0.039f, 0.039f, 0.063f);
        cam.fieldOfView     = 28f;
        cam.transform.position = new Vector3(0f, 1.35f, 3.2f);
        cam.transform.LookAt(Vector3.up * 1.0f);

        EditorSceneManager.SaveScene(scene, ScenePath);
        Log($"Scene saved: {ScenePath}");

        EditorBuildSettings.scenes = new[]
        {
            new EditorBuildSettingsScene(ScenePath, true)
        };
    }

    // ── 2. Player settings ─────────────────────────────────────────────────
    static void ConfigurePlayerSettings()
    {
        Log("Configuring Player Settings...");

        PlayerSettings.companyName  = "Gustavos";
        PlayerSettings.productName  = "GustavosCompanion3D";
        PlayerSettings.bundleVersion = "1.0.0";

        // Window: 300×600 windowed borderless
        PlayerSettings.defaultScreenWidth  = 300;
        PlayerSettings.defaultScreenHeight = 600;
        PlayerSettings.fullScreenMode      = FullScreenMode.Windowed;
        PlayerSettings.resizableWindow     = true;   // WPF will resize it via MoveWindow
        PlayerSettings.runInBackground     = true;   // CRITICAL: must keep rendering when WPF has focus
        PlayerSettings.visibleInBackground = true;

        // Scripting: Mono for fast builds
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
        PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Standalone, ApiCompatibilityLevel.NET_Standard);

        // Strip title bar / decorations via custom boot config
        // (handled by -popupwindow flag at runtime from WPF)

        Log("Player Settings configured.");
    }

    // ── 3. Build ───────────────────────────────────────────────────────────
    static void Build()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(BuildExe)!);
        Log($"Building to: {BuildExe}");

        var opts = new BuildPlayerOptions
        {
            scenes           = new[] { ScenePath },
            locationPathName = BuildExe,
            target           = BuildTarget.StandaloneWindows64,
            options          = BuildOptions.None,
        };

        var report = BuildPipeline.BuildPlayer(opts);

        if (report.summary.result == BuildResult.Succeeded)
        {
            Log($"BUILD SUCCEEDED — {report.summary.totalSize / 1024 / 1024} MB — {BuildExe}");
        }
        else
        {
            Debug.LogError($"[BuildSetup] BUILD FAILED: {report.summary.result}");
            foreach (var step in report.steps)
                foreach (var msg in step.messages)
                    if (msg.type == LogType.Error) Debug.LogError(msg.content);
            EditorApplication.Exit(1);
        }
    }

    static void Log(string msg) => Debug.Log($"[BuildSetup] {msg}");
}
