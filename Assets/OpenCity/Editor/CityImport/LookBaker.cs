using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OpenCity.City;
using OpenCity.Look;
using UnityEditor;
using UnityEngine;

namespace OpenCity.EditorTools.CityImport
{
    /// <summary>
    /// The import's look pass: dresses each tile scene with the look kit (<see cref="TileDress.Bake"/>, the same steps
    /// CityLook runs at runtime) before the scene is saved, so the tiles stream in dressed and nothing is built on the main
    /// thread. Each tile's meshes go into Generated/Look/tile_KEY.asset; the shared tree meshes and the leaf materials (one per
    /// tint) into Generated/Look/shared.asset. Meshes are saved unreadable (the player keeps only the GPU copy, as the
    /// runtime dressing does). The look objects keep no batching-static flag: the floating origin moves the tile roots.
    /// </summary>
    public sealed class LookBaker : IDisposable
    {
        public const string LookDir = CityImporter.GeneratedDir + "/Look";
        public const string SharedPath = LookDir + "/shared.asset";

        /// <summary>What the look depends on: a change to any of these re-imports the city (the import stamp carries the hash).</summary>
        public static readonly string[] Inputs =
        {
            "Assets/OpenCity/Look/Runtime", "Assets/OpenCity/Look/Resources/OpenCityLook/Stub", "Assets/OpenCity/Look/Resources/OpenCityLook/Trees",
        };

        readonly TileDress.Kit kit;
        readonly Dictionary<string, Material> leaves = new Dictionary<string, Material>(StringComparer.Ordinal);
        readonly bool keepReadable;
        public int Tiles, Meshes, Vertices, Sites;

        public LookBaker()
        {
            kit = TileDress.Kit.Load(out string problem);
            if (kit == null) throw new InvalidOperationException("look bake: " + problem);
            Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Application.dataPath), LookDir));
            keepReadable = KitMesh.KeepReadable;
            KitMesh.KeepReadable = true;
            // The tree models parse again with readable meshes, which go into the shared asset first: every tile uses them.
            TreeKit.ClearCache();
            var shared = new List<UnityEngine.Object>();
            for (int s = 0; s < TreeKit.Species.Length; s++)
            {
                var model = TreeKit.Load(s, out string treeProblem) ?? throw new InvalidOperationException("look bake: " + treeProblem);
                shared.AddRange(model.Parts.Select(p => (UnityEngine.Object)p.Mesh));
            }
            Save(shared, SharedPath);
        }

        public void Dispose()
        {
            KitMesh.KeepReadable = keepReadable;
            // The cached models are the shared asset's meshes now; the next runtime use parses its own.
            TreeKit.ClearCache();
        }

        /// <summary>Dresses the tile under <paramref name="root"/> (its rectangle in the browser frame) and saves its meshes.</summary>
        public void Bake(TileRoot root, double minX, double minZ, double maxX, double maxZ)
        {
            var tag = TileDress.Bake(kit, root, (float)minX, (float)minZ, (float)maxX, (float)maxZ, out string problem);
            if (tag == null) throw new InvalidOperationException("look bake: " + problem);

            var parts = new List<GameObject>();
            if (tag.holder != null) parts.Add(tag.holder);
            parts.AddRange(tag.looks.Where(l => l != null));
            var meshes = new List<UnityEngine.Object>();
            var seen = new HashSet<Mesh>();
            foreach (var part in parts)
            {
                foreach (var t in part.GetComponentsInChildren<Transform>(true))
                {
                    var go = t.gameObject;
                    GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(go) & ~StaticEditorFlags.BatchingStatic);
                }
                foreach (var mf in part.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = mf.sharedMesh;
                    if (mesh == null || EditorUtility.IsPersistent(mesh) || !seen.Add(mesh)) continue;
                    meshes.Add(mesh);
                    Vertices += mesh.vertexCount;
                }
                // Leaf materials (a tree tint each, made per tile at runtime): one per tint for the whole city.
                foreach (var r in part.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    bool changed = false;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        var m = mats[i];
                        if (m == null || EditorUtility.IsPersistent(m)) continue;
                        if (!leaves.TryGetValue(m.name, out var kept))
                        {
                            AssetDatabase.AddObjectToAsset(m, SharedPath);
                            leaves[m.name] = kept = m;
                        }
                        if (kept != m) { mats[i] = kept; changed = true; }
                    }
                    if (changed) r.sharedMaterials = mats;
                }
            }
            if (meshes.Count > 0) Save(meshes, $"{LookDir}/tile_{root.key}.asset");
            // Written now: the next tile's scene switch may unload what is not saved.
            AssetDatabase.SaveAssetIfDirty(AssetDatabase.GUIDFromAssetPath(SharedPath));
            Meshes += meshes.Count;
            Sites += tag.looks.Length;
            Tiles++;
        }

        /// <summary>Saves the objects as one asset (the first the main object), meshes marked unreadable for the player.</summary>
        static void Save(List<UnityEngine.Object> objects, string path)
        {
            if (objects.Count == 0) return;
            AssetDatabase.CreateAsset(objects[0], path);
            for (int i = 1; i < objects.Count; i++) AssetDatabase.AddObjectToAsset(objects[i], path);
            foreach (var mesh in objects.OfType<Mesh>())
            {
                var so = new SerializedObject(mesh);
                var readable = so.FindProperty("m_IsReadable");
                if (readable != null) { readable.boolValue = false; so.ApplyModifiedPropertiesWithoutUndo(); }
            }
            AssetDatabase.SaveAssetIfDirty(objects[0]);
        }

        /// <summary>A hash of every file under <see cref="Inputs"/> (paths and contents, .meta files left out).</summary>
        public static string InputsHash(string projectRoot)
        {
            using var sha = SHA256.Create();
            var files = Inputs.SelectMany(dir =>
                    Directory.Exists(Path.Combine(projectRoot, dir)) ? Directory.GetFiles(Path.Combine(projectRoot, dir), "*", SearchOption.AllDirectories) : Array.Empty<string>())
                .Where(f => !f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                .Select(f => Path.GetRelativePath(projectRoot, f).Replace('\\', '/'))
                .OrderBy(f => f, StringComparer.Ordinal);
            foreach (string rel in files)
            {
                var name = System.Text.Encoding.UTF8.GetBytes(rel + "\n");
                sha.TransformBlock(name, 0, name.Length, null, 0);
                // Line endings do not change the look (a checkout may hold either).
                var bytes = File.ReadAllBytes(Path.Combine(projectRoot, rel));
                if (rel.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) bytes = bytes.Where(b => b != (byte)'\r').ToArray();
                sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant().Substring(0, 16);
        }
    }
}
