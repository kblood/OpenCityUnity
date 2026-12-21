using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameSystems.Core;
using NUnit.Framework;
using OpenCity.CityData;

namespace OpenCity.CityData.Tests
{
    static class Project
    {
        static string root;

        /// <summary>The OpenCityUnity checkout: the first parent of the test assembly that holds opencity.lock.json.</summary>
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

        public static string PinnedExportSha256 =>
            Jn.Str(Jn.Obj(Jn.Obj(MiniJson.Parse(File.ReadAllText(Path.Combine(Root, "opencity.lock.json"))), "lock"), "export"), "exportSha256");

        static CityExport export;
        public static CityExport Export => export ??= CityExport.Open(ExportDir, verify: false);

        /// <summary>Ledger Heights: the downtown district, tiles 0..3 x 0..2 (two by two 768 m cells).</summary>
        public static readonly string[] LedgerTiles = (from j in Enumerable.Range(0, 3) from i in Enumerable.Range(0, 4) select CityGrid.Key(i, j)).ToArray();
    }

    public class ExportTests
    {
        [Test]
        public void TheExportMatchesItsLockAndThePin()
        {
            var export = CityExport.Open(Project.ExportDir, verify: true, expectedExportSha256: Project.PinnedExportSha256);
            Assert.AreEqual(export.Lock.ExportSha256, export.Lock.ComputeExportSha256());
            Assert.AreEqual(1704, export.Layout.Seed);
            Assert.AreEqual("real", export.Layout.World);
            Assert.AreEqual(50, export.Layout.Tiles.Count);
        }

        [Test]
        public void AChangedFileHashChangesTheExportHash()
        {
            var l = CityLock.Read(Path.Combine(Project.ExportDir, "city.lock.json"));
            string before = l.ComputeExportSha256();
            l.Files["layout.json"] = new string('0', 64);
            Assert.AreNotEqual(before, l.ComputeExportSha256());
            Assert.Throws<InvalidDataException>(() => CityExport.Open(Project.ExportDir, verify: false, expectedExportSha256: new string('f', 64)));
        }

        [Test]
        public void GridAndLedgerHeightsMatchTheBrowserCity()
        {
            var layout = Project.Export.Layout;
            Assert.AreEqual(192, layout.Grid.Tile);
            Assert.AreEqual(768, layout.Grid.Cell);
            Assert.AreEqual(0, layout.Grid.TileOf(0.0));
            Assert.AreEqual(-1, layout.Grid.TileOf(-48.5));
            var downtown = layout.District("downtown").Bounds;
            Assert.That(downtown.MaxX, Is.EqualTo(597.7).Within(1e-9));
            foreach (string key in Project.LedgerTiles)
            {
                var t = layout.Tile(key);
                Assert.NotNull(t, key);
                Assert.IsTrue(t.Bounds.Overlaps(downtown), key);
            }
            Assert.AreEqual(4, Project.LedgerTiles.Select(k => layout.Tile(k).Cell).Distinct().Count(), "Ledger Heights spans 2 x 2 cells");
        }

        [Test]
        public void TileBinariesParseAndRoadsKeepTheirClassWidth()
        {
            var export = Project.Export;
            int downtownRoads = 0;
            foreach (string key in Project.LedgerTiles)
            {
                var t = export.LoadTile(key);
                Assert.AreEqual(key, t.Key);
                Assert.Greater(t.Roads.Length, 0, key);
                foreach (var r in t.Roads)
                {
                    Assert.That(r.X0, Is.GreaterThanOrEqualTo(t.Bounds.MinX - 1e-9));
                    Assert.That(r.X1, Is.LessThanOrEqualTo(t.Bounds.MaxX + 1e-9));
                    if (r.Street < 0) continue;
                    var street = export.Layout.Streets[r.Street];
                    var profile = export.Layout.Profiles[street.Class];
                    double across = street.AlongX ? r.Z1 - r.Z0 : r.X1 - r.X0;
                    bool clippedAcross = street.AlongX ? (r.Z0 <= t.Bounds.MinZ || r.Z1 >= t.Bounds.MaxZ) : (r.X0 <= t.Bounds.MinX || r.X1 >= t.Bounds.MaxX);
                    if (clippedAcross) continue; // a street on a tile edge is split between the two tiles
                    Assert.That(across, Is.EqualTo(profile.KerbToKerb).Within(1e-6), $"{key} {street.Id}");
                    if (street.Class == "downtown") downtownRoads++;
                }
                foreach (var b in t.Boxes) Assert.That(b.Width > 0 && b.Height > 0 && b.Depth > 0, key);
            }
            Assert.Greater(downtownRoads, 10);
        }
    }

