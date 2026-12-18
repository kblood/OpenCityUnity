using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Combat
{
    /// <summary>
    /// A humanoid rig gone limp (BACKLOG 8): eleven bones (hips, spine, head, upper and lower arms and legs) get a rigidbody, a collider
    /// and a character joint to the bone above, built on the spot from the Animator's avatar; the Animator stops and the bones fall
    /// from the pose they were in. On Ignore Raycast (layer 2), so the camera, aiming, movement and ground rays never meet a limb;
    /// the player's own capsule is told to ignore them. Once still (or after <see cref="MaxSeconds"/>) <see cref="Freeze"/> strips the
    /// physics, leaving the pose: a body costs nothing after that, and cars do not bump into a wall of kinematic limbs.
    /// <para>Lane ragdoll-death: every dead person goes limp on every tier. The walkers' and the officers' ragdolls share one cap of
    /// ragdolls simulating at once (<see cref="Build(Animator, IList{Collider}, int)"/>, InjuryQuality.Ragdolls: HIGH 8, MEDIUM 6,
    /// LOW 4, MINIMAL 2); one past it freezes the oldest still simulating where it is. The player's own (<see cref="Restore"/> puts
    /// his animated rig back) is outside the cap.</para>
    /// </summary>
    public sealed class Ragdoll
    {
        static readonly List<Ragdoll> live = new List<Ragdoll>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            live.Clear();
            LastProblem = "";
            CapFrozen = 0;
        }

        /// <summary>Counted ragdolls still simulating (the walkers' and the officers').</summary>
        public static int Live { get { Prune(); return live.Count; } }
        /// <summary>Ragdolls frozen early to make room under the cap, since the start.</summary>
        public static int CapFrozen { get; private set; }
        /// <summary>Why the last <see cref="Build(Animator, IList{Collider}, int)"/> made nothing ("" when it made one).</summary>
        public static string LastProblem { get; private set; } = "";

        static void Prune()
        {
            for (int i = live.Count - 1; i >= 0; i--)
                if (live[i].Frozen || live[i].Gone) live.RemoveAt(i);
        }

        /// <summary>The rig went (a body removed): nothing left to simulate.</summary>
        public bool Gone => Bodies.Count == 0 || Bodies[0] == null;

        public const int Layer = 2;
        /// <summary>The body's mass (kg) and how long it may fall before it is frozen where it is (s).</summary>
        public const float Mass = 70f, MaxSeconds = 6f, StillSpeed = 0.12f;

        public readonly List<Rigidbody> Bodies = new List<Rigidbody>();
        /// <summary>The colliders of the limbs (empty once frozen).</summary>
        public readonly List<Collider> Colliders = new List<Collider>();
        readonly List<Component> added = new List<Component>();
        readonly List<(GameObject go, int layer)> layers = new List<(GameObject, int)>();
        Animator animator;
        readonly Dictionary<HumanBodyBones, Rigidbody> byBone = new Dictionary<HumanBodyBones, Rigidbody>();
        public bool Frozen { get; private set; }
        public float Born { get; private set; }
        public Rigidbody Hips => byBone.TryGetValue(HumanBodyBones.Hips, out var b) ? b : null;

        struct Part
        {
            public HumanBodyBones Bone, Parent, To;
            public float Share, Radius;
            public Kind Shape;
            public float Twist, Swing;
        }

        enum Kind { Sphere, Capsule }

        static readonly Part[] Parts =
        {
            new Part { Bone = HumanBodyBones.Hips, Parent = HumanBodyBones.LastBone, To = HumanBodyBones.Spine, Share = 0.16f, Radius = 0.14f, Shape = Kind.Sphere },
            new Part { Bone = HumanBodyBones.Spine, Parent = HumanBodyBones.Hips, To = HumanBodyBones.Neck, Share = 0.26f, Radius = 0.15f, Shape = Kind.Capsule, Twist = 15, Swing = 25 },
            new Part { Bone = HumanBodyBones.Head, Parent = HumanBodyBones.Spine, To = HumanBodyBones.LastBone, Share = 0.08f, Radius = 0.11f, Shape = Kind.Sphere, Twist = 30, Swing = 35 },
            new Part { Bone = HumanBodyBones.LeftUpperArm, Parent = HumanBodyBones.Spine, To = HumanBodyBones.LeftLowerArm, Share = 0.03f, Radius = 0.05f, Shape = Kind.Capsule, Twist = 40, Swing = 70 },
            new Part { Bone = HumanBodyBones.LeftLowerArm, Parent = HumanBodyBones.LeftUpperArm, To = HumanBodyBones.LeftHand, Share = 0.025f, Radius = 0.045f, Shape = Kind.Capsule, Twist = 60, Swing = 20 },
            new Part { Bone = HumanBodyBones.RightUpperArm, Parent = HumanBodyBones.Spine, To = HumanBodyBones.RightLowerArm, Share = 0.03f, Radius = 0.05f, Shape = Kind.Capsule, Twist = 40, Swing = 70 },
            new Part { Bone = HumanBodyBones.RightLowerArm, Parent = HumanBodyBones.RightUpperArm, To = HumanBodyBones.RightHand, Share = 0.025f, Radius = 0.045f, Shape = Kind.Capsule, Twist = 60, Swing = 20 },
            new Part { Bone = HumanBodyBones.LeftUpperLeg, Parent = HumanBodyBones.Hips, To = HumanBodyBones.LeftLowerLeg, Share = 0.1f, Radius = 0.075f, Shape = Kind.Capsule, Twist = 20, Swing = 40 },
            new Part { Bone = HumanBodyBones.LeftLowerLeg, Parent = HumanBodyBones.LeftUpperLeg, To = HumanBodyBones.LeftFoot, Share = 0.06f, Radius = 0.055f, Shape = Kind.Capsule, Twist = 70, Swing = 10 },
            new Part { Bone = HumanBodyBones.RightUpperLeg, Parent = HumanBodyBones.Hips, To = HumanBodyBones.RightLowerLeg, Share = 0.1f, Radius = 0.075f, Shape = Kind.Capsule, Twist = 20, Swing = 40 },
            new Part { Bone = HumanBodyBones.RightLowerLeg, Parent = HumanBodyBones.RightUpperLeg, To = HumanBodyBones.RightFoot, Share = 0.06f, Radius = 0.055f, Shape = Kind.Capsule, Twist = 70, Swing = 10 },
        };

        /// <summary>
        /// A dead person's ragdoll under the shared cap (<paramref name="cap"/> simulating at once, at least 1): past it the oldest
        /// still simulating is frozen where it lies first, so the new one always goes limp (none falls stiff). Null (and
        /// <see cref="LastProblem"/>) when the rig is not a humanoid with the bones.
        /// </summary>
        public static Ragdoll Build(Animator anim, IList<Collider> ignore, int cap)
        {
            if (!Usable(anim)) return null;
            Prune();
            while (live.Count >= Mathf.Max(1, cap))
            {
                // the oldest goes still first (one already lying still before one still falling)
                Ragdoll oldest = null;
                foreach (var r in live) if (oldest == null || r.Born < oldest.Born) oldest = r;
                oldest.Freeze();
                CapFrozen++;
                Prune();
            }
            var made = Make(anim, ignore, false);
            if (made != null) live.Add(made);
            return made;
        }

        /// <summary>The player's ragdoll (outside the cap; <see cref="Restore"/> stands his animated rig again). Continuous collision, so
        /// a limb never goes through a car door or the thin street.</summary>
        public static Ragdoll BuildPlayer(Animator anim, IList<Collider> ignore) => Usable(anim) ? Make(anim, ignore, true) : null;

        static bool Usable(Animator anim)
        {
            LastProblem = "";
            if (anim == null) { LastProblem = "no Animator"; return false; }
            // a rig drawn by the animation LOD may have its Animator off this frame: on again for the avatar's bones
            if (!anim.enabled) anim.enabled = true;
            if (!anim.isHuman) { LastProblem = $"{anim.name}: not a humanoid ({(anim.avatar != null ? anim.avatar.name : "no avatar")})"; return false; }
            foreach (var part in Parts)
                if (anim.GetBoneTransform(part.Bone) == null) { LastProblem = $"{anim.name}: no {part.Bone} bone"; return false; }
            return true;
        }

        static Ragdoll Make(Animator anim, IList<Collider> ignore, bool player)
        {
            var r = new Ragdoll { Born = Time.time, animator = anim };
            anim.enabled = false;
            var colliders = r.Colliders;
            foreach (var part in Parts)
            {
                var bone = anim.GetBoneTransform(part.Bone);
                r.layers.Add((bone.gameObject, bone.gameObject.layer));
                bone.gameObject.layer = Layer;
                var body = bone.gameObject.AddComponent<Rigidbody>();
                body.mass = Mass * part.Share;
                body.linearDamping = 0.05f;
                body.angularDamping = 0.6f;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                body.solverIterations = player ? 16 : 12;
                body.maxDepenetrationVelocity = player ? 2f : 3f;
                // speculative contacts: a limb never tunnels into the street sheet, a car or a wall (cheap at eleven bodies)
                body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                r.added.Add(body);
                r.Bodies.Add(body);
                r.byBone[part.Bone] = body;
                float scale = Mathf.Max(1e-4f, bone.lossyScale.x);
                Collider c;
                if (part.Shape == Kind.Sphere)
                {
                    var s = bone.gameObject.AddComponent<SphereCollider>();
                    s.radius = part.Radius / scale;
                    if (part.Bone == HumanBodyBones.Head)
                    {
                        var neck = anim.GetBoneTransform(HumanBodyBones.Neck);
                        Vector3 up = neck != null ? (bone.position - neck.position).normalized : Vector3.up;
                        s.center = bone.InverseTransformPoint(bone.position + up * 0.08f);
                    }
                    c = s;
                }
                else
                {
                    var to = part.To != HumanBodyBones.LastBone ? anim.GetBoneTransform(part.To) : null;
                    if (to == null && part.Bone == HumanBodyBones.Spine) to = anim.GetBoneTransform(HumanBodyBones.Head);
                    Vector3 end = to != null ? bone.InverseTransformPoint(to.position) : Vector3.up * (0.3f / scale);
                    var cap = bone.gameObject.AddComponent<CapsuleCollider>();
                    int axis = Mathf.Abs(end.x) > Mathf.Abs(end.y) ? (Mathf.Abs(end.x) > Mathf.Abs(end.z) ? 0 : 2) : (Mathf.Abs(end.y) > Mathf.Abs(end.z) ? 1 : 2);
                    cap.direction = axis;
                    cap.center = end * 0.5f;
                    cap.radius = part.Radius / scale;
                    cap.height = end.magnitude + part.Radius / scale; // a little past each end
                    c = cap;
                }
                r.added.Add(c);
                colliders.Add(c);
                if (part.Parent != HumanBodyBones.LastBone && r.byBone.TryGetValue(part.Parent, out var parentBody))
                {
                    var j = bone.gameObject.AddComponent<CharacterJoint>();
                    j.connectedBody = parentBody;
                    j.enableProjection = true;
                    j.enablePreprocessing = false;
                    j.lowTwistLimit = new SoftJointLimit { limit = -part.Twist };
                    j.highTwistLimit = new SoftJointLimit { limit = part.Twist };
                    j.swing1Limit = new SoftJointLimit { limit = part.Swing };
                    j.swing2Limit = new SoftJointLimit { limit = part.Swing };
                    r.added.Insert(0, j); // joints go first when frozen
                }
            }
            if (ignore != null)
                foreach (var other in ignore)
                    if (other != null) foreach (var c in colliders) Physics.IgnoreCollision(c, other, true);
            return r;
        }

        /// <summary>An impulse (N s) at a point: to the part nearest it.</summary>
        public void Push(Vector3 impulse, Vector3 at)
        {
            if (Frozen || Bodies.Count == 0) return;
            Rigidbody best = Bodies[0];
            float d = float.PositiveInfinity;
            foreach (var b in Bodies)
            {
                float e = (b.worldCenterOfMass - at).sqrMagnitude;
                if (e < d) { d = e; best = b; }
            }
            best.AddForceAtPosition(impulse, at, ForceMode.Impulse);
            // the rest of the body goes with it a little (a hit body is thrown, not only one limb)
            foreach (var b in Bodies) if (b != best) b.AddForce(impulse * (0.35f / Bodies.Count), ForceMode.Impulse);
        }

        /// <summary>Whether every part has (nearly) stopped.</summary>
        public bool Still()
        {
            foreach (var b in Bodies) if (b != null && b.linearVelocity.sqrMagnitude > StillSpeed * StillSpeed) return false;
            return true;
        }

        /// <summary>Strips the physics, keeping the pose.</summary>
        public void Freeze()
        {
            if (Frozen) return;
            Frozen = true;
            // the joints at once (a rigidbody a joint depends on cannot go before it), the rest at the end of the frame
            foreach (var c in added) if (c is Joint) Object.DestroyImmediate(c);
            foreach (var c in added) if (c != null && !(c is Joint)) Object.Destroy(c);
            added.Clear();
            Bodies.Clear();
            Colliders.Clear();
            byBone.Clear();
        }

        /// <summary>The animated rig back (the player at the hospital): the physics gone at once, the bones on their own layers again
        /// and the Animator posing them.</summary>
        public void Restore()
        {
            foreach (var c in added) if (c != null && c is Joint) Object.DestroyImmediate(c);
            foreach (var c in added) if (c != null && c is Collider) Object.DestroyImmediate(c);
            foreach (var c in added) if (c != null) Object.DestroyImmediate(c);
            added.Clear();
            Bodies.Clear();
            Colliders.Clear();
            byBone.Clear();
            Frozen = true;
            foreach (var (go, layer) in layers) if (go != null) go.layer = layer;
            layers.Clear();
            if (animator != null)
            {
                animator.enabled = true;
                animator.Rebind();
                animator.Update(0f);
            }
        }

        /// <summary>Where the hips are (the root's position when frozen and none is known).</summary>
        public Vector3 HipsAt => animator != null && animator.GetBoneTransform(HumanBodyBones.Hips) != null ? animator.GetBoneTransform(HumanBodyBones.Hips).position : Vector3.zero;
    }
}
