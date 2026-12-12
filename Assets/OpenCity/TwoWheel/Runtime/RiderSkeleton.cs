using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.TwoWheel
{
    /// <summary>
    /// An IK effector in world space. For a hand: the grip point (where the bar runs through the fist) and the hand frame
    /// (forward = wrist to knuckles, up = back of the hand). For a foot: the sole contact point and the sole frame (forward =
    /// heel to toe, up = out of the instep). The pole is where the knee or elbow points. Weight 0 leaves the limb in the base pose.
    /// </summary>
    public struct Effector
    {
        public Vector3 Point;
        public Quaternion Frame;
        public Vector3 Pole;
        public float Weight;

        public static Effector Lerp(in Effector a, in Effector b, float t) => new Effector
        {
            Point = Vector3.LerpUnclamped(a.Point, b.Point, t),
            Frame = Quaternion.Slerp(a.Frame, b.Frame, t),
            Pole = Vector3.Slerp(a.Pole, b.Pole, t),
            Weight = Mathf.Lerp(a.Weight, b.Weight, t),
        };
    }

    /// <summary>A whole-body procedural pose: the pelvis, the torso line, the head's look and the four limb effectors.</summary>
    public struct PoseTargets
    {
        /// <summary>Midpoint of the two hip joints.</summary>
        public Vector3 HipMid;
        /// <summary>The pelvis frame (forward = where the belly faces, up = towards the spine).</summary>
        public Quaternion Pelvis;
        /// <summary>Desired direction from the first spine bone to the neck.</summary>
        public Vector3 TorsoDir;
        /// <summary>Chest twist about the torso line, degrees (+ turns the chest to the right).</summary>
        public float TorsoTwistDeg;
        /// <summary>Head forward and up (world); zero Look keeps the head on the chest.</summary>
        public Vector3 Look, HeadUp;
        public Effector HandL, HandR, FootL, FootR;
        /// <summary>Finger closure 0 (open, relaxed) .. 1 (wrapped round a bar).</summary>
        public float GripL, GripR;
        /// <summary>Procedural torso adjustment weight when a hand target is out of reach.</summary>
        public float ReachAssist;
        /// <summary>Distance behind the ball of the foot of the contact point (0 = ball on the pedal; a peg sits under the arch).</summary>
        public float FootContactBack;

        public static PoseTargets Lerp(in PoseTargets a, in PoseTargets b, float t)
        {
            var r = new PoseTargets
            {
                HipMid = Vector3.LerpUnclamped(a.HipMid, b.HipMid, t),
                Pelvis = Quaternion.Slerp(a.Pelvis, b.Pelvis, t),
                TorsoDir = Vector3.Slerp(a.TorsoDir, b.TorsoDir, t),
                TorsoTwistDeg = Mathf.Lerp(a.TorsoTwistDeg, b.TorsoTwistDeg, t),
                Look = Vector3.Slerp(a.Look, b.Look, t),
                HeadUp = Vector3.Slerp(a.HeadUp, b.HeadUp, t),
                HandL = Effector.Lerp(a.HandL, b.HandL, t),
                HandR = Effector.Lerp(a.HandR, b.HandR, t),
                FootL = Effector.Lerp(a.FootL, b.FootL, t),
                FootR = Effector.Lerp(a.FootR, b.FootR, t),
                GripL = Mathf.Lerp(a.GripL, b.GripL, t),
                GripR = Mathf.Lerp(a.GripR, b.GripR, t),
                ReachAssist = Mathf.Lerp(a.ReachAssist, b.ReachAssist, t),
                FootContactBack = Mathf.Lerp(a.FootContactBack, b.FootContactBack, t),
            };
            return r;
        }
    }

    /// <summary>
    /// The Humanoid's calibrated skeleton and the pose solver. Calibration reads the bind pose (the skinned mesh's bindposes:
    /// standing, feet flat) for the character, foot and hand frames, and toggles the knee and elbow Stretch muscles through a
    /// HumanPoseHandler to find each hinge's bend direction in the bones' own frames. <see cref="Apply"/> then poses the body
    /// in world space: a base muscle pose (fingers, toes, clavicles), the hips pinned, the spine bent to the torso line, two
    /// analytic two-bone IK chains per side (law of cosines plus a pole; each bone aligned by its own axis and hinge so the
    /// knee and elbow stay true hinges), the hands and feet set to their frames, the neck and head to the look.
    /// </summary>
    public sealed class RiderSkeleton
    {
        public sealed class Limb
        {
            public Transform A, B, C;
            public Vector3 AxisA, BendA, AxisB, BendB;
            public float LenA, LenB;
            public float Reach => LenA + LenB;
            internal Vector3 lastSide;
        }

        public readonly Animator Animator;
        public readonly Transform Root;
        public Transform Hips, Spine, Chest, UpperChest, Neck, Head, ShoulderL, ShoulderR, ToesL, ToesR;
        public Limb LegL, LegR, ArmL, ArmR;
        public Quaternion HipsOffset, HeadOffset, ChestOffset;
        /// <summary>Hip-joint midpoint in the hips bone's frame (world units).</summary>
        public Vector3 HipMidLocal;
        /// <summary>Each hip joint from the hip-joint midpoint, in the pelvis frame (world units).</summary>
        public Vector3 HipJointL, HipJointR;
        public Quaternion FootOffsetL, FootOffsetR, HandOffsetL, HandOffsetR;
        /// <summary>The ball of the foot on the ground, in the sole frame from the ankle (world units).</summary>
        public Vector3 SoleBallL, SoleBallR;
        /// <summary>Where a bar runs through the fist, in the hand frame from the wrist (world units).</summary>
        public Vector3 GripInHandL, GripInHandR;
        public float Scale = 1f, HipHeight, ShoulderHeight, AnkleHeight;
        public string Report = "";

        readonly HumanPoseHandler handler;
        HumanPose human;
        readonly float[] baseMuscles;
        readonly List<int> fingersL = new List<int>(), fingersR = new List<int>(), thumbsL = new List<int>(), thumbsR = new List<int>();
        float closedSign = -1f;
        readonly Transform[] bones = new Transform[(int)HumanBodyBones.LastBone];

        public static RiderSkeleton Bind(Animator animator, out string problem)
        {
            problem = null;
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman) { problem = "no Humanoid animator"; return null; }
            try { return new RiderSkeleton(animator); }
            catch (Exception e) { problem = e.Message; return null; }
        }

        RiderSkeleton(Animator animator)
        {
            Animator = animator;
            Root = animator.transform;
            Scale = Mathf.Max(1e-4f, Root.lossyScale.y);
            for (int i = 0; i < bones.Length; i++) bones[i] = animator.GetBoneTransform((HumanBodyBones)i);
            Transform B(HumanBodyBones b) => bones[(int)b] ?? throw new InvalidOperationException($"the avatar has no {b}");
            Hips = B(HumanBodyBones.Hips);
            Spine = B(HumanBodyBones.Spine);
            Chest = bones[(int)HumanBodyBones.Chest] ?? Spine;
            UpperChest = bones[(int)HumanBodyBones.UpperChest] ?? Chest;
            Neck = bones[(int)HumanBodyBones.Neck] ?? UpperChest;
            Head = B(HumanBodyBones.Head);
            ShoulderL = bones[(int)HumanBodyBones.LeftShoulder];
            ShoulderR = bones[(int)HumanBodyBones.RightShoulder];
            ToesL = bones[(int)HumanBodyBones.LeftToes];
            ToesR = bones[(int)HumanBodyBones.RightToes];
            LegL = new Limb { A = B(HumanBodyBones.LeftUpperLeg), B = B(HumanBodyBones.LeftLowerLeg), C = B(HumanBodyBones.LeftFoot) };
            LegR = new Limb { A = B(HumanBodyBones.RightUpperLeg), B = B(HumanBodyBones.RightLowerLeg), C = B(HumanBodyBones.RightFoot) };
            ArmL = new Limb { A = B(HumanBodyBones.LeftUpperArm), B = B(HumanBodyBones.LeftLowerArm), C = B(HumanBodyBones.LeftHand) };
            ArmR = new Limb { A = B(HumanBodyBones.RightUpperArm), B = B(HumanBodyBones.RightLowerArm), C = B(HumanBodyBones.RightHand) };
            foreach (var l in new[] { LegL, LegR, ArmL, ArmR })
            {
                l.LenA = Vector3.Distance(l.A.position, l.B.position);
                l.LenB = Vector3.Distance(l.B.position, l.C.position);
            }

            handler = new HumanPoseHandler(animator.avatar, Root);
            handler.GetHumanPose(ref human);
            baseMuscles = new float[human.muscles.Length];
            var names = HumanTrait.MuscleName;
            int Muscle(params string[] keys)
            {
                for (int i = 0; i < names.Length; i++)
                {
                    string n = Norm(names[i]);
                    bool all = true;
                    foreach (var k in keys) if (!n.Contains(k)) { all = false; break; }
                    if (all) return i;
                }
                return -1;
            }
            for (int i = 0; i < names.Length && i < baseMuscles.Length; i++)
            {
                string n = Norm(names[i]);
                if (!n.Contains("stretched")) continue;
                bool left = n.StartsWith("left"), right = n.StartsWith("right");
                bool thumb = n.Contains("thumb");
                bool finger = thumb || n.Contains("index") || n.Contains("middle") || n.Contains("ring") || n.Contains("little");
                if (!finger) continue;
                (left ? (thumb ? thumbsL : fingersL) : right ? (thumb ? thumbsR : fingersR) : null)?.Add(i);
            }

            // Bind frames, in the root's space: the skinned mesh's bindposes (standing, feet flat), else the pose as it is.
            var bind = BindPose(out float groundY, out string bindSource);
            Matrix4x4 M(Transform t) => bind.TryGetValue(t, out var m) ? m : Root.worldToLocalMatrix * t.localToWorldMatrix;
            Vector3 P(Transform t) => M(t).GetColumn(3);
            Quaternion R(Transform t) { var m = M(t); return Quaternion.LookRotation(m.GetColumn(2), m.GetColumn(1)); }

            Vector3 ballL = ToesL != null ? P(ToesL) : P(LegL.C) + Vector3.forward * 0.14f / Scale;
            Vector3 ballR = ToesR != null ? P(ToesR) : P(LegR.C) + Vector3.forward * 0.14f / Scale;
            Vector3 fwd = Vector3.ProjectOnPlane((ballL + ballR) - (P(LegL.C) + P(LegR.C)), Vector3.up).normalized;
            if (fwd.sqrMagnitude < 0.5f) fwd = Vector3.forward;
            var C = Quaternion.LookRotation(fwd, Vector3.up);
            var Ci = Quaternion.Inverse(C);
            HipsOffset = Ci * R(Hips);
            HeadOffset = Ci * R(Head);
            ChestOffset = Ci * R(UpperChest);
            HipHeight = ((P(LegL.A) + P(LegR.A)) * 0.5f).y * Scale - groundY * Scale;
            ShoulderHeight = ((P(ArmL.A) + P(ArmR.A)) * 0.5f).y * Scale - groundY * Scale;
            HipMidLocal = Quaternion.Inverse(Hips.rotation) * ((LegL.A.position + LegR.A.position) * 0.5f - Hips.position);
            var pelvisNow = Quaternion.Inverse(Hips.rotation * Quaternion.Inverse(HipsOffset));
            Vector3 mid = (LegL.A.position + LegR.A.position) * 0.5f;
            HipJointL = pelvisNow * (LegL.A.position - mid);
            HipJointR = pelvisNow * (LegR.A.position - mid);

            Quaternion Sole(Vector3 ankle, Vector3 ball) => Quaternion.LookRotation(Vector3.ProjectOnPlane(ball - ankle, Vector3.up).normalized, Vector3.up);
            var sL = Sole(P(LegL.C), ballL);
            var sR = Sole(P(LegR.C), ballR);
            FootOffsetL = Quaternion.Inverse(sL) * R(LegL.C);
            FootOffsetR = Quaternion.Inverse(sR) * R(LegR.C);
            AnkleHeight = (P(LegL.C).y - groundY) * Scale;
            SoleBallL = Quaternion.Inverse(sL) * (ballL - P(LegL.C)) * Scale;
            SoleBallL.y = -(P(LegL.C).y - groundY) * Scale;
            SoleBallR = Quaternion.Inverse(sR) * (ballR - P(LegR.C)) * Scale;
            SoleBallR.y = -(P(LegR.C).y - groundY) * Scale;

            HandOffsetL = Quaternion.Inverse(HandFrame(true, P, out string handL)) * R(ArmL.C);
            HandOffsetR = Quaternion.Inverse(HandFrame(false, P, out string handR)) * R(ArmR.C);
            float handLen = HandLength(true, P) * Scale;
            GripInHandL = GripInHandR = new Vector3(0f, -0.27f * handLen, 0.72f * handLen);

            // Hinges: each knee and elbow bent by its Stretch muscle (the more bent of +1 and -1), both bones' axes and the
            // bend direction read in their own frames.
            var saved = human;
            saved.muscles = (float[])human.muscles.Clone();
            string hinges = "";
            hinges += Hinge(LegL, Muscle("left", "lowerleg", "stretch")) + Hinge(LegR, Muscle("right", "lowerleg", "stretch"));
            hinges += Hinge(ArmL, Muscle("left", "forearm", "stretch")) + Hinge(ArmR, Muscle("right", "forearm", "stretch"));
            // Fingers: which sign of the Stretched muscles closes the fist.
            float open = FingerSpan(+1f), closed = FingerSpan(-1f);
            closedSign = closed <= open ? -1f : 1f;
            handler.SetHumanPose(ref saved);

            Report = $"bind {bindSource}; fwd ({fwd.x:0.00},{fwd.y:0.00},{fwd.z:0.00}); hip {HipHeight:0.000} shoulder {ShoulderHeight:0.000} ankle {AnkleHeight:0.000}; " +
                     $"leg {LegL.LenA:0.000}+{LegL.LenB:0.000} arm {ArmL.LenA:0.000}+{ArmL.LenB:0.000}; sole ball L ({SoleBallL.x:0.000},{SoleBallL.y:0.000},{SoleBallL.z:0.000}); " +
                     $"hand {handLen:0.000} ({handL}/{handR}); fingers close at {closedSign:+0;-0} (span open {open:0.000} closed {closed:0.000}); hinges {hinges}";
        }

        static string Norm(string s) => s.Replace(" ", "").Replace(".", "").Replace("-", "").ToLowerInvariant();

        Dictionary<Transform, Matrix4x4> BindPose(out float groundY, out string source)
        {
            var result = new Dictionary<Transform, Matrix4x4>();
            groundY = 0f;
            source = "current pose";
            float best = float.MaxValue;
            bool any = false;
            foreach (var smr in Root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null) continue;
                var bp = mesh.bindposes;
                var bs = smr.bones;
                if (bp == null || bs == null || bp.Length != bs.Length) continue;
                Matrix4x4 modelFromMesh = Root.worldToLocalMatrix * smr.transform.localToWorldMatrix;
                for (int i = 0; i < bs.Length; i++)
                    if (bs[i] != null && !result.ContainsKey(bs[i])) result[bs[i]] = modelFromMesh * bp[i].inverse;
                var b = mesh.bounds;
                for (int k = 0; k < 8; k++)
                {
                    var c = b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1));
                    best = Mathf.Min(best, modelFromMesh.MultiplyPoint3x4(c).y);
                }
                any = true;
                source = "bindposes";
            }
            if (any && best < float.MaxValue) groundY = best;
            if (!result.ContainsKey(Hips) || !result.ContainsKey(LegL.C) || !result.ContainsKey(ArmL.C))
            {
                result.Clear();
                source = "current pose";
                groundY = Root.InverseTransformPoint(LegL.C.position).y - 0.07f / Scale;
            }
            return result;
        }

        Transform Finger(bool left, string name, int joint)
        {
            var b = (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), (left ? "Left" : "Right") + name + (joint == 1 ? "Proximal" : joint == 2 ? "Intermediate" : "Distal"));
            return bones[(int)b];
        }

        float HandLength(bool left, Func<Transform, Vector3> P)
        {
            var hand = left ? ArmL.C : ArmR.C;
            var m1 = Finger(left, "Middle", 1) ?? Finger(left, "Index", 1);
            return m1 != null ? Vector3.Distance(P(hand), P(m1)) * 1.0f : 0.1f / Scale;
        }

        /// <summary>The bind hand frame: forward = wrist to the middle knuckle, up = the back of the hand (the bind finger curl
        /// shows the palm side; the thumb when the fingers are straight).</summary>
        Quaternion HandFrame(bool left, Func<Transform, Vector3> P, out string how)
        {
            var hand = left ? ArmL.C : ArmR.C;
            Vector3 h = P(hand);
            var m1t = Finger(left, "Middle", 1) ?? Finger(left, "Index", 1);
            if (m1t == null) { how = "no fingers"; return Quaternion.LookRotation(P(hand) - P(left ? ArmL.B : ArmR.B), Vector3.up); }
            Vector3 m1 = P(m1t);
            Vector3 f = (m1 - h).normalized;
            var i1 = Finger(left, "Index", 1);
            var p1 = Finger(left, "Little", 1) ?? Finger(left, "Ring", 1);
            Vector3 k = i1 != null && p1 != null ? P(i1) - P(p1) : Vector3.Cross(f, Vector3.up);
            Vector3 n = Vector3.Cross(f, k).normalized;
            Vector3 curl = Vector3.zero;
            var m3 = Finger(left, "Middle", 3) ?? Finger(left, "Middle", 2);
            if (m3 != null) curl = Vector3.ProjectOnPlane(P(m3) - m1, f);
            var t3 = Finger(left, "Thumb", 3) ?? Finger(left, "Thumb", 2);
            Vector3 thumb = t3 != null ? Vector3.ProjectOnPlane(Vector3.ProjectOnPlane(P(t3) - h, f), k.normalized) : Vector3.zero;
            float vote = Vector3.Dot(n, curl);
            how = $"curl {curl.magnitude * Scale * 1000f:0}mm";
            if (Mathf.Abs(vote) * Scale < 0.002f) { vote = Vector3.Dot(n, thumb); how += ", by thumb"; }
            Vector3 palm = vote >= 0f ? n : -n;
            return Quaternion.LookRotation(f, -palm);
        }

        string Hinge(Limb l, int muscle)
        {
            Vector3 u, v, bend;
            Quaternion qa, qb;
            if (muscle >= 0)
            {
                var pose = human;
                pose.muscles = new float[human.muscles.Length];
                pose.muscles[muscle] = 1f;
                handler.SetHumanPose(ref pose);
                float dPlus = Vector3.Distance(l.A.position, l.C.position);
                pose.muscles[muscle] = -1f;
                handler.SetHumanPose(ref pose);
                float dMinus = Vector3.Distance(l.A.position, l.C.position);
                if (dPlus < dMinus) { pose.muscles[muscle] = 1f; handler.SetHumanPose(ref pose); }
            }
            u = (l.B.position - l.A.position).normalized;
            v = (l.C.position - l.B.position).normalized;
            bend = Vector3.ProjectOnPlane(v, u);
            float angle = Vector3.Angle(u, v);
            if (bend.sqrMagnitude < 1e-6f) bend = Vector3.ProjectOnPlane(-Root.forward, u);
            bend.Normalize();
            qa = l.A.rotation;
            qb = l.B.rotation;
            Vector3 n = Vector3.Cross(u, bend);
            l.AxisA = Quaternion.Inverse(qa) * u;
            l.BendA = Quaternion.Inverse(qa) * bend;
            l.AxisB = Quaternion.Inverse(qb) * v;
            l.BendB = Quaternion.Inverse(qb) * Vector3.Cross(n, v);
            return $"{l.B.name} {angle:0}deg ";
        }

        float FingerSpan(float value)
        {
            var pose = human;
            pose.muscles = new float[human.muscles.Length];
            foreach (int i in fingersL) pose.muscles[i] = value;
            handler.SetHumanPose(ref pose);
            var tip = Finger(true, "Index", 3) ?? Finger(true, "Middle", 3);
            return tip != null ? Vector3.Distance(tip.position, ArmL.C.position) : 0f;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Solving

        /// <summary>Poses the body (all in world space; the root transform is left where it is).</summary>
        public void Apply(in PoseTargets t, float hingeTurnDeg = float.PositiveInfinity)
        {
            BasePose(t.GripL, t.GripR);

            // Hips: the pelvis frame and the hip-joint midpoint.
            Quaternion hipsRot = t.Pelvis * HipsOffset;
            Hips.SetPositionAndRotation(t.HipMid - hipsRot * HipMidLocal, hipsRot);

            // Spine: bend the three spine bones so the spine-to-neck line runs along TorsoDir, then the twist.
            Vector3 torso = t.TorsoDir.sqrMagnitude > 1e-6f ? t.TorsoDir.normalized : t.Pelvis * Vector3.up;
            Bend(torso);
            if (t.ReachAssist > 0f) ReachAssist(t, ref torso);
            if (Mathf.Abs(t.TorsoTwistDeg) > 0.01f)
            {
                var half = Quaternion.AngleAxis(t.TorsoTwistDeg * 0.5f, torso);
                if (Chest != Spine) Chest.rotation = half * Chest.rotation;
                UpperChest.rotation = half * UpperChest.rotation;
            }

            // Clavicles lean a little towards the hands.
            Shrug(ShoulderL, ArmL, t.HandL);
            Shrug(ShoulderR, ArmR, t.HandR);

            // Arms and legs.
            Arm(ArmL, t.HandL, HandOffsetL, GripInHandL, hingeTurnDeg);
            Arm(ArmR, t.HandR, HandOffsetR, GripInHandR, hingeTurnDeg);
            Leg(LegL, t.FootL, FootOffsetL, SoleBallL, t.FootContactBack, hingeTurnDeg);
            Leg(LegR, t.FootR, FootOffsetR, SoleBallR, t.FootContactBack, hingeTurnDeg);

            // Head: the look, the neck taking a share; never more than 75 degrees off the chest's own facing.
            Quaternion chestFacing = UpperChest.rotation * Quaternion.Inverse(ChestOffset);
            Quaternion want = t.Look.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(t.Look, t.HeadUp.sqrMagnitude > 1e-6f ? t.HeadUp : chestFacing * Vector3.up) * HeadOffset
                : chestFacing * HeadOffset;
            Quaternion neutral = chestFacing * HeadOffset;
            float off = Quaternion.Angle(neutral, want);
            if (off > 75f) want = Quaternion.Slerp(neutral, want, 75f / off);
            if (Neck != UpperChest)
            {
                Quaternion delta = want * Quaternion.Inverse(Head.rotation);
                Neck.rotation = Quaternion.Slerp(Quaternion.identity, delta, 0.45f) * Neck.rotation;
            }
            Head.rotation = want;
        }

        /// <summary>Finger closure (fraction of the Stretched muscles' closing range) relaxed and round a bar.</summary>
        public float RelaxedFingers = 0.15f, GripFingers = 0.75f;

        void BasePose(float gripL, float gripR)
        {
            Array.Clear(baseMuscles, 0, baseMuscles.Length);
            foreach (int i in fingersL) baseMuscles[i] = Mathf.Lerp(RelaxedFingers, GripFingers, gripL) * closedSign;
            foreach (int i in fingersR) baseMuscles[i] = Mathf.Lerp(RelaxedFingers, GripFingers, gripR) * closedSign;
            foreach (int i in thumbsL) baseMuscles[i] = Mathf.Lerp(0f, 0.35f * closedSign, gripL);
            foreach (int i in thumbsR) baseMuscles[i] = Mathf.Lerp(0f, 0.35f * closedSign, gripR);
            var pose = human;
            pose.muscles = baseMuscles;
            handler.SetHumanPose(ref pose);
        }

        void Bend(Vector3 torso)
        {
            for (int pass = 0; pass < 2; pass++)
            {
                Transform[] chain = { Spine, Chest, UpperChest };
                int n = Chest == Spine ? 1 : UpperChest == Chest ? 2 : 3;
                for (int i = 0; i < n; i++)
                {
                    Vector3 cur = Neck.position - Spine.position;
                    if (Neck == UpperChest) cur = Head.position - Spine.position;
                    var q = Quaternion.FromToRotation(cur, torso);
                    var part = Quaternion.Slerp(Quaternion.identity, q, 1f / (n - i));
                    chain[i].rotation = part * chain[i].rotation;
                }
            }
        }

        /// <summary>When a gripped bar is out of reach, pitch the torso further towards it (at most 20 degrees).</summary>
        void ReachAssist(in PoseTargets t, ref Vector3 torso)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                float worst = 0f;
                Vector3 towards = Vector3.zero;
                foreach (var (arm, eff, grip) in new[] { (ArmL, t.HandL, GripInHandL), (ArmR, t.HandR, GripInHandR) })
                {
                    if (eff.Weight < 0.99f) continue;
                    Vector3 wrist = eff.Point - eff.Frame * grip;
                    float need = Vector3.Distance(arm.A.position, wrist) - arm.Reach * 0.985f;
                    if (need > worst) { worst = need; towards = wrist - Spine.position; }
                }
                if (worst <= 0.002f) return;
                float len = Vector3.Distance(Spine.position, Neck.position) + 0.05f;
                float deg = Mathf.Min(20f, Mathf.Rad2Deg * worst / len * 1.15f) * t.ReachAssist;
                Vector3 axis = Vector3.Cross(torso, towards);
                if (axis.sqrMagnitude < 1e-8f) return;
                torso = Quaternion.AngleAxis(deg, axis.normalized) * torso;
                Bend(torso);
            }
        }

        static void Shrug(Transform clavicle, Limb arm, in Effector eff)
        {
            if (clavicle == null || eff.Weight <= 0f) return;
            Vector3 cur = arm.A.position - clavicle.position;
            Vector3 want = eff.Point - clavicle.position;
            var q = Quaternion.FromToRotation(cur, want);
            q.ToAngleAxis(out float ang, out Vector3 axis);
            if (ang > 180f) ang -= 360f;
            float use = Mathf.Clamp(ang * 0.14f, -12f, 12f) * eff.Weight;
            clavicle.rotation = Quaternion.AngleAxis(use, axis) * clavicle.rotation;
        }

        void Arm(Limb arm, in Effector eff, Quaternion handOffset, Vector3 gripInHand, float hingeTurnDeg)
        {
            if (eff.Weight <= 0f) return;
            Quaternion baseHand = arm.C.rotation;
            Vector3 baseWrist = arm.C.position;
            Vector3 wrist = eff.Point - eff.Frame * gripInHand;
            Quaternion handRot = eff.Frame * handOffset;
            if (eff.Weight < 1f)
            {
                wrist = Vector3.Lerp(baseWrist, wrist, eff.Weight);
                handRot = Quaternion.Slerp(baseHand, handRot, eff.Weight);
            }
            TwoBone(arm, wrist, eff.Pole, hingeTurnDeg);
            // Half the hand's twist about the forearm goes to the forearm (no twist bones), the rest stays at the wrist.
            Vector3 axis = (arm.C.position - arm.B.position).normalized;
            Quaternion rel = handRot * Quaternion.Inverse(arm.C.rotation);
            float twist = TwistAngle(rel, axis);
            arm.B.rotation = Quaternion.AngleAxis(twist * 0.5f, axis) * arm.B.rotation;
            arm.C.rotation = handRot;
        }

        void Leg(Limb leg, in Effector eff, Quaternion footOffset, Vector3 soleBall, float contactBack, float hingeTurnDeg)
        {
            if (eff.Weight <= 0f) return;
            Vector3 contact = soleBall + Vector3.back * contactBack;
            Vector3 ankle = eff.Point - eff.Frame * contact;
            Quaternion footRot = eff.Frame * footOffset;
            if (eff.Weight < 1f)
            {
                ankle = Vector3.Lerp(leg.C.position, ankle, eff.Weight);
                footRot = Quaternion.Slerp(leg.C.rotation, footRot, eff.Weight);
            }
            TwoBone(leg, ankle, eff.Pole, hingeTurnDeg);
            leg.C.rotation = footRot;
        }

        /// <summary>Analytic two-bone IK: the end on the target (or as near as the limb reaches, never straight past 0.9995 of
        /// its length), the middle joint towards the pole, each bone turned by its own axis and the shared hinge axis.</summary>
        static void TwoBone(Limb l, Vector3 target, Vector3 pole, float hingeTurnDeg)
        {
            Vector3 a = l.A.position;
            Vector3 d = target - a;
            float dist = d.magnitude;
            float la = l.LenA, lb = l.LenB;
            float max = (la + lb) * 0.9995f, min = Mathf.Abs(la - lb) + 0.01f;
            Vector3 dn = dist > 1e-5f ? d / dist : (l.C.position - a).normalized;
            dist = Mathf.Clamp(dist, min, max);
            Vector3 previousSide = Vector3.ProjectOnPlane(l.lastSide, dn);
            Vector3 side = Vector3.ProjectOnPlane(pole, dn);
            if (side.sqrMagnitude < 1e-8f) side = previousSide;
            if (side.sqrMagnitude < 1e-8f) side = Vector3.ProjectOnPlane(Vector3.forward, dn);
            if (side.sqrMagnitude < 1e-8f) side = Vector3.ProjectOnPlane(Vector3.right, dn);
            side.Normalize();
            if (hingeTurnDeg < 180f && previousSide.sqrMagnitude > 1e-8f)
            {
                // A pole crossing the limb axis can reverse the bend plane in one frame during a tumble blend.
                previousSide.Normalize();
                float turn = Vector3.SignedAngle(previousSide, side, dn);
                side = Quaternion.AngleAxis(Mathf.Clamp(turn, -hingeTurnDeg, hingeTurnDeg), dn) * previousSide;
            }
            l.lastSide = side;
            float cosA = Mathf.Clamp((la * la + dist * dist - lb * lb) / (2f * la * dist), -1f, 1f);
            float sinA = Mathf.Sqrt(1f - cosA * cosA);
            Vector3 u = dn * cosA + side * sinA;
            Vector3 joint = a + u * la;
            Vector3 v = (a + dn * dist - joint).normalized;
            Vector3 bend = Vector3.ProjectOnPlane(v, u);
            bend = bend.sqrMagnitude > 1e-8f ? bend.normalized : -side;
            Vector3 n = Vector3.Cross(u, bend);
            Vector3 bendB = Vector3.Cross(n, v);
            l.A.rotation = Quaternion.LookRotation(u, bend) * Quaternion.Inverse(Quaternion.LookRotation(l.AxisA, l.BendA));
            l.B.rotation = Quaternion.LookRotation(v, bendB) * Quaternion.Inverse(Quaternion.LookRotation(l.AxisB, l.BendB));
        }

        static float TwistAngle(Quaternion q, Vector3 axis)
        {
            Vector3 r = new Vector3(q.x, q.y, q.z);
            Vector3 p = Vector3.Project(r, axis);
            var twist = new Quaternion(p.x, p.y, p.z, q.w);
            float mag = Mathf.Sqrt(twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w);
            if (mag < 1e-6f) return 0f;
            twist = new Quaternion(twist.x / mag, twist.y / mag, twist.z / mag, twist.w / mag);
            twist.ToAngleAxis(out float angle, out Vector3 ax);
            if (angle > 180f) angle -= 360f;
            return Vector3.Dot(ax, axis) >= 0f ? angle : -angle;
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Measures

        public Vector3 GripPoint(bool left)
        {
            var arm = left ? ArmL : ArmR;
            var frame = arm.C.rotation * Quaternion.Inverse(left ? HandOffsetL : HandOffsetR);
            return arm.C.position + frame * (left ? GripInHandL : GripInHandR);
        }

        public Quaternion SoleFrame(bool left) => (left ? LegL : LegR).C.rotation * Quaternion.Inverse(left ? FootOffsetL : FootOffsetR);

        public Vector3 SolePoint(bool left, float contactBack)
        {
            var leg = left ? LegL : LegR;
            return leg.C.position + SoleFrame(left) * ((left ? SoleBallL : SoleBallR) + Vector3.back * contactBack);
        }

        /// <summary>Where the ankle must be for the sole contact point at <paramref name="contact"/> with the sole frame <paramref name="frame"/>.</summary>
        public Vector3 AnkleFor(bool left, Vector3 contact, Quaternion frame, float contactBack) =>
            contact - frame * ((left ? SoleBallL : SoleBallR) + Vector3.back * contactBack);

        public static float FlexionDeg(Limb l)
        {
            Vector3 hinge = l.A.rotation * Vector3.Cross(l.AxisA, l.BendA);
            return Vector3.SignedAngle(l.B.position - l.A.position, l.C.position - l.B.position, hinge);
        }

        /// <summary>The humanoid bones (for the jump metric).</summary>
        public IEnumerable<Transform> Bones
        {
            get { foreach (var b in bones) if (b != null) yield return b; }
        }

        // ---------------------------------------------------------------------------------------------------------------
        // Snapshots (the hand-over blends to and from the Animator)

        public sealed class Snapshot
        {
            public Quaternion[] Local;
            public Vector3 HipsLocal;
        }

        public Snapshot Capture()
        {
            var s = new Snapshot { Local = new Quaternion[bones.Length] };
            Capture(s);
            return s;
        }

        public void Capture(Snapshot s)
        {
            s.HipsLocal = Hips.localPosition;
            for (int i = 0; i < bones.Length; i++) if (bones[i] != null) s.Local[i] = bones[i].localRotation;
        }

        /// <summary>Each bone from <paramref name="from"/> towards the pose it has now, by <paramref name="t"/> (local rotations).</summary>
        public void BlendFrom(Snapshot from, float t)
        {
            if (from == null || t >= 1f) return;
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null) bones[i].localRotation = Quaternion.Slerp(from.Local[i], bones[i].localRotation, t);
            Hips.localPosition = Vector3.Lerp(from.HipsLocal, Hips.localPosition, t);
        }

        internal void Dispose() => handler.Dispose();
    }
}
