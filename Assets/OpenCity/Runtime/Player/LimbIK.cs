using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// Analytic two-bone IK for one arm or leg (lane U5e), in plain C# on Transforms: no Animation Rigging, no component, no
    /// setup in the prefab. The owner makes one per limb and calls <see cref="Solve"/> each frame after the Animator has written
    /// its pose (LateUpdate); the pose found in the bones is what the solve starts from.
    ///
    /// From the rider solver of the two-wheel lane (RiderSkeleton.TwoBone / Arm) and the browser's anim-graph ik.js:
    ///  - weight blends the target from the animated end position, so 0 leaves the pose alone and the hand-over has no jump;
    ///  - the mid joint (elbow, knee) bends toward the pole point when one is given, else the way the animation bends it. When
    ///    that direction is too weak to trust (a nearly straight limb, or a pole nearly along the reach) it fades to the
    ///    direction of the last solve, so the joint does not flip; <see cref="MaxTurnDeg"/> limits how far it swings per call;
    ///  - a target out of reach stops the limb at <see cref="ReachLimit"/> of its length (never fully straight, no NaN); one too
    ///    close stops at the shortest the two bones allow. <see cref="ErrorM"/> tells how far the end stayed from the target;
    ///  - the end bone keeps its animated world rotation (the browser's endRot null) unless one is passed, and half of the twist
    ///    that puts between the lower bone and the end is given to the lower bone (a forearm turns with the wrist).
    /// The remembered direction is kept in the limb parent's frame: nothing here is a world position, so the floating origin and
    /// a moving car need no notice.
    /// </summary>
    public sealed class LimbIK
    {
        /// <summary>The longest reach, as a share of both bones (browser: arms 0.995).</summary>
        public const float ReachLimit = 0.995f;
        /// <summary>The joint's offset from the reach line, as a share of the limb, below which the last direction takes over.</summary>
        public const float WeakPole = 0.05f;

        public readonly Transform Upper, Lower, End;
        /// <summary>How far the bend direction may swing about the reach per call (degrees); 180 or more: no limit.</summary>
        public float MaxTurnDeg = 180f;
        /// <summary>How much of the end's twist the lower bone takes.</summary>
        public float TwistShare = 0.5f;

        /// <summary>The last solve: the end bone from the blended target (m), and whether the target was out of reach.</summary>
        public float ErrorM { get; private set; }
        public bool OutOfReach { get; private set; }

        Vector3 memory; // the last bend direction, in the parent's frame
        bool remembers;

        public LimbIK(Transform upper, Transform lower, Transform end)
        {
            Upper = upper;
            Lower = lower;
            End = end;
        }

        /// <summary>A limb of a humanoid Animator, or null when one of its bones is missing.</summary>
        public static LimbIK Of(Animator animator, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones end)
        {
            if (animator == null || !animator.isHuman) return null;
            Transform a = animator.GetBoneTransform(upper), b = animator.GetBoneTransform(lower), c = animator.GetBoneTransform(end);
            return a != null && b != null && c != null ? new LimbIK(a, b, c) : null;
        }

        public static LimbIK LeftArm(Animator a) => Of(a, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
        public static LimbIK RightArm(Animator a) => Of(a, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);

        /// <summary>Forgets the last bend direction (a teleport, a new use of the limb).</summary>
        public void Reset()
        {
            remembers = false;
            ErrorM = 0f;
            OutOfReach = false;
        }

        /// <summary>Turns the upper and lower bone so the end bone reaches <paramref name="target"/> (world).</summary>
        /// <param name="weight">0 the animated pose, 1 the target.</param>
        /// <param name="pole">A world point the mid joint bends toward; null: the animated bend.</param>
        /// <param name="endRotation">The end bone's world rotation at weight 1; null: its animated one.</param>
        public void Solve(Vector3 target, float weight, Vector3? pole = null, Quaternion? endRotation = null)
        {
            ErrorM = 0f;
            OutOfReach = false;
            if (Upper == null || Lower == null || End == null) return;
            weight = Mathf.Clamp01(weight);
            Vector3 a = Upper.position, b = Lower.position, c = End.position;
            float la = Vector3.Distance(a, b), lb = Vector3.Distance(b, c);
            if (la < 1e-5f || lb < 1e-5f) return;
            Vector3 animated = Offset(a, b, c);
            if (weight <= 0f)
            {
                if (animated.magnitude > WeakPole * (la + lb)) Remember(animated.normalized);
                return;
            }

            Quaternion endAnimated = End.rotation;
            Quaternion endWanted = endRotation.HasValue ? Quaternion.Slerp(endAnimated, endRotation.Value, weight) : endAnimated;
            Quaternion endInLower = Quaternion.Inverse(Lower.rotation) * endAnimated;
            target = Vector3.Lerp(c, target, weight);

            Vector3 reach = target - a;
            float wanted = reach.magnitude;
            Vector3 dir = wanted > 1e-5f ? reach / wanted : (c - a).sqrMagnitude > 1e-10f ? (c - a).normalized : (b - a) / la;
            float max = Mathf.Max((la + lb) * ReachLimit, weight < 1f ? Mathf.Min(Vector3.Distance(a, c), (la + lb) * 0.99999f) : 0f);
            float min = Mathf.Abs(la - lb) + 1e-3f;
            float dist = Mathf.Clamp(wanted, min, max);
            OutOfReach = dist != wanted;

            Vector3 bend = Bend(dir, animated, pole.HasValue ? pole.Value - a : (Vector3?)null, la + lb, Vector3.Distance(c, target));
            Remember(bend);

            // law of cosines: the mid joint on the bend side of the reach line
            float cos = Mathf.Clamp((la * la + dist * dist - lb * lb) / (2f * la * dist), -1f, 1f);
            float sin = Mathf.Sqrt(Mathf.Max(0f, 1f - cos * cos));
            Vector3 joint = a + (dir * cos + bend * sin) * la;
            Vector3 end = a + dir * dist;

            // the upper bone: old (axis, bend) frame onto the new one, so the limb's bend plane turns with it; the lower bone then
            // only hinges in that plane
            Vector3 axisNow = (b - a) / la, axisNew = (joint - a).normalized;
            Vector3 sideNow = Vector3.ProjectOnPlane(c - b, axisNow), sideNew = Vector3.ProjectOnPlane(end - joint, axisNew);
            Quaternion turn = sideNow.sqrMagnitude > 1e-6f * lb * lb && sideNew.sqrMagnitude > 1e-10f
                ? Quaternion.LookRotation(axisNew, sideNew) * Quaternion.Inverse(Quaternion.LookRotation(axisNow, sideNow))
                : Quaternion.FromToRotation(axisNow, axisNew);
            Upper.rotation = turn * Upper.rotation;
            Vector3 lowerAt = Lower.position;
            Lower.rotation = Quaternion.FromToRotation(End.position - lowerAt, end - lowerAt) * Lower.rotation;

            // half the wrist's extra twist into the forearm
            Vector3 forearm = End.position - Lower.position;
            if (TwistShare > 0f && forearm.sqrMagnitude > 1e-10f)
            {
                Quaternion extra = endWanted * Quaternion.Inverse(Lower.rotation * endInLower);
                Lower.rotation = Quaternion.AngleAxis(TwistAngle(extra, forearm.normalized) * TwistShare, forearm) * Lower.rotation;
            }
            End.rotation = endWanted;
            ErrorM = Vector3.Distance(End.position, target);
        }

        /// <summary>The unit bend direction, square to <paramref name="dir"/>. The end moving by <paramref name="move"/>: the less, the
        /// more the animated bend is kept, however weak (an end already on its target leaves the limb alone).</summary>
        Vector3 Bend(Vector3 dir, Vector3 animated, Vector3? pole, float length, float move)
        {
            Vector3 p = Vector3.ProjectOnPlane(pole ?? animated, dir);
            Vector3 last = remembers ? Vector3.ProjectOnPlane(ToWorld(memory), dir) : Vector3.zero;
            bool hasLast = last.sqrMagnitude > 1e-8f;
            if (hasLast) last.Normalize();
            float trust = Mathf.Clamp01(p.magnitude / (WeakPole * length));
            if (!pole.HasValue) trust = Mathf.Max(trust, 1f - move / (WeakPole * length));
            Vector3 bend = p.sqrMagnitude > 1e-12f ? p.normalized : Vector3.zero;
            if (hasLast && trust < 1f) bend = bend * trust + last * (1f - trust);
            bend = Vector3.ProjectOnPlane(bend, dir);
            if (bend.sqrMagnitude < 1e-8f) bend = hasLast ? last : Square(dir);
            bend.Normalize();
            if (hasLast && MaxTurnDeg < 180f)
            {
                float swing = Vector3.SignedAngle(last, bend, dir);
                bend = Quaternion.AngleAxis(Mathf.Clamp(swing, -MaxTurnDeg, MaxTurnDeg), dir) * last;
            }
            return bend;
        }

        /// <summary>Any direction square to <paramref name="dir"/>: down, or forward for a vertical reach.</summary>
        static Vector3 Square(Vector3 dir)
        {
            Vector3 s = Vector3.ProjectOnPlane(Vector3.down, dir);
            return s.sqrMagnitude > 1e-4f ? s : Vector3.ProjectOnPlane(Vector3.forward, dir);
        }

        /// <summary>The mid joint's offset from the line between the limb's ends.</summary>
        static Vector3 Offset(Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 line = c - a;
            return line.sqrMagnitude > 1e-10f ? Vector3.ProjectOnPlane(b - a, line) : b - a;
        }

        void Remember(Vector3 worldBend)
        {
            memory = Upper.parent != null ? Quaternion.Inverse(Upper.parent.rotation) * worldBend : worldBend;
            remembers = true;
        }

        Vector3 ToWorld(Vector3 local) => Upper.parent != null ? Upper.parent.rotation * local : local;

        /// <summary>The signed turn of <paramref name="q"/> about <paramref name="axis"/> (unit), degrees, -180..180.</summary>
        public static float TwistAngle(Quaternion q, Vector3 axis)
        {
            float s = Vector3.Dot(new Vector3(q.x, q.y, q.z), axis);
            float deg = 2f * Mathf.Atan2(s, q.w) * Mathf.Rad2Deg;
            if (deg > 180f) deg -= 360f;
            if (deg < -180f) deg += 360f;
            return deg;
        }
    }
}
