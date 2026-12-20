using System.Collections.Generic;
using OpenCity.Player;
using System;
using UnityEngine;

namespace OpenCity.Combat
{
    /// <summary>
    /// The player at zero health (lane ragdoll-death, "når de dør skal de have ragdoll effekt"), on the player's GameObject:
    /// <list type="bullet">
    /// <item>On foot: <see cref="Fall"/> makes his rig a <see cref="Ragdoll"/> on every tier (one body, outside the people's cap): the
    /// motor stops (the gun goes with it), the foot IK lets go and he collapses from the pose he was in, onto the street or against a
    /// car or a wall (continuous contacts, so no limb sinks into them). His own capsule is left out of the limbs' contacts.</item>
    /// <item>Seated in a car: <see cref="Slump"/>, the torso and head sag forward and to the side over a moment on top of whatever
    /// poses him there (the seat's take), so he stays in his seat.</item>
    /// <item>On a bike (lane polish-3): <see cref="Throw"/>, a ragdoll from the pose he sat in, leaving the seat with the bike's speed;
    /// the follow camera keeps to his hips.</item>
    /// <item><see cref="Restore"/> (the screen black, before the hospital): the physics gone at once, the animated rig, the motor and
    /// the feet back as they were (thrown off a bike: on his own feet).</item>
    /// </list>
    /// After the Animator, the car entry's take (-50), the weapons (0) and the feet in LateUpdate.
    /// </summary>
    [DefaultExecutionOrder(470)]
    public sealed class PlayerDeathPose : MonoBehaviour
    {
        public enum Kind { None, Ragdoll, Slump }

        /// <summary>How long the slump takes (s) and how far each bone bends forward (degrees, spine to head) and the head rolls.</summary>
        public const float SlumpSeconds = 0.9f, HeadRoll = 16f;
        static readonly (HumanBodyBones bone, float pitch)[] SlumpBones =
        {
            (HumanBodyBones.Spine, 14f), (HumanBodyBones.Chest, 12f), (HumanBodyBones.UpperChest, 6f), (HumanBodyBones.Neck, 14f), (HumanBodyBones.Head, 26f),
        };
        /// <summary>Hips this far over the ground (m) count as down (<see cref="Collapsed"/> 1).</summary>
        public const float LyingHips = 0.42f;

        public Kind Mode { get; private set; }
        public Ragdoll Ragdoll { get; private set; }
        /// <summary>Times he went limp on foot, slumped in a seat, and was stood up again.</summary>
        public int Falls { get; private set; }
        public int Slumps { get; private set; }
        public int Restores { get; private set; }
        /// <summary>Times he was thrown off a bike limp (<see cref="Throw"/>).</summary>
        public int Throws { get; private set; }
        /// <summary>Why the last <see cref="Fall"/> made no ragdoll ("" when it did).</summary>
        public string Problem { get; private set; } = "";

        PlayerMotor motor;
        Animator anim;
        FootIK feet;
        bool feetWas, motorWas;
        float started = -1f, standHips, ground;
        Vector3 slumpRight, slumpForward;
        readonly List<Collider> own = new List<Collider>();
        readonly List<(Transform bone, float pitch, Quaternion baseLocal, Quaternion written)> slump = new List<(Transform, float, Quaternion, Quaternion)>();
        // thrown off a bike: the limbs kept out of the bike's boxes until clear of them, and the camera that follows his hips
        bool thrown;
        readonly List<(Collider limb, Collider other)> apart = new List<(Collider, Collider)>();
        PlayerCamera followed;
        Transform followHips, followPointWas;
        float followHeightWas;

        /// <summary>The player's death pose (made on first use).</summary>
        public static PlayerDeathPose For(PlayerMotor motor)
        {
            if (motor == null) return null;
            var p = motor.GetComponent<PlayerDeathPose>();
            if (p == null) p = motor.gameObject.AddComponent<PlayerDeathPose>();
            p.motor = motor;
            return p;
        }

        public bool Down => Mode != Kind.None;
        public float Since => started < 0f ? 0f : Time.time - started;

        /// <summary>Where his hips are now (the motor's feet plus a standing hip height when unknown).</summary>
        public Vector3 Hips
        {
            get
            {
                var h = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Hips) : null;
                return h != null ? h.position : transform.position + Vector3.up * 0.95f;
            }
        }