    public class AnchorGoldenTests
    {
        const double Mm = 0.001, YawDeg = 0.01;

        sealed class Golden { public string Name, Tile; public double[] Unity, TileRoot, Local, Forward, Ahead; public double Yaw; }

        static List<Golden> Load(out string exportSha)
        {
            var o = Jn.Obj(MiniJson.Parse(File.ReadAllText(Path.Combine(Project.Root, "tools", "golden", "city-anchors.json"))), "golden");
            exportSha = Jn.Str(o, "exportSha256");
            return Jn.Arr(o, "anchors").Select(a =>
            {
                var ao = Jn.Obj(a, "anchor");
                return new Golden
                {
                    Name = Jn.Str(ao, "name"), Tile = Jn.Str(ao, "tile"), Unity = Jn.Nums(Jn.Get(ao, "unity")), TileRoot = Jn.Nums(Jn.Get(ao, "tileRoot")),
                    Local = Jn.Nums(Jn.Get(ao, "local")), Forward = Jn.Nums(Jn.Get(ao, "forward")), Ahead = Jn.Nums(Jn.Get(ao, "ahead")), Yaw = Jn.Num(ao, "yaw"),
                };
            }).ToList();
        }

        [Test]
        public void EveryAnchorRoundTripsThroughTileLocalFloatsWithinAMillimetreAndAHundredthOfADegree()
        {
            var export = Project.Export;
            var golden = Load(out string sha).ToDictionary(g => g.Name);
            Assert.AreEqual(export.Lock.ExportSha256, sha, "tools/golden/city-anchors.json is for another export: node tools/city-golden.mjs");
            Assert.AreEqual(export.Anchors.Count, golden.Count);
            double worstPos = 0, worstYaw = 0;
            foreach (var a in export.Anchors)
            {
                var g = golden[a.Name];
                Assert.IsTrue(CityGrid.TryParseKey(a.Tile, out int i, out int j), a.Tile);

                // JS -> Unity world (doubles) against the golden.
                JsFrame.ToUnity(a.X, a.Y, a.Z, out double ux, out double uy, out double uz);
                worstPos = Math.Max(worstPos, Dist(ux, uy, uz, g.Unity));
                CityPlacement.TileRoot(export.Layout.Grid, i, j, out double rx, out double rz);
                Assert.That(Dist(rx, 0, rz, g.TileRoot), Is.LessThan(1e-9), a.Name);

                // Stored as a float under its tile root (what the tile scene serialises) and read back.
                CityPlacement.ToTileLocal(export.Layout.Grid, i, j, a.X, a.Y, a.Z, out float lx, out float ly, out float lz);
                worstPos = Math.Max(worstPos, Dist(lx, ly, lz, g.Local));
                CityPlacement.FromTileLocal(export.Layout.Grid, i, j, lx, ly, lz, out double bx, out double by, out double bz);
                worstPos = Math.Max(worstPos, Dist(bx, by, bz, new[] { a.X, a.Y, a.Z }));

                // Yaw: Unity degrees as a float (Transform Euler), against the golden and back to the JS yaw.
                float yaw = CityPlacement.YawDegrees(a.Yaw);
                worstYaw = Math.Max(worstYaw, Math.Abs(JsFrame.WrapRadians((yaw - g.Yaw) / JsFrame.RadToDeg)) * JsFrame.RadToDeg);
                worstYaw = Math.Max(worstYaw, CityPlacement.AngleErrorDegrees(CityPlacement.JsYawFromDegrees(yaw), a.Yaw));

                // Unity forward of that yaw from the float position reaches the export's `ahead` point.
                double rad = yaw / JsFrame.RadToDeg;
                double fx = rx + lx + Math.Sin(rad), fz = rz + lz + Math.Cos(rad);
                worstPos = Math.Max(worstPos, Dist(fx, ly, fz, g.Ahead));
            }
            TestContext.WriteLine($"anchors {export.Anchors.Count}: worst position error {worstPos * 1000:0.0000} mm, worst yaw error {worstYaw:0.000000} deg");
            Assert.That(worstPos, Is.LessThanOrEqualTo(Mm));
            Assert.That(worstYaw, Is.LessThanOrEqualTo(YawDeg));
        }

