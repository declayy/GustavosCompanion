using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Procedural pose library for DAZ Genesis 9 characters.
/// Each pose is defined as a set of (humanoid bone, local rotation) offsets
/// from the T-pose. Applied via HumanPoseHandler for proper IK compatibility.
///
/// Poses are blended smoothly over time by DazIdleAnimator.
/// All rotations in Euler degrees, applied relative to the bone's rest pose.
/// </summary>
public static class DazPoseLibrary
{
    // ── Pose definition ───────────────────────────────────────────────────────

    public readonly struct BonePose
    {
        public readonly HumanBodyBones Bone;
        public readonly Vector3        EulerOffset; // degrees, relative to rest pose
        public readonly float          Weight;      // 0-1, blend weight

        public BonePose(HumanBodyBones bone, Vector3 euler, float weight = 1f)
        { Bone = bone; EulerOffset = euler; Weight = weight; }
    }

    // ── Pose library ──────────────────────────────────────────────────────────

    public static readonly Dictionary<string, BonePose[]> Poses = new(System.StringComparer.OrdinalIgnoreCase)
    {
        ["idle"] = Array.Empty<BonePose>(),

        ["cool"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(0, 0, -15)),
            new(HumanBodyBones.RightUpperArm, new Vector3(0, 0,  15)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(0, 0, -5)),
            new(HumanBodyBones.RightLowerArm, new Vector3(0, 0,  5)),
        ],

