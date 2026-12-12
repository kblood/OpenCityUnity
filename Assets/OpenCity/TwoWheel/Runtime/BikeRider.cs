using System;
using System.Collections.Generic;
using System.Globalization;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.TwoWheel
{
    /// <summary>
    /// Puts the Humanoid player on a two-wheeler and keeps it there. Add it to the player's root (the PlayerMotor's object;
    /// any root with a Humanoid Animator below it works), call <see cref="Setup"/> with the bike's visual root and its spec,
    /// fill <see cref="Input"/> every frame from the core, and call <see cref="Mount"/>, <see cref="Dismount"/> and
    /// <see cref="Crash"/>. Each LateUpdate (execution order 100, after the bike's visual pose is set) it solves the pose:
    /// the Animator is off while the rider is on the bike, a base muscle pose comes from a HumanPoseHandler, the hips are
    /// pinned to HP_Seat, and analytic two-bone IK puts the hands on HP_Grip_L/R and the feet on HP_Foot_L/R (pedals or pegs),
    /// the left foot (the spec's footDownSide) on the ground at HP_FootDown_L when the core says FootDown.
    /// Mount is a swing of the far leg over the rear from the spec's entry point; dismount its reverse; a crash throws the
    /// rider clear (sphere sweeps against the city, never through it), lays it down and stands it up again. On foot again
    /// it hands back to the Animator, CharacterController, FootIK and PlayerMotor with a short blend.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class BikeRider : MonoBehaviour
    {
        public enum Phase { OnFoot, Mounting, Riding, Dismounting, Crashing, Lying, GettingUp, HandingBack }

        // ---- tuning ----
        [Tooltip("Nominal mount and dismount time, s (stretched when MaxBoneSpeed needs it).")]
        public float MountSeconds = 1.0f;
        [Tooltip("Cap on the speed of any effector during mount and dismount, m/s (5 cm a frame at 60 fps is 3 m/s); 0 = no cap.")]
        public float MaxBoneSpeed = 2.7f;
        public float HandOverSeconds = 0.25f, FootDownBlendSeconds = 0.25f, LieSeconds = 1.0f, GetUpSeconds = 1.05f;
        [Tooltip("Hip-joint midpoint above the seat hard point, m.")]
        public float SeatToHip = 0.09f;
        [Tooltip("The rider leaves the bike with its velocity plus this toss (up, forward), m/s.")]
        public Vector2 CrashToss = new Vector2(1.6f, 0.6f);
        [Tooltip("Layers the rider's feet, the crash body and the get-up stand on (default: all but Ignore Raycast and Vehicle).")]
        public LayerMask GroundMask = ~((1 << 2) | (1 << OpenCity.Tiers.PhysicsLayers.Vehicle));
        [Tooltip("Pose in LateUpdate (off: call PoseNow after the bike's visual pose).")]
        public bool AutoPose = true;
        [Tooltip("Move the player's root with the bike while riding (the root stays put while mounting).")]
        public bool RootFollowsBike = true;

        /// <summary>Per-frame state from the core.</summary>
        public BikeRiderInput Input;

        public Phase Current { get; private set; } = Phase.OnFoot;
        public bool OnBike => Current == Phase.Mounting || Current == Phase.Riding || Current == Phase.Dismounting;
        public Transform Bike { get; private set; }
        public BikeSpec Spec { get; private set; }
        public RiderSkeleton Skeleton { get; private set; }
        public string Problem { get; private set; }
        /// <summary>The foot-down blend (0 = both feet on the pedals or pegs, 1 = the spec-side foot on the ground).</summary>
        public float FootDownWeight { get; private set; }
        /// <summary>Seconds the current mount or dismount takes (MountSeconds stretched by the bone speed cap).</summary>
        public float TransitionSeconds { get; private set; }
        public float PhaseTime { get; private set; }

        public event Action<BikeRider> Mounted, Dismounted, Crashed, Recovered;
        public event Action<BikeRider, Phase, Phase> PhaseChanged;

        // ---- player parts ----
        PlayerMotor motor;
        CharacterController controller;
        Animator animator;
        FootIK footIK;

        // ---- bike parts ----
        Transform hpSeat, hpGripL, hpGripR, hpFootL, hpFootR, hpFootDown, crank;

        PoseTargets last;
        bool haveLast;
        RiderSkeleton.Snapshot handSnapshot;
        float transitionU;

        // ---- crash body ----
        Vector3 bodyPos, bodyVel, bodyOmega;
        Quaternion bodyRot;
        PoseTargets crashFromLocal;
        float settleTimer;
        Vector3 lieOrigin, lieHead;
        PoseTargets lieFromLocal;
        Vector3 crashFromBodyPos;
        Quaternion crashFromBodyRot;

        // ---- stats ----
        public sealed class JumpStats
        {
            public float MaxStepM, MaxSnapM, Seconds;
            public string MaxStepBone = "", MaxSnapBone = "";
            public int Frames;
            public override string ToString() => string.Format(CultureInfo.InvariantCulture,
                "{0:0.00} s, {1} frames, max bone step {2:0.0} cm ({3}), max snap {4:0.0} cm ({5})", Seconds, Frames, MaxStepM * 100f, MaxStepBone, MaxSnapM * 100f, MaxSnapBone);
        }

        /// <summary>Per phase: the largest per-frame bone displacement (in the bike's frame while on the bike, the world's
        /// otherwise) and the largest "snap" (departure from the previous frame's velocity, the second difference).</summary>
        public readonly Dictionary<Phase, JumpStats> Jumps = new Dictionary<Phase, JumpStats>();
        readonly List<Transform> jumpBones = new List<Transform>();
        Vector3[] prevPos, prevPrevPos;
        int jumpHistory;
        Phase jumpPhase;
        public readonly List<string> Log = new List<string>();

        // =================================================================================================================
        // Setup

        /// <summary>Binds the rider to a bike: its visual root (leaned and pitched) and spec. Calibrates the skeleton once.</summary>
        public bool Setup(Transform bike, BikeSpec spec)
        {
            Problem = null;
            if (OnBike) { Problem = "cannot change bikes while on one"; return false; }
            motor = GetComponent<PlayerMotor>();
            controller = GetComponent<CharacterController>();
            animator = GetComponentInChildren<Animator>();
            footIK = animator != null ? animator.GetComponent<FootIK>() : null;
            if (Skeleton == null)
            {
                Skeleton = RiderSkeleton.Bind(animator, out string why);
                if (Skeleton == null) { Problem = "skeleton: " + why; return false; }
                jumpBones.Clear();
                jumpBones.AddRange(Skeleton.Bones);
                prevPos = new Vector3[jumpBones.Count];
                prevPrevPos = new Vector3[jumpBones.Count];
                Note("skeleton " + Skeleton.Report);
            }
            Bike = bike;
            Spec = spec;
            hpSeat = Find(bike, "HP_Seat");
            hpGripL = Find(bike, "HP_Grip_L");
            hpGripR = Find(bike, "HP_Grip_R");
            hpFootL = Find(bike, "HP_Foot_L");
            hpFootR = Find(bike, "HP_Foot_R");
            hpFootDown = Find(bike, "HP_FootDown_L") ?? Find(bike, "HP_FootDown_R");
            crank = Find(bike, "Crank");
            var missing = new List<string>();
            if (hpSeat == null) missing.Add("HP_Seat");
            if (hpGripL == null) missing.Add("HP_Grip_L");
            if (hpGripR == null) missing.Add("HP_Grip_R");
            if (hpFootL == null) missing.Add("HP_Foot_L");
            if (hpFootR == null) missing.Add("HP_Foot_R");
            if (missing.Count > 0) { Problem = "bike lacks " + string.Join(", ", missing); return false; }
            return true;
        }

        static Transform Find(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var r = Find(root.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        /// <summary>The spec's entry point on the ground beside the bike (where a mount starts and a dismount ends).</summary>
        public Vector3 EntryWorld => GroundAt(BikeGround(Spec.Entry.x, Spec.Entry.z));
        public float EntryYawDeg => Yaw.eulerAngles.y;

        // =================================================================================================================
        // Calls

        /// <summary>Starts the mount from where the player stands (put it at <see cref="EntryWorld"/> facing the bike's way
        /// first; up to 1.5 m off is blended). Ends seated, on the pedals or pegs, or with the foot down if
        /// <see cref="Input"/>.State is FootDown. Instant puts the rider on the bike at once (spawning onto a bike).</summary>
        public bool Mount(bool instant = false)
        {
            if (Bike == null || Skeleton == null) { Problem = "Setup first"; return false; }
            if (Current != Phase.OnFoot && Current != Phase.HandingBack) { Problem = $"cannot mount while {Current}"; return false; }
            if (!instant && Vector3.Distance(Flat(transform.position), Flat(EntryWorld)) > 1.5f) { Problem = "too far from the entry point"; return false; }
            handSnapshot = instant ? null : Skeleton.Capture();
            TakeOver();
            FootDownWeight = Input.State == RiderState.FootDown ? 1f : 0f;
            if (instant)
            {
                SetPhase(Phase.Riding);
                Mounted?.Invoke(this);
                return true;
            }
            TransitionSeconds = TransitionTime();
            transitionU = 0f;
            SetPhase(Phase.Mounting);
            return true;
        }

        /// <summary>Starts the dismount (the bike should be stopped; the caller holds it upright or at the foot-down lean).
        /// Ends standing at the entry point, handed back to the PlayerMotor.</summary>
        public bool Dismount()
        {
            if (Current != Phase.Riding) { Problem = $"cannot dismount while {Current}"; return false; }
            TransitionSeconds = TransitionTime();
            transitionU = 1f;
            SetPhase(Phase.Dismounting);
            return true;
        }

        /// <summary>Throws the rider off: it leaves with <paramref name="bikeVelocity"/> plus a small toss, tumbles (never
        /// through city geometry), lies about a second, gets up and is handed back to the PlayerMotor. The bike is left to the caller.</summary>
        public bool Crash(Vector3 bikeVelocity)
        {
            if (!OnBike) { Problem = $"cannot crash while {Current}"; return false; }
            if (!haveLast) Solve(Time.deltaTime);
            Vector3 fwd = Flat(Bike.forward).normalized;
            if (fwd.sqrMagnitude < 0.5f) fwd = Flat(transform.forward).normalized;
            bodyPos = last.HipMid;
            bodyRot = last.Pelvis;
            bodyVel = bikeVelocity + Vector3.up * CrashToss.x + fwd * CrashToss.y;
            float speed = Flat(bikeVelocity).magnitude;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            float lean = Input.LeanRad;
            bodyOmega = right * Mathf.Clamp(speed * 0.9f, 2.5f, 8f) + fwd * Mathf.Clamp(lean * 3f, -2f, 2f);
            crashFromBodyPos = bodyPos;
            crashFromBodyRot = bodyRot;
            crashFromLocal = ToLocal(last, bodyPos, bodyRot);
            settleTimer = 0f;
            SetPhase(Phase.Crashing);
            Crashed?.Invoke(this);
            return true;
        }

        /// <summary>Solves and applies the pose now (when AutoPose is off, after the bike's visual pose is set).</summary>
        public void PoseNow() => Step(Time.deltaTime);

        void LateUpdate()
        {
            if (AutoPose) Step(Time.deltaTime);
        }

        // =================================================================================================================
        // The frame

        void Step(float dt)
        {
            if (Skeleton == null) return;
            PhaseTime += dt;
            switch (Current)
            {
                case Phase.OnFoot:
                    return;
                case Phase.HandingBack:
                {
                    float w = Ease(Mathf.Clamp01(PhaseTime / HandOverSeconds));
                    Skeleton.BlendFrom(handSnapshot, w);
                    Measure();
                    if (PhaseTime >= HandOverSeconds)
                    {
                        if (motor != null) motor.enabled = true;
                        SetPhase(Phase.OnFoot);
                        Recovered?.Invoke(this);
                    }
                    return;
                }
                case Phase.Mounting:
                case Phase.Dismounting:
                case Phase.Riding:
                    if (Bike == null) { Problem = "the bike is gone"; Fallback(); return; }
                    Solve(dt);
                    return;
                case Phase.Crashing:
                case Phase.Lying:
                case Phase.GettingUp:
                    CrashStep(dt);
                    return;
            }
        }

        void Solve(float dt)
        {
            float fdWant = Input.State == RiderState.FootDown ? 1f : 0f;
            FootDownWeight = Mathf.MoveTowards(FootDownWeight, fdWant, dt / Mathf.Max(0.01f, FootDownBlendSeconds));

            PoseTargets t;
            if (Current == Phase.Riding) t = Seated(Ease(FootDownWeight), true);
            else
            {
                float du = dt / Mathf.Max(0.05f, TransitionSeconds);
                transitionU = Mathf.Clamp01(transitionU + (Current == Phase.Mounting ? du : -du));
                t = MountPose(transitionU, Ease(FootDownWeight));
            }
            if (RootFollowsBike && Current == Phase.Riding)
                transform.SetPositionAndRotation(BikeGround(0f, Spec.Seat.z), Yaw);
            Skeleton.Apply(t);
            last = t;
            haveLast = true;
            if (Current == Phase.Mounting && handSnapshot != null && PhaseTime < HandOverSeconds)
                Skeleton.BlendFrom(handSnapshot, Ease(PhaseTime / HandOverSeconds));
            Measure();

            if (Current == Phase.Mounting && transitionU >= 1f)
            {
                SetPhase(Phase.Riding);
                Mounted?.Invoke(this);
            }
            else if (Current == Phase.Dismounting && transitionU <= 0f)
            {
                HandBack(EntryWorld, EntryYawDeg, t);
                Dismounted?.Invoke(this);
            }
        }

        // =================================================================================================================
        // Bike frames

        Quaternion Yaw
        {
            get
            {
                Vector3 f = Flat(Bike.forward);
                if (f.sqrMagnitude < 1e-6f) f = Flat(Bike.up * -1f);
                return Quaternion.LookRotation(f.normalized, Vector3.up);
            }
        }

        /// <summary>A model-frame (x, z) on the ground under the bike's origin, in the bike's heading (no lean, no pitch).</summary>
        Vector3 BikeGround(float x, float z) => GroundPlane() + Yaw * new Vector3(x, 0f, z);

        Vector3 GroundPlane()
        {
            // The bike's model origin is on the ground between the contact patches; with pitch it is the contact patch's.
            Vector3 o = Bike.position;
            return GroundAt(o, o.y);
        }

        Vector3 GroundAt(Vector3 p) => GroundAt(p, BikeGroundY());

        float BikeGroundY() => Bike != null ? Bike.position.y : transform.position.y;

        Vector3 GroundAt(Vector3 p, float fallbackY)
        {
            if (Physics.Raycast(new Vector3(p.x, p.y + 1.2f, p.z), Vector3.down, out var hit, 3f, GroundMask, QueryTriggerInteraction.Ignore))
                return hit.point;
            return new Vector3(p.x, fallbackY, p.z);
        }

        bool GroundHit(Vector3 p, out RaycastHit hit) =>
            Physics.Raycast(new Vector3(p.x, p.y + 1.2f, p.z), Vector3.down, out hit, 3.5f, GroundMask, QueryTriggerInteraction.Ignore);

        float CrankPhase()
        {
            if (crank != null && hpFootR != null && hpFootR.IsChildOf(crank))
            {
                Vector3 d = Quaternion.Inverse(Bike.rotation) * (hpFootR.position - crank.position);
                return Mathf.Atan2(d.z, d.y);
            }
            return Input.CrankRad;
        }

        // =================================================================================================================
        // Seated (riding) pose

        const float PedalContact = 0.016f, PegContact = 0.018f, PegContactBack = 0.04f;

        PoseTargets Seated(float footDownW, bool withCues)
        {
            var s = Spec;
            Quaternion B = Bike.rotation;
            Vector3 up = B * Vector3.up, fwd = B * Vector3.forward, right = B * Vector3.right;
            float lean = Input.LeanRad, speed = Mathf.Abs(Input.SpeedMps);
            float pitch = withCues ? Input.PitchRad : 0f;
            bool pedal = s.Pedals;
            float torsoLean = s.TorsoLeanRad;
            float hipFwd = pedal ? 0.03f : 0.02f;

            if (withCues)
            {
                bool trick = Input.State == RiderState.Wheelie || Input.State == RiderState.Stoppie;
                torsoLean += pitch * (trick ? 0.6f : 0.3f);                     // weight forward on a wheelie, back on a stoppie
                torsoLean += 0.05f * Mathf.Clamp01(Input.Throttle) - 0.04f * Mathf.Clamp01(Input.Brake);
                if (Input.State == RiderState.Wheelie) hipFwd += 0.02f;
                if (Input.State == RiderState.Stoppie) hipFwd -= 0.025f;
            }
            float tilt = torsoLean * (pedal ? 0.45f : 0.35f);
            var t = new PoseTargets
            {
                Pelvis = B * Quaternion.AngleAxis(tilt * Mathf.Rad2Deg, Vector3.right),
                HipMid = hpSeat.position + up * SeatToHip + fwd * hipFwd,
                GripL = 1f,
                GripR = 1f,
                ReachAssist = true,
                FootContactBack = pedal ? 0f : PegContactBack,
            };

            // Torso: lean forward from the bike's up; extra lean into the turn on the motorcycle, a counter-lean at a
            // bicycle's walking pace.
            float k = pedal ? Mathf.Lerp(-0.25f, 0.05f, Mathf.Clamp01(speed / 5f)) : Mathf.Lerp(-0.12f, 0.15f, Mathf.Clamp01((speed - 2f) / 6f));
            if (!withCues) k = 0f;
            Vector3 torso = Quaternion.AngleAxis(torsoLean * Mathf.Rad2Deg, right) * up;
            torso = Quaternion.AngleAxis(k * lean * Mathf.Rad2Deg, fwd) * torso;
            t.TorsoDir = torso;
            t.TorsoTwistDeg = withCues ? -Input.SteerRad * Mathf.Rad2Deg * 0.25f : 0f;

            // Head: along the travel, a little down, looking into the turn, rolled at most a quarter of the bike's lean.
            Vector3 travel = Flat(fwd).sqrMagnitude > 1e-4f ? Flat(fwd).normalized : Flat(transform.forward).normalized;
            Vector3 look = Quaternion.AngleAxis(-lean * 0.35f * Mathf.Rad2Deg, Vector3.up) * travel;
            look = (look - Vector3.up * 0.12f).normalized;
            t.Look = look;
            t.HeadUp = Quaternion.AngleAxis(lean * 0.25f * Mathf.Rad2Deg, travel) * Vector3.up;

            // Hands on the grips, in the bar's frame (steered with the bars).
            Vector3 gl = hpGripL.position, gr = hpGripR.position;
            Vector3 br = (gr - gl).normalized;
            Vector3 bu = Vector3.ProjectOnPlane(up, br).normalized;
            Vector3 bf = Vector3.Cross(br, bu);
            t.HandL = Grip(gl, bf, bu, -br);
            t.HandR = Grip(gr, bf, bu, br);

            // Feet.
            if (pedal)
            {
                float phaseR = CrankPhase();
                t.FootL = PedalFoot(hpFootL, true, phaseR + Mathf.PI, B, up, fwd, right);
                t.FootR = PedalFoot(hpFootR, false, phaseR, B, up, fwd, right);
            }
            else
            {
                float inL = Mathf.Max(0f, lean), inR = Mathf.Max(0f, -lean);  // the inside knee opens a little in a lean
                t.FootL = PegFoot(hpFootL, true, B, up, fwd, right, inL);
                t.FootR = PegFoot(hpFootR, false, B, up, fwd, right, inR);
            }

            if (footDownW > 0f && hpFootDown != null)
            {
                bool left = s.FootDownLeft;
                var ground = PlantedFoot(left, hpFootDown.position, fwd);
                ref Effector foot = ref left ? ref t.FootL : ref t.FootR;
                float lift = Mathf.Sin(Mathf.PI * footDownW) * 0.08f;
                var blended = Effector.Lerp(foot, ground, footDownW);
                blended.Point += Vector3.up * lift;
                foot = blended;
                ReachPlanted(ref t, left, footDownW, t.FootContactBack);
            }
            return t;
        }

        Effector Grip(Vector3 at, Vector3 bf, Vector3 bu, Vector3 outward)
        {
            Vector3 hf = (bf * 0.85f + outward * 0.25f - bu * 0.35f).normalized;
            Vector3 hu = Vector3.ProjectOnPlane(bu + bf * 0.25f + outward * 0.1f, hf).normalized;
            return new Effector
            {
                Point = at,
                Frame = Quaternion.LookRotation(hf, hu),
                Pole = -bu * 0.6f + outward * 0.7f - bf * 0.25f,
                Weight = 1f,
            };
        }

        Effector PedalFoot(Transform hp, bool left, float phase, Quaternion B, Vector3 up, Vector3 fwd, Vector3 right)
        {
            // Ankling: heel down over the top, toes down through the bottom of the stroke.
            float toeDown = 12f - 10f * Mathf.Cos(phase - 20f * Mathf.Deg2Rad);
            float side = left ? -1f : 1f;
            var frame = B * Quaternion.AngleAxis(side * 4f, Vector3.up) * Quaternion.AngleAxis(toeDown, Vector3.right);
            return new Effector
            {
                Point = hp.position + up * PedalContact,
                Frame = frame,
                Pole = fwd + right * side * 0.12f + up * 0.25f,
                Weight = 1f,
            };
        }

        Effector PegFoot(Transform hp, bool left, Quaternion B, Vector3 up, Vector3 fwd, Vector3 right, float inside)
        {
            float side = left ? -1f : 1f;
            var frame = B * Quaternion.AngleAxis(side * 6f, Vector3.up) * Quaternion.AngleAxis(8f, Vector3.right);
            return new Effector
            {
                Point = hp.position + up * PegContact,
                Frame = frame,
                Pole = fwd + up * 0.45f + right * side * (0.06f + 0.35f * inside),
                Weight = 1f,
            };
        }

        Effector PlantedFoot(bool left, Vector3 at, Vector3 bikeFwd)
        {
            Vector3 n = Vector3.up;
            Vector3 p = new Vector3(at.x, BikeGroundY(), at.z);
            if (GroundHit(at, out var hit)) { p = hit.point; n = hit.normal; }
            float side = left ? -1f : 1f;
            Vector3 f = Quaternion.AngleAxis(side * 10f, Vector3.up) * Flat(bikeFwd).normalized;
            return new Effector
            {
                Point = p,
                Frame = Quaternion.LookRotation(Vector3.ProjectOnPlane(f, n).normalized, n),
                Pole = Flat(bikeFwd).normalized + Vector3.Cross(Vector3.up, Flat(bikeFwd).normalized) * side * 0.35f,
                Weight = 1f,
            };
        }

        /// <summary>A planted foot the leg cannot reach: raise the heel (up to 40 degrees, about the ball), then move the
        /// hips towards it (up to 15 cm, by the blend weight).</summary>
        void ReachPlanted(ref PoseTargets t, bool left, float w, float contactBack)
        {
            var leg = left ? Skeleton.LegL : Skeleton.LegR;
            Effector foot = left ? t.FootL : t.FootR;
            Vector3 hip = t.HipMid + t.Pelvis * (left ? Skeleton.HipJointL : Skeleton.HipJointR);
            float reach = leg.Reach * 0.985f;
            const float maxDeg = 40f;
            if (Gap(foot, 0f) <= 0f) return;
            float deg;
            if (Gap(foot, maxDeg) > 0f) deg = maxDeg;
            else
            {
                float lo = 0f, hi = maxDeg;
                for (int i = 0; i < 14; i++) { float mid = (lo + hi) * 0.5f; if (Gap(foot, mid) > 0f) lo = mid; else hi = mid; }
                deg = hi;
            }
            foot.Frame = foot.Frame * Quaternion.AngleAxis(deg, Vector3.right);
            float gap = Gap(foot, 0f);
            if (gap > 0f)
            {
                Vector3 ankle = Skeleton.AnkleFor(left, foot.Point, foot.Frame, contactBack);
                t.HipMid += (ankle - hip).normalized * Mathf.Min(gap, 0.15f) * w;
            }
            if (left) t.FootL = foot; else t.FootR = foot;

            float Gap(in Effector f, float raise) =>
                Vector3.Distance(hip, Skeleton.AnkleFor(left, f.Point, f.Frame * Quaternion.AngleAxis(raise, Vector3.right), contactBack)) - reach;
        }

        // =================================================================================================================
        // Mount and dismount (u: 0 standing at the entry .. 1 seated)

        // The timeline: the swing-side foot steps in towards the bike, the support foot (the mount side's) steps to the
        // foot-down point while the hands take the grips; the swing leg goes back, up over the rear and round onto its pedal
        // or peg while the hips move over the seat; the hips sit and the support foot comes up (or stays down).
        const float USwingStep = 0.14f, USupportStart = 0.1f, UApproach = 0.24f, UOver = 0.8f, USupportUp = 0.82f, USwingEnd = 0.95f;

        PoseTargets MountPose(float u, float footDownW)
        {
            var s = Spec;
            float sd = s.MountLeft ? -1f : 1f;
            bool supportLeft = s.MountLeft;
            Quaternion Y = Yaw;
            Vector3 up = Vector3.up, gf = Y * Vector3.forward, gr = Y * Vector3.right;
            Vector3 E = s.Entry;
            Vector3 fd = s.FootDownL;
            if (s.FootDownLeft != s.MountLeft) fd.x = -fd.x;

            var T0 = Standing(GroundAt(BikeGround(E.x, E.z)), Y);
            var T3 = Seated(footDownW, true);
            Vector3 fdGround = hpFootDown != null && s.FootDownLeft == s.MountLeft
                ? GroundAt(new Vector3(hpFootDown.position.x, BikeGroundY(), hpFootDown.position.z))
                : GroundAt(BikeGround(fd.x, fd.z));
            Vector3 swingStepAt = GroundAt(BikeGround(fd.x - sd * 0.15f, fd.z - 0.25f));

            // Approach: between the feet, leaning to the bars, both hands on the grips.
            var T1 = T0;
            Quaternion turned = Y * Quaternion.AngleAxis(-sd * 16f, Vector3.up);
            T1.HipMid = GroundAt(BikeGround(fd.x - sd * 0.08f, fd.z - 0.12f)) + up * (Skeleton.HipHeight - 0.07f);
            T1.Pelvis = turned * Quaternion.AngleAxis(12f, Vector3.right);
            T1.TorsoDir = Quaternion.AngleAxis(38f, turned * Vector3.right) * up;
            T1.TorsoTwistDeg = -sd * 12f;
            T1.HandL = T3.HandL;
            T1.HandR = T3.HandR;
            T1.GripL = T1.GripR = 1f;
            T1.ReachAssist = true;
            T1.Look = (gf - up * 0.25f).normalized;
            T1.HeadUp = up;

            // Over: the hips over the bike above the seat, the torso low over the bars.
            var T2 = T1;
            T2.HipMid = hpSeat.position + up * (SeatToHip + 0.07f) + gf * 0.07f + gr * sd * 0.1f;
            T2.Pelvis = Y * Quaternion.AngleAxis(-sd * 5f, Vector3.up) * Quaternion.AngleAxis(20f, Vector3.right);
            T2.TorsoDir = Quaternion.AngleAxis(46f, gr) * up;
            T2.TorsoTwistDeg = -sd * 4f;

            PoseTargets t;
            if (u < UApproach) t = PoseTargets.Lerp(T0, T1, Ease(u / UApproach));
            else if (u < UOver) t = PoseTargets.Lerp(T1, T2, Ease((u - UApproach) / (UOver - UApproach)));
            else t = PoseTargets.Lerp(T2, T3, Ease((u - UOver) / (1f - UOver)));
            t.GripL = t.GripR = Ease(Mathf.Clamp01((u - 0.04f) / UApproach));
            t.ReachAssist = u > UApproach * 0.4f;

            // The support foot: steps to the foot-down point, stands there, then (riding) up onto its pedal or peg.
            Effector supStand = supportLeft ? T0.FootL : T0.FootR;
            Effector supPlant = PlantedFoot(supportLeft, fdGround, gf);
            Effector supSeat = supportLeft ? T3.FootL : T3.FootR;
            Effector sup;
            if (u < UApproach) sup = Step(supStand, supPlant, (u - USupportStart) / (UApproach - USupportStart), 0.07f);
            else if (u < USupportUp) sup = supPlant;
            else sup = Step(supPlant, supSeat, (u - USupportUp) / (1f - USupportUp), Vector3.Distance(supPlant.Point, supSeat.Point) > 0.05f ? 0.06f : 0f);
            if (supportLeft) t.FootL = sup; else t.FootR = sup;
            if (u >= UApproach * 0.7f && u < USupportUp + 0.06f) ReachPlanted(ref t, supportLeft, 1f, t.FootContactBack);

            // The swing foot: a step in, then back, up over the rear (the leg near straight, the knee down) and round onto
            // its pedal or peg.
            Effector swStand = supportLeft ? T0.FootR : T0.FootL;
            Effector swStep = StandFoot(swingStepAt, Quaternion.AngleAxis(-sd * 12f, Vector3.up) * gf, !supportLeft);
            Effector swSeat = supportLeft ? T3.FootR : T3.FootL;
            Effector sw;
            if (u < UApproach) sw = Step(swStand, swStep, u / USwingStep, 0.07f);
            else if (u >= USwingEnd) sw = swSeat;
            else sw = SwingFoot(Trapezoid((u - UApproach) / (USwingEnd - UApproach), 0.3f), swStep, swSeat, sd, Y);
            if (supportLeft) t.FootR = sw; else t.FootL = sw;
            return t;
        }

        static Effector Step(in Effector from, in Effector to, float x, float lift)
        {
            float a = Ease(x);
            var e = Effector.Lerp(from, to, a);
            e.Point += Vector3.up * lift * Mathf.Sin(Mathf.PI * a);
            return e;
        }

        /// <summary>The swing path, as a fraction of its length.</summary>
        Effector SwingFoot(float along, in Effector from, in Effector to, float sd, Quaternion Y)
        {
            var path = SwingPath(from.Point, to.Point, sd, Y);
            Vector3 p = PathPoint(path, along);
            float apexY = path[2].y;
            Vector3 gf = Y * Vector3.forward, gr = Y * Vector3.right;
            Quaternion apexFrame = Y * Quaternion.AngleAxis(70f, Vector3.right);
            Vector3 apexPole = -Vector3.up - gf * 0.35f;
            var e = new Effector { Point = p, Weight = 1f };
            if (along < 0.5f)
            {
                float a = along / 0.5f;
                e.Frame = Quaternion.Slerp(from.Frame, apexFrame, a);
                e.Pole = Vector3.Slerp(from.Pole.normalized, apexPole.normalized, a);
            }
            else
            {
                float a = (along - 0.5f) / 0.5f;
                e.Frame = Quaternion.Slerp(apexFrame, to.Frame, a);
                e.Pole = Vector3.Slerp(apexPole.normalized, to.Pole.normalized, a);
            }
            return e;
        }

        Vector3[] SwingPath(Vector3 from, Vector3 to, float sd, Quaternion Y)
        {
            var s = Spec;
            Vector3 g = GroundPlane();
            float top = Mathf.Max(s.Seat.y, s.SaddleTop.y) + 0.17f;
            float z = s.Seat.z;
            return new[]
            {
                from,
                g + Y * new Vector3(Vector3.Dot(from - g, Y * Vector3.right) * 0.5f, 0.45f, z - 0.36f),
                g + Y * new Vector3(0f, top, z - 0.62f),
                g + Y * new Vector3(-sd * 0.27f, top - 0.08f, z - 0.42f),
                to + Vector3.up * 0.05f,
                to,
            };
        }

        static Vector3 PathPoint(Vector3[] pts, float along)
        {
            // Arc length along a Catmull-Rom through the points, sampled.
            const int N = 24;
            int segs = pts.Length - 1;
            var samples = new List<Vector3>(segs * N + 1);
            for (int i = 0; i < segs; i++)
            {
                Vector3 p0 = pts[Mathf.Max(0, i - 1)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Mathf.Min(pts.Length - 1, i + 2)];
                for (int k = 0; k < N; k++) samples.Add(CatmullRom(p0, p1, p2, p3, k / (float)N));
            }
            samples.Add(pts[pts.Length - 1]);
            float total = 0f;
            var cum = new float[samples.Count];
            for (int i = 1; i < samples.Count; i++) { total += Vector3.Distance(samples[i - 1], samples[i]); cum[i] = total; }
            float want = Mathf.Clamp01(along) * total;
            for (int i = 1; i < samples.Count; i++)
                if (cum[i] >= want)
                {
                    float seg = cum[i] - cum[i - 1];
                    return Vector3.Lerp(samples[i - 1], samples[i], seg > 1e-6f ? (want - cum[i - 1]) / seg : 0f);
                }
            return samples[samples.Count - 1];
        }

        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return 0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        /// <summary>Distance fraction for a time fraction with a trapezoid speed profile (accelerate over <paramref name="ramp"/>).</summary>
        static float Trapezoid(float tau, float ramp)
        {
            tau = Mathf.Clamp01(tau);
            float vmax = 1f / (1f - ramp);
            if (tau < ramp) return 0.5f * vmax / ramp * tau * tau;
            if (tau > 1f - ramp) { float r = 1f - tau; return 1f - 0.5f * vmax / ramp * r * r; }
            return 0.5f * vmax * ramp + vmax * (tau - ramp);
        }

        /// <summary>Standing upright at a ground point, facing the frame's forward, arms at the sides.</summary>
        PoseTargets Standing(Vector3 ground, Quaternion facing)
        {
            Vector3 up = Vector3.up, f = facing * Vector3.forward, r = facing * Vector3.right;
            var t = new PoseTargets
            {
                HipMid = ground + up * (Skeleton.HipHeight - 0.015f),
                Pelvis = facing,
                TorsoDir = (up + f * 0.03f).normalized,
                Look = (f - up * 0.08f).normalized,
                HeadUp = up,
                GripL = 0f,
                GripR = 0f,
            };
            t.FootL = StandFoot(ground - r * 0.1f, f, true);
            t.FootR = StandFoot(ground + r * 0.1f, f, false);
            t.HandL = HangingHand(t, true);
            t.HandR = HangingHand(t, false);
            return t;
        }

        Effector StandFoot(Vector3 ankleOverGround, Vector3 f, bool left)
        {
            float side = left ? -1f : 1f;
            var frame = Quaternion.LookRotation(Quaternion.AngleAxis(side * 7f, Vector3.up) * f, Vector3.up);
            Vector3 g = GroundAt(ankleOverGround, ankleOverGround.y);
            // The point is the ball of the foot: the ankle stands over the given point.
            Vector3 ball = g + frame * new Vector3(0f, 0f, (left ? Skeleton.SoleBallL : Skeleton.SoleBallR).z);
            return new Effector { Point = ball, Frame = frame, Pole = f + Vector3.up * 0.1f, Weight = 1f };
        }

        Effector HangingHand(in PoseTargets t, bool left)
        {
            float side = left ? -1f : 1f;
            Vector3 up = t.Pelvis * Vector3.up, f = t.Pelvis * Vector3.forward, r = t.Pelvis * Vector3.right;
            var arm = left ? Skeleton.ArmL : Skeleton.ArmR;
            Vector3 shoulder = t.HipMid + up * (Skeleton.ShoulderHeight - Skeleton.HipHeight) + r * side * 0.18f;
            Vector3 wrist = shoulder - up * arm.Reach * 0.96f + r * side * 0.06f + f * 0.03f;
            Vector3 hf = (-up + f * 0.05f).normalized;
            var frame = Quaternion.LookRotation(hf, r * side);
            return new Effector
            {
                Point = wrist + frame * (left ? Skeleton.GripInHandL : Skeleton.GripInHandR),
                Frame = frame,
                Pole = -f + r * side * 0.4f,
                Weight = 1f,
            };
        }

        float TransitionTime()
        {
            float T = Mathf.Max(0.3f, MountSeconds);
            if (MaxBoneSpeed <= 0f) return T;
            // The fastest effector of the whole timeline, per unit of u, sampled on the bike as it stands now.
            float fd = Ease(FootDownWeight);
            const int N = 160;
            float maxPerU = 0f;
            PoseTargets prev = MountPose(0f, fd);
            for (int i = 1; i <= N; i++)
            {
                float u = i / (float)N;
                var cur = MountPose(u, fd);
                float d = Mathf.Max(Mathf.Max(Vector3.Distance(cur.HipMid, prev.HipMid), Vector3.Distance(cur.HandL.Point, prev.HandL.Point)),
                    Mathf.Max(Mathf.Max(Vector3.Distance(cur.HandR.Point, prev.HandR.Point), Vector3.Distance(cur.FootL.Point, prev.FootL.Point)), Vector3.Distance(cur.FootR.Point, prev.FootR.Point)));
                maxPerU = Mathf.Max(maxPerU, d * N);
                prev = cur;
            }
            return Mathf.Max(T, maxPerU / MaxBoneSpeed);
        }

        // =================================================================================================================
        // Crash, lying, getting up

        const float BodyRadius = 0.2f;

        void CrashStep(float dt)
        {
            switch (Current)
            {
                case Phase.Crashing:
                {
                    Integrate(dt);
                    float w = Ease(Mathf.Clamp01(PhaseTime / 0.3f));
                    var tumble = Tumble();
                    var from = ToWorld(crashFromLocal, bodyPos, bodyRot);
                    var t = PoseTargets.Lerp(from, ToWorld(tumble, bodyPos, bodyRot), w);
                    ApplyClamped(t);
                    bool grounded = OnGround();
                    if (grounded && bodyVel.magnitude < 0.45f) settleTimer += dt; else settleTimer = 0f;
                    if (settleTimer > 0.25f || PhaseTime > 4f) StartLying();
                    break;
                }
                case Phase.Lying:
                {
                    // Blend into lying on the back (0.45 s), then lie still.
                    float w = Ease(Mathf.Clamp01(PhaseTime / 0.45f));
                    var lie = LyingPose();
                    var t = PoseTargets.Lerp(ToWorld(lieFromLocal, crashFromBodyPos, crashFromBodyRot), lie, w);
                    ApplyClamped(t);
                    if (PhaseTime >= 0.45f + LieSeconds) SetPhase(Phase.GettingUp);
                    break;
                }
                case Phase.GettingUp:
                {
                    float u = Mathf.Clamp01(PhaseTime / GetUpSeconds);
                    var t = GetUpPose(u);
                    ApplyClamped(t);
                    if (u >= 1f)
                    {
                        Vector3 f = Flat(-lieHead).normalized;
                        HandBack(GroundAt(lieOrigin + f * 0.42f), Quaternion.LookRotation(f, Vector3.up).eulerAngles.y, t);
                    }
                    break;
                }
            }
        }

        void Integrate(float dt)
        {
            int steps = Mathf.Max(1, Mathf.CeilToInt(dt / (1f / 120f)));
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                bodyVel += Physics.gravity * h;
                Vector3 move = bodyVel * h;
                float len = move.magnitude;
                if (len > 1e-6f && Physics.SphereCast(bodyPos, BodyRadius, move / len, out var hit, len + 0.01f, GroundMask, QueryTriggerInteraction.Ignore))
                {
                    bodyPos += move / len * Mathf.Max(0f, hit.distance - 0.01f);
                    Vector3 n = hit.normal;
                    float vn = Vector3.Dot(bodyVel, n);
                    if (vn < 0f)
                    {
                        Vector3 vt = bodyVel - vn * n;
                        bodyVel = vt * 0.7f - vn * 0.2f * n;
                        bodyOmega *= 0.6f;
                    }
                }
                else bodyPos += move;
                // Depenetrate (a start inside something, or a resting contact).
                var overlaps = Physics.OverlapSphere(bodyPos, BodyRadius * 0.98f, GroundMask, QueryTriggerInteraction.Ignore);
                foreach (var c in overlaps)
                {
                    if (Physics.ComputePenetration(sphereProbe, bodyPos, Quaternion.identity, c, c.transform.position, c.transform.rotation, out Vector3 dir, out float dist))
                    {
                        bodyPos += dir * (dist + 0.001f);
                        float vn = Vector3.Dot(bodyVel, dir);
                        if (vn < 0f) bodyVel -= vn * dir;
                    }
                }
                if (OnGround())
                {
                    Vector3 vt = new Vector3(bodyVel.x, 0f, bodyVel.z);
                    float drop = 0.85f * 9.81f * h;
                    bodyVel -= vt.magnitude > drop ? vt.normalized * drop : vt;
                    bodyOmega *= Mathf.Exp(-5f * h);
                }
                float w = bodyOmega.magnitude;
                if (w > 1e-4f) bodyRot = Quaternion.AngleAxis(w * h * Mathf.Rad2Deg, bodyOmega / w) * bodyRot;
            }
            if (RootFollowsBike)
            {
                Vector3 g = GroundAt(bodyPos, bodyPos.y - 0.5f);
                transform.position = new Vector3(bodyPos.x, g.y, bodyPos.z);
            }
        }

        SphereCollider sphereProbeCollider;
        SphereCollider sphereProbe
        {
            get
            {
                if (sphereProbeCollider == null)
                {
                    var go = new GameObject("BikeRiderProbe") { hideFlags = HideFlags.HideAndDontSave, layer = 2 };
                    sphereProbeCollider = go.AddComponent<SphereCollider>();
                    sphereProbeCollider.radius = BodyRadius * 0.98f;
                    sphereProbeCollider.isTrigger = true;
                    go.SetActive(true);
                    go.transform.position = new Vector3(0f, -10000f, 0f);
                }
                return sphereProbeCollider;
            }
        }

        bool OnGround() => Physics.SphereCast(bodyPos + Vector3.up * 0.05f, BodyRadius * 0.9f, Vector3.down, out _, 0.12f + BodyRadius * 0.1f, GroundMask, QueryTriggerInteraction.Ignore);

        /// <summary>The tumbling body's pose in its own frame: tucked, the arms up round the head.</summary>
        PoseTargets Tumble()
        {
            var t = new PoseTargets
            {
                HipMid = Vector3.zero,
                Pelvis = Quaternion.AngleAxis(25f, Vector3.right),
                TorsoDir = Quaternion.AngleAxis(35f, Vector3.right) * Vector3.up,
                GripL = 0.4f,
                GripR = 0.4f,
            };
            t.FootL = new Effector { Point = new Vector3(-0.14f, -0.42f, 0.32f), Frame = Quaternion.AngleAxis(40f, Vector3.right), Pole = new Vector3(-0.2f, 0.4f, 1f), Weight = 1f };
            t.FootR = new Effector { Point = new Vector3(0.16f, -0.5f, 0.2f), Frame = Quaternion.AngleAxis(30f, Vector3.right), Pole = new Vector3(0.2f, 0.3f, 1f), Weight = 1f };
            t.HandL = new Effector { Point = new Vector3(-0.22f, 0.55f, 0.32f), Frame = Quaternion.LookRotation(new Vector3(0.3f, 0.6f, 0.6f), new Vector3(-1f, 0f, 0.3f)), Pole = new Vector3(-1f, -0.6f, -0.2f), Weight = 1f };
            t.HandR = new Effector { Point = new Vector3(0.22f, 0.52f, 0.34f), Frame = Quaternion.LookRotation(new Vector3(-0.3f, 0.6f, 0.6f), new Vector3(1f, 0f, 0.3f)), Pole = new Vector3(1f, -0.6f, -0.2f), Weight = 1f };
            return t;
        }

        void StartLying()
        {
            // The ground under the body; the head's direction along the ground: where the spine points, or away from a wall.
            lieOrigin = GroundAt(bodyPos, bodyPos.y - BodyRadius);
            Vector3 spine = Flat(bodyRot * Vector3.up);
            if (spine.sqrMagnitude < 0.04f) spine = Flat(bodyRot * Vector3.forward);
            if (spine.sqrMagnitude < 1e-4f) spine = Flat(transform.forward);
            lieHead = ClearLyingDirection(lieOrigin, spine.normalized);
            // The lie blends from the tumble as it stands (in the body's frame at this moment).
            var tumbleNow = ToWorld(Tumble(), bodyPos, bodyRot);
            if (PhaseTime < 0.3f) tumbleNow = PoseTargets.Lerp(ToWorld(crashFromLocal, bodyPos, bodyRot), tumbleNow, Ease(Mathf.Clamp01(PhaseTime / 0.3f)));
            crashFromBodyPos = bodyPos;
            crashFromBodyRot = bodyRot;
            lieFromLocal = ToLocal(tumbleNow, bodyPos, bodyRot);
            SetPhase(Phase.Lying);
        }

        /// <summary>A head direction near <paramref name="want"/> along which a lying body (1.8 m) and the stand-up point
        /// (the player's capsule, 0.42 m towards the feet) are clear of the city.</summary>
        Vector3 ClearLyingDirection(Vector3 origin, Vector3 want)
        {
            for (int i = 0; i < 12; i++)
            {
                float deg = (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * 30f;
                Vector3 h = Quaternion.AngleAxis(deg, Vector3.up) * want;
                Vector3 low = origin + Vector3.up * 0.18f;
                if (Physics.Raycast(low, h, 0.85f, GroundMask, QueryTriggerInteraction.Ignore)) continue;
                if (Physics.Raycast(low, -h, 1.05f, GroundMask, QueryTriggerInteraction.Ignore)) continue;
                Vector3 stand = origin - h * 0.42f;
                if (Physics.CheckCapsule(stand + Vector3.up * 0.4f, stand + Vector3.up * 1.45f, 0.3f, GroundMask, QueryTriggerInteraction.Ignore)) continue;
                return h;
            }
            return want;
        }

        PoseTargets LyingPose()
        {
            Vector3 up = Vector3.up, h = lieHead, side = Vector3.Cross(up, -h); // side: the body's right when facing -h (feet way) while sitting up
            var hipMid = lieOrigin + up * 0.11f;
            var pelvis = Quaternion.LookRotation(up, h);
            Vector3 r = pelvis * Vector3.right;
            var t = new PoseTargets
            {
                HipMid = hipMid,
                Pelvis = pelvis,
                TorsoDir = (h + up * 0.06f).normalized,
                Look = (up + h * 0.15f).normalized,
                HeadUp = h,
                GripL = 0.25f,
                GripR = 0.25f,
            };
            for (int k = 0; k < 2; k++)
            {
                bool left = k == 0;
                float sgn = left ? -1f : 1f;
                var leg = left ? Skeleton.LegL : Skeleton.LegR;
                Vector3 ankle = hipMid + (left ? pelvis * Skeleton.HipJointL : pelvis * Skeleton.HipJointR) - h * leg.Reach * 0.94f + r * sgn * 0.07f;
                ankle.y = lieOrigin.y + Skeleton.AnkleHeight * 0.9f;
                var frame = Quaternion.LookRotation((up + r * sgn * 0.6f).normalized, h);
                var foot = new Effector { Point = ankle + frame * (left ? Skeleton.SoleBallL : Skeleton.SoleBallR), Frame = frame, Pole = (up + r * sgn * 0.3f), Weight = 1f };
                if (left) t.FootL = foot; else t.FootR = foot;
                Vector3 hand = hipMid + h * 0.25f + r * sgn * 0.55f;
                hand.y = lieOrigin.y + 0.05f;
                var hframe = Quaternion.LookRotation((r * sgn + h * 0.2f).normalized, -up);
                var eff = new Effector { Point = hand, Frame = hframe, Pole = -up - h * 0.3f, Weight = 1f };
                if (left) t.HandL = eff; else t.HandR = eff;
            }
            return t;
        }

        /// <summary>From lying on the back to standing, facing the feet's way: sit up, feet in, a hand down, crouch, stand.</summary>
        PoseTargets GetUpPose(float u)
        {
            Vector3 up = Vector3.up, f = Flat(-lieHead).normalized;
            Quaternion F = Quaternion.LookRotation(f, up);
            Vector3 r = F * Vector3.right;
            Vector3 o = lieOrigin;
            var K0 = LyingPose();

            var K1 = new PoseTargets
            {
                HipMid = o + up * 0.11f,
                Pelvis = F * Quaternion.AngleAxis(-25f, Vector3.right),
                TorsoDir = (up + f * 0.45f).normalized,
                Look = (f - up * 0.2f).normalized,
                HeadUp = up,
                GripL = 0.3f,
                GripR = 0.3f,
            };
            K1.FootL = FlatFoot(o + f * 0.5f - r * 0.16f, f, true, up * 0.7f + f);
            K1.FootR = FlatFoot(o + f * 0.46f + r * 0.16f, f, false, up * 0.7f + f);
            K1.HandL = new Effector { Point = o - f * 0.18f - r * 0.32f + up * 0.03f, Frame = Quaternion.LookRotation((-f - r * 0.4f).normalized, up), Pole = -f - r, Weight = 1f };
            K1.HandR = new Effector { Point = o - f * 0.15f + r * 0.32f + up * 0.03f, Frame = Quaternion.LookRotation((-f + r * 0.4f).normalized, up), Pole = -f + r, Weight = 1f };

            var K2 = new PoseTargets
            {
                HipMid = o + f * 0.3f + up * 0.48f,
                Pelvis = F * Quaternion.AngleAxis(35f, Vector3.right),
                TorsoDir = (up + f * 1.0f).normalized,
                Look = (f - up * 0.3f).normalized,
                HeadUp = up,
                GripL = 0.3f,
                GripR = 0.3f,
            };
            K2.FootL = FlatFoot(o + f * 0.44f - r * 0.15f, f, true, f + up * 0.3f + -r * 0.2f);
            K2.FootR = FlatFoot(o + f * 0.42f + r * 0.15f, f, false, f + up * 0.3f + r * 0.2f);
            // Hands pushing on the knees.
            K2.HandL = new Effector { Point = o + f * 0.62f - r * 0.17f + up * 0.47f, Frame = Quaternion.LookRotation((f - up * 0.6f).normalized, up), Pole = -f * 0.3f - r - up * 0.4f, Weight = 1f };
            K2.HandR = new Effector { Point = o + f * 0.62f + r * 0.17f + up * 0.47f, Frame = Quaternion.LookRotation((f - up * 0.6f).normalized, up), Pole = -f * 0.3f + r - up * 0.4f, Weight = 1f };

            var K3 = Standing(GroundAt(o + f * 0.42f), F);

            PoseTargets t;
            if (u < 0.35f) t = PoseTargets.Lerp(K0, K1, Ease(u / 0.35f));
            else if (u < 0.68f) t = PoseTargets.Lerp(K1, K2, Ease((u - 0.35f) / 0.33f));
            else t = PoseTargets.Lerp(K2, K3, Ease((u - 0.68f) / 0.32f));
            return t;
        }

        Effector FlatFoot(Vector3 ankleOver, Vector3 f, bool left, Vector3 pole)
        {
            var e = StandFoot(ankleOver, f, left);
            e.Pole = pole;
            return e;
        }

        /// <summary>Applies a crash-phase pose, then keeps every limb out of the ground and walls (lifts or pushes the whole body).</summary>
        void ApplyClamped(in PoseTargets t)
        {
            Skeleton.Apply(t);
            last = t;
            haveLast = true;
            Vector3 push = Vector3.zero;
            float lift = 0f;
            Vector3 hips = Skeleton.Hips.position;
            foreach (var (bone, radius) in ClampBones())
            {
                if (bone == null) continue;
                Vector3 p = bone.position;
                if (GroundHit(new Vector3(p.x, Mathf.Max(p.y, hips.y), p.z), out var g))
                    lift = Mathf.Max(lift, g.point.y + radius - p.y);
                Vector3 d = p - hips;
                float len = d.magnitude;
                if (len > 0.05f && Physics.Raycast(hips, d / len, out var wall, len + radius, GroundMask, QueryTriggerInteraction.Ignore) && wall.normal.y < 0.6f)
                {
                    float pen = len + radius - wall.distance;
                    Vector3 need = Vector3.ProjectOnPlane(wall.normal, Vector3.up).normalized * pen;
                    if (need.sqrMagnitude > push.sqrMagnitude) push = need;
                }
            }
            if (lift > 0f || push.sqrMagnitude > 0f)
            {
                Vector3 move = Vector3.up * Mathf.Max(0f, lift) + push;
                Skeleton.Hips.position += move;
                if (Current == Phase.Crashing)
                {
                    bodyPos += move;
                    if (lift > 0f && bodyVel.y < 0f) bodyVel.y = 0f;
                    float into = Vector3.Dot(bodyVel, push.normalized);
                    if (push.sqrMagnitude > 0f && into < 0f) bodyVel -= into * push.normalized;
                }
                else if (Current == Phase.Lying || Current == Phase.GettingUp) lieOrigin += push;
            }
            Measure();
        }

        IEnumerable<(Transform, float)> ClampBones()
        {
            var s = Skeleton;
            yield return (s.Head, 0.11f);
            yield return (s.UpperChest, 0.12f);
            yield return (s.Hips, 0.1f);
            yield return (s.ArmL.B, 0.045f);
            yield return (s.ArmR.B, 0.045f);
            yield return (s.ArmL.C, 0.035f);
            yield return (s.ArmR.C, 0.035f);
            yield return (s.LegL.B, 0.06f);
            yield return (s.LegR.B, 0.06f);
            yield return (s.LegL.C, 0.05f);
            yield return (s.LegR.C, 0.05f);
            if (s.ToesL != null) yield return (s.ToesL, 0.025f);
            if (s.ToesR != null) yield return (s.ToesR, 0.025f);
        }

        // =================================================================================================================
        // Hand-over

        /// <summary>Turns the player's own locomotion off (the Animator, FootIK, CharacterController, PlayerMotor).</summary>
        void TakeOver()
        {
            if (motor != null) motor.enabled = false;
            if (controller != null) controller.enabled = false;
            if (footIK != null) footIK.enabled = false;
            if (animator != null) animator.enabled = false;
        }

        /// <summary>Stands the player at a ground point and heading and blends from the procedural pose to the Animator's.</summary>
        void HandBack(Vector3 ground, float yawDeg, in PoseTargets final)
        {
            if (motor != null) motor.Teleport(ground, yawDeg);
            else transform.SetPositionAndRotation(ground, Quaternion.Euler(0f, yawDeg, 0f));
            if (controller != null) controller.enabled = true;
            Skeleton.Apply(final);   // the same world pose under the moved root
            handSnapshot = Skeleton.Capture();
            if (animator != null)
            {
                animator.enabled = true;
                foreach (var p in animator.parameters)
                {
                    if (p.name == "Speed" && p.type == AnimatorControllerParameterType.Float) animator.SetFloat("Speed", 0f);
                    if (p.name == "Grounded" && p.type == AnimatorControllerParameterType.Bool) animator.SetBool("Grounded", true);
                }
            }
            if (footIK != null) { footIK.ResetFeet(); footIK.enabled = true; }
            haveLast = false;
            SetPhase(Phase.HandingBack);
        }

        void Fallback()
        {
            // The bike vanished mid-ride: stand where the hips are.
            Vector3 p = Skeleton.Hips.position;
            HandBack(GroundAt(p, p.y - 1f), transform.eulerAngles.y, haveLast ? last : Standing(GroundAt(p, p.y - 1f), Quaternion.Euler(0f, transform.eulerAngles.y, 0f)));
        }

        // =================================================================================================================
        // Measures and helpers

        void SetPhase(Phase p)
        {
            var was = Current;
            if (was != p && Jumps.TryGetValue(was, out var j)) Note($"{was}: {j}");
            Current = p;
            PhaseTime = 0f;
            jumpHistory = 0;
            jumpPhase = p;
            if (!Jumps.ContainsKey(p)) Jumps[p] = new JumpStats();
            PhaseChanged?.Invoke(this, was, p);
        }

        void Measure()
        {
            if (jumpBones.Count == 0) return;
            var stats = Jumps[jumpPhase];
            stats.Frames++;
            stats.Seconds = PhaseTime;
            bool bikeFrame = OnBike && Bike != null;
            for (int i = 0; i < jumpBones.Count; i++)
            {
                Vector3 p = bikeFrame ? Bike.InverseTransformPoint(jumpBones[i].position) : jumpBones[i].position;
                if (jumpHistory >= 1)
                {
                    float step = Vector3.Distance(p, prevPos[i]);
                    if (step > stats.MaxStepM) { stats.MaxStepM = step; stats.MaxStepBone = jumpBones[i].name; }
                }
                if (jumpHistory >= 2)
                {
                    float snap = (p - 2f * prevPos[i] + prevPrevPos[i]).magnitude;
                    if (snap > stats.MaxSnapM) { stats.MaxSnapM = snap; stats.MaxSnapBone = jumpBones[i].name; }
                }
                prevPrevPos[i] = prevPos[i];
                prevPos[i] = p;
            }
            jumpHistory++;
        }

        void Note(string line)
        {
            Log.Add(line);
            Debug.Log("[bike-rider] " + line);
        }

        /// <summary>Hand to grip: the fist's bar point to HP_Grip, m.</summary>
        public float HandError(bool left) => Vector3.Distance(Skeleton.GripPoint(left), (left ? hpGripL : hpGripR).position);

        /// <summary>Foot to pedal or peg: the sole's contact point to the pedal or peg top over HP_Foot, m.</summary>
        public float FootError(bool left)
        {
            if (!haveLast) return float.NaN;
            var e = left ? last.FootL : last.FootR;
            return Vector3.Distance(Skeleton.SolePoint(left, last.FootContactBack), e.Point);
        }

        /// <summary>The pedal or peg contact target (HP_Foot plus the pedal's or peg's top).</summary>
        public Vector3 FootTarget(bool left)
        {
            var hp = left ? hpFootL : hpFootR;
            return hp.position + Bike.up * (Spec.Pedals ? PedalContact : PegContact);
        }

        /// <summary>The contact point of the foot's sole now (ball of the foot, or the arch over a peg).</summary>
        public Vector3 SolePoint(bool left) => Skeleton.SolePoint(left, haveLast ? last.FootContactBack : 0f);

        /// <summary>The planted foot's ball to its ground point (FootDown), m; NaN when no foot is down.</summary>
        public float PlantedError()
        {
            if (!haveLast || FootDownWeight < 0.999f || hpFootDown == null) return float.NaN;
            bool left = Spec.FootDownLeft;
            Vector3 want = PlantedFoot(left, hpFootDown.position, Bike.forward).Point;
            return Vector3.Distance(Skeleton.SolePoint(left, last.FootContactBack), want);
        }

        public float KneeFlexionDeg(bool left) => RiderSkeleton.FlexionDeg(left ? Skeleton.LegL : Skeleton.LegR);
        public float ElbowFlexionDeg(bool left) => RiderSkeleton.FlexionDeg(left ? Skeleton.ArmL : Skeleton.ArmR);
        public PoseTargets LastTargets => last;

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
        static float Ease(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

        static PoseTargets ToLocal(in PoseTargets t, Vector3 p, Quaternion r)
        {
            var ri = Quaternion.Inverse(r);
            var o = t;
            o.HipMid = ri * (t.HipMid - p);
            o.Pelvis = ri * t.Pelvis;
            o.TorsoDir = ri * t.TorsoDir;
            o.Look = ri * t.Look;
            o.HeadUp = ri * t.HeadUp;
            o.HandL = E(t.HandL); o.HandR = E(t.HandR); o.FootL = E(t.FootL); o.FootR = E(t.FootR);
            return o;
            Effector E(in Effector e) => new Effector { Point = ri * (e.Point - p), Frame = ri * e.Frame, Pole = ri * e.Pole, Weight = e.Weight };
        }

        static PoseTargets ToWorld(in PoseTargets t, Vector3 p, Quaternion r)
        {
            var o = t;
            o.HipMid = p + r * t.HipMid;
            o.Pelvis = r * t.Pelvis;
            o.TorsoDir = r * t.TorsoDir;
            o.Look = r * t.Look;
            o.HeadUp = r * t.HeadUp;
            o.HandL = E(t.HandL); o.HandR = E(t.HandR); o.FootL = E(t.FootL); o.FootR = E(t.FootR);
            return o;
            Effector E(in Effector e) => new Effector { Point = p + r * e.Point, Frame = r * e.Frame, Pole = r * e.Pole, Weight = e.Weight };
        }

        void OnDestroy()
        {
            if (sphereProbeCollider != null) Destroy(sphereProbeCollider.gameObject);
        }
    }
}
