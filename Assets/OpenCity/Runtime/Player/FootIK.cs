using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// Humanoid foot IK for the player (Mecanim's built-in IK pass, OnAnimatorIK):
    ///  - ground: a ray under each animated ankle puts the foot on the real ground (slopes, stairs), turned to its normal; on
    ///    MEDIUM and HIGH a second ray under the ball of the foot lifts the ankle when the toes would go into a riser;
    ///  - pelvis: the hips drop by the lowest foot's correction so a leg can reach a lower step or the downhill side;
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
        public float pelvisSmoothTime = 0.07f, pelvisMaxDrop = 0.4f, swingYRate = 25f;

        /// <summary>Route segment the drift samples are filed under (walk, jog, stairs...).</summary>
        public string Segment = "";
        public readonly DriftLog Drift = new DriftLog();
        public int Releases { get; private set; }
        public int Steps { get; private set; }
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

        sealed class Foot
        {
            public string Name;
            public AvatarIKGoal Goal;
            public Transform Toes;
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
            public float StepT, ReleaseWeight, SwingY;
            public bool SwingYSet;
            // drift
            public bool InStance;
            public Vector3 StartFinal, StartRaw;
            public float MaxFinal, MaxRaw;
            public int Frames;
        }

        void Awake()
        {
            anim = GetComponent<Animator>();
            motor = GetComponentInParent<PlayerMotor>();
            root = motor != null ? motor.transform : transform;
            left = new Foot { Name = "left", Goal = AvatarIKGoal.LeftFoot, Toes = anim.GetBoneTransform(HumanBodyBones.LeftToes), ContactId = FootLId };
            right = new Foot { Name = "right", Goal = AvatarIKGoal.RightFoot, Toes = anim.GetBoneTransform(HumanBodyBones.RightToes), ContactId = FootRId };
        }

        /// <summary>Forgets pins and steps (after a teleport).</summary>
        public void ResetFeet()
        {
            foreach (var f in new[] { left, right })
            {
                f.Planted = f.Locked = f.Stepping = f.InStance = f.SwingYSet = false;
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
            left.AnimPos = anim.GetIKPosition(left.Goal); left.AnimRot = anim.GetIKRotation(left.Goal);
            right.AnimPos = anim.GetIKPosition(right.Goal); right.AnimRot = anim.GetIKRotation(right.Goal);
            if (!Calibrated || !ik || left.Toes == null || right.Toes == null)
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

            // Pelvis: drop by the lowest foot's correction so both legs reach.
            float drop = Mathf.Min(0f, Mathf.Min(left.OutPos.y - left.AnimPos.y, right.OutPos.y - right.AnimPos.y));
            if (!grounded) drop = 0f;
            drop = Mathf.Max(drop, -pelvisMaxDrop);
            PelvisOffset = Mathf.SmoothDamp(PelvisOffset, drop, ref pelvisVel, pelvisSmoothTime, Mathf.Infinity, dt);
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
            if (plantNow && !f.Planted && !f.Locked)
            {
                f.Locked = true;
                f.LockBall = TargetBall(f);
                f.LockRot = f.TargetRot;
                f.ReleaseWeight = 0f;
            }
            else if (!plantNow && f.Planted && f.Locked && idleBlend < 0.5f) Release(f, f.OutPos);
            f.Planted = plantNow;
            if (f.Locked && idleBlend < 0.5f)
            {
                Vector3 d = TargetBall(f) - f.LockBall;
                d.y = 0f;
                if (d.magnitude > releaseDistance) { Release(f, f.OutPos); Releases++; }
            }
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
            f.Stepping = true;
            f.StepT = 0f;
            f.StepFrom = f.LockBall;
            f.StepFromRot = f.LockRot;
            f.Locked = false;
            Steps++;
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
            f.StepT += dt / stepDuration;
            if (f.StepT >= 1f)
            {
                f.Stepping = false;
                f.Locked = true;
                f.LockBall = TargetBall(f);
                f.LockRot = f.TargetRot;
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
                // The ball of the foot in the IK goal frame, from frames with the IK off (the goal is the animated foot).
                foreach (var f in new[] { left, right })
                    f.BallSum += Quaternion.Inverse(f.AnimRot) * (f.Toes.position - f.AnimPos);
                calibrated++;
                if (Calibrated) foreach (var f in new[] { left, right }) f.BallLocal = f.BallSum / CalibrationFrames;
                return;
            }
            bool grounded = motor == null || motor.Grounded;
            foreach (var f in new[] { left, right })
            {
                bool stance = ik && lockFeet && grounded && f.Locked && !f.Stepping;
                Vector3 fin = f.Toes.position;
                Vector3 raw = f.AnimPos + f.AnimRot * f.BallLocal;
                if (stance && !f.InStance)
                {
                    f.InStance = true;
                    f.StartFinal = fin;
                    f.StartRaw = raw;
                    f.MaxFinal = f.MaxRaw = 0f;
                    f.Frames = 0;
                }
                if (stance)
                {
                    f.MaxFinal = Mathf.Max(f.MaxFinal, Horizontal(fin - f.StartFinal));
                    f.MaxRaw = Mathf.Max(f.MaxRaw, Horizontal(raw - f.StartRaw));
                    f.Frames++;
                }
                else if (f.InStance)
                {
                    f.InStance = false;
                    Drift.Add(Segment, f.Name, f.MaxFinal, f.MaxRaw, f.Frames);
                }
            }
        }

        /// <summary>Closes open stances into the log (call before reading <see cref="Drift"/> at the end of a segment).</summary>
        public void FlushStances()
        {
            foreach (var f in new[] { left, right })
                if (f.InStance) { f.InStance = false; Drift.Add(Segment, f.Name, f.MaxFinal, f.MaxRaw, f.Frames); }
        }

        static float Horizontal(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }

    /// <summary>Planted-foot drift per stance, filed by route segment.</summary>
    public sealed class DriftLog
    {
        public struct Stance { public string Segment, Foot; public float FinalM, RawM; public int Frames; }

        public readonly List<Stance> Stances = new List<Stance>();

        public void Add(string segment, string foot, float finalM, float rawM, int frames)
        {
            if (frames < 2) return; // a one-frame touch is not a stance
            Stances.Add(new Stance { Segment = segment ?? "", Foot = foot, FinalM = finalM, RawM = rawM, Frames = frames });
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
