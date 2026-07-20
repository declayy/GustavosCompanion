using UnityEngine;

/// Idle animation for DAZ Genesis 9 characters — breathing, sway, blink.
/// Works with any standard Humanoid rig (Animator.GetBoneTransform).
/// Identical logic to IdleAnimator but operates on a standard Animator
/// instead of Vrm10Instance.
[DefaultExecutionOrder(5)]
public class DazIdleAnimator : MonoBehaviour
{
    Animator _animator;

    Transform _upperChest, _spine, _neck, _head, _leftArm, _rightArm, _hips;

    float _breathPhase;
    float _swayPhase;

    float      _gazeTimer   = 2f;
    Quaternion _gazeTarget  = Quaternion.identity;
    Quaternion _gazeCurrent = Quaternion.identity;

    // Forced gaze override (from [LOOK:] directive)
    float      _gazeOverrideRemaining = 0f;
    Quaternion _gazeOverrideTarget    = Quaternion.identity;

    int   _blinkPhase;
    float _blinkTimer;
    float _blinkT;

    public DazEmotionController Emotion { private get; set; }

    // Pose blending state
    DazPoseLibrary.BonePose[] _currentPoseFrames = [];
    DazPoseLibrary.BonePose[] _targetPoseFrames  = [];
    float _poseBlend;       // 0=current, 1=target
    float _poseBlendSpeed = 2f;
    float _poseHoldRemaining = 0f; // seconds left in hold; ≤0 means return to idle

    // Bone transform cache for pose application
    readonly System.Collections.Generic.Dictionary<HumanBodyBones, Transform> _boneCache = [];

    public void SetPose(string poseName)
    {
        var frames = DazPoseLibrary.GetPose(poseName);
        if (frames == null) return;
        _currentPoseFrames   = _targetPoseFrames;
        _targetPoseFrames    = frames;
        _poseBlend           = 0f;
        _poseHoldRemaining   = DazPoseLibrary.GetHold(poseName);
    }

    // Play inline bone pose from [MOTION:] natural-language interpreter
    public void PlayInlinePose(Newtonsoft.Json.Linq.JObject bones, float holdSeconds = 3.0f)
    {
        var frames = new System.Collections.Generic.List<DazPoseLibrary.BonePose>();
        foreach (var prop in bones)
        {
            if (prop.Value is not Newtonsoft.Json.Linq.JArray arr || arr.Count < 3) continue;
            float ex = arr[0] != null ? (float)arr[0] : 0f;
            float ey = arr[1] != null ? (float)arr[1] : 0f;
            float ez = arr[2] != null ? (float)arr[2] : 0f;
            float w  = arr.Count >= 4 && arr[3] != null ? Mathf.Clamp01((float)arr[3]) : 0.8f;
            if (System.Enum.TryParse<HumanBodyBones>(prop.Key, true, out var bone)
                && bone != HumanBodyBones.LastBone)
            {
                frames.Add(new DazPoseLibrary.BonePose(bone, new Vector3(ex, ey, ez), w));
            }
        }
        if (frames.Count == 0) return;
        _currentPoseFrames = _targetPoseFrames;
        _targetPoseFrames  = frames.ToArray();
        _poseBlend         = 0f;
        _poseHoldRemaining = holdSeconds;
    }

    /// Override the idle saccadic gaze for a set duration.
    /// direction: "camera", "down", "up", "left", "right", "away", "dreamy"
    public void SetGaze(string direction, float durationSeconds = 4f)
    {
        _gazeOverrideTarget = direction?.ToLowerInvariant() switch
        {
            "camera" or "at_camera"    => Quaternion.Euler(0f, 0f, 0f),
            "down"                     => Quaternion.Euler(15f, 0f, 0f),
            "up"                       => Quaternion.Euler(-12f, 0f, 0f),
            "left"  or "side_left"     => Quaternion.Euler(0f, -20f, 0f),
            "right" or "side_right"    => Quaternion.Euler(0f, 20f, 0f),
            "away"                     => Quaternion.Euler(5f, 30f, 0f),
            "dreamy"                   => Quaternion.Euler(-8f, -15f, 3f),
            _                          => Quaternion.identity,
        };
        _gazeOverrideRemaining = durationSeconds;
    }

    void Awake()
    {
        _blinkTimer = 3f + Random.value * 2f;
        _swayPhase  = Random.value * Mathf.PI * 2f;
    }

    public void SetCharacter(GameObject character)
    {
        _animator = character.GetComponent<Animator>();
        if (_animator == null) return;

        _upperChest = _animator.GetBoneTransform(HumanBodyBones.UpperChest);
        _spine      = _animator.GetBoneTransform(HumanBodyBones.Spine);
        _neck       = _animator.GetBoneTransform(HumanBodyBones.Neck);
        _head       = _animator.GetBoneTransform(HumanBodyBones.Head);
        _hips       = _animator.GetBoneTransform(HumanBodyBones.Hips);
        _leftArm    = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        _rightArm   = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);

