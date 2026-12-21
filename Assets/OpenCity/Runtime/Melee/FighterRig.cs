// FighterRig (BACKLOG 49): turns a fighting pose of com.gamesystems.melee (MeleePoses: hips, spine, wrists, ankles) into the bones
// of a humanoid body, over whatever the Animator wrote. One per body, player, walker or officer; the owner calls Tick in its
// LateUpdate. What it adds to the pose, so a fight reads as two bodies and not two animations:
//  - Feet stay where they stand in the world (FighterFeet): a step is a step, never a slide; a heel comes up about the ball.
//  - The blow lands on the body in front of it: around the contact the fist, the ball of the foot or the tool goes to Contact, a
//    point on the opponent's surface, and hands never go into the opponent's or their own head and chest (Obstacles).
//  - A hit is a push through the spine and head along the blow (Push), on a damped spring.
//  - The head looks at the opponent; the hands breathe.
// The rest pose comes from the avatar's own T-pose, so any humanoid of the game works. Pure transforms, no allocation per frame.
using System;
using GameSystems.Melee;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Combat
{
    /// <summary>A round part of a body that hands and tools stay out of (world).</summary>
    public struct BodyRound
    {
        public Vector3 A, B;
        public float Radius;

        /// <summary><paramref name="p"/> pushed out to <paramref name="gap"/> m from the surface when it is nearer or inside.</summary>
        public Vector3 Out(Vector3 p, float gap)
        {
            Vector3 ab = B - A;
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - A, ab) / ab.sqrMagnitude) : 0f;
            Vector3 c = A + ab * t, d = p - c;
            float r = Radius + gap, m = d.magnitude;
            if (m >= r) return p;
            return m > 1e-4f ? c + d * (r / m) : p + Vector3.up * r;
        }

        public float Distance(Vector3 p)
        {
            Vector3 ab = B - A;
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - A, ab) / ab.sqrMagnitude) : 0f;
            return Vector3.Distance(p, A + ab * t) - Radius;
        }
    }

    public sealed class FighterRig
    {
        /// <summary>Head and chest against the reference body (m): the skull with the face, the ribs with the shirt.</summary>
        public const float HeadRadius = .105f, ChestRadius = .135f, KnuckleGap = .012f;
        const float FadeIn = .12f, FadeOut = .22f;

        public readonly Animator Anim;
        public readonly Transform Root;
        /// <summary>This body against the reference one (hip height).</summary>
        public float Scale { get; private set; } = 1f;
        public readonly FighterFeet Feet;
        public bool Usable { get; private set; }
        /// <summary>How much of the pose is over the Animator's (0..1).</summary>
        public float Weight { get; private set; }
        /// <summary>The pose shown (reference metres), after the blend between clips.</summary>
        public readonly float[] Pose = new float[PoseChannel.Count];

        /// <summary>Fingers curl (tiers HIGH and MEDIUM).</summary>
        public bool Fingers = true;
        /// <summary>What the head looks at.</summary>
        public Vector3? Gaze;
        /// <summary>Where the blow lands (world, on the opponent's surface); only near the clip's contact.</summary>
        public Vector3? Contact;
        /// <summary>The opponent's head and chest, kept out of by hands and tool; <see cref="ObstacleCount"/> are in use.</summary>
        public readonly BodyRound[] Obstacles = new BodyRound[4];
        public int ObstacleCount;
        /// <summary>Moves both hands (world, m): the hold from behind goes to the height of the neck it holds.</summary>
        public Vector3 HandShift;

        /// <summary>The tool in the right hand (null: none): its own frame's hold for the right hand and for the left, and the middle of the
        /// part that hits, all along its -Z.</summary>
        public Transform Tool;
        public float ToolRight, ToolLeft, ToolContact;

        // ------------------------------------------------------------ measured, for tests and the smoke

        /// <summary>The last frame's striking point (knuckles, ball of the foot, the tool's contact), world.</summary>
        public Vector3 StrikePoint { get; private set; }
        /// <summary>Wrists' error from where they were asked to be this frame (m).</summary>
        public float HandErrorM { get; private set; }

        sealed class Bone
        {
            public Transform T;
            /// <summary>The T-pose's rotation in the body's frame, and its own local one.</summary>
            public Quaternion Rest, RestLocal;
            public Quaternion Animated;
        }

        sealed class Hand
        {
            public Vector3 F, D; // wrist to knuckles, back of the hand, in the hand bone's frame
            public float Length;
            public Transform[] Joints;
            public Quaternion[] Rest;
            public Vector3[] Axis;
            public float[] Max;
        }

        static readonly HumanBodyBones[] Used =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes,
        };
        const int Hips = 0, Spine = 1, Neck = 4, Head = 5, LClav = 6, LUpper = 7, LLower = 8, LHand = 9, RClav = 10, RUpper = 11, RLower = 12, RHand = 13,
            LThigh = 14, LShin = 15, LFoot = 16, LToes = 17, RThigh = 18, RShin = 19, RFoot = 20, RToes = 21;
        static readonly float[] FingerMax = { 82f, 98f, 72f }, ThumbMax = { 38f, 42f, 52f };

        readonly Bone[] bones = new Bone[22];
        readonly Hand[] hands = new Hand[2];
        readonly LimbIK leftArm, rightArm, leftLeg, rightLeg;
        readonly float armLength, legLength, ankleRest;
        /// <summary>Hips bone over the middle of the leg joints, in the hips bone's rest frame.</summary>
        readonly Vector3 hipsUp;

        // the clip shown and the blend from the pose before it
        MeleeClip clip;
        readonly float[] from = new float[PoseChannel.Count], next = new float[PoseChannel.Count];
        float blend = 1f, blendSeconds;
        bool wanted, first = true;
        double clipTime;

        // hits: a rotation vector (rad, world) on a damped spring, for the spine and, quicker, the head; and a shove of the hips
        Vector3 bend, bendSpeed, nod, nodSpeed, shove, shoveSpeed;

        // getting up from a ragdoll: the bones as they lay
        readonly Quaternion[] lay = new Quaternion[22];
        Vector3 layHips;
        float layLeft, laySeconds;
        float breath;

        public FighterRig(Animator anim, Transform root)
        {
            Anim = anim;
            Root = root;
            Feet = new FighterFeet(this);
            if (anim == null || !anim.isHuman) return;
            SkeletonBone[] skeleton = null;
            try { skeleton = anim.avatar != null ? anim.avatar.humanDescription.skeleton : null; } catch (Exception) { }
            for (int i = 0; i < Used.Length; i++)
            {
                var t = anim.GetBoneTransform(Used[i]);
                if (t == null) continue;
                RestOf(t, skeleton, out var rot, out _);
                bones[i] = new Bone { T = t, Rest = rot, RestLocal = LocalRest(t, skeleton) };
            }
            leftArm = LimbIK.LeftArm(anim);
            rightArm = LimbIK.RightArm(anim);
            leftLeg = LimbIK.Of(anim, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot);
            rightLeg = LimbIK.Of(anim, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
            if (bones[Hips] == null || bones[Spine] == null || bones[Head] == null || leftArm == null || rightArm == null || leftLeg == null || rightLeg == null) return;

            // the T-pose faces +Z of the body in every rig here; one that does not is turned
            RestOf(bones[LThigh].T, skeleton, out _, out var lt);
            RestOf(bones[RThigh].T, skeleton, out _, out var rt);
            RestOf(bones[Hips].T, skeleton, out _, out var hp);
            RestOf(bones[LFoot].T, skeleton, out _, out var lf);
            Vector3 across = Vector3.ProjectOnPlane(rt - lt, Vector3.up);
            Quaternion face = across.sqrMagnitude > 1e-6f ? Quaternion.Inverse(Quaternion.LookRotation(Vector3.Cross(across, Vector3.up), Vector3.up)) : Quaternion.identity;
            for (int i = 0; i < bones.Length; i++) if (bones[i] != null) bones[i].Rest = face * bones[i].Rest;
            float s = root.lossyScale.y > 1e-3f ? root.lossyScale.y : 1f;
            hipsUp = Quaternion.Inverse(bones[Hips].Rest) * (face * (hp - (lt + rt) * .5f)) * s;
            ankleRest = Mathf.Clamp(lf.y * s, .04f, .16f);
            legLength = Vector3.Distance(leftLeg.Upper.position, leftLeg.Lower.position) + Vector3.Distance(leftLeg.Lower.position, leftLeg.End.position);
            armLength = Vector3.Distance(rightArm.Upper.position, rightArm.Lower.position) + Vector3.Distance(rightArm.Lower.position, rightArm.End.position);
            Scale = Mathf.Clamp((legLength + ankleRest) / PoseChannel.HipHeight, .6f, 1.4f);
            hands[0] = MakeHand(false, skeleton);
            hands[1] = MakeHand(true, skeleton);
            Usable = legLength > .3f && armLength > .2f && hands[0] != null && hands[1] != null;
            MeleePoses.Ready.Sample(0, Pose);
        }

        // ------------------------------------------------------------ what to show

        /// <summary>Shows <paramref name="c"/> at <paramref name="t"/> s (0..Duration), blending over from the last clip.</summary>
        public void Show(MeleeClip c, double t, float fade = .09f)
        {
            if (c == null) { wanted = false; return; }
            if (!wanted && Weight <= 0f) first = true;
            wanted = true;
            // the same move again (a second jab) starts over: from where the limbs are
            if (c != clip || t < clipTime - .05)
            {
                if (!first) { Array.Copy(Pose, from, from.Length); blend = 0f; blendSeconds = Mathf.Max(.01f, fade); }
                else blend = 1f;
                clip = c;
                first = false;
            }
            clipTime = t;
        }

        /// <summary>Back to the Animator: the pose fades, the feet step to where the Animator has them.</summary>
        public void Release() => wanted = false;

        public MeleeClip Clip => clip;

        /// <summary>A blow goes through the body along <paramref name="along"/> (world, level): <paramref name="strength"/> 1 is a jab.</summary>
        public void Push(Vector3 along, float strength, bool head)
        {
            along.y = 0f;
            if (along.sqrMagnitude < 1e-6f) return;
            along.Normalize();
            Vector3 axis = Vector3.Cross(Vector3.up, along);
            bendSpeed += axis * (head ? 1.7f : 2.6f) * strength;
            nodSpeed += axis * (head ? 5.2f : -1.6f) * strength;
            shoveSpeed += along * .42f * strength;
        }

        /// <summary>Takes the bones as they are now (a ragdoll at rest) and blends out of them over <paramref name="seconds"/>.</summary>
        public void RiseFrom(float seconds)
        {
            for (int i = 0; i < bones.Length; i++) if (bones[i] != null) lay[i] = bones[i].T.rotation;
            layHips = bones[Hips].T.position;
            layLeft = laySeconds = Mathf.Max(.05f, seconds);
            Weight = 1f;
            first = true;
            blend = 1f;
            bend = bendSpeed = nod = nodSpeed = shove = shoveSpeed = Vector3.zero;
            Feet.Forget();
        }

        /// <summary>The body is somebody else's from now (handed back, a new person): nothing carries over.</summary>
        public void Forget()
        {
            Weight = 0f;
            wanted = false;
            first = true;
            clip = null;
            layLeft = 0f;
            bend = bendSpeed = nod = nodSpeed = shove = shoveSpeed = HandShift = Vector3.zero;
            Contact = Gaze = null;
            ObstacleCount = 0;
            leftArm?.Reset(); rightArm?.Reset(); leftLeg?.Reset(); rightLeg?.Reset();
            Feet.Forget();
        }

        public void Shift(Vector3 delta) { layHips += delta; Feet.Shift(delta); }

        // ------------------------------------------------------------ the parts other bodies keep out of

        public Vector3 HeadCentre => bones[Head].T.position + (bones[Head].T.rotation * Quaternion.Inverse(bones[Head].Rest)) * new Vector3(0f, .085f, .025f) * Scale;
        public Vector3 ChestCentre => Vector3.Lerp(bones[Spine].T.position, bones[Neck] != null ? bones[Neck].T.position : bones[Head].T.position, .62f);

        /// <summary>This body's head and chest as they are now.</summary>
        public int Rounds(BodyRound[] into)
        {
            Vector3 neck = bones[Neck] != null ? bones[Neck].T.position : bones[Head].T.position, low = bones[Hips].T.position;
            Vector3 up = (neck - low).normalized;
            into[0] = new BodyRound { A = HeadCentre, B = HeadCentre - up * (.05f * Scale), Radius = HeadRadius * Scale };
            into[1] = new BodyRound { A = Vector3.Lerp(low, neck, .10f), B = neck - up * (.12f * Scale), Radius = ChestRadius * Scale };
            return 2;
        }

        public Transform BoneOf(HumanBodyBones b) => Anim != null ? Anim.GetBoneTransform(b) : null;

        // ------------------------------------------------------------ each frame

        /// <summary>The bones for this frame. <paramref name="velocity"/>: the body's own walk (m/s, world), for the steps ahead of it.
        /// True while anything of the pose is shown.</summary>
        public bool Tick(float dt, Vector3 velocity)
        {
            if (!Usable || dt <= 0f) return false;
            Weight = Mathf.MoveTowards(Weight, wanted ? 1f : 0f, dt / (wanted ? FadeIn : FadeOut));
            Springs(dt);
            if (Weight <= 0f && !Feet.Active)
            {
                if (bend.sqrMagnitude > 1e-6f || nod.sqrMagnitude > 1e-6f) Flinch(); // hit without a fight: over the Animator alone
                return false;
            }
            for (int i = 0; i < bones.Length; i++) if (bones[i] != null) bones[i].Animated = bones[i].T.rotation;
            Vector3 animatedHips = bones[Hips].T.position;
            Vector3 la = leftLeg.End.position, ra = rightLeg.End.position;

            if (clip != null) clip.Sample(clipTime, next);
            blend = Mathf.Min(1f, blend + dt / Mathf.Max(.01f, blendSeconds));
            float e = blend * blend * (3f - 2f * blend);
            for (int c = 0; c < Pose.Length; c++) Pose[c] = from[c] + (next[c] - from[c]) * e;
            if (blend >= 1f) Array.Copy(next, Pose, Pose.Length);

            float k = Scale, w = Weight * Weight * (3f - 2f * Weight);
            Vector3 fwd = Vector3.ProjectOnPlane(Root.forward, Vector3.up);
            Quaternion R = fwd.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwd, Vector3.up) : Quaternion.identity;
            Vector3 P = Root.position;
            breath += dt;
            float bob = Mathf.Sin(breath * 5.2f) * .004f, sway = Mathf.Sin(breath * 2.6f + .7f) * .006f;

            Feet.Tick(dt, P, R, velocity, wanted, la, ra, bones[LFoot].Animated * Quaternion.Inverse(bones[LFoot].Rest),
                bones[RFoot].Animated * Quaternion.Inverse(bones[RFoot].Rest), ankleRest);

            // ---- hips
            Quaternion hip = R * Quaternion.Euler(Pose[PoseChannel.HipPitch] * Mathf.Rad2Deg, Pose[PoseChannel.HipYaw] * Mathf.Rad2Deg, Pose[PoseChannel.HipRoll] * Mathf.Rad2Deg);
            Quaternion bent = Vec(bend * .35f) * hip;
            Quaternion hipsRot = bent * bones[Hips].Rest;
            Vector3 pelvis = P + R * (new Vector3(Pose[0] + sway * .5f, Pose[1] + bob, Pose[2]) * k) + shove;
            Vector3 hipsAt = pelvis + hipsRot * hipsUp;
            bones[Hips].T.SetPositionAndRotation(Vector3.Lerp(animatedHips, hipsAt, w), Quaternion.Slerp(bones[Hips].Animated, hipsRot, w));
            // no foot out of reach: the hips come down for it
            float drop = Mathf.Max(Feet.Short(0, leftLeg.Upper.position, legLength), Feet.Short(1, rightLeg.Upper.position, legLength));
            if (drop > 0f) bones[Hips].T.position += Vector3.down * Mathf.Min(drop, .16f * k);

            // ---- spine, chest, head
            float sp = Pose[PoseChannel.SpinePitch] * Mathf.Rad2Deg, sy = Pose[PoseChannel.SpineYaw] * Mathf.Rad2Deg, sr = Pose[PoseChannel.SpineRoll] * Mathf.Rad2Deg;
            int n = 0;
            for (int i = 0; i < 3; i++) if (bones[Spine + i] != null) n++;
            Quaternion chest = bent;
            for (int i = 0, j = 0; i < 3; i++)
            {
                var b = bones[Spine + i];
                if (b == null) continue;
                float share = ++j / (float)n;
                chest = Vec(bend * (.35f + .65f * share)) * hip * Quaternion.Euler(sp * share, sy * share, sr * share);
                b.T.rotation = Quaternion.Slerp(b.Animated, chest * b.Rest, w);
            }
            Vector3 eyes = bones[Head].T.position + R * new Vector3(0f, .08f, .08f) * k;
            Vector3 look = Gaze.HasValue ? Gaze.Value - eyes : R * Vector3.forward;
            if (look.sqrMagnitude < .04f) look = R * Vector3.forward;
            Quaternion toward = Quaternion.LookRotation(look.normalized, Vector3.up) * Quaternion.Euler(Pose[PoseChannel.HeadPitch] * Mathf.Rad2Deg, Pose[PoseChannel.HeadYaw] * Mathf.Rad2Deg, 0f);
            toward = Quaternion.RotateTowards(chest, toward, 72f);
            toward = Vec(nod) * toward;
            if (bones[Neck] != null) bones[Neck].T.rotation = Quaternion.Slerp(bones[Neck].Animated, Quaternion.Slerp(chest, toward, .45f) * bones[Neck].Rest, w);
            bones[Head].T.rotation = Quaternion.Slerp(bones[Head].Animated, toward * bones[Head].Rest, w);

            // ---- arms
            float reachW = ContactWeight();
            StrikeWith with = clip != null ? clip.With : StrikeWith.None;
            bool tool = Tool != null;
            Vector3 carried = (Vec(bend * .8f) * (chest * Vector3.up * .45f * k) - chest * Vector3.up * .45f * k) + shove; // the hands ride on a pushed body
            Vector3 breathe = new Vector3(sway * .5f, bob * 1.4f, 0f);
            Vector3 lh = P + R * ((new Vector3(Pose[11], Pose[12], Pose[13]) + breathe) * k) + carried + HandShift;
            Vector3 rh = P + R * ((new Vector3(Pose[14], Pose[15], Pose[16]) + breathe) * k) + carried + HandShift;
            Vector3 le = R * new Vector3(Pose[17], Pose[18], Pose[19]), re = R * new Vector3(Pose[20], Pose[21], Pose[22]);
            Vector3 td = R * new Vector3(Pose[37], Pose[38], Pose[39]);
            td = td.sqrMagnitude > 1e-4f ? td.normalized : R * Vector3.up;
            HandErrorM = 0f;
            if (Contact.HasValue && reachW > 0f)
            {
                Vector3 aim = R * new Vector3(clip.AimX, clip.AimY, clip.AimZ), at = Contact.Value;
                if (with == StrikeWith.LeftHand) lh = Toward(lh, at - Fist(leftArm.Upper.position, at, aim, 0), reachW);
                else if (with == StrikeWith.RightHand && clip != MeleePoses.Hold) rh = Toward(rh, at - Fist(rightArm.Upper.position, at, aim, 1), reachW);
                else if (with == StrikeWith.GunButt) rh = Toward(rh, at - aim * (.06f * k) + Vector3.up * (.03f * k), reachW);
                else if (with == StrikeWith.Tool && tool) rh = Toward(rh, at - td * (ToolContact - ToolRight), reachW);
            }
            rh = Clear(rh, rightArm, 1);
            Arm(1, rightArm, RClav, rh, re, tool ? td : (Vector3?)null, chest, R, w);
            if (tool)
            {
                PlaceTool(td, w);
                // the tool stays out of the body it hits: the hand gives way
                Vector3 mid = Tool.position + Tool.rotation * Vector3.back * ToolContact, clear = mid;
                for (int i = 0; i < ObstacleCount; i++) clear = Obstacles[i].Out(clear, .025f);
                if ((clear - mid).sqrMagnitude > 1e-6f)
                {
                    rh += Vector3.ClampMagnitude(clear - mid, .22f);
                    Arm(1, rightArm, RClav, rh, re, td, chest, R, w);
                    PlaceTool(td, w);
                }
            }
            float two = tool ? Pose[PoseChannel.TwoHands] : 0f;
            lh = Clear(lh, leftArm, 0);
            if (two > .001f)
            {
                Vector3 dir = Tool.rotation * Vector3.back;
                Vector3 grip = Tool.position + dir * (ToolRight + Pose[PoseChannel.LeftAlong] * k);
                HandOn(0, grip, dir, leftArm.Upper.position, out var wrist, out _);
                lh = Vector3.Lerp(lh, wrist, two);
                Arm(0, leftArm, LClav, lh, le, two > .5f ? dir : (Vector3?)null, chest, R, w);
            }
            else Arm(0, leftArm, LClav, lh, le, null, chest, R, w);
            if (Fingers)
            {
                Curl(0, Mathf.Max(Pose[PoseChannel.LeftGrip], two * .82f), w);
                Curl(1, tool ? .82f : Pose[PoseChannel.RightGrip], w);
            }

            // ---- legs: the feet are where FighterFeet has them, whatever the pose's weight
            if (Contact.HasValue && reachW > 0f && with == StrikeWith.RightFoot) Feet.Strike(1, Contact.Value, reachW);
            Leg(0, leftLeg, LFoot, LToes, R, hip);
            Leg(1, rightLeg, RFoot, RToes, R, hip);

            if (layLeft > 0f)
            {
                layLeft = Mathf.Max(0f, layLeft - dt);
                float u = 1f - layLeft / laySeconds;
                u = u * u * (3f - 2f * u);
                Vector3 at = Vector3.Lerp(layHips, bones[Hips].T.position, u);
                for (int i = 0; i < bones.Length; i++) if (bones[i] != null) bones[i].Animated = bones[i].T.rotation;
                bones[Hips].T.position = at;
                for (int i = 0; i < bones.Length; i++) if (bones[i] != null) bones[i].T.rotation = Quaternion.Slerp(lay[i], bones[i].Animated, u);
            }
            StrikePoint = PointOf(with);
            return true;
        }

        /// <summary>1 as the blow lands and while its window is open, 0 a tenth of a second before and after.</summary>
        float ContactWeight()
        {
            if (clip == null || clip.With == StrikeWith.None || clip.Contact <= 0) return 0f;
            float before = (float)(clip.Contact - clipTime), after = -before;
            if (before > 0f) return Mathf.SmoothStep(0f, 1f, 1f - before / .10f);
            return Mathf.SmoothStep(0f, 1f, 1f - Mathf.Max(0f, after - .05f) / .12f);
        }

        /// <summary>A target moved to where it should land; no farther than an arm can honestly add (a miss stays a miss).</summary>
        Vector3 Toward(Vector3 from, Vector3 to, float weight) => from + Vector3.ClampMagnitude(to - from, .34f * Scale) * weight;

        /// <summary>The knuckles from the wrist as the fist arrives.</summary>
        Vector3 Fist(Vector3 shoulder, Vector3 at, Vector3 aim, int side)
        {
            Vector3 d = (at - shoulder).normalized + aim * .6f;
            return d.normalized * (hands[side].Length + .018f * Scale);
        }

        /// <summary>The wrist kept out of the opponent and out of one's own head.</summary>
        Vector3 Clear(Vector3 wrist, LimbIK arm, int side)
        {
            Vector3 d = wrist - arm.Upper.position;
            Vector3 knuckle = d.sqrMagnitude > 1e-6f ? d.normalized * (hands[side].Length + .018f * Scale) : Vector3.zero;
            Vector3 p = wrist + knuckle, q = p;
            for (int i = 0; i < ObstacleCount; i++) q = Obstacles[i].Out(q, KnuckleGap);
            wrist += q - p;
            var own = new BodyRound { A = HeadCentre, B = HeadCentre, Radius = HeadRadius * Scale };
            return own.Out(wrist, .045f * Scale);
        }

        void Arm(int side, LimbIK arm, int clav, Vector3 wrist, Vector3 elbow, Vector3? tool, Quaternion chest, Quaternion R, float w)
        {
            var c = bones[clav];
            if (c != null)
            {
                c.T.rotation = chest * c.Rest;
                // the shoulder goes with a long reach
                Vector3 joint = arm.Upper.position, at = c.T.position;
                float over = Vector3.Distance(joint, wrist) - armLength * .93f, len = Vector3.Distance(joint, at);
                Vector3 axis = Vector3.Cross(joint - at, wrist - at);
                if (over > 0f && len > .02f && axis.sqrMagnitude > 1e-8f)
                    c.T.rotation = Quaternion.AngleAxis(Mathf.Min(24f, over / len * Mathf.Rad2Deg), axis.normalized) * c.T.rotation;
            }
            bones[side == 0 ? LUpper : RUpper].T.localRotation = bones[side == 0 ? LUpper : RUpper].RestLocal;
            bones[side == 0 ? LLower : RLower].T.localRotation = bones[side == 0 ? LLower : RLower].RestLocal;
            bones[side == 0 ? LHand : RHand].T.localRotation = bones[side == 0 ? LHand : RHand].RestLocal;
            Vector3 pole = (arm.Upper.position + wrist) * .5f + elbow.normalized * .5f;
            arm.Solve(wrist, 1f, pole);
            Vector3 f = (arm.End.position - arm.Lower.position).normalized;
            Quaternion rot = tool.HasValue ? HoldRotation(side, tool.Value, f) : FistRotation(side, f, Pose[side == 0 ? PoseChannel.LeftTurn : PoseChannel.RightTurn], R);
            arm.Solve(wrist, 1f, pole, rot);
            HandErrorM = Mathf.Max(HandErrorM, arm.ErrorM);
            if (w < 1f)
            {
                // blended as rotations: the hand over from the Animator's arms
                int u = side == 0 ? LUpper : RUpper;
                Quaternion a = c != null ? c.T.rotation : Quaternion.identity, b = bones[u].T.rotation, l = bones[u + 1].T.rotation, h = bones[u + 2].T.rotation;
                if (c != null) c.T.rotation = Quaternion.Slerp(c.Animated, a, w);
                bones[u].T.rotation = Quaternion.Slerp(bones[u].Animated, b, w);
                bones[u + 1].T.rotation = Quaternion.Slerp(bones[u + 1].Animated, l, w);
                bones[u + 2].T.rotation = Quaternion.Slerp(bones[u + 2].Animated, h, w);
            }
        }

        /// <summary>A fist along the forearm: the back of the hand out to the side (turn 0), up (1), away from the face (-1).</summary>
        Quaternion FistRotation(int side, Vector3 f, float turn, Quaternion R)
        {
            Vector3 o = Vector3.ProjectOnPlane(R * (side == 0 ? Vector3.left : Vector3.right), f);
            if (o.sqrMagnitude < 1e-4f) o = Vector3.ProjectOnPlane(R * Vector3.up, f);
            o.Normalize();
            Vector3 b = side == 0 ? Vector3.Cross(o, f) : Vector3.Cross(f, o);
            float a = turn * Mathf.PI * .5f;
            return Quaternion.LookRotation(f, o * Mathf.Cos(a) + b * Mathf.Sin(a)) * Quaternion.Inverse(Quaternion.LookRotation(hands[side].F, hands[side].D));
        }

        /// <summary>A hand closed round a bar that points <paramref name="dir"/> on the thumb's side; the wrist bends no more than 55 degrees for it.</summary>
        Quaternion HoldRotation(int side, Vector3 dir, Vector3 forearm)
        {
            Vector3 f = Vector3.ProjectOnPlane(forearm, dir);
            f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.ProjectOnPlane(Vector3.down, dir).normalized;
            float off = Vector3.Angle(f, forearm);
            if (off > 55f) f = Vector3.RotateTowards(f, forearm, (off - 55f) * Mathf.Deg2Rad, 0f);
            Vector3 thumb = Vector3.ProjectOnPlane(dir, f).normalized;
            Vector3 back = side == 0 ? Vector3.Cross(f, thumb) : Vector3.Cross(thumb, f);
            return Quaternion.LookRotation(f, back) * Quaternion.Inverse(Quaternion.LookRotation(hands[side].F, hands[side].D));
        }

        /// <summary>Where the bar runs through a closed hand, from the wrist (world, for a hand at this rotation).</summary>
        Vector3 PalmFrom(int side, Quaternion rot) => rot * (hands[side].F * (hands[side].Length * .92f) - hands[side].D * (.030f * Scale));

        void HandOn(int side, Vector3 grip, Vector3 dir, Vector3 shoulder, out Vector3 wrist, out Quaternion rot)
        {
            Vector3 f = (grip - shoulder).normalized;
            rot = HoldRotation(side, dir, f);
            wrist = grip - PalmFrom(side, rot);
        }

        void PlaceTool(Vector3 dir, float w)
        {
            // the bar goes where the hand got to
            var hand = rightArm.End;
            Vector3 palm = hand.position + PalmFrom(1, hand.rotation);
            // while the pose fades the bar turns with the hand
            Vector3 thumb = Vector3.Cross(hand.rotation * hands[1].F, hand.rotation * hands[1].D);
            Vector3 d = Vector3.Slerp(thumb, dir, w);
            Vector3 up = Vector3.ProjectOnPlane(hand.rotation * hands[1].F, d);
            Quaternion rot = Quaternion.LookRotation(-d, up.sqrMagnitude > 1e-6f ? up : Vector3.up);
            Tool.SetPositionAndRotation(palm - rot * Vector3.back * ToolRight, rot);
        }

        void Leg(int side, LimbIK leg, int foot, int toes, Quaternion R, Quaternion hip)
        {
            float share = Feet.LegWeight;
            if (share <= 0f) return;
            Feet.Placed(side, out Vector3 ankle, out Quaternion rot, out float pitch);
            Vector3 way = Quaternion.Euler(0f, Feet.Yaw(side), 0f) * Vector3.forward * .55f + hip * Vector3.forward * .45f;
            Vector3 pole = (leg.Upper.position + ankle) * .5f + Vector3.ProjectOnPlane(way, Vector3.up).normalized * .6f;
            leg.Solve(ankle, share, pole, rot * bones[foot].Rest);
            var t = bones[toes];
            if (t == null) return;
            // the toes stay on the ground under a raised heel
            Quaternion flat = Quaternion.AngleAxis(-Mathf.Clamp(pitch * Mathf.Rad2Deg, 0f, 55f), rot * Vector3.right) * rot * t.Rest;
            t.T.rotation = Quaternion.Slerp(t.T.rotation, flat, share);
        }

        void Curl(int side, float amount, float w)
        {
            var h = hands[side];
            for (int i = 0; i < h.Joints.Length; i++)
            {
                if (h.Joints[i] == null) continue;
                h.Joints[i].localRotation = Quaternion.Slerp(h.Joints[i].localRotation, h.Rest[i] * Quaternion.AngleAxis(Mathf.Clamp01(amount) * h.Max[i], h.Axis[i]), w);
            }
        }

        void Springs(float dt)
        {
            for (float left = dt; left > 0f; left -= 1f / 120f)
            {
                float s = Mathf.Min(left, 1f / 120f);
                bendSpeed += (-190f * bend - 15f * bendSpeed) * s; bend += bendSpeed * s;
                nodSpeed += (-230f * nod - 17f * nodSpeed) * s; nod += nodSpeed * s;
                shoveSpeed += (-120f * shove - 17f * shoveSpeed) * s; shove += shoveSpeed * s;
            }
            bend = Vector3.ClampMagnitude(bend, .55f);
            nod = Vector3.ClampMagnitude(nod, .75f);
        }

        void Flinch()
        {
            int n = 0;
            for (int i = 0; i < 3; i++) if (bones[Spine + i] != null) n++;
            for (int i = 0; i < 3; i++) if (bones[Spine + i] != null) bones[Spine + i].T.rotation = Vec(bend / n) * bones[Spine + i].T.rotation;
            bones[Head].T.rotation = Vec(nod - bend * .4f) * bones[Head].T.rotation;
        }

        static Quaternion Vec(Vector3 v)
        {
            float a = v.magnitude;
            return a > 1e-5f ? Quaternion.AngleAxis(a * Mathf.Rad2Deg, v / a) : Quaternion.identity;
        }

        /// <summary>The part that hits, where it is now.</summary>
        public Vector3 PointOf(StrikeWith with)
        {
            switch (with)
            {
                case StrikeWith.LeftHand: return leftArm.End.position + leftArm.End.rotation * hands[0].F * (hands[0].Length + .018f * Scale);
                case StrikeWith.RightHand: return rightArm.End.position + rightArm.End.rotation * hands[1].F * (hands[1].Length + .018f * Scale);
                case StrikeWith.GunButt: return rightArm.End.position;
                case StrikeWith.Tool: return Tool != null ? Tool.position + Tool.rotation * Vector3.back * ToolContact : rightArm.End.position;
                case StrikeWith.RightFoot: return Feet.BallOf(1);
                default: return bones[Hips].T.position;
            }
        }

        public Vector3 WristAt(int side) => (side == 0 ? leftArm : rightArm).End.position;
        public Vector3 KnuckleAt(int side) => PointOf(side == 0 ? StrikeWith.LeftHand : StrikeWith.RightHand);
        public Vector3 HipsAt => bones[Hips].T.position;

        // ------------------------------------------------------------ building

        static Quaternion LocalRest(Transform t, SkeletonBone[] skeleton)
        {
            if (skeleton != null) foreach (var b in skeleton) if (b.name == t.name) return b.rotation;
            return t.localRotation;
        }

        /// <summary>The T-pose's rotation and place of a bone in the Animator's frame.</summary>
        void RestOf(Transform t, SkeletonBone[] skeleton, out Quaternion rot, out Vector3 at)
        {
            rot = Quaternion.identity;
            at = Vector3.zero;
            for (Transform x = t; x != null && x != Anim.transform; x = x.parent)
            {
                Quaternion q = x.localRotation;
                Vector3 p = x.localPosition, s = x.localScale;
                if (skeleton != null) foreach (var b in skeleton) if (b.name == x.name) { q = b.rotation; p = b.position; s = b.scale; break; }
                at = p + q * Vector3.Scale(s, at);
                rot = q * rot;
            }
        }

        Hand MakeHand(bool right, SkeletonBone[] skeleton)
        {
            Transform B(HumanBodyBones b) => Anim.GetBoneTransform(b);
            var hand = B(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            var lower = B(right ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
            var index = B(right ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
            var middle = B(right ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
            var little = B(right ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal);
            Vector3 f, palm;
            if (middle != null && index != null && little != null)
            {
                f = middle.position - hand.position;
                Vector3 t = index.position - little.position;
                palm = right ? Vector3.Cross(f, t) : Vector3.Cross(t, f);
            }
            else
            {
                f = (hand.position - lower.position).normalized * .09f * Scale;
                palm = right ? -Root.right : Root.right;
            }
            if (f.sqrMagnitude < 1e-8f || palm.sqrMagnitude < 1e-10f) return null;
            Quaternion inv = Quaternion.Inverse(hand.rotation);
            var h = new Hand { F = (inv * f).normalized, D = (inv * -palm).normalized, Length = f.magnitude, Joints = new Transform[15], Rest = new Quaternion[15], Axis = new Vector3[15], Max = new float[15] };
            HumanBodyBones start = right ? HumanBodyBones.RightThumbProximal : HumanBodyBones.LeftThumbProximal;
            for (int finger = 0; finger < 5; finger++)
            {
                Transform a = B(start + finger * 3), b = B(start + finger * 3 + 1), c = B(start + finger * 3 + 2);
                if (a == null || b == null || c == null) continue;
                for (int j = 0; j < 3; j++)
                {
                    Transform t = j == 0 ? a : j == 1 ? b : c;
                    Vector3 along = j == 0 ? b.position - a.position : j == 1 ? c.position - b.position : c.position - b.position;
                    Vector3 axis = Vector3.Cross(along, palm);
                    int i = finger * 3 + j;
                    h.Joints[i] = t;
                    h.Axis[i] = axis.sqrMagnitude > 1e-12f ? (Quaternion.Inverse(t.rotation) * axis).normalized : Vector3.right;
                    h.Rest[i] = LocalRest(t, skeleton);
                    h.Max[i] = finger == 0 ? ThumbMax[j] : FingerMax[j];
                }
            }
            return h;
        }
    }
}
