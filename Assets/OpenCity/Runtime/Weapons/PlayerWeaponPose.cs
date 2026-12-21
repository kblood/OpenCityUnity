using System;
using GameSystems.Weapons;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Weapons
{
    /// <summary>
    /// Lane weapon-hold (BACKLOG 7): how the player holds the gun, from the GameSystems weapon-pose data (com.gamesystems.weapons
    /// WeaponPose.cs, the browser's weapon-pose extension). Each frame after the Animator and FootIK:
    ///  - the torso: the class's stance (carry, aim, reload) leans and twists the spine (shares 0.3/0.3/0.4 over spine, chest and
    ///    upper chest) and takes its share of the aim's yaw and pitch, so the chest turns to the crosshair; the head looks at it
    ///    (tiers with Look), else it only takes the twist back;
    ///  - the gun: placed by the stance in the torso frame. Pistol: carried low in the right hand (the run stance, one-handed),
    ///    aimed two-handed with the rear sight on the eye line (ads). Shotgun and rifle: the stock in the shoulder pocket, low
    ///    ready across the body when carried (carry), along the line to the crosshair aimed (hip), the left hand on the fore grip
    ///    all the time. Drawn from and put back to its mount (pistol hip-right, long guns the back) over the class's draw time;
    ///    put away when the player leaves his feet (a car or a bike), shown again when he is back on them;
    ///  - the hands: each wrist placed and turned by the class's hand frame on its socket (grip_primary, grip_support; LimbIK
    ///    with the elbow toward the class pole), the gun then follows the hand that actually got there; finger curls on tiers
    ///    with Fingers (HIGH, MEDIUM); the support hand follows the reload keys during a reload;
    ///  - recoil: the damped spring (PoseRecoil) turns the gun about the grip (pistol) or the stock (long) and pushes it back
    ///    along the bore; on tiers with RecoilBody some of it goes into the chest.
    /// Positions scale with the rig (eye height against the browser's 1.553 m). MINIMAL skips fingers, the look and the body
    /// recoil (a few quaternion products a frame remain).
    /// </summary>
    public sealed partial class PlayerWeapons
    {
        /// <summary>Draw and stow times against the class's (the browser's are a little slow for a third-person game).</summary>
        public const float DrawScale = 0.7f, StowScale = 0.6f;
        /// <summary>How quickly the gun goes away when the player leaves his feet (s), and the reload stance's blend (s).</summary>
        public const float LeaveFootStowSeconds = 0.3f, ReloadBlendSeconds = 0.15f;
        /// <summary>Draw: the hand reaches the mount by this share, the support hand joins after this share; the pull out of the mount (m).</summary>
        const float HandReach = 0.32f, SupportJoins = 0.72f, Pull = 0.12f;
        static readonly float[] SpineShares = { 0.3f, 0.3f, 0.4f };
        static readonly float[] FingerMax = { 80f, 95f, 70f }, ThumbMax = { 35f, 40f, 50f };

        sealed class FingerChain
        {
            public Transform[] Joints;
            public Quaternion[] Rest;
            public Vector3[] Axis;
            public float[] Max;
        }

        /// <summary>A hand: its bone and, in the bone's frame, F (wrist to middle knuckle) and D (back of the hand), the browser's hand frame.</summary>
        sealed class HandRig
        {
            public Transform Hand;
            public Vector3 F, D;
            public float Length;
            public FingerChain[] Fingers;

            /// <summary>Where the hand holds a socket of <paramref name="frame"/> now.</summary>
            public Vector3 Socket(HandFrame frame, float k) =>
                Hand.position + Hand.rotation * F * ((float)frame.Along * Length) - Hand.rotation * D * ((float)frame.Depth * k);

            /// <summary>The wrist position and the hand rotation that hold <paramref name="socket"/> with the frame's F and D at fw and dw (world).</summary>
            public void Target(Vector3 socket, Vector3 fw, Vector3 dw, HandFrame frame, float k, out Vector3 wrist, out Quaternion rot)
            {
                rot = Quaternion.LookRotation(fw, dw) * Quaternion.Inverse(Quaternion.LookRotation(F, D));
                wrist = socket - (rot * F) * ((float)frame.Along * Length) + (rot * D) * ((float)frame.Depth * k);
            }
        }

        Transform[] spine = Array.Empty<Transform>();
        float[] spineShare = Array.Empty<float>();
        Transform hips, chestTop, neck, head, leftUpper, leftClavicle;
        float leftArmLength = 0.55f;
        /// <summary>The browser's reach assist: how far the left clavicle may turn toward a fore grip out of reach (rad), and how
        /// far the long gun may then come back toward the body along the bore (m, neutral body).</summary>
        const float ReachAssist = 0.4f, MaxPullBack = 0.16f;
        Vector3 headForwardLocal = Vector3.forward;
        HandRig rightRig, leftRig;
        float bodyScale = 1f, rightArmLength = 0.55f;
        string poseId;
        float drawU, reloadW, adsW;
        /// <summary>
        /// A long gun aimed with the aim button (not the hip-fire raise) comes up from the hip stance to the shoulder stance (ads: the
        /// stock higher in the pocket, the bore on the line to the crosshair, the cheek on the stock) over this long (s).
        /// </summary>
        public const float AdsBlendSeconds = 0.18f;
        /// <summary>How far a long gun is shouldered now (0 hip, 1 ads).</summary>
        public float Shouldered => adsW;
        readonly PoseStance longAim = new PoseStance { Place = StancePlace.Stock };

        /// <summary>The long gun's aimed stance: hip to ads by the aim button, eased.</summary>
        PoseStance LongAim(PoseClass cls, float dt)
        {
            adsW = Mathf.MoveTowards(adsW, AimHeld ? 1f : 0f, dt / AdsBlendSeconds);
            float t = Smooth(adsW);
            PoseStance a = cls.Hip, b = cls.Ads;
            double L(double x, double y) => x + (y - x) * t;
            var s = longAim;
            s.Place = b.Place;
            s.Eye = L(a.Eye, b.Eye); s.Drop = L(a.Drop, b.Drop); s.Pitch = L(a.Pitch, b.Pitch); s.Yaw = L(a.Yaw, b.Yaw); s.Roll = L(a.Roll, b.Roll);
            s.Twist = L(a.Twist, b.Twist); s.Lean = L(a.Lean, b.Lean); s.YawShare = L(a.YawShare, b.YawShare); s.PitchShare = L(a.PitchShare, b.PitchShare);
            s.HeadPitch = L(a.HeadPitch, b.HeadPitch); s.HeadRoll = L(a.HeadRoll, b.HeadRoll); s.Shrug = L(a.Shrug, b.Shrug);
            s.Protract = L(a.Protract, b.Protract); s.Look = L(a.Look, b.Look);
            s.At = a.At;
            s.OneHand = false;
            return s;
        }
        bool lateOnFoot;
        int tierLevel = -1;
        readonly double[] curlMix = new double[5];

        /// <summary>The pose's quality tier features (from the quality level).</summary>
        public PoseTier Tier { get; private set; } = PoseTier.High;
        /// <summary>0 at the mount, 1 in the hands (drawing up, putting away down).</summary>
        public float DrawProgress => drawU;
        /// <summary>The shown gun's sockets this frame (world), and where the left hand's palm holds now.</summary>
        public Vector3 MuzzleWorld { get; private set; }
        public Vector3 GripWorld { get; private set; }
        public Vector3 SupportWorld { get; private set; }
        public Vector3 LeftPalm { get; private set; }
        public Vector3 RightPalm { get; private set; }
        /// <summary>How far the long gun came back along the bore so the left hand reaches the fore grip this frame (m).</summary>
        public float ReachPull { get; private set; }
        /// <summary>How much the left hand holds the support socket this frame (0..1).</summary>
        public float SupportWeight { get; private set; }

        static Vector3 C(WeaponPoint p) => WeaponCatalog.ToUnity(p); // character and weapon frames: +X is the other side in Unity
        static float Smooth(float t) => (float)PoseMath.Smooth01(t);

        void InitPose()
        {
            if (anim == null || !anim.isHuman) return;
            hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            var chain = new[] { anim.GetBoneTransform(HumanBodyBones.Spine), anim.GetBoneTransform(HumanBodyBones.Chest), anim.GetBoneTransform(HumanBodyBones.UpperChest) };
            int n = 0;
            float total = 0f;
            for (int i = 0; i < chain.Length; i++) if (chain[i] != null) { n++; total += SpineShares[i]; }
            spine = new Transform[n];
            spineShare = new float[n];
            for (int i = 0, j = 0; i < chain.Length; i++)
            {
                if (chain[i] == null) continue;
                spine[j] = chain[i];
                spineShare[j++] = SpineShares[i] / total;
                chestTop = chain[i];
            }
            neck = anim.GetBoneTransform(HumanBodyBones.Neck);
            head = anim.GetBoneTransform(HumanBodyBones.Head);
            leftUpper = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            leftClavicle = anim.GetBoneTransform(HumanBodyBones.LeftShoulder);
            var leftElbow = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            var leftWrist = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            if (leftUpper != null && leftElbow != null && leftWrist != null)
                leftArmLength = Vector3.Distance(leftUpper.position, leftElbow.position) + Vector3.Distance(leftElbow.position, leftWrist.position);
            Transform root = motor != null ? motor.transform : transform;
            if (head != null)
            {
                headForwardLocal = Quaternion.Inverse(head.rotation) * root.forward;
                bodyScale = Mathf.Clamp((head.position.y - root.position.y + 0.06f) / (float)PoseClass.NeutralEye, 0.75f, 1.3f);
            }
            if (rightUpper != null && rightLower != null && rightHand != null)
                rightArmLength = Vector3.Distance(rightUpper.position, rightLower.position) + Vector3.Distance(rightLower.position, rightHand.position);
            SkeletonBone[] skeleton = null;
            try { skeleton = anim.avatar != null ? anim.avatar.humanDescription.skeleton : null; } catch (Exception) { }
            rightRig = Rig(true, root, skeleton);
            leftRig = Rig(false, root, skeleton);
        }

        HandRig Rig(bool right, Transform root, SkeletonBone[] skeleton)
        {
            Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);
            var hand = B(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            var lower = B(right ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
            if (hand == null || lower == null) return null;
            var index = B(right ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
            var middle = B(right ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal);
            var little = B(right ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal);
            Vector3 f, palm;
            if (middle != null && index != null && little != null)
            {
                f = middle.position - hand.position;
                Vector3 t = index.position - little.position; // toward the thumb
                palm = right ? Vector3.Cross(f, t) : Vector3.Cross(t, f);
            }
            else
            {
                f = (hand.position - lower.position).normalized * 0.09f * bodyScale;
                palm = right ? -root.right : root.right; // hanging at the sides, the palms face the thighs
            }
            if (f.sqrMagnitude < 1e-8f || palm.sqrMagnitude < 1e-10f) return null;
            Quaternion inv = Quaternion.Inverse(hand.rotation);
            var rig = new HandRig { Hand = hand, F = (inv * f).normalized, D = (inv * -palm).normalized, Length = f.magnitude, Fingers = new FingerChain[5] };
            HumanBodyBones first = right ? HumanBodyBones.RightThumbProximal : HumanBodyBones.LeftThumbProximal;
            for (int finger = 0; finger < 5; finger++)
            {
                var joints = new Transform[3];
                bool ok = true;
                for (int j = 0; j < 3; j++) { joints[j] = B(first + finger * 3 + j); ok &= joints[j] != null; }
                if (!ok) continue;
                var c = new FingerChain { Joints = joints, Rest = new Quaternion[3], Axis = new Vector3[3], Max = finger == 0 ? ThumbMax : FingerMax };
                for (int j = 0; j < 3; j++)
                {
                    Vector3 along = j < 2 ? joints[j + 1].position - joints[j].position : joints[j].position - joints[j - 1].position;
                    Vector3 axis = Vector3.Cross(along, palm); // turning along toward the palm
                    c.Axis[j] = axis.sqrMagnitude > 1e-12f ? (Quaternion.Inverse(joints[j].rotation) * axis).normalized : Vector3.right;
                    c.Rest[j] = RestOf(joints[j], skeleton);
                }
                rig.Fingers[finger] = c;
            }
            return rig;
        }

        static Quaternion RestOf(Transform t, SkeletonBone[] skeleton)
        {
            if (skeleton != null)
                foreach (var b in skeleton) if (b.name == t.name) return b.rotation;
            return t.localRotation;
        }

        void UpdateTier()
        {
            int q = QualitySettings.GetQualityLevel();
            if (q == tierLevel) return;
            tierLevel = q;
            var names = QualitySettings.names;
            Tier = PoseTier.For(q >= 0 && q < names.Length ? names[q] : null);
        }

        void LateUpdate()
        {
            if (Slots == null) return;
            float dt = Time.deltaTime;
            var info = Current;
            bool body = motor != null && motor.enabled && rightHand != null && rightLower != null;
            string want = body && lateOnFoot && info != null ? info.Id : null;
            if (!body) { poseId = null; drawU = 0f; }
            else if (want != null && want != poseId)
            {
                poseId = want; // a new weapon: out of its mount (the old one is simply swapped, GTA style)
                drawU = 0f;
                rightArm?.Reset();
                leftArm?.Reset();
            }
            else if (poseId != null)
            {
                var cls = PoseClass.For(Manifest.Get(poseId));
                if (want == null)
                {
                    float stow = lateOnFoot ? (float)cls.Stow * StowScale : LeaveFootStowSeconds;
                    drawU -= dt / Mathf.Max(0.05f, stow);
                    if (drawU <= 0f) { poseId = null; drawU = 0f; }
                }
                else drawU = Mathf.Min(1f, drawU + dt / Mathf.Max(0.05f, (float)cls.Draw * DrawScale));
            }
            Held h = poseId != null ? Get(Manifest.Get(poseId)) : null;
            if (h == null) poseId = null;
            foreach (var kv in held) if (kv.Value != null && kv.Value.Root.activeSelf != (kv.Value == h)) kv.Value.Root.SetActive(kv.Value == h);
            Shown = h != null;
            if (h != null) Pose(h, dt);
            else SupportWeight = 0f;
            PosePhone(h == null && body && lateOnFoot, dt); // lane phone: PlayerWeapons.Phone.cs
            // the trigger after the pose, so the flash and the tracers leave the muzzle where it is drawn this frame
            UpdateFiring(lateOnFoot, dt);
        }

        void Pose(Held h, float dt)
        {
            UpdateTier();
            ReachPull = 0f;
            var cls = h.Cls;
            float k = bodyScale;
            float w = (float)Aim.Weight;
            Transform root = motor.transform;
            Vector3 bodyFwd = Vector3.ProjectOnPlane(root.forward, Vector3.up);
            bodyFwd = bodyFwd.sqrMagnitude > 1e-6f ? bodyFwd.normalized : Vector3.forward;
            Quaternion bodyRot = Quaternion.LookRotation(bodyFwd, Vector3.up);
            Vector3 bodyRight = bodyRot * Vector3.right;

            if (w > 0f && follow != null)
            {
                Transform eye = follow.transform;
                // from the player's place on the eye ray on, as PlayerFiring: a street trunk between the camera and the player is not aimed at
                float skip = Mathf.Max(0f, Vector3.Dot(root.position + Vector3.up * 1.4f - eye.position, eye.forward));
                Vector3 aimFrom = eye.position + eye.forward * skip;
                AimPoint = Physics.Raycast(aimFrom, eye.forward, out var hit, AimReach, ~(1 << 2), QueryTriggerInteraction.Ignore)
                    ? hit.point : aimFrom + eye.forward * AimReach;
            }
            var a = Ammo(h.Info.Id);
            bool reloading = a != null && a.Reloading && lateOnFoot && h.Info == Current;
            reloadW = Mathf.MoveTowards(reloadW, reloading ? 1f : 0f, dt / ReloadBlendSeconds);
            float u = drawU;
            float handW = Smooth(u / HandReach);
            float travel = Smooth((u - HandReach) / (1f - HandReach));
            float supportDraw = Smooth((u - SupportJoins) / (1f - SupportJoins));
            PoseStance carry = cls.Long ? cls.Carry : cls.Run, aimed = cls.Long && cls.Ads != null && cls.Ads.Place == StancePlace.Stock && cls.Hip.Place == StancePlace.Stock
                ? LongAim(cls, dt) : cls.Long ? cls.Hip : cls.Ads, reload = cls.ReloadSpace;
            float rw = reloadW;
            float M(double c, double ai, double r) => (float)((c + (ai - c) * w) * (1f - rw) + r * rw);

            // the torso: twist and lean of the stance and its share of the aim
            h.Spring.Update(dt);
            float aimYaw = 0f, aimPitch = 0f;
            Vector3 from = chestTop != null ? chestTop.position : root.position + Vector3.up * 1.4f * k;
            if (w > 0f)
            {
                Vector3 d = AimPoint - from;
                Vector3 flat = Vector3.ProjectOnPlane(d, Vector3.up);
                if (flat.sqrMagnitude > 1e-6f) aimYaw = -Vector3.SignedAngle(bodyFwd, flat, Vector3.up) * Mathf.Deg2Rad; // + left
                aimPitch = Mathf.Atan2(d.y, flat.magnitude);
            }
            float twist = M(carry.Twist, aimed.Twist, reload.Twist);
            float yaw = (Mathf.Clamp(aimYaw * M(carry.YawShare, aimed.YawShare, 0), -1.1f, 1.1f) + twist) * travel;
            float pitch = (M(carry.Lean, aimed.Lean, reload.Lean) - aimPitch * M(carry.PitchShare, aimed.PitchShare, 0)) * travel;
            if (Tier.RecoilBody) pitch -= (float)(h.Spring.Pitch * cls.Recoil.Body);
            pitch = Mathf.Clamp(pitch, -1.25f, 1.25f);
            for (int i = 0; i < spine.Length; i++)
                spine[i].rotation = Quaternion.AngleAxis(-yaw * Mathf.Rad2Deg * spineShare[i], Vector3.up)
                    * Quaternion.AngleAxis(pitch * Mathf.Rad2Deg * spineShare[i], bodyRight) * spine[i].rotation;
            if (head != null) head.rotation = Quaternion.AngleAxis(twist * travel * Mathf.Rad2Deg, Vector3.up) * head.rotation; // the face stays on the target

            Quaternion torso = bodyRot;
            if (rightUpper != null && leftUpper != null && neck != null && spine.Length > 0)
            {
                Vector3 across = rightUpper.position - leftUpper.position, up = neck.position - spine[0].position;
                Vector3 fwd = Vector3.Cross(across, up);
                if (fwd.sqrMagnitude > 1e-8f && up.sqrMagnitude > 1e-8f) torso = Quaternion.LookRotation(fwd, up);
            }

            // the gun: the carry stance, the aim stance by the aim weight, the reload stance while reloading
            StancePose(h, carry, false, torso, k, out Vector3 pos, out Quaternion rot);
            if (w > 0f)
            {
                StancePose(h, aimed, true, torso, k, out var ap, out var ar);
                pos = Vector3.Lerp(pos, ap, w);
                rot = Quaternion.Slerp(rot, ar, w);
            }
            if (rw > 0f)
            {
                StancePose(h, reload, false, torso, k, out var rp, out var rr);
                pos = Vector3.Lerp(pos, rp, rw);
                rot = Quaternion.Slerp(rot, rr, rw);
            }
            // recoil about the grip (pistol) or the stock (long), then back along the bore
            if (h.Spring.Pitch != 0 || h.Spring.Back != 0 || h.Spring.Yaw != 0)
            {
                Vector3 pivot = pos + rot * (cls.Long ? h.Stock : h.Grip);
                Vector3 bore = rot * Vector3.back, gunUp = rot * Vector3.up, gunRight = Vector3.Cross(gunUp, bore);
                Quaternion kick = Quaternion.AngleAxis(-(float)h.Spring.Yaw * Mathf.Rad2Deg, gunUp)
                    * Quaternion.AngleAxis(-(float)h.Spring.Pitch * Mathf.Rad2Deg, gunRight);
                rot = kick * rot;
                pos = pivot + kick * (pos - pivot) - bore * (float)h.Spring.Back;
            }
            // drawn from (and put back to) the mount
            if (travel < 1f)
            {
                MountPose(h, bodyRot, torso, k, out var mp, out var mr);
                Vector3 pull = mr * Vector3.forward * (Pull * k * Mathf.Sin(travel * Mathf.PI));
                pos = Vector3.Lerp(mp, pos, travel) + pull;
                rot = Quaternion.Slerp(mr, rot, travel);
            }

            // a long gun's fore grip out of the left arm's reach: the clavicle reaches forward, then the gun comes back along the bore
            if (cls.Long && h.HasSupport && leftRig != null && leftUpper != null && supportDraw > 0f)
                PullIntoReach(h, ref pos, rot, k, supportDraw);

            // the right hand on the grip, the gun follows where it got to
            Vector3 grip = pos + rot * h.Grip;
            if (rightRig != null && rightArm != null)
            {
                rightRig.Target(grip, rot * h.PF, rot * h.PD, cls.Primary, k, out var wrist, out var handRot);
                Vector3 pole = (rightUpper.position + wrist) * 0.5f + torso * (C(cls.PoleRight) * 0.4f);
                rightArm.Solve(wrist, handW, pole, handRot);
                if (handW >= 1f)
                {
                    Vector3 got = rightRig.Socket(cls.Primary, k);
                    pos += got - grip;
                    grip = got;
                }
                RightPalm = rightRig.Socket(cls.Primary, k);
            }
            else RightPalm = rightHand.position;

            // the left hand: the fore grip (long guns), round the grip hand (a pistol aimed), the reload keys
            float support = h.HasSupport ? supportDraw * (cls.Long ? 1f : w) : 0f;
            float leftW = Mathf.Max(support * (1f - rw), rw * supportDraw);
            Vector3 supportAt = pos + rot * h.Support;
            HandFrame leftFrame = cls.Support;
            double[] leftCurl = cls.SupportCurl;
            if (leftRig != null && leftArm != null && leftW > 0f)
            {
                leftRig.Target(supportAt, rot * h.SF, rot * h.SD, cls.Support, k, out var wrist, out var handRot);
                if (rw > 0f && a != null && a.Reloading)
                {
                    double left = a.ReloadAt - Clock, length = Math.Max(1e-3, a.Stats.Reload);
                    double ru = Math.Max(0, Math.Min(1, 1 - left / length));
                    ReloadKey.Between(cls.ReloadKeys(a.Stats.ReloadPerRound), ru, out var k0, out var k1, out double s);
                    KeyTarget(h, k0, pos, rot, bodyRot, k, out var w0, out var r0, out var f0);
                    KeyTarget(h, k1, pos, rot, bodyRot, k, out var w1, out var r1, out var f1);
                    Vector3 kw = Vector3.Lerp(w0, w1, (float)s);
                    Quaternion kr = Quaternion.Slerp(r0, r1, (float)s);
                    wrist = Vector3.Lerp(wrist, kw, rw);
                    handRot = Quaternion.Slerp(handRot, kr, rw);
                    leftFrame = s < 0.5 ? f0 : f1;
                    leftCurl = FingerCurls.Named(s < 0.5 ? k0.Curl : k1.Curl);
                }
                Vector3 pole = (leftUpper != null ? (leftUpper.position + wrist) * 0.5f : wrist) + torso * (C(cls.PoleLeft) * 0.4f);
                leftArm.Solve(wrist, leftW, pole, handRot);
                LeftPalm = leftRig.Socket(leftFrame, k);
            }
            else LeftPalm = leftRig != null ? leftRig.Socket(cls.Support, k) : supportAt;
            SupportWeight = leftW * (1f - rw);

            if (Tier.Fingers)
            {
                if (rightRig != null && handW > 0f)
                {
                    bool firing = TriggerHeld || Clock - lastShotAt < 0.15;
                    Mix(FingerCurls.Firing, FingerCurls.Trigger, firing && w > 0.5f ? 1f : 0f);
                    Curl(rightRig, curlMix, handW);
                }
                if (leftRig != null && leftW > 0f) Curl(leftRig, leftCurl, leftW);
            }
            if (Tier.Look && head != null && w > 0f)
            {
                float look = M(carry.Look, aimed.Look, 0) * travel;
                Vector3 want = AimPoint - head.position;
                if (look > 0f && want.sqrMagnitude > 1e-4f)
                {
                    Vector3 now = head.rotation * headForwardLocal;
                    Quaternion turn = Quaternion.FromToRotation(now, want.normalized);
                    turn.ToAngleAxis(out float deg, out Vector3 axis);
                    if (deg > 180f) deg -= 360f;
                    deg = Mathf.Clamp(deg, -60f, 60f) * look;
                    if (!float.IsNaN(axis.x)) head.rotation = Quaternion.AngleAxis(deg, axis) * head.rotation;
                }
            }

            // a shouldered long gun: the cheek down on the stock (the head pitched and rolled toward it)
            if (cls.Long && head != null && w > 0f && (aimed.HeadPitch != 0 || aimed.HeadRoll != 0))
            {
                float hw = w * travel * (1f - rw);
                head.rotation = Quaternion.AngleAxis((float)aimed.HeadPitch * hw * Mathf.Rad2Deg, bodyRight)
                    * Quaternion.AngleAxis(-(float)aimed.HeadRoll * hw * Mathf.Rad2Deg, bodyFwd) * head.rotation;
            }

            h.Root.transform.SetPositionAndRotation(pos, rot);
            GripWorld = grip;
            SupportWorld = supportAt;
            MuzzleWorld = pos + rot * h.Muzzle;
        }

        /// <summary>How far the support hand's wrist target is beyond the left arm's reach (m; 0 within it).</summary>
        float SupportDeficit(Held h, Vector3 pos, Quaternion rot, float k)
        {
            leftRig.Target(pos + rot * h.Support, rot * h.SF, rot * h.SD, h.Cls.Support, k, out var wrist, out _);
            return Vector3.Distance(leftUpper.position, wrist) - leftArmLength * 0.97f;
        }

        void PullIntoReach(Held h, ref Vector3 pos, Quaternion rot, float k, float weight)
        {
            float deficit = SupportDeficit(h, pos, rot, k);
            if (deficit <= 0f) { ReachPull = 0f; return; }
            if (leftClavicle != null)
            {
                Vector3 c = leftClavicle.position, joint = leftUpper.position;
                leftRig.Target(pos + rot * h.Support, rot * h.SF, rot * h.SD, h.Cls.Support, k, out var wrist, out _);
                float clav = Vector3.Distance(c, joint);
                Vector3 axis = Vector3.Cross(joint - c, wrist - c);
                if (clav > 1e-3f && axis.sqrMagnitude > 1e-10f)
                {
                    float turn = Mathf.Min(ReachAssist, deficit / clav) * weight;
                    leftClavicle.rotation = Quaternion.AngleAxis(turn * Mathf.Rad2Deg, axis.normalized) * leftClavicle.rotation;
                    deficit = SupportDeficit(h, pos, rot, k);
                }
            }
            float pulled = 0f;
            Vector3 bore = rot * Vector3.back;
            for (int i = 0; i < 3 && deficit > 0f && pulled < MaxPullBack * k; i++)
            {
                float step = Mathf.Min(deficit * 1.15f, MaxPullBack * k - pulled);
                pos -= bore * (step * weight);
                pulled += step;
                deficit = SupportDeficit(h, pos, rot, k);
            }
            ReachPull = pulled * weight;
        }

        /// <summary>The gun's pose of one stance (aimed: the bore on the line to <see cref="AimPoint"/>).</summary>
        void StancePose(Held h, PoseStance st, bool aimed, Quaternion torso, float k, out Vector3 pos, out Quaternion rot)
        {
            var cls = h.Cls;
            Vector3 up = torso * Vector3.up, fwd = torso * Vector3.forward;
            rot = Fixed(torso, (float)st.Pitch, (float)st.Yaw, (float)st.Roll);
            switch (st.Place)
            {
                case StancePlace.Stock when cls.Long && rightUpper != null:
                {
                    Vector3 pocket = rightUpper.position + torso * (C(cls.Pocket) * k) - up * ((float)st.Drop * k);
                    if (aimed)
                    {
                        Vector3 d = AimPoint - pocket;
                        bool far = d.sqrMagnitude > 2.25f;
                        d = d.sqrMagnitude > 1e-6f ? d.normalized : fwd;
                        for (int i = 0; i < 2 && far; i++)
                        {
                            Vector3 muzzle = pocket + Aimed(d) * (h.Muzzle - h.Stock);
                            Vector3 next = AimPoint - muzzle;
                            if (Vector3.Dot(next, d) > 0.1f) d = next.normalized;
                        }
                        rot = Aimed(d);
                    }
                    pos = pocket - rot * h.Stock;
                    return;
                }
                case StancePlace.Sight when head != null:
                {
                    Vector3 eye = head.position + up * (0.07f * k) + fwd * (0.1f * k);
                    if (aimed)
                    {
                        Vector3 d = AimPoint - eye;
                        rot = Aimed(d.sqrMagnitude > 1e-6f ? d.normalized : fwd);
                    }
                    Vector3 bore = rot * Vector3.back;
                    pos = eye + bore * ((float)st.Eye * k) - rot * h.SightRear;
                    // shortened to what the arm reaches
                    for (int i = 0; i < 2 && rightUpper != null; i++)
                    {
                        float over = Vector3.Distance(pos + rot * h.Grip, rightUpper.position) - rightArmLength * 0.96f;
                        if (over <= 0f) break;
                        pos -= bore * over;
                    }
                    return;
                }
                case StancePlace.Hand when rightRig != null:
                {
                    if (aimed) rot = Aimed(AimDirFrom(rightHand.position, fwd));
                    rightRig.Target(Vector3.zero, rot * h.PF, rot * h.PD, cls.Primary, k, out var wristFromSocket, out _);
                    Vector3 socket = rightHand.position - wristFromSocket; // the wrist stays where the animation has it
                    pos = socket - rot * h.Grip;
                    return;
                }
                default:
                {
                    Vector3 at = (chestTop != null ? chestTop.position : motor.transform.position + Vector3.up * 1.35f * k) + torso * (C(st.At) * k);
                    if (aimed) rot = Aimed(AimDirFrom(at, fwd));
                    pos = at - rot * h.Grip;
                    return;
                }
            }
        }

        Vector3 AimDirFrom(Vector3 at, Vector3 fallback)
        {
            Vector3 d = AimPoint - at;
            return d.sqrMagnitude > 1e-6f ? d.normalized : fallback;
        }

        /// <summary>The weapon on its mount (hip holster or back sling).</summary>
        void MountPose(Held h, Quaternion body, Quaternion torso, float k, out Vector3 pos, out Quaternion rot)
        {
            var m = PoseMount.Named(h.Info.Holster ?? h.Cls.Holster);
            bool onHips = m.Bone == "hips" || chestTop == null;
            Transform bone = onHips ? (hips != null ? hips : motor.transform) : chestTop;
            Quaternion frame = onHips ? body : torso;
            Vector3 at = bone.position + frame * (C(m.At) * k);
            Vector3 f = frame * C(m.Forward), u = frame * C(m.Up);
            rot = Quaternion.LookRotation(-f.normalized, u.normalized);
            pos = at - rot * h.Holster;
        }

        /// <summary>The wrist and hand of one reload key of the support hand.</summary>
        void KeyTarget(Held h, ReloadKey key, Vector3 pos, Quaternion rot, Quaternion body, float k, out Vector3 wrist, out Quaternion handRot, out HandFrame frame)
        {
            frame = key.Hand ?? h.Cls.Support;
            Vector3 socket;
            Quaternion space = rot;
            switch (key.Space)
            {
                case "weapon": socket = pos + rot * C(key.At); break;
                case "mag": socket = pos + rot * (h.MagWell + C(new WeaponPoint(key.At.X, key.At.Y, 0)) + Vector3.up * (float)key.At.Z); break;
                case "mechanism": socket = pos + rot * (h.Mechanism + C(key.At)); break;
                case "hips":
                    socket = (hips != null ? hips.position : motor.transform.position + Vector3.up * k) + body * (C(key.At) * k);
                    space = body;
                    break;
                default: socket = pos + rot * h.Support; break;
            }
            Vector3 fw = key.Hand != null ? space * C(key.Hand.F) : rot * h.SF;
            Vector3 dw = key.Hand != null ? space * C(key.Hand.D) : rot * h.SD;
            leftRig.Target(socket, fw, dw, frame, k, out wrist, out handRot);
        }

        /// <summary>A gun's rotation from the torso: muzzle down by pitch, left by yaw, top to the right by roll (radians).</summary>
        static Quaternion Fixed(Quaternion torso, float pitch, float yaw, float roll)
        {
            Vector3 up = torso * Vector3.up;
            Vector3 d = Quaternion.AngleAxis(-yaw * Mathf.Rad2Deg, up) * (torso * Vector3.forward);
            Vector3 right = Vector3.Cross(up, d).normalized;
            d = Quaternion.AngleAxis(pitch * Mathf.Rad2Deg, right) * d;
            Vector3 u = Quaternion.AngleAxis(-roll * Mathf.Rad2Deg, d) * Vector3.Cross(d, right);
            return Quaternion.LookRotation(-d, u); // the muzzle is the model's -Z
        }

        static Quaternion Aimed(Vector3 d)
        {
            Vector3 u = Vector3.ProjectOnPlane(Vector3.up, d);
            return Quaternion.LookRotation(-d, u.sqrMagnitude > 1e-6f ? u.normalized : Vector3.up);
        }

        void Mix(double[] a, double[] b, float t)
        {
            for (int i = 0; i < 5; i++) curlMix[i] = a[i] + (b[i] - a[i]) * t;
        }

        static void Curl(HandRig rig, double[] curl, float weight)
        {
            for (int f = 0; f < 5; f++)
            {
                var c = rig.Fingers[f];
                if (c == null) continue;
                for (int j = 0; j < 3; j++)
                {
                    Quaternion target = c.Rest[j] * Quaternion.AngleAxis((float)curl[f] * c.Max[j], c.Axis[j]);
                    c.Joints[j].localRotation = Quaternion.Slerp(c.Joints[j].localRotation, target, weight);
                }
            }
        }
    }
}
