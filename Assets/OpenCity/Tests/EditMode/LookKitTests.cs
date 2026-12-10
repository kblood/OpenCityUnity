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
        [Test]
        public void StubHasEverySliceArchetypeOfTheCityExport()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), OpenCity.EditorTools.CityImport.CityImporter.ExportDir);
            if (!System.IO.Directory.Exists(root)) Assert.Ignore("city export not fetched (node tools/fetch-opencity.mjs)");
            var export = OpenCity.CityData.CityExport.Open(root, verify: false);
            var area = export.Layout.District("downtown").Bounds;
            var slice = new HashSet<string>();
            foreach (var tile in export.Layout.Tiles.Where(t => t.Bounds.Overlaps(area)))
                foreach (var site in export.LoadTile(tile.Key).Sites) slice.Add(site.Archetype);
            Assert.That(slice, Is.Not.Empty);
            Assert.That(Stub.archetypes, Is.SupersetOf(slice), "slice archetypes missing from the look stub");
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
                var rows = new Rows(Stub.trees, Stub.fields.trees);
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
            foreach (var m in new[] { mats.Wall, mats.Glass, mats.ClearGlass, mats.Ground, mats.Painted, mats.Sign, mats.MarkingWhite, mats.MarkingYellow, mats.TreeBark, mats.TreeLeaves })
            {
                Assert.That(m.shader.name, Does.StartWith("OpenCity/SG_"), m.name);
                Assert.That(m.shader.isSupported, Is.True, m.shader.name);
            }
        }
    }
}
