using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenCity.Crowd;
using UnityEditor;
using UnityEngine;

namespace OpenCity.EditorTools.Crowd
{
    /// <summary>
    /// Builds the crowd bodies' meshes for a player build (U7b): a copy of every skinned mesh of the stand-in (the player prefab)
    /// and of every cast prefab (Characters/Crowd/Resources/CrowdCast&lt;n&gt;, CrowdCastBuilder) with Unity's Mesh LODs
    /// (MeshLodUtility, the meshoptimizer-based simplifier, as the browser's rig-lod.js uses meshoptimizer), kept readable, in
    /// Generated/Resources/Crowd/&lt;body&gt;_&lt;mesh&gt;. Crowd rigs draw them (a mid rig draws a coarser level), and the far
    /// figures (CrowdFar) take a coarse level's triangles for their baked poses. Rebuilt when a body's meshes change.
    /// </summary>
    public static class CrowdRigBuilder
    {
        public const string Dir = CityImport.CityImporter.ResourcesDir + "/" + CrowdRigs.MeshFolder;
        const string StampPath = Dir + "/crowd-meshes.txt";
        const int Version = 3;
        const int MaxLods = 8;

        public static string Ensure()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Characters.PlayerAssetBuilder.PrefabPath);
            if (prefab == null) return $"crowd meshes: no player prefab at {Characters.PlayerAssetBuilder.PrefabPath}";
            var bodies = new List<(string name, GameObject prefab)> { (CrowdRigs.StandInName, prefab) };
            for (int i = 0; i < CrowdRigs.Casts; i++)
            {
                var cast = AssetDatabase.LoadAssetAtPath<GameObject>($"{Characters.CrowdCastBuilder.ResourcesFolder}/{CrowdRigs.CastResource(i)}.prefab");
                if (cast != null) bodies.Add((CrowdRigs.CastResource(i), cast));
            }
            var meshes = bodies.SelectMany(b => b.prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(r => r.sharedMesh)
                .Where(m => m != null).Distinct().Select(m => (key: CrowdRigs.MeshResource(b.name, m.name), mesh: m))).ToList();
            string stamp = $"v{Version}\n" + string.Join("\n", meshes.Select(m => $"{m.key} {AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(m.mesh))}"));
            if (File.Exists(StampPath) && File.ReadAllText(StampPath) == stamp && meshes.All(m => File.Exists(MeshPath(m.key))))
                return $"crowd meshes up to date ({meshes.Count} meshes of {bodies.Count} bodies)";
            Directory.CreateDirectory(Dir);
            // Copies an earlier stamp made that no body uses any more.
            var keys = new HashSet<string>(meshes.Select(m => m.key));
            foreach (var old in Directory.GetFiles(Dir, "*.asset"))
                if (!keys.Contains(Path.GetFileNameWithoutExtension(old))) AssetDatabase.DeleteAsset(old.Replace('\\', '/'));
            var lines = new List<string>();
            foreach (var (key, source) in meshes)
            {
                var copy = Object.Instantiate(source);
                copy.name = key;
                MeshLodUtility.GenerateMeshLods(copy, 0, MaxLods);
                var tris = new List<string>();
                for (int level = 0; level < Mathf.Max(1, copy.lodCount); level++)
                {
                    long n = 0;
                    for (int s = 0; s < copy.subMeshCount; s++) n += copy.lodCount > 0 ? copy.GetLod(s, level).indexCount / 3 : copy.GetSubMesh(s).indexCount / 3;
                    tris.Add(n.ToString());
                }
                // A copy of a non-readable import is itself non-readable; the far figures read a coarse level's indices at run
                // time, so the copy keeps its CPU data.
                var so = new SerializedObject(copy);
                so.FindProperty("m_IsReadable").boolValue = true;
                so.ApplyModifiedPropertiesWithoutUndo();
                string path = MeshPath(key);
                if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(copy, path);
                lines.Add($"{key}: {copy.vertexCount} vertices, lods {copy.lodCount} ({string.Join("/", tris)} triangles), readable {copy.isReadable}");
            }
            File.WriteAllText(StampPath, stamp);
            AssetDatabase.ImportAsset(StampPath);
            AssetDatabase.SaveAssets();
            string summary = $"crowd meshes built ({bodies.Count} bodies): {string.Join("; ", lines)}";
            Debug.Log("[crowd] " + summary);
            return summary;
        }

        static string MeshPath(string key) => $"{Dir}/{key}.asset";
    }
}
