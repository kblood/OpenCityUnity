using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// Humanoid foot IK for the player (Mecanim's built-in IK pass, OnAnimatorIK):
    ///  - ground: a ray under each animated ankle puts the foot on the real ground (slopes, stairs), turned to its normal; on
    ///    MEDIUM and HIGH a second ray under the ball of the foot lifts the ankle when the toes would go into a riser;
    ///  - pelvis: the hips drop by the lowest planted foot's ground correction so a leg can reach a lower step or the downhill
    ///    side (on stairs this is mostly the capsule riding on the step nosings above the tread under the body), and at once
    ///    by whatever more a pinned foot needs to stay within reach; a pin that would need more than reachMaxDrop lets go;
    ///  - foot locking: while a foot's contact curve (FootL / FootR, the clip generator's own stance windows, see
    ///    Editor/Characters/PlayerImport.cs) says planted, the ball of the foot is pinned where it landed; the heel still
    ///    rolls with the animation (the ankle is placed from the pinned ball and the animated foot rotation);
    ///  - stepper: standing (idle, a turn in place, settling after a stop) the feet stay pinned and a foot steps to where the
    ///    idle pose wants it once it is more than 11 cm or 35 degrees off, one foot at a time, on a short arc.
    /// Measures planted-foot drift: per stance, the largest horizontal distance the final ball-of-foot bone moved from where
    /// it planted, and the same for the animation alone (no lock), by route segment; see <see cref="Drift"/>.
    /// Tiers: MINIMAL one ray per foot, no ground alignment; LOW one ray with alignment; MEDIUM and HIGH two rays per foot.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public sealed class FootIK : MonoBehaviour
    {
        public enum Quality { Minimal, Low, Medium, High }

        public Quality quality = Quality.High;
        public bool ik = true;
        public bool lockFeet = true;
        public LayerMask groundMask = ~(1 << 2); // everything but Ignore Raycast (the player's own layer)
        public float rayUp = 0.6f, rayDown = 1.0f;
        [Tooltip("A pinned foot lets go when the animation wants it farther than this from the pin (m).")]
        public float releaseDistance = 0.3f;
        public float releaseTime = 0.12f;
        public float stepTrigger = 0.11f, stepYawTrigger = 35f, stepDuration = 0.28f, stepHeight = 0.07f;
        [Tooltip("A pin the pose has left releaseDistance behind is lifted to the pose in a step this long (s), never slid.")]
        public float catchUpDuration = 0.16f;
        public float pelvisSmoothTime = 0.07f, pelvisMaxDrop = 0.4f, swingYRate = 25f;
        [Tooltip("The pelvis drops at once when a foot goal is farther from its hip than this fraction of the leg length, so a pinned foot is never pulled off its pin by a straight leg.")]
        public float reachFraction = 0.97f;
        [Tooltip("How much lower than the ground correction the hips may go to keep a pinned foot in reach before it lets go (m).")]
        public float reachMaxDrop = 0.08f;

        /// <summary>Route segment the drift samples are filed under (walk, jog, stairs...).</summary>
        public string Segment = "";
        public readonly DriftLog Drift = new DriftLog();
        /// <summary>
        /// The acceptance measure: drift over each contact window, that is while the clip's contact curve says the foot is planted
        /// (or the foot is pinned while standing), whether or not the pin holds. A pin that lets go inside the window (a straight
        /// leg, the pose leaving it behind) does not end the window, so a foot that slides after letting go counts here, which
        /// <see cref="Drift"/> (pinned frames only) cannot see. A window ends when the contact ends, the foot steps, or it is
        /// pinned anew (a new plant). <see cref="DriftLog.Stance.LetGo"/> marks windows in which the pin let go.
        /// </summary>
        public readonly DriftLog ContactDrift = new DriftLog();
        public int Releases { get; private set; }
        /// <summary>Debug: when set, frames with a straight stance leg are described here.</summary>
        public List<string> ReachTrace;
        float lastReach, lastDrop;
        public int Steps { get; private set; }
        /// <summary>Pins let go because the leg was straight (part of <see cref="Releases"/>).</summary>
        public int ReachReleases { get; private set; }
        public float PelvisOffset { get; private set; }
        public bool Calibrated => calibrated >= CalibrationFrames;

        const int CalibrationFrames = 6;
        static readonly int FootLId = Animator.StringToHash("FootL"), FootRId = Animator.StringToHash("FootR");

        Animator anim;
        PlayerMotor motor;
        Transform root;
        Foot left, right;
        int calibrated;
        float pelvisVel, idleBlend;
        Vector3 bodyPos;
        Quaternion bodyRot = Quaternion.identity;

        sealed class Foot
        {
            public string Name;
            public AvatarIKGoal Goal;
            public Transform Toes, UpperLeg, LowerLeg, FootBone;
            public Vector3 HipLocal, HipSum;
            public float LegLength;
            public int ContactId;
            public Vector3 BallLocal, BallSum;
            // this frame
            public Vector3 AnimPos, TargetPos, OutPos;
            public Quaternion AnimRot, TargetRot, OutRot;
            public float Contact;
            // lock / step
            public bool Planted, Locked, Stepping;
            public Vector3 LockBall, StepFrom, ReleaseOffset;
            public Quaternion LockRot, StepFromRot;
            public float StepT, StepLength, ReleaseWeight, SwingY;
            public int StepFrame; // the frame a step began after this frame's output was set (straight leg), else -1
            public bool SwingYSet;
            // drift
            public bool InStance;
            public int LockId, StanceLockId; // a new pin is a new stance, even when it comes within one frame (a 1-frame step)
            public Vector3 StartFinal, StartRaw;
            public float MaxFinal, MaxRaw, MaxStretch;
            public int Frames;
            // drift over the contact window (the clip's own stance, pinned or not)
            public bool InContact, ContactLetGo;
            public string ContactSegment;
            public int ContactLockId;
            public Vector3 ContactStartFinal, ContactStartRaw;
            public float ContactMaxFinal, ContactMaxRaw, ContactMaxStretch;
            public int ContactFrames;
        }

        void Awake()
        {
            anim = GetComponent<Animator>();
            motor = GetComponentInParent<PlayerMotor>();
            root = motor != null ? motor.transform : transform;
            left = new Foot
            {
                Name = "left", Goal = AvatarIKGoal.LeftFoot, ContactId = FootLId, Toes = anim.GetBoneTransform(HumanBodyBones.LeftToes),
                UpperLeg = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg), LowerLeg = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
                FootBone = anim.GetBoneTransform(HumanBodyBones.LeftFoot),
            };
            right = new Foot
            {
                Name = "right", Goal = AvatarIKGoal.RightFoot, ContactId = FootRId, Toes = anim.GetBoneTransform(HumanBodyBones.RightToes),
                UpperLeg = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg), LowerLeg = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg),
                FootBone = anim.GetBoneTransform(HumanBodyBones.RightFoot),
            };
        }

        /// <summary>Forgets pins and steps (after a teleport).</summary>
        public void ResetFeet()
        {
            foreach (var f in new[] { left, right })
            {
                f.Planted = f.Locked = f.Stepping = f.InStance = f.InContact = f.SwingYSet = false;
                f.ReleaseWeight = 0f;
            }
            PelvisOffset = pelvisVel = 0f;
        }

        public static Quality QualityForTier(string tier)
        {
            switch (tier)
            {
                case "MINIMAL": return Quality.Minimal;
                case "LOW": return Quality.Low;
                case "MEDIUM": return Quality.Medium;
                default: return Quality.High;
            }
        }

        void OnAnimatorIK(int layer)
        {
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            bodyPos = anim.bodyPosition;
            bodyRot = anim.bodyRotation;
            left.AnimPos = anim.GetIKPosition(left.Goal); left.AnimRot = anim.GetIKRotation(left.Goal);
            right.AnimPos = anim.GetIKPosition(right.Goal); right.AnimRot = anim.GetIKRotation(right.Goal);
            if (!Calibrated || !ik || left.Toes == null || right.Toes == null || left.UpperLeg == null || right.UpperLeg == null)
            {
                foreach (var f in new[] { left, right }) { anim.SetIKPositionWeight(f.Goal, 0f); anim.SetIKRotationWeight(f.Goal, 0f); }
                return;
            }
            bool grounded = motor == null || motor.Grounded;
            float speed = motor != null ? motor.PlanarSpeed : 0f;
            bool standing = speed < PlayerMotor.IdleBelow || (motor != null && motor.TurningInPlace);
            idleBlend = Mathf.MoveTowards(idleBlend, standing ? 1f : 0f, dt / 0.18f);
            float rootY = root.position.y;

            foreach (var f in new[] { left, right })
            {
                f.Contact = anim.GetFloat(f.ContactId);
                Ground(f, rootY);
            }

            if (lockFeet && grounded)
            {
                foreach (var f in new[] { left, right }) Pin(f, dt);
                if (idleBlend > 0.5f) StepIfNeeded();
                foreach (var f in new[] { left, right }) Advance(f, dt);
            }
            else
            {
                foreach (var f in new[] { left, right })
                {
                    if (f.Locked || f.Stepping) Release(f, f.OutPos);
                    f.Planted = f.Locked = f.Stepping = false;
                }
            }

            foreach (var f in new[] { left, right }) Output(f, dt, grounded);

            // Pelvis: drop by the lowest ground correction under the animated planted feet (smoothed, weighted by the contact
            // curve), so a stance leg reaches the downhill side or a lower step; a swinging foot just stays higher. A pinned foot
            // that would need the hips more than reachMaxDrop lower still lets go (the leg is straight: the foot lifts, as on a
            // stair where the stride spans several treads); the others get the drop they need at once, so a straight leg never
            // pulls a planted foot along.
            float drop = grounded ? Mathf.Max(Mathf.Min(PlantedCorrection(left), PlantedCorrection(right)), -pelvisMaxDrop) : 0f;
            float reach = 0f;
            if (grounded)
                foreach (var f in new[] { left, right })
                {
                    if (f.Stepping || (!f.Locked && f.ReleaseWeight > 0f)) continue; // in the air (a step, or just let go): it may fall short
                    float need = ReachDrop(f);
                    if (f.Locked && need < drop - reachMaxDrop)
                    {
                        // The leg would be straight: the foot is lifted to the pose in a short step (on a stair whose stride
                        // spans several treads, or a pin left behind), never slid along the ground.
                        StartStep(f, f.LockBall, f.LockRot, catchUpDuration);
                        f.StepFrame = Time.frameCount; // this frame's output is still the pin: the drift measure counts it
                        Releases++;
                        ReachReleases++;
                        // This frame the foot is still on its pin, so the hips still reach it (from the next frame the step
                        // lifts it and the pelvis eases back up). At a steady frame rate the drop is the one it already had;
                        // after a long frame (a screenshot's PNG encode on the stairs) it is what keeps the foot from being
                        // dragged off the pin before it lifts.
                        reach = Mathf.Min(reach, need);
                        continue;
                    }
                    reach = Mathf.Min(reach, need);
                }
            reach = Mathf.Max(reach, -pelvisMaxDrop);
            PelvisOffset = Mathf.SmoothDamp(PelvisOffset, Mathf.Min(drop, reach), ref pelvisVel, pelvisSmoothTime, Mathf.Infinity, dt);
            PelvisOffset = Mathf.Min(PelvisOffset, reach);
            lastReach = reach; lastDrop = drop;
            anim.bodyPosition += Vector3.up * PelvisOffset;

            float w = grounded ? 1f : 0f;
            foreach (var f in new[] { left, right })
            {
                anim.SetIKPositionWeight(f.Goal, w);
                anim.SetIKRotationWeight(f.Goal, w);
                anim.SetIKPosition(f.Goal, f.OutPos);
                anim.SetIKRotation(f.Goal, f.OutRot);
            }
        }

        /// <summary>The ground correction under the animated foot (negative: lower), as far as the foot is planted.</summary>
        float PlantedCorrection(Foot f)
        {
            float planted = f.Stepping ? 1f : Mathf.Clamp01(Mathf.Max(f.Contact, idleBlend));
            return Mathf.Min(0f, f.TargetPos.y - f.AnimPos.y) * planted;
        }

        /// <summary>How far the pelvis must drop (negative) so this foot's goal is within reachFraction of the leg length.</summary>
        float ReachDrop(Foot f)
        {
            Vector3 hip = bodyPos + bodyRot * f.HipLocal;
            float r = f.LegLength * reachFraction;
            float h = Horizontal(f.OutPos - hip), v = hip.y - f.OutPos.y;
            if (h >= r) return -pelvisMaxDrop;
            return Mathf.Min(0f, Mathf.Sqrt(r * r - h * h) - v);
        }

        /// <summary>Where the animated foot goes on the real ground (no pin): TargetPos, TargetRot.</summary>
        void Ground(Foot f, float rootY)
        {
            float ankleAbove = f.AnimPos.y - rootY;
            Vector3 n = Vector3.up;
            float groundY = rootY;
            if (Ray(f.AnimPos, rootY, out var hit)) { groundY = hit.point.y; n = hit.normal; }
            bool align = quality != Quality.Minimal && n.y > 0.5f;
            Quaternion tilt = align ? Quaternion.FromToRotation(Vector3.up, n) : Quaternion.identity;
            float y = groundY + ankleAbove / (align ? Mathf.Max(0.6f, n.y) : 1f);
            if (quality >= Quality.Medium)
            {
                Vector3 ball = f.AnimPos + f.AnimRot * f.BallLocal;
                float ballAbove = ball.y - rootY;
                if (Ray(ball, rootY, out var ballHit)) y = Mathf.Max(y, ballHit.point.y + ankleAbove - ballAbove);
            }
            f.TargetPos = new Vector3(f.AnimPos.x, y, f.AnimPos.z);
            f.TargetRot = tilt * f.AnimRot;
        }

        bool Ray(Vector3 at, float rootY, out RaycastHit hit)
        {
            var origin = new Vector3(at.x, Mathf.Max(at.y, rootY) + rayUp, at.z);
            return Physics.Raycast(origin, Vector3.down, out hit, rayUp + rayDown + Mathf.Max(0f, at.y - rootY), groundMask, QueryTriggerInteraction.Ignore);
        }

        Vector3 TargetBall(Foot f) => f.TargetPos + f.TargetRot * f.BallLocal;

        void Pin(Foot f, float dt)
        {
            bool plantNow = f.Contact > 0.5f;
            if (f.Stepping) { f.Planted = plantNow; return; }
            bool standing = idleBlend > 0.5f;
            if (plantNow && !f.Planted && !f.Locked) Lock(f);
            else if (!plantNow && f.Planted && f.Locked && !standing) Release(f, f.OutPos);
            f.Planted = plantNow;
            if (f.Locked)
            {
                // A pin the pose has left far behind (walking out of a turn in place, a long frame) is lifted to the pose in a
                // short step, never slid there. Standing, it waits while the other foot is in the air (the stepper's turn).
                Vector3 d = TargetBall(f) - f.LockBall;
                d.y = 0f;
                if (d.magnitude > releaseDistance && !(standing && Other(f).Stepping)) { StartStep(f, f.LockBall, f.LockRot, catchUpDuration); Releases++; }
            }
            else if (standing && f.ReleaseWeight <= 0f && !Other(f).Stepping)
            {
                // Standing with a loose foot (it was swinging when the player stopped, or its pin let go): it steps down where
                // the idle pose wants it rather than gliding along with the pose.
                Vector3 ball = f.OutPos + f.OutRot * f.BallLocal;
                if (Horizontal(TargetBall(f) - ball) > 0.02f) StartStep(f, ball, f.OutRot, stepDuration);
                else Lock(f);
            }
        }

        Foot Other(Foot f) => f == left ? right : left;

        void Lock(Foot f)
        {
            f.Locked = true;
            f.LockId++;
            f.LockBall = TargetBall(f);
            f.LockRot = f.TargetRot;
            f.ReleaseWeight = 0f;
        }

        void StartStep(Foot f, Vector3 fromBall, Quaternion fromRot, float duration)
        {
            f.Stepping = true;
            f.StepFrame = -1;
            f.StepT = 0f;
            f.StepLength = Mathf.Max(0.05f, duration);
            f.StepFrom = fromBall;
            f.StepFromRot = fromRot;
            f.Locked = false;
            f.ReleaseWeight = 0f;
            Steps++;
        }

        void Release(Foot f, Vector3 lastOut)
        {
            f.Locked = false;
            f.ReleaseOffset = lastOut - f.TargetPos;
            f.ReleaseWeight = f.ReleaseOffset.sqrMagnitude > 1e-8f ? 1f : 0f;
        }

        /// <summary>Standing: the foot farthest from where the idle pose wants it steps, one at a time.</summary>
        void StepIfNeeded()
        {
            if (left.Stepping || right.Stepping) return;
            float el = StepError(left), er = StepError(right);
            Foot f = el >= er ? left : right;
            float e = Mathf.Max(el, er);
            if (e < 1f) return;
            if (!f.Locked) return;
            StartStep(f, f.LockBall, f.LockRot, stepDuration);
        }

        /// <summary>How far the pin is from the pose's wish, in units of the step thresholds (1 = time to step).</summary>
        float StepError(Foot f)
        {
            if (!f.Locked) return 0f;
            Vector3 d = TargetBall(f) - f.LockBall;
            d.y = 0f;
            Vector3 a = f.LockRot * Vector3.forward, b = f.TargetRot * Vector3.forward;
            a.y = 0f; b.y = 0f;
            float yaw = a.sqrMagnitude > 1e-6f && b.sqrMagnitude > 1e-6f ? Vector3.Angle(a, b) : 0f;
            return Mathf.Max(d.magnitude / stepTrigger, yaw / stepYawTrigger);
        }

        void Advance(Foot f, float dt)
        {
            if (!f.Stepping) return;
            f.StepT += dt / f.StepLength;
            if (f.StepT >= 1f)
            {
                f.Stepping = false;
                // It lands on the pose: pinned there if the foot is planted (or the player stands), else it swings on with the clip.
                if (f.Planted || idleBlend > 0.5f) Lock(f);
                else { f.Locked = false; f.ReleaseWeight = 0f; }
            }
        }

        void Output(Foot f, float dt, bool grounded)
        {
            if (f.Stepping)
            {
                float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(f.StepT));
                Vector3 ball = Vector3.Lerp(f.StepFrom, TargetBall(f), u) + Vector3.up * (stepHeight * Mathf.Sin(Mathf.PI * u));
                f.OutRot = Quaternion.Slerp(f.StepFromRot, f.TargetRot, u);
                f.OutPos = ball - f.OutRot * f.BallLocal;
                f.SwingY = f.OutPos.y; f.SwingYSet = true;
                return;
            }
            if (f.Locked)
            {
                f.OutRot = Quaternion.Slerp(f.TargetRot, f.LockRot, idleBlend);
                f.OutPos = f.LockBall - f.OutRot * f.BallLocal;
                f.SwingY = f.OutPos.y; f.SwingYSet = true;
                return;
            }
            // Swing (or no lock): the grounded animation, the height eased so a ray crossing a step edge does not pop, plus
            // the fading offset from a pin just let go.
            Vector3 p = f.TargetPos;
            if (!f.SwingYSet || !grounded) f.SwingY = p.y;
            else f.SwingY = Mathf.Lerp(f.SwingY, p.y, 1f - Mathf.Exp(-swingYRate * dt));
            p.y = f.SwingY;
            f.SwingYSet = true;
            if (f.ReleaseWeight > 0f)
            {
                p += f.ReleaseOffset * f.ReleaseWeight;
                f.ReleaseWeight = Mathf.Max(0f, f.ReleaseWeight - dt / releaseTime);
            }
            f.OutPos = p;
            f.OutRot = f.TargetRot;
        }

        void LateUpdate()
        {
            if (left.Toes == null || right.Toes == null) return;
            if (!Calibrated)
            {
                // The ball of the foot in the IK goal frame and the hip joint in the body frame, from frames with the IK off (the
                // goal is the animated foot); the leg length from the bones.
                if (left.UpperLeg == null || right.UpperLeg == null) return;
                foreach (var f in new[] { left, right })
                {
                    f.BallSum += Quaternion.Inverse(f.AnimRot) * (f.Toes.position - f.AnimPos);
                    f.HipSum += Quaternion.Inverse(bodyRot) * (f.UpperLeg.position - bodyPos);
                }
                calibrated++;
                if (Calibrated)
                    foreach (var f in new[] { left, right })
                    {
                        f.BallLocal = f.BallSum / CalibrationFrames;
                        f.HipLocal = f.HipSum / CalibrationFrames;
                        f.LegLength = Vector3.Distance(f.UpperLeg.position, f.LowerLeg.position) + Vector3.Distance(f.LowerLeg.position, f.FootBone.position);
                    }
                return;
            }
            bool grounded = motor == null || motor.Grounded;
            foreach (var f in new[] { left, right })
            {
                bool stance = ik && lockFeet && grounded && f.Locked && !f.Stepping;
                Vector3 fin = f.Toes.position;
                Vector3 raw = f.AnimPos + f.AnimRot * f.BallLocal;
                if (stance && f.InStance && f.LockId != f.StanceLockId)
                {
                    // Re-pinned since the last frame (a step that started and ended in one long frame): close that stance.
                    f.InStance = false;
                    Drift.Add(Segment, f.Name, f.MaxFinal, f.MaxRaw, f.Frames, f.MaxStretch);
                }
                if (stance && !f.InStance)
                {
                    f.InStance = true;
                    f.StanceLockId = f.LockId;
                    f.StartFinal = fin;
                    f.StartRaw = raw;
                    f.MaxFinal = f.MaxRaw = f.MaxStretch = 0f;
                    f.Frames = 0;
                }
                if (stance)
                {
                    f.MaxFinal = Mathf.Max(f.MaxFinal, Horizontal(fin - f.StartFinal));
                    f.MaxRaw = Mathf.Max(f.MaxRaw, Horizontal(raw - f.StartRaw));
                    float stretch = Vector3.Distance(f.UpperLeg.position, f.FootBone.position) / f.LegLength;
                    f.MaxStretch = Mathf.Max(f.MaxStretch, stretch);
                    if (ReachTrace != null && (stretch > 1f || Horizontal(fin - f.StartFinal) > 0.02f) && ReachTrace.Count < 200)
                    {
                        Vector3 hipEst = bodyPos + bodyRot * f.HipLocal + Vector3.up * PelvisOffset;
                        ReachTrace.Add($"{Time.frameCount} {f.Name} stretch {stretch:0.000} hipErr {(f.UpperLeg.position - hipEst).magnitude:0.000} goalErr {(f.FootBone.position - f.OutPos).magnitude:0.000} " +
                            $"goal-hip {Vector3.Distance(f.OutPos, hipEst) / f.LegLength:0.000} reach {lastReach:0.000} drop {lastDrop:0.000} pelvis {PelvisOffset:0.000} rootY {root.position.y:0.000} lockY {f.LockBall.y:0.000} final {Horizontal(fin - f.StartFinal):0.000}");
                    }
                    f.Frames++;
                }
                else if (f.InStance)
                {
                    f.InStance = false;
                    Drift.Add(Segment, f.Name, f.MaxFinal, f.MaxRaw, f.Frames, f.MaxStretch);
                }

                // A straight-leg step that began after this frame's output still counts this frame's pose (not lifted yet).
                bool contact = ik && lockFeet && grounded && (f.Stepping ? f.InContact && f.StepFrame == Time.frameCount : f.Contact > 0.5f || f.Locked);
                if (contact && f.InContact && f.Locked && f.LockId != f.ContactLockId) CloseContact(f); // pinned anew: a new plant
                if (contact && !f.InContact)
                {
                    f.InContact = true;
                    f.ContactLetGo = false;
                    f.ContactSegment = Segment;
                    f.ContactLockId = f.LockId;
                    f.ContactStartFinal = fin;
                    f.ContactStartRaw = raw;
                    f.ContactMaxFinal = f.ContactMaxRaw = f.ContactMaxStretch = 0f;
                    f.ContactFrames = 0;
                }
                if (contact)
                {
                    f.ContactLetGo |= !f.Locked;
                    f.ContactMaxFinal = Mathf.Max(f.ContactMaxFinal, Horizontal(fin - f.ContactStartFinal));
                    f.ContactMaxRaw = Mathf.Max(f.ContactMaxRaw, Horizontal(raw - f.ContactStartRaw));
                    f.ContactMaxStretch = Mathf.Max(f.ContactMaxStretch, Vector3.Distance(f.UpperLeg.position, f.FootBone.position) / f.LegLength);
                    f.ContactFrames++;
                }
                else if (f.InContact) CloseContact(f);
            }
        }

        void CloseContact(Foot f)
        {
            f.InContact = false;
            ContactDrift.Add(f.ContactSegment, f.Name, f.ContactMaxFinal, f.ContactMaxRaw, f.ContactFrames, f.ContactMaxStretch, f.ContactLetGo);
        }

        /// <summary>Closes open stances into the log (call before reading <see cref="Drift"/> at the end of a segment). With
        /// <paramref name="contactWindows"/> false an open contact window stays open (it is filed under the segment it started
        /// in), so a route's segment marks never cut a window short.</summary>
        public void FlushStances(bool contactWindows = true)
        {
            foreach (var f in new[] { left, right })
            {
                if (f.InStance) { f.InStance = false; Drift.Add(Segment, f.Name, f.MaxFinal, f.MaxRaw, f.Frames, f.MaxStretch); }
                if (contactWindows && f.InContact) CloseContact(f);
            }
        }

        static float Horizontal(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }

    /// <summary>Planted-foot drift per stance, filed by route segment.</summary>
    public sealed class DriftLog
    {
        /// <summary>One stance: worst final and animation-only drift (m), frames, and the straightest the leg got (hip to ankle
        /// over the leg length; 1 is a straight leg).</summary>
        public struct Stance { public string Segment, Foot; public float FinalM, RawM, Stretch; public int Frames; public bool LetGo; }

        public readonly List<Stance> Stances = new List<Stance>();

        public void Add(string segment, string foot, float finalM, float rawM, int frames, float stretch = 0f, bool letGo = false)
        {
            if (frames < 2) return; // a one-frame touch is not a stance
            Stances.Add(new Stance { Segment = segment ?? "", Foot = foot, FinalM = finalM, RawM = rawM, Frames = frames, Stretch = stretch, LetGo = letGo });
        }

        public struct Summary { public int Count; public float P50, P95, Max; }

        public static Summary Summarize(IEnumerable<float> values)
        {
            var v = new List<float>(values);
            if (v.Count == 0) return new Summary();
            v.Sort();
            float At(double q) => v[Math.Min(v.Count - 1, (int)Math.Ceiling(q * v.Count) - 1 < 0 ? 0 : (int)Math.Ceiling(q * v.Count) - 1)];
            return new Summary { Count = v.Count, P50 = At(0.5), P95 = At(0.95), Max = v[v.Count - 1] };
        }
    }
}
