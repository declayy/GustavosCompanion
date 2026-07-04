using System.Collections;
using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

/// Plays named poses from PoseLibrary by lerping bone rotations in LateUpdate
/// (after IdleAnimator's Update, so gestures win on the same bones).
/// After the hold time elapses the bones return smoothly to their rest rotation.
[DefaultExecutionOrder(10)] // run after IdleAnimator (default 0)
public class BoneAnimator : MonoBehaviour
{
    enum BoneState { Rest, Posing, Returning }

    struct BoneEntry
    {
        public Quaternion Target;
        public BoneState  State;
        public float      Speed;  // Slerp speed (1 / blendSeconds)
    }

    Animator _animator;
    readonly Dictionary<HumanBodyBones, BoneEntry> _bones = new();
    Coroutine _returnCoroutine;

    public void SetVrm(Vrm10Instance vrm)
    {
        _animator = vrm.GetComponent<Animator>();
        _bones.Clear();
    }

    /// Set a standard Humanoid Animator (for DAZ Genesis 9 characters).
    public void SetAnimator(Animator animator)
    {
        _animator = animator;
        _bones.Clear();
    }

    /// Play a named pose, hold for <holdSeconds>, then return to rest.
    /// Checks LearnedPoseStore first (user-taught poses), then PoseLibrary (built-ins).
    public void PlayPose(string name, float holdSeconds = 1.5f)
    {
        if (_animator == null) return;

        PoseLibrary.BonePose[] poses;
        if (LearnedPoseStore.TryGetPose(name, out var learnedPoses, out var learnedHold))
        {
            poses       = learnedPoses;
            holdSeconds = learnedHold;
        }
        else if (!PoseLibrary.Poses.TryGetValue(name, out poses!))
            return;

        // Stop previous auto-return
        if (_returnCoroutine != null) StopCoroutine(_returnCoroutine);

        _bones.Clear();
        float maxBlend = 0f;
        foreach (var p in poses)
        {
            _bones[p.Bone] = new BoneEntry
            {
                Target = p.LocalRotation,
                State  = BoneState.Posing,
                Speed  = p.BlendSeconds > 0f ? 1f / p.BlendSeconds : 10f,
            };
            if (p.BlendSeconds > maxBlend) maxBlend = p.BlendSeconds;
        }

        _returnCoroutine = StartCoroutine(AutoReturn(holdSeconds + maxBlend));
    }

    /// Play an inline pose from [MOTION:] interpreter — bone dict without library lookup.
    /// bones: JObject with "BoneName": [x, y, z, blend] arrays.
    public void PlayInlinePose(Newtonsoft.Json.Linq.JObject bones, float holdSeconds = 3.0f)
    {
        if (_animator == null) return;
        if (_returnCoroutine != null) StopCoroutine(_returnCoroutine);

        _bones.Clear();
        float maxBlend = 0f;
        foreach (var prop in bones)
        {
            if (prop.Value is not Newtonsoft.Json.Linq.JArray arr || arr.Count < 4) continue;

            float ex    = arr[0] != null ? (float)arr[0] : 0f;
            float ey    = arr[1] != null ? (float)arr[1] : 0f;
            float ez    = arr[2] != null ? (float)arr[2] : 0f;
            float blend = Mathf.Max(0.05f, arr[3] != null ? (float)arr[3] : 0.5f);

            if (System.Enum.TryParse<HumanBodyBones>(prop.Key, true, out var bone)
                && bone != HumanBodyBones.LastBone)
            {
                _bones[bone] = new BoneEntry
                {
                    Target = Quaternion.Euler(ex, ey, ez),
                    State  = BoneState.Posing,
                    Speed  = 1f / blend,
                };
                if (blend > maxBlend) maxBlend = blend;
            }
        }
        if (_bones.Count > 0)
            _returnCoroutine = StartCoroutine(AutoReturn(holdSeconds + maxBlend));
    }

    IEnumerator AutoReturn(float delay)
    {
        yield return new WaitForSeconds(delay);
        // Switch all posing bones to returning
        var keys = new HumanBodyBones[_bones.Count];
        _bones.Keys.CopyTo(keys, 0);
        foreach (var k in keys)
        {
            var e = _bones[k];
            e.State  = BoneState.Returning;
            e.Target = Quaternion.identity;
            e.Speed  = 2f; // slower return
            _bones[k] = e;
        }
    }

    void LateUpdate()
    {
        if (_animator == null || _bones.Count == 0) return;

        var toRemove = new List<HumanBodyBones>();

        foreach (var kv in _bones)
        {
            var bone = _animator.GetBoneTransform(kv.Key);
            if (bone == null) continue;

            var entry = kv.Value;
            bone.localRotation = Quaternion.Slerp(
                bone.localRotation, entry.Target, Time.deltaTime * entry.Speed);

            // Release bone once it's close enough to identity during return
            if (entry.State == BoneState.Returning &&
                Quaternion.Angle(bone.localRotation, Quaternion.identity) < 1.5f)
            {
                bone.localRotation = Quaternion.identity;
                toRemove.Add(kv.Key);
            }
        }

        foreach (var k in toRemove) _bones.Remove(k);
    }
}
