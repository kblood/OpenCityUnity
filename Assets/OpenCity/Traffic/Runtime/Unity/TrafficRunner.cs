using System;
using System.Collections.Generic;
using System.Diagnostics;
using GameSystems.Traffic;
using OpenCity.City;
using OpenCity.CityData;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Traffic
{
    /// <summary>
    /// The city's traffic in Unity: GameSystems.Traffic (IDM, MOBIL, junction rules, actuated signals) on the export's lane graph, with the
    /// scheduler's three bands round the observer (near, visible, far), the quality tier's car budget, and cars drawn as pooled one-material
    /// renderers (the near mesh within <see cref="NearMeshMetres"/>, the 2k-triangle far mesh beyond) that the GPU Resident Drawer batches;
    /// paint, shade and brake lamps travel as the Renderer Shader User Value. Poses come from the sim at its band rates and the views
    /// extrapolate along the heading between them. Everything simulates in the JS frame (right-handed, +z south; Unity x is -x).
    /// </summary>
    public sealed partial class TrafficRunner : MonoBehaviour
    {
        public const double NearMeshMetres = 38, NearMeshHysteresis = 6;
        /// <summary>
        /// Proxy colliders for the cars near a driven car sit on the player car's own layer, 8 "Vehicle" (<see cref="PhysicsLayers.Vehicle"/>):
        /// the player car's wheel and impact rays, the chase camera's sweep and the head lamp pool all skip that layer, so a proxy is never
        /// mistaken for ground, and the layer collides with itself in the physics matrix, so the chassis still meets the proxies.
        /// </summary>
        public const int ProxyLayer = PhysicsLayers.Vehicle;
        public const double ProxyMetres = 24;
        public const float CarLengthM = 4.5f, CarWidthM = 1.9f, CarHeightM = 1.45f;

        /// <summary>
        /// <paramref name="car"/>'s footprint by its model (CarCatalog.ProxyBoxes), in the JS frame: its centre (<paramref name="x"/>,
        /// <paramref name="z"/>, off the pose where the box is not centred, as the 7.6 m truck's), <paramref name="length"/> and
        /// <paramref name="width"/> (m). The old three are the one 4.5 x 1.9 m car box.
        /// </summary>
        public static void Footprint(TrafficCar car, out double x, out double z, out double length, out double width)
        {
            var b = CarCatalog.ProxyBoxes[CarCatalog.ModelOf(car)];
            length = b[2];
            width = b[0];
            x = car.Pose.X + Math.Sin(car.Pose.Yaw) * b[3];
            z = car.Pose.Z + Math.Cos(car.Pose.Yaw) * b[3];
        }
        public Transform observer;
        /// <summary>
        /// The camera the player sees through. With one, a car "is visible" as the browser's createVisibility (src/game/city/life.js) has it:
        /// within 8 m, or inside the camera's horizontal field of view plus 0.23 rad; the sim spawns cars only where the player does not
        /// look. Without one, the disc of <see cref="VisibleRadius"/> m round the observer (the headless reference's rule,
        /// tools/real-traffic-sim.mjs).
        /// </summary>
        public Camera View;
        public const double VisibleRadius = 60;
        public FloatingOrigin origin;
        public double Density = 1;
        public double TimeScale = 1;
        /// <summary>Run on the game clock (Time.deltaTime, so Time.captureFramerate in tests) instead of the wall clock.</summary>
        public bool GameClock;
        /// <summary>Hide the car views (CPU measure of the sim alone).</summary>
        public bool DrawCars = true, DrawSignals = true;
        /// <summary>
        /// The car the player drives, if any: it enters the sim's spatial hash as the browser's "player-car" obstacle (OpenCity
        /// src/game/city/life.js), so traffic brakes behind it, steers round it and honks, and the actuated signals detect it. Cars within
        /// <see cref="ProxyMetres"/> of it get a kinematic box collider so it cannot drive through them.
        /// </summary>
        public Rigidbody PlayerBody;
        public double PlayerLengthM = 4.4;
        /// <summary>The player vehicle's width (m): a car's four corners go into the spatial hash too (<see cref="Corners"/>).</summary>
        public double PlayerWidthM = 1.8;
        /// <summary>Whom the proxies stand round while <see cref="PlayerBody"/> is null: the player on foot, so cars are solid to him
        /// too (null: no proxies on foot).</summary>
        public Transform ProxyFocus;
        /// <summary>Whether walkers are on a junction's crossings now (life.js adapter.crossing): its cars wait at the line.</summary>
        public Func<string, bool> Crossing;
        /// <summary>Whether a walker is on the crossing a car taking this way (a connector) cuts: only that movement waits (null: <see cref="Crossing"/>).</summary>
        public Func<string, TrafficEdge, bool> CrossingWay;
        /// <summary>Per-frame times go to <see cref="FrameMs"/> and <see cref="TickMs"/>; off in a game that runs for hours.</summary>
        public bool Record = true;
        public int Honks;
        /// <summary>A traffic car left the traffic (its id is free for another car): the id.</summary>
        public event Action<string> Despawned;
        /// <summary>The nearest traffic car's centre distance to the player car this frame (m), infinity when none is near.</summary>
        public double NearestToPlayerM { get; private set; } = double.PositiveInfinity;
        public int ProxiesLive => proxies.Count;

        public TrafficSystem Traffic { get; private set; }
        public LaneGraph Graph { get; private set; }
        public SignalHeads Signals { get; private set; }
        public Quality Quality { get; private set; } = Quality.Medium;
        public double SimTime { get; private set; }
        public int Drawn, DrawnFar, Steps;
        /// <summary>Time of this component's Update (scheduler tick, car views, signal faces) per frame, in ms.</summary>
        public readonly List<float> FrameMs = new List<float>();
        public readonly List<float> TickMs = new List<float>();
        public int RedLightRuns, Entries, StuckSeen;

        SimulationScheduler scheduler;
        readonly SchedulerContext context = new SchedulerContext { Active = true, Ambient = true };
        readonly Dictionary<string, CarView> views = new Dictionary<string, CarView>();
        readonly Stack<CarView> pool = new Stack<CarView>();
        readonly List<string> gone = new List<string>();
        readonly Dictionary<string, Proxy> proxies = new Dictionary<string, Proxy>();
        readonly Stack<Proxy> proxyPool = new Stack<Proxy>();
        SpatialAgent playerAgent;
        int frame;
        Transform root;
        Vector3 observerEngine;
        double observerX, observerZ;

        sealed class Proxy
        {
            public GameObject Go;
            public Transform Tf;
            public Rigidbody Body;
            public BoxCollider Box;
            public int Stamp, Model = -1;
            /// <summary>BACKLOG 80: its dynamic side, when a hit is near or has happened (TrafficRunner.Crash.cs).</summary>
            public CrashBody Crash;
        }

        sealed class NearAdapter : TrafficAdapter
        {
            public TrafficRunner Owner;
            public override bool Crossing(string intersectionId) => Owner != null && Owner.Crossing != null && Owner.Crossing(intersectionId);
            public override bool Crossing(string intersectionId, TrafficEdge way) => Owner != null && Owner.CrossingWay != null ? Owner.CrossingWay(intersectionId, way) : Crossing(intersectionId);
            public override void Emit(string name, TrafficCar car, string reason = null)
            {
                if (Owner == null) return;
                if (name == "traffic:honk") Owner.Honks++;
                else if (name == "traffic:despawned" && car != null) { Owner.ForgetCrash(car.Id); Owner.Despawned?.Invoke(car.Id); }
            }
            /// <summary>BACKLOG 80: whether a struck car that drives itself back into its lane may stand there (walls, trees, people), and
            /// whether a wreck can be rolled to the kerb (not one on its side, or burning).</summary>
            public override bool Fits(TrafficCar car, TrafficPose pose) => Owner == null || Owner.CrashFits(car, pose);
            public override bool Rolls(TrafficCar car) => Owner == null || Owner.CrashRolls(car);
            /// <summary>BACKLOG 82: a parked car pulls out into traffic (the GameSystems hook, HIGH and MEDIUM, at most every 80 s).</summary>
            public override bool? PullOut(double observerX, double observerZ) => Owner?.PullOut?.Invoke();
            /// <summary>BACKLOG 24: the model's driving (catalog.js TRAFFIC_PROFILES via CarCatalog.ProfileOf): the truck long and slow,
            /// the saloon smooth, the sports car quick; the old three the default. The kit asks once, when it spawns the car.</summary>
            public override TrafficProfile Profile(TrafficCar car) => Profiles[CarCatalog.ModelOf(car)];
            static readonly TrafficProfile[] Profiles = MakeProfiles();
            static TrafficProfile[] MakeProfiles()
            {
                var list = new TrafficProfile[CarCatalog.Models.Length];
                for (int i = 0; i < list.Length; i++) list[i] = CarCatalog.ProfileOf(i);
                return list;
            }
            public double X, Z, Radius = VisibleRadius;
            /// <summary>The view in the JS frame (position, horizontal facing, half the horizontal field of view plus the browser's margin).</summary>
            public bool HasView;
            public double ViewX, ViewZ, ViewDirX, ViewDirZ, ViewCos;
            public override bool? Visible(TrafficPose pose)
            {
                if (!HasView) return Math.Sqrt((pose.X - X) * (pose.X - X) + (pose.Z - Z) * (pose.Z - Z)) < Radius;
                double dx = pose.X - ViewX, dz = pose.Z - ViewZ;
                double length = Math.Sqrt(dx * dx + dz * dz);
                if (length < 8) return true;
                double facing = Math.Sqrt(ViewDirX * ViewDirX + ViewDirZ * ViewDirZ);
                return dx * ViewDirX + dz * ViewDirZ >= ViewCos * length * facing;
            }
        }

        /// <summary>The browser's createVisibility on <see cref="View"/>, in the JS frame (x mirrored).</summary>
        void SyncView()
        {
            adapter.HasView = View != null;
            if (View == null) return;
            var t = View.transform;
            double wx, wz;
            if (origin != null) origin.ToWorld(t.position, out wx, out _, out wz); else { wx = t.position.x; wz = t.position.z; }
            Vector3 f = t.forward;
            adapter.ViewX = -wx;
            adapter.ViewZ = wz;
            adapter.ViewDirX = -f.x;
            adapter.ViewDirZ = f.z;
            double horizontal = 2 * Math.Atan(Math.Tan(View.fieldOfView * Mathf.Deg2Rad / 2) * View.aspect);
            adapter.ViewCos = Math.Cos(horizontal / 2 + 0.23);
        }
        NearAdapter adapter;

        sealed class CarView
        {
            public GameObject Go;
            public Transform Tf;
            public MeshFilter Filter;
            public MeshRenderer Renderer;
            public int Model = -1, Lod = -1, Stamp;
            /// <summary>The car's own dented mesh, while it draws one (BACKLOG 80).</summary>
            public Mesh Dented;
            public double X, Z, Yaw, Stamped, Speed, Accel, Curvature, Wheelbase;
            /// <summary>Last drawn rear axle and heading (JS frame) and when, for the slip metric.</summary>
            public double RearX, RearZ, DrawnYaw, DrawnAt = double.NaN;
            /// <summary>The drawn body: its rear axle and heading (JS frame), following the sim's body (see <see cref="Follow"/>).</summary>
            public double BodyX, BodyZ, BodyYaw;
            public bool BodyReady;
            public uint Value = uint.MaxValue;
            public bool Visible;
            /// <summary>The indicators it shows (GameSystems TurnSignals), held until <see cref="SignalUntil"/> once they stop.</summary>
            public TurnSignal Signal;
            public double SignalUntil;
            /// <summary>The police light bar (a child, made the first time the view draws a police car).</summary>
            public GameObject Bar;
            public MeshFilter BarFilter;
            public MeshRenderer BarRenderer;
            public int BarModel = -1;
            public uint BarValue = uint.MaxValue;
        }

        /// <summary>
        /// Cars move as kinematic bicycles (GameSystems.Traffic TrafficSystemOptions.Bicycle, set before <see cref="Begin"/>): bounded
        /// steering, steer rate and braking, no sideways motion; they brake for people in the lane and only steer round at low speed.
        /// </summary>
        public bool Bicycle = true;

        /// <summary>
        /// A left-turner may turn on its axis's through green when nothing comes the other way (GameSystems.Traffic
        /// TrafficSystemOptions.PermittedLefts, set before <see cref="Begin"/>; only with <see cref="Bicycle"/> bodies, and only where the
        /// opposite approach has one lane at a limit of at most 13.5 m/s, else the left stays on its arrow).
        /// </summary>
        public bool PermittedLefts = true;

        /// <summary>
        /// The top speed (m/s) and acceleration (m/s²) a permitted left times the player's vehicle with (TrafficSystemOptions.PlayerTop /
        /// PlayerAccel, set before <see cref="Begin"/>): the fastest vehicle the player may drive, a motorcycle floored (about 52 m/s,
        /// 8 m/s²), so a left never pulls out in front of one coming the other way, wrong way or from a standstill.
        /// </summary>
        public double PlayerTopMps = 52, PlayerAccelMps2 = 8;

        /// <summary>
        /// The drawn cars' worst sideways slip this session: the rear axle's velocity across the heading (m/s), over the cars drawn with the
        /// near mesh, frame to frame. A car body's rear axle only rolls along its heading, so this stays ~0; sliding cars show up here.
        /// </summary>
        public double MaxLateralSlip { get; private set; }
        public string MaxLateralSlipCar { get; private set; }
        public long SlipSamples { get; private set; }
        public const double SlipWheelbase = 2.68;

        /// <summary>The timing of the signals (set before <see cref="Begin"/>; null: the kit's own).</summary>
        public ActuatedOptions SignalTiming;

        public bool Begin(LaneGraph graph, long seed, Quality quality)
        {
            Graph = graph;
            adapter = new NearAdapter { Owner = this };
            scheduler = new SimulationScheduler();
            Traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = graph, Scheduler = scheduler, Random = TrafficRun.Lcg(seed), ParallelSpacing = 0, GroupedJunctions = true,
                SignalControl = "actuated", Signals = SignalTiming, Adapter = adapter, Bicycle = Bicycle,
                // a left turner may go on the through green when nothing is coming the other way (a gap of 4.5 s or more)
                PermittedLefts = PermittedLefts, PlayerTop = PlayerTopMps, PlayerAccel = PlayerAccelMps2,
            });
            SetQuality(quality);
            root = new GameObject("Traffic").transform;
            root.SetParent(transform, false);
            Signals = new SignalHeads();
            Signals.Build(graph, Traffic, root);
            return true;
        }

        public void SetQuality(Quality q)
        {
            Quality = q;
            if (Traffic != null) Traffic.SetQuality(q);
        }

        public TrafficQualityConfig Config => TrafficQualityConfig.For(Quality);

        /// <summary>The observer in the JS frame.</summary>
        public void Observer(out double jsX, out double jsZ)
        {
            jsX = observerX;
            jsZ = observerZ;
        }

        /// <summary>The last frame's whole update and the simulation tick in it (ms).</summary>
        public double LastMs { get; private set; }
        public double LastTickMs { get; private set; }

        void Update()
        {
            if (Traffic == null || observer == null || Time.timeScale <= 0f) return; // paused: the sim clock is not Time.time
            var sw = Stopwatch.StartNew();
            observerEngine = observer.position;
            double wx, wy, wz;
            if (origin != null) origin.ToWorld(observerEngine, out wx, out wy, out wz); else { wx = observerEngine.x; wz = observerEngine.z; }
            observerX = -wx;
            observerZ = wz;
            adapter.X = observerX;
            adapter.Z = observerZ;
            SimTime += Math.Min(GameClock ? Time.deltaTime : Time.unscaledDeltaTime, 0.1) * TimeScale;
            context.ObserverX = observerX;
            context.ObserverZ = observerZ;
            context.Density = Density;
            SyncView();
            SyncPlayer();
            HoldLaneChanges();
            ReleaseAlarmed();
            CrashSync();
            var tick = Stopwatch.StartNew();
            scheduler.Tick(SimTime, context);
            double tickMs = tick.Elapsed.TotalMilliseconds;
            Steps++;
            if (DrawCars) UpdateViews(); else HideAll();
            UpdateProxies();
            ArmCars();
            if (DrawSignals) Signals.Update(Traffic, observerX, observerZ);
            LastMs = sw.Elapsed.TotalMilliseconds;
            LastTickMs = tickMs;
            if (!Record) return;
            FrameMs.Add((float)LastMs);
            TickMs.Add((float)tickMs);
        }

        /// <summary>Runs the sim ahead without drawing (cars spawn at their band rates, signals cycle): the scene's warm-up.</summary>
        public void FastForward(double seconds)
        {
            Observer(out double ox, out double oz);
            if (observer != null && origin != null) { origin.ToWorld(observer.position, out double wx, out _, out double wz); ox = -wx; oz = wz; observerX = ox; observerZ = oz; }
            adapter.X = observerX;
            adapter.Z = observerZ;
            context.ObserverX = observerX;
            context.ObserverZ = observerZ;
            context.Density = Density;
            SyncView();
            double end = SimTime + seconds;
            while (SimTime < end) { SimTime += 0.05; scheduler.Tick(SimTime, context); }
        }

        /// <summary>The player car as the sim's "player-car" obstacle (life.js: kind, obstacle, pose, speed), in the JS frame.</summary>
        void SyncPlayer()
        {
            if (PlayerBody == null)
            {
                if (playerAgent != null) { scheduler.Spatial.Remove(playerAgent.Id); playerAgent = null; }
                ClearCorners();
                return;
            }
            var t = PlayerBody.transform;
            double wx, wz;
            if (origin != null) { origin.ToWorld(t.position, out wx, out _, out wz); } else { wx = t.position.x; wz = t.position.z; }
            Vector3 f = t.forward;
            double yaw = Math.Atan2(-f.x, f.z);
            Vector3 v = PlayerBody.linearVelocity;
            double speed = Math.Sqrt(v.x * v.x + v.z * v.z);
            if (playerAgent == null) playerAgent = new SpatialAgent { Id = "player-car", Kind = "player-car", Obstacle = true, Length = PlayerLengthM };
            playerAgent.Length = PlayerLengthM;
            // with its width the kit sees it by its outline (a motorcycle's nose and tail, not just its centre)
            playerAgent.Width = PlayerWidthM;
            playerAgent.Pose = new TrafficPose(-wx, wz, yaw);
            playerAgent.Speed = speed;
            playerAgent.Stationary = speed < 0.3;
            scheduler.Spatial.Set(playerAgent.Id, playerAgent.Pose.X, playerAgent.Pose.Z, playerAgent);
            if (PlayerWidthM < CornerMinWidthM) { ClearCorners(); return; }
            var points = Corners(-wx, wz, yaw, PlayerLengthM, PlayerWidthM);
            for (int i = 0; i < 4; i++)
            {
                if (corners[i] == null) corners[i] = new SpatialAgent { Id = "player-car:corner" + i, Kind = "player-car-corner", Obstacle = true, Length = CornerLengthM };
                corners[i].Pose = new TrafficPose(points[i].x, points[i].y, yaw);
                corners[i].Speed = speed;
                corners[i].Stationary = speed < 0.3;
                scheduler.Spatial.Set(corners[i].Id, points[i].x, points[i].y, corners[i]);
            }
        }

        /// <summary>
        /// The kit's drivers look for an obstacle's centre within 2.05 m of their own line, so a player car that stands at an angle (half
        /// way round a turn) put its nose in a passing car's way 2.7 m from its centre, and the car drove into it. Its corners, a little
        /// inside the body so a car at the kerb does not stop the lane beside it, go into the hash as obstacles of their own. Across the
        /// car they sit a further <see cref="CornerSideInsetM"/> in: a point gets the centre test (2.05 m), half a metre wider than the
        /// test of the car's own outline (<see cref="TrafficSystem.HalfWidth"/> + <see cref="TrafficSystem.PassClearance"/>), so with
        /// it a corner of a car lying along the lane reaches exactly as far into the lane beside as the outline does (turned across it,
        /// a little further). A box truck parked at the kerb, its body 2.87 m off the lane's line, stopped a car passing it for good.
        /// </summary>
        public static Vector2[] Corners(double x, double z, double yaw, double length, double width)
        {
            double sin = Math.Sin(yaw), cos = Math.Cos(yaw), a = length / 2 - CornerInsetM, b = Math.Max(0, width / 2 - CornerInsetM - CornerSideInsetM);
            var at = new Vector2[4];
            int i = 0;
            foreach (double f in new[] { a, -a })
                foreach (double r in new[] { b, -b })
                    at[i++] = new Vector2((float)(x + sin * f + cos * r), (float)(z + cos * f - sin * r));
            return at;
        }

        public const double CornerInsetM = 0.35, CornerLengthM = 0.4, CornerMinWidthM = 1.2;
        /// <summary>The kit's centre test (2.05 m) less its outline test (0.95 + 0.6 m), less the corner's own inset: 0.15 m.</summary>
        public const double CornerSideInsetM = TrafficSystem.PlayerPath - (TrafficSystem.HalfWidth + TrafficSystem.PassClearance) - CornerInsetM;
        readonly SpatialAgent[] corners = new SpatialAgent[4];

        void ClearCorners()
        {
            for (int i = 0; i < 4; i++)
                if (corners[i] != null) { scheduler.Spatial.Remove(corners[i].Id); corners[i] = null; }
        }

        /// <summary>Lane shooting: the seconds a driver near a gunshot runs signals and ignores yields (then drives on, still fleeing).</summary>
        public const double PanicSeconds = 6, FleeSeconds = 12;
        readonly Dictionary<string, (double until, CriminalState state)> alarmed = new Dictionary<string, (double, CriminalState)>();
        /// <summary>Drivers who heard a gunshot so far (each counted once per panic).</summary>
        public int Alarmed { get; private set; }
        public int Panicking => alarmed.Count;

        /// <summary>
        /// Lane shooting (BACKLOG 10; full driver reactions are BACKLOG 12): civilian drivers within <paramref name="radius"/> metres of
        /// a gunshot at engine point <paramref name="at"/> speed away from the player (GameSystems.Traffic React "flee": a route
        /// away, a higher desired speed) and for <see cref="PanicSeconds"/> run red lights and ignore yields (a reckless
        /// CriminalState). Returns how many drivers reacted.
        /// </summary>
        public int Alarm(Vector3 at, float radius)
        {
            if (Traffic == null) return 0;
            double wx, wz;
            if (origin != null) origin.ToWorld(at, out wx, out _, out wz); else { wx = at.x; wz = at.z; }
            double x = -wx, z = wz, r2 = (double)radius * radius;
            var hit = new List<TrafficCar>();
            foreach (var car in Traffic.Cars)
            {
                if (car.Role != "civilian" || car.Stationary || car.Abandoning) continue;
                if (car.Criminal != null && !alarmed.ContainsKey(car.Id)) continue; // somebody else's
                double dx = car.Pose.X - x, dz = car.Pose.Z - z;
                if (dx * dx + dz * dz <= r2) hit.Add(car);
            }
            foreach (var car in hit)
            {
                if (!Traffic.React(car.Id, "flee", FleeSeconds)) continue;
                if (!alarmed.TryGetValue(car.Id, out var held))
                {
                    held.state = new CriminalState { Pace = 1.3, Reckless = true };
                    Traffic.SetCriminal(car.Id, held.state);
                    Alarmed++;
                }
                alarmed[car.Id] = (SimTime + PanicSeconds, held.state);
            }
            return hit.Count;
        }

        /// <summary>One driver speeds away from the player for <paramref name="seconds"/> s (React "flee"); <paramref name="reckless"/>:
        /// for <see cref="PanicSeconds"/> he runs red lights too, as the alarm's drivers do. False when there is no such civilian.</summary>
        public bool Flee(string id, double seconds, bool reckless)
        {
            if (Traffic == null || !Traffic.React(id, "flee", seconds)) return false;
            if (!reckless) return true;
            var car = Traffic.Get(id);
            if (car == null || car.Criminal != null && !alarmed.ContainsKey(id)) return true;
            if (!alarmed.TryGetValue(id, out var held))
            {
                held.state = new CriminalState { Pace = 1.3, Reckless = true };
                Traffic.SetCriminal(id, held.state);
                Alarmed++;
            }
            alarmed[id] = (SimTime + PanicSeconds, held.state);
            return true;
        }

        /// <summary>A car back into the traffic (the opposite of <see cref="Take"/>): id <paramref name="id"/> (a car taken with
        /// <see cref="Take"/> comes back as the model it was; another id picks its model by its serial and lane), paint
        /// <paramref name="paint"/>, on the open lane nearest engine point <paramref name="at"/> that runs within 60 degrees of
        /// <paramref name="rotation"/>'s heading and lies within <paramref name="reach"/> m; null when there is none.</summary>
        /// <param name="kerb">BACKLOG 82: it stands where it is, off the lane's line, and pulls out from there (kept there while halted);
        /// false: put on the line (a car that drives on pulls over to it, blinking).</param>
        /// <param name="modelId">The car's model (<see cref="CarCatalog.Models"/>); null: the one it was taken as, else by its serial.</param>
        public TrafficCar Put(string id, Vector3 at, Quaternion rotation, double paint, double speed, double reach = 4.5, bool kerb = false, string modelId = null)
        {
            if (Traffic == null || Traffic.Get(id) != null) return null;
            if (modelId == null) takenModels.TryGetValue(id, out modelId);
            double wx = at.x, wz = at.z;
            if (origin != null) origin.ToWorld(at, out wx, out _, out wz);
            double x = -wx, z = wz;
            double yaw = CityPlacement.JsYawFromDegrees(rotation.eulerAngles.y);
            TrafficEdge best = null;
            double bestS = 0, bestD = reach;
            foreach (var lane in Traffic.Network.Lanes)
            {
                if (Traffic.Network.IsClosed(lane.Id)) continue;
                var arc = TrafficGraph.ProjectArc(lane, x, z);
                if (arc.Distance >= bestD) continue;
                double turn = Math.Abs(Math.IEEERemainder(arc.Yaw - yaw, 2 * Math.PI));
                if (turn > Math.PI / 3) continue;
                best = lane;
                bestS = arc.S;
                bestD = arc.Distance;
            }
            // a car that was in a crash stands anywhere, any way round: it drives itself back into a lane (BACKLOG 80)
            if (best == null) return PutBack(id, x, z, yaw, paint, modelId);
            // how far it stands off the lane's line, + right (TurnSignals.LaneOffset): it is put there and steers back onto the line,
            // its indicator on until it is there (BACKLOG 82)
            var line = TrafficGraph.SampleArc(best, bestS);
            double lateral = (x - line.X) * -Math.Cos(line.Yaw) + (z - line.Z) * Math.Sin(line.Yaw);
            var car = Traffic.Spawn(best.Id, bestS, new SpawnOptions { Id = id, ModelId = modelId, Paint = paint, Speed = Math.Max(0, speed), Lateral = lateral, HoldOffset = kerb });
            if (car != null) { takenModels.Remove(id); RestoreCrash(id); }
            return car;
        }

        /// <summary>The model each car taken out of the traffic was (<see cref="Take"/>), for <see cref="Put"/>: its roll depends on the
        /// lane's district, so a car put back elsewhere would otherwise change. Only the last <see cref="TakenKept"/> taken are kept
        /// (a car kept by the player or blown up is never put back), the oldest forgotten first.</summary>
        readonly Dictionary<string, string> takenModels = new Dictionary<string, string>();
        readonly Queue<string> takenOrder = new Queue<string>();
        const int TakenKept = 64;

        void RememberTaken(string id, string modelId)
        {
            if (!takenModels.ContainsKey(id)) takenOrder.Enqueue(id);
            takenModels[id] = modelId;
            // ids put back are gone from the map already; the queue drops them as it comes to them
            while (takenModels.Count > TakenKept || takenOrder.Count > 2 * TakenKept)
            {
                string old = takenOrder.Dequeue();
                if (!takenOrder.Contains(old)) takenModels.Remove(old);
            }
        }

        readonly List<string> released = new List<string>();

        void ReleaseAlarmed()
        {
            if (alarmed.Count == 0) return;
            released.Clear();
            foreach (var kv in alarmed)
            {
                var car = Traffic.Get(kv.Key);
                if (car == null || car.Criminal != kv.Value.state) { released.Add(kv.Key); continue; }
                if (SimTime < kv.Value.until) continue;
                Traffic.SetCriminal(kv.Key, null);
                released.Add(kv.Key);
            }
            foreach (var id in released) alarmed.Remove(id);
        }

        /// <summary>
        /// The kit's drivers look for other traffic before they change lanes, not for the player's vehicle or one that stands there, and
        /// drove sideways into it: no car changes lanes while one of those is beside it, close ahead, or coming up behind.
        /// </summary>
        void HoldLaneChanges()
        {
            foreach (var car in Traffic.Cars)
            {
                if (car.ChangeAt > SimTime + 0.25) continue;
                bool beside = playerAgent != null && InNextLane(car, playerAgent);
                if (!beside)
                    foreach (var agent in agents.Values)
                        if (agent.Kind == "parked" && InNextLane(car, agent)) { beside = true; break; }
                if (beside) car.ChangeAt = SimTime + 0.5;
            }
        }

        static bool InNextLane(TrafficCar car, SpatialAgent other)
        {
            double dx = other.Pose.X - car.Pose.X, dz = other.Pose.Z - car.Pose.Z;
            if (Math.Abs(dx) > 60 || Math.Abs(dz) > 60) return false;
            double sin = Math.Sin(car.Pose.Yaw), cos = Math.Cos(car.Pose.Yaw);
            double ahead = dx * sin + dz * cos, side = Math.Abs(dx * cos - dz * sin), closing = other.Speed - car.Speed;
            return side > 1 && side < 5.5 && ahead < 12 + 2.5 * Math.Max(0, -closing) && ahead > -8 - 2.5 * Math.Max(0, closing);
        }

        readonly Dictionary<string, SpatialAgent> agents = new Dictionary<string, SpatialAgent>();
        public int AgentCount => agents.Count;
        /// <summary>What the host put in the hash (<see cref="SetAgent"/>): the player on foot, walkers on the carriageway, standing
        /// vehicles ("parked"). Read-only; not while SetAgent runs.</summary>
        public IEnumerable<SpatialAgent> Agents => agents.Values;

        /// <summary>
        /// Something else on the street the traffic must not drive into, at a JS pose: kind "player" (on foot: cars brake and honk),
        /// "pedestrian" (a walker on the carriageway) or "parked" (a standing vehicle), as life.js puts them in the spatial hash.
        /// Set again to move it; <see cref="RemoveAgent"/> when it is gone.
        /// </summary>
        public void SetAgent(string id, string kind, double jsX, double jsZ, double jsYaw, double speed, double length)
        {
            if (!agents.TryGetValue(id, out var a)) agents[id] = a = new SpatialAgent { Id = id, Obstacle = true };
            a.Kind = kind;
            a.Length = length;
            a.Pose = new TrafficPose(jsX, jsZ, jsYaw);
            a.Speed = speed;
            a.Stationary = speed < 0.3;
            scheduler.Spatial.Set(id, jsX, jsZ, a);
        }

        public void RemoveAgent(string id)
        {
            if (agents.Remove(id)) scheduler.Spatial.Remove(id);
        }

        /// <summary>The traffic car nearest an engine point, its centre distance in <paramref name="metres"/>; null without cars.</summary>
        public TrafficCar Nearest(Vector3 engine, out double metres)
        {
            double wx = engine.x, wz = engine.z;
            if (origin != null) origin.ToWorld(engine, out wx, out _, out wz);
            TrafficCar best = null;
            metres = double.PositiveInfinity;
            foreach (var car in Traffic.Cars)
            {
                double d = Math.Sqrt((car.Pose.X + wx) * (car.Pose.X + wx) + (car.Pose.Z - wz) * (car.Pose.Z - wz));
                if (d < metres) { metres = d; best = car; }
            }
            return best;
        }

        /// <summary>A traffic car's place in the engine frame (road height), as it is drawn when it is drawn (the view runs a little
        /// ahead of the sim's last pose).</summary>
        public void EnginePose(TrafficCar car, out Vector3 position, out Quaternion rotation)
        {
            if (views.TryGetValue(car.Id, out var v) && v.Visible)
            {
                position = v.Tf.position;
                rotation = v.Tf.rotation;
                return;
            }
            var pose = car.Pose;
            double y = pose.HasY ? pose.Y : 0;
            position = origin != null ? origin.ToEngine(-pose.X, y, pose.Z) : new Vector3((float)-pose.X, (float)y, (float)pose.Z);
            rotation = Quaternion.Euler(0f, CityPlacement.YawDegrees(pose.Yaw), 0f);
        }

        /// <summary>Takes one car out of the traffic for good (the player stole it): out of the sim, and its view and proxy go at
        /// once. Its place (<see cref="EnginePose"/>) and speed (m/s) as it left; false when there is no such car.</summary>
        public bool Take(string id, out Vector3 position, out Quaternion rotation, out double speed)
        {
            position = default;
            rotation = Quaternion.identity;
            speed = 0;
            var car = Traffic?.Get(id);
            if (car == null) return false;
            EnginePose(car, out position, out rotation);
            speed = car.Speed;
            RememberTaken(id, CarCatalog.Models[CarCatalog.ModelOf(car)]);
            KeepCrash(id);
            Traffic.Remove(id, "carjack");
            if (views.TryGetValue(id, out var v)) { views.Remove(id); Hide(v); pool.Push(v); }
            if (proxies.TryGetValue(id, out var p)) { proxies.Remove(id); Drop(p); }
            return true;
        }

        /// <summary>Kinematic box colliders on the cars within <see cref="ProxyMetres"/> of the player's car, or of
        /// <see cref="ProxyFocus"/> while there is none.</summary>
        void UpdateProxies()
        {
            NearestToPlayerM = double.PositiveInfinity;
            if (PlayerBody == null && ProxyFocus == null && loose.Count == 0)
            {
                if (proxies.Count > 0) foreach (var kv in proxies) Drop(kv.Value);
                proxies.Clear();
                return;
            }
            double px, pz;
            if (PlayerBody != null) { px = playerAgent.Pose.X; pz = playerAgent.Pose.Z; }
            else if (ProxyFocus == null) { px = observerX; pz = observerZ; }
            else
            {
                Vector3 at = ProxyFocus.position;
                px = at.x; pz = at.z;
                if (origin != null) origin.ToWorld(at, out px, out _, out pz);
                px = -px;
            }
            foreach (var car in Traffic.Cars)
            {
                var pose = car.Pose;
                double d = Math.Sqrt((pose.X - px) * (pose.X - px) + (pose.Z - pz) * (pose.Z - pz));
                if (d < NearestToPlayerM) NearestToPlayerM = d;
                if (d > ProxyMetres && !NearLoose(car)) continue;
                if (!proxies.TryGetValue(car.Id, out var p)) proxies[car.Id] = p = NewProxy();
                p.Stamp = frame;
                int model = CarCatalog.ModelOf(car);
                if (model != p.Model) Fit(p, model);
                if (PlaceCrashed(p, car)) continue;
                double y = pose.HasY ? pose.Y : 0;
                var pos = origin != null ? origin.ToEngine(-pose.X, y, pose.Z) : new Vector3((float)-pose.X, (float)y, (float)pose.Z);
                p.Body.position = pos;
                p.Body.rotation = Quaternion.Euler(0f, CityPlacement.YawDegrees(pose.Yaw), 0f);
            }
            gone.Clear();
            foreach (var kv in proxies) if (kv.Value.Stamp != frame) gone.Add(kv.Key);
            foreach (string id in gone) { var p = proxies[id]; proxies.Remove(id); Drop(p); }
        }

        Proxy NewProxy()
        {
            if (proxyPool.Count > 0) { var reuse = proxyPool.Pop(); reuse.Go.SetActive(true); return reuse; }
            var go = new GameObject("Car proxy") { layer = ProxyLayer };
            go.transform.SetParent(root, false);
            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(CarWidthM, CarHeightM, CarLengthM);
            box.center = new Vector3(0f, CarHeightM * 0.5f, 0f);
            var body = go.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.None;
            var p = new Proxy { Go = go, Tf = go.transform, Body = body, Box = box };
            p.Crash = go.AddComponent<CrashBody>();
            p.Crash.Init(this, p.Tf, body, box);
            return p;
        }

        /// <summary>The proxy's box to <paramref name="model"/>'s size (CarCatalog.ProxyBoxes), standing on the ground: the old three
        /// keep the one car box, the truck is a 7.6 m x 3.4 m wall.</summary>
        static void Fit(Proxy p, int model)
        {
            var b = CarCatalog.ProxyBoxes[model];
            p.Box.size = new Vector3(b[0], b[1], b[2]);
            p.Box.center = new Vector3(0f, b[1] * 0.5f, b[3]);
            p.Model = model;
        }

        void Drop(Proxy p)
        {
            Release(p.Crash);
            p.Go.SetActive(false);
            proxyPool.Push(p);
        }

        void HideAll()
        {
            foreach (var kv in views) Hide(kv.Value);
            Drawn = DrawnFar = 0;
        }

        void Hide(CarView v)
        {
            if (v.Visible) { v.Go.SetActive(false); v.Visible = false; }
        }

        /// <summary>How much farther than the tier's draw radius a police car is drawn (m).</summary>
        public const double PoliceDrawExtra = 32;

        /// <summary>
        /// BACKLOG 82: how long (s) a traffic car's indicators keep blinking after what set them ended: a car that slips back onto its
        /// line in a moment (one without a body pulls out in half a second) still blinks a couple of times.
        /// </summary>
        public const double SignalHold = 1.2;

        /// <summary>The indicators a drawn car shows: GameSystems TurnSignals, held <see cref="SignalHold"/> s once they stop.</summary>
        TurnSignal SignalOf(TrafficCar car, CarView v)
        {
            var signal = TurnSignals.Of(Traffic, car);
            if (signal != TurnSignal.None) { v.Signal = signal; v.SignalUntil = SimTime + SignalHold; }
            else if (SimTime >= v.SignalUntil) v.Signal = TurnSignal.None;
            return v.Signal;
        }

        /// <summary>The indicators car <paramref name="id"/> shows now (None when it is not drawn).</summary>
        public TurnSignal Showing(string id) => views.TryGetValue(id, out var v) && v.Visible && v.Stamp == frame ? v.Signal : TurnSignal.None;

        /// <summary>Where <paramref name="car"/>'s indicators are in their blink this frame (lit below 0.5; CarCatalog.BlinkPhase).</summary>
        public static double BlinkPhase(TrafficCar car) => CarCatalog.BlinkPhase(Time.time, CarCatalog.IsPolice(car.Role) ? 0 : CarCatalog.ShadeOf(car.Id));

        /// <summary>
        /// BACKLOG 82: a parked car near the player pulls out into traffic: the host takes it off its slot and <see cref="Join"/>s it.
        /// True: one did; false: none could (asked again in 8 s); null: the host has no parked cars.
        /// </summary>
        public Func<bool?> PullOut;
        public int PullOuts { get; private set; }

        /// <summary>How long (s) a parked car that joins the traffic waits at the kerb, blinking, before it pulls out.</summary>
        public const double PullOutWait = 2.5;

        /// <summary>
        /// A parked car joins the traffic where it stands (engine point <paramref name="at"/>, facing <paramref name="rotation"/>): a car of
        /// catalogue <paramref name="model"/> and paint <paramref name="paint"/> (0..7) on the open lane beside it, held at the kerb for
        /// <see cref="PullOutWait"/> s with its indicator on, then pulling out. Null when no lane runs its way within <paramref name="reach"/> m.
        /// </summary>
        public TrafficCar Join(Vector3 at, Quaternion rotation, int model, int paint, double reach = 6)
        {
            if (Traffic == null || model < 0 || model >= CarCatalog.Models.Length) return null;
            // a free serial past the traffic's own; the car keeps its model by its ModelId (CarCatalog.ModelOf reads that first)
            string id = null;
            for (int k = 0; k < 64 && id == null; k++)
            {
                string next = "traffic-" + (1000000 + joinSerial++);
                if (Traffic.Get(next) == null) id = next;
            }
            if (id == null) return null;
            var car = Put(id, at, rotation, (paint + 0.5) / CarCatalog.Paints, 0, reach, true, CarCatalog.Models[model]);
            if (car == null) return null;
            Traffic.Halt(car.Id, PullOutWait);
            PullOuts++;
            return car;
        }
        int joinSerial;

        void UpdateViews()
        {
            frame++;
            double draw = Config.Draw;
            int drawn = 0, far = 0;
            foreach (var car in Traffic.Cars)
            {
                var pose = car.Pose;
                double dx = pose.X - observerX, dz = pose.Z - observerZ;
                double d = Math.Sqrt(dx * dx + dz * dz);
                // a police car is drawn past the tier's radius, as far as the police keep it (PoliceHost: the tier's outer ring + 30 m):
                // a unit coming with its bar flashing must be seen before it is on top of the player (MINIMAL draws 54 m)
                if (d > (CarCatalog.IsPolice(car.Role) ? draw + PoliceDrawExtra : draw)) continue;
                if (!views.TryGetValue(car.Id, out var v)) views[car.Id] = v = Spawn();
                v.Stamp = frame;
                // a fresh pose from the sim: re-anchor, then extrapolate along the heading at the car's speed
                if (v.X != pose.X || v.Z != pose.Z || v.Yaw != pose.Yaw)
                {
                    v.X = pose.X; v.Z = pose.Z; v.Yaw = pose.Yaw; v.Stamped = SimTime; v.Speed = car.Speed;
                    v.Accel = car.Body ? car.Accel : 0; v.Curvature = car.Body ? car.Curvature : 0; v.Wheelbase = car.Wheelbase > 0.5 ? car.Wheelbase : SlipWheelbase;
                }
                var crash = crashes.Count > 0 && crashes.TryGetValue(car.Id, out var struck) ? struck : null;
                double x, z, yaw;
                if (crash != null && car.Crash == CrashState.Returning) CarryBack(car, v, out x, out z, out yaw);
                else Carry(v, Math.Min(SimTime - v.Stamped, 0.3), out x, out z, out yaw);
                if (Bicycle && car.Crash == CrashState.None) Follow(v, ref x, ref z, ref yaw);
                bool police = CarCatalog.IsPolice(car.Role);
                int model = CarCatalog.ModelOf(car);
                Mesh dented = crash?.Dents?.Mesh;
                int lod = dented != null ? 0 : d > (v.Lod == 0 ? NearMeshMetres + NearMeshHysteresis : NearMeshMetres - NearMeshHysteresis) ? 1 : 0;
                if (model != v.Model || lod != v.Lod || dented != v.Dented)
                {
                    var mesh = dented != null ? dented : TrafficMeshes.Car(model, lod);
                    if (mesh == null) continue;
                    v.Filter.sharedMesh = mesh;
                    v.Model = model;
                    v.Lod = lod;
                    v.Dented = dented;
                }
                uint value = CarCatalog.Pack(CarCatalog.PaintOf(car.Paint, car.Role), police ? 0 : CarCatalog.ShadeOf(car.Id), car.Braking || car.Speed < 0.3);
                value |= CarCatalog.PackSignal(SignalOf(car, v));
                if (crash != null) value = CrashLamps(crash, car, value);
                if (value != v.Value) { v.Renderer.SetShaderUserValue(value); v.Value = value; }
                if (police) LightBar(v, model, CarCatalog.Flashing(car.Role));
                else if (v.Bar != null && v.Bar.activeSelf) v.Bar.SetActive(false);
                double y = pose.HasY ? pose.Y : 0;
                var p = origin != null ? origin.ToEngine(-x, y, z) : new Vector3((float)-x, (float)y, (float)z);
                var turned = Quaternion.Euler(0f, CityPlacement.YawDegrees(yaw), 0f);
                if (crash != null) DrawCrashed(crash, car, v, ref p, ref turned);
                v.Tf.SetPositionAndRotation(p, turned);
                if (!v.Visible) { v.Go.SetActive(true); v.Visible = true; }
                if (crash == null || !crash.Moved) MeasureSlip(car, v, x, z, yaw, lod == 0);
                else v.DrawnAt = double.NaN;
                drawn++;
                if (lod == 1) far++;
            }
            Drawn = drawn;
            DrawnFar = far;
            gone.Clear();
            foreach (var kv in views) if (kv.Value.Stamp != frame) gone.Add(kv.Key);
            foreach (string id in gone)
            {
                var v = views[id];
                views.Remove(id);
                Hide(v);
                pool.Push(v);
            }
        }

        /// <summary>A police car's light bar on its view: shown, on the model's roof, flashing while <paramref name="lights"/>.</summary>
        static void LightBar(CarView v, int model, bool lights)
        {
            if (v.Bar == null)
            {
                v.Bar = new GameObject("LightBar");
                v.Bar.transform.SetParent(v.Tf, false);
                v.BarFilter = v.Bar.AddComponent<MeshFilter>();
                v.BarRenderer = v.Bar.AddComponent<MeshRenderer>();
                v.BarRenderer.sharedMaterial = TrafficMeshes.CarMaterial;
                v.BarRenderer.shadowCastingMode = ShadowCastingMode.Off;
                v.BarRenderer.lightProbeUsage = LightProbeUsage.Off;
                v.BarRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
            if (v.BarModel != model)
            {
                var mesh = TrafficMeshes.LightBar(model);
                if (mesh == null) return;
                v.BarFilter.sharedMesh = mesh;
                v.BarModel = model;
            }
            uint value = lights ? CarCatalog.LightsBit : 0u;
            if (value != v.BarValue) { v.BarRenderer.SetShaderUserValue(value); v.BarValue = value; }
            if (!v.Bar.activeSelf) v.Bar.SetActive(true);
        }

        /// <summary>
        /// A car's view between sim steps: its body carried on along the arc it was turning on (the step's curvature), at its speed and
        /// acceleration, never past where a braking car comes to rest. The rear axle rolls along the heading; the centre leads it by half a
        /// wheelbase, as the kit's body step has it.
        /// </summary>
        static void Carry(CarView v, double t, out double x, out double z, out double yaw)
        {
            double travel = v.Speed * t + 0.5 * v.Accel * t * t;
            if (v.Accel < 0 && v.Speed > 0) travel = Math.Min(travel, v.Speed * v.Speed / (-2 * v.Accel));
            travel = Math.Max(0, travel);
            double half = v.Wheelbase / 2, turn = travel * v.Curvature, mid = v.Yaw + turn / 2;
            double rx = v.X - Math.Sin(v.Yaw) * half + Math.Sin(mid) * travel, rz = v.Z - Math.Cos(v.Yaw) * half + Math.Cos(mid) * travel;
            yaw = v.Yaw + turn;
            x = rx + Math.Sin(yaw) * half;
            z = rz + Math.Cos(yaw) * half;
        }

        /// <summary>Drawn bodies put back on their car's sim pose (spawned, or more than <see cref="FollowSnapM"/> away).</summary>
        public int ViewSnaps { get; private set; }
        public const double FollowSnapM = 3, FollowLookM = 3, FollowMinRadiusM = 4.5;

        /// <summary>
        /// The drawn body follows the sim's carried-on pose as a car of its own: its rear axle rolls along its heading to where the target's
        /// rear axle is along it, turning by pure pursuit onto the target's line (curvature bounded by the tightest turn). So a correction
        /// between sim steps is steered out, never slid out; a stopped target stops it.
        /// </summary>
        void Follow(CarView v, ref double x, ref double z, ref double yaw)
        {
            double half = v.Wheelbase / 2;
            double tx = x - Math.Sin(yaw) * half, tz = z - Math.Cos(yaw) * half;
            if (!v.BodyReady || Math.Sqrt((tx - v.BodyX) * (tx - v.BodyX) + (tz - v.BodyZ) * (tz - v.BodyZ)) > FollowSnapM ||
                Math.Abs(Math.Atan2(Math.Sin(yaw - v.BodyYaw), Math.Cos(yaw - v.BodyYaw))) > 0.8)
            {
                if (v.BodyReady) ViewSnaps++;
                v.BodyX = tx; v.BodyZ = tz; v.BodyYaw = yaw; v.BodyReady = true;
                return;
            }
            double fx = Math.Sin(v.BodyYaw), fz = Math.Cos(v.BodyYaw);
            double travel = (tx - v.BodyX) * fx + (tz - v.BodyZ) * fz;
            if (travel < -1e-6)
            {
                // backing off (a standoff with the player's vehicle): straight back along the heading
                v.BodyX += fx * travel;
                v.BodyZ += fz * travel;
            }
            else if (travel > 1e-6)
            {
                double cx = tx + Math.Sin(yaw) * FollowLookM - v.BodyX, cz = tz + Math.Cos(yaw) * FollowLookM - v.BodyZ;
                double side = cx * fz - cz * fx, d2 = Math.Max(0.3, cx * cx + cz * cz);
                double curvature = Math.Max(-1 / FollowMinRadiusM, Math.Min(1 / FollowMinRadiusM, 2 * side / d2));
                double turn = travel * curvature, mid = v.BodyYaw + turn / 2;
                v.BodyX += Math.Sin(mid) * travel;
                v.BodyZ += Math.Cos(mid) * travel;
                v.BodyYaw += turn;
            }
            yaw = v.BodyYaw;
            x = v.BodyX + Math.Sin(yaw) * half;
            z = v.BodyZ + Math.Cos(yaw) * half;
        }

        /// <summary>The rear axle's velocity across the heading since the last frame this car was drawn (see <see cref="MaxLateralSlip"/>).</summary>
        void MeasureSlip(TrafficCar car, CarView v, double x, double z, double yaw, bool near)
        {
            double half = (v.Wheelbase > 0.5 ? v.Wheelbase : SlipWheelbase) / 2;
            double rx = x - Math.Sin(yaw) * half, rz = z - Math.Cos(yaw) * half;
            double now = SimTime, dt = now - v.DrawnAt;
            if (near && dt > 1e-4 && dt < 0.25)
            {
                double dx = rx - v.RearX, dz = rz - v.RearZ;
                if (dx * dx + dz * dz < 9)
                {
                    double mid = v.DrawnYaw + Math.Atan2(Math.Sin(yaw - v.DrawnYaw), Math.Cos(yaw - v.DrawnYaw)) / 2;
                    double slip = Math.Abs(dx * Math.Cos(mid) - dz * Math.Sin(mid)) / dt;
                    SlipSamples++;
                    if (slip > MaxLateralSlip) { MaxLateralSlip = slip; MaxLateralSlipCar = car.Id + " on " + car.Edge; }
                }
            }
            v.RearX = rx; v.RearZ = rz; v.DrawnYaw = yaw; v.DrawnAt = near ? now : double.NaN;
        }

        CarView Spawn()
        {
            if (pool.Count > 0) { var reuse = pool.Pop(); reuse.Value = uint.MaxValue; reuse.Model = reuse.Lod = -1; reuse.Dented = null; reuse.Stamped = double.NegativeInfinity; reuse.DrawnAt = double.NaN; reuse.X = double.NaN; reuse.BodyReady = false; reuse.Signal = TurnSignal.None; reuse.SignalUntil = 0; return reuse; }
            var go = new GameObject("Car");
            go.transform.SetParent(root, false);
            var v = new CarView { Go = go, Tf = go.transform, Filter = go.AddComponent<MeshFilter>(), Renderer = go.AddComponent<MeshRenderer>(), X = double.NaN, Visible = true };
            v.Renderer.sharedMaterial = TrafficMeshes.CarMaterial;
            v.Renderer.shadowCastingMode = ShadowCastingMode.On;
            v.Renderer.receiveShadows = true;
            v.Renderer.lightProbeUsage = LightProbeUsage.Off;
            v.Renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return v;
        }

        void OnDestroy()
        {
            EndCrashes();
            Traffic?.Dispose();
            scheduler?.Dispose();
        }
    }
}
