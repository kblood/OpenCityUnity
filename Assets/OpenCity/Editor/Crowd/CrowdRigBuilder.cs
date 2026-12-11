using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenCity.Crowd;
using OpenCity.Player;
using UnityEditor;
using UnityEngine;

namespace OpenCity.EditorTools.Crowd
{
    /// <summary>
    /// Builds the crowd body's meshes for a player build (U7b): a copy of every skinned mesh of the player prefab with Unity's
    /// Mesh LODs (MeshLodUtility, the meshoptimizer-based simplifier, as the browser's rig-lod.js uses meshoptimizer), kept
    /// readable, in Generated/Resources/Crowd/. Crowd rigs draw them (a rig farther off draws a coarser level), and the far
    /// figures (CrowdFar) take a coarse level's triangles for their baked poses. Rebuilt when the player's meshes change.
    /// </summary>
    public static class CrowdRigBuilder
    {
        public const string Dir = CityImport.CityImporter.ResourcesDir + "/" + CrowdRigs.MeshFolder;
        const string StampPath = Dir + "/crowd-meshes.txt";
        const int Version = 1;
        const int MaxLods = 8;

        public static string Ensure()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Characters.PlayerAssetBuilder.PrefabPath);
            if (prefab == null) return $"crowd meshes: no player prefab at {Characters.PlayerAssetBuilder.PrefabPath}";
            var meshes = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(r => r.sharedMesh).Where(m => m != null).Distinct().ToList();
            string stamp = $"v{Version}\n" + string.Join("\n", meshes.Select(m => $"{m.name} {AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(m))}"));
            if (File.Exists(StampPath) && File.ReadAllText(StampPath) == stamp && meshes.All(m => File.Exists(MeshPath(m.name))))
                return $"crowd meshes up to date ({meshes.Count})";
            Directory.CreateDirectory(Dir);
            var lines = new List<string>();
            foreach (var source in meshes)
            {
                var copy = Object.Instantiate(source);
                copy.name = source.name;
                MeshLodUtility.GenerateMeshLods(copy, 0, MaxLods);
                var tris = new List<string>();
                for (int level = 0; level < Mathf.Max(1, copy.lodCount); level++)
                {
                    long n = 0;
                    for (int s = 0; s < copy.subMeshCount; s++) n += copy.lodCount > 0 ? copy.GetLod(s, level).indexCount / 3 : copy.GetSubMesh(s).indexCount / 3;
                    tris.Add(n.ToString());
                }
                string path = MeshPath(source.name);
                if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(copy, path);
                lines.Add($"{source.name}: {copy.vertexCount} vertices, lods {copy.lodCount} ({string.Join("/", tris)} triangles), readable {copy.isReadable}");
            }
            File.WriteAllText(StampPath, stamp);
            AssetDatabase.ImportAsset(StampPath);
            AssetDatabase.SaveAssets();
            string summary = $"crowd meshes built: {string.Join("; ", lines)}";
            Debug.Log("[crowd] " + summary);
            return summary;
        }

        static string MeshPath(string name) => $"{Dir}/{name}.asset";
    }
}
