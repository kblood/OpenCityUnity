using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenCity.City;
using UnityEngine;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>
    /// What the smoke routes and tests measure on a ridden bike every frame, after the rider's pose (BikeRider, order 100) and the
    /// cameras: hands to grips and feet to pedals or pegs on the posed skeleton, NaNs, and jumps of the rider's hips between
    /// frames beyond what the motion explains (a pop).
    /// </summary>
    [DefaultExecutionOrder(2000)]
    public sealed class BikeProbe : MonoBehaviour
    {
        public BikeEntry entry;
        public PlayerBike bike;
        public bool measure = true;

        public float HandM { get; private set; }
        public float FootM { get; private set; }
        public float PlantedM { get; private set; }
        public int RidingFrames { get; private set; }
        public int BadNumbers { get; private set; }
        /// <summary>The largest change of the hips' velocity-free position in one frame (m): the second difference of the world
        /// position with the frame times taken out.</summary>
        public float PopM { get { Judge(float.PositiveInfinity); return popM; } }
        public string PopAt { get; private set; } = "";
        /// <summary>The same for the wall's stop itself (m): the bike loses its speed in the one or two ticks before the rider
        /// is thrown off it. Motion, no pop; kept apart so it stays in the record.</summary>
        public float ImpactM { get; private set; }
        const float ImpactSeconds = 0.025f;
        /// <summary>The same for the hands, the feet and the head against the bike (m), from the mount to the dismount: bars or
        /// pedals that jump take them along without any error on the grip.</summary>
        public float LimbPopM { get; private set; }
        public string LimbPopAt { get; private set; } = "";
        /// <summary>The fastest the bars turned in a frame (rad/s) and the most they turned in one (rad).</summary>
        public float BarRate { get; private set; }
        public float BarStepRad { get; private set; }
        /// <summary>What <see cref="BarRate"/> may reach: the core's rate for the wheel on the road, which the raked bars pass by a
        /// tenth, and 2 % for the frame's rounding.</summary>
        public static float BarRateLimit(PlayerBike bike) =>
            (float)(GameSystems.TwoWheel.TwoWheelSolver.BalancingBarRateRadS / System.Math.Cos(bike.Rig.Spec.RakeRad)) * 1.02f;
        /// <summary>While the rider is thrown he may lose any speed at once (ground, walls) but not gain it: the largest step of the
        /// hips beyond the speed he had (m).</summary>
        public float CrashPopM { get; private set; }
        public string CrashPopAt { get; private set; } = "";
        const float ThrownSeconds = 0.05f;
        static readonly string[] LimbNames = { "left hand", "right hand", "left foot", "right foot", "head" };
        readonly Vector3[] limbLast = new Vector3[5], limbVelocity = new Vector3[5], limbEarlier = new Vector3[5];
        int limbHistory;
        double lastBar;
        float popM, heldPop, heldTime;
        string heldAt;
        public readonly List<float> Hand = new List<float>(), Foot = new List<float>();

        Vector3 lastHips, lastVelocity, earlierVelocity, lastBike, lastBikeVelocity;
        float lastDt, lastRootY, lastPelvis, lastGait;
        int history;
        OpenCity.Player.FootIK feet;

        FloatingOrigin origin;

        public void Forget()
        {
            Judge(float.PositiveInfinity);
            history = limbHistory = 0;
        }

        void OnDisable()
        {
            if (origin != null) origin.Shifted -= OnShift;
            origin = null;
        }

        // the floating origin moves the whole world between two frames: that is no pop
        void OnShift(Vector3 delta)
        {
            lastHips += delta;
            lastBike += delta;
            lastRootY += delta.y;
        }

        void LateUpdate()
        {
            if (origin == null && FloatingOrigin.Active != null)
            {
                origin = FloatingOrigin.Active;
                origin.Shifted += OnShift;
            }
            if (!measure || bike == null) return;
            var rider = entry != null ? entry.Rider : (bike.Seam as BikeRiderAdapter)?.Rider;
            if (Bad(bike.Model.position) || Bad(bike.transform.position) || !float.IsFinite(bike.Model.rotation.w) || Bad(bike.Body.linearVelocity)) BadNumbers++;
            if (rider == null || rider.Skeleton == null) return;
            Vector3 hips = rider.Skeleton.Hips.position;
            if (Bad(hips) || !float.IsFinite(rider.Skeleton.Head.position.sqrMagnitude)) BadNumbers++;
            // on the bike the time is its clock's: past the catch-up cap a long frame moves both by less than its own length
            bool onClock = bike.Ridden && rider.Current == BikeRider.Phase.Riding;
            float dt = Mathf.Max(1e-4f, onClock ? bike.ClockSeconds : Time.deltaTime);
            Limbs(rider, dt);
            // on foot: what of it is the player's own step (his root) and what his legs reaching for a planted foot (FootIK)
            if (feet == null) feet = rider.GetComponentInChildren<OpenCity.Player.FootIK>();
            float rootY = entry != null ? entry.transform.position.y : 0f, pelvis = feet != null ? feet.PelvisOffset : 0f, gait = entry != null && entry.Motor != null ? entry.Motor.AnimSpeed : 0f;
            if (history >= 1)
            {
                Vector3 v = (hips - lastHips) / dt, b = (bike.Model.position - lastBike) / dt;
                if (history >= 2)
                {
                    float pop = Pop(v, lastVelocity, history >= 3 ? earlierVelocity : lastVelocity, dt);
                    if (rider.Current == BikeRider.Phase.Crashing) 
                    {
                        ImpactM = Mathf.Max(ImpactM, heldPop);
                        heldPop = 0f;
                        // the throw itself starts from the speed the bike arrived with, not from what the wall left of it
                        float gained = (v.magnitude - Mathf.Max(lastVelocity.magnitude, earlierVelocity.magnitude) - 60f * dt) * dt;
                        if (history >= 3 && rider.PhaseTime > ThrownSeconds + dt && gained > CrashPopM)
                        {
                            CrashPopM = gained;
                            CrashPopAt = string.Format(CultureInfo.InvariantCulture, "{0:0.00} s, {1:0.0} ms, hips {2} then {3} m/s", rider.PhaseTime, dt * 1000f, Text(lastVelocity), Text(v));
                        }
                    }
                    else
                    {
                        Judge(Time.time - ImpactSeconds);
                        if (pop > Mathf.Max(popM, heldPop)) { heldPop = pop; heldTime = Time.time; heldAt = string.Format(CultureInfo.InvariantCulture,
                            "{0} at {1:0.00} s, {2:0.0} then {3:0.0} ms, hips {4} then {5} m/s, bike {6} then {7} m/s, root up {8:0.0} cm, pelvis {9:0.0} to {10:0.0} cm, gait {11:0.00} to {12:0.00} m/s", rider.Current, rider.PhaseTime, lastDt * 1000f, dt * 1000f, Text(lastVelocity), Text(v), Text(lastBikeVelocity), Text(b),
                            (rootY - lastRootY) * 100f, lastPelvis * 100f, pelvis * 100f, lastGait, gait); }
                    }
                }
                earlierVelocity = lastVelocity;
                lastVelocity = v;
                lastBikeVelocity = b;
                lastDt = dt;
            }
            lastHips = hips;
            lastRootY = rootY;
            lastPelvis = pelvis;
            lastGait = gait;
            lastBike = bike.Model.position;
            history++;
            if (rider.Current != BikeRider.Phase.Riding || bike.Crashed) return;
            RidingFrames++;
            float hand = Mathf.Max(rider.HandError(true), rider.HandError(false));
            Hand.Add(hand);
            HandM = Mathf.Max(HandM, hand);
            bool leftDown = rider.Spec.FootDownLeft;
            // the planted foot (and the blend to and from the ground) is not on its pedal; the other one always is
            float foot = OnPeg(rider, !leftDown);
            if (rider.FootDownWeight <= 0f) foot = Mathf.Max(foot, OnPeg(rider, leftDown));
            else if (rider.FootDownWeight >= 1f) { float planted = rider.PlantedError(); if (float.IsFinite(planted)) PlantedM = Mathf.Max(PlantedM, planted); }
            Foot.Add(foot);
            FootM = Mathf.Max(FootM, foot);
        }

        /// <summary>
        /// How far (m) a frame of <paramref name="dt"/> s at velocity <paramref name="v"/> lies from where the motion before it led:
        /// a change of speed up to 60 m/s^2 (the crash, the throw) is motion, the rest is a pop. The frame after a jump is measured
        /// against the velocity before it (<paramref name="earlier"/>): against the jump's own it would count the jump again, times
        /// the two frames' ratio (3.8 cm in 6 ms read as 16 cm in the 31 ms frame after it).
        /// </summary>
        public static float Pop(Vector3 v, Vector3 last, Vector3 earlier, float dt) =>
            Mathf.Max(0f, Mathf.Min((v - last).magnitude, (v - earlier).magnitude) - 60f * dt) * dt;

        void Limbs(BikeRider rider, float dt)
        {
            if (!rider.OnBike || bike.Crashed || rider.Bike == null) { limbHistory = 0; return; }
            var s = rider.Skeleton;
            // the bars as this frame shows them (between two ticks), not the last tick's: a frame can hold a tick more than its own time
            double bar = rider.Input.SteerRad;
            if (limbHistory >= 1)
            {
                float step = Mathf.Abs((float)(bar - lastBar));
                BarStepRad = Mathf.Max(BarStepRad, step);
                if (bike.Ridden) BarRate = Mathf.Max(BarRate, step / dt);
            }
            lastBar = bar;
            for (int i = 0; i < 5; i++)
            {
                Transform bone = i == 0 ? s.ArmL.C : i == 1 ? s.ArmR.C : i == 2 ? s.LegL.C : i == 3 ? s.LegR.C : s.Head;
                Vector3 p = rider.Bike.InverseTransformPoint(bone.position), v = limbHistory >= 1 ? (p - limbLast[i]) / dt : Vector3.zero;
                if (limbHistory >= 2)
                {
                    float pop = Pop(v, limbVelocity[i], limbHistory >= 3 ? limbEarlier[i] : limbVelocity[i], dt);
                    if (pop > LimbPopM)
                    {
                        LimbPopM = pop;
                        LimbPopAt = string.Format(CultureInfo.InvariantCulture, "{0}, {1} at {2:0.00} s, {3:0.0} ms, {4} then {5} m/s, bars {6:0.00} rad, {7:0.0} m/s",
                            LimbNames[i], rider.Current, rider.PhaseTime, dt * 1000f, Text(limbVelocity[i]), Text(v), bar, bike.Output.SignedSpeedMps);
                    }
                }
                limbEarlier[i] = limbVelocity[i];
                limbVelocity[i] = v;
                limbLast[i] = p;
            }
            limbHistory++;
        }

        // a jump counts once it is clear that no crash followed it at once
        void Judge(float before)
        {
            if (heldPop <= 0f || heldTime > before) return;
            if (heldPop > popM) { popM = heldPop; PopAt = heldAt; }
            heldPop = 0f;
        }

        /// <summary>The sole's contact point (ball, or arch over a peg) to the middle of the pedal's or peg's top face.</summary>
        static float OnPeg(BikeRider rider, bool left) => Vector3.Distance(rider.SolePoint(left), rider.FootTarget(left));

        static string Text(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "({0:0.0} {1:0.0} {2:0.0})", v.x, v.y, v.z);

        static bool Bad(Vector3 v) => !float.IsFinite(v.x) || !float.IsFinite(v.y) || !float.IsFinite(v.z);

        public static float Percentile(List<float> v, float p)
        {
            if (v.Count == 0) return 0f;
            var s = v.OrderBy(x => x).ToList();
            return s[Mathf.Clamp(Mathf.CeilToInt(p * s.Count) - 1, 0, s.Count - 1)];
        }

        public string Json()
        {
            var inv = CultureInfo.InvariantCulture;
            return string.Format(inv, "{{\"frames\":{0},\"handMaxCm\":{1:0.00},\"handP95Cm\":{2:0.00},\"footMaxCm\":{3:0.00},\"footP95Cm\":{4:0.00},\"plantedMaxCm\":{5:0.00},\"badNumbers\":{6},\"hipPopCm\":{7:0.00},\"impactCm\":{9:0.00},\"hipPopAt\":\"{8}\",\"limbPopCm\":{10:0.00},\"limbPopAt\":\"{11}\",\"barRateRadS\":{12:0.00},\"barStepDeg\":{13:0.0},\"crashPopCm\":{14:0.00},\"crashPopAt\":\"{15}\"}}",
                RidingFrames, HandM * 100f, Percentile(Hand, 0.95f) * 100f, FootM * 100f, Percentile(Foot, 0.95f) * 100f, PlantedM * 100f, BadNumbers, PopM * 100f, PopAt, ImpactM * 100f,
                LimbPopM * 100f, LimbPopAt, BarRate, BarStepRad * Mathf.Rad2Deg, CrashPopM * 100f, CrashPopAt);
        }
    }
}
