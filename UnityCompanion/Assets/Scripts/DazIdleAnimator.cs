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

    int   _blinkPhase;
    float _blinkTimer;
    float _blinkT;

    public DazEmotionController Emotion { private get; set; }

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

        // Saccadic micro-gaze
        _gazeTimer -= dt;
        if (_gazeTimer <= 0f)
        {
            _gazeTarget = Quaternion.Euler(Random.Range(-4f, 4f), Random.Range(-10f, 10f), 0f);
            _gazeTimer  = Random.Range(2f, 5f);
        }
        _gazeCurrent = Quaternion.Slerp(_gazeCurrent, _gazeTarget, dt * 4f);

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