        static double Dist(double x, double y, double z, double[] g) => Math.Sqrt((x - g[0]) * (x - g[0]) + (y - g[1]) * (y - g[1]) + (z - g[2]) * (z - g[2]));
    }

    public class MeshTests
    {
        [Test]
        public void TileMeshesFaceOutwardAndMirrorTheExport()
        {
            var export = Project.Export;
            var tile = export.LoadTile("1_1");
            var m = CityMeshBuilder.Build(export.Layout, tile);
            Assert.AreEqual(tile.Boxes.Count(b => !b.IsHidden), m.BoxesDrawn);
            Assert.AreEqual(tile.Boxes.Count(b => WorldObjects.TileBody(b, export.Layout.Curb, out _)), m.BoxesSolid);
            Assert.That(m.Colliders.Keys, Is.SupersetOf(new[] { SurfaceKind.Ground, SurfaceKind.Road, SurfaceKind.Sidewalk, SurfaceKind.Building }));
            foreach (var part in new[] { m.Visual }.Concat(m.Colliders.Values))
                foreach (var list in part.Indices.Values)
                    for (int t = 0; t < list.Count; t += 3)
                    {
                        V3 P(int i) => new V3(part.Positions[i * 3], part.Positions[i * 3 + 1], part.Positions[i * 3 + 2]);
                        var n = new V3(part.Normals[list[t] * 3], part.Normals[list[t] * 3 + 1], part.Normals[list[t] * 3 + 2]);
                        var face = V3.Cross(P(list[t + 1]) - P(list[t]), P(list[t + 2]) - P(list[t]));
                        Assert.That(V3.Dot(face, n), Is.GreaterThan(0), "a triangle winds against its normal (Unity fronts are clockwise)");
                    }

            // A yawed, pitched box: its 8 corners in the mesh are the JS corners mirrored in x, relative to the tile root.
            var box = tile.Boxes.First(b => !b.IsHidden && b.Pitch != 0);
            box.Yaw = 0.7; // the export's pitched boxes are axis-aligned in yaw; turn this one so both angles are exercised
            CityMeshBuilder.Axes(box.Pitch * 180 / Math.PI, box.Yaw * 180 / Math.PI, out var jr, out var ju, out var jf);
            CityPlacement.TileRoot(export.Layout.Grid, tile.I, tile.J, out double rx, out double rz);
            var single = new TileMeshes();
            CityPlacement.BoxEuler(box.Yaw, box.Pitch, out float pd, out float yd);
            CityMeshBuilder.Axes(pd, yd, out var ur, out var uu, out var uf);
            var c = new V3(-box.X - rx, box.Y, box.Z - rz);
            single.Visual.Box("x", c, ur, uu, uf, box.Width / 2, box.Height / 2, box.Depth / 2);
            var meshCorners = new HashSet<string>();
            for (int i = 0; i < single.Visual.VertexCount; i++)
                meshCorners.Add(Key(single.Visual.Positions[i * 3], single.Visual.Positions[i * 3 + 1], single.Visual.Positions[i * 3 + 2]));
            Assert.AreEqual(8, meshCorners.Count);
            foreach (int sx in new[] { -1, 1 }) foreach (int sy in new[] { -1, 1 }) foreach (int sz in new[] { -1, 1 })
            {
                var js = new V3(box.X, box.Y, box.Z) + jr * (sx * box.Width / 2) + ju * (sy * box.Height / 2) + jf * (sz * box.Depth / 2);
                Assert.IsTrue(meshCorners.Contains(Key(-js.X - rx, js.Y, js.Z - rz)), "mesh corner is not the mirrored JS corner");
            }
        }

