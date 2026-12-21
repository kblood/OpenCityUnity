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
                bool truck = model == "tolvan_box";
                Assert.That(near.Triangles, Is.InRange(6000, 12060)); // the budgets of tools/traffic/car-parts.json (the truck's far: 3000)
                Assert.That(far.Triangles, Is.InRange(1200, truck ? 3060 : 2060));
                Assert.That(near.Length, truck ? Is.InRange(7.0, 8.0) : Is.InRange(3.5, 5.6));
                Assert.That(near.Width, truck ? Is.InRange(2.4, 3.2) : Is.InRange(1.5, 2.4)); // over the mirrors: the truck's stand 0.3 m out
                Assert.That(near.Height, truck ? Is.InRange(3.0, 3.6) : Is.InRange(1.0, 2.0));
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
        public void NoCarLostAPanel([Values("mote_hatch", "vireo_coupe", "halden_suv", "linden_saloon", "skarv_gt", "tolvan_box")] string model,
            [Values("near", "far")] string lod)
        {
            Assert.That(CarCatalog.Models, Does.Contain(model));
            Assert.That(CarCatalog.Models.Length, Is.EqualTo(6), "a new traffic car needs its own case here");
            var m = CarMeshData.Parse(File.ReadAllBytes(CarFile(model + "." + lod)));
            var full = Full(model);
            Assert.That(full.Views, Is.EqualTo(9));
            var results = full.Judge(m.Position, Indices(m), m.Part);
            foreach (var r in results) TestContext.Progress.WriteLine($"{model}.{lod} {r}");
            var worst = CarCoverage.Worst(results);
            // the limits of tools/traffic/car-parts.json: the far mesh has 2,000 triangles, so a shut line or a lamp's edge may move by more;
            // the truck's own (its side is 2.4 times a car's: the cab's sill line 252 cm2 near, 152 cm2 at its 3,000-triangle far)
            bool truck = model == "tolvan_box";
            Assert.That(worst.LostPct, Is.LessThan(1.0));
            Assert.That(worst.LargestCm2, Is.LessThan(lod == "near" ? (truck ? 300.0 : 60.0) : (truck ? 200.0 : 100.0)));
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
            // the city-wide mix (catalog.js TRAFFIC: mote 46, vireo 27, halden 16, tolvan 6, linden 5, skarv 3 of 103)
            var counts = new int[CarCatalog.Models.Length];
            for (int i = 0; i < 10000; i++) counts[CarCatalog.ModelOf("traffic-" + i)]++;
            double[] share = { 46, 27, 16, 5, 3, 6 };
            for (int m = 0; m < counts.Length; m++)
                Assert.That(counts[m] / 10000.0, Is.EqualTo(share[m] / 103).Within(0.015), CarCatalog.Models[m] + ": " + string.Join(",", counts));
            Assert.That(CarCatalog.ModelOf("traffic-17"), Is.EqualTo(CarCatalog.ModelOf("traffic-17")));
            Assert.That(CarCatalog.PaintOf(0.999), Is.EqualTo(7));
            Assert.That(CarCatalog.PaintOf(0), Is.EqualTo(0));
            Assert.That(CarCatalog.Pack(5, 9, true), Is.EqualTo(5u | (9u << 3) | 128u));
            Assert.That(CarCatalog.PackLamp(SignalLamp.Green), Is.EqualTo(4u));
            Assert.That(CarCatalog.PackLamp(SignalLamp.Amber), Is.EqualTo(2u));
            Assert.That(CarCatalog.PackLamp(SignalLamp.Red), Is.EqualTo(1u));
            Assert.That(CarCatalog.PackLamp(SignalLamp.Left), Is.EqualTo(8u));
        }

        /// <summary>BACKLOG 24: the old three keep their indices; every model has its meshes' tables (indicators, proxy box).</summary>
        [Test]
        public void TheSixModelsKeepTheirIndices()
        {
            Assert.That(CarCatalog.Models, Is.EqualTo(new[] { "mote_hatch", "vireo_coupe", "halden_suv", "linden_saloon", "skarv_gt", "tolvan_box" }));
            Assert.That(CarCatalog.Models[CarCatalog.PoliceModel], Is.EqualTo("halden_suv"), "the police drive the Halden");
            Assert.That(CarCatalog.IndicatorBoxes.Length, Is.EqualTo(CarCatalog.Models.Length));
            Assert.That(CarCatalog.ProxyBoxes.Length, Is.EqualTo(CarCatalog.Models.Length));
            for (int m = 0; m < 3; m++) Assert.That(CarCatalog.ProxyBoxes[m], Is.EqualTo(new[] { 1.9f, 1.45f, 4.5f, 0f }), "the old three keep the one car box");
            for (int m = 0; m < 3; m++) Assert.That(CarCatalog.ProfileOf(m), Is.Null, "the old three drive the default");
            Assert.That(CarCatalog.IndexOf("tolvan_box"), Is.EqualTo(CarCatalog.Tolvan));
            Assert.That(CarCatalog.IndexOf("bus"), Is.EqualTo(-1));
        }

        /// <summary>A new car's proxy box is its near mesh's body (the mirrors may stand out a little), so the truck is not driven through.</summary>
        [Test]
        public void TheProxyBoxesFitTheNewCars([Values(3, 4, 5)] int model)
        {
            var near = CarMeshData.Parse(File.ReadAllBytes(CarFile(CarCatalog.Models[model] + ".near")));
            var b = CarCatalog.ProxyBoxes[model];
            TestContext.Progress.WriteLine($"{CarCatalog.Models[model]}: mesh {near.Length:0.00} x {near.Width:0.00} x {near.Height:0.00}, box {b[2]} x {b[0]} x {b[1]}");
            Assert.That(b[2], Is.EqualTo(near.Length).Within(0.15), "length");
            Assert.That(b[0], Is.InRange(near.Width - (model == CarCatalog.Tolvan ? 0.7 : 0.35), near.Width + 0.05), "width (without the mirrors)");
            Assert.That(b[1], Is.EqualTo(near.Height).Within(0.15), "height");
        }

        /// <summary>How far a box reaches along its lane (the roadblock keeps its truck off the junction with it): straight, its half
        /// length moved by the box's centre; square across, its half width; turned 68 degrees (RoadblockRules.CarAngle), the truck 2.7 m.</summary>
        [Test]
        public void ABoxReachesAlongItsLaneAsItStands()
        {
            CarCatalog.LaneReach(CarCatalog.Tolvan, 0, out double ahead, out double behind);
            Assert.That(ahead, Is.EqualTo(3.81 - 0.30).Within(1e-4));
            Assert.That(behind, Is.EqualTo(3.81 + 0.30).Within(1e-4));
            CarCatalog.LaneReach(CarCatalog.Tolvan, Math.PI, out ahead, out behind);
            Assert.That(ahead, Is.EqualTo(3.81 + 0.30).Within(1e-4), "turned round, its long back is ahead");
            CarCatalog.LaneReach(CarCatalog.Tolvan, Math.PI / 2, out ahead, out behind);
            Assert.That(ahead, Is.EqualTo(1.235).Within(1e-4));
            Assert.That(behind, Is.EqualTo(1.235).Within(1e-4));
            CarCatalog.LaneReach(CarCatalog.Tolvan, 68 * Math.PI / 180, out ahead, out behind);
            Assert.That(ahead, Is.InRange(2.4, 2.6));
            Assert.That(behind, Is.InRange(2.6, 2.8));
            CarCatalog.LaneReach(CarCatalog.Halden, 0, out ahead, out behind);
            Assert.That(ahead, Is.EqualTo(2.25).Within(1e-4));
            Assert.That(behind, Is.EqualTo(2.25).Within(1e-4));
        }

        /// <summary>The district mixes (catalog.js DISTRICT_TRAFFIC): the docks run on trucks, downtown has the most saloons and sports cars,
        /// a district the browser has no table for takes the city-wide one.</summary>
        [Test]
        public void TheDistrictMixesFollowTheBrowser()
        {
            int[] Count(string district)
            {
                var counts = new int[CarCatalog.Models.Length];
                for (int i = 0; i < 10000; i++) counts[CarCatalog.CivilianModel("traffic-" + i, district)]++;
                return counts;
            }
            var downtown = Count("downtown");
            Assert.That(downtown[CarCatalog.Linden] / 10000.0, Is.EqualTo(12 / 106.0).Within(0.015));
            Assert.That(downtown[CarCatalog.Skarv] / 10000.0, Is.EqualTo(6 / 106.0).Within(0.015));
            var docks = Count("docks");
            Assert.That(docks[CarCatalog.Tolvan] / 10000.0, Is.EqualTo(56 / 102.0).Within(0.02));
            Assert.That(docks[CarCatalog.Skarv], Is.Zero, "no sports cars at the docks");
            Assert.That(Count("industrial")[CarCatalog.Linden], Is.Zero, "no saloons in industry");
            Assert.That(Count("midrise"), Is.EqualTo(Count(null)), "the real city's midrise takes the city-wide mix, as in the browser");
            Assert.That(Count("suburb"), Is.EqualTo(Count(null)), "'suburb' (real city) is not the browser's 'suburbs'");
            // the roll walks the table in the browser's order: serial 3 rolls 0.854, x 102 = 87.1 in the docks' list, past tolvan 56 and
            // halden 22 into mote 14 (in the models' own order it would land on the truck)
            Assert.That(CarCatalog.CivilianModel("traffic-3", "docks"), Is.EqualTo(CarCatalog.Mote));
        }

        /// <summary>catalog.js trafficModel: the car's own model first (a unit, the roadblock's truck, a parked car pulled out), then
        /// the police's car, then the district's roll, kept on the car.</summary>
        [Test]
        public void ACarsModelIdComesFirst()
        {
            var truck = new TrafficCar { Id = "roadblock-heavy-1", Role = "roadblock", ModelId = "tolvan_box" };
            Assert.That(CarCatalog.ModelOf(truck), Is.EqualTo(CarCatalog.Tolvan));
            Assert.That(CarCatalog.PaintOf(0.1, truck.Role), Is.EqualTo(CarCatalog.PolicePaint), "in police paint");
            var unit = new TrafficCar { Id = "traffic-5", Role = "patrol" };
            Assert.That(CarCatalog.ModelOf(unit), Is.EqualTo(CarCatalog.PoliceModel));
            var civilian = new TrafficCar { Id = "traffic-3", Role = "civilian", District = "docks" };
            int model = CarCatalog.ModelOf(civilian);
            Assert.That(model, Is.EqualTo(CarCatalog.CivilianModel("traffic-3", "docks")));
            Assert.That(civilian.ModelId, Is.EqualTo(CarCatalog.Models[model]), "the pick is kept");
            civilian.District = "downtown";
            Assert.That(CarCatalog.ModelOf(civilian), Is.EqualTo(model), "and holds on another district's lane");
            var unknown = new TrafficCar { Id = "traffic-3", Role = "civilian", ModelId = "city_bus" };
            Assert.That(CarCatalog.ModelOf(unknown), Is.EqualTo(CarCatalog.ModelOf("traffic-3")), "a model the traffic has no mesh for: the roll");
            Assert.That(unknown.ModelId, Is.EqualTo("city_bus"), "and its id is kept");
        }

        /// <summary>The traffic profiles (catalog.js TRAFFIC_PROFILES): the truck is long and slow, the sports car quick.</summary>
        [Test]
        public void TheNewCarsDriveTheirOwnWay()
        {
            var truck = CarCatalog.ProfileOf(CarCatalog.Tolvan);
            Assert.That(truck.Length, Is.EqualTo(7.75));
            Assert.That(truck.Wheelbase, Is.EqualTo(4.2));
            Assert.That(truck.Idm.MinGap, Is.EqualTo(2.6));
            Assert.That(truck.PaceScale, Is.EqualTo(0.9));
            var gt = CarCatalog.ProfileOf(CarCatalog.Skarv);
            Assert.That(gt.Length, Is.EqualTo(TrafficModel.CarLength), "the browser leaves the sports car's length at the default");
            Assert.That(gt.Idm.Acceleration, Is.EqualTo(2.9));
            Assert.That(gt.PaceScale, Is.EqualTo(1.1));
            var saloon = CarCatalog.ProfileOf(CarCatalog.Linden);
            Assert.That(saloon.Length, Is.EqualTo(5.43));
            Assert.That(saloon.Idm.TimeGap, Is.EqualTo(1.35));
        }

        /// <summary>The parked cars (catalog.js parkingWeights, the truck filtered out as vehicles/index.js parkingPick does): the kit's one
        /// uniform draw over ParkingBuckets maps to the district's weights exactly.</summary>
        [Test]
        public void ParkedCarsFollowTheDistrictWeights([Values("downtown", "suburb", "midrise", null)] string district)
        {
            var counts = new int[CarCatalog.Models.Length];
            for (int b = 0; b < CarCatalog.ParkingBuckets; b++) counts[CarCatalog.ParkedModel(district, b)]++;
            int[] weights = district == "downtown" ? new[] { 38, 24, 19, 10, 8, 0 } : new[] { 46, 23, 20, 8, 1, 0 };
            int total = weights.Sum();
            for (int m = 0; m < counts.Length; m++)
                Assert.That(counts[m], Is.EqualTo(weights[m] * CarCatalog.ParkingBuckets / total), CarCatalog.Models[m]);
            Assert.That(counts[CarCatalog.Tolvan], Is.Zero, "no truck at the kerb");
            Assert.That(CarCatalog.ParkedModel(district, -5), Is.EqualTo(CarCatalog.Mote), "clamped");
            Assert.That(CarCatalog.ParkedModel(district, CarCatalog.ParkingBuckets + 5), Is.EqualTo(CarCatalog.Skarv), "clamped");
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
