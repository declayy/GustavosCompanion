using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

[Serializable]
public class LearnedMotionEntry
{
    public string name = "";
    public string description = "";
    public List<LearnedMotionFrame> frames = new();
}

[Serializable]
public class LearnedMotionFrame
{
    public float duration = 1f;
    public List<LearnedMotionBone> bones = new();
}

[Serializable]
public class LearnedMotionBone
{
    public string bone = "";
    public float ex, ey, ez;
    public float blend = 0.4f;
}

/// <summary>Persists user-described, multi-keyframe Humanoid motions in AppData.</summary>
public static class LearnedMotionStore
{
    private static readonly string SavePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "GustavosCompanion", "learned_motions.json");
    private static Dictionary<string, LearnedMotionEntry>? _cache;
    private static Dictionary<string, LearnedMotionEntry> Cache
    {
        get
        {
            if (_cache != null) return _cache;
            _cache = new Dictionary<string, LearnedMotionEntry>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(SavePath)) return _cache;
                foreach (var motion in JsonConvert.DeserializeObject<List<LearnedMotionEntry>>(File.ReadAllText(SavePath)) ?? new())
                    if (!string.IsNullOrWhiteSpace(motion.name)) _cache[motion.name] = motion;
            }
            catch (Exception ex) { Debug.LogWarning($"[LearnedMotionStore] Load failed: {ex.Message}"); }
            return _cache;
        }
    }

    public static bool TryGet(string name, out LearnedMotionEntry motion) => Cache.TryGetValue(name, out motion!);

    public static bool Learn(LearnedMotionEntry motion)
    {
        try
        {
            motion.name = motion.name.Trim().Replace(' ', '_');
            Cache[motion.name] = motion;
            Directory.CreateDirectory(Path.GetDirectoryName(SavePath)!);
            File.WriteAllText(SavePath, JsonConvert.SerializeObject(new List<LearnedMotionEntry>(Cache.Values), Formatting.Indented));
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[LearnedMotionStore] Save failed: {ex.Message}");
            return false;
        }
    }
}