        /// <summary>How far he has gone down (0 standing, 1 lying or slumped).</summary>
        public float Collapsed
        {
            get
            {
                if (Mode == Kind.None) return 0f;
                if (Mode == Kind.Slump) return Mathf.Clamp01(Since / SlumpSeconds);
                float span = Mathf.Max(0.1f, standHips - LyingHips);
                return Mathf.Clamp01((standHips - (Hips.y - ground)) / span);
            }
        }

        /// <summary>Every limb has (nearly) stopped (true once slumped, or when no ragdoll simulates).</summary>
        public bool Resting => Mode == Kind.Slump ? Since >= SlumpSeconds : Ragdoll == null || Ragdoll.Frozen || Ragdoll.Still();

        /// <summary>How near (m) a car or wall in the way of the push turns the fall away from it.</summary>
        public const float WallReach = 1.0f;

        /// <summary>How many falls were turned away from a car or wall right in front of him.</summary>
        public static int TurnedFromWall { get; private set; }

        /// <summary>What stood in the way of the last fall ("nothing", or its collider and how far off).</summary>
        public string Ahead { get; private set; } = "";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => TurnedFromWall = 0;

        /// <summary><paramref name="push"/>, or, when a car or a wall stands within <see cref="WallReach"/> of his chest that way, the
        /// same push away from it: pushed into it he would fold up kneeling against it, propped up like a man still alive; away
        /// from it he goes over on his back, his legs against it.</summary>
        Vector3 AwayFromWall(Vector3 push)
        {
            Vector3 flat = Vector3.ProjectOnPlane(push, Vector3.up);
            if (flat.sqrMagnitude < 1e-6f) return push;
            Vector3 dir = flat.normalized;
            // knee to chest: a coupe's flank is widest at the door, its glass and roof lean in over his shoulders
            Vector3 feet = transform.position;
            Vector3 low = feet + Vector3.up * 0.45f, high = new Vector3(feet.x, Mathf.Max(feet.y + 0.6f, Hips.y + 0.3f), feet.z);
            float nearest = float.MaxValue;
            string nearestName = "";
            Vector3 normal = Vector3.zero;
            foreach (var hit in Physics.CapsuleCastAll(low, high, 0.2f, dir, WallReach, ~(1 << 2), QueryTriggerInteraction.Ignore))
            {
                if (hit.collider == null || own.Contains(hit.collider) || hit.collider is CharacterController) continue;
                if (hit.distance <= 0f || hit.distance >= nearest) continue;
                nearest = hit.distance;
                nearestName = hit.collider.name;
                normal = Vector3.ProjectOnPlane(hit.normal, Vector3.up);
            }
            if (nearest == float.MaxValue || normal.sqrMagnitude < 1e-4f) { Ahead = "nothing"; return push; }
            Ahead = FormattableString.Invariant($"{nearestName} {nearest:0.00} m");
            TurnedFromWall++;
            return normal.normalized * flat.magnitude + Vector3.up * push.y;
        }

        /// <summary>He goes limp on foot: a ragdoll of his rig, pushed by <paramref name="push"/> (N s) at the chest. False (and
        /// <see cref="Problem"/>) when the rig has no humanoid bones.</summary>
        public bool Fall(Vector3 push)
        {
            if (Mode != Kind.None) return Mode == Kind.Ragdoll;
            if (motor == null) motor = GetComponent<PlayerMotor>();
            anim = motor != null ? motor.Animator : GetComponentInChildren<Animator>();
            if (anim == null) { Problem = "no Animator"; return false; }
            ground = transform.position.y;
            standHips = Mathf.Max(LyingHips + 0.2f, Hips.y - ground);
            own.Clear();
            GetComponentsInChildren(true, own);
            feet = anim.GetComponent<FootIK>();
            feetWas = feet != null && feet.enabled;
            if (feet != null) feet.enabled = false;
            push = AwayFromWall(push);
            Ragdoll = Ragdoll.BuildPlayer(anim, own);
            if (Ragdoll == null)
            {
                Problem = Ragdoll.LastProblem;
                if (feet != null) feet.enabled = feetWas;
                return false;
            }
            Problem = "";
            motorWas = motor != null && motor.enabled;
            if (motor != null)
            {
                motor.Intent = default;
                motor.enabled = false; // no more steps or turns under the body, and the gun is put away at once
            }
            // pushed a hand above the trunk's centre of mass (lane limp-green: half way from the spine to the neck, as its collider
            // lies), so he goes over the way he was hit. At the chest bone, below that centre, the push turned the trunk the other
            // way and pitched him back against it.
            var spine = anim.GetBoneTransform(HumanBodyBones.Spine);
            var neck = anim.GetBoneTransform(HumanBodyBones.Neck) ?? anim.GetBoneTransform(HumanBodyBones.Head);
            Vector3 at = Hips;
            if (spine != null && neck != null)
            {
                Vector3 trunk = neck.position - spine.position;
                at = spine.position + trunk * 0.5f + (trunk.sqrMagnitude > 1e-6f ? trunk.normalized : Vector3.up) * 0.1f;
            }
            // the walk he was in goes on a moment into the fall
            Vector3 v = motor != null ? motor.Velocity : Vector3.zero;
            foreach (var b in Ragdoll.Bodies) b.linearVelocity = new Vector3(v.x, Mathf.Min(0f, v.y), v.z);
            if (push.sqrMagnitude > 1e-6f) Ragdoll.Push(push, at);
            Mode = Kind.Ragdoll;
            started = Time.time;
            Falls++;
            return true;
        }

