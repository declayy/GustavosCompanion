using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Newtonsoft.Json;

/// Persistent store for dynamically learned poses.
/// Saves to %AppData%\GustavosCompanion\learned_poses.json at runtime.
/// BoneAnimator checks this before PoseLibrary, so learned poses override built-ins.
[Serializable]
public class LearnedPoseEntry
{
    public string name;
    public string description;
    public float  hold;
    public List<LearnedBone> bones;
}

[Serializable]
public class LearnedBone
{
    public string bone;    // HumanBodyBones enum name, e.g. "Spine"
    public float  ex, ey, ez;   // Euler angles
    public float  blend;         // seconds to reach rotation
}

public static class LearnedPoseStore
{
    private static readonly string SavePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "learned_poses.json");

    // Runtime cache (name → pose) — populated on first access
    private static Dictionary<string, LearnedPoseEntry>? _cache;

    static Dictionary<string, LearnedPoseEntry> Cache
    {
        get
        {
            if (_cache == null) Load();
            return _cache!;
        }
    }

    /// Returns true and fills out BonePose[] if the pose is found in the learned store.
    public static bool TryGetPose(string name,
        out PoseLibrary.BonePose[] bones, out float hold)
    {
        bones = Array.Empty<PoseLibrary.BonePose>();
        hold  = 1.5f;

        if (!Cache.TryGetValue(name, out var entry)) return false;

        hold  = entry.hold;
        bones = Convert(entry.bones);
        return true;
    }

    /// Add or update a pose in the store and persist to disk.
    public static void Learn(LearnedPoseEntry entry)
    {
        entry.name = entry.name.ToLowerInvariant().Trim().Replace(' ', '_');
        Cache[entry.name] = entry;
        Save();
        Debug.Log($"[LearnedPoseStore] Pose '{entry.name}' gespeichert ({entry.bones.Count} Knochen).");
    }

    public static bool Contains(string name) =>
        Cache.ContainsKey(name.ToLowerInvariant());

    public static IReadOnlyCollection<string> GetNames() => Cache.Keys;

    // ── Persistence ───────────────────────────────────────────────────────────

    private static void Load()
    {
        _cache = new Dictionary<string, LearnedPoseEntry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(SavePath)) return;
            var json = File.ReadAllText(SavePath);
            var list = JsonConvert.DeserializeObject<List<LearnedPoseEntry>>(json) ?? new List<LearnedPoseEntry>();
            foreach (var e in list)
                _cache[e.name] = e;
            Debug.Log($"[LearnedPoseStore] {_cache.Count} gelernte Posen geladen.");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[LearnedPoseStore] Laden fehlgeschlagen: {ex.Message}");
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SavePath)!);
            var json = JsonConvert.SerializeObject(new List<LearnedPoseEntry>(Cache.Values), Formatting.Indented);
            File.WriteAllText(SavePath, json);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[LearnedPoseStore] Speichern fehlgeschlagen: {ex.Message}");
        }
    }

    // ── Conversion ────────────────────────────────────────────────────────────

    private static PoseLibrary.BonePose[] Convert(List<LearnedBone> bones)
    {
        var result = new PoseLibrary.BonePose[bones.Count];
        for (int i = 0; i < bones.Count; i++)
        {
            var b   = bones[i];
            var boneId = ParseBone(b.bone);
            result[i] = new PoseLibrary.BonePose
            {
                Bone          = boneId,
                LocalRotation = Quaternion.Euler(b.ex, b.ey, b.ez),
                BlendSeconds  = b.blend > 0 ? b.blend : 0.5f,
            };
        }
        return result;
    }

    private static HumanBodyBones ParseBone(string name)
    {
        if (Enum.TryParse<HumanBodyBones>(name, ignoreCase: true, out var result))
            return result;
        return HumanBodyBones.Spine; // safe fallback
    }
}
