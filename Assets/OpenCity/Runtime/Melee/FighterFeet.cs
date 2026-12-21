using System;
using GameSystems.Melee;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.Combat
{
    /// <summary>
    /// The feet of a fighter (BACKLOG 49). A planted foot has a place in the world and keeps it, whatever the body above does; when
    /// the stance has moved too far from it, the foot is lifted, carried and set down ahead of where the body is going, one at a time.
    /// A pose that raises a heel turns the foot about its ball; one that lifts the foot (a kick, a knee going down) takes it off the
    /// ground and gives it back where the stance wants it. Leaving the fight, the feet step to where the Animator has them, then the
    /// Animator (and FootIK) has the legs again.
    /// </summary>
    public sealed class FighterFeet
    {
        /// <summary>A foot steps when it is this far from its place (reference m) or turned this far from it (deg).</summary>
        public const float StepAt = .085f, StepYaw = 26f;
        /// <summary>Faster than this (m/s) the Animator's gait has the legs.</summary>
        public const float GaitSpeed = 2.7f;
        const float Ball = .125f, SoleGive = .16f;

        struct Foot
        {
            public Vector3 At;      // under the ankle, on the ground
            public float Yaw;
            public bool Stepping;
            public float T, Dur, Lift;
            public Vector3 From, To;
            public float FromYaw, ToYaw;
            public float Free;      // 0 on the ground, 1 where the pose has it
            public Vector3 PoseAt;  // the pose's ankle, world
            public float PosePitch, PoseYaw;
            public Vector3 Reached; // the strike's own correction
            public Vector3 Ankle;   // as placed last
            public Quaternion Rot;
        }

        readonly FighterRig rig;
        readonly Foot[] feet = new Foot[2];
        int last;          // the foot that stepped last
        float bodyY, ankleRest;

        public bool Active { get; private set; }
        /// <summary>How much the legs follow these feet (else the Animator's).</summary>
        public float LegWeight { get; private set; }
        /// <summary>Steps taken since the fight began.</summary>
        public int Steps { get; private set; }
        public LayerMask Ground = ~(1 << 2) & ~Tiers.PhysicsLayers.StreetSolidMask;

        internal FighterFeet(FighterRig rig) { this.rig = rig; }

        public void Forget() { Active = false; LegWeight = 0f; feet[0] = feet[1] = default; }

        public void Shift(Vector3 delta)
        {
            for (int i = 0; i < 2; i++)
            {
                feet[i].At += delta; feet[i].From += delta; feet[i].To += delta; feet[i].PoseAt += delta; feet[i].Ankle += delta;
            }
            bodyY += delta.y;
        }

        public bool Planted(int side) => Active && LegWeight >= 1f && !feet[side].Stepping && feet[side].Free <= 0f;
        public Vector3 PlaceOf(int side) => feet[side].At;
        public float Yaw(int side) => Mathf.LerpAngle(feet[side].Yaw, feet[side].PoseYaw, feet[side].Free);

        internal void Tick(float dt, Vector3 P, Quaternion R, Vector3 velocity, bool wanted, Vector3 leftAnimated, Vector3 rightAnimated, Quaternion leftTurn, Quaternion rightTurn, float ankle)
        {
            float k = rig.Scale, bodyYaw = R.eulerAngles.y;
            velocity.y = 0f;
            float speed = velocity.magnitude;
            bodyY = P.y;
            ankleRest = ankle;
            if (!Active)
            {
                if (!wanted) { LegWeight = 0f; return; }
                Active = true;
                Steps = 0;
                for (int i = 0; i < 2; i++)
                {
                    Vector3 a = i == 0 ? leftAnimated : rightAnimated;
                    feet[i] = new Foot { At = OnGround(a, P.y), Yaw = YawOf(i == 0 ? leftTurn : rightTurn) };
                    // in the air (mid stride, off a ragdoll): it comes down
                    if (a.y - P.y > ankle + .05f * k) feet[i].Free = 0f;
                }
            }
            bool gait = speed > GaitSpeed;
            bool give = gait || !wanted && (speed > .4f || rig.Weight <= 0f && Home(leftAnimated, rightAnimated, leftTurn, rightTurn));
            LegWeight = Mathf.MoveTowards(LegWeight, give ? 0f : 1f, dt / (give ? .14f : .09f));
            if (give && LegWeight <= 0f)
            {
                if (!wanted) { Active = false; return; }
                for (int i = 0; i < 2; i++)
                {
                    feet[i].At = OnGround(i == 0 ? leftAnimated : rightAnimated, P.y);
                    feet[i].Yaw = YawOf(i == 0 ? leftTurn : rightTurn);
                    feet[i].Stepping = false;
                }
                return;
            }

            float walk = Mathf.Clamp01((speed - .6f) / 1.4f);
            for (int i = 0; i < 2; i++)
            {
                ref Foot f = ref feet[i];
                int at = i == 0 ? PoseChannel.LeftFoot : PoseChannel.RightFoot;
                var pose = rig.Pose;
                Vector3 local = new Vector3(pose[at], pose[at + 1], pose[at + 2]);
                float lift = Mathf.InverseLerp(.145f, .20f, local.y);
                f.Free = wanted ? Mathf.SmoothStep(0f, 1f, lift) : Mathf.MoveTowards(f.Free, 0f, dt * 6f);
                f.PosePitch = pose[i == 0 ? PoseChannel.LeftFootPitch : PoseChannel.RightFootPitch];
                f.PoseYaw = bodyYaw + pose[i == 0 ? PoseChannel.LeftFootYaw : PoseChannel.RightFootYaw] * Mathf.Rad2Deg;
                f.PoseAt = P + R * (local * k) + Vector3.up * (ankle - PoseChannel.AnkleHeight * k);
                f.Reached = Vector3.zero;

                Vector3 want;
                float wantYaw;
                if (wanted)
                {
                    want = P + R * (new Vector3(local.x * (1f - .35f * walk), 0f, local.z * (1f - .6f * walk)) * k);
                    wantYaw = Mathf.LerpAngle(f.PoseYaw, bodyYaw, walk * .7f);
                }
                else
                {
                    want = i == 0 ? leftAnimated : rightAnimated;
                    wantYaw = YawOf(i == 0 ? leftTurn : rightTurn);
                }
                want.y = P.y;
                if (f.Free > .9f) { f.At = OnGround(want, P.y); f.Yaw = wantYaw; f.Stepping = false; continue; }
                if (f.Stepping)
                {
                    f.T += dt / f.Dur;
                    if (f.T < .75f)
                    {
                        Vector3 to = want + velocity * (f.Dur * (1f - f.T) + Mathf.Min(.5f, f.Dur) * .55f);
                        f.To = new Vector3(to.x, f.To.y, to.z);
                        f.ToYaw = wantYaw;
                    }
                    float u = Mathf.Clamp01(f.T), e = u * u * (3f - 2f * u);
                    f.At = Vector3.Lerp(f.From, f.To, e);
                    f.Yaw = Mathf.LerpAngle(f.FromYaw, f.ToYaw, e);
                    if (f.T >= 1f) { f.Stepping = false; f.At = f.To = OnGround(f.To, P.y); f.Yaw = f.ToYaw; }
                }
                else { f.To = want; f.ToYaw = wantYaw; }
            }

            // who steps: the farther off its place, one at a time, the other foot first when both are due
            float e0 = Off(0, velocity, k), e1 = Off(1, velocity, k);
            int pick = e0 >= 1f && (e1 < 1f || last == 1) ? 0 : e1 >= 1f ? 1 : -1;
            if (pick >= 0)
            {
                ref Foot other = ref feet[1 - pick];
                bool free = other.Free > .05f, busy = other.Stepping && other.T < .8f;
                if (!free && !busy || (pick == 0 ? e0 : e1) > 3.4f && !free)
                {
                    ref Foot f = ref feet[pick];
                    f.Stepping = true;
                    f.T = 0f;
                    f.From = f.At;
                    f.FromYaw = f.Yaw;
                    f.Dur = Mathf.Lerp(.21f, .15f, speed / 2.4f);
                    f.Lift = (.035f + .035f * Mathf.Clamp01(speed / 2f) + .10f * Mathf.Min(.3f, Vector3.Distance(f.From, f.To))) * k;
                    Vector3 to = f.To + velocity * (f.Dur + f.Dur * .55f);
                    f.To = OnGround(to, P.y);
                    last = pick;
                    Steps++;
                }
            }
        }

        /// <summary>How far a planted foot is off its place, 1 being when it steps.</summary>
        float Off(int i, Vector3 velocity, float k)
        {
            ref Foot f = ref feet[i];
            if (f.Stepping || f.Free > .05f) return 0f;
            Vector3 d = f.To + velocity * .06f - f.At;
            d.y = 0f;
            // while a blow is on its way the feet hold, unless the body really goes
            float hold = rig.Clip != null && rig.Clip.With != StrikeWith.None && velocity.sqrMagnitude < .09f ? 1.7f : 1f;
            return Mathf.Max(d.magnitude / (StepAt * k), Mathf.Abs(Mathf.DeltaAngle(f.Yaw, f.ToYaw)) / StepYaw) / hold;
        }

        bool Home(Vector3 l, Vector3 r, Quaternion lt, Quaternion rt)
        {
            for (int i = 0; i < 2; i++)
            {
                if (feet[i].Stepping) return false;
                Vector3 d = (i == 0 ? l : r) - feet[i].At;
                d.y = 0f;
                if (d.magnitude > StepAt * rig.Scale || Mathf.Abs(Mathf.DeltaAngle(feet[i].Yaw, YawOf(i == 0 ? lt : rt))) > StepYaw) return false;
            }
            return true;
        }

        /// <summary>The ankle and the turn of a foot (before its rest rotation), and its pitch, this frame.</summary>
        internal void Placed(int side, out Vector3 ankle, out Quaternion rot, out float pitch)
        {
            ref Foot f = ref feet[side];
            float k = rig.Scale;
            Quaternion yaw = Quaternion.Euler(0f, f.Yaw, 0f);
            pitch = f.Stepping ? .30f * Mathf.Sin(Mathf.Clamp01(f.T) * Mathf.PI) * (1f - f.T) * 1.6f : Mathf.Max(0f, f.PosePitch) * (1f - f.Free);
            Vector3 up = Vector3.up * (f.Stepping ? f.Lift * Mathf.Sin(Mathf.Clamp01(f.T) * Mathf.PI) : 0f);
            // about the ball: the heel comes up, the ball stays
            rot = yaw * Quaternion.Euler(pitch * Mathf.Rad2Deg, 0f, 0f);
            Vector3 ball = f.At + yaw * new Vector3(0f, 0f, Ball * k);
            ankle = ball + rot * new Vector3(0f, ankleRest, -Ball * k) + up;
            if (f.Free > 0f)
            {
                Quaternion air = Quaternion.Euler(f.PosePitch * Mathf.Rad2Deg, f.PoseYaw, 0f);
                ankle = Vector3.Lerp(ankle, f.PoseAt + f.Reached, f.Free);
                rot = Quaternion.Slerp(rot, air, f.Free);
                pitch *= 1f - f.Free;
            }
            f.Ankle = ankle;
            f.Rot = rot;
        }

        /// <summary>The ball of a foot in the air goes to <paramref name="at"/> by <paramref name="weight"/>.</summary>
        internal void Strike(int side, Vector3 at, float weight)
        {
            ref Foot f = ref feet[side];
            Quaternion air = Quaternion.Euler(f.PosePitch * Mathf.Rad2Deg, f.PoseYaw, 0f);
            Vector3 ball = f.PoseAt + air * Under;
            f.Reached = Vector3.ClampMagnitude(at - ball, .30f * rig.Scale) * weight;
        }

        Vector3 Under => new Vector3(0f, -ankleRest * .75f, Ball * 1.15f * rig.Scale);
        public Vector3 BallOf(int side) => feet[side].Ankle + feet[side].Rot * Under;

        /// <summary>How far the hips must come down for a foot on the ground to be reached (m).</summary>
        internal float Short(int side, Vector3 hip, float leg)
        {
            if (LegWeight <= .5f || feet[side].Free > .3f) return 0f;
            Placed(side, out Vector3 ankle, out _, out _);
            float d2 = (ankle.x - hip.x) * (ankle.x - hip.x) + (ankle.z - hip.z) * (ankle.z - hip.z), v = hip.y - ankle.y, l = leg * .985f;
            if (d2 + v * v <= l * l) return 0f;
            return d2 >= l * l ? SoleGive : Mathf.Max(0f, v - Mathf.Sqrt(l * l - d2));
        }

        static float YawOf(Quaternion turn)
        {
            Vector3 f = turn * Vector3.forward;
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        Vector3 OnGround(Vector3 at, float y)
        {
            at.y = y;
            if (Physics.Raycast(at + Vector3.up * .45f, Vector3.down, out var hit, .9f, Ground, QueryTriggerInteraction.Ignore) && hit.normal.y > .6f) at.y = hit.point.y;
            return at;
        }
    }
}