        ["wave"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-80, 0, 40)),
            new(HumanBodyBones.RightLowerArm, new Vector3(45, 0, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(0, 20, 0)),
        ],

        ["think"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-30, 0,  20)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 90, 0,  0)),
            new(HumanBodyBones.RightHand,     new Vector3(  0,30,  0)),
            new(HumanBodyBones.Head,          new Vector3(  8, 8,  0)),
        ],

        ["nod"] =
        [
            new(HumanBodyBones.Head,  new Vector3(15, 0, 0)),
            new(HumanBodyBones.Neck,  new Vector3( 5, 0, 0)),
        ],

        ["shake_head"] =
        [
            new(HumanBodyBones.Head,  new Vector3(0, 25, 0)),
            new(HumanBodyBones.Neck,  new Vector3(0, 10, 0)),
        ],

        ["shake"] =
        [
            new(HumanBodyBones.Head,  new Vector3(0, 25, 0)),
            new(HumanBodyBones.Neck,  new Vector3(0, 10, 0)),
        ],

        ["shrug"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-20, 0, -30)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-20, 0,  30)),
            new(HumanBodyBones.LeftShoulder,  new Vector3(  0, 0, -15)),
            new(HumanBodyBones.RightShoulder, new Vector3(  0, 0,  15)),
        ],

        ["arms_crossed"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-20, -30, -30)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-20,  30,  30)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(100, 10, 0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(100,-10, 0)),
        ],

        ["bow"] =
        [
            new(HumanBodyBones.Spine,        new Vector3(30, 0, 0)),
            new(HumanBodyBones.Chest,        new Vector3(10, 0, 0)),
            new(HumanBodyBones.UpperChest,   new Vector3( 5, 0, 0)),
            new(HumanBodyBones.LeftUpperArm, new Vector3( 0, 0,-10)),
            new(HumanBodyBones.RightUpperArm,new Vector3( 0, 0, 10)),
        ],

        ["stretch"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-160, 0, -20)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-160, 0,  20)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(15, 0, 0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(15, 0, 0)),
            new(HumanBodyBones.Spine,         new Vector3(-10, 0, 0)),
        ],

        ["clap"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-60, 0, -10)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-60, 0,  10)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(90, 0, 0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(90, 0, 0)),
        ],

        ["hip_sway"] =
        [
            new(HumanBodyBones.Hips,  new Vector3(0, 0, 8)),
            new(HumanBodyBones.Spine, new Vector3(0, 0,-5)),
        ],

        ["seductive_lean"] =
        [
            new(HumanBodyBones.Hips,         new Vector3(0, 5, 12)),
            new(HumanBodyBones.Spine,        new Vector3(-5, 0,-8)),
            new(HumanBodyBones.Chest,        new Vector3(-3, 0,-5)),
            new(HumanBodyBones.RightUpperArm,new Vector3(-20, 0, 20)),
            new(HumanBodyBones.RightLowerArm,new Vector3(30, 0, 0)),
        ],

        ["lounging"] =
        [
            new(HumanBodyBones.Hips,          new Vector3(-20, 0, 0)),
            new(HumanBodyBones.Spine,         new Vector3(-15, 0, 0)),
            new(HumanBodyBones.LeftUpperLeg,  new Vector3(80, 0, 0)),
            new(HumanBodyBones.RightUpperLeg, new Vector3(60, 15, 0)),
            new(HumanBodyBones.LeftLowerLeg,  new Vector3(-40, 0, 0)),
            new(HumanBodyBones.RightLowerLeg, new Vector3(-30, 0, 0)),
        ],

        ["embrace_self"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-20, -20, -40)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-20,  20,  40)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(90, -20, 0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(90,  20, 0)),
            new(HumanBodyBones.LeftHand,      new Vector3(0, 0,  20)),
            new(HumanBodyBones.RightHand,     new Vector3(0, 0, -20)),
        ],

        ["point_right"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-20, -70, 20)),
            new(HumanBodyBones.RightLowerArm, new Vector3(0, -20, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(0, -20, 0)),
        ],

        ["point_up"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-160, 0, 15)),
            new(HumanBodyBones.RightLowerArm, new Vector3(0, 0, 0)),
        ],

        ["cover_mouth"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-60, 0, 20)),
            new(HumanBodyBones.RightLowerArm, new Vector3(60, 0, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(0, 0, -30)),
        ],

        ["hair_touch"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-100, 0, -15)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(20, 0, 0)),
            new(HumanBodyBones.LeftHand,      new Vector3(0,-20, 0)),
            new(HumanBodyBones.Head,          new Vector3(5, -5, 0)),
        ],

        // ── Sensual / intimate ─────────────────────────────────────────────────

        ["back_arch"] =
        [
            new(HumanBodyBones.Spine,        new Vector3(-20, 0, 0)),
            new(HumanBodyBones.Chest,        new Vector3(-15, 0, 0)),
            new(HumanBodyBones.UpperChest,   new Vector3(-10, 0, 0)),
            new(HumanBodyBones.Hips,         new Vector3( 10, 0, 0)),
        ],

        ["beckoning"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-50, 0, 20)),
            new(HumanBodyBones.RightLowerArm, new Vector3(60, 0, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(-40, 0, 0)),
            new(HumanBodyBones.Head,          new Vector3(5, 8, 5)),
        ],

        ["lie_down"] =
        [
            new(HumanBodyBones.Hips,          new Vector3(-80, 0, 0)),
            new(HumanBodyBones.Spine,         new Vector3(-15, 0, 0)),
            new(HumanBodyBones.LeftUpperLeg,  new Vector3(80, 0, -10)),
            new(HumanBodyBones.RightUpperLeg, new Vector3(80, 0,  10)),
            new(HumanBodyBones.LeftLowerLeg,  new Vector3(-30, 0, 0)),
            new(HumanBodyBones.RightLowerLeg, new Vector3(-30, 0, 0)),
        ],

        ["alluring_look"] =
        [
            new(HumanBodyBones.Spine,        new Vector3(-5, 0, 5)),
            new(HumanBodyBones.Chest,        new Vector3(-5, 0, 3)),
            new(HumanBodyBones.Head,         new Vector3( 5,-15, 5)),
            new(HumanBodyBones.Hips,         new Vector3( 0, 0, 8)),
        ],

        ["over_shoulder"] =
        [
            new(HumanBodyBones.Spine,     new Vector3( 0, 30, 0)),
            new(HumanBodyBones.Chest,     new Vector3( 0, 15, 0)),
            new(HumanBodyBones.Head,      new Vector3( 8,-30, 0)),
            new(HumanBodyBones.Hips,      new Vector3( 0, 10, 0)),
        ],

        ["bend_forward"] =
        [
            new(HumanBodyBones.Hips,          new Vector3(25, 0, 0)),
            new(HumanBodyBones.Spine,         new Vector3(30, 0, 0)),
            new(HumanBodyBones.Chest,         new Vector3(15, 0, 0)),
            new(HumanBodyBones.Head,          new Vector3(-20, 0, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(20, 0, -10)),
            new(HumanBodyBones.RightUpperArm, new Vector3(20, 0,  10)),
        ],

        ["spread_legs"] =
        [
            new(HumanBodyBones.LeftUpperLeg,  new Vector3(0, 0, -40)),
            new(HumanBodyBones.RightUpperLeg, new Vector3(0, 0,  40)),
            new(HumanBodyBones.Hips,          new Vector3(0, 0,   5)),
        ],

        ["self_touch"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-30,-15,-30)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(50, 0, 0)),
            new(HumanBodyBones.LeftHand,      new Vector3(0, 0,-20)),
            new(HumanBodyBones.Head,          new Vector3(5,-10, 5)),
            new(HumanBodyBones.Spine,         new Vector3(-5, 0, 0)),
        ],

        ["erotic_pose"] =
        [
            new(HumanBodyBones.Hips,          new Vector3(-5, 5, 12)),
            new(HumanBodyBones.Spine,         new Vector3(-8, 0,-10)),
            new(HumanBodyBones.Chest,         new Vector3(-5, 0,-6)),
            new(HumanBodyBones.UpperChest,    new Vector3(-3, 0,-4)),
            new(HumanBodyBones.Head,          new Vector3( 5,-12, 5)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-30, 0,-20)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-20, 0, 25)),
            new(HumanBodyBones.RightLowerArm, new Vector3(30, 0, 0)),
        ],

        ["naked_lounge"] =
        [
            new(HumanBodyBones.Hips,          new Vector3(-15, 5, 8)),
            new(HumanBodyBones.Spine,         new Vector3(-20, 0,-5)),
            new(HumanBodyBones.LeftUpperLeg,  new Vector3(60, 0,-10)),
            new(HumanBodyBones.RightUpperLeg, new Vector3(40, 20,  5)),
            new(HumanBodyBones.LeftLowerLeg,  new Vector3(-25, 0, 0)),
            new(HumanBodyBones.RightLowerLeg, new Vector3(-15, 0, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-30, 0,-20)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-40, 0, 15)),
        ],

        ["hip_tilt"] =
        [
            new(HumanBodyBones.Hips,  new Vector3( 0, 10, 15)),
            new(HumanBodyBones.Spine, new Vector3( 0,-5,-10)),
        ],

        ["sensual_tilt"] =
        [
            new(HumanBodyBones.Hips,      new Vector3( 0, 8, 12)),
            new(HumanBodyBones.Spine,     new Vector3(-5,-4,-8)),
            new(HumanBodyBones.Chest,     new Vector3(-3, 0,-5)),
            new(HumanBodyBones.Head,      new Vector3( 5,-15, 8)),
        ],

        ["chest_forward"] =
        [
            new(HumanBodyBones.Spine,      new Vector3(-10, 0, 0)),
            new(HumanBodyBones.Chest,      new Vector3(-12, 0, 0)),
            new(HumanBodyBones.UpperChest, new Vector3( -8, 0, 0)),
            new(HumanBodyBones.Hips,       new Vector3(  8, 0, 0)),
        ],

        ["writhe"] =
        [
            new(HumanBodyBones.Hips,          new Vector3(-8, 10,-5)),
            new(HumanBodyBones.Spine,         new Vector3( 5,-8, 8)),
            new(HumanBodyBones.Chest,         new Vector3(-3, 5,-5)),
            new(HumanBodyBones.Head,          new Vector3( 5,-10, 5)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-20, 0,-15)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-15, 0, 20)),
        ],

        ["undress"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-40, 0,-20)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(70, 0, 0)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-50, 20, 15)),
            new(HumanBodyBones.RightLowerArm, new Vector3(80, 0, 0)),
            new(HumanBodyBones.Head,          new Vector3( 5, 0, 5)),
        ],

        ["drop_clothing"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-60, 0,-30)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(40, 0, 0)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-70, 0, 30)),
            new(HumanBodyBones.RightLowerArm, new Vector3(40, 0, 0)),
            new(HumanBodyBones.Spine,         new Vector3(-8, 0, 0)),
        ],

        ["unbutton"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-30, 0,-15)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(80, 0, 0)),
            new(HumanBodyBones.LeftHand,      new Vector3(0, 20, 0)),
            new(HumanBodyBones.Head,          new Vector3(10, 0, 5)),
        ],

        ["play_clothing"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-20, 0,-15)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(60, 0, 0)),
            new(HumanBodyBones.LeftHand,      new Vector3(0, 30, 0)),
            new(HumanBodyBones.Spine,         new Vector3(-5, 5, 5)),
            new(HumanBodyBones.Head,          new Vector3(5,-10, 5)),
        ],

        // ── Expressive / character ─────────────────────────────────────────────

        ["victory"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-80, 0, 20)),
            new(HumanBodyBones.RightLowerArm, new Vector3(30, 0, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(0,-10, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-10, 0,-10)),
            new(HumanBodyBones.Head,          new Vector3(-5, 5, 0)),
        ],

        ["air_kiss"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-70, 0, 20)),
            new(HumanBodyBones.RightLowerArm, new Vector3(40, 0, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(0, 0,-15)),
            new(HumanBodyBones.Head,          new Vector3( 5, 5, -5)),
        ],

        ["heart_hands"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-60, 0,-15)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-60, 0, 15)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(80, 20, 0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(80,-20, 0)),
            new(HumanBodyBones.Head,          new Vector3(-5, 0, 0)),
        ],

        ["idol_pose"] =
        [
            new(HumanBodyBones.Spine,         new Vector3(-5, 5, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-50, 0,-15)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-90, 0, 20)),
            new(HumanBodyBones.RightLowerArm, new Vector3(30, 0, 0)),
            new(HumanBodyBones.Head,          new Vector3( 5, -5, 5)),
            new(HumanBodyBones.Hips,          new Vector3( 0, 0, 8)),
        ],

        ["flex"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-90, 0,-20)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-90, 0, 20)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(90,-20, 0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(90, 20, 0)),
            new(HumanBodyBones.Chest,         new Vector3(-8, 0, 0)),
        ],

        ["dramatic_pose"] =
        [
            new(HumanBodyBones.Spine,         new Vector3(-10, 5, 0)),
            new(HumanBodyBones.Chest,         new Vector3( -5, 3, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-120, 0,-15)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(20, 0, 0)),
            new(HumanBodyBones.RightUpperArm, new Vector3( -30, 0, 20)),
            new(HumanBodyBones.RightLowerArm, new Vector3(30, 0, 0)),
            new(HumanBodyBones.Head,          new Vector3(-10,-10, 0)),
        ],

        ["arrogant"] =
        [
            new(HumanBodyBones.Spine,         new Vector3(-10, 0, 0)),
            new(HumanBodyBones.Chest,         new Vector3( -8, 0, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-10, 0,-30)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-10, 0, 30)),
            new(HumanBodyBones.Head,          new Vector3(-15, 0, 0)),
        ],

        ["jazz_hands"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-90, 0,-30)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-90, 0, 30)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(15,-20, 0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(15, 20, 0)),
            new(HumanBodyBones.LeftHand,      new Vector3(0, 0, 30)),
            new(HumanBodyBones.RightHand,     new Vector3(0, 0,-30)),
        ],

        ["excited"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-60, 0,-15)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-60, 0, 15)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(60, 0, 0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(60, 0, 0)),
            new(HumanBodyBones.Spine,         new Vector3(-10, 0, 0)),
            new(HumanBodyBones.Head,          new Vector3(-5, 0, 0)),
        ],

        ["angry"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-15, 0,-30)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-15, 0, 30)),
            new(HumanBodyBones.Spine,         new Vector3(10, 0, 0)),
            new(HumanBodyBones.Chest,         new Vector3( 8, 0, 0)),
            new(HumanBodyBones.Head,          new Vector3(8, 0, 0)),
        ],

        ["shy"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-20,-10,-20)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-20, 10, 20)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(50, 0, 0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(50, 0, 0)),
            new(HumanBodyBones.Head,          new Vector3(10, 0, 8)),
            new(HumanBodyBones.Spine,         new Vector3( 5, 0, 0)),
        ],

        ["tilt_head"] =
        [
            new(HumanBodyBones.Head,  new Vector3(0, 0, 20)),
            new(HumanBodyBones.Neck,  new Vector3(0, 0, 10)),
        ],

        ["look_away"] =
        [
            new(HumanBodyBones.Head,   new Vector3(0, 35, 0)),
            new(HumanBodyBones.Neck,   new Vector3(0, 15, 0)),
            new(HumanBodyBones.Spine,  new Vector3(0,  5, 0)),
        ],

        ["salute"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-80, 0, 10)),
            new(HumanBodyBones.RightLowerArm, new Vector3(80, 0, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(0, 0,-15)),
            new(HumanBodyBones.Head,          new Vector3(-5,-5, 0)),
        ],

        ["thumbs_up"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-30, 0, 15)),
            new(HumanBodyBones.RightLowerArm, new Vector3(50, 0, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(0, 0, 30)),
        ],

        ["facepalm"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-60, 0, 10)),
            new(HumanBodyBones.RightLowerArm, new Vector3(60, 0, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(-15, 0,-20)),
            new(HumanBodyBones.Head,          new Vector3(15, 0, 0)),
        ],

        ["point"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-30,-60, 20)),
            new(HumanBodyBones.RightLowerArm, new Vector3(10,-15, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(0,-10, 0)),
        ],

        ["peek"] =
        [
            new(HumanBodyBones.Spine,    new Vector3(5, 20, 0)),
            new(HumanBodyBones.Head,     new Vector3(0,-15, 8)),
            new(HumanBodyBones.Chest,    new Vector3(3, 10, 0)),
        ],

        ["finger_guns"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-20,-50, 15)),
            new(HumanBodyBones.RightLowerArm, new Vector3(20,-10, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(0,-15, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-10, 0,-10)),
            new(HumanBodyBones.Head,          new Vector3(-5,-5, 5)),
        ],

        ["dance"] =
        [
            new(HumanBodyBones.Hips,          new Vector3(0, 15, 10)),
            new(HumanBodyBones.Spine,         new Vector3(-5,-10,-8)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-70, 0,-20)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-40, 0, 25)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(40, 0, 0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(60, 0, 0)),
        ],

        ["lean_forward"] =
        [
            new(HumanBodyBones.Spine,         new Vector3(20, 0, 0)),
            new(HumanBodyBones.Chest,         new Vector3(10, 0, 0)),
            new(HumanBodyBones.Head,          new Vector3(-15, 0, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(10, 0,-10)),
            new(HumanBodyBones.RightUpperArm, new Vector3(10, 0, 10)),
        ],

        ["sway"] =
        [
            new(HumanBodyBones.Hips,   new Vector3(0, 0, 10)),
            new(HumanBodyBones.Spine,  new Vector3(0, 0,-7)),
            new(HumanBodyBones.Chest,  new Vector3(0, 0,-4)),
        ],

        ["cat_stretch"] =
        [
            new(HumanBodyBones.Spine,      new Vector3(-25, 0, 0)),
            new(HumanBodyBones.Chest,      new Vector3(-15, 0, 0)),
            new(HumanBodyBones.UpperChest, new Vector3(-10, 0, 0)),
            new(HumanBodyBones.Head,       new Vector3( 20, 0, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-160, 0,-15)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-160, 0, 15)),
        ],

        ["strut"] =
        [
            new(HumanBodyBones.Hips,          new Vector3( 0, 5, 5)),
            new(HumanBodyBones.Spine,         new Vector3(-5,-3, -3)),
            new(HumanBodyBones.Chest,         new Vector3(-3, 0, -2)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-10, 0,-15)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-10, 0, 15)),
            new(HumanBodyBones.Head,          new Vector3(-5, 0, 0)),
        ],

        ["stretch_back"] =
        [
            new(HumanBodyBones.Spine,         new Vector3(-25, 0, 0)),
            new(HumanBodyBones.Chest,         new Vector3(-15, 0, 0)),
            new(HumanBodyBones.UpperChest,    new Vector3(-10, 0, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-140, 0,-15)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-140, 0, 15)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(10, 0, 0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(10, 0, 0)),
        ],

        ["hair_stroke"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-90, 0, 20)),
            new(HumanBodyBones.RightLowerArm, new Vector3(30, 0, 0)),
            new(HumanBodyBones.RightHand,     new Vector3(0,-20, 0)),
            new(HumanBodyBones.Head,          new Vector3(5, 10, -5)),
        ],

        ["provocative_pose"] =
        [
            new(HumanBodyBones.Hips,          new Vector3(-5, 8, 15)),
            new(HumanBodyBones.Spine,         new Vector3(-8, 0,-12)),
            new(HumanBodyBones.Chest,         new Vector3(-5, 0, -8)),
            new(HumanBodyBones.UpperChest,    new Vector3(-3, 0, -5)),
            new(HumanBodyBones.Head,          new Vector3( 5,-20, 8)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-20, 0,-20)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-40, 0, 25)),
        ],

        ["slow_turn"] =
        [
            new(HumanBodyBones.Spine,    new Vector3(0, 15, 0)),
            new(HumanBodyBones.Chest,    new Vector3(0, 10, 0)),
            new(HumanBodyBones.Head,     new Vector3(0,-20, 5)),
            new(HumanBodyBones.Hips,     new Vector3(0,  8, 0)),
        ],

        ["spin"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-30, 0,-15)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-30, 0, 15)),
            new(HumanBodyBones.Hips,          new Vector3(0, 45, 0)),
            new(HumanBodyBones.Spine,         new Vector3(0,-20, 0)),
        ],

        ["body_wave"] =
        [
            new(HumanBodyBones.Hips,   new Vector3(5,  0, 8)),
            new(HumanBodyBones.Spine,  new Vector3(-8, 0,-5)),
            new(HumanBodyBones.Chest,  new Vector3(5,  0, 3)),
            new(HumanBodyBones.Neck,   new Vector3(-3, 0,-2)),
        ],

        ["wink"] =
        [
            new(HumanBodyBones.Head,  new Vector3(5, -5, 8)),
            new(HumanBodyBones.Neck,  new Vector3(2, -2, 3)),
        ],

        ["lip_bite"] =
        [
            new(HumanBodyBones.Head,   new Vector3(8, -8, 5)),
            new(HumanBodyBones.Neck,   new Vector3(3, -3, 2)),
            new(HumanBodyBones.Spine,  new Vector3(-5, 0, 0)),
        ],

        ["lip_lick"] =
        [
            new(HumanBodyBones.Head,   new Vector3(5, 5, 3)),
            new(HumanBodyBones.Neck,   new Vector3(2, 2, 1)),
        ],

        ["blow_kiss"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-30, 0, -35)),
            new(HumanBodyBones.RightLowerArm, new Vector3(-20, 0,   0)),
            new(HumanBodyBones.Head,          new Vector3( 5, 10,  8)),
            new(HumanBodyBones.Neck,          new Vector3( 2,  4,  3)),
        ],

        ["head_down"] =
        [
            new(HumanBodyBones.Head,  new Vector3(25,  0, 0)),
            new(HumanBodyBones.Neck,  new Vector3(15,  0, 0)),
            new(HumanBodyBones.Spine, new Vector3( 8,  0, 0)),
        ],

        ["show_back"] =
        [
            new(HumanBodyBones.Hips,       new Vector3(0, 180, 0)),
            new(HumanBodyBones.Head,       new Vector3(-5,  0, 0)),
        ],

        ["reach_up"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-150,  0, -20)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-150,  0,  20)),
            new(HumanBodyBones.Spine,         new Vector3( -10,  0,  0)),
            new(HumanBodyBones.UpperChest,    new Vector3(  -8,  0,  0)),
        ],

        ["sleep"] =
        [
            new(HumanBodyBones.Head,       new Vector3(15,  10,  15)),
            new(HumanBodyBones.Neck,       new Vector3( 8,   5,   8)),
            new(HumanBodyBones.Spine,      new Vector3( 5,   0,   5)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(15, 0, 30)),
            new(HumanBodyBones.RightUpperArm, new Vector3(15, 0,-30)),
        ],

        ["snuggle_lean"] =
        [
            new(HumanBodyBones.Spine,     new Vector3(-5, 15, 8)),
            new(HumanBodyBones.UpperChest,new Vector3(-3, 10, 5)),
            new(HumanBodyBones.Head,      new Vector3(10, 20, 5)),
            new(HumanBodyBones.Neck,      new Vector3( 5, 10, 3)),
        ],

        ["head_scratch"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-80, 0, 40)),
            new(HumanBodyBones.RightLowerArm, new Vector3(-30, 20, 0)),
            new(HumanBodyBones.Head,          new Vector3( 5, 10, 5)),
        ],

        ["write_in_air"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-45,  0, -15)),
            new(HumanBodyBones.RightLowerArm, new Vector3(-40, -15, 0)),
            new(HumanBodyBones.Head,          new Vector3( -5,  15, 0)),
            new(HumanBodyBones.Spine,         new Vector3(  5,   5, 0)),
        ],

        ["remove_hoodie"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-60, 0,  60)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-60, 0, -60)),
            new(HumanBodyBones.UpperChest,    new Vector3( 10, 0,   0)),
            new(HumanBodyBones.Head,          new Vector3( -5, 0,   0)),
        ],

        ["runway"] =
        [
            new(HumanBodyBones.Hips,          new Vector3( 0,  0, 8)),
            new(HumanBodyBones.Spine,         new Vector3(-5,  0,-3)),
            new(HumanBodyBones.UpperChest,    new Vector3(-3,  0, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3( 0, 20, 25)),
            new(HumanBodyBones.RightUpperArm, new Vector3( 0,-20,-25)),
            new(HumanBodyBones.Head,          new Vector3(-3, 10, 0)),
        ],

        ["jump"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-60,  0, -30)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-60,  0,  30)),
            new(HumanBodyBones.Spine,         new Vector3(-10,  0,   0)),
            new(HumanBodyBones.UpperChest,    new Vector3( -8,  0,   0)),
        ],

        ["run_away"] =
        [
            new(HumanBodyBones.Spine,         new Vector3(-15, 15, 0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3( 25,  0, 20)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-25,  0,-20)),
            new(HumanBodyBones.Head,          new Vector3( -5, 30, 0)),
        ],

        // cartwheel/handstand are too dynamic for static bone offsets — map to stretch
        ["cartwheel"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-160, 0, -20)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-160, 0,  20)),
            new(HumanBodyBones.Hips,          new Vector3(  0, 20,  15)),
        ],

        ["handstand"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-160, 0, -10)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-160, 0,  10)),
            new(HumanBodyBones.Spine,         new Vector3( -20, 0,   0)),
            new(HumanBodyBones.Head,          new Vector3(  30, 0,   0)),
        ],

        ["hands_on_hips"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(0,   0, -35)),
            new(HumanBodyBones.RightUpperArm, new Vector3(0,   0,  35)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(75,  0, -10)),
            new(HumanBodyBones.RightLowerArm, new Vector3(75,  0,  10)),
            new(HumanBodyBones.LeftHand,      new Vector3(0,  25,   0)),
            new(HumanBodyBones.RightHand,     new Vector3(0, -25,   0)),
            new(HumanBodyBones.Hips,          new Vector3(0,   0,   3)),
        ],

        // ── Poses added to match CompanionToolService schema ──────────────────

        ["peace_sign"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-75, 0, 30)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 30, 0,  0)),
            new(HumanBodyBones.RightHand,     new Vector3(  0, 0,-10)),
        ],

        ["hip_pop"] =
        [
            new(HumanBodyBones.Hips,          new Vector3(  5, 0, 15)),
            new(HumanBodyBones.Spine,         new Vector3( -3, 0, -8)),
            new(HumanBodyBones.LeftUpperLeg,  new Vector3(  0, 0, -5)),
            new(HumanBodyBones.RightUpperLeg, new Vector3(  0, 0,  5)),
        ],

        ["sprawl"] =
        [
            new(HumanBodyBones.Spine,         new Vector3(-25,  0,  0)),
            new(HumanBodyBones.UpperChest,    new Vector3(-10,  0,  0)),
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-15,  0,-55)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-15,  0, 55)),
            new(HumanBodyBones.LeftUpperLeg,  new Vector3( 20,  0,-15)),
            new(HumanBodyBones.RightUpperLeg, new Vector3( 20,  0, 15)),
        ],

        ["kneel"] =
        [
            new(HumanBodyBones.Hips,          new Vector3(  0, 0,  0)),
            new(HumanBodyBones.LeftUpperLeg,  new Vector3( 90, 0,  0)),
            new(HumanBodyBones.RightUpperLeg, new Vector3( 90, 0,  0)),
            new(HumanBodyBones.LeftLowerLeg,  new Vector3(-90, 0,  0)),
            new(HumanBodyBones.RightLowerLeg, new Vector3(-90, 0,  0)),
            new(HumanBodyBones.Spine,         new Vector3(  5, 0,  0)),
        ],

        ["present_self"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-20,  0,-25)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-20,  0, 25)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3( 30,  0,  0)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 30,  0,  0)),
            new(HumanBodyBones.LeftHand,      new Vector3(  0, 30,  0)),
            new(HumanBodyBones.RightHand,     new Vector3(  0,-30,  0)),
            new(HumanBodyBones.Head,          new Vector3(  5,  0,  0)),
        ],

        ["hands_behind_back"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3( 5,  80,-10)),
            new(HumanBodyBones.RightUpperArm, new Vector3( 5, -80, 10)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3(50,   0,  0)),
            new(HumanBodyBones.RightLowerArm, new Vector3(50,   0,  0)),
            new(HumanBodyBones.Chest,         new Vector3(-5,   0,  0)),
        ],

        ["over_shoulder_glance"] =
        [
            new(HumanBodyBones.Head,   new Vector3( 0,-55, 0)),
            new(HumanBodyBones.Neck,   new Vector3( 0,-25, 0)),
            new(HumanBodyBones.Spine,  new Vector3( 0,-10, 0)),
            new(HumanBodyBones.Hips,   new Vector3( 0, -5, 0)),
        ],

        ["crossed_legs_sit"] =
        [
            new(HumanBodyBones.Spine,         new Vector3( -5,  0,  0)),
            new(HumanBodyBones.LeftUpperLeg,  new Vector3( 75,  0,-20)),
            new(HumanBodyBones.RightUpperLeg, new Vector3( 75,  0, 20)),
            new(HumanBodyBones.LeftLowerLeg,  new Vector3(-55,  0,  0)),
            new(HumanBodyBones.RightLowerLeg, new Vector3(-55,  0,  0)),
        ],

        ["pillow_hug"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-10,  0,-30)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-10,  0, 30)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3( 80,  0,  0)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 80,  0,  0)),
            new(HumanBodyBones.Head,          new Vector3( 10,  8,  0)),
            new(HumanBodyBones.Spine,         new Vector3( -5,  0,  0)),
        ],

        ["peek_behind"] =
        [
            new(HumanBodyBones.Head,   new Vector3( 0,-60, 5)),
            new(HumanBodyBones.Neck,   new Vector3( 0,-30, 0)),
            new(HumanBodyBones.Spine,  new Vector3( 0,-15, 0)),
        ],

        ["hair_flip"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-80,  0, 30)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 25,  0,  0)),
            new(HumanBodyBones.RightHand,     new Vector3(  0,-20,  0)),
            new(HumanBodyBones.Head,          new Vector3(  5, 15, -8)),
        ],

        ["touch_lips"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-60,  0, 20)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 80,  0,  0)),
            new(HumanBodyBones.RightHand,     new Vector3( -5,-10,  0)),
            new(HumanBodyBones.Head,          new Vector3(  5,  0,  0)),
        ],

        ["thinking_chin"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-40,  0, 20)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 70,  0,  0)),
            new(HumanBodyBones.RightHand,     new Vector3( 15,-10,  0)),
            new(HumanBodyBones.Head,          new Vector3( 10, 10,  0)),
        ],

        ["head_tilt"] =
        [
            new(HumanBodyBones.Head, new Vector3(0, 0, 18)),
            new(HumanBodyBones.Neck, new Vector3(0, 0,  8)),
        ],

        ["hands_up_surprised"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-80,  0,-30)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-80,  0, 30)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3( 30,  0,  0)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 30,  0,  0)),
            new(HumanBodyBones.Head,          new Vector3(  5,  0,  0)),
        ],

        ["hand_on_cheek"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-55, 0, 15)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 65, 0,  0)),
            new(HumanBodyBones.RightHand,     new Vector3( 10, 5,  0)),
            new(HumanBodyBones.Head,          new Vector3(  8, 8,  5)),
        ],

        ["prayer_hands"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-50,  0,-20)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-50,  0, 20)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3( 60,  0,  0)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 60,  0,  0)),
            new(HumanBodyBones.Head,          new Vector3( 10,  0,  0)),
        ],

        ["victory_pose"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-110, 0,-25)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-110, 0, 25)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3( 20,  0,  0)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 20,  0,  0)),
            new(HumanBodyBones.Head,          new Vector3(  -5, 0,  0)),
        ],

        ["air_guitar"] =
        [
            new(HumanBodyBones.LeftUpperArm,  new Vector3(-20,  0,-35)),
            new(HumanBodyBones.RightUpperArm, new Vector3(-55,  0, 20)),
            new(HumanBodyBones.LeftLowerArm,  new Vector3( 45,  0,  0)),
            new(HumanBodyBones.RightLowerArm, new Vector3( 75,  0,  0)),
            new(HumanBodyBones.Hips,          new Vector3(  0,  0, -8)),
            new(HumanBodyBones.Head,          new Vector3(  0,-15,  0)),
        ],

        ["disco_point"] =
        [
            new(HumanBodyBones.RightUpperArm, new Vector3(-110, 0, 30)),
            new(HumanBodyBones.RightLowerArm, new Vector3(  30, 0,  0)),
            new(HumanBodyBones.RightHand,     new Vector3(   0,-20, 0)),
            new(HumanBodyBones.Hips,          new Vector3(   0,  0,-5)),
            new(HumanBodyBones.Head,          new Vector3(   0, 20, 0)),
        ],
    };

    // ── Helpers ───────────────────────────────────────────────────────────────

    public static BonePose[]? GetPose(string name)
    {
        if (Poses.TryGetValue(name, out var p)) return p;
        return null;
    }

    public static string[] AllPoseNames => [.. Poses.Keys];

    // Hold times in seconds — how long the pose stays before fading back to idle
    static readonly Dictionary<string, float> HoldTimes = new(System.StringComparer.OrdinalIgnoreCase)
    {
        ["wave"]           = 2.5f,
        ["bow"]            = 1.5f,
        ["nod"]            = 1.2f,
        ["shake_head"]     = 1.5f,
        ["clap"]           = 3.0f,
        ["stretch"]        = 3.0f,
        ["think"]          = 4.0f,
        ["seductive_lean"] = 5.0f,
        ["embrace_self"]   = 3.5f,
        ["hair_touch"]     = 2.5f,
        ["cover_mouth"]    = 1.5f,
        ["point_right"]    = 2.0f,
        ["point_up"]       = 2.0f,
        ["lounging"]       = 6.0f,
        ["shrug"]          = 1.5f,
        ["arms_crossed"]   = 4.0f,
        ["hip_sway"]       = 4.0f,
        // ── Sensual / intimate
        ["back_arch"]      = 4.0f,
        ["beckoning"]      = 3.0f,
        ["lie_down"]       = 8.0f,
        ["alluring_look"]  = 4.0f,
        ["over_shoulder"]  = 3.0f,
        ["bend_forward"]   = 3.5f,
        ["spread_legs"]    = 5.0f,
        ["self_touch"]     = 4.0f,
        ["erotic_pose"]    = 6.0f,
        ["naked_lounge"]   = 8.0f,
        ["hip_tilt"]       = 3.0f,
        ["sensual_tilt"]   = 4.0f,
        ["chest_forward"]  = 3.5f,
        ["writhe"]         = 4.0f,
        ["undress"]        = 2.5f,
        ["drop_clothing"]  = 2.0f,
        ["unbutton"]       = 2.0f,
        ["play_clothing"]  = 3.0f,
        ["provocative_pose"]= 5.0f,
        // ── Expressive
        ["victory"]        = 2.0f,
        ["air_kiss"]       = 2.0f,
        ["heart_hands"]    = 3.0f,
        ["idol_pose"]      = 4.0f,
        ["flex"]           = 3.0f,
        ["dramatic_pose"]  = 3.5f,
        ["arrogant"]       = 4.0f,
        ["jazz_hands"]     = 2.0f,
        ["excited"]        = 2.5f,
        ["angry"]          = 3.0f,
        ["shy"]            = 3.5f,
        ["tilt_head"]      = 2.0f,
        ["look_away"]      = 3.0f,
        ["salute"]         = 2.0f,
        ["thumbs_up"]      = 2.0f,
        ["facepalm"]       = 2.0f,
        ["point"]          = 2.0f,
        ["peek"]           = 3.0f,
        ["finger_guns"]    = 2.0f,
        ["dance"]          = 4.0f,
        ["lean_forward"]   = 3.0f,
        ["sway"]           = 3.5f,
        ["cat_stretch"]    = 3.5f,
        ["strut"]          = 3.5f,
        ["stretch_back"]   = 3.0f,
        ["hair_stroke"]    = 2.5f,
        ["slow_turn"]      = 3.0f,
        ["spin"]           = 2.0f,
        ["body_wave"]      = 3.0f,
        ["wink"]           = 1.5f,
        ["lip_bite"]       = 2.5f,
        ["lip_lick"]       = 2.0f,
        ["blow_kiss"]      = 2.0f,
        ["head_down"]      = 2.0f,
        ["show_back"]      = 3.0f,
        ["reach_up"]       = 2.5f,
        ["sleep"]          = 5.0f,
        ["snuggle_lean"]   = 4.0f,
        ["head_scratch"]   = 1.5f,
        ["write_in_air"]   = 3.0f,
        ["hands_on_hips"]  = 3.5f,
        ["remove_hoodie"]  = 2.0f,
        ["runway"]         = 4.0f,
        ["jump"]           = 1.5f,
        ["run_away"]       = 2.0f,
        ["cartwheel"]      = 2.0f,
        ["handstand"]      = 3.0f,
    };

    public static float GetHold(string name) =>
        HoldTimes.TryGetValue(name, out var h) ? h : 1.5f;
}
