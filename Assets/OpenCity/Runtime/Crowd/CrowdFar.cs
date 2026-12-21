using System.Collections.Generic;
using OpenCity.Player;
using UnityEngine;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine.Rendering;

namespace OpenCity.Crowd
{
    /// <summary>
    /// The far band: walkers past the rigs drawn as baked poses of their own cast's body (the stand-in for a cast the build
    /// lacks), GPU-instanced, as the browser's far people (far-people.js) are impostors photographed from each cast's rig. At
    /// start each body is posed by its own Animator at <see cref="WalkFrames"/> points of one walk cycle (at a crowd walking
    /// pace) plus one standing frame, and each pose is baked (SkinnedMeshRenderer.BakeMesh) on a coarse Mesh LOD level into
    /// one mesh, about 2k triangles a figure, its part (skin, hair, top, bottom, shoes, outer garment) in uv0.x. A walker steps
    /// through the frames by the distance walked, as the browser's impostors do. One draw per cast, pose and
    /// <see cref="Chunk"/> figures with the look Shader Graph SG_CrowdFigure, which takes each figure's part colours from one
    /// structured buffer uploaded once a frame (_OC_CrowdTints[(_OC_CrowdBase + instance) * Parts + part], the draw's first
    /// figure in _OC_CrowdBase). A per-draw tint array (1200 entries) cost a 19 KB copy and constant buffer per draw.
    /// The mid band is the same kind of figure, baked finer: <see cref="Detail"/> times the far triangle targets and more walk
    /// frames (CrowdDirector). Rigs for the mid band cost the main thread a skinned mesh per garment and an Animator each:
    /// 300 of them took 6.5 ms of a HIGH frame (U7b smokes, 2026-12-11).
    /// </summary>
    public sealed class CrowdFar
    {
        public const int Parts = 6; // skin, hair, top, bottom, shoes, outer garment
        public const int Chunk = 200; // figures per draw: under Unity's instanced constant-buffer limit, so a draw is never split
        public const float BakeSpeed = 1.35f;
        /// <summary>Body sets: one per browser cast, then the stand-in.</summary>
        public const int Sets = CrowdRigs.Casts + 1;
        static readonly int TintsId = Shader.PropertyToID("_OC_CrowdTints"), BaseId = Shader.PropertyToID("_OC_CrowdBase");
        static readonly int SpeedId = Animator.StringToHash("Speed"), RateId = Animator.StringToHash("LocoRate"), GroundedId = Animator.StringToHash("Grounded");
        static readonly int[] TargetTriangles = { 1000, 160, 360, 260, 160, 360 };
        static readonly float[] Smoothness = { 0.42f, 0.3f, 0.18f, 0.16f, 0.3f, 0.18f };
        static readonly float[] Albedo = { 0.9f, 0.75f, 0.8f, 0.8f, 0.75f, 0.8f };

        public readonly int WalkFrames;
        /// <summary>Triangle targets times this (1: the far figure's ~2k triangles).</summary>
        public readonly float Detail;
        /// <summary>"far" or "mid": the report's and the meshes' name.</summary>
        public readonly string Label;
        public int Poses => WalkFrames + 1;
        public int TrianglesPerFigure { get; private set; }
        public int BodiesBaked { get; private set; }
        public string Report { get; private set; } = "";
        public string Problem { get; private set; }
        public bool Ready => Problem == null;
        public bool CastShadows { get; set; }

        readonly Mesh[,] meshes;
        readonly float[] cycleMetres = new float[Sets];
        readonly bool[] baked = new bool[Sets];
        readonly Material material;
        readonly List<Matrix4x4>[,] matrices;
        readonly List<Vector4>[,] tints;
        readonly List<MaterialPropertyBlock> blocks = new List<MaterialPropertyBlock>();
        Vector4[] staged = new Vector4[0];
        GraphicsBuffer tintBuffer;
        public int Count { get; private set; }
        public int Draws { get; private set; }

