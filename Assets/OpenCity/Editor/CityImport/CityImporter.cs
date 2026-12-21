using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenCity.City;
using OpenCity.CityData;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OpenCity.EditorTools.CityImport
{
    /// <summary>
    /// Builds the pinned OpenCity city export (Assets/OpenCity/Imported/CityExport~, opencity.lock.json) into additive scenes:
    /// one per 192 m tile under Generated/Scenes/cell_CI_CJ/ (the 768 m cell it belongs to), holding the tile's ground, road
    /// surfaces, kerbed sidewalks and medians, painted flats and building massing as tile-local meshes; MeshColliders tagged by
    /// surface; anchors, street light sites and building sites as marker objects. The district's tiles and a ring of context
    /// tiles around them are built the same way (the ring's buildings too, since v4). Each tile is dressed with the look kit
    /// before it is saved (<see cref="LookBaker"/>, since v5), so the player streams dressed tiles. Also writes the CityBoot
    /// scene, the CityManifest and an import stamp: a second run with the same export, importer version and look inputs
    /// (<see cref="LookBaker.InputsHash"/>) does nothing.
    /// Generated/ is gitignored (a build output keyed by the export hash and <see cref="Version"/>).
    /// </summary>
    public static class CityImporter
    {
        /// <summary>Bump when the generated content changes for the same export.</summary>
        public const int Version = 8; // 3: CityBoot carries the look kit (CityLook); 4: the context ring's buildings (massing, colliders, site markers); 5: the look baked into the tiles (LookBaker); 7: bus shelter roofs block the camera only (CityMeshBuilder.IsShelterRoof, SurfaceKind.Canopy on Ignore Raycast); 8: bodies for the drawn-only kinds the catalogue lists as solid (WorldObjects.TileBody)
        public const string ExportDir = "Assets/OpenCity/Imported/CityExport~";
        public const string GeneratedDir = "Assets/OpenCity/Generated";
        public const string ScenesDir = GeneratedDir + "/Scenes";
        public const string MaterialsDir = GeneratedDir + "/Materials";
        public const string ResourcesDir = GeneratedDir + "/Resources";
        public const string ManifestPath = ResourcesDir + "/" + CityManifest.ResourceName + ".asset";
        public const string BootScenePath = ScenesDir + "/CityBoot.unity";
        public const string StampPath = GeneratedDir + "/import-stamp.json";

        public sealed class Options
        {
            public string District = "downtown";
            public int ContextRing = 1;
            public bool Force;
            /// <summary>Bake the look into the tiles (off: the tiles as U1 imports them; CityLook dresses them at runtime).</summary>
            public bool BakeLook = true;
        }

        public sealed class Result
        {
            public bool Skipped;
            public string ExportSha256;
            public int Tiles, ContextTiles, Vertices, Triangles, Boxes;
            public int LookTiles, LookMeshes, LookVertices, LookSites;
            public double Seconds;
            public override string ToString() => Skipped
                ? $"city import up to date (export {ExportSha256.Substring(0, 16)}, importer v{Version})"
                : $"city import: {Tiles} tiles + {ContextTiles} context tiles, {Boxes} boxes, {Vertices} vertices, {Triangles} triangles; look baked into {LookTiles} tiles ({LookSites} sites, {LookMeshes} meshes, {LookVertices} vertices) in {Seconds:0.0} s (export {ExportSha256.Substring(0, 16)})";
        }

        static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);
        static string Abs(string assetPath) => Path.Combine(ProjectRoot, assetPath);

        /// <summary>The exportSha256 that opencity.lock.json pins.</summary>
        public static string PinnedExportSha256()
        {
            var lockJson = Jn.Obj(MiniJson.Parse(File.ReadAllText(Path.Combine(ProjectRoot, "opencity.lock.json"))), "opencity.lock.json");
            return Jn.Str(Jn.Obj(lockJson, "export"), "exportSha256");
        }

        static string StampText(string sha, Options o) =>
            $"{{\"exportSha256\":\"{sha}\",\"importerVersion\":{Version},\"district\":\"{o.District}\",\"contextRing\":{o.ContextRing},\"look\":\"{(o.BakeLook ? LookBaker.InputsHash(ProjectRoot) : "none")}\"}}";

        /// <summary>True when the generated content matches the pinned export and this importer.</summary>
        public static bool UpToDate(Options o = null)
        {
            o ??= new Options();
            string stamp = Abs(StampPath);
            return File.Exists(stamp) && File.ReadAllText(stamp) == StampText(PinnedExportSha256(), o) && CityManifest.Load() != null
                && File.Exists(Abs(BootScenePath));
        }

        public static Result EnsureImported(Options o = null)
        {
            o ??= new Options();
            if (!o.Force && UpToDate(o)) return new Result { Skipped = true, ExportSha256 = PinnedExportSha256() };
            return Import(o);
        }

        public static Result Import(Options o)
        {
            var started = DateTime.UtcNow;
            string pinned = PinnedExportSha256();
            var export = CityExport.Open(Abs(ExportDir), verify: true, expectedExportSha256: pinned);
            var layout = export.Layout;
            var district = layout.District(o.District) ?? throw new ArgumentException($"no district {o.District} in the export");
            var area = district.Bounds;

            var core = layout.Tiles.Where(t => t.Bounds.Overlaps(area)).ToList();
            var coreKeys = new HashSet<string>(core.Select(t => t.Key));
            var context = layout.Tiles.Where(t => !coreKeys.Contains(t.Key) && core.Any(c => Math.Abs(c.I - t.I) <= o.ContextRing && Math.Abs(c.J - t.J) <= o.ContextRing)).ToList();

            if (Directory.Exists(Abs(GeneratedDir))) AssetDatabase.DeleteAsset(GeneratedDir);
            if (File.Exists(Abs(GeneratedDir + ".meta"))) File.Delete(Abs(GeneratedDir + ".meta"));
            Directory.CreateDirectory(Abs(ScenesDir));
            Directory.CreateDirectory(Abs(MaterialsDir));
            Directory.CreateDirectory(Abs(ResourcesDir));
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var materials = new Materials();
            var entries = new List<CityManifest.Tile>();
            using var baker = o.BakeLook ? new LookBaker() : null;

            var result = new Result { ExportSha256 = export.Lock.ExportSha256 };
            var anchors = export.Anchors.ToDictionary(a => a.Name);
            var setup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                int n = 0, total = core.Count + context.Count;
                foreach (var (tref, isContext) in core.Select(t => (t, false)).Concat(context.Select(t => (t, true))))
                {
                    n++;
                    if (!Application.isBatchMode) EditorUtility.DisplayProgressBar("City import", $"tile {tref.Key}", n / (float)total);
                    var tile = export.LoadTile(tref.Key);
                    var built = BuildTileScene(export, tile, isContext, anchors, materials, baker, out var entry);
                    entries.Add(entry);
                    result.Vertices += built.Visual.VertexCount;
                    result.Triangles += built.Visual.TriangleCount;
                    result.Boxes += built.BoxesDrawn;
                    if (isContext) result.ContextTiles++; else result.Tiles++;
                }
                if (baker != null)
                {
                    result.LookTiles = baker.Tiles; result.LookMeshes = baker.Meshes; result.LookVertices = baker.Vertices; result.LookSites = baker.Sites;
                }
                // Created last: opening each tile scene in Single mode unloads unused in-memory objects.
                var manifest = ScriptableObject.CreateInstance<CityManifest>();
                manifest.exportSha256 = export.Lock.ExportSha256;
                manifest.generatorCommit = export.Lock.Commit;
                manifest.importerVersion = Version;
                manifest.tileSize = layout.Grid.Tile;
                manifest.cellSize = layout.Grid.Cell;
                manifest.district = district.Id;
                manifest.districtMinX = area.MinX; manifest.districtMinZ = area.MinZ; manifest.districtMaxX = area.MaxX; manifest.districtMaxZ = area.MaxZ;
                if (layout.PlayerSpawn != null)
                {
                    manifest.spawnX = layout.PlayerSpawn[0]; manifest.spawnY = layout.PlayerSpawn[1]; manifest.spawnZ = layout.PlayerSpawn[2]; manifest.spawnYaw = layout.PlayerSpawnYaw;
                }

                manifest.tiles = entries;
                AssetDatabase.CreateAsset(manifest, ManifestPath);
                AssetDatabase.SaveAssets();
                BuildBootScene(manifest);
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
                if (setup.Length > 0 && setup.All(x => !string.IsNullOrEmpty(x.path))) EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
            AssetDatabase.SaveAssets();
            File.WriteAllText(Abs(StampPath), StampText(export.Lock.ExportSha256, o));
            AssetDatabase.Refresh();
            result.Seconds = (DateTime.UtcNow - started).TotalSeconds;
            Debug.Log($"[city-import] {result}");
            return result;
        }

        public static string ScenePath(string cell, string key) => $"{ScenesDir}/cell_{cell}/tile_{key}.unity";

        static TileMeshes BuildTileScene(CityExport export, CityTile tile, bool isContext, Dictionary<string, CityAnchor> anchors, Materials materials, LookBaker baker,
            out CityManifest.Tile entry)
        {
            var layout = export.Layout;
            var grid = layout.Grid;
            var meshes = CityMeshBuilder.Build(layout, tile);
            CityPlacement.TileRoot(grid, tile.I, tile.J, out double rootX, out double rootZ);

            // Single: Unity refuses an additive new scene next to an untitled one (batchmode, the test runner).
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var rootGo = new GameObject($"Tile {tile.Key}");
            SceneManager.MoveGameObjectToScene(rootGo, scene);
            var root = rootGo.AddComponent<TileRoot>();
            root.key = tile.Key; root.i = tile.I; root.j = tile.J; root.cell = tile.Cell;
            root.worldX = rootX; root.worldZ = rootZ; root.context = isContext;
            root.boxes = meshes.BoxesDrawn; root.solids = meshes.BoxesSolid;
            root.Place(0, 0);

            // Drawn geometry.
            var visual = Child(rootGo.transform, "Visual");
            var mf = visual.AddComponent<MeshFilter>();
            mf.sharedMesh = ToMesh(meshes.Visual, $"tile_{tile.Key}_visual", normals: true);
            var mr = visual.AddComponent<MeshRenderer>();
            mr.sharedMaterials = meshes.Visual.Keys.Select(materials.Get).ToArray();
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
            GameObjectUtility.SetStaticEditorFlags(visual, StaticEditorFlags.ContributeGI | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);

            // Colliders by surface.
            var colliders = Child(rootGo.transform, "Colliders");
            foreach (var kv in meshes.Colliders.OrderBy(k => k.Key))
            {
                var go = Child(colliders.transform, kv.Key.ToString());
                var mc = go.AddComponent<MeshCollider>();
                mc.sharedMesh = ToMesh(kv.Value, $"tile_{tile.Key}_collider_{kv.Key}", normals: false);
                go.AddComponent<SurfaceTag>().kind = kv.Key;
                // a shelter roof blocks the camera only (PlayerCamera casts for it): off every other query
                if (kv.Key == SurfaceKind.Canopy) go.layer = 2;
                go.isStatic = true;
            }

            // Anchors.
            var anchorParent = Child(rootGo.transform, "Anchors");
            foreach (string name in tile.AnchorNames)
            {
                if (!anchors.TryGetValue(name, out var a)) continue;
                var go = Child(anchorParent.transform, name);
                CityPlacement.ToTileLocal(grid, tile.I, tile.J, a.X, a.Y, a.Z, out float x, out float y, out float z);
                go.transform.localPosition = new Vector3(x, y, z);
                go.transform.localRotation = Quaternion.Euler(0f, CityPlacement.YawDegrees(a.Yaw), 0f);
                var m = go.AddComponent<CityAnchorMarker>();
                m.anchorName = a.Name; m.kind = a.Kind; m.jsYaw = a.Yaw; m.jsX = a.X; m.jsY = a.Y; m.jsZ = a.Z;
            }

            // Street light sites.
            var lampParent = Child(rootGo.transform, "Streetlights");
            foreach (var lamp in tile.Lamps)
            {
                var go = Child(lampParent.transform, lamp.Id);
                CityPlacement.ToTileLocal(grid, tile.I, tile.J, lamp.X, 0, lamp.Z, out float x, out float y, out float z);
                go.transform.localPosition = new Vector3(x, y, z);
                go.transform.localRotation = Quaternion.Euler(0f, CityPlacement.YawDegrees(lamp.Yaw), 0f);
                CityPlacement.ToTileLocal(grid, tile.I, tile.J, lamp.BulbX, lamp.BulbY, lamp.BulbZ, out float bx, out float by, out float bz);
                var s = go.AddComponent<StreetlightSite>();
                s.lampId = lamp.Id;
                s.bulbLocal = new Vector3(bx, by, bz);
            }

            // Building sites (the context ring's too: the look dresses every marker).
            var siteParent = Child(rootGo.transform, "Sites");
            foreach (var site in tile.Sites)
            {
                var go = Child(siteParent.transform, site.Id);
                CityPlacement.ToTileLocal(grid, tile.I, tile.J, site.LotX, site.LotY, site.LotZ, out float x, out float y, out float z);
                go.transform.localPosition = new Vector3(x, y, z);
                go.transform.localRotation = Quaternion.Euler(0f, CityPlacement.YawDegrees(site.LotYaw), 0f);
                var b = go.AddComponent<BuildingSite>();
                b.siteId = site.Id; b.archetype = site.Archetype; b.siteName = site.Name; b.district = site.District;
                b.height = (float)site.Height; b.baseY = (float)site.LotY;
                b.storeys = site.Storeys.Select(h => (float)h).ToArray();
                b.minX = site.Bounds.MinX; b.minZ = site.Bounds.MinZ; b.maxX = site.Bounds.MaxX; b.maxZ = site.Bounds.MaxZ;
            }

            // The look, dressed now and saved with the scene (the importer's flat mesh stays for --no-look).
            baker?.Bake(root, tile.Bounds.MinX, tile.Bounds.MinZ, tile.Bounds.MaxX, tile.Bounds.MaxZ);

            string path = ScenePath(tile.Cell, tile.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(Abs(path)));
            if (!EditorSceneManager.SaveScene(scene, path)) throw new IOException($"cannot save {path}");

            entry = new CityManifest.Tile
            {
                key = tile.Key, cell = tile.Cell, i = tile.I, j = tile.J, context = isContext, scenePath = path,
                sceneName = Path.GetFileNameWithoutExtension(path), worldX = rootX, worldZ = rootZ,
                minX = tile.Bounds.MinX, minZ = tile.Bounds.MinZ, maxX = tile.Bounds.MaxX, maxZ = tile.Bounds.MaxZ,
            };
            return meshes;
        }

        static GameObject Child(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go;
        }

        static Mesh ToMesh(MeshPart part, string name, bool normals)
        {
            var mesh = new Mesh { name = name, indexFormat = part.VertexCount > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            var v = new Vector3[part.VertexCount];
            for (int i = 0; i < v.Length; i++) v[i] = new Vector3(part.Positions[i * 3], part.Positions[i * 3 + 1], part.Positions[i * 3 + 2]);
            mesh.vertices = v;
            if (normals)
            {
                var nn = new Vector3[part.VertexCount];
                for (int i = 0; i < nn.Length; i++) nn[i] = new Vector3(part.Normals[i * 3], part.Normals[i * 3 + 1], part.Normals[i * 3 + 2]);
                mesh.normals = nn;
            }
            mesh.subMeshCount = part.Keys.Count;
            for (int s = 0; s < part.Keys.Count; s++) mesh.SetTriangles(part.Indices[part.Keys[s]], s, false);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>URP Lit materials per key, saved under Generated/Materials and shared by every tile.</summary>
        sealed class Materials
        {
            readonly Dictionary<string, Material> byKey = new Dictionary<string, Material>(StringComparer.Ordinal);
            readonly Shader lit = Shader.Find("Universal Render Pipeline/Lit");

            static readonly Dictionary<string, (string hex, float smooth)> Named = new Dictionary<string, (string, float)>
            {
                [CityMeshBuilder.Road] = ("#3b3e41", 0.18f),
                [CityMeshBuilder.Sidewalk] = ("#b7b1a2", 0.12f),   // the browser city's CONCRETE
                [CityMeshBuilder.Kerb] = ("#a29d90", 0.12f),
                [CityMeshBuilder.Median] = ("#9a958a", 0.12f),
                [CityMeshBuilder.Ground] = ("#6f705f", 0.05f),
            };

            public Material Get(string key)
            {
                if (byKey.TryGetValue(key, out var m) && m != null) return m;
                // A scene switch may have unloaded it: reload the saved asset.
                var saved = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialsDir}/{key.Replace(':', '_')}.mat");
                if (saved != null) { byKey[key] = saved; return saved; }
                string hex; float smooth = 0.25f;
                if (Named.TryGetValue(key, out var named)) { hex = named.hex; smooth = named.smooth; }
                else if (key.StartsWith("c:", StringComparison.Ordinal)) hex = "#" + key.Substring(2);
                else hex = "#808080";
                ColorUtility.TryParseHtmlString(hex, out var colour);
                m = new Material(lit) { name = key.Replace(':', '_'), enableInstancing = true };
                m.SetColor("_BaseColor", colour);
                m.SetFloat("_Smoothness", smooth);
                AssetDatabase.CreateAsset(m, $"{MaterialsDir}/{m.name}.mat");
                byKey[key] = m;
                return m;
            }
        }

        /// <summary>
        /// CityBoot: the bootstrap test scene's light, sky, fog, camera and tier Volume (without its ground and blocks) plus the
        /// city systems: a FloatingOrigin following the camera and a CityStreamer reading the manifest.
        /// </summary>
        static void BuildBootScene(CityManifest manifest)
        {
            var scene = EditorSceneManager.OpenScene(ProjectSetup.ScenePath, OpenSceneMode.Single);
            manifest = AssetDatabase.LoadAssetAtPath<CityManifest>(ManifestPath); // the scene switch may have unloaded it
            Camera camera = null;
            foreach (var go in scene.GetRootGameObjects())
            {
                if (go.name == "Ground" || go.name == "Blocks") UnityEngine.Object.DestroyImmediate(go);
                else if (go.TryGetComponent(out Camera c)) camera = c;
            }
            var city = new GameObject("City");
            SceneManager.MoveGameObjectToScene(city, scene);
            var origin = city.AddComponent<FloatingOrigin>();
            var streamer = city.AddComponent<CityStreamer>();
            streamer.manifest = manifest;
            streamer.origin = origin;
            // The look kit dresses each core tile as it loads (U2); U1's city-* routes and --no-look keep the flat tiles.
            var look = city.AddComponent<OpenCity.Look.CityLook>();
            look.sky = AssetDatabase.LoadAssetAtPath<Material>(OpenCity.EditorTools.Ci.LookSkyPath);
            if (look.sky == null) throw new FileNotFoundException("look sky material missing", OpenCity.EditorTools.Ci.LookSkyPath);
            if (camera != null)
            {
                origin.focus = camera.transform;
                streamer.focus = camera.transform;
                camera.farClipPlane = 4000f;
                // Start above the player spawn, looking along the street.
                camera.transform.position = new Vector3((float)-manifest.spawnX, (float)manifest.spawnY + 1.7f, (float)manifest.spawnZ);
                camera.transform.rotation = Quaternion.Euler(4f, CityPlacement.YawDegrees(manifest.spawnYaw), 0f);
            }
            if (!EditorSceneManager.SaveScene(scene, BootScenePath, true)) throw new IOException($"cannot save {BootScenePath}");
            // Leave an empty scene open, not the edited test scene.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        /// <summary>Generated scenes for a player build: the boot scene, then every tile, by path.</summary>
        public static string[] BuildScenes()
        {
            var manifest = AssetDatabase.LoadAssetAtPath<CityManifest>(ManifestPath);
            if (manifest == null || !File.Exists(Abs(BootScenePath))) return Array.Empty<string>();
            return new[] { BootScenePath }.Concat(manifest.tiles.Select(t => t.scenePath)).ToArray();
        }

        internal static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    }
}
