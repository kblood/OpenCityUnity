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
    /// <para>Lane polish-3: the joints bend the way a body does, on every tier (MINIMAL's dead fell like planks). Each joint's hinge
    /// is laid along the rig's own body at the moment of death, so knees and elbows bend one way only (from straight, a knee to 105
    /// degrees and an elbow to 145), hips and shoulders swing forward and back and a little sideways, and the spine and neck bend and
    /// turn a little.
    /// For about a second a weak tone (<see cref="ToneSeconds"/>) holds the pose the body died in and folds straight knees and elbows
    /// a little, then lets go: the limbs fold as the body drops instead of flopping or staying stiff. Under the cap, a ragdoll still in
    /// its first fall (<see cref="FallSeconds"/>) is not frozen at once while there is room over the cap (<see cref="Overflow"/>):
    /// frozen in mid-air it would stay standing stiff; it is frozen once it has had its fall.</para>
    /// <para>Lane limp-green: the dead settle the way a dead body lies, on every tier. A body shot where it stood drops almost
    /// straight down (a shot's push is a few newton seconds against 70 kg): with knees that folded to 140 degrees it sat down on
    /// its heels, the tone then pulled its hips and spine back toward the standing pose they died in, and it ended kneeling on its
    /// folded shins with the trunk lying back on the ground, every joint at its backward limit (thighs -25, spine -18, head -35).
    /// Now a knee folds to 105 degrees at most (the hips can no longer sit down on the heels), a thigh swings back 12 degrees past
    /// straight, the spine 8 and the neck 20 back from the pose at death, and the tone of the thighs, the spine and the neck only
    /// ever pulls out of a backward bend: a dead body folds forward freely and is never drawn back over its own legs. The front
    /// thigh muscle runs over the hip and the knee (<see cref="Brace"/>): with the knee folded the thigh swings back less, and not
    /// past straight once the knee is folded past a right angle, so a body that went down on its knees rolls back with its knees up
    /// or slides its legs out instead of lying back over its shins. That backward limit only ever closes up behind the thigh where
    /// it is (never in front of it, nor in front of the pose at death): a runner shot with his rear thigh behind straight and that
    /// knee folded is not kicked forward. The neck bends 30 degrees forward from the pose at death, so a body face down does not
    /// fold its chin onto its chest. A shin and a forearm are made as hard to turn about their own bone as half of how hard they
    /// are to swing (Part.Spin): a thin capsule turns about its long axis ten times as easily as it swings, and the solver let
    /// the shins and forearms of a falling body twist 50 to 150 degrees past their joints' cones whatever those cones were (5 or
    /// 12 degrees at the knee, 15 or 60 at the elbow). A knee turns 12 degrees about the bone and gives 8 sideways. A body that
    /// was walking or running keeps that pace into its fall (<see cref="Move"/>), so it goes over the way it was going. Over the
    /// cap, a body still moving after its first fall is left to settle (up to <see cref="SettleSeconds"/>) before it is frozen,
    /// instead of being frozen half way to the ground.</para>
    /// </summary>
    public sealed class Ragdoll
    {
        static readonly List<Ragdoll> live = new List<Ragdoll>();
        // the ragdolls (the player's too) whose tone still holds
        static readonly List<Ragdoll> toned = new List<Ragdoll>();
        // the ragdolls (the player's too) whose legs' two-joint muscle is still read, until frozen
        static readonly List<Ragdoll> braced = new List<Ragdoll>();
        static int lastCap = int.MaxValue;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            live.Clear();
            toned.Clear();
            braced.Clear();
            lastCap = int.MaxValue;
            LastProblem = "";
            CapFrozen = 0;
            heldFor = null;
            heldBones.Clear();
            heldPose.Clear();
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

        static Ragdoll Oldest()
        {
            Ragdoll oldest = null;
            foreach (var r in live) if (oldest == null || r.Born < oldest.Born) oldest = r;
            return oldest;
        }

        /// <summary>The rig went (a body removed): nothing left to simulate.</summary>
        public bool Gone => Bodies.Count == 0 || Bodies[0] == null;

        public const int Layer = 2;
        /// <summary>The body's mass (kg) and how long it may fall before it is frozen where it is (s).</summary>
        public const float Mass = 70f, MaxSeconds = 6f, StillSpeed = 0.12f;
        /// <summary>How long a new ragdoll falls before the cap may freeze it (s), and how many may be over the cap meanwhile (half
        /// the cap, at least one: MINIMAL's two become three for a moment).</summary>
        public const float FallSeconds = 1.2f;
        public static int Overflow(int cap) => Mathf.Max(1, cap / 2);
        /// <summary>Past its first fall a ragdoll over the cap is frozen once it lies still, or at the latest this long after it
        /// went limp (s): a body shot lies still 1 to 3 s after, one thrown by a car at 40 km/h 2 to 4 s after, and one frozen at
        /// <see cref="FallSeconds"/> could be left sitting up half way down.</summary>
        public const float SettleSeconds = 4f;

        /// <summary>Still in its fall: younger than <see cref="FallSeconds"/>, or moving and younger than
        /// <see cref="SettleSeconds"/>.</summary>
        bool Falling(float now)
        {
            float age = now - Born;
            return age < FallSeconds || age < SettleSeconds && !Still();
        }
        /// <summary>How long the tone holds (s): at full strength for <see cref="ToneFull"/>, then fading to nothing.</summary>
        public const float ToneSeconds = 1.4f, ToneFull = 0.6f;
        /// <summary>The tone's damping per unit of its stiffness (s).</summary>
        const float Damping = 0.2f;
        /// <summary>The front thigh muscle runs over the hip and the knee (lane limp-green): with the knee folded past
        /// <see cref="FoldFrom"/> degrees the thigh swings back less than its own reach, and with it folded past <see cref="FoldFull"/>
        /// not past straight (<see cref="Brace"/>).</summary>
        public const float FoldFrom = 50f, FoldFull = 90f;

        public readonly List<Rigidbody> Bodies = new List<Rigidbody>();
        /// <summary>The colliders of the limbs (empty once frozen).</summary>
        public readonly List<Collider> Colliders = new List<Collider>();
        readonly List<Component> added = new List<Component>();
        readonly List<(GameObject go, int layer)> layers = new List<(GameObject, int)>();
        readonly List<Tone> tones = new List<Tone>();
        readonly List<Leg> legs = new List<Leg>();
        Animator animator;
        readonly Dictionary<HumanBodyBones, Rigidbody> byBone = new Dictionary<HumanBodyBones, Rigidbody>();
        public bool Frozen { get; private set; }
        public float Born { get; private set; }
        public Rigidbody Hips => byBone.TryGetValue(HumanBodyBones.Hips, out var b) ? b : null;

        /// <summary>What a joint is, for the way it bends.</summary>
        enum Bend { None, Spine, Head, Shoulder, Elbow, Thigh, Knee }

        struct Part
        {
            public HumanBodyBones Bone, Parent, To;
            public float Share, Radius;
            public Kind Shape;
            public Bend Joint;
            // the hinge's range (degrees, bending positive): from straight when Absolute (a knee 0 straight), else from the pose at death
            public float Low, High;
            // how far the limb may turn about itself (Roll) and bend sideways (Side), degrees either way
            public float Roll, Side;
            public bool Absolute;
            // the tone (N m a radian), and the least bend it folds a straight joint to (degrees from straight; 0 keeps the pose)
            public float Tone, Bent;
            // the tone only pulls the joint forward out of a backward bend (never back out of a forward fold)
            public bool OneWay;
            // the joint's mass scales (0: as the bodies are), the solver's view of the limb and of the bone it hangs from
            public float MassScale, ConnectedMassScale;
            // how hard the limb is to turn about its own bone, at least this share of how hard it is to swing (0: as its shape
            // gives); a thin limb turns about its bone so easily that the solver lets it twist far past its joint's cone
            public float Spin;
        }

        enum Kind { Sphere, Capsule }

        /// <summary>A joint's tone: the hinge in the parent's frame (bending positive), the child's rotation in it at death, the bend it
        /// is held at (radians from that pose) and how hard (N m a radian); one way: it only pulls out of a bend further back than
        /// that.</summary>
        struct Tone
        {
            public Rigidbody Child, Parent;
            public Vector3 Axis;
            public Quaternion Rest;
            public float Target, Gain;
            public bool OneWay;
        }

        /// <summary>A leg's two-joint muscle: the hip's joint, the pelvis, the thigh and the shin, the hip's hinge in the pelvis's
        /// frame and the thigh's rotation in it at death, the knee's hinge in the thigh's frame (bending positive) and the shin's
        /// rotation in it at death, how far the knee was bent then (degrees from straight), the thigh's own backward reach (degrees
        /// from straight), the hip's limits as built and the backward one set now (degrees from the pose at death).</summary>
        struct Leg
        {
            public CharacterJoint Hip;
            public Rigidbody Pelvis, Thigh, Shin;
            public Vector3 HipAxis, Axis;
            public Quaternion HipRest, Rest;
            public float KneeBent, Reach, Low, High, Set;
        }

        static readonly Part[] Parts =
        {
            new Part { Bone = HumanBodyBones.Hips, Parent = HumanBodyBones.LastBone, To = HumanBodyBones.Spine, Share = 0.16f, Radius = 0.14f, Shape = Kind.Sphere },
            new Part { Bone = HumanBodyBones.Spine, Parent = HumanBodyBones.Hips, To = HumanBodyBones.Neck, Share = 0.26f, Radius = 0.15f, Shape = Kind.Capsule,
                Joint = Bend.Spine, Low = -8, High = 35, Roll = 22, Side = 20, Tone = 25, OneWay = true },
            new Part { Bone = HumanBodyBones.Head, Parent = HumanBodyBones.Spine, To = HumanBodyBones.LastBone, Share = 0.08f, Radius = 0.11f, Shape = Kind.Sphere,
                Joint = Bend.Head, Low = -20, High = 30, Roll = 45, Side = 28, Tone = 5, OneWay = true },
            new Part { Bone = HumanBodyBones.LeftUpperArm, Parent = HumanBodyBones.Spine, To = HumanBodyBones.LeftLowerArm, Share = 0.03f, Radius = 0.05f, Shape = Kind.Capsule,
                Joint = Bend.Shoulder, Low = -45, High = 160, Roll = 40, Side = 55, Absolute = true, Tone = 4 },
            new Part { Bone = HumanBodyBones.LeftLowerArm, Parent = HumanBodyBones.LeftUpperArm, To = HumanBodyBones.LeftHand, Share = 0.025f, Radius = 0.045f, Shape = Kind.Capsule,
                Joint = Bend.Elbow, Low = -3, High = 145, Roll = 15, Side = 5, Absolute = true, Tone = 3, Bent = 40, Spin = 0.5f },
            new Part { Bone = HumanBodyBones.RightUpperArm, Parent = HumanBodyBones.Spine, To = HumanBodyBones.RightLowerArm, Share = 0.03f, Radius = 0.05f, Shape = Kind.Capsule,
                Joint = Bend.Shoulder, Low = -45, High = 160, Roll = 40, Side = 55, Absolute = true, Tone = 4 },
            new Part { Bone = HumanBodyBones.RightLowerArm, Parent = HumanBodyBones.RightUpperArm, To = HumanBodyBones.RightHand, Share = 0.025f, Radius = 0.045f, Shape = Kind.Capsule,
                Joint = Bend.Elbow, Low = -3, High = 145, Roll = 15, Side = 5, Absolute = true, Tone = 3, Bent = 40, Spin = 0.5f },
            new Part { Bone = HumanBodyBones.LeftUpperLeg, Parent = HumanBodyBones.Hips, To = HumanBodyBones.LeftLowerLeg, Share = 0.1f, Radius = 0.075f, Shape = Kind.Capsule,
                Joint = Bend.Thigh, Low = -12, High = 125, Roll = 25, Side = 30, Absolute = true, Tone = 30, OneWay = true },
            new Part { Bone = HumanBodyBones.LeftLowerLeg, Parent = HumanBodyBones.LeftUpperLeg, To = HumanBodyBones.LeftFoot, Share = 0.06f, Radius = 0.055f, Shape = Kind.Capsule,
                Joint = Bend.Knee, Low = -3, High = 105, Roll = 12, Side = 8, Absolute = true, Tone = 12, Bent = 25, Spin = 0.5f },
            new Part { Bone = HumanBodyBones.RightUpperLeg, Parent = HumanBodyBones.Hips, To = HumanBodyBones.RightLowerLeg, Share = 0.1f, Radius = 0.075f, Shape = Kind.Capsule,
                Joint = Bend.Thigh, Low = -12, High = 125, Roll = 25, Side = 30, Absolute = true, Tone = 30, OneWay = true },
            new Part { Bone = HumanBodyBones.RightLowerLeg, Parent = HumanBodyBones.RightUpperLeg, To = HumanBodyBones.RightFoot, Share = 0.06f, Radius = 0.055f, Shape = Kind.Capsule,
                Joint = Bend.Knee, Low = -3, High = 105, Roll = 12, Side = 8, Absolute = true, Tone = 12, Bent = 25, Spin = 0.5f },
        };

        /// <summary>
        /// A dead person's ragdoll under the shared cap (<paramref name="cap"/> simulating at once, at least 1): past it the oldest
        /// still simulating is frozen where it lies first, so the new one always goes limp (none falls stiff); one still falling
        /// (<see cref="Falling"/>) is left to fall while no more than <see cref="Overflow"/> are over the cap, and frozen once down.
        /// Null (and <see cref="LastProblem"/>) when the rig is not a humanoid with the bones.
        /// </summary>
        public static Ragdoll Build(Animator anim, IList<Collider> ignore, int cap)
        {
            if (!Usable(anim)) return null;
            Prune();
            cap = Mathf.Max(1, cap);
            lastCap = cap;
            while (live.Count >= cap)
            {
                // the oldest goes still first (one already lying still before one still falling)
                var oldest = Oldest();
                if (oldest.Falling(Time.time) && live.Count < cap + Overflow(cap)) break;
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

        // the pose of a rig whose Animator was off, kept while it is turned on to read the avatar (turning an Animator on and off may
        // write its defaults to the bones: the body would fall from the bind pose, or from nothing like the seat it died in)
        static Animator heldFor;
        static readonly List<Transform> heldBones = new List<Transform>();
        static readonly List<(Vector3 position, Quaternion rotation)> heldPose = new List<(Vector3, Quaternion)>();

        static bool Usable(Animator anim)
        {
            LastProblem = "";
            heldFor = null;
            if (anim == null) { LastProblem = "no Animator"; return false; }
            // a rig drawn by the animation LOD (or a rider posed by the bike) may have its Animator off: on again for the avatar's bones
            if (!anim.enabled)
            {
                heldFor = anim;
                heldBones.Clear();
                heldPose.Clear();
                anim.GetComponentsInChildren(true, heldBones);
                foreach (var t in heldBones) heldPose.Add((t.localPosition, t.localRotation));
                anim.enabled = true;
            }
            if (!anim.isHuman) { LastProblem = $"{anim.name}: not a humanoid ({(anim.avatar != null ? anim.avatar.name : "no avatar")})"; return false; }
            foreach (var part in Parts)
                if (anim.GetBoneTransform(part.Bone) == null) { LastProblem = $"{anim.name}: no {part.Bone} bone"; return false; }
            return true;
        }

        /// <summary>The pose kept by <see cref="Usable"/> back on the bones (nothing when the Animator was on).</summary>
        static void PutBack(Animator anim)
        {
            if (heldFor == anim)
                for (int i = 0; i < heldBones.Count; i++)
                    if (heldBones[i] != null) heldBones[i].SetLocalPositionAndRotation(heldPose[i].position, heldPose[i].rotation);
            heldFor = null;
            heldBones.Clear();
            heldPose.Clear();
        }

        /// <summary>A collider that takes part in contacts now (asking to ignore a switched-off one is an error).</summary>
        static bool Solid(Collider c) => c != null && c.enabled && c.gameObject.activeInHierarchy;

        static Ragdoll Make(Animator anim, IList<Collider> ignore, bool player)
        {
            var r = new Ragdoll { Born = Time.time, animator = anim };
            anim.enabled = false;
            PutBack(anim);
            BodyFrame(anim, out Vector3 up, out Vector3 right, out Vector3 forward);
            var colliders = r.Colliders;
            var hipJoints = new Dictionary<HumanBodyBones, Leg>(2);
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
                        Vector3 headUp = neck != null ? (bone.position - neck.position).normalized : Vector3.up;
                        s.center = bone.InverseTransformPoint(bone.position + headUp * 0.08f);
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
                if (part.Spin > 0f)
                {
                    body.ResetInertiaTensor();
                    Vector3 inertia = body.inertiaTensor;
                    float most = Mathf.Max(inertia.x, Mathf.Max(inertia.y, inertia.z));
                    body.inertiaTensor = Vector3.Max(inertia, Vector3.one * (most * part.Spin));
                }
                if (part.Parent != HumanBodyBones.LastBone && r.byBone.TryGetValue(part.Parent, out var parentBody))
                {
                    Vector3 along = Along(anim, part, bone, up), above = Along(anim, ParentOf(part), parentBody.transform, up);
                    Vector3 hinge = Hinge(part, along, above, up, right, forward, out float bent);
                    float low = part.Absolute ? part.Low - bent : part.Low, high = part.Absolute ? part.High - bent : part.High;
                    var j = bone.gameObject.AddComponent<CharacterJoint>();
                    // the hinge before the body it hangs from: the joint's frame is the pose now. Bending is its twist, so one way
                    // only; the joint measures the twist the other way round from the bone's own turn, hence the hinge reversed.
                    j.axis = bone.InverseTransformDirection(-hinge);
                    j.swingAxis = bone.InverseTransformDirection(along);
                    j.connectedBody = parentBody;
                    // projection (still in Unity 6.3's PhysX) pulls a joint's locked degrees of freedom back, here where the limb
                    // hangs from the bone above; the limits are left to the solver
                    j.enableProjection = true;
                    j.enablePreprocessing = false;
                    if (part.MassScale > 0f) j.massScale = part.MassScale;
                    if (part.ConnectedMassScale > 0f) j.connectedMassScale = part.ConnectedMassScale;
                    j.lowTwistLimit = new SoftJointLimit { limit = Mathf.Clamp(low, -177f, -2f) };
                    j.highTwistLimit = new SoftJointLimit { limit = Mathf.Clamp(high, 2f, 177f) };
                    j.swing1Limit = new SoftJointLimit { limit = part.Roll };
                    j.swing2Limit = new SoftJointLimit { limit = part.Side };
                    r.added.Insert(0, j); // joints go first when frozen
                    // the legs' two-joint muscle: the hip's joint kept with the thigh, the knee's hinge added with the shin
                    if (part.Joint == Bend.Thigh)
                        hipJoints[part.Bone] = new Leg
                        {
                            Hip = j, Pelvis = parentBody, Thigh = body, Reach = part.Low,
                            HipAxis = Quaternion.Inverse(parentBody.transform.rotation) * hinge,
                            HipRest = Quaternion.Inverse(parentBody.transform.rotation) * bone.rotation,
                            Low = j.lowTwistLimit.limit, High = j.highTwistLimit.limit, Set = j.lowTwistLimit.limit,
                        };
                    else if (part.Joint == Bend.Knee && hipJoints.TryGetValue(part.Parent, out var leg))
                    {
                        leg.Shin = body;
                        leg.Axis = Quaternion.Inverse(parentBody.transform.rotation) * hinge;
                        leg.Rest = Quaternion.Inverse(parentBody.transform.rotation) * bone.rotation;
                        leg.KneeBent = bent;
                        r.legs.Add(leg);
                    }
                    if (part.Tone > 0f)
                    {
                        // straight knees and elbows fold a little; every joint else is held where it was
                        float target = part.Absolute && part.Bent > 0f ? Mathf.Max(0f, part.Bent - bent) : 0f;
                        target = Mathf.Min(target, Mathf.Max(0f, high - 5f));
                        r.tones.Add(new Tone
                        {
                            Child = body, Parent = parentBody, Gain = part.Tone, Target = target * Mathf.Deg2Rad, OneWay = part.OneWay,
                            Axis = Quaternion.Inverse(parentBody.transform.rotation) * hinge,
                            Rest = Quaternion.Inverse(parentBody.transform.rotation) * bone.rotation,
                        });
                    }
                }
            }
            if (ignore != null)
                foreach (var other in ignore)
                    if (Solid(other)) foreach (var c in colliders) Physics.IgnoreCollision(c, other, true);
            if (Application.isPlaying)
            {
                if (r.tones.Count > 0) toned.Add(r);
                if (r.legs.Count > 0) braced.Add(r);
                RagdollTicker.Ensure(); // the cap too waits on it once a fall is over
            }
            return r;
        }

        static Part ParentOf(Part part)
        {
            foreach (var p in Parts) if (p.Bone == part.Parent) return p;
            return part;
        }

        /// <summary>The rig's own frame at death: up the spine (hips to head), right across the hips, forward their cross.</summary>
        static void BodyFrame(Animator anim, out Vector3 up, out Vector3 right, out Vector3 forward)
        {
            Vector3 hips = anim.GetBoneTransform(HumanBodyBones.Hips).position;
            up = anim.GetBoneTransform(HumanBodyBones.Head).position - hips;
            up = up.sqrMagnitude > 1e-6f ? up.normalized : anim.transform.up;
            right = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg).position - anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position;
            right -= up * Vector3.Dot(right, up);
            if (right.sqrMagnitude < 1e-6f) right = Vector3.ProjectOnPlane(anim.transform.right, up);
            right = right.sqrMagnitude > 1e-6f ? right.normalized : Vector3.Cross(up, Vector3.forward).normalized;
            forward = Vector3.Cross(right, up);
        }

        /// <summary>Which way a part's bone points (world), its own length: to the next bone, the head up from the neck.</summary>
        static Vector3 Along(Animator anim, Part part, Transform bone, Vector3 up)
        {
            Vector3 d;
            if (part.Bone == HumanBodyBones.Head)
            {
                var neck = anim.GetBoneTransform(HumanBodyBones.Neck);
                d = neck != null ? bone.position - neck.position : up;
            }
            else
            {
                var to = part.To != HumanBodyBones.LastBone ? anim.GetBoneTransform(part.To) : null;
                if (to == null && part.Bone == HumanBodyBones.Spine) to = anim.GetBoneTransform(HumanBodyBones.Head);
                d = to != null ? to.position - bone.position : up;
            }
            return d.sqrMagnitude > 1e-8f ? d.normalized : up;
        }

        /// <summary><paramref name="axis"/> square to the bone <paramref name="d"/>, unit; zero when the two lie nearly along each other.</summary>
        static Vector3 Across(Vector3 axis, Vector3 d)
        {
            axis -= d * Vector3.Dot(axis, d);
            return axis.sqrMagnitude > 0.09f ? axis.normalized : Vector3.zero;
        }

        /// <summary>
        /// The joint's hinge (world, square to the bone; a turn about it by a positive angle bends the joint) and how far the joint is
        /// bent now from straight (degrees, for the parts whose range is from straight). A shin bends back about the body's right, a
        /// thigh and an upper arm forward about its left, a forearm toward the front of the upper arm, the spine and the neck forward;
        /// a knee or an elbow already bent shows its own hinge, which is the one taken then.
        /// </summary>
        static Vector3 Hinge(Part part, Vector3 d, Vector3 above, Vector3 up, Vector3 right, Vector3 forward, out float bent)
        {
            bent = 0f;
            Vector3 axis = Vector3.zero;
            switch (part.Joint)
            {
                case Bend.Knee:
                case Bend.Elbow:
                    if (Vector3.Angle(above, d) > 15f) axis = Across(Vector3.Cross(above, d), d);
                    if (axis == Vector3.zero) axis = part.Joint == Bend.Knee ? Across(right, d) : Across(Vector3.Cross(d, forward), d);
                    if (axis == Vector3.zero) axis = part.Joint == Bend.Knee ? Across(Vector3.Cross(forward, d), d) : Across(Vector3.Cross(d, up), d);
                    break;
                case Bend.Thigh:
                case Bend.Shoulder:
                    axis = Across(-right, d);
                    if (axis == Vector3.zero) axis = Across(Vector3.Cross(d, forward), d);
                    break;
                default:
                    axis = Across(right, d);
                    if (axis == Vector3.zero) axis = Across(Vector3.Cross(d, forward), d);
                    break;
            }
            if (axis == Vector3.zero) axis = Across(Vector3.Cross(d, Mathf.Abs(d.y) < 0.9f ? Vector3.up : Vector3.right), d);
            if (part.Absolute)
                bent = part.Joint == Bend.Knee || part.Joint == Bend.Elbow ? Vector3.SignedAngle(above, d, axis) : Vector3.SignedAngle(-up, d, axis);
            return axis;
        }

        /// <summary>Once a frame (<see cref="RagdollTicker"/>): the cap, for those over it that have had their fall (lie still, or
        /// are <see cref="SettleSeconds"/> old), the tone and the legs' two-joint muscle.</summary>
        internal static void Tick(float dt)
        {
            Prune();
            while (live.Count > lastCap)
            {
                var oldest = Oldest();
                if (oldest.Falling(Time.time)) break;
                oldest.Freeze();
                CapFrozen++;
                Prune();
            }
            dt = Mathf.Min(dt, 1f / 30f);
            for (int i = toned.Count - 1; i >= 0; i--)
                if (!toned[i].Hold(dt)) toned.RemoveAt(i);
            for (int i = braced.Count - 1; i >= 0; i--)
                if (!braced[i].Brace()) braced.RemoveAt(i);
        }

        /// <summary>
        /// One frame of the tone: each joint is pulled toward its pose at death (straight knees and elbows toward a little bend) about
        /// its hinge, the parent pushed back as much, damped, fading out over <see cref="ToneSeconds"/>. Weak on purpose: it shapes the
        /// fall and holds nothing up. Its stiffness and damping are kept within what one push a frame can carry without overshooting.
        /// The thighs, the spine and the neck are only pulled out of a bend further back than at death: folded forward (a body that
        /// sat down as it dropped) they are let be, else the pull back toward standing tips the trunk back over the folded legs.
        /// False once it has let go (or the rig froze or went).
        /// </summary>
        bool Hold(float dt)
        {
            float age = Time.time - Born;
            if (Frozen || Gone || age >= ToneSeconds) return false;
            if (dt <= 0f) return true;
            float fade = Mathf.Clamp01((ToneSeconds - age) / (ToneSeconds - ToneFull));
            foreach (var t in tones)
            {
                if (t.Child == null || t.Parent == null) return false;
                Quaternion parent = t.Parent.rotation;
                float bend = Bent(t.Parent, t.Child, t.Axis, t.Rest);
                Vector3 axis = parent * t.Axis;
                float rate = Vector3.Dot(t.Child.angularVelocity - t.Parent.angularVelocity, axis);
                float a = About(t.Child, axis), b = About(t.Parent, axis), inertia = a * b / Mathf.Max(1e-6f, a + b);
                float k = Mathf.Min(t.Gain, 0.25f * inertia / (dt * dt)), c = Mathf.Min(t.Gain * Damping, 0.5f * inertia / dt);
                float error = t.Target - bend;
                if (t.OneWay && error < 0f) error = 0f;
                float torque = k * Mathf.Clamp(error, -1f, 1f) - c * rate;
                Vector3 impulse = axis * (torque * fade * dt);
                t.Child.AddTorque(impulse, ForceMode.Impulse);
                t.Parent.AddTorque(-impulse, ForceMode.Impulse);
            }
            return true;
        }

        /// <summary>
        /// One frame of the legs' two-joint muscle (the front of the thigh runs over the hip and the knee): each knee's bend is read
        /// and the hip's backward limit set from it, the thigh's own reach with the knee near straight, less as the knee folds past
        /// <see cref="FoldFrom"/> degrees and straight once it is folded past <see cref="FoldFull"/>. A body sitting on its folded shins
        /// cannot lie back over them: it rolls back with its knees up, or its legs slide out straight.
        /// The limit only ever closes up behind the thigh: never past where the thigh is now (2 degrees behind it), nor in front of
        /// the pose at death, so it holds the thigh where the thigh has come to and never throws it forward (a runner shot with his
        /// rear thigh behind straight and that knee folded would have had it kicked forward 12 degrees in one step). A limit already
        /// set holds when the thigh is pressed back against it; it opens again as the knee straightens. Two readings a leg (the knee
        /// and the hip), the limit set only when it moves by half a degree. False once the rig froze or went.
        /// </summary>
        bool Brace()
        {
            if (Frozen || Gone) return false;
            for (int i = 0; i < legs.Count; i++)
            {
                var leg = legs[i];
                if (leg.Hip == null || leg.Pelvis == null || leg.Thigh == null || leg.Shin == null) return false;
                float knee = leg.KneeBent + Bent(leg.Thigh, leg.Shin, leg.Axis, leg.Rest) * Mathf.Rad2Deg;
                // the thigh's backward reach from straight, and the limit as built drawn forward by as much it lost (never near the front)
                float reach = Mathf.Lerp(leg.Reach, 0f, Mathf.InverseLerp(FoldFrom, FoldFull, knee));
                float low = Mathf.Min(leg.Low + (reach - leg.Reach), leg.High - 10f);
                // closed no further than just behind the thigh (or where it was set already), never in front of the pose at death
                float hip = Bent(leg.Pelvis, leg.Thigh, leg.HipAxis, leg.HipRest) * Mathf.Rad2Deg;
                low = Mathf.Max(leg.Low, Mathf.Min(low, Mathf.Max(leg.Set, Mathf.Min(-2f, hip - 2f))));
                if (Mathf.Abs(low - leg.Set) < 0.5f) continue;
                leg.Set = low;
                legs[i] = leg;
                leg.Hip.lowTwistLimit = new SoftJointLimit { limit = low };
            }
            return true;
        }

        /// <summary>How far <paramref name="child"/> has turned about <paramref name="axis"/> (the parent's frame) from its rotation
        /// <paramref name="rest"/> in that frame at death (radians, -pi..pi, bending positive).</summary>
        static float Bent(Rigidbody parent, Rigidbody child, Vector3 axis, Quaternion rest)
        {
            Quaternion turn = Quaternion.Inverse(parent.rotation) * child.rotation * Quaternion.Inverse(rest);
            if (turn.w < 0f) turn = new Quaternion(-turn.x, -turn.y, -turn.z, -turn.w);
            float s = turn.x * axis.x + turn.y * axis.y + turn.z * axis.z;
            return 2f * Mathf.Atan2(s, turn.w);
        }

        /// <summary>A body's moment of inertia about a world axis through its centre of mass (kg m^2).</summary>
        static float About(Rigidbody body, Vector3 axis)
        {
            Vector3 l = Quaternion.Inverse(body.rotation * body.inertiaTensorRotation) * axis;
            Vector3 i = body.inertiaTensor;
            return i.x * l.x * l.x + i.y * l.y * l.y + i.z * l.z * l.z;
        }

        /// <summary>Every limb moving at <paramref name="velocity"/> (m/s; never upward): the walk or run the body was in goes on into
        /// its fall, so it goes over the way it was going instead of dropping on the spot.</summary>
        public void Move(Vector3 velocity)
        {
            if (Frozen) return;
            velocity.y = Mathf.Min(0f, velocity.y);
            foreach (var b in Bodies) if (b != null) b.linearVelocity = velocity;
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
            tones.Clear();
            legs.Clear();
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
            tones.Clear();
            legs.Clear();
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
