using System;
using System.Threading.Tasks;
using UniVRM10;
using UnityEngine;

/// Loads VRM 0.x / 1.0 files via UniVRM 0.128.
public class VrmLoader : MonoBehaviour
{
    public event Action<Vrm10Instance> VrmLoaded;
    public event Action<string>        VrmError;

    public Vrm10Instance CurrentInstance { get; private set; }

    public void LoadVrm(string path)
    {
        _ = LoadAsync(path);
    }

    async Task LoadAsync(string path)
    {
        // Destroy previous model
        if (CurrentInstance != null)
        {
            Destroy(CurrentInstance.gameObject);
            CurrentInstance = null;
        }

        try
        {
            Debug.Log($"[VrmLoader] Loading: {path}");

            var instance = await Vrm10.LoadPathAsync(
                path,
                canLoadVrm0X: true,
                showMeshes: true);

            CurrentInstance = instance;

            // Disable shadow casting — not needed for a small embedded companion window
            foreach (var r in instance.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode    = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows       = false;
            }

            // Face the camera (camera sits on +Z looking toward the model).
            instance.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

            // Normalize position to floor at y=0
            var bounds = ComputeBounds(instance.gameObject);
            instance.transform.position = new Vector3(0, -bounds.min.y, 0);

            Debug.Log($"[VrmLoader] Loaded OK. Height={bounds.size.y:F2}");
            VrmLoaded?.Invoke(instance);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[VrmLoader] {ex}");
            VrmError?.Invoke(ex.Message);
        }
    }

    static Bounds ComputeBounds(GameObject go)
    {
        var b = new Bounds(go.transform.position, Vector3.zero);
        foreach (var r in go.GetComponentsInChildren<Renderer>())
            b.Encapsulate(r.bounds);
        return b;
    }
}
