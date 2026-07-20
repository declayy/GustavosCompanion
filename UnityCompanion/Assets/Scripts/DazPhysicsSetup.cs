using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Adds procedural secondary physics to a DAZ Genesis 9 character.
/// Uses Unity's built-in ConfigurableJoint + Rigidbody system for:
///   - Breast jiggle physics
///   - Hair physics (chain simulation)
///   - Cloth physics hints (skirt/dress bone chains)
///
/// DAZ exports bones named after body parts — this script auto-detects
/// them by name and attaches lightweight physics. No external assets needed.
///
/// Call SetCharacter(go) after loading the DAZ FBX at runtime.
/// </summary>
[DefaultExecutionOrder(10)]
public class DazPhysicsSetup : MonoBehaviour
{
    [Header("Physics Tuning")]
    [Range(0f, 1f)] public float BreastStiffness  = 0.15f;
    [Range(0f, 1f)] public float BreastDamping    = 0.4f;
    [Range(0f, 1f)] public float HairStiffness    = 0.05f;
    [Range(0f, 1f)] public float HairDamping      = 0.3f;
    [Range(0f, 1f)] public float ClothStiffness   = 0.1f;
    [Range(0f, 1f)] public float ClothDamping     = 0.35f;

    // Gravity multiplier for physics bones (1 = normal gravity)
    public float GravityScale = 0.6f;

    // ── Bone name patterns for auto-detection (lowercase) ─────────────────────
    static readonly string[] BreastBoneNames = { "breast", "chest_f", "pectoral" };
    static readonly string[] HairBoneNames   = { "hair", "ponytail", "pigtail", "braid", "bang" };
    static readonly string[] ClothBoneNames  = { "skirt", "dress", "coat", "apron", "cape" };

    readonly List<PhysicsBoneChain> _chains = [];
    bool _initialized;

    // ── Public API ────────────────────────────────────────────────────────────

    public void SetCharacter(GameObject character)
    {
        if (_initialized)
        {
            foreach (var c in _chains) c.Destroy();
            _chains.Clear();
        }

        var allBones = character.GetComponentsInChildren<Transform>(includeInactive: true);

        AddChains(allBones, BreastBoneNames, BreastStiffness, BreastDamping, 2);
        AddChains(allBones, HairBoneNames,   HairStiffness,   HairDamping,   5);
        AddChains(allBones, ClothBoneNames,  ClothStiffness,  ClothDamping,  4);

        _initialized = true;
        Debug.Log($"[DazPhysics] {_chains.Count} physics chains on {character.name}");
    }

    // ── Chain setup ───────────────────────────────────────────────────────────

    void AddChains(Transform[] bones, string[] patterns, float stiffness, float damping, int maxDepth)
    {
        // Find root bones matching patterns (not their children)
        var roots = bones.Where(b =>
        {
            var nameLow = b.name.ToLowerInvariant();
            return patterns.Any(p => nameLow.Contains(p));
        }).ToList();

        foreach (var root in roots)
        {
            // Skip if parent is also a matching bone (we want the chain root)
            var parentName = root.parent?.name.ToLowerInvariant() ?? "";
            if (patterns.Any(p => parentName.Contains(p))) continue;

            var chain = new PhysicsBoneChain(root, maxDepth, stiffness, damping, GravityScale);
            _chains.Add(chain);
        }
    }

    // ── Per-frame physics update ───────────────────────────────────────────────

    void FixedUpdate()
    {
        foreach (var c in _chains)
            c.Simulate(Time.fixedDeltaTime);
    }

    void LateUpdate()
    {
        foreach (var c in _chains)
            c.ApplyToTransforms();
    }

    // ── PhysicsBoneChain — lightweight spring-mass simulation ─────────────────

    class PhysicsBoneChain
    {
        readonly List<BonePoint> _points = [];
        readonly float           _stiffness;
        readonly float           _damping;
        readonly float           _gravity;

        public PhysicsBoneChain(Transform root, int maxDepth, float stiffness, float damping, float gravity)
        {
            _stiffness = stiffness;
            _damping   = damping;
            _gravity   = gravity;

            BuildChain(root, maxDepth);
        }

        void BuildChain(Transform t, int depth)
        {
            if (depth <= 0 || t == null) return;
            float restLen = _points.Count > 0
                ? Vector3.Distance(t.position, _points[_points.Count - 1].Bone.position)
                : 0f;
            _points.Add(new BonePoint
            {
                Bone         = t,
                Pos          = t.position,
                PrevPos      = t.position,
                LocalRestPos = t.localPosition,
                LocalRestRot = t.localRotation,
                RestLength   = restLen,
            });
            foreach (Transform child in t)
                BuildChain(child, depth - 1);
        }

        public void Simulate(float dt)
        {
            if (_points.Count == 0) return;
            // Root is pinned to the actual bone transform (driven by animation)
            _points[0].Pos = _points[0].Bone.position;

            for (int i = 1; i < _points.Count; i++)
            {
                var p = _points[i];

                // Verlet integration
                var velocity = (p.Pos - p.PrevPos) * (1f - _damping);
                p.PrevPos    = p.Pos;
                p.Pos       += velocity;
                p.Pos.y     -= _gravity * 9.81f * dt * dt;

                // Spring: pull toward parent's transformed rest position
                var parent = _points[i - 1];
                var target = parent.Bone.TransformPoint(_points[i].LocalRestPos);
                p.Pos = Vector3.Lerp(p.Pos, target, _stiffness);

                // Maintain rest bone length (not current animated length — avoids drift)
                var dir = (p.Pos - parent.Pos).normalized;
                var len = p.RestLength > 0.0001f ? p.RestLength
                          : Vector3.Distance(_points[i].Bone.position, parent.Bone.position);
                p.Pos = parent.Pos + dir * len;

                _points[i] = p;
            }
        }

        public void ApplyToTransforms()
        {
            // Rotate each parent bone so it points toward the physics child position.
            // We reset each parent to its rest rotation first so child.Bone.position
            // gives us the rest-pose world position of the child — orientation-independent,
            // works for any bone axis direction (DAZ bones are not always -Y).
            for (int i = 0; i < _points.Count - 1; i++)
            {
                var parent = _points[i];
                var child  = _points[i + 1];

                // Restore rest rotation so child bone.position reflects rest-pose world pos
                parent.Bone.localRotation = parent.LocalRestRot;

                var restDir    = child.Bone.position - parent.Bone.position;
                var physicsDir = child.Pos           - parent.Pos;

                if (restDir.sqrMagnitude < 0.0001f || physicsDir.sqrMagnitude < 0.0001f)
                    continue;

                // Rotate parent from rest child-direction to physics child-direction
                parent.Bone.rotation = Quaternion.FromToRotation(
                    restDir.normalized, physicsDir.normalized) * parent.Bone.rotation;
            }
        }

        public void Destroy() { }

        struct BonePoint
        {
            public Transform  Bone;
            public Vector3    Pos;
            public Vector3    PrevPos;
            public Vector3    LocalRestPos;
            public Quaternion LocalRestRot;
            public float      RestLength;
        }
    }
}
