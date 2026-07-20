using System.Collections.Generic;
using UnityEngine;

/// Static catalog of named body poses — bone rotation offsets applied over the VRM T-pose.
/// All rotations are in LOCAL space, expressed as Euler angles (degrees).
public static class PoseLibrary
{
    public struct BonePose
    {
        public HumanBodyBones Bone;
        public Quaternion     LocalRotation;
        public float          BlendSeconds;   // time to reach this rotation
    }

    /// Recommended hold duration per pose (seconds). Overrides the BoneAnimator default of 1.5s.
    public static readonly Dictionary<string, float> HoldTimes = new(System.StringComparer.OrdinalIgnoreCase)
    {
        // ── Basic ──
        ["wave"]            = 2.0f,
        ["bow"]             = 1.8f,
        ["stretch"]         = 2.5f,
        ["dance"]           = 3.5f,
        ["sleep"]           = 5.0f,
        ["excited"]         = 2.0f,
        ["victory"]         = 2.2f,
        ["clap"]            = 2.0f,
        ["shy"]             = 2.5f,
        ["angry"]           = 2.0f,
        ["think"]           = 2.5f,
        ["lean_forward"]    = 2.0f,
        ["hands_on_hips"]   = 2.0f,
        // ── Expressive ──
        ["salute"]          = 1.8f,
        ["jazz_hands"]      = 2.0f,
        ["cool"]            = 3.0f,
        ["peek"]            = 2.0f,
        ["stretch_back"]    = 2.8f,
        ["head_down"]       = 2.0f,
        ["wink"]            = 1.5f,
        ["air_kiss"]        = 1.8f,
        ["finger_guns"]     = 2.0f,
        ["heart_hands"]     = 2.2f,
        ["idol_pose"]       = 2.5f,
        ["runway"]          = 3.0f,
        ["spin"]            = 2.0f,
        ["jump"]            = 1.5f,
        // ── Sensual / Body ──
        ["back_arch"]       = 3.5f,
        ["hip_sway"]        = 3.0f,
        ["seductive_lean"]  = 3.5f,
        ["lounging"]        = 5.0f,
        ["reach_up"]        = 2.5f,
        ["over_shoulder"]   = 3.0f,
        ["hip_tilt"]        = 2.5f,
        ["body_wave"]       = 3.5f,
        ["chest_forward"]   = 2.5f,
        ["cat_stretch"]     = 4.0f,
        ["strut"]           = 3.0f,
        ["sensual_tilt"]    = 3.5f,
        ["alluring_look"]   = 3.0f,
        ["writhe"]          = 4.0f,
        ["embrace_self"]    = 3.5f,
        ["sway"]            = 4.0f,
        ["hair_stroke"]     = 2.5f,
        ["beckoning"]       = 3.0f,
        ["naked_lounge"]    = 8.0f,
        ["slow_turn"]       = 3.0f,
        ["blow_kiss"]       = 2.0f,
        ["show_back"]       = 3.0f,
        ["snuggle_lean"]    = 4.0f,
        ["head_scratch"]    = 1.5f,
        ["write_in_air"]    = 3.0f,
        ["remove_hoodie"]   = 2.0f,
        ["run_away"]        = 2.0f,
        ["cartwheel"]       = 2.0f,
        ["handstand"]       = 3.0f,
    };

    public static float GetHold(string name) =>
        HoldTimes.TryGetValue(name, out var h) ? h : 1.5f;

    public static readonly Dictionary<string, BonePose[]> Poses = new(System.StringComparer.OrdinalIgnoreCase)
    {
        // ── Arm gestures ──────────────────────────────────────────────────────
        ["wave"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-85f,  15f,   0f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler(  0f,   0f, -40f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.RightHand,     LocalRotation = Quaternion.Euler(  0f,   0f,  20f), BlendSeconds = 0.35f },
        },

        ["point"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-50f,  0f,  0f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler(  0f,  0f,  0f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightHand,     LocalRotation = Quaternion.Euler(  0f, -10f, 0f), BlendSeconds = 0.30f },
        },

        ["shrug"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-55f, 0f, -35f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-55f, 0f,  35f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(  0f, 0f,   8f), BlendSeconds = 0.30f },
        },