        // Build full bone cache for pose system
        _boneCache.Clear();
        foreach (HumanBodyBones bone in System.Enum.GetValues(typeof(HumanBodyBones)))
        {
            if (bone == HumanBodyBones.LastBone) continue;
            var t = _animator.GetBoneTransform(bone);
            if (t != null) _boneCache[bone] = t;
        }
    }

    void LateUpdate()
    {
        if (_animator == null) return;

        float dt = Time.deltaTime;
        _breathPhase += dt * 0.9f;
        _swayPhase   += dt * 0.35f;

        float breathY  = Mathf.Sin(_breathPhase)        * 0.006f;
        float swayZ    = Mathf.Sin(_swayPhase)          * 0.018f;
        float swayY    = Mathf.Cos(_swayPhase * 0.8f)  * 0.012f;
        float hipSwayZ = Mathf.Sin(_swayPhase * 0.6f)  * 0.008f;

        SetRot(_hips,       0f,                    0f,            hipSwayZ);
        SetRot(_upperChest, breathY,               0f,            swayZ * 0.20f);
        SetRot(_spine,      breathY * 0.5f,        0f,            swayZ * 0.12f);
        SetRot(_neck,       0f,                    swayY * 0.4f,  0f);

        // Saccadic micro-gaze (suppressed during gaze override)
        if (_gazeOverrideRemaining > 0f)
        {
            _gazeOverrideRemaining -= dt;
            _gazeCurrent = Quaternion.Slerp(_gazeCurrent, _gazeOverrideTarget, dt * 3f);
        }
        else
        {
            _gazeTimer -= dt;
            if (_gazeTimer <= 0f)
            {
                _gazeTarget = Quaternion.Euler(Random.Range(-4f, 4f), Random.Range(-10f, 10f), 0f);
                _gazeTimer  = Random.Range(2f, 5f);
            }
            _gazeCurrent = Quaternion.Slerp(_gazeCurrent, _gazeTarget, dt * 4f);
        }

        bool  talking   = Emotion != null && Emotion.IsTalking;
        float talkPhase = Emotion?.TalkPhase ?? 0f;
        float headX     = talking ? Mathf.Sin(talkPhase) * 0.025f
                                  : Mathf.Sin(_breathPhase * 0.5f) * 0.008f;
        var idleHead = Quaternion.Euler(headX * Mathf.Rad2Deg, swayY * Mathf.Rad2Deg, swayZ * 0.08f * Mathf.Rad2Deg);
        if (_head != null) _head.localRotation = _gazeCurrent * idleHead;

        // Subtle arm breathe sway
        SetRot(_leftArm,  0f, 0f,  0.08f + Mathf.Sin(_breathPhase) * 0.012f);
        SetRot(_rightArm, 0f, 0f, -(0.08f + Mathf.Sin(_breathPhase) * 0.012f));

        UpdateBlink(dt);

        // Pose blending — apply on top of idle animation
        if (_targetPoseFrames.Length > 0)
        {
            _poseBlend = Mathf.MoveTowards(_poseBlend, 1f, dt * _poseBlendSpeed);
            ApplyPoseBlend(_poseBlend);

            // Auto-return to idle after hold time elapses
            if (_poseHoldRemaining > 0f)
            {
                _poseHoldRemaining -= dt;
                if (_poseHoldRemaining <= 0f)
                {
                    _currentPoseFrames = _targetPoseFrames;
                    _targetPoseFrames  = [];
                    _poseBlend         = 1f;
                }
            }
        }
        else if (_currentPoseFrames.Length > 0)
        {
            // Fade return-from-pose back to idle rest rotation
            _poseBlend = Mathf.MoveTowards(_poseBlend, 0f, dt * _poseBlendSpeed);
            if (_poseBlend > 0f) ApplyPoseReturnBlend(_poseBlend);
            else _currentPoseFrames = [];
        }
    }

    void ApplyPoseBlend(float t)
    {
        foreach (var frame in _targetPoseFrames)
        {
            if (!_boneCache.TryGetValue(frame.Bone, out var boneT)) continue;
            var rot = Quaternion.Euler(frame.EulerOffset);
            boneT.localRotation = Quaternion.Slerp(boneT.localRotation, rot, t * frame.Weight);
        }
    }

    void ApplyPoseReturnBlend(float t)
    {
        // t goes from 1→0; blend pose offsets back toward identity (rest)
        foreach (var frame in _currentPoseFrames)
        {
            if (!_boneCache.TryGetValue(frame.Bone, out var boneT)) continue;
            var poseRot = Quaternion.Euler(frame.EulerOffset);
            boneT.localRotation = Quaternion.Slerp(Quaternion.identity, poseRot, t * frame.Weight);
        }
    }

    void UpdateBlink(float dt)
    {
        if (Emotion == null) return;

        if (_blinkPhase == 0)
        {
            _blinkTimer -= dt;
            if (_blinkTimer <= 0f)
            {
                _blinkPhase = 1;
                _blinkT     = 0f;
                _blinkTimer = 2.5f + Random.value * 3f;
            }
        }

        if (_blinkPhase > 0)
        {
            _blinkT += dt * 10f;
            float val = 0f;
            switch (_blinkPhase)
            {
                case 1: val = Mathf.Min(_blinkT, 1f);       if (_blinkT >= 1f) { _blinkPhase = 2; _blinkT = 0f; } break;
                case 2: val = 1f;                            if (_blinkT > 0.06f) { _blinkPhase = 3; _blinkT = 0f; } break;
                case 3: val = 1f - Mathf.Min(_blinkT, 1f);  if (_blinkT >= 1f) { _blinkPhase = 0; val = 0f; } break;
            }
            Emotion.SetBlinkWeight(val);
        }
    }

    static void SetRot(Transform t, float x, float y, float z)
    {
        if (t != null)
            t.localRotation = Quaternion.Euler(x * Mathf.Rad2Deg, y * Mathf.Rad2Deg, z * Mathf.Rad2Deg);
    }
}
