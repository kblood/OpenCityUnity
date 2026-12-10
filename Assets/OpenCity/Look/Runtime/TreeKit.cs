using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Look
{
    /// <summary>
    /// The street trees: the browser's own tree models (EZ-Tree oak and conifer, limbed up for a street the way the browser's
    /// pruneTree does; tools/look/build_trees.py packs them into Resources/OpenCityLook/Trees), placed per stub tree with its
    /// size, yaw and leaf tint (street-trees.js). LOD0 carries every leaf card and is drawn inside the tier's near distance
    /// (the browser's real-mesh distance), LOD1 a third of the cards grown to keep the crown's cover, out to the tier's tree
    /// distance (the browser's impostor range). Shadows on MEDIUM and HIGH only, as in the browser.
    /// </summary>
    public static class TreeKit
    {
        public const string Dir = "OpenCityLook/Trees/";
        public static readonly string[] Species = { "oak", "conifer" };
        /// <summary>Model heights in model metres (street-trees.js TREE_MODELS): a tree of scale s is s * 4.5 m tall.</summary>
        public static readonly float[] ModelHeight = { 15.87f, 15.89f };

        /// <summary>Per tier (MINIMAL, LOW, MEDIUM, HIGH): LOD0 distance (the browser's near), cull distance, shadows.</summary>
        public static readonly (float near, float far, bool shadows)[] Tiers =
        {
            (14f, 66f, false), (28f, 98f, false), (44f, 145f, true), (64f, 400f, true),
        };

        public const float VerticalFov = 59f;

        public sealed class Part
        {
            public int Lod, Slice;
            public bool Leaf;
            public Mesh Mesh;
        }

        public sealed class Model
        {
            public string Name;
            public readonly List<Part> Parts = new List<Part>();
            public float Height;
        }

        /// <summary>The built trees, kept so a tier change can retune LODs and shadows.</summary>
        public sealed class Forest
        {
            public readonly List<LODGroup> Groups = new List<LODGroup>();
            public readonly List<float> Sizes = new List<float>();
            public readonly List<Renderer> Renderers = new List<Renderer>();
            public int Tier = -1;
            // The two species' models (Begin), shared with every forest.
            internal Model[] Models;

            /// <summary>LOD distances and shadows for a tier (index in QualityTiers.Names order).</summary>
            public void SetTier(int tier, float fov = VerticalFov)
            {
                tier = Mathf.Clamp(tier, 0, Tiers.Length - 1);
                if (tier == Tier) return;
                Tier = tier;
                var t = Tiers[tier];
                float k = 0.5f / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * QualitySettings.lodBias;
                for (int i = 0; i < Groups.Count; i++)
                {
                    var g = Groups[i];
                    var lods = g.GetLODs();
                    if (lods.Length < 2) continue;
                    // A LODGroup switches on screen-relative height: world size / (2 d tan(fov / 2)), times the LOD bias.
                    float size = Sizes[i];
                    lods[0].screenRelativeTransitionHeight = Mathf.Clamp01(size * k / t.near);
                    lods[1].screenRelativeTransitionHeight = Mathf.Min(lods[0].screenRelativeTransitionHeight * 0.999f, size * k / t.far);
                    g.SetLODs(lods);
                }
                var mode = t.shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                foreach (var r in Renderers) if (r != null) r.shadowCastingMode = mode;
            }
        }

        // Parsed once per player run: a city builds its trees tile by tile, and every tile shares the two models' meshes.
        static readonly Model[] loaded = new Model[Species.Length];

        /// <summary>Forgets the parsed models (the next <see cref="Load"/> parses again: the importer's bake, with readable meshes).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ClearCache() => Array.Clear(loaded, 0, loaded.Length);

        /// <summary>Loads a species model from Resources (once); null (and <paramref name="problem"/>) when it is missing or damaged.</summary>
        public static Model Load(int species, out string problem)
        {
            problem = null;
            if (loaded[species] != null) return loaded[species];
            var asset = Resources.Load<TextAsset>(Dir + Species[species]);
            if (asset == null) { problem = $"tree model {Species[species]} missing from Resources ({Dir})"; return null; }
            try
            {
                var model = Parse(asset.bytes, Species[species]);
                model.Height = ModelHeight[species];
                return loaded[species] = model;
            }
            catch (Exception e)
            {
                problem = $"tree model {Species[species]}: {e.Message}";
                return null;
            }
        }

        /// <summary>
        /// Reads an OCTR model (tools/look/build_trees.py) into meshes in the Unity frame: x mirrored, triangles turned round,
        /// uv0 = (u, 1 - v, array slice, 0), the vertex colour's red channel the leaf's crown occlusion.
        /// </summary>
        public static Model Parse(byte[] bytes, string name)
        {
            using var reader = new BinaryReader(new MemoryStream(bytes), Encoding.ASCII);
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "OCTR") throw new InvalidDataException("not an OCTR model");
            uint version = reader.ReadUInt32();
            if (version != 1) throw new InvalidDataException($"OCTR version {version}, expected 1");
            int partCount = (int)reader.ReadUInt32();
            var model = new Model { Name = name };
            for (int p = 0; p < partCount; p++)
            {
                int lod = reader.ReadByte();
                bool leaf = reader.ReadByte() != 0;
                int slice = reader.ReadUInt16();
                int n = (int)reader.ReadUInt32(), m = (int)reader.ReadUInt32();
                for (int i = 0; i < 6; i++) reader.ReadSingle(); // bounds: recomputed from the mirrored positions
                var pos = new Vector3[n];
                var nrm = new Vector3[n];
                var uv = new Vector4[n];
                var col = new Color[n];
                for (int i = 0; i < n; i++) pos[i] = new Vector3(-reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                for (int i = 0; i < n; i++) nrm[i] = new Vector3(-reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                for (int i = 0; i < n; i++) uv[i] = new Vector4(reader.ReadSingle(), 1f - reader.ReadSingle(), slice, 0f);
                for (int i = 0; i < n; i++) { float o = reader.ReadSingle(); col[i] = new Color(o, o, o, 1f); }
                var tris = new int[m];
                for (int i = 0; i + 2 < m; i += 3)
                {
                    int a = (int)reader.ReadUInt32(), b = (int)reader.ReadUInt32(), c = (int)reader.ReadUInt32();
                    if (a >= n || b >= n || c >= n) throw new InvalidDataException($"part {p}: index out of range");
                    tris[i] = a; tris[i + 1] = c; tris[i + 2] = b;
                }
                var mesh = new Mesh { name = $"{name} {(leaf ? "leaves" : "bark")} LOD{lod}" };
                mesh.indexFormat = n > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.SetVertices(pos);
                mesh.SetNormals(nrm);
                mesh.SetUVs(0, uv);
                mesh.SetColors(col);
                mesh.SetTriangles(tris, 0, true);
                mesh.RecalculateTangents();
                if (!KitMesh.KeepReadable) mesh.UploadMeshData(true);
                model.Parts.Add(new Part { Lod = lod, Leaf = leaf, Slice = slice, Mesh = mesh });
            }
            if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("trailing bytes after the last part");
            return model;
        }

        /// <summary>
        /// Places every kit tree of the stub (trees.kit = 1) under <paramref name="parent"/>. Returns null when the models are
        /// missing; the caller then draws every tree with the simple fallback.
        /// </summary>
        public static Forest Build(LookStub stub, KitMaterials mats, Transform parent, KitReport report, out string problem)
        {
            var forest = Begin(stub, out problem);
            if (forest == null) return null;
            foreach (var _ in Plant(forest, stub, mats, parent, report)) { }
            return forest;
        }

        /// <summary>Trees placed in one dressing step (a city tile dresses over frames).</summary>
        public const int StepTrees = 16;

        /// <summary>
        /// The models loaded and the stub checked for a forest that <see cref="Plant"/> then fills; null (and
        /// <paramref name="problem"/>) when the models are missing or the stub's trees carry no kit fields.
        /// </summary>
        public static Forest Begin(LookStub stub, out string problem)
        {
            problem = null;
            var models = new Model[Species.Length];
            for (int s = 0; s < Species.Length; s++)
            {
                models[s] = Load(s, out problem);
                if (models[s] == null) return null;
            }
            var fields = stub.fields.trees;
            if (fields == null || System.Array.IndexOf(fields, "kit") < 0 || System.Array.IndexOf(fields, "tint") < 0)
            {
                problem = "look stub trees carry no kit/tint fields (regenerate it)";
                return null;
            }
            return new Forest { Models = models };
        }

        /// <summary>
        /// Places the stub's kit trees into <paramref name="forest"/> (from <see cref="Begin"/>) under
        /// <paramref name="parent"/>, yielding after every <see cref="StepTrees"/> trees.
        /// </summary>
        public static IEnumerable<string> Plant(Forest forest, LookStub stub, KitMaterials mats, Transform parent, KitReport report)
        {
            var models = forest.Models;
            var trees = new Rows(stub.trees, stub.fields.trees);
            int tx = trees.Field("x"), tz = trees.Field("z"), ts = trees.Field("scale"), tyaw = trees.Field("yaw"), tsp = trees.Field("species");
            int twide = trees.Field("wide"), ttint = trees.Field("tint"), tkit = trees.Field("kit");

            var root = new GameObject("street trees").transform;
            root.SetParent(parent, false);
            var leafMats = new Dictionary<int, Material>();
            Material Leaves(int tint)
            {
                if (leafMats.TryGetValue(tint, out var mat)) return mat;
                mat = new Material(mats.TreeLeaves) { name = $"TreeLeaves #{tint:x6}" };
                mat.SetColor("_Tint", BuildingKit.Linear(tint));
                leafMats[tint] = mat;
                return mat;
            }

            int planted = 0;
            for (int i = 0; i < trees.Count; i++)
            {
                if (trees[i, tkit] < 0.5f) continue;
                if (planted > 0 && planted % StepTrees == 0) yield return "trees";
                planted++;
                int species = trees[i, tsp] > 0.5f ? 1 : 0;
                var model = models[species];
                float scale = trees[i, ts] * 4.5f / model.Height, wide = scale * trees[i, twide];
                var go = new GameObject("tree");
                var t = go.transform;
                t.SetParent(root, false);
                t.localPosition = KitMesh.Mirror(new Vector3(trees[i, tx], stub.curb, trees[i, tz]));
                t.localRotation = Quaternion.Euler(0f, -trees[i, tyaw] * Mathf.Rad2Deg, 0f);
                t.localScale = new Vector3(wide, scale, wide);
                var leaves = Leaves((int)trees[i, ttint]);
                var lod0 = new List<Renderer>();
                var lod1 = new List<Renderer>();
                Renderer bark0 = null;
                foreach (var part in model.Parts)
                {
                    // LOD1 keeps the full bark: the LOD0 bark renderer serves both levels.
                    if (!part.Leaf && part.Lod == 1 && bark0 != null) { lod1.Add(bark0); continue; }
                    var r = AddPart(t, part, part.Leaf ? leaves : mats.TreeBark);
                    if (!part.Leaf && part.Lod == 0) bark0 = r;
                    forest.Renderers.Add(r);
                    report.Renderers++;
                    report.Add("trees", part.Mesh.vertexCount);
                    (part.Lod == 0 ? lod0 : lod1).Add(r);
                }
                var group = go.AddComponent<LODGroup>();
                group.fadeMode = LODFadeMode.None;
                group.localReferencePoint = new Vector3(0f, model.Height * 0.6f, 0f);
                group.size = model.Height;
                group.SetLODs(new[] { new LOD(0.1f, lod0.ToArray()), new LOD(0.01f, lod1.ToArray()) });
                forest.Groups.Add(group);
                forest.Sizes.Add(model.Height * Mathf.Max(scale, wide));
            }
            yield return "trees";
        }

        static Renderer AddPart(Transform parent, Part part, Material material)
        {
            var go = new GameObject(part.Mesh.name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = part.Mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.On;
            r.receiveShadows = true;
            r.lightProbeUsage = LightProbeUsage.BlendProbes;
            r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            go.isStatic = true;
            return r;
        }
    }
}
