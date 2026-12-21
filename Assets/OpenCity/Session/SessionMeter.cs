using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GameSystems.Traffic;
using OpenCity.City;
using OpenCity.Look;
using OpenCity.Smoke;
using OpenCity.Traffic;
using OpenCity.Vehicles;
using Unity.Profiling;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// What the session smokes record every frame: frame, main-thread, render-thread and GPU times per phase, memory, errors and exceptions
    /// in the log, the traffic's footprints against the player's vehicle, traffic cars that stand too long, and the city's
    /// tiles near the player that were not there yet.
    /// </summary>
    [DefaultExecutionOrder(3000)]
    public sealed class SessionMeter : MonoBehaviour
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        /// <summary>A traffic car that has not moved 2 m in this long (s) is stuck (a long red and its queue are well under it).</summary>
        public const double StuckSeconds = 150;
        /// <summary>Tiles whose bounds come within this of the player must be there (m).</summary>
        public const float StreamMetres = 200f;

        public sealed class Times { public readonly List<double> Frame = new List<double>(), Main = new List<double>(), Render = new List<double>(), Gpu = new List<double>(); }

        public PlaySession Session;
        public string Phase { get; private set; } = "start";
        public readonly List<string> Order = new List<string>();
        public readonly Dictionary<string, Times> Phases = new Dictionary<string, Times>();
        /// <summary>The first traffic cars that stood 60 s, and what their junction showed then.</summary>
        public readonly List<string> LongWaits = new List<string>();
        readonly HashSet<string> told = new HashSet<string>();
        /// <summary>A car at its line on its own green that nothing keeps out of the junction is a green hold after this long (s).</summary>
        public const double GreenHoldSeconds = 8;
        /// <summary>
        /// The first traffic cars that stood at their line through <see cref="GreenHoldSeconds"/> of their own green with nothing in the way
        /// their road ahead checks (TrafficSystem.HoldReason: no car in the box across them, room on the exit, no walker hold), and what their
        /// junction showed then: the green-light stall. A car braking for a walker right in front of it can still show here (that is
        /// not a road-ahead hold), so read the walkers in the line.
        /// </summary>
        public readonly List<string> GreenHolds = new List<string>();
        /// <summary>All green holds of the session (<see cref="GreenHolds"/> keeps only the first 8).</summary>
        public int GreenHoldCount { get; private set; }
        readonly Dictionary<string, double> greenSince = new Dictionary<string, double>();
        readonly HashSet<string> greenTold = new HashSet<string>(), greenGone = new HashSet<string>();
        // when each car at its line on its green last had no hold reason
        readonly Dictionary<string, double> greenFree = new Dictionary<string, double>();
        /// <summary>A hold reason shorter than this (s) does not restart a car's green-hold clock (a one-frame flicker).</summary>
        public const double GreenHoldGrace = 1;

        /// <summary>
        /// A standing car whose near side comes this close to a lane's line (m) stands in that lane: the kit's drivers stop for an
        /// obstacle's centre within 2.05 m of their line (TrafficSystem), and a car is 1.9 m wide, so 2.05 - 0.95 (lane polish-4).
        /// </summary>
        public const double InTheLane = 1.1;

        /// <summary>
        /// Whether a standing car at JS (<paramref name="x"/>, <paramref name="z"/>), <paramref name="halfWidth"/> m to each side of its
        /// centre, is in the way of a traffic car <paramref name="s"/> m along <paramref name="lane"/>: on that lane ahead of it, or on
        /// <paramref name="next"/> (the connector it takes next, may be null), its near side within <see cref="InTheLane"/> of the line.
        /// </summary>
        public static bool InTheWay(TrafficEdge lane, double s, TrafficEdge next, double x, double z, double halfWidth)
        {
            if (lane != null)
            {
                var on = TrafficGraph.ProjectArc(lane, x, z);
                if (on.S > s && on.Distance - halfWidth < InTheLane) return true;
            }
            return next != null && TrafficGraph.ProjectArc(next, x, z).Distance - halfWidth < InTheLane;
        }

        readonly List<(double x, double z, double yaw, double width, double length)> parkedNear = new List<(double, double, double, double, double)>();

        /// <summary>What a standing traffic car's junction shows: its signal's interval and green, walkers on its crossings.</summary>
        string Waiting(GameSystems.Traffic.TrafficCar car)
        {
            var roads = Session.Runner.Traffic.Network;
            var edge = roads.Edge(car.Edge);
            if (edge == null) return "no edge";
            string at = edge.IsLane ? (edge.Next.Count > 0 ? roads.Edge(edge.Next[0])?.Intersection : null) : edge.Intersection;
            if (at == null) return "no junction ahead";
            var turn = car.Route.Count > 1 ? roads.Edge(car.Route[1]) : null;
            string signal = Session.Runner.Traffic.Phase(at) is GameSystems.Traffic.SignalState p ? string.Format(Inv, "{0} green {1} for {2}", p.Interval, p.Green, turn?.Group) : "no signal";
            int walkers = 0, still = 0;
            var stillAt = new System.Text.StringBuilder();
            foreach (var w in Session.Crowd.OnStreet)
                if (w.Crossing == at)
                {
                    walkers++;
                    if (w.Speed >= 0.3) continue;
                    if (still++ < 4) stillAt.Append(string.Format(Inv, " ({0:0.0}, {1:0.0})", w.X, w.Z));
                }
            var shared = Session.Crowd.City?.Signals.Shared;
            if (shared != null) stillAt.Append(string.Format(Inv, "; walk {0}, gap {1}, busy {2}", shared.Walk.TryGetValue(at, out var walk) ? walk.X + "/" + walk.Z : "-", shared.Yield.Contains(at), shared.Busy.Contains(at)));
            int ahead = 0, parked = 0;
            foreach (var other in Session.Runner.Traffic.Cars) if (other.Edge == car.Edge && other.S > car.S) ahead++;
            // lane polish-4: and the parked cars in its way, which are not traffic: the "parked" agents StreetLife puts in the hash
            // (a left car, a reacting driver's car, a real parked car pushed off its slot), which the drivers stop for, and a drawn
            // kerb car reaching into the lane
            foreach (var agent in Session.Runner.Agents)
                if (agent.Kind == "parked" && InTheWay(edge, car.S, turn, agent.Pose.X, agent.Pose.Z, TrafficRunner.CarWidthM / 2)) parked++;
            if (Session.Parked != null)
            {
                Session.Parked.Footprints(parkedNear);
                foreach (var c in parkedNear) if (InTheWay(edge, car.S, turn, c.x, c.z, c.width / 2)) parked++;
            }
            stillAt.Append(Controller(at));
            if (Session.Street.Heads != null) stillAt.Append("; pedestrian heads ").Append(Session.Street.Heads.Describe(at));
            // what held the car itself (lane car-models): its model, a halt, its gate, a blocker it waits to pass
            double now = Session.Runner.SimTime;
            stillAt.Append(string.Format(Inv, "; model {0}, halt {1}, held {2}, gate {3}, blocked {4}, pass {5}, abandoning {6}, standoff {7}",
                OpenCity.Traffic.CarCatalog.Models[OpenCity.Traffic.CarCatalog.ModelOf(car)],
                car.HaltUntil > now ? string.Format(Inv, "{0:0} s left", car.HaltUntil - now) : "-",
                car.HeldUntil > now ? string.Format(Inv, "{0:0} s left", car.HeldUntil - now) : "-",
                car.Gate ?? "-", car.Blocked, car.Pass?.Obstacle?.Id ?? "-", car.Abandoning,
                // a standoff with the player's vehicle (it holds until he goes) printed nothing: "no known reason"
                car.StandoffSince != null ? string.Format(Inv, "{0:0} s{1}", now - car.StandoffSince.Value, car.BackedOff ? ", backed off" : "") : "-"));
            return string.Format(Inv, "{0} {1} m before its end, {2} cars ahead ({9} parked); {3}: {4}; walkers held {5}; {6} walkers on its crossings ({7} still{8})",
                car.Edge, edge.Length - car.S, ahead + parked, at, signal, Session.Runner.Crossing != null && Session.Runner.Crossing(at), walkers, still, stillAt, parked);
        }

        /// <summary>The junction's signal controller: its interval, the stages called, the walk, and its last changes (newest first).</summary>
        string Controller(string at)
        {
            var signals = Session.Runner.Traffic.Signals;
            if (signals == null || !signals.Controllers.TryGetValue(at, out var controller)) return "";
            var s = controller.Snapshot();
            double step = controller.Step, now = s.Tick * step;
            var b = new System.Text.StringBuilder();
            b.Append(string.Format(Inv, "; signal {0} {1} for {2:0.0} s, calls", s.Mode, controller.Plan.Stages[s.At].Id, s.Elapsed * step));
            for (int i = 0; i < s.Calls.Length; i++) b.Append(' ').Append(controller.Plan.Stages[i].Id).Append(s.Calls[i] ? "+" : "-");
            b.Append(string.Format(Inv, ", walk called {0} x {1} z {2}, walk {3} for {4:0.0} s, last scramble {5:0} s ago, history", s.PedCall, s.PedCallX, s.PedCallZ, (GameSystems.Traffic.WalkLamp)s.Walk, s.WalkElapsed * step, (s.Tick - s.LastPed) * step));
            for (int i = s.History.Length - 1, n = 0; i >= 0 && n < 14; i--, n++)
                b.Append(string.Format(Inv, " -{0:0.0} {1}", now - s.History[i].Tick * step, s.History[i].Pedestrian ? "walk" : s.History[i].Green ?? "clear"));
            return b.ToString();
        }

        public readonly List<string> Errors = new List<string>(), Stuck = new List<string>(), Overlaps = new List<string>(), Late = new List<string>();
        /// <summary>The car of the first overlap, frame by frame while it was within 2.5 m of the player's vehicle before it.</summary>
        public readonly List<string> OverlapTrail = new List<string>();
        readonly Queue<(string id, string text)> near = new Queue<(string, string)>();
        // lane car-dive (MINIMAL police, crew-down): a car taken from the traffic may already stand in another traffic car (a police
        // car pulled up 0.8 m into a parked coupe before its crew fell); that overlap is not the player's driving. Cars overlapping
        // the player's vehicle in the first frame it is his are left out until they stand apart, or until he drives deeper into one
        // than it stood then (by id: how far in it stood). Cleared whenever his vehicle changes (on foot, another car).
        readonly Dictionary<string, double> inherited = new Dictionary<string, double>();
        Transform mineWas;
        readonly HashSet<Transform> mineSeen = new HashSet<Transform>();
        public int ErrorCount, ExceptionCount, WarningCount, OverlapFrames, LateFrames, BadFrames;
        public double MinGapM = double.PositiveInfinity, LongestStandS, WorstLateM = double.PositiveInfinity;
        public double MemoryStartMb, MemoryPeakMb, GcStartMb, GcPeakMb;
        public int CarsMin = int.MaxValue, CarsMax, PeopleMin = int.MaxValue, PeopleMax;

        readonly FrameTiming[] timing = new FrameTiming[1];
        ulong lastStamp;
        ProfilerRecorder memory, gc;
        readonly Dictionary<string, (double x, double z, double since)> stood = new Dictionary<string, (double, double, double)>();
        readonly List<string> gone = new List<string>();
        bool skip;
        int lastGen, lastShifts, lastLoads;
        long[] loop;
        public int StallCount;
        /// <summary>The frames over 100 ms, and what happened in them.</summary>
        public readonly List<string> Stalls = new List<string>();

        public static SessionMeter Create(PlaySession session)
        {
            var meter = session.gameObject.AddComponent<SessionMeter>();
            meter.Session = session;
            return meter;
        }

        void Awake()
        {
            memory = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "System Used Memory");
            gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Used Memory");
            LoopTimer.Install();
            Application.logMessageReceived += OnLog;
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= OnLog;
            memory.Dispose();
            gc.Dispose();
        }

        void OnLog(string text, string trace, LogType type)
        {
            if (type == LogType.Warning) { WarningCount++; return; }
            if (type == LogType.Log) return;
            if (type == LogType.Exception) ExceptionCount++; else ErrorCount++;
            if (Errors.Count < 8) Errors.Add(type + ": " + text.Split('\n')[0]);
        }

        public void Begin(string phase)
        {
            Phase = phase;
            skip = true; // the frame that ends here belongs to the phase before
            if (!Phases.ContainsKey(phase)) { Phases[phase] = new Times(); Order.Add(phase); }
        }

        /// <summary>The next frame is not the game's (a screenshot was read back and written).</summary>
        public void Skip() => skip = true;

        void Update()
        {
            if (!Phases.TryGetValue(Phase, out var times)) Begin(Phase);
            times = Phases[Phase];
            FrameTimingManager.CaptureFrameTimings();
            bool fresh = FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].frameStartTimestamp != lastStamp;
            if (fresh) lastStamp = timing[0].frameStartTimestamp;
            int gen = GC.CollectionCount(0);
            string longest = LoopTimer.Longest(ref loop, out double longestMs);
            if (!skip && Time.unscaledDeltaTime > 0.1f) StallCount++;
            if (!skip && Time.unscaledDeltaTime > 0.1f && Stalls.Count < 24)
                Stalls.Add(string.Format(Inv, "{9:0.0} s, {0}: {1:0} ms ({10} {11:0}; traffic {12:0}, crowd {13:0}; main {2:0}, GPU {3:0}) at JS ({4:0}, {5:0}), {6} collections, {7} origin shifts, {8} tile loads", Phase, Time.unscaledDeltaTime * 1000, timing[0].cpuMainThreadFrameTime, timing[0].gpuFrameTime,
                    Session.Motor != null ? Session.City.Js(Session.Motor.transform.position).x : 0, Session.Motor != null ? Session.City.Js(Session.Motor.transform.position).y : 0, gen - lastGen, Session.OriginShifts - lastShifts, (Session.City?.Streamer?.LoadTimes.Count ?? 0) - lastLoads,
                    Time.realtimeSinceStartupAsDouble, longest, longestMs, Session.Runner != null ? Session.Runner.LastMs : 0, Session.Crowd != null ? Session.Crowd.MainMs : 0));
            lastGen = gen;
            lastShifts = Session.OriginShifts;
            lastLoads = Session.City?.Streamer?.LoadTimes.Count ?? 0;
            if (skip) { skip = false; return; }
            times.Frame.Add(Time.unscaledDeltaTime * 1000.0);
            if (fresh)
            {
                times.Main.Add(timing[0].cpuMainThreadFrameTime);
                times.Render.Add(timing[0].cpuRenderThreadFrameTime);
                times.Gpu.Add(timing[0].gpuFrameTime);
            }
            double mb = memory.LastValue / 1048576.0, gcMb = gc.LastValue / 1048576.0;
            if (MemoryStartMb <= 0) { MemoryStartMb = mb; GcStartMb = gcMb; }
            MemoryPeakMb = Math.Max(MemoryPeakMb, mb);
            GcPeakMb = Math.Max(GcPeakMb, gcMb);
            if (!Session.Ready || Time.timeScale <= 0f) return;
            Check();
        }

        void Check()
        {
            Vector3 at = Session.Motor.transform.position;
            if (!float.IsFinite(at.x + at.y + at.z) || at.y < -5f) BadFrames++;
            var runner = Session.Runner;
            CarsMin = Math.Min(CarsMin, runner.Traffic.Count);
            CarsMax = Math.Max(CarsMax, runner.Traffic.Count);
            if (Session.Crowd != null && Session.Crowd.Running && !Session.Crowd.Paused) { PeopleMin = Math.Min(PeopleMin, Session.Crowd.Visible); PeopleMax = Math.Max(PeopleMax, Session.Crowd.Visible); }

            // the player's vehicle against the traffic, footprint to footprint: its body, as the traffic kit sees it and as the traffic
            // cars are measured (their proxy boxes), not its mirror-to-mirror width
            Transform mine = Session.Car != null ? Session.Car.Model : Session.Bike != null ? Session.Bike.transform : null;
            // only a vehicle he has not had before: getting back into his own car parked into one still counts
            bool taken = false;
            if (mine != mineWas) { inherited.Clear(); mineWas = mine; taken = mine != null && mineSeen.Add(mine); }
            if (mine != null)
            {
                Vector2 js = Session.City.Js(mine.position);
                double yaw = CitySetup.JsYaw(mine), length = Session.Car != null ? Session.Car.Data.DimensionsM.z : 2.1, width = Session.Car != null ? Session.Car.BodyWidthM : 0.7;
                foreach (var car in runner.Traffic.Cars)
                {
                    double dx = car.Pose.X - js.x, dz = car.Pose.Z - js.y;
                    if (dx * dx + dz * dz > 400) continue;
                    TrafficRunner.Footprint(car, out double cx, out double cz, out double carLength, out double carWidth);
                    double gap = BoxGap(js.x, js.y, yaw, length, width, cx, cz, car.Pose.Yaw, carLength, carWidth);
                    MinGapM = Math.Min(MinGapM, gap);
                    if (gap < 2.5)
                    {
                        // the last seconds of every car close to the player's vehicle: what led to an overlap
                        double s2 = Math.Sin(yaw), c2 = Math.Cos(yaw);
                        if (near.Count >= 240) near.Dequeue();
                        near.Enqueue((car.Id, string.Format(Inv, "{0:0.00} s {1}: gap {2:0.00} m, {3:0.0} ahead {4:0.0} side, yaw {5:0} deg off, car {6:0.0} m/s on {7} at {8:0.0} (lateral {9:0.00}, avoid {10:0.00}, back {11:0.0}, body {12}), player {13:0.0} m/s at JS ({14:0.0}, {15:0.0})",
                            Time.time, car.Id, gap, dx * s2 + dz * c2, dx * c2 - dz * s2, Mathf.DeltaAngle((float)(yaw * Mathf.Rad2Deg), (float)(car.Pose.Yaw * Mathf.Rad2Deg)), car.Speed, car.Edge, car.S, car.Lateral, car.Avoid, car.BackLeft, car.Body,
                            runner.PlayerBody != null ? runner.PlayerBody.linearVelocity.magnitude : 0, js.x, js.y)));
                    }
                    if (taken && gap <= -0.15 && inherited.TryAdd(car.Id, -gap))
                        Debug.Log(string.Format(Inv, "[session] {0}: the player's vehicle stood {1:0.00} m into {2} already when it became his; left out until they part", Phase, -gap, car.Id));
                    if (inherited.TryGetValue(car.Id, out double was))
                    {
                        if (gap > 0.05) inherited.Remove(car.Id);
                        if (-gap <= was + 0.15) continue;
                        // deeper than it stood when he took the car: his driving now, counted below
                    }
                    if (gap > -0.15) continue;
                    OverlapFrames++;
                    if (OverlapTrail.Count == 0)
                    {
                        foreach (var line in near) if (line.id == car.Id) OverlapTrail.Add(line.text);
                        if (OverlapTrail.Count > 40) OverlapTrail.RemoveRange(0, OverlapTrail.Count - 40);
                        Debug.Log("[session] overlap trail:\n  " + string.Join("\n  ", OverlapTrail));
                    }
                    if (Overlaps.Count < 6)
                    {
                        double sin = Math.Sin(yaw), cos = Math.Cos(yaw);
                        Overlaps.Add(string.Format(Inv, "{0}: {1} {2:0.00} m into the player's vehicle at JS ({3:0.0}, {4:0.0}), {5:0.0} m ahead and {6:0.0} m to the side of it, {7:0.0} m/s against its {8:0.0}, on {9} at {10:0.0} m, {11:0.00} m off its lane",
                            Phase, car.Id, -gap, js.x, js.y, dx * sin + dz * cos, dx * cos - dz * sin, car.Speed, runner.PlayerBody != null ? runner.PlayerBody.linearVelocity.magnitude : 0, car.Edge, car.S, car.Lateral));
                    }
                }
            }

            double now = runner.SimTime;
            gone.Clear();
            foreach (string id in stood.Keys) gone.Add(id);
            foreach (var car in runner.Traffic.Cars)
            {
                gone.Remove(car.Id);
                if (car.Role == "roadblock") continue; // parked across the road on purpose (PoliceHost.Roadblock.cs)
                if (Session.Wrecks != null && Session.Wrecks.Dead(car.Id)) continue; // shot dead or burning: it stands for good (CarWrecks tows it)
                if (!stood.TryGetValue(car.Id, out var s) || Math.Abs(car.Pose.X - s.x) + Math.Abs(car.Pose.Z - s.z) > 2) { stood[car.Id] = (car.Pose.X, car.Pose.Z, now); continue; }
                double stands = now - s.since;
                LongestStandS = Math.Max(LongestStandS, stands);
                if (stands >= 60 && LongWaits.Count < 8 && told.Add(car.Id)) LongWaits.Add(string.Format(Inv, "{0:0} s: {1} stood 60 s at JS ({2:0.0}, {3:0.0}): {4}", Time.time, car.Id, car.Pose.X, car.Pose.Z, Waiting(car)));
                if (stands < StuckSeconds) continue;
                stood[car.Id] = (car.Pose.X, car.Pose.Z, now);
                Stuck.Add(string.Format(Inv, "{0} on {1} at JS ({2:0.0}, {3:0.0}) stood {4:0} s: {5}", car.Id, car.Edge, car.Pose.X, car.Pose.Z, stands, Waiting(car)));
            }
            foreach (string id in gone) stood.Remove(id);
            MeterGreenHolds(runner.Traffic, now);

            var streamer = Session.City.Streamer;
            if (!streamer.streamInUpdate) return;
            streamer.JsFocus(out double fx, out double fz);
            foreach (var tile in Session.City.Manifest.tiles)
            {
                double d = CityManifest.Distance(tile, fx, fz);
                if (d > StreamMetres || (streamer.States.TryGetValue(tile.key, out var state) && state.Loaded)) continue;
                LateFrames++;
                if (d < WorstLateM) { WorstLateM = d; if (Late.Count < 6) Late.Add(string.Format(Inv, "{0}: tile {1} not loaded at {2:0} m", Phase, tile.key, d)); }
            }
        }

        /// <summary>The separation of two boxes on the ground (m; negative = the depth they overlap by), the largest over their four axes.</summary>
        public static double BoxGap(double ax, double az, double ayaw, double al, double aw, double bx, double bz, double byaw, double bl, double bw)
        {
            double worst = double.NegativeInfinity, dx = bx - ax, dz = bz - az;
            void Axis(double nx, double nz)
            {
                double Reach(double yaw, double l, double w) => Math.Abs(Math.Sin(yaw) * nx + Math.Cos(yaw) * nz) * l / 2 + Math.Abs(Math.Cos(yaw) * nx - Math.Sin(yaw) * nz) * w / 2;
                worst = Math.Max(worst, Math.Abs(dx * nx + dz * nz) - Reach(ayaw, al, aw) - Reach(byaw, bl, bw));
            }
            Axis(Math.Sin(ayaw), Math.Cos(ayaw));
            Axis(Math.Cos(ayaw), -Math.Sin(ayaw));
            Axis(Math.Sin(byaw), Math.Cos(byaw));
            Axis(Math.Cos(byaw), -Math.Sin(byaw));
            return worst;
        }

        public static string Stats(List<double> v)
        {
            if (v.Count == 0) return "null";
            var s = FrameStats.Summarize(v);
            return string.Format(Inv, "{{\"n\":{0},\"mean\":{1:0.00},\"p50\":{2:0.00},\"p95\":{3:0.00},\"p99\":{4:0.00},\"max\":{5:0.0},\"over33\":{6},\"over100\":{7}}}", s.Count, s.Mean, s.P50, s.P95, s.P99, s.Max, s.Over33Ms, s.Over100Ms);
        }

        // A car at its line (within 6 m of its lane's end, under 0.3 m/s) whose movement has a green it may take (its own group's, or
        // a permitted left's through green) and that nothing in its road ahead holds: how long it has stood so; past GreenHoldSeconds it
        // is a green hold, told once per car while it stays at its line on that green. A hold reason that shows for under
        // GreenHoldGrace (one frame's flicker) does not restart the clock. The cars the stuck meter leaves out stay out here, with the
        // ones that do not drive by the signals (police and chases, steered or sent to a goal, abandoned, pulled over).
        void MeterGreenHolds(GameSystems.Traffic.TrafficSystem traffic, double now)
        {
            var roads = traffic.Network;
            greenGone.Clear();
            foreach (string id in greenSince.Keys) greenGone.Add(id);
            foreach (string id in greenTold) greenGone.Add(id);
            foreach (var car in traffic.Cars)
            {
                greenGone.Remove(car.Id);
                var edge = roads.Edge(car.Edge);
                var turn = car.Route.Count > 1 ? roads.Edge(car.Route[1]) : null;
                bool atLine = edge != null && edge.IsLane && turn != null && turn.IsConnector && !car.Stationary && car.Speed < 0.3 && edge.Length - car.S < 6 &&
                    !OffSignals(car) && traffic.HasGreen(car);
                if (!atLine)
                {
                    // off the line, or its green is over: a new stand starts afresh and may be told again
                    greenSince.Remove(car.Id);
                    greenFree.Remove(car.Id);
                    greenTold.Remove(car.Id);
                    continue;
                }
                if (traffic.HoldReason(car) == null) greenFree[car.Id] = now;
                else if (!greenFree.TryGetValue(car.Id, out double free) || now - free > GreenHoldGrace)
                {
                    greenSince.Remove(car.Id);
                    greenFree.Remove(car.Id);
                    continue;
                }
                if (!greenSince.TryGetValue(car.Id, out double since)) { greenSince[car.Id] = now; continue; }
                if (now - since < GreenHoldSeconds || !greenTold.Add(car.Id)) continue;
                GreenHoldCount++;
                if (GreenHolds.Count < 8)
                    GreenHolds.Add(string.Format(Inv, "{0:0} s: {1} stood {2:0} s on its green at JS ({3:0.0}, {4:0.0}): {5}", Time.time, car.Id, now - since, car.Pose.X, car.Pose.Z, Waiting(car)));
            }
            foreach (string id in greenGone) { greenSince.Remove(id); greenFree.Remove(id); greenTold.Remove(id); }
        }

        // Cars that do not wait on the signals as ordinary traffic does, or stand for good: the green-hold meter leaves them out.
        bool OffSignals(GameSystems.Traffic.TrafficCar car) =>
            car.Role == "roadblock" || car.Role == GameSystems.Police.PoliceForce.PatrolRole || car.Role == GameSystems.Police.PoliceForce.UnitRole ||
            (Session.Wrecks != null && Session.Wrecks.Dead(car.Id)) ||
            car.Response != null || car.Pursuit != null || car.Criminal != null || car.Intercept != null || car.Steered || car.Goal != null ||
            car.Abandoning || car.StopAt != null || car.Layby != null;

        static string List(IEnumerable<string> items) => "[" + string.Join(",", items.Select(OpenCity.TwoWheel.Ride.BikeRouteRig.Quote)) + "]";
        static string N(double v) => double.IsNaN(v) || double.IsInfinity(v) ? "null" : v.ToString("0.##", Inv);

        public string Json()
        {
            var b = new StringBuilder("{\"phases\":{");
            b.Append(string.Join(",", Order.Where(p => !p.StartsWith("cost:", StringComparison.Ordinal)).Select(p => $"\"{p}\":{{\"frameMs\":{Stats(Phases[p].Frame)},\"mainMs\":{Stats(Phases[p].Main)},\"renderMs\":{Stats(Phases[p].Render)},\"gpuMs\":{Stats(Phases[p].Gpu)}}}")));
            b.Append("},\"log\":{\"exceptions\":").Append(ExceptionCount).Append(",\"errors\":").Append(ErrorCount).Append(",\"warnings\":").Append(WarningCount).Append(",\"first\":").Append(List(Errors));
            b.Append("},\"memoryMb\":{\"start\":").Append(N(MemoryStartMb)).Append(",\"peak\":").Append(N(MemoryPeakMb)).Append(",\"gcStart\":").Append(N(GcStartMb)).Append(",\"gcPeak\":").Append(N(GcPeakMb));
            b.Append("},\"traffic\":{\"cars\":[").Append(CarsMin).Append(',').Append(CarsMax).Append("],\"minGapM\":").Append(N(MinGapM)).Append(",\"overlapFrames\":").Append(OverlapFrames).Append(",\"overlaps\":").Append(List(Overlaps)).Append(",\"overlapTrail\":").Append(List(OverlapTrail));
            b.Append(",\"longestStandS\":").Append(N(LongestStandS)).Append(",\"stuck\":").Append(List(Stuck)).Append(",\"longWaits\":").Append(List(LongWaits));
            b.Append(",\"greenHoldCount\":").Append(GreenHoldCount).Append(",\"greenHolds\":").Append(List(GreenHolds));
            b.Append(",\"hits\":").Append(Session.Street.TrafficHits).Append(",\"footPushes\":").Append(Session.Street.FootPushes).Append(",\"crossingGaps\":").Append(Session.Street.Gaps).Append(",\"turnHolds\":").Append(Session.Street.TurnHolds).Append(",\"honks\":").Append(Session.Runner.Honks).Append(",\"reversals\":").Append(Session.Runner.Traffic.Reversals);
            var runner = Session.Runner;
            b.Append(",\"maxLateralSlipMs\":").Append(N(runner.MaxLateralSlip)).Append(",\"slipCar\":").Append(List(runner.MaxLateralSlipCar == null ? Array.Empty<string>() : new[] { runner.MaxLateralSlipCar }));
            b.Append(",\"slipSamples\":").Append(runner.SlipSamples).Append(",\"hardStops\":").Append(runner.Traffic.HardStops).Append(",\"bodySnaps\":").Append(runner.Traffic.BodySnaps).Append(",\"viewSnaps\":").Append(runner.ViewSnaps);
            b.Append("},\"people\":{\"visible\":[").Append(PeopleMin == int.MaxValue ? 0 : PeopleMin).Append(',').Append(PeopleMax).Append("],\"fled\":").Append(Session.Crowd.Fled).Append(",\"shoved\":").Append(Session.Crowd.Shoved);
            var gate = Session.Crowd.City?.Signals;
            b.Append(",\"walkStepOuts\":").Append(gate?.WalkStepOuts ?? 0).Append(",\"otherStepOuts\":").Append(gate?.OtherStepOuts ?? 0);
            var heads = Session.Street.Heads;
            b.Append(",\"pedestrianHeads\":").Append(heads?.Heads ?? 0).Append(",\"pedestrianHeadChanges\":").Append(heads?.Changes ?? 0);
            b.Append("},\"streaming\":{\"lateFrames\":").Append(LateFrames).Append(",\"nearestMissingM\":").Append(N(WorstLateM)).Append(",\"late\":").Append(List(Late)).Append(",\"tileLoads\":").Append(Session.City.Streamer.LoadTimes.Count);
            b.Append(",\"worstLoadMs\":").Append(N(Session.City.Streamer.LoadTimes.Count == 0 ? 0 : Session.City.Streamer.LoadTimes.Max(t => t.ms))).Append(",\"originShifts\":").Append(Session.OriginShifts);
            b.Append("},\"startSeconds\":").Append(N(Session.StartSeconds)).Append(",\"badFrames\":").Append(BadFrames).Append(",\"rescues\":").Append(Session.Rescues).Append(",\"stallCount\":").Append(StallCount).Append(",\"stalls\":").Append(List(Stalls)).Append('}');
            return b.ToString();
        }
    }
}