        static string Key(double x, double y, double z) => $"{Math.Round(x, 3):0.000},{Math.Round(y, 3):0.000},{Math.Round(z, 3):0.000}";
    }

    public class MeasureTests
    {
        static ExportCaster caster;

        static ExportCaster Caster()
        {
            if (caster != null) return caster;
            var c = new ExportCaster();
            // Ledger Heights and the ring of tiles around it, so rays near its edge see their neighbours too.
            foreach (var t in Project.Export.Layout.Tiles.Where(t => t.I >= -1 && t.I <= 4 && t.J >= -1 && t.J <= 3))
                c.AddTile(Project.Export.Layout, Project.Export.LoadTile(t.Key));
            return caster = c;
        }

        /// <summary>The ground covered by the Ledger Heights tiles (downtown plus the arterials and streets on its edges).</summary>
        public static Rect2 LedgerArea(CityLayout layout)
        {
            var a = layout.Tile(Project.LedgerTiles[0]).Bounds;
            var b = layout.Tile(Project.LedgerTiles[Project.LedgerTiles.Length - 1]).Bounds;
            return new Rect2(a.MinX, a.MinZ, b.MaxX, b.MaxZ);
        }

        [Test]
        public void RoadWidthsOverTheExportGeometryMatchTheClassWithinTwoPercent()
        {
            var layout = Project.Export.Layout;
            var samples = CityMeasure.RoadWidths(layout, LedgerArea(layout), Caster().Cast);
            foreach (var g in samples.GroupBy(s => s.Class))
                TestContext.WriteLine($"{g.Key}: {g.Count()} samples, measured {g.Min(s => s.Measured):0.000}..{g.Max(s => s.Measured):0.000} m, class {g.First().Expected} m, worst {g.Max(s => s.Error) * 100:0.000}%");
            Assert.That(samples.Count(s => s.Class == "downtown"), Is.GreaterThan(50));
            Assert.That(samples.Count(s => s.Class == "arterial"), Is.GreaterThan(10));
            var bad = samples.Where(s => s.Error > 0.02).ToList();
            Assert.IsEmpty(bad, string.Join("\n", bad.Take(10)));
        }

        [Test]
        public void TowerStoreysAndHeightsOverTheExportGeometryMatchWithinTwoPercent()
        {
            var export = Project.Export;
            var towers = Project.LedgerTiles.SelectMany(k => export.LoadTile(k).Sites).Where(s => s.Archetype == "tower-real").ToList();
            Assert.AreEqual(8, towers.Count);
            foreach (var site in towers)
            {
                var storeys = CityMeasure.StoreyHeights(site, site.LotY, Caster().Cast);
                var height = CityMeasure.Height(site, site.LotY, Caster().Cast);
                TestContext.WriteLine($"{site.Id} {site.Name}: {storeys.Count}/{site.Storeys.Length - 2} storeys measured, {(storeys.Count > 0 ? $"{storeys.Min(s => s.Measured):0.000}..{storeys.Max(s => s.Measured):0.000} m, worst {storeys.Max(s => s.Error) * 100:0.000}%" : "-")}; roof {height.Measured:0.000} m vs {height.Expected} m");
                Assert.That(storeys.Count, Is.GreaterThanOrEqualTo((site.Storeys.Length - 2) * 0.8), site.Id);
                Assert.That(storeys.Max(s => s.Error), Is.LessThanOrEqualTo(0.02), site.Id);
                Assert.That(height.Error, Is.LessThanOrEqualTo(0.02), site.Id);
            }
        }
    }
}
