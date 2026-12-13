using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using GameSystems.Traffic;
using NUnit.Framework;
using OpenCity.Tests;
using OpenCity.Traffic;

namespace OpenCity.Traffic.Tests
{
    static class Project
    {
        static string root;

        public static string Root
        {
            get
            {
                if (root != null) return root;
                for (var d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); d != null; d = d.Parent)
                    if (File.Exists(Path.Combine(d.FullName, "opencity.lock.json"))) return root = d.FullName;
                throw new DirectoryNotFoundException("no opencity.lock.json above the test directory");
            }
        }

        public static string ExportDir => Path.Combine(Root, "Assets", "OpenCity", "Imported", "CityExport~");
        public static LaneGraph Graph => graph ??= CityLaneGraph.Parse(File.ReadAllText(Path.Combine(ExportDir, "graph.json")));
        static LaneGraph graph;
        public static JsonElement Reference => JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "docs", "evidence", "u6", "js-reference.json"))).RootElement;
        /// <summary>The run's observer: the signalled junction nearest the player spawn.</summary>
        public static double[] Spawn
        {
            get
            {
                var p = JsonDocument.Parse(File.ReadAllText(Path.Combine(ExportDir, "layout.json"))).RootElement.GetProperty("spawns").GetProperty("player").GetProperty("position");
                var j = CityLaneGraph.NearestSignal(Graph, p[0].GetDouble(), p[2].GetDouble());
                return new[] { j.X, j.Z };
            }
        }
    }

    public class TrafficTests
    {
        [Test]
        public void GraphLoaderReadsTheExport()
        {
            var g = Project.Graph;
            Assert.That(g.Edges.Count, Is.EqualTo(1232));
            Assert.That(g.Nodes.Count, Is.EqualTo(680));
            Assert.That(g.Intersections.Count, Is.EqualTo(86));
            Assert.That(g.Intersections.Count(j => j.Mode == "signal"), Is.EqualTo(43));
            var connector = g.Edges.First(e => e.Kind == "connector");
            Assert.That(connector.Path.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(connector.Intersection, Is.Not.Null);
            Assert.That(g.Edges.First(e => e.Kind == "lane").Path[0].X, Is.Not.EqualTo(0).Or.Not.EqualTo(double.NaN));
            var net = new TrafficGraph(g, new TrafficGraphOptions { ParallelSpacing = 0 });
            Assert.That(net.Lanes.Count, Is.EqualTo(g.Edges.Count(e => e.Kind == "lane")));
        }

        [Test]
        public void SignalFacesStandOnTheExportsPoles()
        {
            var g = Project.Graph;
            var byId = g.Edges.ToDictionary(e => e.Id);
            var junctions = g.Intersections.ToDictionary(j => j.Id);
            int poles = 0;
            foreach (string file in Directory.GetFiles(Path.Combine(Project.ExportDir, "tiles"), "*.json"))
            {
                var tile = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
                if (!tile.TryGetProperty("signalPoles", out var list)) continue;
                foreach (var pole in list.EnumerateArray())
                {
                    var j = junctions[pole.GetProperty("intersection").GetString()];
                    var classes = new List<string>();
                    foreach (string id in j.Incoming) if (byId.TryGetValue(id, out var e) && e.Class != null && !classes.Contains(e.Class)) classes.Add(e.Class);
                    int sx = pole.GetProperty("dx").GetDouble() < 0 ? 1 : -1, sz = pole.GetProperty("dz").GetDouble() < 0 ? 1 : -1;
                    SignalHeadLayout.PoleFoot(j, classes, sx, sz, out double x, out double z);
                    Assert.That(x, Is.EqualTo(pole.GetProperty("x").GetDouble()).Within(0.001), pole.GetProperty("id").GetString());
                    Assert.That(z, Is.EqualTo(pole.GetProperty("z").GetDouble()).Within(0.001), pole.GetProperty("id").GetString());
                    poles++;
                }
            }
            Assert.That(poles, Is.EqualTo(172));
            Assert.That(poles, Is.EqualTo(g.Intersections.Count(j => j.Mode == "signal") * 4));
        }

        [Test]
        public void CarMeshesParse()
        {
            string dir = Path.Combine(Project.Root, "Assets", "OpenCity", "Traffic", "Resources", "OpenCityTraffic", "Cars");
            foreach (string model in CarCatalog.Models)
            {
                var near = CarMeshData.Parse(File.ReadAllBytes(Path.Combine(dir, model + ".near.bytes")));
                var far = CarMeshData.Parse(File.ReadAllBytes(Path.Combine(dir, model + ".far.bytes")));
                TestContext.Progress.WriteLine($"{model}: near {near.Triangles} tris {near.Vertices} verts, far {far.Triangles} tris; {near.Length:0.00} x {near.Width:0.00} x {near.Height:0.00}");
                Assert.That(near.Triangles, Is.InRange(6000, 12060)); // the budgets of tools/traffic/car-parts.json
                Assert.That(far.Triangles, Is.InRange(1200, 2060));
                Assert.That(near.Length, Is.InRange(3.5, 5.5));
                Assert.That(near.Width, Is.InRange(1.5, 2.4));
                // paint, trim, glass, head lamps, tail lamps, bright metal: a car without red tail lamps (the old Vireo) fails here
                foreach (var mesh in new[] { near, far })
                {
                    Assert.That(mesh.Part.Distinct().OrderBy(p => p), Is.EquivalentTo(new byte[] { 0, 1, 2, 3, 4, 10 }));
                    Assert.That(mesh.Index.All(i => i < mesh.Vertices));
                }
                for (int v = 0; v < near.Vertices; v++)
                    if (near.Part[v] == 3) Assert.That(near.Position[v * 3 + 2], Is.GreaterThan(0), "a head lamp at the rear");
                    else if (near.Part[v] == 4) Assert.That(near.Position[v * 3 + 2], Is.LessThan(0), "a tail lamp at the front");
            }
        }

        static string CarFile(string name) => Path.Combine(Project.Root, "Assets", "OpenCity", "Traffic", "Resources", "OpenCityTraffic", "Cars", name + ".bytes");
        static CarCoverage Full(string model) => CarCoverage.Read(Path.Combine(Project.Root, "tools", "traffic", "reference", model + ".coverage.bin"));
        static int[] Indices(CarMeshData m) => m.Index.Select(i => (int)i).ToArray();

        /// <summary>No panel is missing from any traffic car at any level: what the mesh shows with its back faces culled, from the four
        /// sides, above and the four raised quarters, is what the full GameSystems model shows there (CarCoverage).</summary>
        [Test]
        public void NoCarLostAPanel([Values("mote_hatch", "vireo_coupe", "halden_suv")] string model, [Values("near", "far")] string lod)
        {
            Assert.That(CarCatalog.Models, Does.Contain(model));
            Assert.That(CarCatalog.Models.Length, Is.EqualTo(3), "a new traffic car needs its own case here");
            var m = CarMeshData.Parse(File.ReadAllBytes(CarFile(model + "." + lod)));
            var full = Full(model);
            Assert.That(full.Views, Is.EqualTo(9));
            var results = full.Judge(m.Position, Indices(m), m.Part);
            foreach (var r in results) TestContext.Progress.WriteLine($"{model}.{lod} {r}");
            var worst = CarCoverage.Worst(results);
            // the limits of tools/traffic/car-parts.json: the far mesh has 2,000 triangles, so a shut line or a lamp's edge may move by more
            Assert.That(worst.LostPct, Is.LessThan(1.0));
            Assert.That(worst.LargestCm2, Is.LessThan(lod == "near" ? 60.0 : 100.0));
            Assert.That(worst.ThroughCm2, Is.LessThan(120.0));
        }

        /// <summary>The check sees the damage the old meshes had: a door that is gone, a door that only exists as its inner face, a hole of
        /// 20 cm in the tailgate, a door in the wrong material, and a 4 cm slit right through the car.</summary>
        [Test]
        public void TheCoverageCheckSeesALostPanel([Values("near", "far")] string lod, [Values("gone", "inside out", "hole", "wrong part", "slit")] string damage)
        {
            var m = CarMeshData.Parse(File.ReadAllBytes(CarFile("halden_suv." + lod)));
            float At(int corner, int axis) => m.Position[m.Index[corner] * 3 + axis];
            var index = new List<int>();
            var part = (byte[])m.Part.Clone();
            var position = m.Position;
            if (damage == "slit")
            {
                // every triangle twice: what is below a cut at 1 m, and what is more than 4 cm above it; the cut lies along the left view, 4 degrees down
                position = m.Position.Concat(m.Position).ToArray();
                part = m.Part.Concat(m.Part).ToArray();
                for (int v = 0; v < m.Vertices; v++) { int y = v * 3 + 1; float cut = 1f + position[y - 1] * 0.0699f; position[y] = Math.Min(position[y], cut); y += m.Position.Length; position[y] = Math.Max(position[y], cut + 0.04f); }
                index.AddRange(m.Index.Select(i => (int)i)); index.AddRange(m.Index.Select(i => i + m.Vertices));
            }
            else for (int t = 0; t < m.Index.Length; t += 3)
            {
                double x = (At(t, 0) + At(t + 1, 0) + At(t + 2, 0)) / 3, y = (At(t, 1) + At(t + 1, 1) + At(t + 2, 1)) / 3, z = (At(t, 2) + At(t + 1, 2) + At(t + 2, 2)) / 3;
                bool hit = damage == "hole" ? z < m.MinZ + 0.45 && Math.Abs(x) < 0.45 && Math.Abs(y - 0.95) < 0.2 : x > 0.6 && y > 0.45 && y < 1.05 && z > -0.95 && z < 0.1;
                if (hit && damage == "inside out") index.AddRange(new int[] { m.Index[t], m.Index[t + 2], m.Index[t + 1] });
                else if (!hit || damage == "wrong part") index.AddRange(new int[] { m.Index[t], m.Index[t + 1], m.Index[t + 2] });
                if (hit && damage == "wrong part") for (int k = 0; k < 3; k++) part[m.Index[t + k]] = 1;
            }
            var results = Full("halden_suv").Judge(position, index.ToArray(), part);
            var worst = CarCoverage.Worst(results);
            var view = results.OrderByDescending(r => r.LargestCm2).First();
            TestContext.Progress.WriteLine($"{lod}, {damage}: {view}");
            Assert.That(worst.LargestCm2, Is.GreaterThan(100), "the limit of the far mesh");
            if (damage == "slit") Assert.That(worst.ThroughCm2, Is.GreaterThan(120));
            else Assert.That(view.View, damage == "hole" ? Does.StartWith("rear") : Does.Contain("left"));
        }

        /// <summary>A drawn zero normal makes URP's normalize() a NaN, which LOW's bloom spread into a white blob (lane U6): every
        /// drawn vertex has a finite unit normal and every triangle has an area.</summary>
        [Test]
        public void CarMeshNormalsAreFinite()
        {
            string dir = Path.Combine(Project.Root, "Assets", "OpenCity", "Traffic", "Resources", "OpenCityTraffic", "Cars");
            foreach (string model in CarCatalog.Models)
            {
                foreach (string lod in new[] { "near", "far" })
                {
                    var m = CarMeshData.Parse(File.ReadAllBytes(Path.Combine(dir, $"{model}.{lod}.bytes")));
                    int bad = 0, flat = 0;
                    foreach (int v in m.Index.Distinct())
                    {
                        double x = m.Normal[v * 3], y = m.Normal[v * 3 + 1], z = m.Normal[v * 3 + 2];
                        double len = Math.Sqrt(x * x + y * y + z * z);
                        if (double.IsNaN(len) || double.IsInfinity(len) || len < 0.5) bad++;
                    }
                    for (int t = 0; t < m.Index.Length; t += 3)
                    {
                        int a = m.Index[t] * 3, b = m.Index[t + 1] * 3, c = m.Index[t + 2] * 3;
                        double ux = m.Position[b] - m.Position[a], uy = m.Position[b + 1] - m.Position[a + 1], uz = m.Position[b + 2] - m.Position[a + 2];
                        double vx = m.Position[c] - m.Position[a], vy = m.Position[c + 1] - m.Position[a + 1], vz = m.Position[c + 2] - m.Position[a + 2];
                        double cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
                        if (cx * cx + cy * cy + cz * cz < 1e-20) flat++;
                    }
                    Assert.That(bad, Is.Zero, $"{model}.{lod}: drawn vertices without a unit normal");
                    Assert.That(flat, Is.Zero, $"{model}.{lod}: triangles without area");
                }
            }
        }

        /// <summary>The wait at a red is the red's length less the time the car still rolled, whatever the frame rate. The driver decides
        /// once per frame with at least two 120 Hz steps in it; counting two steps per decision (the old rule) loses the rest.</summary>
        [TestCase(120.0), TestCase(60.0), TestCase(45.0), TestCase(33.0), TestCase(20.0)]
        public void TheWaitAtARedIsTimeNotDecisions(double fps)
        {
            const double redFrom = 3.2, stoodFrom = 5.0, redTo = 25.19;
            var clock = new WaitClock();
            double fixedSteps = 0, frame = 1 / fps;
            long decided = -2;
            for (double now = 0; now < 40; now += frame)
            {
                long steps = (long)Math.Floor(now * 120 + 1e-6);
                if (steps - decided < 2) continue;
                decided = steps;
                bool waiting = now >= stoodFrom && now >= redFrom && now < redTo;
                clock.Look(now, waiting);
                if (waiting) fixedSteps += 2 / 120.0;
            }
            TestContext.Progress.WriteLine($"{fps} fps: {clock.Seconds:0.00} s, two steps a decision {fixedSteps:0.00} s, true {redTo - stoodFrom:0.00} s");
            Assert.That(clock.Seconds, Is.EqualTo(redTo - stoodFrom).Within(Math.Max(frame, 2 / 120.0) + 1e-6));
            if (fps < 50) Assert.That(fixedSteps, Is.LessThan(0.8 * (redTo - stoodFrom)), "the old rule undercounts below 60 fps");
        }

        [Test]
        public void TheWaitClockAddsSeparateWaitsAndIgnoresTheRest()
        {
            var clock = new WaitClock();
            foreach (var (now, waiting) in new[] { (0.0, false), (1.0, true), (1.5, true), (2.0, false), (9.0, false), (10.0, true), (10.25, false), (10.25, true), (10.0, true) }) clock.Look(now, waiting);
            Assert.That(clock.Seconds, Is.EqualTo(1.25).Within(1e-9));
        }

        [Test]
        public void CatalogIsDeterministicAndCoversTheModels()
        {
            var counts = new int[3];
            for (int i = 0; i < 3000; i++) counts[CarCatalog.ModelOf("traffic-" + i)]++;
            Assert.That(counts.All(c => c > 400), Is.True, string.Join(",", counts));
            Assert.That(CarCatalog.ModelOf("traffic-17"), Is.EqualTo(CarCatalog.ModelOf("traffic-17")));
            Assert.That(CarCatalog.PaintOf(0.999), Is.EqualTo(7));
            Assert.That(CarCatalog.PaintOf(0), Is.EqualTo(0));
            Assert.That(CarCatalog.Pack(5, 9, true), Is.EqualTo(5u | (9u << 3) | 128u));
            Assert.That(CarCatalog.PackLamp(SignalLamp.Green), Is.EqualTo(4u));
            Assert.That(CarCatalog.PackLamp(SignalLamp.Amber), Is.EqualTo(2u));
            Assert.That(CarCatalog.PackLamp(SignalLamp.Red), Is.EqualTo(1u));
            Assert.That(CarCatalog.PackLamp(SignalLamp.Left), Is.EqualTo(8u));
        }

        [Test]
        public void ProtectedLeftLightsOnlyTheFacesTheTurningLaneSees()
        {
            // every protected-left connector of the export: its group's sign is its entry lane's direction of travel, the faces that
            // show the arrow look back against that travel; every other face of the junction, the opposite approach included, is red
            var g = Project.Graph;
            var byId = g.Edges.ToDictionary(e => e.Id);
            var net = new TrafficGraph(g, new TrafficGraphOptions { ParallelSpacing = 0 });
            int checkedLefts = 0, arrows = 0;
            var seen = new HashSet<string>();
            foreach (var key in net.ById.Keys)
            {
                var c = net.ById.Get(key);
                if (!c.IsConnector || c.Group == null || !c.Group.Contains(":") || !seen.Add(c.Intersection + "|" + c.Group)) continue;
                var j = g.Intersections.First(i => i.Id == c.Intersection);
                if (j.Mode != "signal") continue;
                var classes = new List<string>();
                foreach (string id in j.Incoming) if (byId.TryGetValue(id, out var e) && e.Class != null && !classes.Contains(e.Class)) classes.Add(e.Class);
                var entry = net.ById.Get(c.Incoming);
                string axis = c.Group.Substring(0, 1);
                int sign = c.Group.EndsWith("-1") ? -1 : 1;
                double travel = axis == "x" ? entry.Raw.DirectionX : entry.Raw.DirectionZ;
                Assert.That(Math.Sign(travel), Is.EqualTo(sign), $"{c.Id}: group {c.Group}, lane direction {entry.Raw.DirectionX},{entry.Raw.DirectionZ}");
                var phase = new SignalState { Green = c.Group, Interval = "green" };
                int lit = 0;
                foreach (var h in SignalHeadLayout.Heads(j, classes))
                {
                    var lamp = SignalHeadLayout.Lamp(phase, h);
                    bool turning = h.Axis == axis && SignalHeadLayout.Approach(h) == sign;
                    Assert.That(lamp, Is.EqualTo(turning ? SignalLamp.Left : SignalLamp.Red), $"{j.Id} {c.Group}: face {h.Axis} facing {h.Facing}");
                    if (!turning) continue;
                    lit++;
                    // it looks back against the turning lane's travel, towards the cars it serves
                    Assert.That(h.Facing, Is.EqualTo(-sign));
                }
                Assert.That(lit, Is.EqualTo(4), $"{j.Id} {c.Group}: two corners, arm and pedestal");
                arrows += lit;
                checkedLefts++;
            }
            Assert.That(checkedLefts, Is.GreaterThan(0), "the export has protected lefts");
            TestContext.WriteLine($"protected-left groups checked: {checkedLefts}, arrow faces {arrows}");
        }

        /// <summary>The acceptance bound is 2% of the JS count; the port is exact on .NET, so the bound only has to hold (and is reported when it is not zero).</summary>
        static void Within2(double actual, double expected, string what)
        {
            double tolerance = Math.Abs(expected) * 0.02;
            Assert.That(actual, Is.EqualTo(expected).Within(tolerance), what);
        }

        [Test]
        public void RunsMatchTheJsReferenceOnEveryTier([Values("HIGH", "MEDIUM", "LOW", "MINIMAL")] string tier, [Values(7, 1704, 20261210)] int seed)
        {
            var reference = Project.Reference;
            var expected = reference.GetProperty("tiers").GetProperty(tier).GetProperty(seed.ToString());
            var spawn = Project.Spawn;
            var quality = (Quality)Enum.Parse(typeof(Quality), tier, true);
            var report = TrafficRun.Run(new TrafficRunOptions { Graph = Project.Graph, Seconds = reference.GetProperty("seconds").GetDouble(), Seed = seed, ObserverX = spawn[0], ObserverZ = spawn[1], Quality = quality });
            TestContext.Progress.WriteLine($"{tier} {seed}: entries {report.Entries["signal"]}/{report.Entries["stop"]}/{report.Entries["yield"]} (js {expected.GetProperty("entries").GetProperty("signal")}/{expected.GetProperty("entries").GetProperty("stop")}/{expected.GetProperty("entries").GetProperty("yield")}), conflicts {report.Conflicts} (js {expected.GetProperty("conflicts")}), red {report.RedLight}");
            foreach (string mode in new[] { "signal", "stop", "yield" }) Within2(report.Entries[mode], expected.GetProperty("entries").GetProperty(mode).GetInt32(), "entries " + mode);
            Within2(report.Conflicts, expected.GetProperty("conflicts").GetInt32(), "conflicts");
            Assert.That(report.RedLight, Is.EqualTo(expected.GetProperty("redLight").GetInt32()), "red-light runs");
            Assert.That(report.StuckCars.Count, Is.EqualTo(expected.GetProperty("stuckCars").GetInt32()), "stuck cars");
        }

        [Test]
        public void SoakMatchesTheJsReference()
        {
            var reference = Project.Reference;
            var soak = reference.GetProperty("soak");
            var spawn = Project.Spawn;
            var report = TrafficRun.Run(new TrafficRunOptions
            {
                Graph = Project.Graph, Seconds = soak.GetProperty("seconds").GetDouble(), Seed = soak.GetProperty("seed").GetInt64(), ObserverX = spawn[0], ObserverZ = spawn[1],
                Quality = Quality.High, Density = soak.GetProperty("density").GetDouble(),
            });
            TestContext.Progress.WriteLine($"soak: max {report.MaxCars}, entries {string.Join(",", report.Entries)}, conflicts {report.Conflicts}, red {report.RedLight}, stuck {report.StuckCars.Count}, recoveries {report.Stats.Recoveries} (js {soak.GetProperty("recoveries")})");
            Assert.That(report.StuckCars, Is.Empty);
            Assert.That(report.RedLight, Is.EqualTo(soak.GetProperty("redLight").GetInt32()));
            Within2(report.Entries["signal"], soak.GetProperty("entries").GetProperty("signal").GetInt32(), "signal entries");
            Within2(report.Conflicts, soak.GetProperty("conflicts").GetInt32(), "conflicts");
            Assert.That(report.MaxCars, Is.EqualTo(soak.GetProperty("maxCars").GetInt32()));
        }
    }
}
