using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenCity.Look;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>Lane U2: the look stub, the kit's geometry conventions, archetype coverage and the look assets.</summary>
    public sealed class LookKitTests
    {
        static LookStub stub;
        static LookStub Stub => stub ??= LookStub.LoadDefault();

        [Test]
        public void StubLoadsWithItsSchemaAndRows()
        {
            Assert.That(Stub, Is.Not.Null, "Resources/" + LookStub.ResourcePath + ".bytes");
            Assert.That(Stub.schema, Is.EqualTo(LookStub.Schema));
            Assert.That(Stub.sites.Length, Is.GreaterThan(0));
            Assert.That(Stub.archetypes, Is.Not.Empty);
            Assert.That(Stub.anchors.Select(a => a.name), Is.SupersetOf(LookRoute.DefaultAnchors));
            foreach (var site in Stub.sites)
            {
                Assert.DoesNotThrow(() => new Rows(site.boxes, Stub.fields.boxes), site.id);
                Assert.DoesNotThrow(() => new Rows(site.glass, Stub.fields.glass), site.id);
            }
        }

        [Test]
        public void KitCoversEveryArchetypeOfTheSlice()
        {
            var built = new Dictionary<string, int>();
            foreach (var site in Stub.sites)
            {
                var wall = new KitMesh();
                BuildingKit.Boxes(wall, new Rows(site.boxes, Stub.fields.boxes));
                if (wall.VertexCount > 0) built[site.archetype] = built.TryGetValue(site.archetype, out int n) ? n + 1 : 1;
            }
            var missing = Stub.archetypes.Where(a => !built.ContainsKey(a)).ToList();
            Assert.That(missing, Is.Empty, "archetypes without a built site");
            Assert.That(built.Keys, Is.EquivalentTo(Stub.archetypes));
        }

        /// <summary>
        /// The slice's archetypes are those of U1's core tiles (the tiles that overlap the downtown district, as
        /// CityImporter picks them): the stub must have every one. Runs when the pinned export is fetched
        /// (tools/fetch-opencity.mjs), as it is for U1's import tests.
        /// </summary>
        /// <summary>U1's core tiles: those over the downtown district (CityImporter).</summary>
        static List<OpenCity.CityData.CityTileRef> CoreTiles(OpenCity.CityData.CityExport export)
        {
            var area = export.Layout.District("downtown").Bounds;
            return export.Layout.Tiles.Where(t => t.Bounds.Overlaps(area)).ToList();
        }

        /// <summary>Every tile the importer builds: the core and the context ring round it (ContextRing 1).</summary>
        static List<OpenCity.CityData.CityTileRef> ImportedTiles(OpenCity.CityData.CityExport export)
        {
            var core = CoreTiles(export);
            return export.Layout.Tiles.Where(t => core.Any(c => System.Math.Abs(c.I - t.I) <= 1 && System.Math.Abs(c.J - t.J) <= 1)).ToList();
        }

        [Test]
        public void StubHasEverySliceArchetypeOfTheCityExport()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), OpenCity.EditorTools.CityImport.CityImporter.ExportDir);
            if (!System.IO.Directory.Exists(root)) Assert.Ignore("city export not fetched (node tools/fetch-opencity.mjs)");
            var export = OpenCity.CityData.CityExport.Open(root, verify: false);
            var slice = new HashSet<string>();
            foreach (var tile in ImportedTiles(export))
                foreach (var site in export.LoadTile(tile.Key).Sites) slice.Add(site.Archetype);
            Assert.That(slice, Is.Not.Empty);
            Assert.That(Stub.archetypes, Is.SupersetOf(slice), "slice archetypes missing from the look stub");
        }

        [Test]
        public void StubSitesMatchTheCityExportLots()
        {
            // CityLook hangs each site's building under U1's marker for that site id: every slice site must be in the stub,
            // on the same lot (the stub rounds to 1 mm and 1e-4 rad).
            string root = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), OpenCity.EditorTools.CityImport.CityImporter.ExportDir);
            if (!System.IO.Directory.Exists(root)) Assert.Ignore("city export not fetched (node tools/fetch-opencity.mjs)");
            var export = OpenCity.CityData.CityExport.Open(root, verify: false);
            var stubSites = Stub.sites.ToDictionary(s => s.id);
            double worst = 0, worstYaw = 0;
            int count = 0, ring = 0;
            var core = new HashSet<string>(CoreTiles(export).Select(t => t.Key));
            foreach (var tile in ImportedTiles(export))
                foreach (var site in export.LoadTile(tile.Key).Sites)
                {
                    Assert.That(stubSites.TryGetValue(site.Id, out var s), Is.True, $"site {site.Id} ({site.Archetype}) missing from the look stub");
                    Assert.That(s.archetype, Is.EqualTo(site.Archetype), site.Id);
                    double dx = s.lot.x - site.LotX, dy = s.lot.y - site.LotY, dz = s.lot.z - site.LotZ;
                    worst = System.Math.Max(worst, System.Math.Sqrt(dx * dx + dy * dy + dz * dz));
                    worstYaw = System.Math.Max(worstYaw, System.Math.Abs(System.Math.IEEERemainder(s.lot.yaw - site.LotYaw, 2 * System.Math.PI)));
                    count++;
                    if (!core.Contains(tile.Key)) ring++;
                }
            Assert.That(count, Is.GreaterThan(0));
            Assert.That(ring, Is.GreaterThan(0), "the context ring's sites are in the stub (importer v4 places their markers)");
            Assert.That(worst, Is.LessThanOrEqualTo(0.001), "lot position (m)");
            Assert.That(worstYaw, Is.LessThanOrEqualTo(1e-4), "lot yaw (rad)");
        }

        [Test]
        public void ClipSharesTheStreetLayerOutOnceAcrossTiles()
        {
            // The stub's street area (the core and the context ring) split into U1's 192 m tiles: every point item lands in
            // exactly one tile, and the road strips cut at the tile edges add up to the same area.
            var area = Stub.streetArea ?? Stub.area;
            Assert.That(area[0], Is.LessThan(Stub.area[0]), "the street layer reaches past the core into the ring");
            float x0 = area[0], z0 = area[1], x1 = area[2], z1 = area[3];
            var f = Stub.fields;
            int Count(float[] data, string[] layout) => new Rows(data, layout).Count;
            double RoadArea(LookStub s)
            {
                var r = new Rows(s.roads, f.roads);
                int a = r.Field("x0");
                double sum = 0;
                for (int i = 0; i < r.Count; i++) sum += (r[i, a + 2] - r[i, a]) * (r[i, a + 3] - r[i, a + 1]);
                return sum;
            }
            int trees = 0, props = 0, lamps = 0, poles = 0, flats = 0, slabs = 0, structures = 0, panes = 0;
            double roads = 0;
            for (float x = x0; x < x1 - 1f; x += 192f)
                for (float z = z0; z < z1 - 1f; z += 192f)
                {
                    var tile = Stub.Clip(x, z, x + 192f, z + 192f);
                    Assert.That(tile.sites, Is.Empty);
                    trees += Count(tile.trees, f.trees); props += Count(tile.props, f.props); lamps += Count(tile.lamps, f.lamps);
                    poles += Count(tile.poles, f.poles); flats += Count(tile.flats, f.flats); slabs += Count(tile.slabs, f.slabs);
                    structures += Count(tile.structures, f.structures); panes += Count(tile.panes, f.panes);
                    roads += RoadArea(tile);
                }
            Assert.That(trees, Is.EqualTo(Count(Stub.trees, f.trees)), "trees");
            Assert.That(props, Is.EqualTo(Count(Stub.props, f.props)), "props");
            Assert.That(lamps, Is.EqualTo(Count(Stub.lamps, f.lamps)), "lamps");
            Assert.That(poles, Is.EqualTo(Count(Stub.poles, f.poles)), "poles");
            Assert.That(flats, Is.EqualTo(Count(Stub.flats, f.flats)), "flats");
            Assert.That(slabs, Is.EqualTo(Count(Stub.slabs, f.slabs)), "slabs");
            Assert.That(structures, Is.EqualTo(Count(Stub.structures, f.structures)), "structures");
            Assert.That(panes, Is.EqualTo(Count(Stub.panes, f.panes)), "panes");
            Assert.That(Count(Stub.panes, f.panes), Is.GreaterThan(0), "bus stop panes");
            Assert.That(roads, Is.EqualTo(RoadArea(Stub)).Within(0.5), "road area (m2)");
        }

        [Test]
        public void LightGroupsFollowTheBrowsersBusinessHours()
        {
            // OpenCity's openAt: open == close is always open; a span past midnight wraps.
            Assert.That(LightGroups.OpenAt(9f, 17f, 12f), Is.True);
            Assert.That(LightGroups.OpenAt(9f, 17f, 17f), Is.False);
            Assert.That(LightGroups.OpenAt(9f, 17f, 0f), Is.False);
            Assert.That(LightGroups.OpenAt(18f, 2f, 23f), Is.True);
            Assert.That(LightGroups.OpenAt(18f, 2f, 1f), Is.True);
            Assert.That(LightGroups.OpenAt(18f, 2f, 12f), Is.False);
            Assert.That(LightGroups.OpenAt(0f, 0f, 3f), Is.True);
            // lightLevel: day + (night - day) * dark; shut (closed < 1) caps it at closed * dark.
            var shop = new LookStub.LightKind { name = "shop", day = 0.2f, night = 1f, closed = 0.25f };
            Assert.That(LightGroups.Level(shop, 1f, true), Is.EqualTo(1f).Within(1e-5));
            Assert.That(LightGroups.Level(shop, 0.5f, true), Is.EqualTo(0.6f).Within(1e-5));
            Assert.That(LightGroups.Level(shop, 1f, false), Is.EqualTo(0.25f).Within(1e-5));
            Assert.That(LightGroups.Level(shop, 0f, false), Is.EqualTo(0f).Within(1e-5));
            var always = new LookStub.LightKind { name = "always", day = 0.3f, night = 0.9f, closed = 1f };
            Assert.That(LightGroups.Level(always, 1f, false), Is.EqualTo(0.9f).Within(1e-5));

            // The stub's groups: every lit part names one, the levels follow the clock, and a texel holds each level.
            Assert.That(Stub.groups, Is.Not.Null);
            var groups = new LightGroups(Stub);
            try
            {
                Assert.That(groups.Count, Is.GreaterThan(1));
                foreach (var site in Stub.sites)
                {
                    var lit = new Rows(site.lit, Stub.fields.lit);
                    int light = lit.Field("light");
                    for (int i = 0; i < lit.Count; i++) Assert.That((int)lit[i, light], Is.InRange(0, groups.Count), site.id);
                }
                groups.Update(1f, 0f, force: true);
                int litAtMidnight = Enumerable.Range(0, groups.Count).Count(i => groups.LevelOf(i) > 0.5f);
                groups.Update(1f, 20f, force: true);
                int litAtEight = Enumerable.Range(0, groups.Count).Count(i => groups.LevelOf(i) > 0.5f);
                Assert.That(litAtEight, Is.GreaterThan(litAtMidnight), "more shops trade at 20:00 than at midnight");
                groups.Update(0f, 12f, force: true);
                Assert.That(Enumerable.Range(0, groups.Count).Max(i => groups.LevelOf(i)), Is.LessThan(0.75f), "daylight levels");
                Assert.That(groups.Texture, Is.Not.Null);
                Assert.That(groups.Texture.width, Is.EqualTo(LightGroups.Width));
            }
            finally { Object.DestroyImmediate(groups.Texture); }
        }

        [Test]
        public void CityLookDressesATileAndHangsTheBuildingOnItsMarker()
        {
            // A synthetic imported tile (what CityImporter writes) holding one tower's marker on the stub's lot.
            var site = Stub.sites.First(s => s.archetype == "tower-real");
            const float size = 192f;
            int i = Mathf.FloorToInt((site.lot.x - Stub.area[0]) / size), j = Mathf.FloorToInt((site.lot.z - Stub.area[1]) / size);
            float cx = Stub.area[0] + size * (i + 0.5f), cz = Stub.area[1] + size * (j + 0.5f);
            var tileGo = new GameObject("Tile (test)");
            var lookGo = new GameObject("CityLook (test)");
            GameObject lookRoot = null;
            try
            {
                var root = tileGo.AddComponent<OpenCity.City.TileRoot>();
                root.key = "look-test"; root.worldX = -cx; root.worldZ = cz;
                root.Place(0, 0);
                var visual = new GameObject("Visual");
                visual.transform.SetParent(tileGo.transform, false);
                var flat = visual.AddComponent<MeshRenderer>();
                var sites = new GameObject("Sites");
                sites.transform.SetParent(tileGo.transform, false);
                var markerGo = new GameObject(site.id);
                markerGo.transform.SetParent(sites.transform, false);
                markerGo.transform.localPosition = KitMesh.Mirror(new Vector3(site.lot.x, site.lot.y, site.lot.z)) - new Vector3(-cx, 0f, cz);
                markerGo.transform.localRotation = Quaternion.Euler(0f, -site.lot.yaw * Mathf.Rad2Deg, 0f);
                var marker = markerGo.AddComponent<OpenCity.City.BuildingSite>();
                marker.siteId = site.id; marker.archetype = site.archetype;

                var look = lookGo.AddComponent<CityLook>();
                Assert.That(look.Init(), Is.True, look.Problem);
                Assert.That(LookGlobals.Loaded, Is.True, "LookGlobals holds the textures the globals point at");
                lookRoot = GameObject.Find("City Look");
                Assert.That(look.DressPending(), Is.EqualTo(1));
                Assert.That(look.TilesDressed, Is.EqualTo(1));
                Assert.That(look.SitesPlaced, Is.EqualTo(1));
                Assert.That(look.SitesMissing, Is.Empty);
                Assert.That(look.PlacementWorstMm, Is.LessThan(0.01f));
                Assert.That(flat.enabled, Is.False, "the importer's flat mesh is hidden on a dressed tile");
                Assert.That(tileGo.GetComponent<LookTile>().dressed, Is.True);
                Assert.That(look.Report.SitesByArchetype["tower-real"], Is.EqualTo(1));
                Assert.That(look.Report.VerticesByKind.TryGetValue("ground", out int ground) ? ground : 0, Is.GreaterThan(0));
                // The building stands on its lot (Unity frame): the lot point is within the walls' footprint radius.
                var walls = markerGo.GetComponentsInChildren<MeshRenderer>().First(r => r.name == "walls");
                var lot = KitMesh.Mirror(new Vector3(site.lot.x, 0f, site.lot.z));
                var b = walls.bounds;
                float off = new Vector2(b.center.x - lot.x, b.center.z - lot.z).magnitude;
                Assert.That(off, Is.LessThan(new Vector2(b.extents.x, b.extents.z).magnitude + 2f), $"walls {b} far from the lot {lot}");
                // Moving the marker moves the building (U1 placement, not the stub's).
                var before = walls.bounds.center;
                markerGo.transform.position += new Vector3(5f, 0f, -3f);
                Assert.That(Vector3.Distance(walls.bounds.center, before + new Vector3(5f, 0f, -3f)), Is.LessThan(0.01f));
            }
            finally
            {
                Object.DestroyImmediate(lookGo);
                Object.DestroyImmediate(tileGo);
                if (lookRoot != null) Object.DestroyImmediate(lookRoot);
            }
        }

        [Test]
        public void CityLookTakesOverABakedTileWithoutBuildingIt()
        {
            // The importer's bake on a synthetic tile (one tower's marker on the stub's lot), then CityLook finding it dressed.
            var site = Stub.sites.First(s => s.archetype == "tower-real");
            const float size = 192f;
            int i = Mathf.FloorToInt((site.lot.x - Stub.area[0]) / size), j = Mathf.FloorToInt((site.lot.z - Stub.area[1]) / size);
            float cx = Stub.area[0] + size * (i + 0.5f), cz = Stub.area[1] + size * (j + 0.5f);
            var tileGo = new GameObject("Tile (baked test)");
            var lookGo = new GameObject("CityLook (baked test)");
            GameObject lookRoot = null;
            try
            {
                var root = tileGo.AddComponent<OpenCity.City.TileRoot>();
                root.key = "look-baked-test"; root.worldX = -cx; root.worldZ = cz;
                root.Place(0, 0);
                var visual = new GameObject("Visual");
                visual.transform.SetParent(tileGo.transform, false);
                var flat = visual.AddComponent<MeshRenderer>();
                var sites = new GameObject("Sites");
                sites.transform.SetParent(tileGo.transform, false);
                var markerGo = new GameObject(site.id);
                markerGo.transform.SetParent(sites.transform, false);
                markerGo.transform.localPosition = KitMesh.Mirror(new Vector3(site.lot.x, site.lot.y, site.lot.z)) - new Vector3(-cx, 0f, cz);
                markerGo.transform.localRotation = Quaternion.Euler(0f, -site.lot.yaw * Mathf.Rad2Deg, 0f);
                var marker = markerGo.AddComponent<OpenCity.City.BuildingSite>();
                marker.siteId = site.id; marker.archetype = site.archetype;

                var kit = TileDress.Kit.Load(out string problem);
                Assert.NotNull(kit, problem);
                var tag = TileDress.Bake(kit, root, cx - size / 2, cz - size / 2, cx + size / 2, cz + size / 2, out problem);
                Assert.NotNull(tag, problem);
                Assert.That(tag.baked && tag.dressed, Is.True);
                Assert.That(tag.holder.activeSelf, Is.True, "the baked look is on");
                Assert.That(flat.enabled, Is.False, "the importer's flat mesh is off under a baked look");
                Assert.That(tag.looks.Length, Is.EqualTo(1));
                Assert.That(tag.looks[0].transform.parent, Is.EqualTo(markerGo.transform));
                Assert.That(tag.vertexKinds, Does.Contain("wall"));

                var look = lookGo.AddComponent<CityLook>();
                Assert.That(look.Init(), Is.True, look.Problem);
                lookRoot = GameObject.Find("City Look");
                Assert.That(look.TilesBaked, Is.EqualTo(1), "taken over when the look starts");
                Assert.That(look.TilesDressed, Is.EqualTo(1));
                Assert.That(look.TilesPending, Is.EqualTo(0));
                Assert.That(look.DressPending(), Is.EqualTo(0), "nothing left to build");
                Assert.That(look.SitesPlaced, Is.EqualTo(1));
                Assert.That(look.SitesMissing, Is.Empty);
                Assert.That(look.PlacementWorstMm, Is.LessThan(0.01f));
                Assert.That(look.Report.SitesByArchetype["tower-real"], Is.EqualTo(1));
                Assert.That(look.Lights.LampCount, Is.EqualTo(tag.lamps.Length));
                Assert.That(tag.adopted, Is.True);

                // --no-look shows the flat mesh instead (LookTile.Awake on a baked tile).
                tag.ShowLook(false);
                Assert.That(flat.enabled, Is.True);
                Assert.That(tag.holder.activeSelf || tag.looks[0].activeSelf, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(lookGo);
                Object.DestroyImmediate(tileGo);
                if (lookRoot != null) Object.DestroyImmediate(lookRoot);
            }
        }

        [Test]
        public void LookCityBuildsEveryArchetypeAndTheStreets()
        {
            var go = new GameObject("LookCity (test)");
            try
            {
                var city = go.AddComponent<LookCity>();
                city.BuildOnStart = false;
                Assert.That(city.Build(), Is.True, city.Problem);
                foreach (var a in Stub.archetypes)
                    Assert.That(city.Report.SitesByArchetype.TryGetValue(a, out int n) ? n : 0, Is.GreaterThan(0), a);
                foreach (var kind in new[] { "wall", "glass", "ground", "trees", "furniture" })
                    Assert.That(city.Report.VerticesByKind.TryGetValue(kind, out int v) ? v : 0, Is.GreaterThan(0), kind);
                Assert.That(city.Report.Decals, Is.GreaterThan(0));
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void RotationIsTheBrowsers()
        {
            const float yaw = 0.8f;
            var forward = KitMesh.Rotate(new Vector3(0f, 0f, 1f), yaw, 0f);
            Assert.That(Vector3.Distance(forward, new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw))), Is.LessThan(1e-5f));
            var tilted = KitMesh.Rotate(new Vector3(0f, 0f, 1f), 0f, 0.3f);
            Assert.That(Vector3.Distance(tilted, new Vector3(0f, -Mathf.Sin(0.3f), Mathf.Cos(0.3f))), Is.LessThan(1e-5f));
        }

        /// <summary>
        /// Road markings paint only the street ground: every marking projector's rendering-layer mask is StreetPaint alone
        /// (not Default, which feet, trousers, tyres and props carry), the street ground carries StreetPaint, and the decal
        /// tiers' renderers have decal layers on (without them URP ignores the masks and a 0.3 m deep projector painted a
        /// swing foot passing low over a crossing stripe on HIGH).
        /// </summary>
        [Test]
        public void MarkingDecalsPaintOnlyTheStreetGround()
        {
            // URP drops the bits of a decal's mask that have no name in the tag manager: unnamed, StreetPaint painted nothing.
            foreach (var (bit, name) in new[] { (OpenCity.Tiers.RenderLayers.StreetPaint, "StreetPaint"), (OpenCity.Tiers.RenderLayers.Characters, "Characters") })
            {
                Assert.That(OpenCity.Tiers.RenderLayers.Defined(bit), Is.True, name + " is a named rendering layer");
                Assert.That(RenderingLayerMask.RenderingLayerToName(Mathf.RoundToInt(Mathf.Log(bit, 2))), Is.EqualTo(name));
            }
            var mats = KitMaterials.Load();
            var site = Stub.sites[0];
            var root = new GameObject("streets (test)");
            try
            {
                var sub = Stub.Clip(site.lot.x - 96f, site.lot.z - 96f, site.lot.x + 96f, site.lot.z + 96f);
                var marks = StreetKit.Build(sub, mats, root.transform, new KitReport(), horizon: false);
                var projectors = root.GetComponentsInChildren<UnityEngine.Rendering.Universal.DecalProjector>(true);
                Assert.That(projectors, Is.Not.Empty, "markings near the first site");
                foreach (var p in projectors) Assert.That((uint)p.renderingLayerMask, Is.EqualTo(OpenCity.Tiers.RenderLayers.StreetPaint), p.name);
                var ground = root.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.name == "ground").ToArray();
                Assert.That(ground, Is.Not.Empty);
                foreach (var r in ground)
                {
                    Assert.That(r.renderingLayerMask & OpenCity.Tiers.RenderLayers.StreetPaint, Is.Not.Zero, "the ground takes the paint");
                    Assert.That(r.renderingLayerMask & OpenCity.Tiers.RenderLayers.Default, Is.Not.Zero, "and keeps Default (lights)");
                }
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.name != "ground"))
                    Assert.That(r.renderingLayerMask & OpenCity.Tiers.RenderLayers.StreetPaint, Is.Zero, r.name + " is not street ground");
            }
            finally { Object.DestroyImmediate(root); }
            foreach (var tier in new[] { "LOW", "MEDIUM", "HIGH" })
            {
                var data = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRendererData>($"Assets/OpenCity/Settings/Tiers/{tier}_URP_Renderer.asset");
                Assert.That(data, Is.Not.Null, tier);
                var decals = data.rendererFeatures.FirstOrDefault(f => f != null && f.GetType().Name == "DecalRendererFeature");
                Assert.That(decals, Is.Not.Null, tier + " has the decal feature");
                var so = new UnityEditor.SerializedObject(decals);
                Assert.That(so.FindProperty("m_Settings.decalLayers").boolValue, Is.True, tier + " decal layers");
            }
        }

        [Test]
        public void SiteStepsBuildWhatSiteBuildsInShortSteps()
        {
            var mats = KitMaterials.Load();
            var site = Stub.sites.Where(s => s.archetype == "tower-real").OrderByDescending(s => s.glass.Length).First();
            var whole = new GameObject("whole (test)");
            var steps = new GameObject("steps (test)");
            try
            {
                var a = new KitReport();
                BuildingKit.Site(Stub, site, mats, whole.transform, a);
                var b = new KitReport();
                int n = BuildingKit.SiteSteps(Stub, site, mats, steps.transform, b).Count();
                int rows = new Rows(site.boxes, Stub.fields.boxes).Count + new Rows(site.glass, Stub.fields.glass).Count;
                Assert.That(n, Is.GreaterThanOrEqualTo(rows / BuildingKit.StepRows), "a step per StepRows boxes or panes");
                Assert.That(b.Renderers, Is.EqualTo(a.Renderers));
                Assert.That(b.VerticesByKind, Is.EquivalentTo(a.VerticesByKind));
                var names = whole.GetComponentsInChildren<MeshRenderer>().Select(r => r.name).ToArray();
                Assert.That(steps.GetComponentsInChildren<MeshRenderer>().Select(r => r.name), Is.EqualTo(names), "the same renderers in the same order");
                // The streets in steps match the street kit in one go too.
                var sub = Stub.Clip(site.lot.x - 96f, site.lot.z - 96f, site.lot.x + 96f, site.lot.z + 96f);
                var c = new KitReport();
                StreetKit.Build(sub, mats, whole.transform, c, horizon: false);
                var d = new KitReport();
                var marks = new StreetKit.Markings();
                Assert.That(StreetKit.BuildSteps(sub, mats, steps.transform, d, marks, horizon: false).Count(), Is.GreaterThanOrEqualTo(4));
                Assert.That(d.VerticesByKind, Is.EquivalentTo(c.VerticesByKind));
                Assert.That(d.Decals, Is.EqualTo(c.Decals));
                Assert.That(marks.Decals, Is.Not.Null);
            }
            finally
            {
                Object.DestroyImmediate(whole);
                Object.DestroyImmediate(steps);
            }
        }

        static KitMesh Shapes()
        {
            var kit = new KitMesh();
            kit.Box(new Vector3(3f, 4f, -2f), new Vector3(4f, 3f, 2f), 0.7f, 0.2f, Vector4.zero, Vector4.zero, Color.white, null, true);
            kit.Flat(new Vector3(0f, 0f, 0f), 5f, 3f, Vector4.zero, Vector4.zero, Color.white);
            kit.Cylinder(new Vector3(-4f, 0f, 1f), 0.4f, 0.3f, 3f, 7, Vector4.zero, Vector4.zero, Color.white);
            kit.Blob(new Vector3(0f, 6f, 0f), new Vector3(2f, 1.5f, 2f), 0.1f, 7, Vector4.zero, Vector4.zero, Color.white);
            return kit;
        }

        [Test]
        public void TrianglesFaceOutInUnity()
        {
            var kit = Shapes();
            int[] tris = kit.UnityTriangles();
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 a = kit.Positions[tris[i]], b = kit.Positions[tris[i + 1]], c = kit.Positions[tris[i + 2]];
                // Unity's front faces are clockwise seen from the front: Cross(b - a, c - a) points at the viewer.
                Vector3 face = Vector3.Cross(b - a, c - a);
                Vector3 n = kit.Normals[tris[i]] + kit.Normals[tris[i + 1]] + kit.Normals[tris[i + 2]];
                Assert.That(Vector3.Dot(face, n), Is.GreaterThan(0f), $"triangle {i / 3} faces in");
            }
        }

        [Test]
        public void TangentFrameFollowsTheFaceCoordinates()
        {
            var kit = new KitMesh();
            kit.Box(new Vector3(3f, 4f, -2f), new Vector3(4f, 3f, 2f), 0.7f, 0.2f, Vector4.zero, Vector4.zero, Color.white, null, true);
            Assert.That(kit.VertexCount, Is.EqualTo(24));
            for (int q = 0; q < kit.VertexCount; q += 4)
            {
                // Corners: 0 (u0, v0), 1 (u1, v0), 2 (u1, v1), 3 (u0, v1).
                Vector3 alongU = kit.Positions[q + 1] - kit.Positions[q], alongV = kit.Positions[q + 3] - kit.Positions[q];
                Vector4 t = kit.Tangents[q];
                Vector3 n = kit.Normals[q], tangent = new Vector3(t.x, t.y, t.z);
                Vector3 bitangent = Vector3.Cross(n, tangent) * t.w; // URP: cross(normal, tangent) * tangent.w
                Assert.That(Vector3.Dot(alongU.normalized, tangent), Is.GreaterThan(0.999f), $"face {q / 4}: tangent");
                Assert.That(Vector3.Dot(alongV.normalized, bitangent), Is.GreaterThan(0.999f), $"face {q / 4}: bitangent");
                Assert.That(kit.Uv0[q + 2].x, Is.EqualTo(kit.Uv0[q].z).Within(1e-5f), "u runs to L");
                Assert.That(kit.Uv0[q + 2].y, Is.EqualTo(kit.Uv0[q].w).Within(1e-5f), "v runs to H");
            }
        }

        [Test]
        public void CameraSweepStopsAtWalls()
        {
            var solids = new List<LookRoute.Solid> { new LookRoute.Solid { Centre = new Vector3(0f, 5f, 10f), Half = new Vector3(5f, 5f, 2f), Yaw = 0f, Pitch = 0f } };
            Assert.That(LookRoute.Sweep(new Vector3(0f, 2f, 0f), new Vector3(0f, 0f, 1f), 20f, solids), Is.EqualTo(8f).Within(1e-4f));
            Assert.That(LookRoute.Sweep(new Vector3(0f, 2f, 0f), new Vector3(0f, 0f, -1f), 20f, solids), Is.EqualTo(20f));
            var turned = new List<LookRoute.Solid> { new LookRoute.Solid { Centre = new Vector3(0f, 5f, 10f), Half = new Vector3(5f, 5f, 2f), Yaw = Mathf.PI / 2f, Pitch = 0f } };
            Assert.That(LookRoute.Sweep(new Vector3(0f, 2f, 0f), new Vector3(0f, 0f, 1f), 20f, turned), Is.EqualTo(5f).Within(1e-4f));
        }

        [Test]
        public void TextureArraysAndTablesLoad()
        {
            Assert.That(LookGlobals.Load(Stub.roomKinds), Is.True, LookGlobals.Problem);
            var table = JsonUtility.FromJson<TextureTable>(Resources.Load<TextAsset>(LookGlobals.TextureDir + "textures").text);
            Assert.That(Resources.Load<Texture2DArray>(LookGlobals.TextureDir + "facade_albedo").depth, Is.EqualTo(table.facade.Length));
            Assert.That(Resources.Load<Texture2DArray>(LookGlobals.TextureDir + "facade_nrm").depth, Is.EqualTo(table.facade.Length));
            Assert.That(Resources.Load<Texture2DArray>(LookGlobals.TextureDir + "ground_albedo").depth, Is.EqualTo(table.ground.Length));
            Assert.That(Resources.Load<Texture2DArray>(LookGlobals.TextureDir + "rooms").depth, Is.EqualTo(table.roomCount));
            Assert.That(Resources.Load<Texture2DArray>(LookGlobals.TreeDir + "trees_albedo").depth, Is.EqualTo(3));
            Assert.That(Resources.Load<Texture2DArray>(LookGlobals.TreeDir + "trees_nrm").depth, Is.EqualTo(3));
            var signs = Resources.Load<Texture2D>(LookGlobals.SignDir + "signs");
            Assert.That(signs, Is.Not.Null, "sign atlas");
            Assert.That(signs.width, Is.EqualTo(4096));
        }

        /// <summary>Every sign face has its atlas rectangle (the browser's layoutAtlas left none out), inside the atlas.</summary>
        [Test]
        public void EverySignHasItsAtlasRectangle()
        {
            int signs = 0;
            foreach (var site in Stub.sites)
            {
                var rows = new Rows(site.signs, Stub.fields.signs);
                int u = rows.Field("u0");
                for (int i = 0; i < rows.Count; i++, signs++)
                {
                    Assert.That(rows[i, u + 2], Is.GreaterThan(rows[i, u]), site.id);
                    Assert.That(rows[i, u + 3], Is.GreaterThan(rows[i, u + 1]), site.id);
                    Assert.That(rows[i, u], Is.InRange(0f, 1f));
                    Assert.That(rows[i, u + 3], Is.InRange(0f, 1f));
                }
            }
            Assert.That(signs, Is.GreaterThan(0));
        }

        [Test]
        public void TreeModelsLoadWithBothLodsAndTheBrowserHeight()
        {
            for (int s = 0; s < TreeKit.Species.Length; s++)
            {
                var model = TreeKit.Load(s, out string problem);
                Assert.That(model, Is.Not.Null, problem);
                Assert.That(model.Parts.Any(p => p.Leaf && p.Lod == 0), TreeKit.Species[s]);
                Assert.That(model.Parts.Any(p => p.Leaf && p.Lod == 1), TreeKit.Species[s]);
                Assert.That(model.Parts.Any(p => !p.Leaf && p.Lod == 0), TreeKit.Species[s]);
                var leaves0 = model.Parts.First(p => p.Leaf && p.Lod == 0).Mesh;
                var leaves1 = model.Parts.First(p => p.Leaf && p.Lod == 1).Mesh;
                Assert.That(leaves1.vertexCount, Is.LessThan(leaves0.vertexCount));
                // Limbed up like the browser's pruneTree: no foliage below the cut (5.9 model metres), the top near the model height.
                var bounds = model.Parts.Select(p => p.Mesh.bounds).Aggregate((a, b) => { a.Encapsulate(b); return a; });
                Assert.That(leaves0.bounds.min.y, Is.GreaterThan(4.5f), TreeKit.Species[s]);
                Assert.That(bounds.max.y, Is.EqualTo(TreeKit.ModelHeight[s]).Within(1.5f), TreeKit.Species[s]);
                Assert.That(bounds.min.y, Is.LessThan(0.5f), TreeKit.Species[s]);
            }
        }

        [Test]
        public void KitTreesAreTheBrowserModelsWithLodsPerTier()
        {
            var go = new GameObject("LookCity (trees test)");
            try
            {
                var city = go.AddComponent<LookCity>();
                city.BuildOnStart = false;
                Assert.That(city.Build(), Is.True, city.Problem);
                Assert.That(city.Trees, Is.Not.Null, "TreeKit fell back to simple crowns");
                // LookCity dresses the core area's streets (the stub's street layer also covers the context ring).
                var a = Stub.area;
                var rows = new Rows(Stub.Clip(a[0], a[1], a[2] + 0.01f, a[3] + 0.01f).trees, Stub.fields.trees);
                int kit = rows.Field("kit"), expected = 0;
                for (int i = 0; i < rows.Count; i++) if (rows[i, kit] > 0.5f) expected++;
                Assert.That(city.Trees.Groups.Count, Is.EqualTo(expected));
                Assert.That(expected, Is.GreaterThan(0));
                for (int tier = 0; tier < TreeKit.Tiers.Length; tier++)
                {
                    city.Trees.SetTier(tier);
                    var lods = city.Trees.Groups[0].GetLODs();
                    Assert.That(lods.Length, Is.EqualTo(2));
                    Assert.That(lods[0].screenRelativeTransitionHeight, Is.GreaterThan(lods[1].screenRelativeTransitionHeight));
                    var shadows = city.Trees.Renderers[0].shadowCastingMode;
                    Assert.That(shadows, Is.EqualTo(TreeKit.Tiers[tier].shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off));
                }
            }
            finally { Object.DestroyImmediate(go); }
        }

        [System.Serializable] sealed class TextureTable { public Entry[] facade, ground; public int roomCount; }
        [System.Serializable] sealed class Entry { public string id; }

        [Test]
        public void MaterialsUseTheLookShaderGraphs()
        {
            var mats = KitMaterials.Load();
            Assert.That(mats.Problem, Is.Null);
            foreach (var m in new[] { mats.Wall, mats.Glass, mats.ClearGlass, mats.Ground, mats.Painted, mats.Sign, mats.MarkingWhite, mats.MarkingYellow, mats.TreeBark, mats.TreeLeaves, mats.Clouds,
                mats.FarMass, mats.FarLand, mats.Water, mats.FarLights })
            {
                Assert.That(m.shader.name, Does.StartWith("OpenCity/SG_"), m.name);
                Assert.That(m.shader.isSupported, Is.True, m.shader.name);
            }
            // The rain streaks are the GameSystems weather kit's graph (com.gamesystems.weather Runtime/Unity).
            Assert.That(mats.Rain.shader.name, Is.EqualTo("GameSystems/SG_Precipitation"));
            Assert.That(mats.Rain.shader.isSupported, Is.True);
        }

        [Test]
        public void RainIsTheWeatherKitsPrecipitationLayerInTheBrowsersFrame()
        {
            var mats = KitMaterials.Load();
            var parent = new GameObject("rain test").transform;
            var camGo = new GameObject("rain camera");
            try
            {
                var cam = camGo.AddComponent<Camera>();
                var rain = new GameSystems.Weather.Unity.PrecipitationLayer(mats.Rain, parent, "rain") { MirrorX = true, Gain = CityLook.DefaultRainGain };
                var budgets = new[] { 0, 1, 2, 3 }.Select(GameSystems.Weather.Unity.PrecipitationLayer.BudgetForTier).ToArray();
                Assert.That(budgets, Is.EqualTo(new[] { 0, 520, 1100, 2000 }));
                var drawn = budgets.Select(b => { rain.Update(cam, b, 0.55f, new Vector2(2f, 1f), 1f, 1f, 0.016f); return rain.Drawn; }).ToArray();
                Assert.That(drawn, Is.EqualTo(new[] { 0, 342, 724, 1316 }), "three-precip.js: budget x min(1, rain / 0.9)^0.85");
                var vel = Shader.GetGlobalVector("_GS_PrecipVel");
                Assert.That(vel.x, Is.EqualTo(-1f).Within(1e-5f), "the weather's wind x is the browser's: mirrored into Unity's frame");
                Assert.That(vel.z, Is.EqualTo(0.5f).Within(1e-5f));
                Assert.That(Shader.GetGlobalVector("_GS_PrecipVolume"), Is.EqualTo(new Vector4(38f, 26f, 38f, 6f)));
                Assert.That(parent.GetComponentInChildren<MeshRenderer>().enabled, Is.True);
                rain.Update(cam, 2000, 0f, Vector2.zero, 1f, 1f, 0.016f);
                Assert.That(rain.Drawn, Is.EqualTo(0));
                Assert.That(parent.GetComponentInChildren<MeshRenderer>(true).enabled, Is.False, "no rain, no draw");
            }
            finally
            {
                foreach (var f in parent.GetComponentsInChildren<MeshFilter>(true)) if (f.sharedMesh != null) Object.DestroyImmediate(f.sharedMesh);
                Object.DestroyImmediate(parent.gameObject);
                Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void GlassDoorsOpenAsTheViewerComesNear()
        {
            var mats = KitMaterials.Load();
            var root = new GameObject("doors test").transform;
            try
            {
                // Browser frame: a hinged door at (10, 1.2, 5) and a sliding door at (20, 1.2, 5), both facing +z (yaw 0).
                var leaves = new List<BuildingKit.DoorLeaf>();
                leaves.AddRange(BuildingKit.DoorLeaves(new Vector3(10f, 1.2f, 5f), new Vector3(1.2f, 2.4f, 0.06f), 0f, LookDoor.Hinge, Color.white));
                leaves.AddRange(BuildingKit.DoorLeaves(new Vector3(20f, 1.2f, 5f), new Vector3(2f, 2.4f, 0.06f), 0f, LookDoor.Slide, Color.white));
                Assert.That(leaves.Count, Is.EqualTo(3), "one hinged leaf, two sliding leaves");
                BuildingKit.AddDoors(root, leaves, mats.ClearGlass, new KitReport());
                var doors = root.GetComponentsInChildren<LookDoor>();
                Assert.That(doors.Length, Is.EqualTo(3));
                var hinge = doors.Single(d => d.kind == LookDoor.Hinge);
                var slides = doors.Where(d => d.kind == LookDoor.Slide).ToArray();
                Assert.That(hinge.centre, Is.EqualTo(new Vector3(-10f, 1.2f, 5f)), "the door's centre in Unity's mirrored frame");
                Assert.That(hinge.closed.x, Is.EqualTo(-9.4f).Within(1e-4f), "the hinge is the leaf's left edge in the browser's frame");
                var shut = slides.Select(d => d.transform.localPosition).ToArray();

                LookDoor.Viewer = new Vector3(-10f, 0.1f, 40f);
                LookDoor.StepAll(0f, true);
                Assert.That(doors.All(d => d.openness == 0f), "far away every door stays shut");
                LookDoor.Viewer = new Vector3(-10f, 0.1f, 6.5f);
                LookDoor.StepAll(0.25f);
                Assert.That(hinge.openness, Is.EqualTo(0.4f).Within(1e-4f), "the browser's hinge speed, 1.6 a second");
                Assert.That(slides.All(d => d.openness == 0f), "the sliding door is 10 m away");
                LookDoor.StepAll(1f);
                Assert.That(hinge.openness, Is.EqualTo(1f));
                Assert.That(Quaternion.Angle(hinge.transform.localRotation, Quaternion.identity), Is.EqualTo(LookDoor.OpenAngle * Mathf.Rad2Deg).Within(0.01f));
                LookDoor.Viewer = new Vector3(-20f, 0.1f, 6f);
                LookDoor.StepAll(0f, true);
                Assert.That(hinge.openness, Is.EqualTo(0f));
                Assert.That(slides.All(d => d.openness == 1f));
                for (int i = 0; i < slides.Length; i++)
                {
                    float moved = (slides[i].transform.localPosition - shut[i]).magnitude;
                    Assert.That(moved, Is.EqualTo(0.92f).Within(1e-4f), "a leaf slides by 0.92 of its width");
                }
                Assert.That(Vector3.Dot(slides[0].transform.localPosition - shut[0], slides[1].transform.localPosition - shut[1]), Is.LessThan(0f), "the leaves part");
                LookDoor.Viewer = new Vector3(-20f, 4.5f, 6f);
                LookDoor.StepAll(0f, true);
                Assert.That(slides.All(d => d.openness == 0f), "a viewer on the floor above does not open it");
            }
            finally
            {
                LookDoor.Viewer = null;
                foreach (var f in root.GetComponentsInChildren<MeshFilter>(true)) if (f.sharedMesh != null) Object.DestroyImmediate(f.sharedMesh);
                Object.DestroyImmediate(root.gameObject);
            }
        }

        [Test]
        public void DaySkylightIsTheBrowsersSkyBlueInside()
        {
            LookEnvironment.DaySkylight(3, out var sky, out var equator, out var ground);
            Assert.That(sky.b, Is.GreaterThan(sky.r * 1.2f), "the environment map's sky blue lights an interior from above");
            Assert.That(ground.grayscale, Is.LessThan(sky.grayscale), "the ground's bounce is darker");
            LookEnvironment.DaySkylight(0, out var minSky, out _, out var minGround);
            Assert.That(minSky.b, Is.GreaterThan(minSky.r), "MINIMAL: the hemisphere's pale sky (#e0eef0)");
            Assert.That(minGround.r, Is.GreaterThan(minGround.b), "over its warm ground (#8f7e68)");
        }

        [Test]
        public void CloudsFollowTheWeatherCoverAndTheTiersOctaves()
        {
            var mats = KitMaterials.Load();
            var parent = new GameObject("clouds test").transform;
            var camGo = new GameObject("clouds camera");
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.farClipPlane = 3000f;
                var clouds = new CloudLayer(mats.Clouds, parent, "rain", 0);
                Assert.That(clouds.Cover, Is.EqualTo(0.92f).Within(1e-4f), "rain's cover");
                clouds.SetWeather("clear");
                Assert.That(clouds.Cover, Is.EqualTo(0.06f).Within(1e-4f), "clear's cover, at once");
                clouds.SetWeather("no such weather");
                Assert.That(clouds.Weather.Kind, Is.EqualTo("clear"), "an unknown kind reads as clear");

                var dome = parent.GetComponentInChildren<MeshRenderer>();
                Assert.That(dome.shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off));
                cam.transform.position = new Vector3(10f, 2f, -5f);
                clouds.Update(cam, 3, 0f, 12f, 1f, Color.blue, Color.white);
                Assert.That(dome.enabled, Is.True);
                Assert.That(dome.transform.position, Is.EqualTo(cam.transform.position), "the dome sits on the camera");
                Assert.That(dome.transform.lossyScale.x, Is.EqualTo(CloudLayer.DomeRadius(3000f, RenderSettings.fog && RenderSettings.fogMode == FogMode.Exponential ? RenderSettings.fogDensity : 0f)).Within(0.01f));
                Assert.That(CloudLayer.DomeRadius(3000f, 0f), Is.EqualTo(CloudLayer.FarShare * 3000f).Within(0.01f), "just inside the far plane, behind the far field");
                Assert.That(CloudLayer.DomeRadius(30000f, 1f / 5200f), Is.EqualTo(CloudLayer.MaxRadius * 0.721f).Within(20f), "a clear day's haze: 14.4 km");
                float thick = 0.0007f, r = CloudLayer.DomeRadius(30000f, thick);
                Assert.That(Mathf.Exp(-thick * r), Is.GreaterThanOrEqualTo(1f / 16f - 1e-4f), "a rainy night's haze leaves 1 / 16 of the cloud to take the fog back from");
                var g = Shader.GetGlobalVector("_OC_Clouds");
                Assert.That(g.x, Is.EqualTo(0.06f).Within(1e-4f));
                Assert.That(g.w, Is.EqualTo(4f), "HIGH: four octaves, as the browser");
                Assert.That(g.z, Is.GreaterThan(0.9f), "the noon sun is visible under a clear sky");
                clouds.Update(cam, 3, 1f, 0f, 1f, Color.blue, Color.white);
                Assert.That(Shader.GetGlobalVector("_OC_Clouds").z, Is.EqualTo(0f), "no sun at midnight");
                clouds.SetWeather("rain");
                clouds.Update(cam, 3, 1f, 0f, 1f, Color.blue, Color.white);
                // The night gain scales the whole colour (the browser frames' brightness); the tests read it back out.
                var shade = Shader.GetGlobalVector("_OC_CloudShade") / CloudLayer.NightGain;
                Assert.That(shade.z, Is.LessThan(0.4f), "a rainy night's sky dulls to grey (tintSky), so the clouds' base is not blue");
                Assert.That(shade.x, Is.GreaterThan(0.08f), "the base takes the haze's glow");
                clouds.Update(cam, 0, 0f, 12f, 1f, Color.blue, Color.white);
                Assert.That(dome.enabled, Is.False, "MINIMAL has no clouds by day");
                clouds.Update(cam, 0, 1f, 0f, 1f, Color.blue, Color.white);
                Assert.That(dome.enabled, Is.True, "MINIMAL's night sky has the haze band at the horizon");
                var deck = Shader.GetGlobalVector("_OC_Clouds");
                Assert.That(deck.w, Is.EqualTo(0f), "no noise octaves on MINIMAL");
                Assert.That(deck.x, Is.EqualTo(1f).Within(1e-4f), "a full band at midnight");
                Assert.That(Shader.GetGlobalVector("_OC_CloudShade").w, Is.EqualTo(CloudLayer.DeckBand).Within(1e-5f),
                    "the band fades out by DeckBand above the horizon, so the skybox's night blue shows overhead");
            }
            finally { Object.DestroyImmediate(parent.gameObject); Object.DestroyImmediate(camGo); }
        }

        [Test]
        public void UnlitTiersGiveTheNearStreetPoolsTheirOwnShare()
        {
            try
            {
                LookGlobals.SetLamps(1f, CityLight.RadiusAt(3));
                Assert.That(Shader.GetGlobalVector("_OC_Tune2").y, Is.EqualTo(LookGlobals.Tune2.y).Within(1e-5f), "HIGH: the share beside the spot lights");
                LookGlobals.SetLamps(1f, LookGlobals.UnlitPoolRadius, LookGlobals.UnlitNearPoolShare);
                Assert.That(Shader.GetGlobalVector("_OC_Lamps").y, Is.EqualTo(LookGlobals.UnlitPoolRadius));
                Assert.That(Shader.GetGlobalVector("_OC_Tune2").y, Is.EqualTo(LookGlobals.UnlitNearPoolShare).Within(1e-5f), "LOW: the unlit share");
                LookGlobals.SetTune(LookGlobals.Tune);
                Assert.That(Shader.GetGlobalVector("_OC_Tune2").y, Is.EqualTo(LookGlobals.UnlitNearPoolShare).Within(1e-5f), "a calibration reload keeps the tier's share");
                Assert.That(Shader.GetGlobalVector("_OC_Tune2").z, Is.EqualTo(LookGlobals.Tune2.z).Within(1e-5f));
            }
            finally { LookGlobals.SetLamps(0f); }
        }

        [Test]
        public void StreetPoolsStopShortOfWhiteAndFollowTheBrowsersLevel()
        {
            // view.js R7-7b: dark x (0.25 + rain x 0.22) x 1.7 on the shadow tiers, x 3 (UnlitPoolLevel) on the others.
            Assert.That(LookGlobals.StreetPoolLevel(1f, 0.55f, 3), Is.EqualTo(0.371f * 1.7f).Within(1e-4f));
            Assert.That(LookGlobals.StreetPoolLevel(1f, 0.55f, 1), Is.EqualTo(0.371f * LookGlobals.UnlitPoolLevel).Within(1e-4f));
            Assert.That(LookGlobals.StreetPoolLevel(0f, 1f, 3), Is.EqualTo(0f), "no pools by day");
            LookGlobals.SetTune(LookGlobals.Tune);
            var t4 = Shader.GetGlobalVector("_OC_Tune4");
            // The pools' display sum stops below white: near it the inverse tone curve runs to scene values the upscaler
            // smears yellow over the poles (follow-up 4); above the haze band's top the night clouds keep their gaps.
            Assert.That(t4.y, Is.EqualTo(LookGlobals.Tune4.y).Within(1e-6f));
            Assert.That(LookGlobals.DefaultTune4.y, Is.InRange(0.6f, 0.95f), "a cream white, not the inverse's runaway");
            Assert.That(LookGlobals.DefaultTune4.z, Is.InRange(0.02f, 0.3f), "the night haze closes the gaps a few degrees over the horizon");
        }

        [Test]
        public void TileGroundStopsAtTheBaysQuay()
        {
            // The browser cuts its ground plane by the city's water holes (view.js); the street kit cuts the tiles' ground the same way.
            var water = FarData.WaterCells(FarData.LoadDefault());
            Assert.That(water.Count, Is.GreaterThan(0), "the bay as rectangles");
            Assert.That(water.Min(r => r.x), Is.EqualTo(612f).Within(0.01f), "the quay line");
            var left = StreetKit.Cut(new Vector4(528f, -48f, 720f, 144f), water);
            Assert.That(left.Sum(r => (r.z - r.x) * (r.w - r.y)), Is.EqualTo((612f - 528f) * 192f).Within(1f), "a coast tile keeps its land only");
            Assert.That(left.All(r => r.z <= 612.01f), Is.True);
            var inland = StreetKit.Cut(new Vector4(0f, 0f, 192f, 192f), water);
            Assert.That(inland.Count, Is.EqualTo(1), "an inland tile is whole");
        }

        [Test]
        public void FarFieldDrawsTheBrowsersHorizonPerTier()
        {
            var data = FarData.LoadDefault();
            Assert.That(data, Is.Not.Null, "far-field stub in Resources");
            Assert.That(data.tiers.Select(t => t.name), Is.EqualTo(new[] { "MINIMAL", "LOW", "MEDIUM", "HIGH" }));
            Assert.That(data.ring.xz.Length, Is.EqualTo(data.ring.heights.Length * 2));
            Assert.That(data.ring.heights.Length, Is.EqualTo((data.ring.rings + 1) * data.ring.segments));
            Assert.That(data.ring.water.Count(w => w != 0), Is.GreaterThan(1000), "the sea round the city");
            var mats = KitMaterials.Load();
            var parent = new GameObject("far test").transform;
            var camGo = new GameObject("far camera");
            float density = RenderSettings.fogDensity;
            try
            {
                var cam = camGo.AddComponent<Camera>();
                var far = new FarField(data, mats, parent);
                // Nothing of the far field inside the imported tiles; the bay is water.
                Assert.That(far.InNear(100f, 100f), Is.True);
                Assert.That(far.InBay(1000f, 0f), Is.True);
                Assert.That(far.InBay(0f, 0f), Is.False);
                int f = data.fields.masses.Length, fx = FarData.Field(data.fields.masses, "x"), fz = FarData.Field(data.fields.masses, "z");
                for (int o = 0; o < data.masses.Length; o += f)
                    Assert.That(far.InNear(data.masses[o + fx], data.masses[o + fz]) && data.masses[o + FarData.Field(data.fields.masses, "height")] > 30f, Is.False,
                        "no tall far mass stands in an imported tile");
                int[] counts = new int[4];
                for (int tier = 0; tier < 4; tier++)
                {
                    far.SetTier(tier);
                    counts[tier] = far.MassCount;
                    var names = parent.GetComponentsInChildren<MeshRenderer>(true).Select(r => r.name).ToArray();
                    Assert.That(names, Has.Member("far land"), $"tier {tier}");
                    Assert.That(names, Has.Member("far quay"), $"tier {tier}: the quay where the tiles meet the bay");
                    Assert.That(names, Has.Member("far ground"), $"tier {tier}");
                    Assert.That(names, Has.Member("far bay"), $"tier {tier}");
                    Assert.That(names.Contains("far sea"), Is.EqualTo(tier > 0), $"tier {tier}: MINIMAL paints the sea into the land");
                    Assert.That(far.LightCount, Is.GreaterThan(20000), $"tier {tier}: the night lights");
                    Assert.That(far.Far, Is.EqualTo(data.tiers[tier].far));
                    Assert.That(RenderSettings.fogDensity, Is.EqualTo(1f / data.tiers[tier].aerial).Within(1e-9f), "haze 1 - exp(-d / aerial)");
                    Assert.That(far.MeshCount, Is.LessThanOrEqualTo(60), $"tier {tier}: draws");
                }
                Assert.That(counts[0], Is.LessThan(counts[1]));
                Assert.That(counts[1], Is.LessThan(counts[2]));
                Assert.That(counts[2], Is.LessThan(counts[3]));
                far.Update(cam, 0f, 1f, Color.blue, Color.white, Vector3.up, Color.white, 1f);
                Assert.That(cam.farClipPlane, Is.EqualTo(data.tiers[3].far), "the camera takes the tier's far plane");
                var lights = parent.GetComponentsInChildren<MeshRenderer>(true).First(r => r.name == "far lights");
                Assert.That(lights.enabled, Is.False, "no far lights by day");
                Assert.That(Shader.GetGlobalVector("_OC_Sea").y, Is.EqualTo(2f), "HIGH: the wave model");
                far.Update(cam, 1f, 1f, Color.blue, Color.white, Vector3.up, Color.white, 0f);
                Assert.That(lights.enabled, Is.True, "the far lights at night");
                far.SetTier(0);
                far.Update(cam, 1f, 1f, Color.blue, Color.white, Vector3.up, Color.white, 0f);
                Assert.That(Shader.GetGlobalVector("_OC_Sea").y, Is.EqualTo(0f), "MINIMAL: a flat shaded plane");
                far.Dispose();
            }
            finally
            {
                RenderSettings.fogDensity = density;
                Object.DestroyImmediate(parent.gameObject);
                Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void HazeFollowsTheWeatherAndTheCameraHeightAsTheBrowsers()
        {
            float aerial = 5200f, view = FarField.ViewDistance[3];
            // From a roof on a clear day: close to the far field's own haze, 1 - exp(-d / aerial), plus the thin street layer.
            float roof = FarField.HazeDensity(aerial, 0f, 70f, view, out float clearShare);
            Assert.That(clearShare, Is.EqualTo(1f));
            Assert.That(roof * aerial, Is.InRange(1f, 1.4f));
            // At street level the city's low layer of dust and exhaust thickens the first 600 m (fog.js farGround).
            float street = FarField.HazeDensity(aerial, 0f, 2f, view, out _);
            Assert.That(street, Is.GreaterThan(1.5f * roof));
            // Rain (fog 0.08) shortens the haze and pulls in some of the fog wall: denser, and the far lights reach less far.
            float rain = FarField.HazeDensity(aerial, 0.08f, 70f, view, out float rainShare);
            Assert.That(rain, Is.GreaterThan(1.5f * roof));
            Assert.That(rainShare, Is.InRange(0.6f, 0.9f));
            // A fog bank (fog 1) closes the view to tens of metres, still finite.
            float bank = FarField.HazeDensity(aerial, 1f, 2f, view, out _);
            Assert.That(1f - Mathf.Exp(-bank * 30f), Is.InRange(0.4f, 0.995f), "a fog bank hides most of 30 m");
            Assert.That(float.IsNaN(bank) || float.IsInfinity(bank), Is.False);
        }

        [Test]
        public void NightTurnsTheFogNeutralAndTheExposureDownByTheBrowsersShare()
        {
            var fog = RenderSettings.fogColor;
            var light = CityLight.Capture();
            try
            {
                light.SetNight(0f, null);
                Assert.That(RenderSettings.fogColor, Is.EqualTo(fog), "the day keeps its fog");
                Assert.That(light.NightExposureWeight, Is.EqualTo(0f));
                light.SetNight(1f, null);
                Assert.That(RenderSettings.fogColor, Is.EqualTo(CityLight.NightFog), "the night's neutral haze");
                var c = RenderSettings.fogColor;
                Assert.That(c.b, Is.LessThanOrEqualTo(c.r), "a warm grey (the city's glow), not blue");
                Assert.That(c.r - c.b, Is.LessThan(0.1f), "a dull grey, not orange");
                Assert.That(light.NightExposureWeight, Is.EqualTo(1f));
                var volume = Object.FindObjectsByType<UnityEngine.Rendering.Volume>(FindObjectsSortMode.None).First(v => v.name == "night exposure");
                Assert.That(volume.sharedProfile.TryGet(out UnityEngine.Rendering.Universal.ColorAdjustments adjust), Is.True);
                Assert.That(adjust.postExposure.overrideState, Is.True);
                Assert.That(Mathf.Pow(2f, CityLight.NightExposureEv), Is.EqualTo(0.92f / 1.12f).Within(1e-3f), "time-weather.js: 0.92 against 1.12");
                // The skylight is the browser's hemisphere at 0.2 plus its 0.08 ambient: near neutral, not the day sky's blue.
                var up = RenderSettings.ambientSkyColor.linear;
                Assert.That(up.r, Is.EqualTo(CityLight.NightSkylight(1f).r).Within(2e-3f));
                Assert.That(up.b / up.r, Is.LessThan(1.35f), "a neutral night street, not a blue one");
                Assert.That(RenderSettings.ambientGroundColor.linear.grayscale, Is.LessThan(up.grayscale), "the ground's bounce is darker than the sky");
            }
            finally
            {
                light.SetNight(0f, null);
                foreach (var v in Object.FindObjectsByType<UnityEngine.Rendering.Volume>(FindObjectsSortMode.None))
                    if (v.name == "night exposure") Object.DestroyImmediate(v.gameObject);
                RenderSettings.fogColor = fog;
            }
        }
    }
}