        /// <summary>How long (s) a thrown body may stay out of the contacts of the seat it left (a limb still in it then would be shot
        /// out: it is left passing through), and how far (m) under his hips the follow camera puts his feet while he lies.</summary>
        public const float ClearSeconds = 3f, FollowHips = 0.25f;

        /// <summary>
        /// Lane polish-3: he dies on a bike and leaves the seat limp: a ragdoll of his rig from the pose he sat in (the rider's take
        /// had the Animator off; that pose is kept), every limb moving at <paramref name="velocity"/> and the body turning as one at
        /// <paramref name="spin"/> (rad/s). The limbs pass through <paramref name="seat"/> (the bike's boxes, which he sat inside) until
        /// each is clear of them. <paramref name="follow"/> (the on-foot camera; null: the main camera's) follows his hips. The motor,
        /// the controller and the feet stay off until <see cref="Restore"/> stands him on his own feet. False (and
        /// <see cref="Problem"/>) when the rig has no humanoid bones.
        /// </summary>
        public bool Throw(Vector3 velocity, Vector3 spin, IEnumerable<Collider> seat, PlayerCamera follow)
        {
            if (Mode != Kind.None) return Mode == Kind.Ragdoll;
            if (motor == null) motor = GetComponent<PlayerMotor>();
            anim = motor != null ? motor.Animator : GetComponentInChildren<Animator>();
            if (anim == null) { Problem = "no Animator"; return false; }
            ground = transform.position.y;
            standHips = Mathf.Max(LyingHips + 0.2f, Hips.y - ground);
            own.Clear();
            GetComponentsInChildren(true, own);
            int mine = own.Count;
            if (seat != null)
                foreach (var c in seat)
                    if (c != null && c.enabled && c.gameObject.activeInHierarchy && !own.Contains(c)) own.Add(c);
            feet = anim.GetComponent<FootIK>();
            bool feetOn = feet != null && feet.enabled;
            if (feet != null) feet.enabled = false;
            Ragdoll = Ragdoll.BuildPlayer(anim, own);
            apart.Clear();
            if (Ragdoll != null)
                for (int i = mine; i < own.Count; i++)
                    foreach (var limb in Ragdoll.Colliders) apart.Add((limb, own[i]));
            own.RemoveRange(mine, own.Count - mine);
            if (Ragdoll == null)
            {
                Problem = Ragdoll.LastProblem;
                if (feet != null) feet.enabled = feetOn;
                return false;
            }
            Problem = "";
            thrown = true;
            // after the hospital he stands on his own feet, whatever the seat had turned off
            motorWas = feetWas = true;
            if (motor != null)
            {
                motor.Intent = default;
                motor.enabled = false;
                // handed back from a crash a moment ago his capsule may be on again: a standing capsule under a limp body is in the way
                if (motor.Controller != null) motor.Controller.enabled = false;
            }
            var hips = Ragdoll.Hips;
            Vector3 centre = hips != null ? hips.worldCenterOfMass : Hips;
            foreach (var b in Ragdoll.Bodies)
            {
                b.linearVelocity = velocity + Vector3.Cross(spin, b.worldCenterOfMass - centre);
                b.angularVelocity = spin;
            }
            if (follow == null && Camera.main != null) follow = Camera.main.GetComponent<PlayerCamera>();
            if (follow != null && motor != null && follow.target == motor && hips != null)
            {
                followed = follow;
                followHips = hips.transform;
                followPointWas = follow.followPoint;
                followHeightWas = follow.followPointHeight;
                follow.followPoint = followHips;
                follow.followPointHeight = FollowHips;
            }
            Mode = Kind.Ragdoll;
            started = Time.time;
            Throws++;
            return true;
        }

