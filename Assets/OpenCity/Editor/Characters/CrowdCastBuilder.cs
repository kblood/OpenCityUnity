using System;
using System.IO;
using System.Linq;
using System.Text;
using OpenCity.Crowd;
using OpenCity.Player;
using UnityEditor;
using UnityEngine;

namespace OpenCity.EditorTools.Characters
{
    /// <summary>
    /// Builds the crowd's cast rigs (lane U7b) from the browser build's eight ambient pedestrian rigs (OpenCity PEDESTRIAN_CAST,
    /// exported by tools/character/export-player.mjs --casts, made mesh-only FBX files by build_player.py --mesh-only and given
    /// their textures by extract-textures.mjs --casts), all deterministic:
    ///  - Materials/Cast&lt;n&gt;/*.mat: URP Lit from Cast&lt;n&gt;-materials.json, remapped onto Cast&lt;n&gt;.fbx by name;
    ///  - Resources/CrowdCast&lt;n&gt;.prefab: the model with an Animator playing the player's controller (the player's clips
    ///    retarget through each cast's own Humanoid avatar) and FootIK.
    /// Run by Ci.BuildCrowdCasts, which copies Assets/OpenCity/Characters/Crowd/ (with .meta files) to
    /// test-results/crowd-assets/ so a lane can commit what the editor made.
    /// </summary>
    public static class CrowdCastBuilder
    {
        public const string Folder = PlayerImport.CrowdFolder;
        public const string ResourcesFolder = Folder + "/Resources";

        /// <summary>
        /// For the build (Ci.BuildWindows, before CrowdRigBuilder): builds the cast rigs when a Cast&lt;n&gt;.fbx has no prefab yet,
        /// and exports them so the lane can commit what the build used.
        /// </summary>
        public static string Ensure()
        {
            if (!Directory.Exists(Folder)) return "crowd casts: none (no " + Folder + ")";
            var missing = Directory.GetFiles(Folder, "Cast*.fbx").Select(Path.GetFileNameWithoutExtension)
                .Where(n => !n.Contains("@") && !File.Exists($"{ResourcesFolder}/{CrowdRigs.CastResource(int.Parse(n.Substring("Cast".Length)))}.prefab"))
                .ToList();
            if (missing.Count == 0) return "crowd casts up to date";
            return $"crowd casts built (missing {string.Join(", ", missing)}):\n" + Build(export: true);
        }

        public static string Build(bool export)
        {
            var log = new StringBuilder();
            var fbxs = Directory.GetFiles(Folder, "Cast*.fbx").Select(p => p.Replace('\\', '/'))
                .Where(p => !Path.GetFileName(p).Contains("@")).OrderBy(p => p, StringComparer.Ordinal).ToList();
            if (fbxs.Count == 0) throw new Exception($"no Cast<n>.fbx in {Folder}");
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(PlayerAssetBuilder.ControllerPath)
                ?? throw new Exception($"no player controller at {PlayerAssetBuilder.ControllerPath}");
            Directory.CreateDirectory(ResourcesFolder);
            foreach (var fbx in fbxs)
            {
                AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceUpdate);
                string name = Path.GetFileNameWithoutExtension(fbx);
                int index = int.Parse(name.Substring("Cast".Length));
                PlayerAssetBuilder.BuildMaterials($"{Folder}/{name}-materials.json", fbx, $"{Folder}/Materials/{name}", $"{Folder}/Textures", log);
                var avatar = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Avatar>().FirstOrDefault();
                var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
                int bones = importer.humanDescription.human?.Length ?? 0;
                if (avatar == null || !avatar.isValid || !avatar.isHuman) throw new Exception($"{fbx}: no valid humanoid avatar");
                var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
                var root = new GameObject(name);
                try
                {
                    var model = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset);
                    model.name = "Model";
                    model.transform.SetParent(root.transform, false);
                    var anim = model.GetComponent<Animator>() ?? model.AddComponent<Animator>();
                    anim.runtimeAnimatorController = controller;
                    anim.avatar = avatar;
                    anim.applyRootMotion = false;
                    anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    anim.updateMode = AnimatorUpdateMode.Normal;
                    model.AddComponent<FootIK>();
                    string path = $"{ResourcesFolder}/{CrowdRigs.CastResource(index)}.prefab";
                    PrefabUtility.SaveAsPrefabAsset(root, path, out bool ok);
                    if (!ok) throw new Exception($"could not save {path}");
                    int tris = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).Sum(r => r.sharedMesh != null ? r.sharedMesh.triangles.Length / 3 : 0);
                    log.AppendLine($"{name}: avatar valid, {bones} human bones, human scale {HumanScale(model, anim):0.000}, {tris} triangles, prefab {path}");
                }
                finally { UnityEngine.Object.DestroyImmediate(root); }
            }
            AssetDatabase.SaveAssets();
            if (export) Export(log);
            return log.ToString();
        }

        /// <summary>The cast's hips height over the player's (the stride the player's clips make on this body).</summary>
        static float HumanScale(GameObject model, Animator anim)
        {
            anim.Rebind();
            return anim.humanScale;
        }

        static void Export(StringBuilder log)
        {
            string dest = Path.GetFullPath("test-results/crowd-assets");
            if (Directory.Exists(dest)) Directory.Delete(dest, true);
            string src = Path.GetFullPath(Folder);
            int n = 0;
            foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                string rel = Folder + file.Substring(src.Length).Replace('\\', '/');
                string to = Path.Combine(dest, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(file, to, true);
                n++;
            }
            if (File.Exists(Folder + ".meta"))
            {
                Directory.CreateDirectory(Path.Combine(dest, Path.GetDirectoryName(Folder)));
                File.Copy(Folder + ".meta", Path.Combine(dest, Folder + ".meta"), true);
            }
            File.WriteAllText(Path.Combine(dest, "build-log.txt"), log.ToString());
            log.AppendLine($"exported {n} files to {dest}");
        }
    }
}
