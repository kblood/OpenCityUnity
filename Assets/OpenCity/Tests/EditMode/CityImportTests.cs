using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using OpenCity.City;
using OpenCity.CityData;
using OpenCity.EditorTools.CityImport;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.Tests
{
    /// <summary>
    /// U1 acceptance on the imported scenes (docs/SLICE_PLAN.md 6): the import is stable, every anchor sits where the golden
    /// says (1 mm, 0.01 degrees), and road widths and storey heights measured by Physics raycasts on the generated colliders
    /// match the export within 2%. Measurements are written to test-results/u1/ as evidence.
    /// </summary>
    public class CityImportTests
    {
        static readonly string Root = Path.GetDirectoryName(Application.dataPath);
        static readonly string Evidence = Path.Combine(Root, "test-results", "u1");
        CityImporter.Result import;
        readonly List<Scene> opened = new List<Scene>();
        CityManifest manifest;

        [OneTimeSetUp]
        public void ImportAndOpen()
        {
            import = CityImporter.EnsureImported();
            Debug.Log($"[u1] {import}");
            manifest = CityManifest.Load();
            Assert.NotNull(manifest, "no CityManifest after the import");
            Directory.CreateDirectory(Evidence);
        }

        /// <summary>Opens every tile scene (the test runner may restore its own scene setup between tests).</summary>
        [SetUp]
        public void OpenTiles()
        {
            if (UnityEngine.Object.FindObjectsByType<TileRoot>(FindObjectsSortMode.None).Length == manifest.tiles.Count) return;
            opened.Clear();
            bool first = true;
            foreach (var t in manifest.tiles)
            {
                opened.Add(EditorSceneManager.OpenScene(t.scenePath, first ? OpenSceneMode.Single : OpenSceneMode.Additive));
                first = false;
            }
            Physics.SyncTransforms();
        }

        [OneTimeTearDown]
        public void Close()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            opened.Clear();
        }

        /// <summary>Lane smoke-flakes: a bus shelter's roof plate (not solid in the export) gets a collider, so the on-foot camera's
        /// boom stops under it; nothing else thin and drawn-only does.</summary>
        [Test]
        public void ShelterRoofsCollideOtherDrawnOnlyBoxesDoNot()
        {
            var roof = new BoxRow { Width = 1.91, Height = 0.08, Depth = 4.44, Y = 2.62 };
            Assert.IsTrue(CityMeshBuilder.IsShelterRoof(roof), "the roof plate");
            Assert.IsFalse(CityMeshBuilder.IsShelterRoof(new BoxRow { Width = 1.91, Height = 0.08, Depth = 4.44, Flags = BoxRow.Hidden }), "a hidden box");
            Assert.IsFalse(CityMeshBuilder.IsShelterRoof(new BoxRow { Width = 1.45, Height = 0.08, Depth = 4.44 }), "a bench-sized plate");
            Assert.IsFalse(CityMeshBuilder.IsShelterRoof(new BoxRow { Width = 1.91, Height = 0.08, Depth = 4.44, Pitch = 12 }), "a pitched plate");
        }

        [Test]
        public void TheImportIsKeyedByTheExportAndSkipsWhenUpToDate()
        {
            Assert.AreEqual(CityImporter.PinnedExportSha256(), manifest.exportSha256);
            Assert.AreEqual(CityImporter.Version, manifest.importerVersion);
            Assert.IsTrue(CityImporter.EnsureImported().Skipped, "a second import of the same export should do nothing");
            var core = manifest.tiles.Where(t => !t.context).Select(t => t.key).OrderBy(k => k).ToArray();
            CollectionAssert.AreEquivalent(new[] { "0_0", "1_0", "2_0", "3_0", "0_1", "1_1", "2_1", "3_1", "0_2", "1_2", "2_2", "3_2" }, core);
            Assert.AreEqual(4, manifest.tiles.Where(t => !t.context).Select(t => t.cell).Distinct().Count());
            foreach (var t in manifest.tiles) StringAssert.Contains($"/cell_{t.cell}/tile_{t.key}.unity", t.scenePath);
            var roots = UnityEngine.Object.FindObjectsByType<TileRoot>(FindObjectsSortMode.None);
            Assert.AreEqual(manifest.tiles.Count, roots.Length);
            foreach (var r in roots) Assert.That(r.GetComponentsInChildren<MeshCollider>().Length, Is.GreaterThan(0), r.key);
        }

        [Test]
        public void EveryTileCarriesItsBakedLookOnItsMarkersWithMeshAssetsAndNoStaticBatching()
        {
            var roots = UnityEngine.Object.FindObjectsByType<TileRoot>(FindObjectsSortMode.None);
            Assert.AreEqual(manifest.tiles.Count, roots.Length);
            int sites = 0, meshes = 0;
            foreach (var r in roots)
            {
                Assert.That(r.TryGetComponent(out OpenCity.Look.LookTile tag) && tag.baked && tag.dressed, r.key);
                Assert.NotNull(tag.holder, r.key);
                Assert.That(tag.holder.activeSelf, r.key + ": a baked look is saved on");
                Assert.That(r.transform.Find("Visual").GetComponent<MeshRenderer>().enabled, Is.False, r.key + ": the flat mesh is off under a baked look");
                var markers = r.GetComponentsInChildren<BuildingSite>(true);
                Assert.AreEqual(markers.Length, tag.looks.Length, r.key + ": a look per site marker");
                foreach (var look in tag.looks) Assert.That(markers.Any(m => look.transform.parent == m.transform), r.key + ": each look hangs under its marker");
                sites += tag.looks.Length;
                Assert.That(tag.lamps.Length, Is.GreaterThanOrEqualTo(0));
                foreach (var part in tag.looks.Append(tag.holder))
                {
                    foreach (var mf in part.GetComponentsInChildren<MeshFilter>(true))
                    {
                        Assert.NotNull(mf.sharedMesh, $"{r.key} {mf.name}");
                        Assert.That(UnityEditor.EditorUtility.IsPersistent(mf.sharedMesh), $"{r.key} {mf.name}: the mesh is an asset, not in the scene");
                        meshes++;
                    }
                    foreach (var t in part.GetComponentsInChildren<Transform>(true))
                        Assert.That(UnityEditor.GameObjectUtility.GetStaticEditorFlags(t.gameObject) & UnityEditor.StaticEditorFlags.BatchingStatic, Is.EqualTo((UnityEditor.StaticEditorFlags)0),
                            $"{r.key} {t.name}: static batching would pin the look while the floating origin moves the tile");
                }
            }
            Debug.Log($"[u1] baked look: {roots.Length} tiles, {sites} sites, {meshes} mesh renderers");
            Assert.That(sites, Is.GreaterThan(100), "the core's and the ring's buildings");
        }

        [Test]
        public void AnchorsInTheScenesMatchTheGoldenWithinAMillimetreAndAHundredthOfADegree()
        {
            var golden = Jn.Obj(MiniJson.Parse(File.ReadAllText(Path.Combine(Root, "tools", "golden", "city-anchors.json"))), "golden");
            Assert.AreEqual(manifest.exportSha256, Jn.Str(golden, "exportSha256"));
            var byName = Jn.Arr(golden, "anchors").Select(a => Jn.Obj(a)).ToDictionary(a => Jn.Str(a, "name"));
            var markers = UnityEngine.Object.FindObjectsByType<CityAnchorMarker>(FindObjectsSortMode.None);
            Assert.That(markers.Length, Is.GreaterThan(10));
            double worstPos = 0, worstYaw = 0;
            var sb = new StringBuilder("anchor,dx_mm,dy_mm,dz_mm,yaw_err_deg,ahead_err_mm\n");
            foreach (var m in markers)
            {
                var g = byName[m.anchorName];
                var u = Jn.Nums(Jn.Get(g, "unity"));
                var ahead = Jn.Nums(Jn.Get(g, "ahead"));
                Vector3 p = m.transform.position;
                double dx = p.x - u[0], dy = p.y - u[1], dz = p.z - u[2];
                double pos = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                double yawErr = Math.Abs(Mathf.DeltaAngle(m.transform.eulerAngles.y, (float)Jn.Num(g, "yaw")));
                Vector3 a = p + m.transform.forward;
                double aheadErr = Math.Sqrt((a.x - ahead[0]) * (a.x - ahead[0]) + (a.y - ahead[1]) * (a.y - ahead[1]) + (a.z - ahead[2]) * (a.z - ahead[2]));
                worstPos = Math.Max(worstPos, Math.Max(pos, aheadErr));
                worstYaw = Math.Max(worstYaw, yawErr);
                sb.Append(string.Format(CultureInfo.InvariantCulture, "{0},{1:0.0000},{2:0.0000},{3:0.0000},{4:0.000000},{5:0.0000}\n", m.anchorName, dx * 1000, dy * 1000, dz * 1000, yawErr, aheadErr * 1000));
            }
            File.WriteAllText(Path.Combine(Evidence, "anchors-in-scenes.csv"), sb.ToString());
            Debug.Log($"[u1] {markers.Length} anchors in scenes: worst position {worstPos * 1000:0.0000} mm, worst yaw {worstYaw:0.000000} deg");
            Assert.That(worstPos, Is.LessThanOrEqualTo(0.001));
            Assert.That(worstYaw, Is.LessThanOrEqualTo(0.01));
        }

        /// <summary>CityRay over Physics.Raycast on the imported colliders (JS frame in, Unity world with origin 0).</summary>
        static bool PhysicsRay(V3 o, V3 d, double max, out double distance, out SurfaceKind kind)
        {
            var origin = new Vector3((float)-o.X, (float)o.Y, (float)o.Z);
            var dir = new Vector3((float)-d.X, (float)d.Y, (float)d.Z);
            if (Physics.Raycast(origin, dir, out RaycastHit hit, (float)max, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                distance = hit.distance;
                kind = SurfaceTag.Of(hit.collider);
                return true;
            }
            distance = double.PositiveInfinity;
            kind = SurfaceKind.Ground;
            return false;
        }

        static Rect2 CoreArea(CityManifest m)
        {
            var core = m.tiles.Where(t => !t.context).ToList();
            return new Rect2(core.Min(t => t.minX), core.Min(t => t.minZ), core.Max(t => t.maxX), core.Max(t => t.maxZ));
        }

        [Test]
        public void RoadWidthsMeasuredOnTheCollidersMatchTheExportWithinTwoPercent()
        {
            var export = CityExport.Open(Path.Combine(Root, CityImporter.ExportDir), verify: false);
            var samples = CityMeasure.RoadWidths(export.Layout, CoreArea(manifest), PhysicsRay);
            var sb = new StringBuilder("street,class,x,z,measured_m,expected_m,error_pct\n");
            foreach (var s in samples)
                sb.Append(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2:0.00},{3:0.00},{4:0.0000},{5},{6:0.000}\n", s.Street, s.Class, s.X, s.Z, s.Measured, s.Expected, s.Error * 100));
            File.WriteAllText(Path.Combine(Evidence, "road-widths.csv"), sb.ToString());
            foreach (var g in samples.GroupBy(s => s.Class))
                Debug.Log($"[u1] road widths {g.Key}: {g.Count()} samples, {g.Min(s => s.Measured):0.000}..{g.Max(s => s.Measured):0.000} m vs {g.First().Expected} m, worst {g.Max(s => s.Error) * 100:0.000}%");
            Assert.That(samples.Count(s => s.Class == "downtown"), Is.GreaterThan(50));
            Assert.That(samples.Count(s => s.Class == "arterial"), Is.GreaterThan(10));
            var bad = samples.Where(s => s.Error > 0.02).ToList();
            Assert.IsEmpty(bad, string.Join("\n", bad.Take(10)));
        }

        [Test]
        public void StoreyAndRoofHeightsMeasuredOnTheCollidersMatchTheExportWithinTwoPercent()
        {
            var sites = UnityEngine.Object.FindObjectsByType<BuildingSite>(FindObjectsSortMode.None).Where(s => s.archetype == "tower-real").OrderBy(s => s.siteId).ToList();
            Assert.AreEqual(8, sites.Count);
            var sb = new StringBuilder("site,storey,measured_m,expected_m,error_pct\n");
            foreach (var b in sites)
            {
                var site = new CitySite
                {
                    Id = b.siteId, Archetype = b.archetype, Height = b.height, LotY = b.baseY,
                    Bounds = new Rect2(b.minX, b.minZ, b.maxX, b.maxZ), Storeys = b.storeys.Select(h => (double)h).ToArray(),
                };
                var storeys = CityMeasure.StoreyHeights(site, b.baseY, PhysicsRay);
                var roof = CityMeasure.Height(site, b.baseY, PhysicsRay);
                foreach (var s in storeys)
                    sb.Append(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2:0.0000},{3},{4:0.000}\n", s.Site, s.Storey, s.Measured, s.Expected, s.Error * 100));
                sb.Append(string.Format(CultureInfo.InvariantCulture, "{0},roof,{1:0.0000},{2},{3:0.000}\n", b.siteId, roof.Measured, roof.Expected, roof.Error * 100));
                Debug.Log($"[u1] {b.siteId} {b.siteName}: {storeys.Count}/{site.Storeys.Length - 2} storeys, {(storeys.Count > 0 ? $"{storeys.Min(s => s.Measured):0.000}..{storeys.Max(s => s.Measured):0.000} m, worst {storeys.Max(s => s.Error) * 100:0.000}%" : "-")}; roof {roof.Measured:0.000} m vs {roof.Expected} m");
                Assert.That(storeys.Count, Is.GreaterThanOrEqualTo((site.Storeys.Length - 2) * 0.8), b.siteId);
                Assert.That(storeys.Max(s => s.Error), Is.LessThanOrEqualTo(0.02), b.siteId);
                Assert.That(roof.Error, Is.LessThanOrEqualTo(0.02), b.siteId);
            }
            File.WriteAllText(Path.Combine(Evidence, "storeys.csv"), sb.ToString());
        }
    }
}