        /// <summary>He sags in his seat (a car or a bike): <paramref name="seat"/> is the seat's frame (its right is the sag's axis).</summary>
        public void Slump(Transform seat)
        {
            if (Mode != Kind.None) return;
            if (motor == null) motor = GetComponent<PlayerMotor>();
            anim = motor != null ? motor.Animator : GetComponentInChildren<Animator>();
            slump.Clear();
            if (anim != null && anim.isHuman)
                foreach (var (bone, pitch) in SlumpBones)
                {
                    var t = anim.GetBoneTransform(bone);
                    if (t != null) slump.Add((t, pitch, t.localRotation, t.localRotation));
                }
            var frame = seat != null ? seat : anim != null ? anim.transform : transform;
            slumpRight = Vector3.ProjectOnPlane(frame.right, Vector3.up).normalized;
            slumpForward = Vector3.ProjectOnPlane(frame.forward, Vector3.up).normalized;
            if (slumpRight.sqrMagnitude < 0.5f) slumpRight = Vector3.right;
            if (slumpForward.sqrMagnitude < 0.5f) slumpForward = Vector3.forward;
            Mode = Kind.Slump;
            started = Time.time;
            Slumps++;
        }

        /// <summary>Up again (the screen black): the ragdoll's physics gone, the animated rig, the motor and the feet as they were.</summary>
        public void Restore()
        {
            if (Mode == Kind.None) return;
            if (Mode == Kind.Ragdoll)
            {
                Ragdoll?.Restore();
                // off a bike: the capsule the ride had turned off, and the feet from scratch
                if (thrown && motor != null && motor.Controller != null) motor.Controller.enabled = true;
                if (motor != null) motor.enabled = motorWas || motor.enabled;
                if (feet != null)
                {
                    if (thrown && feetWas) feet.ResetFeet();
                    feet.enabled = feetWas;
                }
            }
            else
            {
                foreach (var s in slump) if (s.bone != null) s.bone.localRotation = s.baseLocal;
                slump.Clear();
            }
            apart.Clear();
            thrown = false;
            if (followed != null)
            {
                if (followed.followPoint == followHips)
                {
                    followed.followPoint = followPointWas;
                    followed.followPointHeight = followHeightWas;
                    followed.Snap();
                }
                followed = null;
                followHips = followPointWas = null;
            }
            Ragdoll = null;
            Mode = Kind.None;
            started = -1f;
            Restores++;
        }

        void LateUpdate()
        {
            if (apart.Count > 0) Rejoin();
            if (Mode != Kind.Slump || slump.Count == 0) return;
            float f = Mathf.Clamp01(Since / SlumpSeconds), k = f * f * (3f - 2f * f);
            for (int i = 0; i < slump.Count; i++)
            {
                var s = slump[i];
                if (s.bone == null) continue;
                // the seat's take (or the Animator) posed the bone afresh this frame: sag from that; else from the pose kept
                if (Quaternion.Angle(s.bone.localRotation, s.written) > 0.01f) s.baseLocal = s.bone.localRotation;
                s.bone.localRotation = s.baseLocal;
                s.bone.rotation = Quaternion.AngleAxis(s.pitch * k, slumpRight) * s.bone.rotation;
                if (i == slump.Count - 1) s.bone.rotation = Quaternion.AngleAxis(HeadRoll * k, slumpForward) * s.bone.rotation;
                s.written = s.bone.localRotation;
                slump[i] = s;
            }
        }

        /// <summary>Thrown off a bike: each limb meets the bike's boxes again once it is clear of them (after a moment, so it leaves
        /// the seat first); one still in them after <see cref="ClearSeconds"/> is left passing through rather than shot out.</summary>
        void Rejoin()
        {
            bool over = Mode != Kind.Ragdoll || Ragdoll == null || Ragdoll.Frozen || Since > ClearSeconds;
            for (int i = apart.Count - 1; i >= 0; i--)
            {
                var (limb, other) = apart[i];
                if (over || limb == null || other == null) { apart.RemoveAt(i); continue; }
                if (Since < 0.2f || !limb.enabled || !other.enabled || !other.gameObject.activeInHierarchy) continue;
                if (limb.bounds.Intersects(other.bounds)) continue;
                Physics.IgnoreCollision(limb, other, false);
                apart.RemoveAt(i);
            }
        }
    }
}