        ["arms_crossed"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-25f,  0f,  22f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-25f,  0f, -22f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.LeftLowerArm,  LocalRotation = Quaternion.Euler( 80f,  0f,  30f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 80f,  0f, -30f), BlendSeconds = 0.45f },
        },

        ["lean_forward"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(18f, 0f, 0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(10f, 0f, 0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Neck,       LocalRotation = Quaternion.Euler( 6f, 0f, 0f), BlendSeconds = 0.50f },
        },

        ["clap"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-55f,  0f, -10f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-55f,  0f,  10f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.LeftLowerArm,  LocalRotation = Quaternion.Euler( 70f,  0f,   0f), BlendSeconds = 0.25f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 70f,  0f,   0f), BlendSeconds = 0.25f },
        },

        ["thumbs_up"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-55f, 0f,  15f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 20f, 0f,   0f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightHand,     LocalRotation = Quaternion.Euler(  0f, 0f, -30f), BlendSeconds = 0.30f },
        },

        ["hands_on_hips"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-10f,  0f, -55f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-10f,  0f,  55f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.LeftLowerArm,  LocalRotation = Quaternion.Euler( 55f,  0f, -20f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 55f,  0f,  20f), BlendSeconds = 0.40f },
        },

        ["facepalm"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-60f, 0f,  20f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 55f, 0f,   0f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler( 10f, 0f,   0f), BlendSeconds = 0.35f },
        },

        ["victory"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-110f,  0f,  20f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler(  15f,  0f,   0f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler( -90f,  0f, -20f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.LeftLowerArm,  LocalRotation = Quaternion.Euler(  20f,  0f,   0f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler( -10f,  0f,   0f), BlendSeconds = 0.35f },
        },

        // ── Head gestures ─────────────────────────────────────────────────────
        ["nod"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Head, LocalRotation = Quaternion.Euler(18f, 0f, 0f), BlendSeconds = 0.25f },
        },

        ["shake"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Head, LocalRotation = Quaternion.Euler(0f, 22f, 0f), BlendSeconds = 0.20f },
        },

        ["tilt_head"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Head, LocalRotation = Quaternion.Euler(0f, 0f, 18f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.Neck, LocalRotation = Quaternion.Euler(0f, 0f, 10f), BlendSeconds = 0.30f },
        },

        ["look_away"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Head, LocalRotation = Quaternion.Euler(0f, -28f, 8f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.Neck, LocalRotation = Quaternion.Euler(0f, -15f, 4f), BlendSeconds = 0.40f },
        },

        // ── Full-body ─────────────────────────────────────────────────────────
        ["bow"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(28f, 0f, 0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(18f, 0f, 0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Neck,       LocalRotation = Quaternion.Euler(12f, 0f, 0f), BlendSeconds = 0.50f },
        },

        ["stretch"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-165f, 0f, -18f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-165f, 0f,  18f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler( -5f,  0f,   0f), BlendSeconds = 0.60f },
        },

        ["think"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-30f, 0f,  0f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 75f, 0f,  0f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(  5f, 8f,  8f), BlendSeconds = 0.40f },
        },

        ["shy"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Head,         LocalRotation = Quaternion.Euler(15f, -18f, 12f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Spine,        LocalRotation = Quaternion.Euler( 5f,   0f,  5f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm, LocalRotation = Quaternion.Euler(-12f,  0f, -8f), BlendSeconds = 0.50f },
        },

        ["excited"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-75f, 0f, -30f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-75f, 0f,  30f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-8f,  0f,   0f), BlendSeconds = 0.25f },
        },

        ["dance"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-60f,  0f, -40f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-30f,  0f,  15f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.Hips,          LocalRotation = Quaternion.Euler(  0f,  0f,  10f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-5f,  12f,   0f), BlendSeconds = 0.35f },
        },

        ["angry"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-15f,  0f, -25f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-15f,  0f,  25f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(  5f,  0f,  -5f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler( -5f,  0f,   0f), BlendSeconds = 0.30f },
        },

        ["sleep"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Head,         LocalRotation = Quaternion.Euler(25f,  0f, 22f), BlendSeconds = 0.80f },
            new BonePose { Bone = HumanBodyBones.Neck,         LocalRotation = Quaternion.Euler(12f,  0f, 10f), BlendSeconds = 0.80f },
            new BonePose { Bone = HumanBodyBones.Spine,        LocalRotation = Quaternion.Euler( 8f,  0f,  5f), BlendSeconds = 0.80f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm, LocalRotation = Quaternion.Euler(-5f,  0f, -8f), BlendSeconds = 0.80f },
        },

        // ── Expressive additions ───────────────────────────────────────────────

        ["salute"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-75f,  0f,  25f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 45f,  0f,   0f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(  0f,  0f,   0f), BlendSeconds = 0.25f },
        },

        ["jazz_hands"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-80f, 0f, -40f), BlendSeconds = 0.25f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-80f, 0f,  40f), BlendSeconds = 0.25f },
            new BonePose { Bone = HumanBodyBones.LeftLowerArm,  LocalRotation = Quaternion.Euler( 30f, 0f, -20f), BlendSeconds = 0.25f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 30f, 0f,  20f), BlendSeconds = 0.25f },
            new BonePose { Bone = HumanBodyBones.LeftHand,      LocalRotation = Quaternion.Euler(  0f, 0f, -30f), BlendSeconds = 0.20f },
            new BonePose { Bone = HumanBodyBones.RightHand,     LocalRotation = Quaternion.Euler(  0f, 0f,  30f), BlendSeconds = 0.20f },
        },

        ["cool"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(-8f,  0f,  5f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.UpperChest,    LocalRotation = Quaternion.Euler(-5f,  0f,  3f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler( 0f, -12f, -5f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-15f, 0f,  35f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-10f, 0f, -20f), BlendSeconds = 0.45f },
        },

        ["peek"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Head, LocalRotation = Quaternion.Euler(5f, 30f, 0f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.Neck, LocalRotation = Quaternion.Euler(3f, 18f, 0f), BlendSeconds = 0.35f },
        },

        ["stretch_back"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(-20f, 0f, 0f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.UpperChest,    LocalRotation = Quaternion.Euler(-15f, 0f, 0f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-120f, 0f, -18f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-120f, 0f,  18f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-12f, 0f, 0f), BlendSeconds = 0.55f },
        },

        ["head_down"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Head, LocalRotation = Quaternion.Euler(20f, 0f, 0f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.Neck, LocalRotation = Quaternion.Euler(12f, 0f, 0f), BlendSeconds = 0.40f },
        },

        ["wink"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Head, LocalRotation = Quaternion.Euler(-5f, 10f, 8f), BlendSeconds = 0.25f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-55f, 0f, 15f), BlendSeconds = 0.28f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 35f, 0f,  0f), BlendSeconds = 0.28f },
        },

        ["air_kiss"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-8f, 5f, 5f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-60f, 0f, 20f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 40f, 0f,  0f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightHand,     LocalRotation = Quaternion.Euler(  0f, 0f, -15f), BlendSeconds = 0.25f },
        },

        ["finger_guns"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-50f,  0f,  15f), BlendSeconds = 0.28f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler(  0f,  0f,   0f), BlendSeconds = 0.28f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-50f,  0f, -15f), BlendSeconds = 0.28f },
            new BonePose { Bone = HumanBodyBones.LeftLowerArm,  LocalRotation = Quaternion.Euler(  0f,  0f,   0f), BlendSeconds = 0.28f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler( -5f, 10f,  -5f), BlendSeconds = 0.25f },
        },

        ["heart_hands"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-60f, 0f, -25f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-60f, 0f,  25f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.LeftLowerArm,  LocalRotation = Quaternion.Euler( 50f, 0f, -10f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 50f, 0f,  10f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-8f,  0f,   0f), BlendSeconds = 0.35f },
        },

        ["idol_pose"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,          LocalRotation = Quaternion.Euler(0f,   0f, 8f),  BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-45f, 0f, -30f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-80f, 0f,  20f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 30f, 0f,   0f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-5f,  10f, -5f), BlendSeconds = 0.35f },
        },

        ["runway"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,          LocalRotation = Quaternion.Euler(0f,  0f, -10f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(-8f, 0f,   5f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-15f, 0f, -20f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-15f, 0f,  20f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-5f, -5f,   0f), BlendSeconds = 0.40f },
        },

        ["spin"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-90f, 0f, -15f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-90f, 0f,  15f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-10f, 0f,   0f), BlendSeconds = 0.25f },
        },

        ["jump"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-120f, 0f, -20f), BlendSeconds = 0.20f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-120f, 0f,  20f), BlendSeconds = 0.20f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler( -15f, 0f,   0f), BlendSeconds = 0.20f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(  -5f, 0f,   0f), BlendSeconds = 0.20f },
        },

        // ── Sensual / Body poses ──────────────────────────────────────────────

        ["back_arch"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,       LocalRotation = Quaternion.Euler(-12f, 0f, 0f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(-22f, 0f, 0f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(-18f, 0f, 0f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.Head,       LocalRotation = Quaternion.Euler(-15f, 0f, 0f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-20f, 0f, -30f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-20f, 0f,  30f), BlendSeconds = 0.55f },
        },

        ["hip_sway"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,       LocalRotation = Quaternion.Euler(0f, 0f, 18f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(0f, 0f, -8f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(0f, 0f, -5f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Head,       LocalRotation = Quaternion.Euler(0f, 8f, -5f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-12f, 0f, -25f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-12f, 0f,  25f), BlendSeconds = 0.50f },
        },

        ["seductive_lean"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,       LocalRotation = Quaternion.Euler(5f,  0f, 15f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(-5f, 0f, -8f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(-8f, 0f, -5f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.Head,       LocalRotation = Quaternion.Euler(-5f, 12f, -8f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-20f, 0f, 45f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 60f, 0f,  0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-10f, 0f, -20f), BlendSeconds = 0.50f },
        },

        ["lounging"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,       LocalRotation = Quaternion.Euler(-15f, 0f, 12f), BlendSeconds = 0.70f },
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(-18f, 0f, -5f), BlendSeconds = 0.70f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(-12f, 0f, -3f), BlendSeconds = 0.70f },
            new BonePose { Bone = HumanBodyBones.Head,       LocalRotation = Quaternion.Euler( -8f, 8f,  5f), BlendSeconds = 0.65f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler( -5f, 0f, -12f), BlendSeconds = 0.65f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-30f, 0f,  30f), BlendSeconds = 0.65f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 50f, 0f,   0f), BlendSeconds = 0.65f },
        },

        ["reach_up"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-170f, 0f, -10f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-160f, 0f,  10f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler( -10f, 0f,   5f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.UpperChest,    LocalRotation = Quaternion.Euler(  -8f, 0f,   3f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler( -18f, 0f,   0f), BlendSeconds = 0.45f },
        },

        ["over_shoulder"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,       LocalRotation = Quaternion.Euler(0f, -30f, 8f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(0f, -15f, -3f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(0f, -10f, -2f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.Head,       LocalRotation = Quaternion.Euler(0f, -35f,  5f), BlendSeconds = 0.45f },
        },

        ["hip_tilt"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,       LocalRotation = Quaternion.Euler(0f, 0f, 22f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(0f, 0f, -10f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(0f, 0f,  -5f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Head,       LocalRotation = Quaternion.Euler(0f, 5f,  -8f), BlendSeconds = 0.40f },
        },

        ["body_wave"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,       LocalRotation = Quaternion.Euler(8f,  0f, 10f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(-5f, 0f, -5f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(-10f, 0f,  3f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Head,       LocalRotation = Quaternion.Euler( -8f, 0f, -3f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-40f, 0f, -25f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-50f, 0f,  30f), BlendSeconds = 0.45f },
        },

        ["chest_forward"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,       LocalRotation = Quaternion.Euler(8f,  0f, 0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(-15f, 0f, 0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(-18f, 0f, 0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Head,       LocalRotation = Quaternion.Euler(-10f, 0f, 0f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-10f, 0f, -30f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-10f, 0f,  30f), BlendSeconds = 0.50f },
        },

        ["cat_stretch"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,          LocalRotation = Quaternion.Euler(12f, 0f, 0f), BlendSeconds = 0.70f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(20f, 0f, 0f), BlendSeconds = 0.70f },
            new BonePose { Bone = HumanBodyBones.UpperChest,    LocalRotation = Quaternion.Euler(15f, 0f, 0f), BlendSeconds = 0.70f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-20f, 0f, 0f), BlendSeconds = 0.65f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-130f, 0f, -15f), BlendSeconds = 0.65f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-130f, 0f,  15f), BlendSeconds = 0.65f },
            new BonePose { Bone = HumanBodyBones.LeftLowerArm,  LocalRotation = Quaternion.Euler(  10f, 0f,   0f), BlendSeconds = 0.65f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler(  10f, 0f,   0f), BlendSeconds = 0.65f },
        },

        ["strut"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,          LocalRotation = Quaternion.Euler(0f, 0f, -12f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(-10f, 0f, 5f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.UpperChest,    LocalRotation = Quaternion.Euler(-12f, 0f, 3f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-8f, -8f, 0f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-20f, 0f, 30f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-20f, 0f, -30f), BlendSeconds = 0.45f },
        },

        ["sensual_tilt"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,          LocalRotation = Quaternion.Euler(0f, 10f, 20f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(-8f, -5f, -10f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.UpperChest,    LocalRotation = Quaternion.Euler(-10f, -3f, -8f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-5f, 15f, -10f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-15f, 0f, 40f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 45f, 0f,  0f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-10f, 0f, -15f), BlendSeconds = 0.55f },
        },

        ["alluring_look"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Head,       LocalRotation = Quaternion.Euler(-8f, 15f, 8f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Neck,       LocalRotation = Quaternion.Euler(-5f, 8f,  4f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(-5f, 3f,  5f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(-8f, 2f,  3f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Hips,       LocalRotation = Quaternion.Euler(5f,  0f, 12f), BlendSeconds = 0.50f },
        },

        ["writhe"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,          LocalRotation = Quaternion.Euler(5f, 0f, 25f), BlendSeconds = 0.65f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(-10f, 0f, -12f), BlendSeconds = 0.65f },
            new BonePose { Bone = HumanBodyBones.UpperChest,    LocalRotation = Quaternion.Euler(-15f, 0f, -8f), BlendSeconds = 0.65f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-12f, 18f, 10f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-40f, 0f, -20f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.LeftLowerArm,  LocalRotation = Quaternion.Euler( 60f, 0f,   0f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-80f, 0f,  35f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 30f, 0f,   0f), BlendSeconds = 0.60f },
        },

        ["embrace_self"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-30f, 0f, 10f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-30f, 0f, -10f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.LeftLowerArm,  LocalRotation = Quaternion.Euler( 80f, 0f,  35f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 80f, 0f, -35f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler( 10f, 8f,   8f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(  5f, 0f,   0f), BlendSeconds = 0.50f },
        },

        ["sway"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,          LocalRotation = Quaternion.Euler(0f, 0f, 15f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(0f, 0f, -8f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.UpperChest,    LocalRotation = Quaternion.Euler(0f, 0f, -4f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-30f, 0f, -20f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-60f, 0f,  25f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 40f, 0f,   0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(-5f, 10f,  -8f), BlendSeconds = 0.45f },
        },

        ["hair_stroke"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-90f,  0f, 20f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 30f,  0f,  0f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.RightHand,     LocalRotation = Quaternion.Euler(  0f,-20f,  0f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(  5f, 10f, -5f), BlendSeconds = 0.35f },
        },

        ["beckoning"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-50f,  0f, 20f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler( 60f,  0f,  0f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.RightHand,     LocalRotation = Quaternion.Euler(-40f,  0f,  0f), BlendSeconds = 0.30f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(  5f,  8f,  5f), BlendSeconds = 0.30f },
        },

        ["naked_lounge"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,          LocalRotation = Quaternion.Euler(-15f, 5f,  8f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(-20f, 0f, -5f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.LeftUpperLeg,  LocalRotation = Quaternion.Euler( 60f, 0f,-10f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.RightUpperLeg, LocalRotation = Quaternion.Euler( 40f,20f,  5f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.LeftLowerLeg,  LocalRotation = Quaternion.Euler(-25f, 0f,  0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.RightLowerLeg, LocalRotation = Quaternion.Euler(-15f, 0f,  0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-30f, 0f,-20f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-40f, 0f, 15f), BlendSeconds = 0.50f },
        },

        ["slow_turn"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,   LocalRotation = Quaternion.Euler(0f,  8f, 0f), BlendSeconds = 0.60f },
            new BonePose { Bone = HumanBodyBones.Spine,  LocalRotation = Quaternion.Euler(0f, 15f, 0f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.Chest,  LocalRotation = Quaternion.Euler(0f, 10f, 0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Head,   LocalRotation = Quaternion.Euler(0f,-20f, 5f), BlendSeconds = 0.40f },
        },

        ["over_shoulder"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,   LocalRotation = Quaternion.Euler(0f, 10f, 0f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Spine,  LocalRotation = Quaternion.Euler(0f, 30f, 0f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Chest,  LocalRotation = Quaternion.Euler(0f, 15f, 0f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Head,   LocalRotation = Quaternion.Euler(8f,-30f, 0f), BlendSeconds = 0.35f },
        },

        ["blow_kiss"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-30f, 0f,-35f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler(-20f, 0f,  0f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(  5f,10f,  8f), BlendSeconds = 0.40f },
            new BonePose { Bone = HumanBodyBones.Neck,          LocalRotation = Quaternion.Euler(  2f, 4f,  3f), BlendSeconds = 0.40f },
        },

        ["show_back"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Hips,  LocalRotation = Quaternion.Euler(0f, 170f, 0f), BlendSeconds = 0.65f },
            new BonePose { Bone = HumanBodyBones.Head,  LocalRotation = Quaternion.Euler(-5f,  0f, 0f), BlendSeconds = 0.50f },
        },

        ["snuggle_lean"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Spine,      LocalRotation = Quaternion.Euler(-5f, 15f,  8f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.UpperChest, LocalRotation = Quaternion.Euler(-3f, 10f,  5f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.Head,       LocalRotation = Quaternion.Euler(10f, 20f,  5f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Neck,       LocalRotation = Quaternion.Euler( 5f, 10f,  3f), BlendSeconds = 0.50f },
        },

        ["head_scratch"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-80f, 0f, 40f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler(-30f,20f,  0f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(  5f,10f,  5f), BlendSeconds = 0.40f },
        },

        ["write_in_air"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-45f,  0f,-15f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.RightLowerArm, LocalRotation = Quaternion.Euler(-40f,-15f,  0f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler( -5f, 15f,  0f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(  5f,  5f,  0f), BlendSeconds = 0.50f },
        },

        ["remove_hoodie"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-60f, 0f, 60f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-60f, 0f,-60f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.UpperChest,    LocalRotation = Quaternion.Euler( 10f, 0f,  0f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler( -5f, 0f,  0f), BlendSeconds = 0.50f },
        },

        ["run_away"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler(-15f, 15f, 0f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler( 25f,  0f,20f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-25f,  0f,-20f), BlendSeconds = 0.35f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler( -5f, 30f, 0f), BlendSeconds = 0.35f },
        },

        ["cartwheel"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-160f, 0f,-20f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-160f, 0f, 20f), BlendSeconds = 0.45f },
            new BonePose { Bone = HumanBodyBones.Hips,          LocalRotation = Quaternion.Euler(   0f,20f, 15f), BlendSeconds = 0.50f },
        },

        ["handstand"] = new[]
        {
            new BonePose { Bone = HumanBodyBones.LeftUpperArm,  LocalRotation = Quaternion.Euler(-160f, 0f,-10f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.RightUpperArm, LocalRotation = Quaternion.Euler(-160f, 0f, 10f), BlendSeconds = 0.50f },
            new BonePose { Bone = HumanBodyBones.Spine,         LocalRotation = Quaternion.Euler( -20f, 0f,  0f), BlendSeconds = 0.55f },
            new BonePose { Bone = HumanBodyBones.Head,          LocalRotation = Quaternion.Euler(  30f, 0f,  0f), BlendSeconds = 0.50f },
        },
    };
}
