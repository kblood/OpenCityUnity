using System;
using System.Collections.Generic;
using GameSystems.Traffic;
using GameSystems.Vehicles;
using OpenCity.CityData;
using OpenCity.Look;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Traffic
{
    /// <summary>
    /// BACKLOG 80: traffic cars that take a hit. A car stays the car it is (id, driver, paint, police unit, view) all the way through:
    /// <list type="number">
    /// <item>A striker comes near (the player's vehicle, any other driven car, a car already knocked loose): the few cars it may hit get
    /// a body of their real mass (<see cref="CrashBody"/>, at most <see cref="CrashRules.MaxBodies"/> on the tier), unseen.</item>
    /// <item>It is hit: the lane simulation lets go (<see cref="TrafficSystem.Loosen"/>) and the car is drawn where physics has it. It is
    /// shoved, spins, slides, dents (<see cref="CarDents"/>), and may knock others loose in turn.</item>
    /// <item>It comes to rest: it drives itself back into a lane, or stays as a wreck the others go round.</item>
    /// </list>
    /// The host hears of every blow (<see cref="Crashed"/>) and of the end (<see cref="CrashSettled"/>).
    /// </summary>
    public sealed partial class TrafficRunner
    {
        /// <summary>One blow a traffic car took.</summary>
        public struct CrashReport
        {
            public string Id, By;
            /// <summary>The car's change of speed (m/s) and its damage after it (0..1).</summary>
            public double DeltaV, Damage;
            /// <summary>Struck by the player's vehicle itself, and by its speed rather than the car's own.</summary>
            public bool ByPlayer, AtFault;
            /// <summary>The first blow of this crash.</summary>
            public bool First;
            /// <summary>Where (engine frame), and in the car's own frame (Unity's local axes, the normal outwards).</summary>
            public Vector3 At, LocalPoint, LocalNormal;
        }

        /// <summary>A traffic car took a blow; a struck car has come to rest and drives on or stays (raised from Update, after the
        /// physics: the listener may take the car).</summary>
        public event Action<CrashReport> Crashed;
        public event Action<string, CrashEnd> CrashSettled;
        /// <summary>Whether a car can no longer drive for a reason of the host's (its engine is dead, it burns): it stays as a wreck.</summary>
        public Func<string, bool> CrashDead;
        /// <summary>Off: the cars stay the unmoved boxes they were (a comparison of the frame cost).</summary>
        public bool CrashPhysics = true;

        /// <summary>Cars with a body of their own now (armed or loose), of those the ones knocked loose, and the most at once so far.</summary>
        public int CrashBodies { get; private set; }
        public int CrashLoose => loose.Count;
        public int CrashBodiesPeak { get; private set; }
        /// <summary>The player's vehicle's velocity before the last physics step.</summary>
        public Vector3 PlayerVelocity { get; private set; }
        /// <summary>The car the player's vehicle last struck, and when (Time.time).</summary>
        public string StruckId { get; private set; }
        public float StruckAt { get; private set; } = float.NegativeInfinity;

        sealed class CrashCar
        {
            public string Id;
            public CrashRecord Record = new CrashRecord();
            public CrashBody Body;
            public CarDents Dents;
            public int Blows;
            /// <summary>Drawn off its lane pose (loose, returning, a wreck, or easing back onto the road).</summary>
            public bool Moved;
            // where it came to rest (engine frame), and the sim's pose there
            public bool HasRest;
            public Vector3 RestAt;
            public Quaternion RestTurn;
            public TrafficPose RestPose;
            // this frame's place without the easing, and the easing from the last one
            public Vector3 At, Last, Speed, Off;
            public Quaternion Turn = Quaternion.identity, LastTurn = Quaternion.identity, OffTurn = Quaternion.identity;
            public CrashState Shown = CrashState.None;
            public double DrawnAt = double.NegativeInfinity;
            public int Frame = -1;
            // the road under it
            public Vector3 RoadFor, RoadAt;
            public Quaternion RoadTurn;
            public float RoadYaw = float.NaN;
        }

        readonly Dictionary<string, CrashCar> crashes = new Dictionary<string, CrashCar>();
        readonly List<CrashBody> loose = new List<CrashBody>(), fresh = new List<CrashBody>();
        readonly List<(CrashReport report, CrashEnd? end)> told = new List<(CrashReport, CrashEnd?)>();
        readonly List<string> crashIds = new List<string>();
        FloatingOrigin watched;
        int crashSerial;

        static readonly Dictionary<int, float> masses = new Dictionary<int, float>();
        /// <summary>A model's mass (kg), the same as when the player drives it.</summary>
        public static float MassOf(int model) => masses.TryGetValue(model, out float m) ? m : masses[model] = (float)OpenCity.Vehicles.CarCatalog.Load(CarCatalog.Models[model]).Tuning.MassKg;

        void OnEnable() => VehicleClock.Stepping += ClockStep;
        void OnDisable() => VehicleClock.Stepping -= ClockStep;
        void ClockStep() => StepCrashes((float)VehicleClock.Step);
        void FixedUpdate() { if (Physics.simulationMode == SimulationMode.FixedUpdate) StepCrashes(Time.fixedDeltaTime); }

        /// <summary>How far the frame is past the last physics step.</summary>
        static float StepAlpha => Physics.simulationMode == SimulationMode.FixedUpdate ? Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime) : VehicleClock.Alpha;

        void StepCrashes(float dt)
        {
            if (PlayerBody != null) PlayerVelocity = PlayerBody.linearVelocity;
            if (CrashBodies == 0) return;
            float grip = CityWeather.Grip;
            foreach (var kv in proxies) kv.Value.Crash.Step(dt, grip);
        }

        internal void WentLoose(CrashBody body)
        {
            loose.Add(body);
            fresh.Add(body);
        }

        internal void PlayerStruck(CrashBody body)
        {
            StruckId = body.Id;
            StruckAt = Time.time;
        }

        void Release(CrashBody body)
        {
            if (body.State == CrashBody.Phase.Box) return;
            if (body.Id != null && crashes.TryGetValue(body.Id, out var c) && c.Body == body) c.Body = null;
            loose.Remove(body);
            fresh.Remove(body);
            body.Rest();
        }

        // ---- before the simulation's tick --------------------------------------------------------------------------------------------

        /// <summary>What physics did since the last frame goes to the lane simulation, and to the host.</summary>
        void CrashSync()
        {
            Watch();
            if (crashes.Count == 0 && loose.Count == 0) return;
            told.Clear();
            for (int i = loose.Count - 1; i >= 0; i--)
            {
                var body = loose[i];
                string id = body.Id;
                var car = Traffic.Get(id);
                if (car == null) { Release(body); continue; }
                if (!crashes.TryGetValue(id, out var c)) crashes[id] = c = new CrashCar { Id = id };
                if (fresh.Remove(body))
                {
                    var b = CarCatalog.ProxyBoxes[body.Model];
                    Traffic.Loosen(id, b[0]);
                    c.Body = body;
                    c.HasRest = false;
                    c.Blows = 0;
                    c.Record.Hit(0); // (its clock starts; the blow itself is measured a moment later)
                    body.Record = c.Record;
                }
                Vector3 v = body.Body.linearVelocity;
                Traffic.MoveBody(id, PoseOf(body.Body.position, body.Body.rotation), -v.x, v.z);
                foreach (var blow in body.Blows) Struck(c, body, blow);
                body.Blows.Clear();
                if (!body.Settled || c.Record.SinceHit < 0.3) continue;
                c.HasRest = true;
                c.RestAt = body.Body.position;
                c.RestTurn = body.Body.rotation;
                c.RestPose = car.Pose;
                var end = CrashDead != null && CrashDead(id) ? CrashEnd.Wreck : c.Record.End;
                Release(body);
                if (end == CrashEnd.DrivesOn) Traffic.Rejoin(id); else Traffic.Wreck(id);
                if (car.Crash == CrashState.Wreck) end = CrashEnd.Wreck; // (one that stood for good before it was hit)
                told.Add((new CrashReport { Id = id, At = c.RestAt, Damage = c.Record.Damage }, end));
            }

            // dents: one upload a frame, the rest of the work is on a worker
            bool upload = true;
            crashIds.Clear();
            foreach (var kv in crashes)
            {
                var c = kv.Value;
                if (c.Dents != null && c.Dents.Pump(upload)) upload = false;
                // an unharmed car back in its lane is an ordinary car again
                if (c.Dents == null && c.Body == null && !c.Moved && c.Record.Damage <= 0 && c.Frame >= 0 && Traffic.Get(c.Id)?.Crash == CrashState.None) crashIds.Add(c.Id);
            }
            foreach (string id in crashIds) crashes.Remove(id);
            ThinDents();

            for (int i = 0; i < told.Count; i++)
            {
                var (report, end) = told[i];
                if (end.HasValue) CrashSettled?.Invoke(report.Id, end.Value);
                else Crashed?.Invoke(report);
            }
        }

        void Struck(CrashCar c, CrashBody body, in CrashBody.Blow blow)
        {
            // a truck's body takes less harm from the same change of speed, which it hardly ever sees
            c.Record.Hit(blow.DeltaV, body.Model == CarCatalog.Tolvan ? 0.6 : 1);
            if (blow.DeltaV >= CarDents.LeastDeltaV)
            {
                c.Dents ??= new CarDents(body.Model, Quality.ToString().ToUpperInvariant());
                c.Dents.Add(CarDents.Hit(blow.LocalPoint, blow.LocalNormal, blow.DeltaV, ++crashSerial));
            }
            told.Add((new CrashReport
            {
                Id = c.Id, By = blow.By, DeltaV = blow.DeltaV, Damage = c.Record.Damage, ByPlayer = blow.ByPlayer, AtFault = blow.AtFault, First = c.Blows++ == 0,
                At = blow.At, LocalPoint = blow.LocalPoint, LocalNormal = blow.LocalNormal,
            }, null));
        }

        /// <summary>The most dented meshes at once on a tier (each about 1.5 MB).</summary>
        public static int MaxDented(Quality quality) => quality == Quality.High ? 14 : quality == Quality.Medium ? 9 : quality == Quality.Low ? 5 : 3;

        /// <summary>Over the tier's number the farthest car out of sight loses its dents.</summary>
        void ThinDents()
        {
            int count = 0;
            CrashCar far = null;
            double most = 40;
            foreach (var c in crashes.Values)
            {
                if (c.Dents == null) continue;
                count++;
                var car = Traffic.Get(c.Id);
                if (car == null || c.Dents.Busy || adapter.Visible(car.Pose) == true) continue;
                double d = Math.Sqrt((car.Pose.X - observerX) * (car.Pose.X - observerX) + (car.Pose.Z - observerZ) * (car.Pose.Z - observerZ));
                if (d > most) { most = d; far = c; }
            }
            if (count <= MaxDented(Quality) || far == null) return;
            far.Dents.Dispose();
            far.Dents = null;
        }

        void Watch()
        {
            if (watched == origin) return;
            if (watched != null) watched.Shifted -= ShiftCrashes;
            watched = origin;
            if (watched != null) watched.Shifted += ShiftCrashes;
        }

        void ShiftCrashes(Vector3 delta)
        {
            foreach (var kv in proxies) kv.Value.Crash.Shift(delta);
            foreach (var c in crashes.Values) { c.RestAt += delta; c.At += delta; c.Last += delta; c.RoadFor += delta; c.RoadAt += delta; }
        }

        TrafficPose PoseOf(Vector3 at, Quaternion turn)
        {
            double wx = at.x, wy = at.y, wz = at.z;
            if (origin != null) origin.ToWorld(at, out wx, out wy, out wz);
            Vector3 f = turn * Vector3.forward;
            // (upright on its nose it has no heading: its roof's side then)
            if (f.x * f.x + f.z * f.z < 0.04f) f = turn * Vector3.up;
            return new TrafficPose(-wx, wz, Math.Atan2(-f.x, f.z), wy);
        }

        Vector3 EngineAt(in TrafficPose pose)
        {
            double y = pose.HasY ? pose.Y : 0;
            return origin != null ? origin.ToEngine(-pose.X, y, pose.Z) : new Vector3((float)-pose.X, (float)y, (float)pose.Z);
        }

        // ---- drawing -----------------------------------------------------------------------------------------------------------------

        /// <summary>A car driving itself back into its lane between two sim steps: along its arc, backwards when it is in reverse.</summary>
        void CarryBack(TrafficCar car, CarView v, out double x, out double z, out double yaw)
        {
            double t = Math.Min(SimTime - v.Stamped, 0.3), travel = car.ReturnSpeed * car.ReturnGear * t;
            double half = v.Wheelbase / 2, turn = travel * v.Curvature, mid = v.Yaw + turn / 2;
            double rx = v.X - Math.Sin(v.Yaw) * half + Math.Sin(mid) * travel, rz = v.Z - Math.Cos(v.Yaw) * half + Math.Cos(mid) * travel;
            yaw = v.Yaw + turn;
            x = rx + Math.Sin(yaw) * half;
            z = rz + Math.Cos(yaw) * half;
        }

        const float EaseSeconds = 0.14f;

        /// <summary>
        /// Where a struck car is drawn: its body while it is loose, where it came to rest as a wreck, on the ground under it while it drives
        /// itself back (a kerb, a verge), and its lane pose again after. A change from one to the next is eased, never jumped.
        /// </summary>
        void DrawCrashed(CrashCar c, TrafficCar car, CarView v, ref Vector3 p, ref Quaternion turn)
        {
            c.Frame = frame;
            var state = c.Body != null ? CrashState.Loose : car.Crash;
            if (state == CrashState.None && !c.Moved) { c.At = p; c.Turn = turn; c.Shown = state; return; }
            if (state == CrashState.Loose && c.Body != null) c.Body.Drawn(StepAlpha, out c.At, out c.Turn);
            else if (c.HasRest && state == CrashState.Wreck && Same(car.Pose, c.RestPose)) { c.At = c.RestAt; c.Turn = c.RestTurn; }
            else if (state != CrashState.None) OnTheRoad(c, p, turn, CarCatalog.ModelOf(car));
            else { c.At = p; c.Turn = turn; }

            float dt = (float)(SimTime - c.DrawnAt);
            if (state != c.Shown && state != CrashState.Loose && dt < 0.25f)
            {
                c.Off = c.Last + c.Speed * dt - c.At;
                c.OffTurn = c.LastTurn * Quaternion.Inverse(c.Turn);
            }
            else if (state != c.Shown || dt >= 0.25f) { c.Off = Vector3.zero; c.OffTurn = Quaternion.identity; }
            else if (dt > 0f)
            {
                float keep = Mathf.Exp(-dt / EaseSeconds);
                c.Off *= keep;
                c.OffTurn = Quaternion.Slerp(Quaternion.identity, c.OffTurn, keep);
            }
            p = c.At + c.Off;
            turn = c.OffTurn * c.Turn;
            if (dt > 1e-4f) c.Speed = dt < 0.25f && state != CrashState.Wreck ? (p - c.Last) / dt : Vector3.zero;
            c.Last = p;
            c.LastTurn = turn;
            c.DrawnAt = SimTime;
            c.Shown = state;
            c.Moved = state != CrashState.None || c.Off.sqrMagnitude > 1e-5f || Quaternion.Angle(c.OffTurn, Quaternion.identity) > 0.1f;
            // its lane view starts from where the car is when it is an ordinary one again
            if (state != CrashState.None) v.BodyReady = false;
        }

        static bool Same(in TrafficPose a, in TrafficPose b) => Math.Abs(a.X - b.X) + Math.Abs(a.Z - b.Z) < 0.01 && Math.Abs(a.Yaw - b.Yaw) < 0.005;

        const int RoadMask = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask & ~PhysicsLayers.StreetSolidMask;

        /// <summary>The car on the ground under its wheels; asked again only when it has moved.</summary>
        void OnTheRoad(CrashCar c, Vector3 p, Quaternion turn, int model)
        {
            float yaw = turn.eulerAngles.y;
            if (float.IsNaN(c.RoadYaw) || (p - c.RoadFor).sqrMagnitude > 1e-4f || Mathf.Abs(Mathf.DeltaAngle(yaw, c.RoadYaw)) > 0.1f)
            {
                c.RoadFor = p;
                c.RoadYaw = yaw;
                var b = CarCatalog.ProxyBoxes[model];
                float side = b[0] / 2f - 0.15f, half = b[2] * 0.29f, fall = 0f;
                float[] h = wheelHeights;
                for (int i = 0; i < 4; i++)
                {
                    Vector3 from = p + turn * new Vector3((i & 1) == 0 ? side : -side, 0.9f, b[3] + ((i & 2) == 0 ? half : -half));
                    h[i] = Physics.Raycast(from, Vector3.down, out RaycastHit hit, 2.4f, RoadMask, QueryTriggerInteraction.Ignore) ? hit.point.y : p.y;
                    fall += h[i] / 4f;
                }
                float pitch = Mathf.Atan2((h[2] + h[3] - h[0] - h[1]) / 2f, 2f * half) * Mathf.Rad2Deg;
                float roll = Mathf.Atan2((h[0] + h[2] - h[1] - h[3]) / 2f, 2f * side) * Mathf.Rad2Deg;
                c.RoadAt = new Vector3(p.x, fall, p.z);
                c.RoadTurn = turn * Quaternion.Euler(Mathf.Clamp(pitch, -20f, 20f), 0f, Mathf.Clamp(roll, -20f, 20f));
            }
            c.At = new Vector3(p.x, c.RoadAt.y, p.z);
            c.Turn = c.RoadTurn;
        }
        static readonly float[] wheelHeights = new float[4];

        /// <summary>A struck car's lamps: the driver on the brake while it slides; a wreck dark with its hazards on; one finding its way
        /// back into its lane shows its hazards too.</summary>
        static uint CrashLamps(CrashCar c, TrafficCar car, uint value)
        {
            const uint brake = 128u, hazards = CarCatalog.IndicatorLeft | CarCatalog.IndicatorRight;
            if (c.Body != null) return c.Body.Braking ? value | brake : value & ~brake;
            if (car.Crash == CrashState.Wreck) return value & ~brake | CarCatalog.LampsOff | hazards;
            if (car.Crash == CrashState.Returning) return (car.ReturnSpeed < 0.3 ? value | brake : value & ~brake) | hazards;
            return value;
        }

        // ---- the boxes ---------------------------------------------------------------------------------------------------------------

        /// <summary>Beside a loose car, however far from the player: solid, or the loose one would go through it.</summary>
        bool NearLoose(TrafficCar car)
        {
            foreach (var body in loose)
            {
                if (body.Id == car.Id) return true;
                Vector3 at = body.Body.position;
                double wx = at.x, wz = at.z;
                if (origin != null) origin.ToWorld(at, out wx, out _, out wz);
                if ((car.Pose.X + wx) * (car.Pose.X + wx) + (car.Pose.Z - wz) * (car.Pose.Z - wz) < 14 * 14) return true;
            }
            return false;
        }

        /// <summary>The box of a car with a body of its own, or of a struck car: true when it is placed here.</summary>
        bool PlaceCrashed(Proxy p, TrafficCar car)
        {
            if (p.Crash.State == CrashBody.Phase.Loose) return true;
            CrashCar c = car.Crash != CrashState.None && crashes.TryGetValue(car.Id, out var found) && found.Frame == frame ? found : null;
            if (p.Crash.State == CrashBody.Phase.Armed)
            {
                Place(car, c, out Vector3 at, out Quaternion turn);
                double speed = car.Crash == CrashState.Returning ? car.ReturnSpeed * car.ReturnGear : car.Crash == CrashState.Wreck ? 0 : car.Speed;
                p.Crash.Aim(at, turn, turn * Vector3.forward * (float)speed, (float)(-speed * car.Curvature));
                return true;
            }
            if (c == null) return false;
            p.Body.position = c.At;
            p.Body.rotation = c.Turn;
            return true;
        }

        /// <summary>Where a car is drawn now (its simulated place when it is not).</summary>
        void Place(TrafficCar car, CrashCar c, out Vector3 at, out Quaternion turn)
        {
            if (c != null) { at = c.At; turn = c.Turn; return; }
            if (views.TryGetValue(car.Id, out var v) && v.Visible && v.Stamp == frame) { v.Tf.GetPositionAndRotation(out at, out turn); return; }
            at = EngineAt(car.Pose);
            turn = Quaternion.Euler(0f, CityPlacement.YawDegrees(car.Pose.Yaw), 0f);
        }

        struct Striker { public Vector3 At, Speed; public Quaternion Turn; public float Half, HalfWidth, Centre; public CrashBody Own; }
        readonly List<Striker> strikers = new List<Striker>();
        readonly List<Proxy> wanted = new List<Proxy>();

        /// <summary>
        /// After the frame's boxes are placed: those a striker is about to hit get their body, the soonest first, up to the tier's number
        /// (the loose ones count); the rest are plain boxes again.
        /// </summary>
        void ArmCars()
        {
            strikers.Clear();
            if (CrashPhysics)
            {
                if (PlayerBody != null)
                    strikers.Add(new Striker { At = PlayerBody.transform.position, Turn = PlayerBody.transform.rotation, Speed = PlayerBody.linearVelocity, Half = (float)PlayerLengthM / 2f, HalfWidth = (float)PlayerWidthM / 2f });
                foreach (var car in PlayerCar.Active)
                {
                    if (car == null || car.Rig == null || car.Rig.Body == null || car.Rig.Body == PlayerBody || car.Rig.Body.isKinematic) continue;
                    Vector3 v = car.Rig.Body.linearVelocity;
                    if (v.sqrMagnitude < 0.25f) continue;
                    strikers.Add(new Striker { At = car.Rig.Body.position, Turn = car.Rig.Body.rotation, Speed = v, Half = car.Data.DimensionsM.z / 2f, HalfWidth = car.BodyWidthM / 2f });
                }
                foreach (var body in loose)
                {
                    var b = CarCatalog.ProxyBoxes[body.Model];
                    strikers.Add(new Striker { At = body.Body.position, Turn = body.Body.rotation, Speed = body.Body.linearVelocity, Half = b[2] / 2f, HalfWidth = b[0] / 2f, Centre = b[3], Own = body });
                }
            }
            wanted.Clear();
            float now = Time.time;
            foreach (var kv in proxies)
            {
                var p = kv.Value;
                if (p.Crash.State == CrashBody.Phase.Loose) continue;
                if (strikers.Count > 0 && Traffic.Get(kv.Key) is TrafficCar car && Threatened(p, car, out float urgency)) { p.Crash.WantedAt = now; p.Crash.Urgency = urgency; wanted.Add(p); }
                else if (p.Crash.State == CrashBody.Phase.Armed && CrashPhysics && now - p.Crash.WantedAt < 0.4f) { p.Crash.Urgency = 100f; wanted.Add(p); }
                else Release(p.Crash);
            }
            int room = Math.Max(0, CrashRules.MaxBodies(Quality) - loose.Count);
            if (wanted.Count > room) wanted.Sort((a, b) => a.Crash.Urgency.CompareTo(b.Crash.Urgency));
            for (int i = 0; i < wanted.Count; i++)
            {
                var p = wanted[i];
                if (i >= room) { Release(p.Crash); continue; }
                if (p.Crash.State == CrashBody.Phase.Armed) continue;
                string id = IdOf(p);
                var car = Traffic.Get(id);
                CrashCar c = car.Crash != CrashState.None && crashes.TryGetValue(id, out var found) && found.Frame == frame ? found : null;
                Place(car, c, out Vector3 at, out Quaternion turn);
                p.Crash.Arm(id, p.Model, MassOf(p.Model), at, turn, c != null && turn.x * turn.x + turn.z * turn.z > 0.07f);
                double speed = car.Crash == CrashState.Returning ? car.ReturnSpeed * car.ReturnGear : car.Crash == CrashState.Wreck ? 0 : car.Speed;
                p.Crash.Aim(at, turn, turn * Vector3.forward * (float)speed, (float)(-speed * car.Curvature));
            }
            CrashBodies = loose.Count + Math.Min(room, wanted.Count);
            CrashBodiesPeak = Math.Max(CrashBodiesPeak, CrashBodies);
        }

        string IdOf(Proxy p)
        {
            foreach (var kv in proxies) if (kv.Value == p) return kv.Key;
            return null;
        }

        /// <summary>Is a striker about to reach this car (<see cref="CrashRules.Arms"/>)? And how soon.</summary>
        bool Threatened(Proxy p, TrafficCar car, out float urgency)
        {
            urgency = float.PositiveInfinity;
            var b = CarCatalog.ProxyBoxes[p.Model];
            Vector3 at = p.Body.position;
            Quaternion turn = p.Body.rotation;
            double speed = car.Crash == CrashState.Returning ? car.ReturnSpeed * car.ReturnGear : car.Crash == CrashState.Wreck ? 0 : car.Speed;
            Vector3 v = turn * Vector3.forward * (float)speed;
            bool any = false;
            foreach (var s in strikers)
            {
                Vector3 d = at - s.At;
                float reach = s.Half + b[2] / 2f + 1f, off = d.x * d.x + d.z * d.z;
                Vector3 meet = s.Speed - v;
                float most = reach + Mathf.Max((float)CrashRules.ArmGap, meet.magnitude * (float)CrashRules.ArmTime);
                if (off > most * most || Mathf.Abs(d.y) > 4f) continue;
                float gap = Gap(s.At, s.Turn, s.Half, s.HalfWidth, s.Centre, at, turn, b[2] / 2f, b[0] / 2f, b[3]);
                float soon = Gap(s.At + s.Speed * 0.1f, s.Turn, s.Half, s.HalfWidth, s.Centre, at + v * 0.1f, turn, b[2] / 2f, b[0] / 2f, b[3]);
                float closing = (gap - soon) * 10f;
                if (closing < 0.05f && gap > 0.3f || !CrashRules.Arms(gap, closing)) continue;
                any = true;
                urgency = Mathf.Min(urgency, Mathf.Max(0f, gap) / Mathf.Max(0.5f, closing));
            }
            return any;
        }

        /// <summary>How far apart two boxes on the ground are (m; below 0 they overlap), by their own axes: never more than the true gap.</summary>
        static float Gap(Vector3 a, Quaternion ta, float la, float wa, float ca, Vector3 b, Quaternion tb, float lb, float wb, float cb)
        {
            Vector3 fa = ta * Vector3.forward, fb = tb * Vector3.forward;
            fa.y = fb.y = 0f;
            fa.Normalize(); fb.Normalize();
            Vector3 d = b + fb * cb - a - fa * ca;
            float worst = float.NegativeInfinity;
            for (int i = 0; i < 4; i++)
            {
                Vector3 n = i == 0 ? fa : i == 1 ? new Vector3(fa.z, 0f, -fa.x) : i == 2 ? fb : new Vector3(fb.z, 0f, -fb.x);
                float ra = Mathf.Abs(Vector3.Dot(n, fa)) * la + Mathf.Abs(n.x * fa.z - n.z * fa.x) * wa;
                float rb = Mathf.Abs(Vector3.Dot(n, fb)) * lb + Mathf.Abs(n.x * fb.z - n.z * fb.x) * wb;
                worst = Mathf.Max(worst, Mathf.Abs(Vector3.Dot(n, d)) - ra - rb);
            }
            return worst;
        }

        // ---- what the kit asks -------------------------------------------------------------------------------------------------------

        static readonly Collider[] inWay = new Collider[1];

        /// <summary>May a struck car stand at <paramref name="pose"/> on its way back to its lane: nothing solid there but the road.</summary>
        bool CrashFits(TrafficCar car, TrafficPose pose)
        {
            var b = CarCatalog.ProxyBoxes[CarCatalog.ModelOf(car)];
            Vector3 at = EngineAt(pose);
            var turn = Quaternion.Euler(0f, CityPlacement.YawDegrees(pose.Yaw), 0f);
            const float over = 0.4f; // over kerbs and slopes
            float height = b[1] - over;
            return Physics.OverlapBoxNonAlloc(at + turn * new Vector3(0f, over + height / 2f, b[3]), new Vector3(b[0] / 2f, height / 2f, b[2] / 2f), inWay, turn,
                Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore) == 0;
        }

        bool CrashRolls(TrafficCar car) =>
            !(crashes.TryGetValue(car.Id, out var c) && c.Record.OnItsSide) && !(CrashDead != null && CrashDead(car.Id));

        // ---- a car that leaves the traffic and comes back ------------------------------------------------------------------------------

        sealed class Kept { public string Id; public CrashRecord Record; public List<DentHit> Hits; }
        readonly List<Kept> kept = new List<Kept>();

        /// <summary>The dents and damage (0..1) of a car just taken out of the traffic (<see cref="Take"/>), for the car the host makes of it; false: it was never hit.</summary>
        public bool TakenDamage(string id, out double damage, out IReadOnlyList<DentHit> dents)
        {
            damage = 0;
            dents = null;
            foreach (var k in kept) if (k.Id == id) { damage = k.Record.Damage; dents = k.Hits; return true; }
            return false;
        }

        /// <summary>How a traffic car stands after its crashes: its damage (0..1), 0 for one never hit.</summary>
        public double CrashDamage(string id) => crashes.TryGetValue(id, out var c) ? c.Record.Damage : 0;
        /// <summary>Whether a dented mesh is drawn for the car (tests).</summary>
        public bool Dented(string id) => crashes.TryGetValue(id, out var c) && c.Dents != null && c.Dents.Mesh != null;

        void KeepCrash(string id)
        {
            if (!crashes.TryGetValue(id, out var c)) return;
            kept.RemoveAll(k => k.Id == id);
            kept.Add(new Kept { Id = id, Record = c.Record, Hits = c.Dents != null ? new List<DentHit>(c.Dents.Hits) : new List<DentHit>() });
            if (kept.Count > 32) kept.RemoveAt(0);
        }

        void RestoreCrash(string id)
        {
            int i = kept.FindIndex(k => k.Id == id);
            if (i < 0) return;
            var k = kept[i];
            kept.RemoveAt(i);
            var car = Traffic.Get(id);
            var c = new CrashCar { Id = id, Record = k.Record };
            if (k.Hits.Count > 0)
            {
                c.Dents = new CarDents(CarCatalog.ModelOf(car), Quality.ToString().ToUpperInvariant());
                foreach (var hit in k.Hits) c.Dents.Add(hit);
            }
            crashes[id] = c;
        }

        /// <summary>
        /// <see cref="Put"/> for a car that was in a crash and stands where no lane runs its way: it is the same car again where it stands,
        /// and drives itself back. Null when it never crashed or no lane is near.
        /// </summary>
        TrafficCar PutBack(string id, double x, double z, double yaw, double paint, string modelId)
        {
            if (!kept.Exists(k => k.Id == id)) return null;
            TrafficEdge best = null;
            double near = 14, s = 0;
            foreach (var lane in Traffic.Network.Lanes)
            {
                if (Traffic.Network.IsClosed(lane.Id)) continue;
                var arc = TrafficGraph.ProjectArc(lane, x, z);
                if (arc.Distance < near) { near = arc.Distance; best = lane; s = arc.S; }
            }
            var car = best != null ? Traffic.Spawn(best.Id, s, new SpawnOptions { Id = id, ModelId = modelId, Paint = paint, Speed = 0 }) : null;
            if (car == null) return null;
            takenModels.Remove(id);
            RestoreCrash(id);
            Traffic.Loosen(id, CarCatalog.ProxyBoxes[CarCatalog.ModelOf(car)][0]);
            Traffic.MoveBody(id, new TrafficPose(x, z, yaw), 0, 0);
            Traffic.Rejoin(id);
            return car;
        }

        void ForgetCrash(string id)
        {
            if (!crashes.TryGetValue(id, out var c)) return;
            c.Dents?.Dispose();
            crashes.Remove(id);
        }

        void EndCrashes()
        {
            if (watched != null) watched.Shifted -= ShiftCrashes;
            foreach (var c in crashes.Values) c.Dents?.Dispose();
            crashes.Clear();
            loose.Clear();
        }
    }
}