        public CrowdFar(CrowdRigs rigs, int walkFrames, float detail = 1f, string label = "far")
        {
            WalkFrames = Mathf.Max(2, walkFrames);
            Detail = Mathf.Max(0.25f, detail);
            Label = label;
            meshes = new Mesh[Sets, Poses];
            matrices = new List<Matrix4x4>[Sets, Poses];
            tints = new List<Vector4>[Sets, Poses];
            for (int s = 0; s < Sets; s++)
            {
                cycleMetres[s] = 1.4f;
                for (int p = 0; p < Poses; p++) { matrices[s, p] = new List<Matrix4x4>(64); tints[s, p] = new List<Vector4>(64 * Parts); }
            }
            material = Resources.Load<Material>("OpenCityLook/Materials/CrowdFigure");
            if (material == null) { Problem = "no OpenCityLook/Materials/CrowdFigure material"; return; }
            if (!material.enableInstancing) material.enableInstancing = true;
            if (rigs == null || !rigs.Ready) { Problem = "no crowd rig to bake"; return; }
            var lines = new List<string>();
            string standIn = Bake(rigs, -1, Sets - 1);
            if (standIn == null) { Problem ??= "the stand-in body did not bake"; return; }
            lines.Add(standIn);
            var skipped = new List<string>();
            for (int c = 0; c < CrowdRigs.Casts; c++)
            {
                if (!rigs.HasCast(c)) continue;
                string line = Bake(rigs, c, c);
                if (line != null) lines.Add(line);
                else skipped.Add($"{CrowdRigs.CastResource(c)} ({Problem})");
            }
            Problem = null; // a cast that did not bake is drawn with the stand-in
            Report = $"{Label} figures: {BodiesBaked} bodies x {Poses} poses ({WalkFrames} walk + standing): " + string.Join("; ", lines) +
                (skipped.Count > 0 ? "; not baked (drawn as the stand-in): " + string.Join(", ", skipped) : "");
        }

        /// <summary>The body set a walker of cast <paramref name="cast"/> is drawn with.</summary>
        public int SetOf(int cast) => cast >= 0 && cast < CrowdRigs.Casts && baked[cast] ? cast : Sets - 1;

        /// <summary>Metres walked per walk cycle of body set <paramref name="set"/>.</summary>
        public float SetCycleMetres(int set) => cycleMetres[set];

        /// <summary>Metres walked per walk cycle of cast <paramref name="cast"/>'s far figure (a frame advances by distance).</summary>
        public float CycleMetres(int cast) => cycleMetres[SetOf(cast)];

        /// <summary>
        /// The figure part a renderer shows: 0 skin, 1 hair and brows, 2 top, 3 bottom, 4 shoes, 5 outer garment (jacket, coat);
        /// -1 for parts the far figure leaves out (eyes, brows, lashes, teeth, tongue).
        /// </summary>
        static int PartIndex(SkinnedMeshRenderer smr)
        {
            string n = smr.name.ToLowerInvariant();
            if (n.StartsWith("eye") || n.StartsWith("teeth") || n.StartsWith("tongue")) return -1;
            var m = smr.sharedMaterial;
            string name = m != null ? m.name : "";
            string garment = CrowdBody.GarmentOf(name);
            if (garment == "jacket" || garment == "trenchcoat") return 5;
            switch (CrowdBody.PartOf(name))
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

        /// <summary>Bakes one body's poses into set <paramref name="set"/>; its report line, or null (<see cref="Problem"/> says why).</summary>
        string Bake(CrowdRigs rigs, int cast, int set)
        {
            var body = rigs.Make($"Crowd {Label} bake {set}", cast, parts: true);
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
                    var s = Coarse(smr, part, Detail);
                    if (s != null) sources.Add(s);
                }
                if (sources.Count == 0) { Problem = "no readable body meshes to bake"; return null; }
                // The player's clips on this body cover stride times the player's ground per cycle (CrowdBody.Drive): the
                // gait is the one for BakeSpeed / stride.
                var gaits = rigs.Gaits;
                float stride = cast >= 0 ? rigs.StrideOf(cast) : 1f;
                float animSpeed = BakeSpeed / stride;
                float rate = gaits.Valid ? gaits.Rate(animSpeed) : 1f;
                float cycle = (gaits.Valid ? gaits.Duration(animSpeed) : 1.1f) / rate;
                cycleMetres[set] = BakeSpeed * cycle;
                anim.SetFloat(SpeedId, animSpeed);
                anim.SetFloat(RateId, rate);
                anim.SetBool(GroundedId, true);
                for (int i = 0; i < 90; i++) anim.Update(1f / 30f); // into the walk
                var state = anim.GetCurrentAnimatorStateInfo(0);
                float frac = state.normalizedTime - Mathf.Floor(state.normalizedTime);
                anim.Update((1f - frac) * cycle); // to the start of a cycle
                var scratch = new Mesh();
                for (int f = 0; f < WalkFrames; f++)
                {
                    meshes[set, f] = BakePose(set, f, root, sources, scratch);
                    anim.Update(cycle / WalkFrames);
                }
                anim.SetFloat(SpeedId, 0f);
                anim.SetFloat(RateId, 1f);
                for (int i = 0; i < 60; i++) anim.Update(1f / 30f);
                meshes[set, WalkFrames] = BakePose(set, WalkFrames, root, sources, scratch);
                Object.Destroy(scratch);
                int tris = 0;
                foreach (var s in sources) tris += s.Triangles.Length / 3;
                TrianglesPerFigure = Mathf.Max(TrianglesPerFigure, tris);
                baked[set] = true;
                BodiesBaked++;
                string name = cast >= 0 ? CrowdRigs.CastResource(cast) : CrowdRigs.StandInName;
                return System.FormattableString.Invariant($"{name} {tris} tris, cycle {cycleMetres[set]:0.00} m");
            }
            finally
            {
                // Gone before the frame draws: the bake body is never seen.
                Object.DestroyImmediate(body.gameObject);
            }
        }

