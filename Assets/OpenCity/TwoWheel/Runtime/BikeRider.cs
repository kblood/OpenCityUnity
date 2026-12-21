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
    public sealed partial class BikeRider : MonoBehaviour
    {
        public enum Phase { OnFoot, Mounting, Riding, Dismounting, Crashing, Lying, GettingUp, HandingBack }

        // ---- tuning ----
        [Tooltip("Mount and dismount duration, in seconds.")]
        public float MountSeconds = 1.0f;
        [Tooltip("Maximum bone speed relative to a parked bike while mounting or dismounting, in m/s.")]
        public float MaxBoneSpeed = 2.85f;
        public float HandOverSeconds = 0.25f, FootDownBlendSeconds = 0.3f, LieSeconds = 1.0f, GetUpSeconds = 1.05f;
        [Tooltip("Hip-joint midpoint above the seat hard point, m.")]
        public float SeatToHip = 0.09f;
        [Tooltip("The rider leaves the bike with its velocity plus this toss (up, forward), m/s.")]
        public Vector2 CrashToss = new Vector2(1.6f, 0.6f);
        [Tooltip("Ground layers for foot placement and recovery.")]
        public LayerMask GroundMask = ~((1 << 2) | (1 << OpenCity.Tiers.PhysicsLayers.Vehicle));
        [Tooltip("Collision layers for the thrown rider, including vehicles.")]
        public LayerMask CrashMask = Physics.DefaultRaycastLayers;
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
        /// <summary>Seconds the current mount or dismount takes.</summary>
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
        Transform hpSeat, hpGripL, hpGripR, hpFootL, hpFootR, hpFootDown, crank, bikeCollisionRoot;
        const float OwnBikeGraceSeconds = 0.3f, OffBikeMps = 2f;
        // the crashed bike meets the rider only once the rider has come clear of it, and only the tumbling body, not each limb
        bool bikeSolid, bikeBlocks;
        float lieBlendSeconds = 0.45f;

        PoseTargets last;
        bool haveLast;
        RiderSkeleton.Snapshot handSnapshot, transitionPrevious, fallSnapshot;
        float transitionU;

        // ---- crash body ----
        Vector3 bodyPos, bodyVel, bodyOmega;
        Quaternion bodyRot;
        PoseTargets crashFromLocal;
        float settleTimer, crashTime, stillTimer;
        Vector3 stillAt;
        Vector3 lieOrigin, lieHead;

        // ---- stats ----
        public sealed class JumpStats
        {
            public float MaxStepM, MaxSnapM, MaxStepTime, Seconds, MaxFrameS, MaxFrameTime;
            public string MaxStepBone = "", MaxSnapBone = "";
            public int Frames;
            public override string ToString() => string.Format(CultureInfo.InvariantCulture,
                "{0:0.00} s, {1} frames, max bone step {2:0.00} cm ({3} at {4:0.00} s), max snap {5:0.00} cm ({6}), longest frame {7:0} ms at {8:0.00} s",
                Seconds, Frames, MaxStepM * 100f, MaxStepBone, MaxStepTime, MaxSnapM * 100f, MaxSnapBone, MaxFrameS * 1000f, MaxFrameTime);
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

        /// <summary>Binds the leaned and pitched visual root and spec. Pass the physics root if it owns separate colliders.</summary>
        public bool Setup(Transform bike, BikeSpec spec, Transform collisionRoot = null)
        {
            Problem = null;
            if (Current != Phase.OnFoot) { Problem = $"cannot change bikes while {Current}"; return false; }
            if (bike == null || spec == null) { Problem = "a bike and spec are required"; return false; }
            if (!BindBody()) return false;
            var seat = Find(bike, "HP_Seat");
            var gripL = Find(bike, "HP_Grip_L");
            var gripR = Find(bike, "HP_Grip_R");
            var footL = Find(bike, "HP_Foot_L");
            var footR = Find(bike, "HP_Foot_R");
            var footDown = Find(bike, spec.FootDownLeft ? "HP_FootDown_L" : "HP_FootDown_R");
            var missing = new List<string>();
            if (seat == null) missing.Add("HP_Seat");
            if (gripL == null) missing.Add("HP_Grip_L");
            if (gripR == null) missing.Add("HP_Grip_R");
            if (footL == null) missing.Add("HP_Foot_L");
            if (footR == null) missing.Add("HP_Foot_R");
            if (footDown == null) missing.Add(spec.FootDownLeft ? "HP_FootDown_L" : "HP_FootDown_R");
            if (missing.Count > 0) { Problem = "bike lacks " + string.Join(", ", missing); return false; }
            Bike = bike;
            Spec = spec;
            bikeCollisionRoot = collisionRoot != null ? collisionRoot : bike;
            hpSeat = seat;
            hpGripL = gripL;
            hpGripR = gripR;
            hpFootL = footL;
            hpFootR = footR;
            hpFootDown = footDown;
            crank = Find(bike, "Crank");
            Jumps.Clear();
            return true;
        }

        /// <summary>The player's own parts and his skeleton (bound once); false with <see cref="Problem"/> set when there is none.</summary>
        bool BindBody()
        {
            motor = GetComponent<PlayerMotor>();
            controller = GetComponent<CharacterController>();
            animator = GetComponentInChildren<Animator>();
            footIK = animator != null ? animator.GetComponent<FootIK>() : null;
            if (Skeleton != null) return true;
            Skeleton = RiderSkeleton.Bind(animator, out string why);
            if (Skeleton == null) { Problem = "skeleton: " + why; return false; }
            jumpBones.Clear();
            jumpBones.AddRange(Skeleton.Bones);
            prevPos = new Vector3[jumpBones.Count];
            prevPrevPos = new Vector3[jumpBones.Count];
            Note("skeleton " + Skeleton.Report);
            return true;
        }

        internal static Transform Find(Transform root, string name)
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
            if (Current != Phase.OnFoot) { Problem = $"cannot mount while {Current}"; return false; }
            if (!instant && Vector3.Distance(Flat(transform.position), Flat(EntryWorld)) > 1.5f) { Problem = "too far from the entry point"; return false; }
            handSnapshot = instant ? null : Skeleton.Capture();
            if (!instant) transitionPrevious = Skeleton.Capture();
            TakeOver();
            cueLean = cueHip = 0f;
            FootDownWeight = Input.State == RiderState.FootDown ? 1f : 0f;
            footDownRate = 0f;
            if (instant)
            {
                SetPhase(Phase.Riding);
                Mounted?.Invoke(this);
                return true;
            }
            TransitionSeconds = Mathf.Max(0.3f, MountSeconds);
            transitionU = 0f;
            SetPhase(Phase.Mounting);
            return true;
        }

        /// <summary>Starts the dismount (the bike should be stopped; the caller holds it upright or at the foot-down lean).
        /// Ends standing at the entry point, handed back to the PlayerMotor.</summary>
        public bool Dismount()
        {
            if (Current != Phase.Riding) { Problem = $"cannot dismount while {Current}"; return false; }
            TransitionSeconds = Mathf.Max(0.3f, MountSeconds);
            transitionU = 1f;
            transitionPrevious = Skeleton.Capture();
            SetPhase(Phase.Dismounting);
            return true;
        }

        /// <summary>Throws the rider off: it leaves with <paramref name="bikeVelocity"/> plus a small toss, tumbles (never
        /// through city geometry), lies about a second, gets up and is handed back to the PlayerMotor. The bike is left to the caller.</summary>
        public bool Crash(Vector3 bikeVelocity)
        {
            if (!OnBike) { Problem = $"cannot crash while {Current}"; return false; }
            if (!haveLast)
            {
                last = Current == Phase.Mounting ? MountPose(0f, FootDownWeight) : Seated(FootDownWeight, true);
                haveLast = true;
            }
            Vector3 fwd = Flat(Bike.forward).normalized;
            if (fwd.sqrMagnitude < 0.5f) fwd = Flat(transform.forward).normalized;
            bodyPos = last.HipMid;
            bodyRot = last.Pelvis;
            bodyVel = bikeVelocity + Vector3.up * CrashToss.x + fwd * CrashToss.y;
            float speed = Flat(bikeVelocity).magnitude;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            float lean = Input.LeanRad;
            bodyOmega = right * Mathf.Clamp(speed * 0.9f, 2.5f, 8f) + fwd * Mathf.Clamp(lean * 3f, -2f, 2f);
            crashFromLocal = ToLocal(last, bodyPos, bodyRot);
            settleTimer = crashTime = stillTimer = 0f;
            stillAt = bodyPos;
            bikeSolid = bikeBlocks = false;
            cueLean = cueHip = 0f;
            SetPhase(Phase.Crashing);
            Crashed?.Invoke(this);
            return true;
        }

        /// <summary>How fast the thrown body moves (m/s) while <see cref="Phase.Crashing"/>; zero otherwise.</summary>
        public Vector3 CrashVelocity => Current == Phase.Crashing ? bodyVel : Vector3.zero;

        /// <summary>
        /// Lane polish-3: the rider died on the bike, or thrown off it: the pose stops where it is (on foot, nothing posed any more) and
        /// the rig is the caller's (a ragdoll). The Animator, FootIK, CharacterController and PlayerMotor are not handed back: the
        /// caller stands him up again later.
        /// </summary>
        public void LetGo()
        {
            if (Current == Phase.OnFoot) return;
            Knocked = false;
            haveLast = false;
            SetPhase(Phase.OnFoot);
        }

        /// <summary>Solves and applies the pose now (when AutoPose is off, after the bike's visual pose is set).</summary>
        public void PoseNow() => Step(Time.deltaTime);

        /// <summary>The floating origin moved every root object by <paramref name="delta"/>: the world positions kept here follow.</summary>
        public void Shift(Vector3 delta)
        {
            bodyPos += delta;
            stillAt += delta;
            lieOrigin += delta;
            rootFrom += delta;
            footGroundY += delta.y;
            last.HipMid += delta;
            last.FootL.Point += delta;
            last.FootR.Point += delta;
            last.HandL.Point += delta;
            last.HandR.Point += delta;
            if (OnBike || prevPos == null) return; // bone steps are kept in the bike's frame there
            for (int i = 0; i < prevPos.Length; i++) { prevPos[i] += delta; prevPrevPos[i] += delta; }
        }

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
                        Knocked = false;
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

        float footDownRate, footGroundY = float.NaN, footGroundRate, frameSeconds;
        const float FootOverKerbMps = 2f, FootOverKerbMps2 = 40f;

        /// <summary>The foot between the pedal (0) and the road (1) speeds up over the first half of its way and slows down over the
        /// second. It has a speed of its own, so it turns round in mid-air when the bike stops again just after it crept off; a
        /// weight that just ran back threw the foot from 2.7 m/s one way to 2.7 the other in one frame.</summary>
        void AdvanceFootDown(float want, float dt)
        {
            float T = Mathf.Max(0.05f, FootDownBlendSeconds), accel = 4f / (T * T);
            int steps = Mathf.Max(1, Mathf.CeilToInt(dt * 240f));
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                float off = want - FootDownWeight;
                if (Mathf.Abs(off) < 0.002f && Mathf.Abs(footDownRate) <= 2f * accel * h) { FootDownWeight = want; footDownRate = 0f; return; }
                float speed = Mathf.Sign(off) * Mathf.Max(0f, Mathf.Sqrt(2f * accel * Mathf.Abs(off)) - 0.5f * accel * h);
                footDownRate = Mathf.MoveTowards(footDownRate, speed, accel * h);
                FootDownWeight += footDownRate * h;
                if (FootDownWeight <= 0f || FootDownWeight >= 1f) { FootDownWeight = Mathf.Clamp01(FootDownWeight); footDownRate = 0f; }
            }
        }

        void Solve(float dt)
        {
            float fdWant = Input.State == RiderState.FootDown ? 1f : 0f;
            AdvanceFootDown(fdWant, dt);
            frameSeconds = dt;

            Cues(dt);
            PoseTargets t;
            bool transitioning = Current != Phase.Riding;
            if (!transitioning) t = Seated(FootDownWeight, true);
            else
            {
                float du = dt / Mathf.Max(0.05f, TransitionSeconds);
                transitionU = Mathf.Clamp01(transitionU + (Current == Phase.Mounting ? du : -du));
                t = MountPose(transitionU, FootDownWeight);
            }
            if (RootFollowsBike && Current == Phase.Riding)
                transform.SetPositionAndRotation(BikeGround(0f, Spec.Seat.z), Yaw);
            Skeleton.Apply(t);
            last = t;
            haveLast = true;
            if (Current == Phase.Mounting && handSnapshot != null && PhaseTime < HandOverSeconds)
                Skeleton.BlendFrom(handSnapshot, Ease(PhaseTime / HandOverSeconds));
            bool reachedPose = !transitioning || LimitTransitionSpeed(dt);
            Measure();

            if (Current == Phase.Mounting && transitionU >= 1f && reachedPose)
            {
                SetPhase(Phase.Riding);
                Mounted?.Invoke(this);
            }
            else if (Current == Phase.Dismounting && transitionU <= 0f && reachedPose)
            {
                HandBack(EntryWorld, EntryYawDeg);
                Dismounted?.Invoke(this);
            }
        }

        bool LimitTransitionSpeed(float dt)
        {
            float limit = MaxBoneSpeed * dt;
            if (limit <= 0f) return true;
            float step = LargestBikeSpaceStep();
            bool reached = step <= limit;
            // A fast turn of a hinge can move the intermediate joints farther than the effector.
            // Ease the whole skeleton back toward the last displayed pose until the step is within the limit.
            for (int i = 0; i < 4 && step > limit; i++)
            {
                Skeleton.BlendFrom(transitionPrevious, 0.95f * limit / step);
                step = LargestBikeSpaceStep();
            }
            if (step > limit) Skeleton.BlendFrom(transitionPrevious, 0f);
            Skeleton.Capture(transitionPrevious);
            return reached;
        }

        float LargestBikeSpaceStep()
        {
            float squared = 0f;
            for (int i = 0; i < jumpBones.Count; i++)
                squared = Mathf.Max(squared, (Bike.InverseTransformPoint(jumpBones[i].position) - prevPos[i]).sqrMagnitude);
            return Mathf.Sqrt(squared);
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
            return Input.CrankRad + BikeSpec.RightCrankRestRad;
        }

        // =================================================================================================================
        // Seated (riding) pose

        const float PedalContact = 0.016f, PegContact = 0.018f, PegContactBack = 0.04f;

        float cueLean, cueHip;

        /// <summary>What the rider does about the bike's pitch, the throttle and the brakes: eased (0.1 s), for a wheelie begins
        /// and ends from one tick to the next.</summary>
        void Cues(float dt)
        {
            bool trick = Input.State == RiderState.Wheelie || Input.State == RiderState.Stoppie;
            float lean = Input.PitchRad * (trick ? 0.6f : 0.3f)                  // weight forward on a wheelie, back on a stoppie
                + 0.05f * Mathf.Clamp01(Input.Throttle) - 0.04f * Mathf.Clamp01(Input.Brake);
            float hip = Input.State == RiderState.Wheelie ? 0.02f : Input.State == RiderState.Stoppie ? -0.025f : 0f;
            float k = 1f - Mathf.Exp(-dt / 0.1f);
            cueLean += (lean - cueLean) * k;
            cueHip += (hip - cueHip) * k;
        }

        PoseTargets Seated(float footDownW, bool withCues)
        {
            var s = Spec;
            Quaternion B = Bike.rotation;
            Vector3 up = B * Vector3.up, fwd = B * Vector3.forward, right = B * Vector3.right;
            float lean = Input.LeanRad, speed = Mathf.Abs(Input.SpeedMps);
            bool pedal = s.Pedals;
            float torsoLean = s.TorsoLeanRad;
            float hipFwd = pedal ? 0.03f : 0.02f;

            if (withCues)
            {
                torsoLean += cueLean;
                hipFwd += cueHip;
            }
            float tilt = torsoLean * (pedal ? 0.45f : 0.35f);
            var t = new PoseTargets
            {
                Pelvis = B * Quaternion.AngleAxis(tilt * Mathf.Rad2Deg, Vector3.right),
                HipMid = hpSeat.position + up * SeatToHip + fwd * hipFwd,
                GripL = 1f,
                GripR = 1f,
                ReachAssist = 1f,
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
                // Over a kerb's edge the ground under the foot falls away or rises by 16 cm between two frames: the foot goes there.
                ground.Point.y = FootGround(ground.Point.y);
                // The heel and the hips are set for the foot on the road, then the whole leg goes there and back by the one weight:
                // reaching for the foot on its way let go of the road in one frame (the heel dropped at 4.5 m/s).
                Vector3 hips = ReachPlanted(t, left, ref ground, 1f, t.FootContactBack);
                ref Effector foot = ref left ? ref t.FootL : ref t.FootR;
                float lift = Mathf.Sin(Mathf.PI * footDownW) * 0.08f;
                var blended = Effector.Lerp(foot, ground, footDownW);
                blended.Point += Vector3.up * lift;
                foot = blended;
                t.HipMid += hips * footDownW;
            }
            else footGroundY = float.NaN;
            return t;
        }

        /// <summary>The height of the road under the coming or going foot: over a kerb's edge it moves there with a speed of its own.
        /// A foot on its way up does not follow the road down.</summary>
        float FootGround(float to)
        {
            if (float.IsNaN(footGroundY) || Mathf.Abs(to - footGroundY) > 0.4f) { footGroundRate = 0f; return footGroundY = to; }
            if (Input.State != RiderState.FootDown) to = Mathf.Max(to, footGroundY);
            int steps = Mathf.Max(1, Mathf.CeilToInt(frameSeconds * 240f));
            float h = frameSeconds / steps;
            for (int i = 0; i < steps && h > 0f; i++)
            {
                float off = to - footGroundY;
                if (Mathf.Abs(off) < 0.002f && Mathf.Abs(footGroundRate) <= 2f * FootOverKerbMps2 * h) { footGroundY = to; footGroundRate = 0f; break; }
                float speed = Mathf.Sign(off) * Mathf.Min(FootOverKerbMps, Mathf.Max(0f, Mathf.Sqrt(2f * FootOverKerbMps2 * Mathf.Abs(off)) - 0.5f * FootOverKerbMps2 * h));
                footGroundRate = Mathf.MoveTowards(footGroundRate, speed, FootOverKerbMps2 * h);
                footGroundY += footGroundRate * h;
            }
            return footGroundY;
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
        /// hips towards it (up to 15 cm, by the blend weight). The heel comes up in step with what is missing: searching for the
        /// least angle that reaches put it at 40 degrees at once where no angle did (6 cm in a frame, pulling away).</summary>
        /// <returns>What the hips must move (m).</returns>
        Vector3 ReachPlanted(in PoseTargets t, bool left, ref Effector foot, float w, float contactBack)
        {
            var leg = left ? Skeleton.LegL : Skeleton.LegR;
            Vector3 hip = t.HipMid + t.Pelvis * (left ? Skeleton.HipJointL : Skeleton.HipJointR);
            float reach = leg.Reach * 0.985f;
            const float maxDeg = 40f, least = 0.04f;
            float missing = Gap(foot, 0f), saves = missing - Gap(foot, maxDeg);
            // both start a little before the leg is stretched and the heel ends softly: at full speed at once it jumped as well
            float raise = Soft(missing, 0.015f);
            if (raise <= 0f) return Vector3.zero;
            float deg = maxDeg * (1f - Soft(1f - raise / Mathf.Max(saves, least), 0.25f)) * Mathf.Clamp01(saves / least);
            foot.Frame = foot.Frame * Quaternion.AngleAxis(deg * w, Vector3.right);
            float gap = Soft(Gap(foot, 0f), 0.005f);
            if (gap <= 0f) return Vector3.zero;
            Vector3 ankle = Skeleton.AnkleFor(left, foot.Point, foot.Frame, contactBack);
            return (ankle - hip).normalized * (Mathf.Min(gap, 0.15f) * w);

            // 0 below -m, x above m, a parabola between them
            static float Soft(float x, float m) => x <= -m ? 0f : x >= m ? x : (x + m) * (x + m) / (4f * m);

            float Gap(in Effector f, float raise) =>
                Vector3.Distance(hip, Skeleton.AnkleFor(left, f.Point, f.Frame * Quaternion.AngleAxis(raise, Vector3.right), contactBack)) - reach;
        }

        // =================================================================================================================
        // Mount and dismount (u: 0 standing at the entry .. 1 seated)

        PoseTargets MountPose(float u, float footDownW)
        {
            bool supportLeft = Spec.MountLeft;
            float side = supportLeft ? -1f : 1f;
            Quaternion yaw = Yaw;
            Vector3 forward = yaw * Vector3.forward, right = yaw * Vector3.right;

            var stand = Standing(EntryWorld, yaw);
            var seat = Seated(footDownW, true);
            var t = PoseTargets.Lerp(stand, seat, Ease(u));
            float over = Mathf.Sin(Mathf.PI * u);
            t.HipMid += (Vector3.up * 0.075f + forward * 0.035f) * over * over;
            t.TorsoDir = Quaternion.AngleAxis(20f * over, right) * t.TorsoDir;

            float hands = Ease(u / 0.68f);
            t.HandL = Effector.Lerp(stand.HandL, seat.HandL, hands);
            t.HandR = Effector.Lerp(stand.HandR, seat.HandR, hands);
            t.GripL = t.GripR = hands;
            t.ReachAssist = hands;

            Vector3 point = Spec.FootDownLeft == supportLeft
                ? hpFootDown.position
                : BikeGround(-Spec.FootDownL.x, Spec.FootDownL.z);
            var planted = PlantedFoot(supportLeft, point, forward);
            var supportStart = supportLeft ? stand.FootL : stand.FootR;
            var supportEnd = supportLeft ? seat.FootL : seat.FootR;
            var support = u < 0.35f
                ? StepFoot(supportStart, planted, u / 0.35f, 0.04f)
                : StepFoot(planted, supportEnd, (u - 0.60f) / 0.40f, 0.035f * (1f - footDownW));
            var swing = SwingFoot(u, supportLeft ? stand.FootR : stand.FootL,
                supportLeft ? seat.FootR : seat.FootL, side, yaw);
            if (supportLeft) { t.FootL = support; t.FootR = swing; }
            else { t.FootR = support; t.FootL = swing; }

            float reach = Ease((u - 0.05f) / 0.25f) * Ease((1f - u) / 0.25f);
            if (reach > 0f)
            {
                support = supportLeft ? t.FootL : t.FootR;
                Vector3 hips = ReachPlanted(t, supportLeft, ref support, reach, t.FootContactBack);
                if (supportLeft) t.FootL = support; else t.FootR = support;
                t.HipMid += hips;
            }
            return t;
        }

        static Effector StepFoot(in Effector from, in Effector to, float u, float lift)
        {
            float w = Ease(u);
            var foot = Effector.Lerp(from, to, w);
            foot.Point += Vector3.up * (lift * Mathf.Sin(Mathf.PI * w));
            return foot;
        }

        Effector SwingFoot(float u, in Effector from, in Effector to, float mountSide, Quaternion yaw)
        {
            float travel = Mathf.Clamp01((u - 0.04f) / 0.96f);
            const float apexTime = 0.57f;
            float rise = travel / apexTime;
            float fall = (travel - apexTime) / (1f - apexTime);
            float across = Ease((travel - 0.20f) / 0.57f);
            var foot = Effector.Lerp(from, to, across);

            // The sole clears the rack or pillion behind the saddle as it crosses the centre line.
            float apexY = hpSeat.position.y + (Spec.IsBicycle ? 0.07f : 0.15f);
            foot.Point.y = travel < apexTime
                ? Mathf.Lerp(from.Point.y, apexY, Ease(rise))
                : Mathf.Lerp(apexY, to.Point.y, Ease(fall));
            Vector3 forward = yaw * Vector3.forward, right = yaw * Vector3.right;
            float sweep = Mathf.Sin(Mathf.PI * travel);
            foot.Point -= forward * (sweep * sweep * (Spec.IsBicycle ? 0.41f : 0.36f));
            // Put the boot outside the bodywork before lowering it from the tail to the pedal or peg.
            float clear = Mathf.Sin(Mathf.PI * Mathf.Clamp01((travel - 0.30f) / 0.70f));
            foot.Point -= mountSide * right * (clear * clear * (Spec.IsBicycle ? 0.115f : 0.19f));
            var raisedFrame = yaw * Quaternion.AngleAxis(35f, Vector3.right);
            foot.Frame = travel < apexTime
                ? Quaternion.Slerp(from.Frame, raisedFrame, Ease(rise))
                : Quaternion.Slerp(raisedFrame, to.Frame, Ease(fall));
            foot.Pole = Vector3.Lerp(foot.Pole, -mountSide * right + forward * 0.35f, sweep * sweep);
            return foot;
        }
        /// <summary>Standing upright at a ground point, facing the frame's forward, arms at the sides.</summary>
        PoseTargets Standing(Vector3 ground, Quaternion facing, bool crashGround = false)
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
            t.FootL = StandFoot(ground - r * 0.1f, f, true, crashGround);
            t.FootR = StandFoot(ground + r * 0.1f, f, false, crashGround);
            t.HandL = HangingHand(t, true);
            t.HandR = HangingHand(t, false);
            return t;
        }

        Effector StandFoot(Vector3 ankleOverGround, Vector3 f, bool left, bool crashGround = false)
        {
            float side = left ? -1f : 1f;
            var frame = Quaternion.LookRotation(Quaternion.AngleAxis(side * 7f, Vector3.up) * f, Vector3.up);
            Vector3 g = crashGround ? CrashGroundAt(ankleOverGround) : GroundAt(ankleOverGround, ankleOverGround.y);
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
                    ApplyClamped(t, dt);
                    BlendFromFeet();
                    bool grounded = OnGround();
                    if (grounded && bodyVel.magnitude < 0.45f) settleTimer += dt; else settleTimer = 0f;
                    // hung up on the bike (it never reaches the ground): not left there head down, he rolls off it
                    if ((bodyPos - stillAt).sqrMagnitude > 0.01f) { stillAt = bodyPos; stillTimer = 0f; } else stillTimer += dt;
                    if (settleTimer > 0.25f || stillTimer > 0.4f || PhaseTime > 4f) StartLying();
                    break;
                }
                case Phase.Lying:
                {
                    // Blend into lying on the back (0.45 s, longer when the clear place is farther off), then lie still.
                    float w = Ease(Mathf.Clamp01(PhaseTime / lieBlendSeconds));
                    var lie = LyingPose();
                    Skeleton.Apply(lie);
                    Skeleton.BlendFrom(fallSnapshot, w);
                    KeepCrashClear();
                    if (PhaseTime >= lieBlendSeconds + LieSeconds)
                    {
                        fallSnapshot = null;
                        SetPhase(Phase.GettingUp);
                    }
                    break;
                }
                case Phase.GettingUp:
                {
                    float u = Mathf.Clamp01(PhaseTime / GetUpSeconds);
                    RootToFeet(u);
                    var t = GetUpPose(u);
                    ApplyClamped(t, dt);
                    if (u >= 1f)
                    {
                        Vector3 f = Flat(-lieHead).normalized;
                        HandBack(CrashGroundAt(lieOrigin + f * 0.42f), Quaternion.LookRotation(f, Vector3.up).eulerAngles.y);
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
                crashTime += h; // its own clock: PhaseTime is already at the end of the frame, 0.3 s on in a long one
                bodyVel += Physics.gravity * h;
                Vector3 move = bodyVel * h;
                float len = move.magnitude;
                bikeBlocks = bikeSolid;
                bool blocked = len > 1e-6f & CrashCast(bodyPos, BodyRadius, len > 1e-6f ? move / len : Vector3.down, len + 0.01f, out var hit);
                bikeBlocks = false;
                if (blocked)
                {
                    bodyPos += move / len * Mathf.Max(0f, hit.distance - 0.01f);
                    Vector3 n = hit.normal;
                    float vn = Vector3.Dot(bodyVel, n);
                    if (vn < 0f)
                    {
                        Vector3 vt = bodyVel - vn * n;
                        // resting on the bike is no new impact every step: that braked the slide off it to 8 cm/s
                        bodyVel = vt * (vn > -0.5f && IsBike(hit.collider) ? 1f : 0.7f) - vn * 0.2f * n;
                        bodyOmega *= 0.6f;
                    }
                    if (IsBike(hit.collider)) bodyVel += OffBike() * (3f * h); // it slides off the bike instead of lying on it
                }
                else bodyPos += move;
                // Depenetrate (a start inside something, or a resting contact).
                var overlaps = Physics.OverlapSphere(bodyPos, BodyRadius * 0.98f, CrashMask, QueryTriggerInteraction.Ignore);
                bool onBike = false;
                foreach (var c in overlaps)
                {
                    if (IsBike(c)) { onBike = true; continue; }
                    if (IgnoreCollision(c)) continue;
                    if (Physics.ComputePenetration(sphereProbe, bodyPos, Quaternion.identity, c, c.transform.position, c.transform.rotation, out Vector3 dir, out float dist))
                    {
                        bodyPos += dir * (dist + 0.001f);
                        float vn = Vector3.Dot(bodyVel, dir);
                        if (vn < 0f) bodyVel -= vn * dir;
                    }
                }
                // Tangled in its own bike: eased out sideways, never thrown out in one step; solid from then on.
                if (crashTime > OwnBikeGraceSeconds)
                {
                    if (onBike)
                    {
                        Vector3 off = OffBike() * (OffBikeMps * h);
                        if (!CrashCast(bodyPos, BodyRadius * 0.9f, off.normalized, off.magnitude + 0.02f, out _)) bodyPos += off;
                    }
                    else bikeSolid = true;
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
                Vector3 g = CrashGroundAt(bodyPos);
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

        bool IgnoreCollision(Collider collider)
        {
            Transform t = collider.transform;
            if (t == transform || t.IsChildOf(transform)) return true;
            return !bikeBlocks && IsBike(collider);
        }

        bool IsBike(Collider collider)
        {
            Transform t = collider.transform;
            return (Bike != null && (t == Bike || t.IsChildOf(Bike)))
                || (bikeCollisionRoot != null && (t == bikeCollisionRoot || t.IsChildOf(bikeCollisionRoot)));
        }

        /// <summary>The way off the bike: level, across its length, to the side the body is on.</summary>
        Vector3 OffBike()
        {
            Transform root = bikeCollisionRoot != null ? bikeCollisionRoot : Bike;
            if (root == null) return Vector3.zero;
            Vector3 along = Flat(root.forward), away = Flat(bodyPos - root.position);
            if (along.sqrMagnitude > 0.01f) { along.Normalize(); away -= Vector3.Dot(away, along) * along; }
            if (away.sqrMagnitude < 0.0025f) away = Vector3.Cross(Vector3.up, along.sqrMagnitude > 0.01f ? along : Vector3.forward);
            return away.normalized;
        }

        bool CrashCast(Vector3 origin, float radius, Vector3 direction, float distance, out RaycastHit hit)
        {
            bool ray = radius <= 0f;
            bool found = ray
                ? Physics.Raycast(origin, direction, out hit, distance, CrashMask, QueryTriggerInteraction.Ignore)
                : Physics.SphereCast(origin, radius, direction, out hit, distance, CrashMask, QueryTriggerInteraction.Ignore);
            if (!found || !IgnoreCollision(hit.collider)) return found;
            found = false;
            var hits = ray
                ? Physics.RaycastAll(origin, direction, distance, CrashMask, QueryTriggerInteraction.Ignore)
                : Physics.SphereCastAll(origin, radius, direction, distance, CrashMask, QueryTriggerInteraction.Ignore);
            foreach (var candidate in hits)
            {
                if (IgnoreCollision(candidate.collider) || (found && candidate.distance >= hit.distance)) continue;
                hit = candidate;
                found = true;
            }
            return found;
        }

        bool OnGround() => CrashCast(bodyPos + Vector3.up * 0.05f, BodyRadius * 0.9f, Vector3.down,
            0.12f + BodyRadius * 0.1f, out var hit) && hit.normal.y > 0.5f;

        Vector3 CrashGroundAt(Vector3 at)
        {
            return CrashCast(at + Vector3.up * 0.3f, 0f, Vector3.down, 3.5f, out var hit) && hit.normal.y > 0.5f
                ? hit.point : at;
        }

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
            Vector3 at = CrashGroundAt(bodyPos);
            Vector3 spine = Flat(bodyRot * Vector3.up);
            if (spine.sqrMagnitude < 0.04f) spine = Flat(bodyRot * Vector3.forward);
            if (spine.sqrMagnitude < 1e-4f) spine = Flat(transform.forward);
            spine.Normalize();
            ClearPlace(at, spine, out lieOrigin, out lieHead);
            lieBlendSeconds = Mathf.Max(0.45f, Flat(lieOrigin - bodyPos).magnitude / 2f);
            // Blend from the displayed joints. Interpolating a wrist target through a shoulder can flip the elbow.
            fallSnapshot = Skeleton.Capture();
            SetPhase(Phase.Lying);
        }

        /// <summary>Where the body can lie down and stand up again, clear of walls and of the fallen bike: the place it came to rest or
        /// the nearest one around it (half-metre rings up to 2 m, reachable in a straight line on the same ground).</summary>
        void ClearPlace(Vector3 at, Vector3 spine, out Vector3 origin, out Vector3 head)
        {
            for (int ring = 0; ring <= 4; ring++)
                for (int i = 0; i < (ring == 0 ? 1 : 12); i++)
                {
                    Vector3 from = at;
                    if (ring > 0)
                    {
                        Vector3 d = Quaternion.AngleAxis((i + 1) / 2 * (i % 2 == 0 ? 30f : -30f), Vector3.up) * OffBike();
                        if (d.sqrMagnitude < 0.5f) d = Quaternion.AngleAxis(i * 30f, Vector3.up) * spine;
                        float metres = ring * 0.5f;
                        if (CrashCast(at + Vector3.up * 0.35f, 0.15f, d, metres, out _)) continue;
                        from = CrashGroundAt(at + d * metres);
                        if (Mathf.Abs(from.y - at.y) > 0.25f) continue;
                    }
                    origin = ClearOfWalls(from);
                    if (LyingDirection(origin, spine, out head)) return;
                }
            origin = ClearOfWalls(at);
            LyingDirection(origin, spine, out head);
        }

        /// <summary>Whether the fallen bike is in a capsule.</summary>
        bool BikeIn(Vector3 a, Vector3 b, float radius)
        {
            foreach (var c in Physics.OverlapCapsule(a, b, radius, Physics.AllLayers, QueryTriggerInteraction.Ignore))
                if (IsBike(c)) return true;
            return false;
        }

        /// <summary>The place moved off any wall within an arm's spread (0.62 m), so neither the lying pose nor the hands that push
        /// the body up reach into it. The blend into the lying pose hides the move.</summary>
        Vector3 ClearOfWalls(Vector3 origin)
        {
            const float room = 0.62f;
            for (int pass = 0; pass < 3; pass++)
            {
                Vector3 low = origin + Vector3.up * 0.18f, off = Vector3.zero;
                for (int i = 0; i < 16; i++)
                {
                    Vector3 d = Quaternion.AngleAxis(i * 22.5f, Vector3.up) * Vector3.forward;
                    if (!CrashCast(low, 0f, d, room, out var hit) || hit.normal.y > 0.6f) continue;
                    Vector3 n = Flat(hit.normal).normalized;
                    float need = room - Vector3.Dot(-n, d) * hit.distance;
                    if (need > off.magnitude) off = n * need;
                }
                if (off.sqrMagnitude < 1e-6f) break;
                origin = CrashGroundAt(origin + off);
            }
            return origin;
        }

        /// <summary>A head direction near <paramref name="want"/> along which a lying body (1.8 m) and the stand-up point
        /// (the player's capsule, 0.42 m towards the feet) are clear of the city and of the bike.</summary>
        bool LyingDirection(Vector3 origin, Vector3 want, out Vector3 head)
        {
            for (int i = 0; i < 12; i++)
            {
                float deg = (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * 30f;
                Vector3 h = Quaternion.AngleAxis(deg, Vector3.up) * want;
                Vector3 low = origin + Vector3.up * 0.18f;
                if (CrashCast(low, 0.12f, h, 0.85f, out _)) continue;
                if (CrashCast(low, 0.12f, -h, 1.05f, out _)) continue;
                if (BikeIn(origin + h * 0.7f + Vector3.up * 0.25f, origin - h * 0.9f + Vector3.up * 0.25f, 0.2f)) continue;
                Vector3 stand = CrashGroundAt(origin - h * 0.42f);
                float radius = controller != null ? controller.radius : PlayerMotor.Radius;
                float height = controller != null ? controller.height : PlayerMotor.Height;
                Vector3 bottom = stand + Vector3.up * (radius + 0.05f);
                Vector3 top = stand + Vector3.up * (height - radius + 0.05f);
                if (Physics.CheckCapsule(bottom, top, radius, CrashMask, QueryTriggerInteraction.Ignore)) continue;
                if (BikeIn(stand + Vector3.up * radius, top, radius)) continue; // he would stand up in the bike and climb it
                head = h;
                return true;
            }
            head = want;
            return false;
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
                Look = (up + h * 0.45f).normalized, // the back of the head on the ground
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
                var eff = new Effector { Point = hand, Frame = hframe, Pole = -h + r * sgn * 0.3f - up * 0.35f, Weight = 1f }; // elbows out flat: bent downwards they would prop the body up on them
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

            var K3 = Standing(CrashGroundAt(o + f * 0.42f), F, crashGround: true);

            PoseTargets t;
            if (u < 0.35f) t = PoseTargets.Lerp(K0, K1, Ease(u / 0.35f));
            else if (u < 0.68f) t = PoseTargets.Lerp(K1, K2, Ease((u - 0.35f) / 0.33f));
            else t = PoseTargets.Lerp(K2, K3, Ease((u - 0.68f) / 0.32f));
            return t;
        }

        Effector FlatFoot(Vector3 ankleOver, Vector3 f, bool left, Vector3 pole)
        {
            var e = StandFoot(ankleOver, f, left, crashGround: true);
            e.Pole = pole;
            return e;
        }

        /// <summary>Applies a crash-phase pose, then keeps every limb out of the ground and walls (lifts or pushes the whole body).</summary>
        void ApplyClamped(in PoseTargets t, float dt)
        {
            Skeleton.Apply(t, 720f * dt);
            last = t;
            haveLast = true;
            KeepCrashClear();
        }

        void KeepCrashClear()
        {
            Vector3 push = Vector3.zero;
            float lift = 0f;
            Vector3 hips = Skeleton.Hips.position;
            foreach (var bone in jumpBones)
            {
                float radius = ClearanceRadius(bone);
                Vector3 p = bone.position;
                var above = new Vector3(p.x, Mathf.Max(p.y + radius, hips.y + 0.12f), p.z);
                if (CrashCast(above, 0f, Vector3.down, 3.5f, out var g) && g.normal.y > 0.5f)
                    lift = Mathf.Max(lift, g.point.y + radius - p.y);
                Vector3 d = p - hips;
                float len = d.magnitude;
                if (len > 0.05f && CrashCast(hips, 0f, d / len, len + radius, out var wall) && wall.normal.y < 0.6f)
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

        float ClearanceRadius(Transform bone)
        {
            var s = Skeleton;
            if (bone == s.Head || bone == s.UpperChest || bone == s.Hips) return 0.1f;
            if (bone == s.LegL.B || bone == s.LegR.B || bone == s.LegL.C || bone == s.LegR.C) return 0.05f;
            if (bone == s.ArmL.B || bone == s.ArmR.B || bone == s.ArmL.C || bone == s.ArmR.C) return 0.035f;
            if (bone == s.ToesL || bone == s.ToesR) return 0.025f;
            return 0.008f;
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
        void HandBack(Vector3 ground, float yawDeg)
        {
            Vector3 hipsPosition = Skeleton.Hips.position;
            Quaternion hipsRotation = Skeleton.Hips.rotation;
            if (motor != null) motor.Teleport(ground, yawDeg);
            else transform.SetPositionAndRotation(ground, Quaternion.Euler(0f, yawDeg, 0f));
            if (controller != null) controller.enabled = true;
            Skeleton.Hips.SetPositionAndRotation(hipsPosition, hipsRotation);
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
            Vector3 ground = GroundAt(p, p.y - 1f);
            Skeleton.Apply(Standing(ground, Quaternion.Euler(0f, transform.eulerAngles.y, 0f)));
            HandBack(ground, transform.eulerAngles.y);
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
            Jumps[p] = new JumpStats();
            if (p == Phase.Mounting || p == Phase.Dismounting || p == Phase.HandingBack)
            {
                for (int i = 0; i < jumpBones.Count; i++)
                    prevPos[i] = p == Phase.HandingBack ? jumpBones[i].position : Bike.InverseTransformPoint(jumpBones[i].position);
                jumpHistory = 1;
            }
            PhaseChanged?.Invoke(this, was, p);
        }

        void Measure()
        {
            if (jumpBones.Count == 0) return;
            var stats = Jumps[jumpPhase];
            stats.Frames++;
            stats.Seconds = PhaseTime;
            if (Time.deltaTime > stats.MaxFrameS) { stats.MaxFrameS = Time.deltaTime; stats.MaxFrameTime = PhaseTime; }
            bool bikeFrame = OnBike && Bike != null;
            for (int i = 0; i < jumpBones.Count; i++)
            {
                Vector3 p = bikeFrame ? Bike.InverseTransformPoint(jumpBones[i].position) : jumpBones[i].position;
                if (jumpHistory >= 1)
                {
                    float step = Vector3.Distance(p, prevPos[i]);
                    if (step > stats.MaxStepM)
                    {
                        stats.MaxStepM = step;
                        stats.MaxStepBone = jumpBones[i].name;
                        stats.MaxStepTime = PhaseTime;
                    }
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
            Skeleton?.Dispose();
            if (sphereProbeCollider != null) Destroy(sphereProbeCollider.gameObject);
        }
    }
}
