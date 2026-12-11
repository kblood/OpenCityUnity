using System.Collections.Generic;
using OpenCity.Player;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Crowd
{
    /// <summary>
    /// The far band: walkers past the rigs drawn as baked poses of the crowd body, GPU-instanced. At start the body is posed by
    /// its own Animator at <see cref="WalkFrames"/> points of one walk cycle (at a crowd walking pace) plus one standing frame,
    /// and each pose is baked (SkinnedMeshRenderer.BakeMesh) into one mesh per part (skin, hair, top, bottom, shoes) on a
    /// coarse Mesh LOD level, about 2k triangles a figure. A walker steps through the frames by the distance walked, as the
    /// browser's far people (far-people.js) step through their impostor frames; the parts are drawn with the look Shader Graph
    /// SG_CrowdFigure, one draw per pose, part and 250 figures, each figure's part colour from the per-draw tint array.
    /// </summary>
    public sealed class CrowdFar
    {
        public const int Parts = 5; // skin, hair, top, bottom, shoes
        public const int Chunk = 250;
        public const float BakeSpeed = 1.35f;
        static readonly int TintId = Shader.PropertyToID("_OC_CrowdTint");
        static readonly int SpeedId = Animator.StringToHash("Speed"), RateId = Animator.StringToHash("LocoRate"), GroundedId = Animator.StringToHash("Grounded");
        static readonly int[] TargetTriangles = { 1000, 160, 360, 260, 160 };
        static readonly float[] Smoothness = { 0.42f, 0.3f, 0.18f, 0.16f, 0.3f };
        static readonly float[] Albedo = { 0.9f, 0.75f, 0.8f, 0.8f, 0.75f };

        public readonly int WalkFrames;
        public int Poses => WalkFrames + 1;
        /// <summary>Metres walked per walk cycle at the bake pace (a far walker's frame advances by distance).</summary>
        public float CycleMetres { get; private set; } = 1.4f;
        public int TrianglesPerFigure { get; private set; }
        public string Report { get; private set; } = "";
        public string Problem { get; private set; }
        public bool Ready => Problem == null;
        public bool CastShadows { get; set; }

        readonly Mesh[,] meshes;
        readonly Material material;
        readonly List<Matrix4x4>[] matrices;
        readonly List<Vector4>[,] tints;
        readonly List<MaterialPropertyBlock> blocks = new List<MaterialPropertyBlock>();
        readonly List<Vector4[]> arrays = new List<Vector4[]>();
        public int Count { get; private set; }
        public int Draws { get; private set; }

        public CrowdFar(CrowdRigs rigs, int walkFrames)
        {
            WalkFrames = Mathf.Max(2, walkFrames);
            meshes = new Mesh[Poses, Parts];
            matrices = new List<Matrix4x4>[Poses];
            tints = new List<Vector4>[Poses, Parts];
            for (int p = 0; p < Poses; p++)
            {
                matrices[p] = new List<Matrix4x4>(256);
                for (int k = 0; k < Parts; k++) tints[p, k] = new List<Vector4>(256);
            }
            material = Resources.Load<Material>("OpenCityLook/Materials/CrowdFigure");
            if (material == null) { Problem = "no OpenCityLook/Materials/CrowdFigure material"; return; }
            if (!material.enableInstancing) material.enableInstancing = true;
            if (rigs == null || !rigs.Ready) { Problem = "no crowd rig to bake"; return; }
            Bake(rigs);
        }

        /// <summary>0 skin, 1 hair, 2 top, 3 bottom, 4 shoes; -1 for parts the far figure leaves out (eyes, brows, mouth).</summary>
        static int PartIndex(SkinnedMeshRenderer smr)
        {
            string n = smr.name.ToLowerInvariant();
            if (n.StartsWith("eye") || n.StartsWith("teeth") || n.StartsWith("tongue")) return -1;
            var m = smr.sharedMaterial;
            switch (CrowdBody.PartOf(m != null ? m.name : ""))
            {
                case "skin": return 0;
                case "hair": return 1;
                case "top": return 2;
                case "bottom": return 3;
                case "shoes": return 4;
            }
            return -1;
        }

        sealed class Source
        {
            public SkinnedMeshRenderer Renderer;
            public int Part, Level;
            public int[] Used;      // source vertex of each figure vertex
            public int[] Triangles; // figure vertex indices
        }

        void Bake(CrowdRigs rigs)
        {
            var body = rigs.Make("Crowd far bake");
            try
            {
                var feet = body.GetComponentInChildren<FootIK>(true);
                if (feet != null) Object.DestroyImmediate(feet);
                var root = body.transform;
                var anim = body.GetComponentInChildren<Animator>(true);
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var sources = new List<Source>();
                foreach (var smr in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    int part = PartIndex(smr);
                    if (part < 0 || smr.sharedMesh == null) continue;
                    var s = Coarse(smr, part);
                    if (s != null) sources.Add(s);
                }
                if (sources.Count == 0) { Problem = "no readable crowd body meshes to bake"; return; }
                var gaits = rigs.Gaits;
                float rate = gaits.Valid ? gaits.Rate(BakeSpeed) : 1f;
                float cycle = (gaits.Valid ? gaits.Duration(BakeSpeed) : 1.1f) / rate;
                CycleMetres = BakeSpeed * cycle;
                anim.SetFloat(SpeedId, BakeSpeed);
                anim.SetFloat(RateId, rate);
                anim.SetBool(GroundedId, true);
                for (int i = 0; i < 90; i++) anim.Update(1f / 30f); // into the walk
                var state = anim.GetCurrentAnimatorStateInfo(0);
                float frac = state.normalizedTime - Mathf.Floor(state.normalizedTime);
                anim.Update((1f - frac) * cycle); // to the start of a cycle
                var baked = new Mesh();
                for (int f = 0; f < WalkFrames; f++)
                {
                    BakePose(f, root, sources, baked);
                    anim.Update(cycle / WalkFrames);
                }
                anim.SetFloat(SpeedId, 0f);
                anim.SetFloat(RateId, 1f);
                for (int i = 0; i < 60; i++) anim.Update(1f / 30f);
                BakePose(WalkFrames, root, sources, baked);
                Object.Destroy(baked);
                int tris = 0;
                foreach (var s in sources) tris += s.Triangles.Length / 3;
                TrianglesPerFigure = tris;
                Report = $"far figures: {Poses} poses ({WalkFrames} walk + standing), {tris} triangles, cycle {CycleMetres:0.00} m; parts " +
                    string.Join(", ", sources.ConvertAll(s => $"{s.Renderer.name} L{s.Level} {s.Triangles.Length / 3}"));
            }
            finally
            {
                // Gone before the frame draws: the bake body is never seen.
                Object.DestroyImmediate(body.gameObject);
            }
        }

        /// <summary>The coarsest Mesh LOD level of the renderer's mesh with at least the part's triangle target, compacted.</summary>
        static Source Coarse(SkinnedMeshRenderer smr, int part)
        {
            var mesh = smr.sharedMesh;
            if (!mesh.isReadable && !Application.isEditor) return null;
            int level = 0, start, count;
            var sub = mesh.GetSubMesh(0);
            if (mesh.lodCount > 1)
            {
                for (int l = mesh.lodCount - 1; l >= 0; l--)
                    if (mesh.GetLod(0, l).indexCount / 3 >= TargetTriangles[part] || l == 0) { level = l; break; }
                var range = mesh.GetLod(0, level);
                start = (int)range.indexStart;
                count = (int)range.indexCount;
            }
            else { start = sub.indexStart; count = sub.indexCount; }
            var indices = new int[count];
            using (var data = Mesh.AcquireReadOnlyMeshData(mesh))
            {
                var md = data[0];
                if (md.indexFormat == IndexFormat.UInt16)
                {
                    var ix = md.GetIndexData<ushort>();
                    if (start + count > ix.Length) return null;
                    for (int i = 0; i < count; i++) indices[i] = ix[start + i] + sub.baseVertex;
                }
                else
                {
                    var ix = md.GetIndexData<uint>();
                    if (start + count > ix.Length) return null;
                    for (int i = 0; i < count; i++) indices[i] = (int)ix[start + i] + sub.baseVertex;
                }
            }
            var map = new Dictionary<int, int>();
            var used = new List<int>();
            for (int i = 0; i < count; i++)
            {
                if (!map.TryGetValue(indices[i], out int v)) { v = used.Count; map[indices[i]] = v; used.Add(indices[i]); }
                indices[i] = v;
            }
            return new Source { Renderer = smr, Part = part, Level = level, Used = used.ToArray(), Triangles = indices };
        }

        readonly List<Vector3> bakedVertices = new List<Vector3>(), bakedNormals = new List<Vector3>();

        void BakePose(int pose, Transform root, List<Source> sources, Mesh baked)
        {
            for (int part = 0; part < Parts; part++)
            {
                var vertices = new List<Vector3>();
                var normals = new List<Vector3>();
                var triangles = new List<int>();
                foreach (var s in sources)
                {
                    if (s.Part != part) continue;
                    s.Renderer.BakeMesh(baked, true);
                    baked.GetVertices(bakedVertices);
                    baked.GetNormals(bakedNormals);
                    var t = s.Renderer.transform;
                    var m = root.worldToLocalMatrix * Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                    int first = vertices.Count;
                    foreach (int u in s.Used)
                    {
                        vertices.Add(m.MultiplyPoint3x4(bakedVertices[u]));
                        normals.Add(u < bakedNormals.Count ? m.MultiplyVector(bakedNormals[u]).normalized : Vector3.up);
                    }
                    foreach (int i in s.Triangles) triangles.Add(first + i);
                }
                if (vertices.Count == 0) continue;
                var mesh = new Mesh { name = $"Crowd far pose {pose} part {part}" };
                if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetTriangles(triangles, 0, true);
                mesh.UploadMeshData(true);
                meshes[pose, part] = mesh;
            }
        }

        /// <summary>The pose for a walker: a walk frame by the distance walked (cycles), or the standing frame.</summary>
        public int PoseFor(double cycles, bool moving)
        {
            if (!moving) return WalkFrames;
            double f = cycles - System.Math.Floor(cycles);
            return Mathf.Clamp((int)(f * WalkFrames), 0, WalkFrames - 1);
        }

        public void Begin()
        {
            Count = 0;
            for (int p = 0; p < Poses; p++)
            {
                matrices[p].Clear();
                for (int k = 0; k < Parts; k++) tints[p, k].Clear();
            }
        }

        /// <summary>One far walker: feet at <paramref name="position"/>, facing <paramref name="yaw"/> (degrees), its five linear tints.</summary>
        public void Add(Vector3 position, float yaw, int pose, Vector4[] partTints)
        {
            matrices[pose].Add(Matrix4x4.TRS(position, Quaternion.Euler(0f, yaw, 0f), Vector3.one));
            for (int k = 0; k < Parts; k++) tints[pose, k].Add(partTints[k]);
            Count++;
        }

        /// <summary>The far tints of a look: linear part colour scaled to the textured body's mean albedo, smoothness in w.</summary>
        public static void Tints(in LookColors c, Vector4[] into)
        {
            for (int k = 0; k < Parts; k++)
            {
                var l = c.Part(k).linear;
                into[k] = new Vector4(l.r * Albedo[k], l.g * Albedo[k], l.b * Albedo[k], Smoothness[k]);
            }
        }

        public void Draw(int layer)
        {
            Draws = 0;
            if (!Ready) return;
            int block = 0;
            for (int p = 0; p < Poses; p++)
            {
                var list = matrices[p];
                for (int start = 0; start < list.Count; start += Chunk)
                {
                    int n = Mathf.Min(Chunk, list.Count - start);
                    var bounds = BoundsOf(list, start, n);
                    for (int k = 0; k < Parts; k++)
                    {
                        var mesh = meshes[p, k];
                        if (mesh == null) continue;
                        if (block == blocks.Count) { blocks.Add(new MaterialPropertyBlock()); arrays.Add(new Vector4[256]); }
                        var arr = arrays[block];
                        var src = tints[p, k];
                        for (int i = 0; i < n; i++) arr[i] = src[start + i];
                        var mpb = blocks[block++];
                        mpb.SetVectorArray(TintId, arr);
                        var rp = new RenderParams(material)
                        {
                            layer = layer, matProps = mpb, worldBounds = bounds, receiveShadows = true,
                            shadowCastingMode = CastShadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
                            lightProbeUsage = LightProbeUsage.Off, motionVectorMode = MotionVectorGenerationMode.Camera,
                        };
                        Graphics.RenderMeshInstanced(rp, mesh, 0, list, n, start);
                        Draws++;
                    }
                }
            }
        }

        static Bounds BoundsOf(List<Matrix4x4> list, int start, int n)
        {
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), max = -min;
            for (int i = start; i < start + n; i++)
            {
                var m = list[i];
                var p = new Vector3(m.m03, m.m13, m.m23);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            var b = new Bounds();
            b.SetMinMax(min - new Vector3(1f, 0.2f, 1f), max + new Vector3(1f, 2.2f, 1f));
            return b;
        }

        public void Dispose()
        {
            foreach (var m in meshes) if (m != null) Object.Destroy(m);
        }
    }
}
