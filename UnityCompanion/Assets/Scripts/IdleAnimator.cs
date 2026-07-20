using UniVRM10;
using UnityEngine;

/// Drives breathing, gentle head sway, and blinking each Update frame.
/// Runs in Update() so spring bones in Vrm10Instance.LateUpdate() react correctly.
public class IdleAnimator : MonoBehaviour
{
    Vrm10Instance _vrm;

    // Cached bone transforms — looked up once on VRM load, not per-frame
    Transform _upperChest, _spine, _neck, _head, _leftArm, _rightArm, _hips;

    float _breathPhase;
    float _swayPhase;

    // Saccadic eye / micro-gaze: random small head look-shifts every few seconds
    float      _gazeTimer  = 2f;
    Quaternion _gazeTarget = Quaternion.identity;
    Quaternion _gazeCurrent = Quaternion.identity;

    // Forced gaze override (from [LOOK:] directive)
    float      _gazeOverrideRemaining = 0f;
    Quaternion _gazeOverrideTarget    = Quaternion.identity;

    // Blink state machine: 0=open 1=closing 2=closed 3=opening
    float _blinkTimer;
    int   _blinkPhase;
    float _blinkT;

    public EmotionController Emotion { private get; set; }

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

    public void SetVrm(Vrm10Instance vrm)
    {
        _vrm = vrm;
        var hum     = vrm.Humanoid;
        _upperChest = hum.GetBoneTransform(HumanBodyBones.UpperChest);
        _spine      = hum.GetBoneTransform(HumanBodyBones.Spine);
        _neck       = hum.GetBoneTransform(HumanBodyBones.Neck);
        _head       = hum.GetBoneTransform(HumanBodyBones.Head);
        _hips       = hum.GetBoneTransform(HumanBodyBones.Hips);
        _leftArm    = hum.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        _rightArm   = hum.GetBoneTransform(HumanBodyBones.RightUpperArm);
    }

    void Update()
    {
        if (_vrm == null) return;

        float dt = Time.deltaTime;
        _breathPhase += dt * 0.9f;
        _swayPhase   += dt * 0.35f;

        float breathY = Mathf.Sin(_breathPhase)           * 0.006f; // deeper chest rise
        float swayZ   = Mathf.Sin(_swayPhase)             * 0.018f;
        float swayY   = Mathf.Cos(_swayPhase * 0.8f)     * 0.012f;
        float hipSwayZ = Mathf.Sin(_swayPhase * 0.6f)    * 0.008f; // subtle hip counterweight

        // Hips — very subtle counter-sway to make idle feel alive
        SetRot(_hips, 0f, 0f, hipSwayZ);

        // Spine chain
        SetRot(_upperChest, breathY,  0f,            swayZ * 0.20f);
        SetRot(_spine,      breathY * 0.5f, 0f,      swayZ * 0.12f);
        SetRot(_neck,       0f,        swayY * 0.4f, 0f);

        // Update saccadic micro-gaze (suppressed during gaze override)
        if (_gazeOverrideRemaining > 0f)
        {
            _gazeOverrideRemaining -= dt;
            _gazeCurrent = Quaternion.Slerp(_gazeCurrent, _gazeOverrideTarget, dt * 3f);
            goto applyGaze;
        }
        _gazeTimer -= dt;
        if (_gazeTimer <= 0f)
        {
            float yawDeg   = Random.Range(-10f, 10f);
            float pitchDeg = Random.Range(-4f,   4f);
            _gazeTarget = Quaternion.Euler(pitchDeg, yawDeg, 0f);
            _gazeTimer  = Random.Range(2f, 5f);
        }
        _gazeCurrent = Quaternion.Slerp(_gazeCurrent, _gazeTarget, dt * 4f);

        applyGaze:
        // Head — talking overrides the idle sway; gaze offset added on top
        bool  talking   = Emotion != null && Emotion.IsTalking;
        float talkPhase = Emotion?.TalkPhase ?? 0f;
        float headX     = talking ? Mathf.Sin(talkPhase) * 0.025f
                                  : Mathf.Sin(_breathPhase * 0.5f) * 0.008f;
        var idleHeadRot = Quaternion.Euler(headX * Mathf.Rad2Deg, swayY * Mathf.Rad2Deg, swayZ * 0.08f * Mathf.Rad2Deg);
        if (_head != null) _head.localRotation = _gazeCurrent * idleHeadRot;

        // Subtle arm sway
        SetRot(_leftArm,   0f, 0f,  0.08f + Mathf.Sin(_breathPhase) * 0.012f);
        SetRot(_rightArm,  0f, 0f, -(0.08f + Mathf.Sin(_breathPhase) * 0.012f));

        UpdateBlink(dt);
    }

    void UpdateBlink(float dt)
    {
        var expr = _vrm.Runtime.Expression;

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
                case 1: // closing
                    val = Mathf.Min(_blinkT, 1f);
                    if (_blinkT >= 1f) { _blinkPhase = 2; _blinkT = 0f; }
                    break;
                case 2: // hold closed
                    val = 1f;
                    if (_blinkT > 0.06f) { _blinkPhase = 3; _blinkT = 0f; }
                    break;
                case 3: // opening
                    val = 1f - Mathf.Min(_blinkT, 1f);
                    if (_blinkT >= 1f) { _blinkPhase = 0; val = 0f; }
                    break;
            }

            expr.SetWeight(ExpressionKey.BlinkLeft,  val);
            expr.SetWeight(ExpressionKey.BlinkRight, val);
        }
    }

    static void SetRot(Transform t, float x, float y, float z)
    {
        if (t != null)
            t.localRotation = Quaternion.Euler(x * Mathf.Rad2Deg, y * Mathf.Rad2Deg, z * Mathf.Rad2Deg);
    }
}
