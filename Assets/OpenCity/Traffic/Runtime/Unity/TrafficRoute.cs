using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GameSystems.Traffic;
using OpenCity.City;
using OpenCity.Look;
using OpenCity.Smoke;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OpenCity.Traffic
{
    /// <summary>
    /// Traffic smoke routes (lane U6):
    ///   traffic-sim    headless, the library on the export's lane graph: one run per seed (--seeds 7,1704,20261210, --seconds 240,
    ///                  --density 1, --tier from the harness), like OpenCity tools/real-traffic-sim.mjs; writes traffic-sim.json (entries by
    ///                  control, red-light runs, conflicts, stuck cars, gridlock recoveries, near-band cars). The 10-minute soak is
    ///                  --seconds 600 --density 1.3462 (35 cars at HIGH).
    ///   traffic-city   the dressed city with the live traffic: the camera stands at a signalled junction (--cam X,Y,Z --at X,Y,Z in the
    ///                  browser frame to override), the sim fast-forwards --warm seconds, shots of the junction, its far band and
    ///                  the signals a few seconds later, then --measure frames of the runner's own CPU time (traffic.cpu*, fails over --cpu-max ms).
    ///                  --night F --hour H as the look route. --busy puts the junction and later shots behind the live car nearest the junction
    ///                  (the tier's car cap can leave none in frame of the fixed camera; MINIMAL has 6 cars in a 60 m disc). Then the sim runs on
    ///                  (at most --left-wait s, 240; 0 skips) to the junction's protected left and shoots it from the turning approach
    ///                  (left-turning: the arrow lit) and the held one (left-held: red); exit 7 if a face shows otherwise.
    /// </summary>
    public static class TrafficRoute
    {
        public const string GraphFile = "Generated/city-graph.json";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            SmokeRoutes.Register("traffic-sim", Sim);
            SmokeRoutes.Register("traffic-city", City);
        }

        public static LaneGraph LoadGraph()
        {
            string path = Path.Combine(Application.streamingAssetsPath, GraphFile);
            return CityLaneGraph.Parse(File.ReadAllText(path));
        }

        static Quality CurrentQuality()
        {
            switch (QualityTiers.Current.ToUpperInvariant())
            {
                case "HIGH": return Quality.High;
                case "MEDIUM": return Quality.Medium;
                case "LOW": return Quality.Low;
                default: return Quality.Minimal;
            }
        }

        static double Num(SmokeRouteContext ctx, string name, double fallback) =>
            double.TryParse(ctx.Option(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;

        static double[] Nums(SmokeRouteContext ctx, string name)
        {
            string text = ctx.Option(name);
            if (string.IsNullOrEmpty(text)) return null;
            return text.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        }

        static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        // ---- traffic-sim ---------------------------------------------------------------------------------------------------------

        static IEnumerator Sim(SmokeRouteContext ctx)
        {
            LaneGraph graph;
            try { graph = LoadGraph(); }
            catch (Exception e) { ctx.Fail(9, "city-graph.json: " + e.Message); yield break; }
            double sx = 0, sz = 0;
            var manifest = CityManifest.Load();
            if (manifest != null) { sx = manifest.spawnX; sz = manifest.spawnZ; }
            // the observer stands at the signalled junction nearest the player spawn, as in tools/traffic/traffic-reference.mjs
            var home = CityLaneGraph.NearestSignal(graph, sx, sz);
            if (home != null) { sx = home.X; sz = home.Z; ctx.Note("traffic.observerJunction", home.Id); }
            double[] at = Nums(ctx, "observer");
            if (at != null) { sx = at[0]; sz = at[1]; }
            var seeds = (ctx.Option("seeds") ?? "7,1704,20261210").Split(',').Select(s => long.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            double seconds = Num(ctx, "seconds", 240), density = Num(ctx, "density", 1);
            var quality = CurrentQuality();
            ctx.Note("traffic.edges", graph.Edges.Count.ToString(CultureInfo.InvariantCulture));
            ctx.Note("traffic.observer", $"{F(sx)},{F(sz)}");
            var json = new StringBuilder("{\"tier\":\"" + QualityTiers.Current + "\",\"seconds\":" + F(seconds) + ",\"density\":" + F(density) + ",\"observer\":[" + F(sx) + "," + F(sz) + "],\"runs\":[");
            bool first = true;
            foreach (long seed in seeds)
            {
                yield return null;
                int nearMax = 0;
                long nearSum = 0, nearSteps = 0;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var report = TrafficRun.Run(new TrafficRunOptions
                {
                    Graph = graph, Seconds = seconds, Seed = seed, ObserverX = sx, ObserverZ = sz, Quality = quality, Density = density,
                    OnStep = (traffic, step, now) =>
                    {
                        if (step % 20 != 0) return;
                        int near = 0;
                        foreach (var car in traffic.Cars)
                        {
                            double dx = car.Pose.X - sx, dz = car.Pose.Z - sz;
                            if (dx * dx + dz * dz <= 58 * 58) near++;
                        }
                        nearMax = Math.Max(nearMax, near);
                        nearSum += near;
                        nearSteps++;
                    },
                });
                double wall = watch.Elapsed.TotalSeconds;
                if (!first) json.Append(',');
                first = false;
                json.Append("{\"seed\":" + seed + ",\"entries\":{\"signal\":" + report.Entries["signal"] + ",\"stop\":" + report.Entries["stop"] + ",\"yield\":" + report.Entries["yield"] + "}"
                    + ",\"redLight\":" + report.RedLight + ",\"rolledStop\":" + report.RolledStop + ",\"stoppedAtStop\":" + report.StoppedAtStop
                    + ",\"turnOk\":" + report.TurnOk + ",\"turnBad\":" + report.TurnBad + ",\"conflicts\":" + report.Conflicts + ",\"maxCars\":" + report.MaxCars
                    + ",\"carsSeen\":" + report.CarsSeen.Count + ",\"stuckCars\":" + report.StuckCars.Count + ",\"longestStandstill\":" + F(report.LongestStandstill)
                    + ",\"recoveries\":" + report.Stats.Recoveries + ",\"spawned\":" + report.Stats.Spawned + ",\"completed\":" + report.Stats.Completed
                    + ",\"nearMax\":" + nearMax + ",\"nearMean\":" + F(nearSteps > 0 ? (double)nearSum / nearSteps : 0) + ",\"steps\":" + report.Steps
                    + ",\"wallSeconds\":" + F(wall) + "}");
                string k = "traffic.seed" + seed;
                ctx.Note(k + ".entries", $"{report.Entries["signal"]}/{report.Entries["stop"]}/{report.Entries["yield"]}");
                ctx.Note(k + ".conflicts", report.Conflicts.ToString(CultureInfo.InvariantCulture));
                ctx.Note(k + ".redLight", report.RedLight.ToString(CultureInfo.InvariantCulture));
                ctx.Note(k + ".stuck", report.StuckCars.Count.ToString(CultureInfo.InvariantCulture));
                ctx.Note(k + ".recoveries", report.Stats.Recoveries.ToString(CultureInfo.InvariantCulture));
                ctx.Note(k + ".maxCars", report.MaxCars.ToString(CultureInfo.InvariantCulture));
                ctx.Note(k + ".nearMax", nearMax.ToString(CultureInfo.InvariantCulture));
                ctx.Note(k + ".wallSeconds", F(wall));
            }
            json.Append("]}");
            File.WriteAllText(Path.Combine(ctx.OutDir, "traffic-sim.json"), json.ToString());
        }

        // ---- traffic-city --------------------------------------------------------------------------------------------------------

        static IEnumerator City(SmokeRouteContext ctx)
        {
            LaneGraph graph;
            try { graph = LoadGraph(); }
            catch (Exception e) { ctx.Fail(9, "city-graph.json: " + e.Message); yield break; }
            var load = SceneManager.LoadSceneAsync(CityRoute.BootScene, LoadSceneMode.Single);
            if (load == null) { ctx.Fail(9, $"scene {CityRoute.BootScene} is not in the build"); yield break; }
            while (!load.isDone) yield return null;
            var streamer = UnityEngine.Object.FindAnyObjectByType<CityStreamer>();
            var origin = UnityEngine.Object.FindAnyObjectByType<FloatingOrigin>();
            var look = UnityEngine.Object.FindAnyObjectByType<CityLook>();
            var cam = Camera.main;
            if (streamer == null || origin == null || cam == null) { ctx.Fail(9, "CityBoot lacks its CityStreamer, FloatingOrigin or main camera"); yield break; }
            var manifest = CityManifest.Load();
            if (look != null)
            {
                look.Night = (float)Num(ctx, "night", 0);
                look.ClockHour = (float)Num(ctx, "hour", look.Night >= 0.5f ? 0 : 12);
                if (!look.Init()) { ctx.Fail(1, "look init failed: " + look.Problem); yield break; }
            }
            streamer.streamInUpdate = false;
            var loading = streamer.LoadAll();
            while (loading.MoveNext()) yield return loading.Current;
            if (look != null) { look.DressPending(); look.Apply(); }

            // the signalled junction nearest the spawn, or the browser-frame --cam / --at
            LaneIntersection junction = null;
            double best = double.MaxValue;
            foreach (var j in graph.Intersections)
            {
                if (j.Mode != "signal") continue;
                double d = (j.X - manifest.spawnX) * (j.X - manifest.spawnX) + (j.Z - manifest.spawnZ) * (j.Z - manifest.spawnZ);
                if (d < best) { best = d; junction = j; }
            }
            if (junction == null) { ctx.Fail(8, "the lane graph has no signalled junction"); yield break; }
            var camAt = Nums(ctx, "cam") ?? new[] { junction.X, 3.4, junction.Z + 24 };
            var lookAt = Nums(ctx, "at") ?? new[] { junction.X, 2.4, junction.Z };
            ctx.Note("traffic.junction", junction.Id);

            var go = new GameObject("TrafficRunner");
            var runner = go.AddComponent<TrafficRunner>();
            runner.origin = origin;
            runner.observer = cam.transform;
            runner.View = cam; // the browser's camera visibility for spawns and despawns (life.js createVisibility)
            runner.Density = Num(ctx, "density", 1);
            void Place(double[] eye, double[] target)
            {
                var e = origin.ToEngine(-eye[0], eye[1], eye[2]);
                var t = origin.ToEngine(-target[0], target[1], target[2]);
                cam.transform.SetPositionAndRotation(e, Quaternion.LookRotation(t - e, Vector3.up));
                cam.fieldOfView = 59f;
            }
            Place(camAt, lookAt);
            yield return null;
            Place(camAt, lookAt);
            bool busy = ctx.Flag("busy");
            if (!runner.Begin(graph, (long)Num(ctx, "seed", 7), CurrentQuality())) { ctx.Fail(1, "traffic did not start"); yield break; }
            ctx.Note("traffic.signalJunctions", runner.Signals.Junctions.ToString(CultureInfo.InvariantCulture));
            ctx.Note("traffic.signalFaces", runner.Signals.Faces.ToString(CultureInfo.InvariantCulture));

            // --busy: the camera follows the live car nearest the junction, 16 m behind it and 3.4 m up, looking 14 m past it
            bool BusyView(out double[] eye, out double[] target)
            {
                eye = camAt; target = lookAt;
                TrafficCar pick = null;
                double bestD = 60 * 60;
                foreach (var car in runner.Traffic.Cars)
                {
                    double dx = car.Pose.X - junction.X, dz = car.Pose.Z - junction.Z;
                    double d2 = dx * dx + dz * dz;
                    if (d2 < bestD) { bestD = d2; pick = car; }
                }
                if (pick == null) return false;
                double fx = Math.Sin(pick.Pose.Yaw), fz = Math.Cos(pick.Pose.Yaw);
                eye = new[] { pick.Pose.X - fx * 16, 3.4, pick.Pose.Z - fz * 16 };
                target = new[] { pick.Pose.X + fx * 14, 1.2, pick.Pose.Z + fz * 14 };
                return true;
            }
            void Frame(double[] eyeAt, double[] targetAt)
            {
                if (!busy) { Place(eyeAt, targetAt); return; }
                if (BusyView(out var e, out var t)) Place(e, t); else Place(eyeAt, targetAt);
            }
            IEnumerator Settle(double[] eyeAt, double[] targetAt, int frames)
            {
                for (int i = 0; i < frames; i++) { Frame(eyeAt, targetAt); yield return null; }
                Frame(eyeAt, targetAt);
            }

            // fast-forward the sim (cars spawn at their band rates), then let frames pass so the views and signals settle
            runner.FastForward(Num(ctx, "warm", 90));
            yield return Settle(camAt, lookAt, 30);
            string tier = QualityTiers.Current.ToLowerInvariant();
            yield return new WaitForEndOfFrame();
            if (busy) ctx.Note("traffic.busyView", BusyView(out _, out _) ? "car" : "none");
            var shot = ctx.Shot($"{tier}-junction");
            if (shot.Problem != null) { ctx.Fail(1, "shot junction: " + shot.Problem); yield break; }
            ctx.Note("traffic.drawn", runner.Drawn.ToString(CultureInfo.InvariantCulture));
            ctx.Note("traffic.drawnFar", runner.DrawnFar.ToString(CultureInfo.InvariantCulture));
            ctx.Note("traffic.cars", runner.Traffic.Count.ToString(CultureInfo.InvariantCulture));
            ctx.Note("traffic.signalShot1", runner.Signals.Describe(junction.Id));

            // the far band: from above the junction along the street, cars at distance in the far mesh
            var farEye = Nums(ctx, "far-cam") ?? new[] { junction.X, 16, junction.Z + 30 };
            var farAt = Nums(ctx, "far-at") ?? new[] { junction.X, 0, junction.Z - 110 };
            Place(farEye, farAt);
            for (int i = 0; i < 10; i++) yield return null;
            Place(farEye, farAt);
            yield return new WaitForEndOfFrame();
            shot = ctx.Shot($"{tier}-far");
            if (shot.Problem != null) { ctx.Fail(1, "shot far: " + shot.Problem); yield break; }
            ctx.Note("traffic.drawnFarShot", runner.DrawnFar.ToString(CultureInfo.InvariantCulture));

            // a phase later: the same junction, lamps changed
            Place(camAt, lookAt);
            runner.FastForward(Num(ctx, "later", 14));
            yield return Settle(camAt, lookAt, 20);
            yield return new WaitForEndOfFrame();
            shot = ctx.Shot($"{tier}-later");
            if (shot.Problem != null) { ctx.Fail(1, "shot later: " + shot.Problem); yield break; }
            ctx.Note("traffic.signalShot2", runner.Signals.Describe(junction.Id));

            // the protected left: run the sim on until the junction's green group is a left ("axis:s", the stage of the cars travelling s
            // along the axis), then look at it from the turning approach (its faces show the arrow) and from the opposite, held approach
            // (its faces stay red). At most --left-wait s of game time; a tier with no left call in that time notes it and goes on.
            if (Num(ctx, "left-wait", 240) > 0)
            {
                double leftWait = Num(ctx, "left-wait", 240), waited = 0;
                string group = null;
                while (waited < leftWait)
                {
                    var p = runner.Traffic.Phase(junction.Id);
                    if (p.HasValue && p.Value.Interval == "green" && p.Value.Green != null && p.Value.Green.Contains(":")) { group = p.Value.Green; break; }
                    runner.FastForward(0.25);
                    waited += 0.25;
                }
                ctx.Note("traffic.leftWaitS", F(waited));
                if (group == null) ctx.Note("traffic.leftGroup", "none");
                else
                {
                    string axis = group.Substring(0, 1);
                    int sign = group.EndsWith("-1", StringComparison.Ordinal) ? -1 : 1;
                    ctx.Note("traffic.leftGroup", group);
                    // the turning cars come from the -sign side of the junction, the held ones from the +sign side
                    double[] Eye(int side) => axis == "x" ? new[] { junction.X + side * 26, 3.4, junction.Z + side * 4 } : new[] { junction.X - side * 4, 3.4, junction.Z + side * 26 };
                    var centre = new[] { junction.X, 3.2, junction.Z };
                    string[] names = { "left-turning", "left-held" };
                    int[] sides = { -sign, sign };
                    int turningIndex = Array.IndexOf(SignalHeads.ApproachAxis, axis) + (sign > 0 ? 0 : 1), heldIndex = turningIndex + (sign > 0 ? 1 : -1);
                    for (int k = 0; k < 2; k++)
                    {
                        var eye = Eye(sides[k]);
                        Place(eye, centre);
                        for (int i = 0; i < 4; i++) { yield return null; Place(eye, centre); }
                        yield return new WaitForEndOfFrame();
                        var p = runner.Traffic.Phase(junction.Id);
                        shot = ctx.Shot($"{tier}-{names[k]}");
                        if (shot.Problem != null) { ctx.Fail(1, $"shot {names[k]}: " + shot.Problem); yield break; }
                        runner.Signals.Shown(junction.Id, out var lamps);
                        ctx.Note($"traffic.{names[k]}", runner.Signals.Describe(junction.Id) + $" (phase {p?.Green} {p?.Interval})");
                        // the check: while the left is on, the turning approach shows the arrow (or its amber) and the held approach red
                        if (p.HasValue && p.Value.Green == group)
                        {
                            var turning = lamps[turningIndex];
                            if (turning != SignalLamp.Left && turning != SignalLamp.Amber) ctx.Fail(7, $"protected left {group}: the turning approach shows {turning}");
                            if (lamps[heldIndex] != SignalLamp.Red) ctx.Fail(7, $"protected left {group}: the held approach shows {lamps[heldIndex]}");
                        }
                    }
                }
            }

            // the runner's own CPU time per frame at this tier, from the junction camera
            Place(camAt, lookAt);
            runner.FrameMs.Clear();
            runner.TickMs.Clear();
            int frames = (int)Num(ctx, "measure", 600);
            for (int i = 0; i < frames; i++) yield return null;
            var s = FrameStats.Summarize(runner.FrameMs.Select(v => (double)v));
            var t = FrameStats.Summarize(runner.TickMs.Select(v => (double)v));
            ctx.Note("traffic.cpuMeanMs", F(s.Mean));
            ctx.Note("traffic.cpuP95Ms", F(s.P95));
            ctx.Note("traffic.cpuMaxMs", F(s.Max));
            ctx.Note("traffic.tickMeanMs", F(t.Mean));
            ctx.Note("traffic.tickP95Ms", F(t.P95));
            ctx.Note("traffic.drawnEnd", runner.Drawn.ToString(CultureInfo.InvariantCulture));
            var stats = runner.Traffic.Stats();
            ctx.Note("traffic.spawned", stats.Spawned.ToString(CultureInfo.InvariantCulture));
            ctx.Note("traffic.entries", stats.Entries.ToString(CultureInfo.InvariantCulture));
            ctx.Note("traffic.simSeconds", F(runner.SimTime));
            double cpuMax = Num(ctx, "cpu-max", 1.5);
            if (s.Mean > cpuMax) ctx.Fail(7, $"traffic CPU {s.Mean:F2} ms per frame over {cpuMax} ms at {tier}");
        }
    }
}
