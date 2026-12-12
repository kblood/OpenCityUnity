using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace OpenCity.EditorTools.TwoWheel
{
    // JsonUtility reads only the geometry used by this editor lane. Bicycle pedal targets
    // are strings in the spec and come from crank geometry.
    [Serializable]
    public sealed class TwoWheelModelSpec
    {
        public string id;
        public Geometry geometry;
        public HardPoints hardPoints;
        public Paint paint;
        public Nodes nodes;
        public string[] materials;
        public TriangleBudget lodTriangles;

        public static TwoWheelModelSpec Load(string id)
        {
            var json = Resources.Load<TextAsset>("TwoWheelData/" + id);
            if (json == null)
                throw new FileNotFoundException("Missing two-wheel specification", id);

            var spec = JsonUtility.FromJson<TwoWheelModelSpec>(json.text);
            if (spec.id != id)
                throw new InvalidDataException($"Requested spec {id}, found {spec.id}");
            if (id == "basalt_roadster")
                spec.hardPoints.pegs = JsonUtility.FromJson<MotorcyclePegs>(json.text).hardPoints;
            return spec;
        }

        public static Vector3 Point(float[] coordinates) => new Vector3(coordinates[0], coordinates[1], coordinates[2]);

        [Serializable]
        public sealed class Geometry
        {
            public float wheelbaseM, wheelRadiusFM, wheelRadiusRM, crankLengthM, pedalSpindleX, trailM;
            public float steeringAxisGroundZ;
            public float[] steeringAxisDir, frontAxle, rearAxle, headTubeTop, headTubeBottom, swingarmPivot, bottomBracket;
        }

        [Serializable]
        public sealed class HardPoints
        {
            public float[] seat, gripL, gripR, footDownL, lampHead, lampTail, kickstandPivot;
            public float[] indicatorFL, indicatorFR, indicatorRL, indicatorRR;
            [NonSerialized] public Pegs pegs;
        }

        [Serializable]
        private sealed class MotorcyclePegs
        {
            public Pegs hardPoints;
        }

        [Serializable]
        public sealed class Pegs
        {
            public float[] footL, footR;
        }

        [Serializable]
        public sealed class Paint
        {
            public string @default, accent;
        }

        [Serializable]
        public sealed class Nodes
        {
            public string[] required;
        }

        [Serializable]
        public sealed class TriangleBudget
        {
            public int lod0, lod1, lod2;
        }
    }

    public static class TwoWheelAssetBuilder
    {
        public const string Folder = "Assets/OpenCity/TwoWheel";
        public const string ModelResources = "TwoWheelModels";
        private const string ModelFolder = Folder + "/Models";
        private const string MaterialFolder = Folder + "/Materials";
        private const string PrefabFolder = Folder + "/Resources/" + ModelResources;
        private const string MicroNormal = Folder + "/Textures/micro-normal.png";
        private const string CopyBack = "test-results/two-wheel-assets";

        // sRGB colour, metallic, perceptual roughness. The Blender studio uses the
        // same finishes; base and accent paint are taken from the bike spec.
        private static readonly Dictionary<string, (string colour, float metallic, float roughness)> Finishes = new()
        {
            ["Paint"] = ("#808080", .27f, .33f),
            ["PaintAccent"] = ("#808080", .18f, .35f),
            ["Chrome"] = ("#ADB6BA", .90f, .22f),
            ["Aluminium"] = ("#A4A9A7", .76f, .35f),
            ["BrushedSteel"] = ("#A2A19B", .80f, .38f),
            ["EngineBlack"] = ("#353639", .56f, .42f),
            ["Rubber"] = ("#252628", 0, .87f),
            ["BlackPlastic"] = ("#292B2D", 0, .54f),
            ["Saddle"] = ("#50342A", 0, .66f),
            ["Seat"] = ("#353032", 0, .69f),
            ["Chain"] = ("#3F4041", .65f, .52f),
            ["Spokes"] = ("#B2B7B6", .78f, .29f),
            ["Glass"] = ("#A8B9BD", .68f, .15f),
            ["Lens"] = ("#A5B6B4", .28f, .23f),
            ["Lamp_Head"] = ("#EBE1C5", .17f, .24f),
            ["Lamp_Tail"] = ("#A72128", .14f, .26f),
            ["Lamp_Indicator"] = ("#DC8524", .13f, .30f),
            ["Reflector"] = ("#C78B31", .22f, .39f),
            ["Gauge"] = ("#202729", .08f, .31f),
            ["Exhaust"] = ("#84827B", .82f, .33f)
        };

        public static void Build()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                throw new InvalidOperationException("URP Lit is unavailable.");

            var microNormal = ImportMicroNormal();
            EnsureFolder(MaterialFolder);
            EnsureFolder(PrefabFolder);
            foreach (var id in new[] { "tallow_city", "basalt_roadster" })
            {
                var spec = TwoWheelModelSpec.Load(id);
                var importer = AssetImporter.GetAtPath($"{ModelFolder}/{id}.fbx") as ModelImporter;
                if (importer == null)
                    throw new FileNotFoundException($"Missing model for {id}", $"{ModelFolder}/{id}.fbx");

                ConfigureModel(importer);
                var materialPath = $"{MaterialFolder}/{id}";
                EnsureFolder(materialPath);
                foreach (var slot in spec.materials)
                {
                    var material = BuildMaterial(spec, shader, slot, materialPath, microNormal);
                    importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), slot), material);
                }
                AssetDatabase.SaveAssets();
                importer.SaveAndReimport();
                BuildPrefab(spec, importer.assetPath);
            }

            AssetDatabase.SaveAssets();
            foreach (var source in Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories)
                         .Append(Folder + ".meta"))
            {
                var relative = source == Folder + ".meta"
                    ? "TwoWheel.meta"
                    : Path.GetRelativePath(Folder, source);
                var target = Path.Combine(CopyBack, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(source, target, overwrite: true);
            }
        }

        private static void ConfigureModel(ModelImporter importer)
        {
            importer.globalScale = 1;
            importer.useFileScale = true;
            importer.bakeAxisConversion = false;
            importer.preserveHierarchy = true;
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importVisibility = false;
            importer.importBlendShapes = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        }

        private static Texture2D ImportMicroNormal()
        {
            if (AssetImporter.GetAtPath(MicroNormal) is not TextureImporter importer)
                throw new FileNotFoundException("Missing two-wheel surface normal map", MicroNormal);
            importer.textureType = TextureImporterType.NormalMap;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(MicroNormal);
        }

        private static Material BuildMaterial(TwoWheelModelSpec spec, Shader shader, string slot, string folder,
            Texture2D microNormal)
        {
            var path = $"{folder}/{slot}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = slot };
                AssetDatabase.CreateAsset(material, path);
            }

            var (colour, metallic, roughness) = Finishes[slot];
            if (slot == "Paint")
                colour = spec.paint.@default;
            if (slot == "PaintAccent")
                colour = spec.paint.accent;
            if (!ColorUtility.TryParseHtmlString(colour, out var baseColour))
                throw new InvalidDataException($"Invalid colour for {spec.id}/{slot}: {colour}");

            material.name = slot;
            material.shader = shader;
            material.SetColor("_BaseColor", baseColour);
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", 1f - roughness);
            material.SetColor("_EmissionColor", Color.black);
            if (slot.StartsWith("Lamp_", StringComparison.Ordinal))
            {
                // URP derives the keyword from AnyEmissive during material import.
                // RealtimeEmissive preserves the variant even with a black rest colour.
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                material.DisableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }
            if (slot is "Rubber" or "Saddle" or "Seat")
            {
                material.SetTexture("_BumpMap", microNormal);
                material.SetFloat("_BumpScale", slot == "Rubber" ? .40f : .56f);
                material.EnableKeyword("_NORMALMAP");
            }
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void BuildPrefab(TwoWheelModelSpec spec, string modelPath)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null)
                throw new InvalidDataException($"Cannot load {modelPath}");
            var root = (GameObject)PrefabUtility.InstantiatePrefab(model);
            try
            {
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                root.name = spec.id;

                var imported = root.GetComponentsInChildren<LODGroup>(true);

                var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
                var levels = new Renderer[3][];
                var triangles = new int[3];
                for (int i = 0; i < levels.Length; ++i)
                {
                    var suffix = $"_LOD{i}";
                    levels[i] = renderers.Where(renderer => renderer.name.EndsWith(suffix, StringComparison.Ordinal))
                        .OrderBy(renderer => renderer.name, StringComparer.Ordinal).Cast<Renderer>().ToArray();
                    if (levels[i].Length == 0)
                        throw new InvalidDataException($"{spec.id} is missing {suffix} meshes");
                    triangles[i] = levels[i].Sum(renderer => CountTriangles(renderer.GetComponent<MeshFilter>().sharedMesh));
                }
                if (levels.Sum(level => level.Length) != renderers.Length)
                    throw new InvalidDataException($"{spec.id} has a renderer without an LOD suffix");

                var groupOnRoot = imported.Length == 1 && imported[0].transform == root.transform
                    && ContainsLevels(imported[0], levels) ? imported[0] : null;
                if (groupOnRoot == null)
                {
                    Debug.Log($"[two-wheel] {spec.id} importer groups: {imported.Length}. Authoring one full-model group.");
                    foreach (var group in imported)
                        UnityEngine.Object.DestroyImmediate(group);
                    groupOnRoot = root.AddComponent<LODGroup>();
                }
                else
                {
                    Debug.Log($"[two-wheel] {spec.id} importer grouped every renderer in one LODGroup.");
                }
                groupOnRoot.fadeMode = LODFadeMode.CrossFade;
                groupOnRoot.animateCrossFading = true;
                groupOnRoot.SetLODs(new[] { new LOD(.16f, levels[0]), new LOD(.060f, levels[1]), new LOD(.008f, levels[2]) });
                groupOnRoot.RecalculateBounds();

                PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabFolder}/{spec.id}.prefab", out bool success);
                if (!success)
                    throw new IOException($"Could not save {spec.id} prefab");
                Debug.Log($"[two-wheel] {spec.id} triangles LOD0/1/2: {string.Join(", ", triangles)}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static bool ContainsLevels(LODGroup group, Renderer[][] expected)
        {
            var importedLevels = group.GetLODs();
            if (importedLevels.Length != expected.Length)
                return false;
            for (int i = 0; i < importedLevels.Length; ++i)
            {
                var actual = importedLevels[i].renderers;
                if (actual.Length != expected[i].Length || !new HashSet<Renderer>(actual).SetEquals(expected[i]))
                    return false;
            }
            return true;
        }

        public static int CountTriangles(Mesh mesh)
        {
            var total = 0;
            for (int i = 0; i < mesh.subMeshCount; ++i)
                total += (int)mesh.GetIndexCount(i) / 3;
            return total;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, Path.GetFileName(path))))
                throw new IOException($"Cannot create {path}");
        }
    }
}
