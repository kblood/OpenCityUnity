using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GameSystems.Traffic;
using OpenCity.City;
using OpenCity.CityData;
using OpenCity.Look;
using OpenCity.Smoke;
using OpenCity.Tiers;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace OpenCity.Traffic
{
    /// <summary>
    /// Smoke route traffic-drive (lane U6 follow-up): the player drives a slice car with real Input System keyboard events through a
    /// signalled junction among the live traffic, with U5's chase camera.
    ///  1. The car stands 70 m before the stop line of a straight-through lane of the signalled junction nearest the spawn; the sim warms
    ///     (--warm s, default 60) with the car as its observer, so the cars round it are the ones the tier's budget puts there.
    ///  2. A pure-pursuit key driver (the one of car-drive: W under the speed target, S over it, A/D outside a heading deadband) takes
    ///     the lane, the straight connector and 40 m of the exit lane. It obeys the light: the target speed falls to 0 at the stop line
    ///     while the lane's group is not green (the actuated controller detects the car, as it does for the browser's player car).
    ///  3. After the exit the car stops in its lane for --hold seconds: cars behind it must queue, not drive through it.
    /// Chase-camera shots: approach, stopped at the line (or 14 m out on a green), in the junction, past it, held. Checks (exit 10): the
    /// junction is crossed; the light turns green for the car within 120 s; no traffic car's centre comes within 2.0 m of the player car's;
    /// the player car is a registered "player-car" obstacle (proxy colliders live, honks counted). Numbers go to results.json notes.
    /// </summary>
    public static class TrafficDriveRoute
    {
        public const string Name = "traffic-drive";
        public const int FailCode = 10;
        const double Limit = 8, Corner = 5, CornerError = 0.36, Deadband = 0.065, Pass = 3.2, LookAhead = 4.2, LookPerMps = 0.21, BrakeOver = 0.9;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => SmokeRoutes.Register(Name, ctx => new Drive(ctx).Run());

        sealed class Drive
        {
            readonly SmokeRouteContext ctx;
            readonly CultureInfo inv = CultureInfo.InvariantCulture;
            FloatingOrigin origin;
            CityStreamer streamer;
            Camera cam;
            CarChaseCamera chase;
            PlayerCar car;
            TrafficRunner runner;
            Keyboard keyboard;
            readonly HashSet<Key> held = new HashSet<Key>();
            readonly List<Vector2> points = new List<Vector2>();

            public Drive(SmokeRouteContext ctx) => this.ctx = ctx;

            double Num(string name, double fallback) =>
                double.TryParse(ctx.Option(name), NumberStyles.Float, inv, out double v) ? v : fallback;

            string F(double v) => v.ToString("0.###", inv);

            Vector3 Engine(double jsX, double y, double jsZ) => origin.ToEngine(-jsX, y, jsZ);

            Vector2 JsXZ(Vector3 engine)
            {
                origin.ToWorld(engine, out double x, out _, out double z);
                return new Vector2((float)-x, (float)z);
            }

            static float JsYaw(Transform t) => Mathf.Atan2(-t.forward.x, t.forward.z);

            static Quaternion UnityYaw(double jsYaw) => Quaternion.Euler(0f, (float)(-jsYaw * Mathf.Rad2Deg), 0f);

            Vector3 Ground(double jsX, double jsZ)
            {
                Vector3 p = Engine(jsX, 0, jsZ);
                if (Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out RaycastHit hit, 80f, Physics.DefaultRaycastLayers & ~(1 << PlayerCar.Layer), QueryTriggerInteraction.Ignore))
                    p.y = hit.point.y;
                return p;
            }

            void Keys(params Key[] keys)
            {
                if (keyboard == null) return;
                held.Clear();
                foreach (var k in keys) held.Add(k);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(held.ToArray()));
            }

            void Set(Key key, bool down)
            {
                if (held.Contains(key) == down) return;
                if (down) held.Add(key); else held.Remove(key);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(held.ToArray()));
            }

            IEnumerator Shot(string name)
            {
                yield return new WaitForEndOfFrame();
                var shot = ctx.Shot(name);
                if (shot.Problem != null) ctx.Fail(1, $"shot {name}: {shot.Problem}");
            }

            void OnShift(Vector3 delta)
            {
                car?.Shift(delta);
                chase?.Snap();
            }

            static void Sample(TrafficEdge edge, double from, double to, double step, List<Vector2> into)
            {
                for (double s = from; s < to; s += step)
                {
                    var p = TrafficGraph.SampleArc(edge, Math.Min(s, edge.Length));
                    into.Add(new Vector2((float)p.X, (float)p.Z));
                }
                var end = TrafficGraph.SampleArc(edge, to);
                into.Add(new Vector2((float)end.X, (float)end.Z));
            }

            static Quality QualityOf()
            {
                switch (QualityTiers.Current.ToUpperInvariant())
                {
                    case "HIGH": return Quality.High;
                    case "MEDIUM": return Quality.Medium;
                    case "LOW": return Quality.Low;
                    default: return Quality.Minimal;
                }
            }

            public IEnumerator Run()
            {
                string carId = ctx.Option("car") ?? OpenCity.Vehicles.CarCatalog.Slice[0];
                double night = Num("night", 0);
                LaneGraph graph;
                try { graph = TrafficRoute.LoadGraph(); }
                catch (Exception e) { ctx.Fail(9, "city-graph.json: " + e.Message); yield break; }
                if (CityManifest.Load() == null) { ctx.Fail(9, "no CityManifest in the build"); yield break; }
                var load = SceneManager.LoadSceneAsync(CityRoute.BootScene, LoadSceneMode.Single);
                if (load == null) { ctx.Fail(9, $"scene {CityRoute.BootScene} is not in the build"); yield break; }
                while (!load.isDone) yield return null;
                streamer = UnityEngine.Object.FindAnyObjectByType<CityStreamer>();
                origin = UnityEngine.Object.FindAnyObjectByType<FloatingOrigin>();
                var look = UnityEngine.Object.FindAnyObjectByType<CityLook>();
                cam = Camera.main;
                if (streamer == null || origin == null || cam == null) { ctx.Fail(9, "CityBoot lacks its CityStreamer, FloatingOrigin or main camera"); yield break; }
                var manifest = CityManifest.Load();
                if (look != null && CityDressing.Enabled)
                {
                    look.Night = (float)night;
                    look.ClockHour = (float)Num("hour", night >= 0.5 ? 0 : 12);
                    if (!look.Init()) { ctx.Fail(1, "look init failed: " + look.Problem); yield break; }
                }
                streamer.streamInUpdate = false;
                var loading = streamer.LoadAll();
                while (loading.MoveNext()) yield return loading.Current;
                if (look != null && look.Ready) { look.DressPending(); look.Apply(); }
                Physics.SyncTransforms();

                Application.runInBackground = true;
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
                Keys();

                // the traffic, first with the camera as its observer, to read the network
                var go = new GameObject("TrafficRunner");
                runner = go.AddComponent<TrafficRunner>();
                runner.origin = origin;
                runner.observer = cam.transform;
                runner.Density = Num("density", 1);
                if (!runner.Begin(graph, (long)Num("seed", 7), QualityOf())) { ctx.Fail(1, "traffic did not start"); yield break; }
                var net = runner.Traffic.Network;

                // the junction, its straight-through approach lane and the exit
                var junction = CityLaneGraph.NearestSignal(graph, manifest.spawnX, manifest.spawnZ);
                if (junction == null) { ctx.Fail(8, "the lane graph has no signalled junction"); yield break; }
                TrafficEdge lane = null, connector = null, exit = null;
                double approach = Num("approach", 70);
                foreach (string id in junction.Incoming)
                {
                    var e = net.Edge(id);
                    if (e == null || !e.IsLane || e.Length < approach + 6) continue;
                    TrafficEdge straight = null;
                    double least = double.MaxValue;
                    foreach (string nid in e.Next)
                    {
                        var c = net.Edge(nid);
                        if (c == null || c.Next.Count == 0) continue;
                        var a = TrafficGraph.SampleArc(e, e.Length);
                        var b = TrafficGraph.SampleArc(c, c.Length);
                        double turn = Math.Abs(Math.Atan2(Math.Sin(b.Yaw - a.Yaw), Math.Cos(b.Yaw - a.Yaw)));
                        if (turn < least) { least = turn; straight = c; }
                    }
                    if (straight == null || least > 0.2) continue;
                    var outLane = net.Edge(straight.Next[0]);
                    if (outLane == null || !outLane.IsLane || outLane.Length < 50) continue;
                    if (lane == null || e.Length > lane.Length) { lane = e; connector = straight; exit = outLane; }
                }
                if (lane == null) { ctx.Fail(8, $"no straight-through approach of {approach + 6:0} m at {junction.Id}"); yield break; }
                ctx.Note("drive.junction", junction.Id);
                ctx.Note("drive.lane", lane.Id);
                ctx.Note("drive.laneGroup", lane.Group ?? "-");
                ctx.Note("drive.laneLength", F(lane.Length));

                double startS = lane.Length - approach;
                var startPose = TrafficGraph.SampleArc(lane, startS);
                points.Clear();
                Sample(lane, startS + 6, lane.Length, 8, points);
                Sample(connector, 0, connector.Length, 5, points);
                double exitRun = 45;
                Sample(exit, 4, Math.Min(exit.Length, exitRun), 8, points);

                try { car = PlayerCar.Spawn(carId, Ground(startPose.X, startPose.Z) + Vector3.up * 0.1f, UnityYaw(startPose.Yaw)); }
                catch (Exception e) { ctx.Fail(9, e.Message); yield break; }
                car.Lights = night >= 0.5;
                cam.nearClipPlane = 0.05f;
                chase = cam.gameObject.AddComponent<CarChaseCamera>();
                chase.car = car;
                origin.focus = car.transform;
                streamer.focus = car.transform;
                origin.Shifted += OnShift;
                runner.observer = car.Model;
                runner.PlayerBody = car.Rig.Body;
                runner.PlayerLengthM = car.Data.DimensionsM.z;
                runner.FastForward(Num("warm", 60));
                for (int i = 0; i < 60; i++) yield return null; // settle on the springs, the views draw
                chase.Snap();
                string tier = QualityTiers.Current.ToLowerInvariant();

                double minGap = double.PositiveInfinity;
                int nearMax = 0, drawnMax = 0, proxiesMax = 0;
                void Watch()
                {
                    minGap = Math.Min(minGap, runner.NearestToPlayerM);
                    drawnMax = Math.Max(drawnMax, runner.Drawn);
                    proxiesMax = Math.Max(proxiesMax, runner.ProxiesLive);
                    nearMax = Math.Max(nearMax, runner.ProxiesLive);
                }

                yield return Shot($"{tier}-drive-approach");
                Watch();
                ctx.Note("drive.carsAtStart", runner.Traffic.Count.ToString(inv));
                ctx.Note("drive.drawnAtStart", runner.Drawn.ToString(inv));

                // ---- the drive ----
                int impacts0 = car.Rig.Crashes.Impacts;
                float t0 = Time.realtimeSinceStartup;
                double gameStart = runner.SimTime;
                double waitedS = 0, stoppedAtS = double.NaN;
                bool shotStop = false, shotJunction = false, shotAfter = false, crossed = false, greenSeen = false, ranRed = false;
                int segment = 0;
                double deadline = gameStart + Num("limit", 240);
                float maxSpeed = 0f;
                Vector2 jPos = new Vector2((float)junction.X, (float)junction.Z);
                long lastDecision = -2;
                long startTicks = car.Rig.Ticks;
                while (true)
                {
                    yield return null;
                    Watch();
                    if (runner.SimTime > deadline) { ctx.Fail(FailCode, $"the {carId} did not clear {junction.Id} in {Num("limit", 240):0} s of game time (segment {segment} of {points.Count})"); break; }
                    long ticks = car.Rig.Ticks - startTicks;
                    if (ticks - lastDecision < 2) continue;
                    lastDecision = ticks;
                    Vector2 pos = JsXZ(car.Model.position);
                    float yaw = JsYaw(car.Model);
                    float speed = (float)car.Rig.SignedSpeed;
                    maxSpeed = Mathf.Max(maxSpeed, speed);

                    // where on the approach: the lane's length minus the projection of the car on it
                    var projection = TrafficGraph.ProjectArc(lane, pos.x, pos.y);
                    double toLine = lane.Length - projection.S;
                    bool onLane = segment < points.Count && projection.Distance < 6 && toLine >= -1;
                    var phase = runner.Traffic.Phase(junction.Id);
                    bool green = phase.HasValue && phase.Value.Green != null && phase.Value.Green == lane.Group;
                    bool clearing = phase.HasValue && phase.Value.Interval == "clear";
                    double target = Limit;
                    if (onLane && toLine > -0.5 && toLine < 32)
                    {
                        bool proceed = green && (!clearing || toLine < 10);
                        if (!proceed)
                        {
                            target = Math.Max(0, (toLine - 5.5) * 0.45);
                            if (toLine < 5.5) target = 0;
                        }
                        else greenSeen = true;
                    }
                    if (onLane && toLine < 30 && !shotStop && (speed < 0.4f || (green && toLine < 14)))
                    {
                        shotStop = true;
                        stoppedAtS = runner.SimTime;
                        yield return Shot($"{tier}-drive-line");
                    }
                    if (onLane && target <= 0.01 && speed < 0.5f) waitedS += 2 / 120.0;
                    if (!crossed && (pos - jPos).magnitude < 9f)
                    {
                        crossed = true;
                        ranRed = !green;
                        if (!shotJunction) { shotJunction = true; yield return Shot($"{tier}-drive-junction"); }
                    }

                    Vector2 from = segment == 0 ? JsXZ(car.Model.position) : points[segment - 1], to = points[segment];
                    Vector2 d = to - from;
                    float length = Mathf.Max(0.01f, d.magnitude);
                    float progress = Vector2.Dot(pos - from, d) / length;
                    bool passed = (pos - to).magnitude < Pass || progress >= length;
                    if (passed)
                    {
                        segment++;
                        if (segment >= points.Count) break;
                    }
                    double ahead = LookAhead + Math.Max(0, speed) * LookPerMps;
                    Vector2 targetPoint = points[points.Count - 1];
                    float remaining = (float)ahead;
                    Vector2 cursor = pos;
                    for (int k = segment; k < points.Count; k++)
                    {
                        float dist = (points[k] - cursor).magnitude;
                        if (remaining <= dist) { targetPoint = cursor + (points[k] - cursor) * (remaining / Mathf.Max(0.01f, dist)); break; }
                        remaining -= dist;
                        cursor = points[k];
                    }
                    float desired = Mathf.Atan2(targetPoint.x - pos.x, targetPoint.y - pos.y);
                    float error = Mathf.Atan2(Mathf.Sin(desired - yaw), Mathf.Cos(desired - yaw));
                    Set(Key.A, error > Deadband);
                    Set(Key.D, error < -Deadband);
                    double speedTarget = Math.Min(target, Math.Abs(error) > CornerError ? Corner : Limit);
                    if (speedTarget <= 0.01 && speed < 1.5f) { Set(Key.W, false); Set(Key.S, false); Set(Key.Space, true); }
                    else
                    {
                        Set(Key.Space, false);
                        Set(Key.W, speed < speedTarget);
                        Set(Key.S, speed > speedTarget + BrakeOver);
                    }
                    if (crossed && !shotAfter && (pos - jPos).magnitude > 24f) { shotAfter = true; yield return Shot($"{tier}-drive-after"); }
                }
                Keys(Key.S, Key.Space);
                float guard = Time.realtimeSinceStartup + 6f;
                while (car.Rig.Body.linearVelocity.magnitude > 0.43f && Time.realtimeSinceStartup < guard) { yield return null; Watch(); }
                Keys(Key.Space);

                // ---- the hold: the car sits in its lane, cars behind must queue ----
                double hold = Num("hold", 10);
                double holdEnd = runner.SimTime + hold;
                double minBehind = double.PositiveInfinity;
                int honks0 = runner.Honks, queued = 0;
                bool shotHold = false;
                while (runner.SimTime < holdEnd)
                {
                    yield return null;
                    Watch();
                    Vector2 pos = JsXZ(car.Model.position);
                    float yaw = JsYaw(car.Model);
                    Vector2 fwd = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
                    int behind = 0;
                    foreach (var other in runner.Traffic.Cars)
                    {
                        Vector2 rel = new Vector2((float)other.Pose.X, (float)other.Pose.Z) - pos;
                        float along = Vector2.Dot(rel, fwd), side = Mathf.Abs(rel.x * fwd.y - rel.y * fwd.x);
                        if (along < 0f && along > -30f && side < 2.2f) { behind++; minBehind = Math.Min(minBehind, -along); }
                    }
                    queued = Math.Max(queued, behind);
                    if (!shotHold && runner.SimTime > holdEnd - hold * 0.4) { shotHold = true; yield return Shot($"{tier}-drive-hold"); }
                }
                Keys();
                Watch();

                int impacts = car.Rig.Crashes.Impacts - impacts0;
                ctx.Note("drive.seconds", F(runner.SimTime - gameStart));
                ctx.Note("drive.realSeconds", F(Time.realtimeSinceStartup - t0));
                ctx.Note("drive.crossed", crossed ? "true" : "false");
                ctx.Note("drive.greenSeen", greenSeen ? "true" : "false");
                ctx.Note("drive.enteredOnRed", ranRed ? "true" : "false");
                ctx.Note("drive.waitedAtLineS", F(waitedS));
                ctx.Note("drive.maxSpeedMps", F(maxSpeed));
                ctx.Note("drive.minCentreGapM", double.IsInfinity(minGap) ? "none" : F(minGap));
                ctx.Note("drive.maxProxies", proxiesMax.ToString(inv));
                ctx.Note("drive.maxDrawn", drawnMax.ToString(inv));
                ctx.Note("drive.honks", runner.Honks.ToString(inv));
                ctx.Note("drive.honksInHold", (runner.Honks - honks0).ToString(inv));
                ctx.Note("drive.impacts", impacts.ToString(inv));
                ctx.Note("drive.holdQueuedMax", queued.ToString(inv));
                ctx.Note("drive.holdNearestBehindM", double.IsInfinity(minBehind) ? "none" : F(minBehind));
                ctx.Note("drive.simCars", runner.Traffic.Count.ToString(inv));
                if (!crossed) ctx.Fail(FailCode, $"the car never reached {junction.Id}");
                if (ranRed) ctx.Fail(FailCode, $"the car entered {junction.Id} on a red light");
                if (minGap < 2.0) ctx.Fail(FailCode, $"a traffic car came within {minGap:0.0} m (centre to centre) of the player car");
                if (runner.ProxiesLive == 0 && proxiesMax == 0 && runner.Traffic.Count > 0) ctx.Note("drive.noProxies", "no traffic car came within 24 m of the player car on this tier");
            }
        }
    }
}