        /// <summary>The coarsest Mesh LOD level of the renderer's mesh with at least the part's triangle target (times
        /// <paramref name="detail"/>), compacted.</summary>
        static Source Coarse(SkinnedMeshRenderer smr, int part, float detail)
        {
            var mesh = smr.sharedMesh;
            // Only a readable mesh is read, in the editor as in a player (lane polish-4): the crowd's readable copies
            // (Generated/Resources/Crowd, CrowdRigBuilder) or nothing. The imports (Player.fbx, Cast*.fbx) are not readable, and on a
            // Unity slot without the copies AcquireReadOnlyMeshData threw "Not allowed to access vertex data on mesh 'Body'" and
            // failed every PlayMode test with a crowd. Unbaked, the far figures are skipped and the mid band is drawn by rigs.
            if (mesh == null || !mesh.isReadable) return null;
            int level = 0, start, count;
            var sub = mesh.GetSubMesh(0);
            if (mesh.lodCount > 1)
            {
                for (int l = mesh.lodCount - 1; l >= 0; l--)
                    if (mesh.GetLod(0, l).indexCount / 3 >= TargetTriangles[part] * detail || l == 0) { level = l; break; }
                var range = mesh.GetLod(0, level);
                start = (int)range.indexStart;
                count = (int)range.indexCount;
            }
            else { start = sub.indexStart; count = sub.indexCount; }
            var indices = new int[count];
            // The editor reads an unreadable import as a rule, but not always: a mesh whose CPU copy the editor has let go of throws
            // here (PlayMode runs in a reused slot hit it at random); the body is then not baked, as in a player build.
            Mesh.MeshDataArray data;
            try { data = Mesh.AcquireReadOnlyMeshData(mesh); }
            catch (System.InvalidOperationException) { return null; }
            using (data)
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

        /// <summary>One pose of a body as one mesh: every part's coarse triangles, the part index in uv0.x.</summary>
        Mesh BakePose(int set, int pose, Transform root, List<Source> sources, Mesh scratch)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var parts = new List<Vector2>();
            var triangles = new List<int>();
            foreach (var s in sources)
            {
                s.Renderer.BakeMesh(scratch, true);
                scratch.GetVertices(bakedVertices);
                scratch.GetNormals(bakedNormals);
                var t = s.Renderer.transform;
                var m = root.worldToLocalMatrix * Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                int first = vertices.Count;
                var part = new Vector2(s.Part, 0f);
                foreach (int u in s.Used)
                {
                    vertices.Add(m.MultiplyPoint3x4(bakedVertices[u]));
                    normals.Add(u < bakedNormals.Count ? m.MultiplyVector(bakedNormals[u]).normalized : Vector3.up);
                    parts.Add(part);
                }
                foreach (int i in s.Triangles) triangles.Add(first + i);
            }
            var mesh = new Mesh { name = $"Crowd {Label} body {set} pose {pose}" };
            if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, parts);
            mesh.SetTriangles(triangles, 0, true);
            mesh.UploadMeshData(true);
            return mesh;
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
            for (int s = 0; s < Sets; s++)
                for (int p = 0; p < Poses; p++) { matrices[s, p].Clear(); tints[s, p].Clear(); }
        }

        /// <summary>One far walker of cast <paramref name="cast"/>: feet at <paramref name="position"/>, facing
        /// <paramref name="yaw"/> (degrees), its <see cref="Parts"/> linear tints.</summary>
        public void Add(Vector3 position, float yaw, int cast, int pose, Vector4[] partTints)
        {
            int set = SetOf(cast);
            matrices[set, pose].Add(Matrix4x4.TRS(position, Quaternion.Euler(0f, yaw, 0f), Vector3.one));
            var list = tints[set, pose];
            for (int k = 0; k < Parts; k++) list.Add(partTints[k]);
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
            if (!Ready || Count == 0) return;
            // Every figure's part tints in draw order, uploaded once.
            int need = Count * Parts, at = 0;
            if (staged.Length < need) staged = new Vector4[Mathf.NextPowerOfTwo(need)];
            for (int s = 0; s < Sets; s++)
                for (int p = 0; p < Poses; p++)
                {
                    var src = tints[s, p];
                    src.CopyTo(0, staged, at, src.Count);
                    at += src.Count;
                }
            if (tintBuffer == null || tintBuffer.count < staged.Length)
            {
                tintBuffer?.Release();
                tintBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, staged.Length, 16) { name = $"Crowd {Label} tints" };
            }
            tintBuffer.SetData(staged, 0, 0, at);
            int block = 0, first = 0;
            for (int s = 0; s < Sets; s++)
                for (int p = 0; p < Poses; p++)
                {
                    var list = matrices[s, p];
                    var mesh = meshes[s, p];
                    int setFirst = first;
                    first += list.Count;
                    if (list.Count == 0 || mesh == null) continue;
                    for (int start = 0; start < list.Count; start += Chunk)
                    {
                        int n = Mathf.Min(Chunk, list.Count - start);
                        if (block == blocks.Count) blocks.Add(new MaterialPropertyBlock());
                        var mpb = blocks[block++];
                        mpb.SetBuffer(TintsId, tintBuffer);
                        mpb.SetFloat(BaseId, setFirst + start);
                        var rp = new RenderParams(material)
                        {
                            layer = layer, matProps = mpb, worldBounds = BoundsOf(list, start, n), receiveShadows = true,
                            shadowCastingMode = CastShadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
                            lightProbeUsage = LightProbeUsage.Off, motionVectorMode = MotionVectorGenerationMode.Camera,
                        };
                        Graphics.RenderMeshInstanced(rp, mesh, 0, list, n, start);
                        Draws++;
                    }
                }
        }

        /// <summary>
        /// Draws figures the Burst jobs sorted (<see cref="CrowdFigureJobs"/>): this kind's <paramref name="count"/> figures from
        /// <paramref name="first"/> in <paramref name="matrices"/> (and their tints, <see cref="Parts"/> a figure), one run per
        /// body set and pose from bucket <paramref name="bucket0"/> on (set * Poses + pose), each run's feet inside its bounds.
        /// </summary>
        public void DrawSorted(int layer, NativeArray<Matrix4x4> matrices, NativeArray<Vector4> partTints, NativeArray<int> counts,
            NativeArray<int> offsets, NativeArray<float3> boundsMin, NativeArray<float3> boundsMax, int bucket0, int first, int count)
        {
            Draws = 0;
            Count = count;
            if (!Ready || count == 0) return;
            int need = count * Parts;
            if (tintBuffer == null || tintBuffer.count < need)
            {
                tintBuffer?.Release();
                tintBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(need), 16) { name = $"Crowd {Label} tints" };
            }
            tintBuffer.SetData(partTints, first * Parts, 0, need);
            int block = 0;
            for (int s = 0; s < Sets; s++)
                for (int p = 0; p < Poses; p++)
                {
                    int b = bucket0 + s * Poses + p, n = counts[b];
                    var mesh = meshes[s, p];
                    if (n == 0 || mesh == null) continue;
                    int start = offsets[b];
                    var bounds = new Bounds();
                    bounds.SetMinMax((Vector3)boundsMin[b] - new Vector3(1f, 0.2f, 1f), (Vector3)boundsMax[b] + new Vector3(1f, 2.2f, 1f));
                    for (int c = 0; c < n; c += Chunk)
                    {
                        int k = Mathf.Min(Chunk, n - c);
                        if (block == blocks.Count) blocks.Add(new MaterialPropertyBlock());
                        var mpb = blocks[block++];
                        mpb.SetBuffer(TintsId, tintBuffer);
                        mpb.SetFloat(BaseId, start + c - first);
                        var rp = new RenderParams(material)
                        {
                            layer = layer, matProps = mpb, worldBounds = bounds, receiveShadows = true,
                            shadowCastingMode = CastShadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
                            lightProbeUsage = LightProbeUsage.Off, motionVectorMode = MotionVectorGenerationMode.Camera,
                        };
                        Graphics.RenderMeshInstanced(rp, mesh, 0, matrices, k, start + c);
                        Draws++;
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
            tintBuffer?.Release();
            tintBuffer = null;
        }
    }
}
