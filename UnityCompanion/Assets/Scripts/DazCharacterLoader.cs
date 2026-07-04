using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

/// Loads a DAZ Genesis 9 character exported via "Daz to Unity" Bridge.
/// Supports both runtime FBX streaming and pre-imported prefabs.
///
/// DAZ to Unity Bridge workflow:
///   1. In DAZ Studio: File → Export → FBX (or use Daz to Unity plugin)
///   2. Unity imports as Humanoid rig automatically via the bridge
///   3. WPF sends {cmd:"loadDaz", path:"C:/path/to/char.prefab"} OR
///      the character prefab is placed in StreamingAssets/YukiDaz/
///
/// BlendShape naming: Genesis 9 uses "eCTRL*" prefix for expression morphs.
/// Body morphs use "Breast*", "Hip*", "Waist*" etc.
public class DazCharacterLoader : MonoBehaviour
{
    public event Action<GameObject>  CharacterLoaded;
    public event Action<string>      CharacterError;

    public GameObject CurrentCharacter { get; private set; }
    public Animator   CurrentAnimator  { get; private set; }

    // All SkinnedMeshRenderers in the loaded character — cached for performance
    public SkinnedMeshRenderer[] Renderers { get; private set; } = Array.Empty<SkinnedMeshRenderer>();

    // ── Public load API ───────────────────────────────────────────────────────

    /// Load a DAZ character prefab from StreamingAssets or a file path.
    public void LoadCharacter(string pathOrName)
    {
        _ = LoadAsync(pathOrName);
    }

    // ── Internals ─────────────────────────────────────────────────────────────

    async System.Threading.Tasks.Task LoadAsync(string pathOrName)
    {
        // Destroy previous character
        if (CurrentCharacter != null)
        {
            Destroy(CurrentCharacter);
            CurrentCharacter = null;
            CurrentAnimator  = null;
            Renderers        = Array.Empty<SkinnedMeshRenderer>();
        }

        try
        {
            GameObject prefab = null;

            // Try StreamingAssets first (shipped with build)
            var streamingPath = Path.Combine(Application.streamingAssetsPath, "YukiDaz", pathOrName);
            if (File.Exists(streamingPath))
            {
                prefab = await LoadFromFileAsync(streamingPath);
            }
            else if (File.Exists(pathOrName))
            {
                prefab = await LoadFromFileAsync(pathOrName);
            }
            else
            {
                // Try as Resources path (for pre-imported prefabs)
                prefab = Resources.Load<GameObject>(pathOrName);
            }

            if (prefab == null)
            {
                CharacterError?.Invoke($"DAZ character not found: {pathOrName}");
                return;
            }

            CurrentCharacter = Instantiate(prefab);
            CurrentCharacter.name = "DazCharacter";

            // Ensure standard Humanoid Animator is present
            CurrentAnimator = CurrentCharacter.GetComponent<Animator>();
            if (CurrentAnimator == null)
                CurrentAnimator = CurrentCharacter.AddComponent<Animator>();

            // Disable shadow casting for embedded companion window (saves GPU)
            Renderers = CurrentCharacter.GetComponentsInChildren<SkinnedMeshRenderer>();
            foreach (var r in Renderers)
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows    = false;
            }

            // Face camera (+Z direction, same as VRM convention)
            CurrentCharacter.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

            // Normalize to floor at y=0
            var bounds = ComputeBounds(CurrentCharacter);
            CurrentCharacter.transform.position = new Vector3(0, -bounds.min.y, 0);

            Debug.Log($"[DazCharacterLoader] Loaded OK. Height={bounds.size.y:F2}  Renderers={Renderers.Length}");
            CharacterLoaded?.Invoke(CurrentCharacter);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[DazCharacterLoader] {ex}");
            CharacterError?.Invoke(ex.Message);
        }
    }

    // Unity does not support runtime FBX loading in builds without AssetBundles.
    // The recommended workflow is: import FBX in Unity Editor → create prefab →
    // place prefab in Resources/ or StreamingAssets/YukiDaz/.
    // This method handles AssetBundle loading if one was prepared.
    async System.Threading.Tasks.Task<GameObject> LoadFromFileAsync(string path)
    {
        // Try AssetBundle (built by Daz to Unity Bridge)
        if (path.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".unity3d", StringComparison.OrdinalIgnoreCase))
        {
            var tcs = new System.Threading.Tasks.TaskCompletionSource<GameObject>();
            StartCoroutine(LoadBundleCoroutine(path, tcs));
            return await tcs.Task;
        }

        // Prefab stored as addressable / Resources path — caller must use Resources.Load
        Debug.LogWarning($"[DazCharacterLoader] Runtime FBX loading not supported: {path}. Import in Unity Editor and use prefab.");
        return null;
    }

    IEnumerator LoadBundleCoroutine(string path, System.Threading.Tasks.TaskCompletionSource<GameObject> tcs)
    {
        var req = AssetBundle.LoadFromFileAsync(path);
        yield return req;

        if (req.assetBundle == null)
        {
            tcs.SetResult(null);
            yield break;
        }

        var assets = req.assetBundle.LoadAllAssetsAsync<GameObject>();
        yield return assets;

        var go = assets.allAssets.Length > 0 ? assets.allAssets[0] as GameObject : null;
        req.assetBundle.Unload(false);
        tcs.SetResult(go);
    }

    public static Bounds ComputeBounds(GameObject go)
    {
        var b = new Bounds(go.transform.position, Vector3.zero);
        foreach (var r in go.GetComponentsInChildren<Renderer>())
            b.Encapsulate(r.bounds);
        return b;
    }
}
