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
    /// Smoke route traffic-drive (lane U6): the player drives a slice car with real Input System keyboard events through a signalled
    /// junction among the live traffic, with U5's chase camera.
    ///  1. The car stands --approach m (70) before the stop line of a straight-through lane of the signalled junction nearest the
    ///     spawn; the sim warms (--warm s, 60) with the car as its observer, so the cars round it are the ones the tier's budget puts there.
    ///  2. A pure-pursuit key driver (the one of car-drive: W under the speed target, S over it, A/D outside a heading deadband) drives
    ///     to a staging point --stage m (6) before the line, keeping 8 m (centres) behind any traffic car ahead, and waits there
    ///     until the green of the lane's group (the connector's, as the sim reads it) ends, at most --redwait s (90). It then
    ///     stands at the line through the whole red and waits there (drive.redLengthS is the red the controller gave the group;
    ///     staged 30 m back, the car crept to the line through most of a short red: MINIMAL waited 2.5 s). The actuated
    ///     controller detects it ("player-car") and gives it the green, as it does for the browser's player car. It takes the connector and 40 m of the exit lane.
    ///  3. After the exit the car stops in its lane until a traffic car has stopped queued behind it (at most --hold s, 45).
    /// Shots: approach, waiting at the red line (chase camera), the same from ahead looking back at the queue (line-rear), in the
    /// junction, past it, and the hold from ahead looking back. Checks (exit 10): the junction is crossed, never on a red; at least
    /// 1 s waited at a red; no traffic car's footprint (1.9 x 4.5 m) comes within 0.5 m of the player car's footprint. The player
    /// car is a registered "player-car" obstacle and its body is on layer Vehicle, as the traffic proxies. Numbers go to notes.
    /// </summary>
    public static class TrafficDriveRoute
    {
        public const string Name = "traffic-drive";
        public const int FailCode = 10;
        const double MinBoxGap = 0.5, Limit = 8, Corner = 5, CornerError = 0.36, Deadband = 0.065, Pass = 3.2, LookAhead = 4.2, LookPerMps = 0.21, BrakeOver = 0.9;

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
                runner.View = cam;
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
                ctx.Note("drive.laneGroup", connector.Group ?? "-");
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
                float playerWidth = car.Data.DimensionsM.x, playerLength = car.Data.DimensionsM.z;

                double minGap = double.PositiveInfinity, minBoxGap = double.PositiveInfinity;
                int drawnMax = 0, proxiesMax = 0;
                void Watch()
                {
                    minGap = Math.Min(minGap, runner.NearestToPlayerM);
                    drawnMax = Math.Max(drawnMax, runner.Drawn);
                    proxiesMax = Math.Max(proxiesMax, runner.ProxiesLive);
                    // the gap between the player car's footprint and each traffic car's (oriented boxes, the browser's car size)
                    Vector2 p = JsXZ(car.Model.position);
                    Vector2 f = Heading(JsYaw(car.Model));
                    foreach (var other in runner.Traffic.Cars)
                    {
                        Vector2 q = new Vector2((float)other.Pose.X, (float)other.Pose.Z);
                        if ((q - p).sqrMagnitude > 14f * 14f) continue;
                        double gap = BoxGap(p, f, playerWidth, playerLength, q, Heading((float)other.Pose.Yaw), TrafficRunner.CarWidthM, TrafficRunner.CarLengthM);
                        minBoxGap = Math.Min(minBoxGap, gap);
                    }
                }

                yield return Shot($"{tier}-drive-approach");
                Watch();
                ctx.Note("drive.carsAtStart", runner.Traffic.Count.ToString(inv));
                ctx.Note("drive.drawnAtStart", runner.Drawn.ToString(inv));

                // ---- the drive ----
                // stage 0 drives to the staging point StageAt m before the line (behind any queue); stage 1 waits there until the
                // lane's green ends (or --redwait s of game time), so that stage 2 reaches the line on a red and must wait there.
                int impacts0 = car.Rig.Crashes.Impacts;
                float t0 = Time.realtimeSinceStartup;
                double gameStart = runner.SimTime;
                var waited = new WaitClock();
                double stagedAt = double.NaN, staging = Num("stage", 6), redWait = Num("redwait", 90);
                int stage = 0;
                string trigger = "-";
                bool sawGreen = false;
                double redFrom = double.NaN, redLength = double.NaN;
                bool shotStop = false, shotRear = false, shotJunction = false, shotAfter = false, crossed = false, greenSeen = false, ranRed = false;
                int segment = 0, queuedAtRed = 0;
                double deadline = gameStart + Num("limit", 300);
                float maxSpeed = 0f;
                Vector2 jPos = new Vector2((float)junction.X, (float)junction.Z);
                long lastDecision = -2;
                long startTicks = car.Rig.Ticks;
                while (true)
                {
                    yield return null;
                    Watch();
                    if (runner.SimTime > deadline) { ctx.Fail(FailCode, $"the {carId} did not clear {junction.Id} in {Num("limit", 300):0} s of game time (segment {segment} of {points.Count}, stage {stage})"); break; }
                    long ticks = car.Rig.Ticks - startTicks;
                    if (ticks - lastDecision < 2) continue;
                    lastDecision = ticks;
                    Vector2 pos = JsXZ(car.Model.position);
                    float yaw = JsYaw(car.Model);
                    Vector2 fwd = Heading(yaw);
                    float speed = (float)car.Rig.SignedSpeed;
                    maxSpeed = Mathf.Max(maxSpeed, speed);

                    // where on the approach: the lane's length minus the projection of the car on it
                    var projection = TrafficGraph.ProjectArc(lane, pos.x, pos.y);
                    double toLine = lane.Length - projection.S;
                    bool onLane = segment < points.Count && projection.Distance < 6 && toLine >= -1;
                    var phase = runner.Traffic.Phase(junction.Id);
                    bool green = phase.HasValue && phase.Value.Green != null && phase.Value.Green == connector.Group;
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
                        else if (stage == 2) greenSeen = true;
                    }
                    // the red the controller gave the lane's group: from the end of its green (after the clearance) to its next green
                    if (stage == 2 && green && !double.IsNaN(redFrom) && double.IsNaN(redLength)) redLength = runner.SimTime - redFrom;
                    // the staging point and the wait there for the end of the lane's green
                    if (stage == 0)
                    {
                        if (onLane) target = Math.Min(target, Math.Max(0, (toLine - staging) * 0.45));
                        if (onLane && toLine < staging + 1.5 && speed < 0.4f) { stage = 1; stagedAt = runner.SimTime; }
                    }
                    else if (stage == 1)
                    {
                        target = 0;
                        if (green) sawGreen = true;
                        if (sawGreen && !green) { stage = 2; trigger = "green-ended"; redFrom = runner.SimTime; }
                        else if (runner.SimTime - stagedAt > redWait) { stage = 2; trigger = "timeout"; }
                        if (stage == 2) ctx.Note("drive.stagedS", F(runner.SimTime - stagedAt));
                    }
                    // car following: never drive into a traffic car ahead (centres 8 m apart at a stop)
                    double ahead = double.PositiveInfinity;
                    foreach (var other in runner.Traffic.Cars)
                    {
                        Vector2 rel = new Vector2((float)other.Pose.X, (float)other.Pose.Z) - pos;
                        float along = Vector2.Dot(rel, fwd), side = Mathf.Abs(rel.x * fwd.y - rel.y * fwd.x);
                        if (along > 0f && along < 45f && side < 2.0f) ahead = Math.Min(ahead, along);
                    }
                    if (!double.IsInfinity(ahead)) target = Math.Min(target, Math.Max(0, (ahead - 8) * 0.5));

                    bool waitingAtRed = stage == 2 && onLane && toLine < 40 && !green && speed < 0.5f;
                    waited.Look(runner.SimTime, waitingAtRed); // the clock redLengthS is read from
                    double waitedS = waited.Seconds;
                    if (waitingAtRed)
                    {
                        int behind = 0;
                        foreach (var other in runner.Traffic.Cars)
                        {
                            Vector2 rel = new Vector2((float)other.Pose.X, (float)other.Pose.Z) - pos;
                            float along = Vector2.Dot(rel, fwd), side = Mathf.Abs(rel.x * fwd.y - rel.y * fwd.x);
                            if (along < 0f && along > -30f && side < 2.2f) behind++;
                        }
                        queuedAtRed = Math.Max(queuedAtRed, behind);
                    }
                    if (!shotStop && waitingAtRed && waitedS >= 0.5)
                    {
                        shotStop = true;
                        yield return Shot($"{tier}-drive-line");
                    }
                    if (!shotRear && stage == 2 && ((waitingAtRed && waitedS >= 3) || (waitedS >= 0.5 && green && speed < 0.5f)))
                    {
                        shotRear = true;
                        yield return RearShot($"{tier}-drive-line-rear");
                    }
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
                    double lookDist = LookAhead + Math.Max(0, speed) * LookPerMps;
                    Vector2 targetPoint = points[points.Count - 1];
                    float remaining = (float)lookDist;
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

                // ---- the hold: the car sits in its lane until a traffic car has queued behind it (at most --hold s) ----
                double hold = Num("hold", 45);
                double holdStart = runner.SimTime, holdEnd = holdStart + hold, settledAt = double.NaN;
                double minBehind = double.PositiveInfinity;
                int honks0 = runner.Honks, queued = 0;
                while (runner.SimTime < holdEnd)
                {
                    yield return null;
                    Watch();
                    Vector2 pos = JsXZ(car.Model.position);
                    Vector2 fwd = Heading(JsYaw(car.Model));
                    int behind = 0;
                    bool stoppedClose = false;
                    foreach (var other in runner.Traffic.Cars)
                    {
                        Vector2 rel = new Vector2((float)other.Pose.X, (float)other.Pose.Z) - pos;
                        float along = Vector2.Dot(rel, fwd), side = Mathf.Abs(rel.x * fwd.y - rel.y * fwd.x);
                        if (along < 0f && along > -30f && side < 2.2f)
                        {
                            behind++;
                            minBehind = Math.Min(minBehind, -along);
                            if (-along < 16f && other.Speed < 0.3) stoppedClose = true;
                        }
                    }
                    queued = Math.Max(queued, behind);
                    if (stoppedClose && double.IsNaN(settledAt)) settledAt = runner.SimTime;
                    if (!double.IsNaN(settledAt) && runner.SimTime > settledAt + 2) break;
                }
                yield return RearShot($"{tier}-drive-hold");
                Keys();
                Watch();

                int impacts = car.Rig.Crashes.Impacts - impacts0;
                ctx.Note("drive.seconds", F(runner.SimTime - gameStart));
                ctx.Note("drive.realSeconds", F(Time.realtimeSinceStartup - t0));
                ctx.Note("drive.crossed", crossed ? "true" : "false");
                ctx.Note("drive.redTrigger", trigger);
                ctx.Note("drive.greenSeen", greenSeen ? "true" : "false");
                ctx.Note("drive.enteredOnRed", ranRed ? "true" : "false");
                ctx.Note("drive.waitedAtRedS", F(waited.Seconds));
                ctx.Note("drive.waitedAtRedLooks", waited.Looks.ToString(inv));
                ctx.Note("drive.redLengthS", double.IsNaN(redLength) ? "-" : F(redLength));
                ctx.Note("drive.queuedBehindAtRed", queuedAtRed.ToString(inv));
                ctx.Note("drive.maxSpeedMps", F(maxSpeed));
                ctx.Note("drive.minCentreGapM", double.IsInfinity(minGap) ? "none" : F(minGap));
                ctx.Note("drive.minBoxGapM", double.IsInfinity(minBoxGap) ? "none" : F(minBoxGap));
                ctx.Note("drive.maxProxies", proxiesMax.ToString(inv));
                ctx.Note("drive.maxDrawn", drawnMax.ToString(inv));
                ctx.Note("drive.honks", runner.Honks.ToString(inv));
                ctx.Note("drive.honksInHold", (runner.Honks - honks0).ToString(inv));
                ctx.Note("drive.impacts", impacts.ToString(inv));
                ctx.Note("drive.holdS", F(runner.SimTime - holdStart));
                ctx.Note("drive.holdQueuedMax", queued.ToString(inv));
                ctx.Note("drive.holdNearestBehindM", double.IsInfinity(minBehind) ? "none" : F(minBehind));
                ctx.Note("drive.simCars", runner.Traffic.Count.ToString(inv));
                if (!crossed) ctx.Fail(FailCode, $"the car never reached {junction.Id}");
                if (ranRed) ctx.Fail(FailCode, $"the car entered {junction.Id} on a red light");
                if (waited.Seconds < 1) ctx.Fail(FailCode, $"the car waited {waited.Seconds:0.0} s at a red light (at least 1 s expected; trigger {trigger})");
                if (minBoxGap < MinBoxGap) ctx.Fail(FailCode, $"a traffic car came within {minBoxGap:0.00} m of the player car's body (at least {MinBoxGap} m expected)");
                if (runner.ProxiesLive == 0 && proxiesMax == 0 && runner.Traffic.Count > 0) ctx.Note("drive.noProxies", "no traffic car came within 24 m of the player car on this tier");
            }

            static Vector2 Heading(float jsYaw) => new Vector2(Mathf.Sin(jsYaw), Mathf.Cos(jsYaw));

            /// <summary>A view from ahead of the player car back along its lane: the cars queued behind it.</summary>
            IEnumerator RearShot(string name)
            {
                chase.enabled = false;
                Vector3 f = car.Model.forward;
                f.y = 0f;
                f.Normalize();
                Vector3 c = car.Model.position;
                cam.transform.position = c + f * 7f + Vector3.up * 3.6f;
                cam.transform.rotation = Quaternion.LookRotation(c - f * 14f + Vector3.up * 0.6f - cam.transform.position, Vector3.up);
                yield return Shot(name);
                chase.enabled = true;
                chase.Snap();
            }

            static Vector2[] Corners(Vector2 p, Vector2 f, float width, float length)
            {
                Vector2 r = new Vector2(f.y, -f.x);
                Vector2 a = f * (length * 0.5f), b = r * (width * 0.5f);
                return new[] { p + a + b, p + a - b, p - a - b, p - a + b };
            }

            static float SegmentDistance(Vector2 x, Vector2 a, Vector2 b)
            {
                Vector2 ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(x - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                return (x - (a + ab * t)).magnitude;
            }

            /// <summary>The distance between two oriented car footprints (0 when they overlap).</summary>
            internal static double BoxGap(Vector2 pa, Vector2 fa, float wa, float la, Vector2 pb, Vector2 fb, float wb, float lb)
            {
                var ca = Corners(pa, fa, wa, la);
                var cb = Corners(pb, fb, wb, lb);
                bool separated = false;
                foreach (var axis in new[] { fa, new Vector2(fa.y, -fa.x), fb, new Vector2(fb.y, -fb.x) })
                {
                    float minA = float.MaxValue, maxA = float.MinValue, minB = float.MaxValue, maxB = float.MinValue;
                    foreach (var c in ca) { float v = Vector2.Dot(c, axis); minA = Mathf.Min(minA, v); maxA = Mathf.Max(maxA, v); }
                    foreach (var c in cb) { float v = Vector2.Dot(c, axis); minB = Mathf.Min(minB, v); maxB = Mathf.Max(maxB, v); }
                    if (maxA < minB || maxB < minA) { separated = true; break; }
                }
                if (!separated) return 0;
                float best = float.MaxValue;
                for (int i = 0; i < 4; i++)
                {
                    for (int j = 0; j < 4; j++)
                    {
                        best = Mathf.Min(best, SegmentDistance(ca[i], cb[j], cb[(j + 1) % 4]));
                        best = Mathf.Min(best, SegmentDistance(cb[i], ca[j], ca[(j + 1) % 4]));
                    }
                }
                return best;
            }
        }
    }
}
