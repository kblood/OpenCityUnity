using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Look
{
    /// <summary>
    /// Mesh streams of one kit material: boxes and quads written face by face from the browser's descriptors.
    /// Input is in the browser frame (right-handed, yaw = rotation about +y with 0 facing +z, rotation order Y then X);
    /// the mesh is in Unity space (x negated). Per vertex: UV0 = (f.x, f.y, L, H) where f is metres across the face from its
    /// lower left corner and L, H the face size (the browser shader's face coordinates); UV1, UV2 and the colour are the
    /// per-box values the material's shader reads; the tangent is the face's right vector, w = -1 (the mirror), so a
    /// tangent-space normal written in the browser's convention is correct here.
    /// </summary>
    public sealed class KitMesh
    {
        public readonly List<Vector3> Positions = new List<Vector3>();
        public readonly List<Vector3> Normals = new List<Vector3>();
        public readonly List<Vector4> Tangents = new List<Vector4>();
        public readonly List<Color> Colors = new List<Color>();
        public readonly List<Vector4> Uv0 = new List<Vector4>();
        public readonly List<Vector4> Uv1 = new List<Vector4>();
        public readonly List<Vector4> Uv2 = new List<Vector4>();
        public readonly List<int> Indices = new List<int>();

        public int VertexCount => Positions.Count;

        /// <summary>One face of a box as the face hook sees it (and may change).</summary>
        public struct Face
        {
            public int Index;            // 0 +x, 1 -x, 2 +y, 3 -y, 4 +z, 5 -z (box local)
            public Vector3 LocalNormal;
            public float L, H;
            public bool Top => Index == 2;
            public bool Bottom => Index == 3;
            public bool Vertical => Index != 2 && Index != 3;
            public Vector4 Uv1, Uv2;
            public Color Color;
            public bool Skip;
        }

        public delegate void FaceHook(ref Face face);

        static readonly Vector3[] LocalNormals =
        {
            new Vector3(1, 0, 0), new Vector3(-1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, -1, 0), new Vector3(0, 0, 1), new Vector3(0, 0, -1),
        };

        /// <summary>The browser's rotation R = Ry(yaw) * Rx(pitch) applied to a local vector (browser frame).</summary>
        public static Vector3 Rotate(Vector3 v, float yaw, float pitch) => new Turn(yaw, pitch).Apply(v);

        /// <summary>A box's rotation with its sines and cosines worked out once (a box rotates 30 vectors).</summary>
        readonly struct Turn
        {
            readonly float cp, sp, cy, sy;
            public Turn(float yaw, float pitch) { cp = Mathf.Cos(pitch); sp = Mathf.Sin(pitch); cy = Mathf.Cos(yaw); sy = Mathf.Sin(yaw); }
            public Vector3 Apply(Vector3 v)
            {
                float y1 = v.y * cp - v.z * sp, z1 = v.y * sp + v.z * cp;
                return new Vector3(v.x * cy + z1 * sy, y1, -v.x * sy + z1 * cy);
            }
        }

        public static Vector3 Mirror(Vector3 v) => new Vector3(-v.x, v.y, v.z);

        /// <summary>
        /// A box (browser frame: centre, full size, yaw, pitch). Every face gets uv1/uv2/color unless the hook changes them;
        /// bottom faces are skipped unless <paramref name="bottom"/>.
        /// </summary>
        public void Box(Vector3 centre, Vector3 size, float yaw, float pitch, Vector4 uv1, Vector4 uv2, Color color, FaceHook hook = null, bool bottom = false)
        {
            var turn = new Turn(yaw, pitch);
            for (int fi = 0; fi < 6; fi++)
            {
                if (fi == 3 && !bottom) continue;
                Vector3 n = LocalNormals[fi];
                Vector3 r = Mathf.Abs(n.y) > 0.99f ? new Vector3(1, 0, 0) : new Vector3(n.z, 0, -n.x);
                Vector3 b = Vector3.Cross(n, r);
                float L = Abs(r).x * size.x + Abs(r).y * size.y + Abs(r).z * size.z;
                float H = Abs(b).x * size.x + Abs(b).y * size.y + Abs(b).z * size.z;
                var face = new Face { Index = fi, LocalNormal = n, L = L, H = H, Uv1 = uv1, Uv2 = uv2, Color = color };
                hook?.Invoke(ref face);
                if (face.Skip) continue;
                Vector3 offset = Vector3.Scale(n, size) * 0.5f;
                Vector3 nw = turn.Apply(n), rw = turn.Apply(r);
                Quad(centre, turn, offset, r, b, L, H, nw, rw, face.Uv1, face.Uv2, face.Color);
            }
        }

        /// <summary>A horizontal rectangle facing up (browser frame), centred on <paramref name="centre"/>.</summary>
        public void Flat(Vector3 centre, float width, float depth, Vector4 uv1, Vector4 uv2, Color color)
        {
            Box(centre, new Vector3(width, 0f, depth), 0f, 0f, uv1, uv2, color, (ref Face f) => f.Skip = !f.Top);
        }

        void Quad(Vector3 centre, in Turn turn, Vector3 offset, Vector3 r, Vector3 b, float L, float H, Vector3 nw, Vector3 rw,
            Vector4 uv1, Vector4 uv2, Color color)
        {
            int start = Positions.Count;
            Vector3 normal = Mirror(nw);
            var tangent = new Vector4(-rw.x, rw.y, rw.z, -1f);
            for (int corner = 0; corner < 4; corner++)
            {
                float u = corner == 1 || corner == 2 ? 1f : 0f, v = corner >= 2 ? 1f : 0f;
                Vector3 local = offset + r * ((u - 0.5f) * L) + b * ((v - 0.5f) * H);
                Positions.Add(Mirror(centre + turn.Apply(local)));
                Normals.Add(normal);
                Tangents.Add(tangent);
                Colors.Add(color);
                Uv0.Add(new Vector4(u * L, v * H, L, H));
                Uv1.Add(uv1);
                Uv2.Add(uv2);
            }
            // Counter-clockwise from outside in the browser frame (Build turns every triangle round for Unity).
            Indices.Add(start); Indices.Add(start + 1); Indices.Add(start + 2);
            Indices.Add(start); Indices.Add(start + 2); Indices.Add(start + 3);
        }

        static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        /// <summary>
        /// A vertical cylinder (browser frame, base centre), for trunks, poles and posts. The face coordinates run round the
        /// circumference so a texture-mapped shader still gets metres.
        /// </summary>
        public void Cylinder(Vector3 baseCentre, float radiusBottom, float radiusTop, float height, int sides, Vector4 uv1, Vector4 uv2, Color color, bool cap = true)
        {
            float circumference = Mathf.PI * (radiusBottom + radiusTop);
            int start = Positions.Count;
            for (int i = 0; i <= sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                var dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                var right = new Vector3(Mathf.Cos(a), 0f, -Mathf.Sin(a));
                for (int k = 0; k < 2; k++)
                {
                    float rad = k == 0 ? radiusBottom : radiusTop;
                    Positions.Add(Mirror(baseCentre + dir * rad + Vector3.up * (k * height)));
                    Normals.Add(Mirror(dir));
                    Tangents.Add(new Vector4(-right.x, right.y, right.z, -1f));
                    Colors.Add(color);
                    Uv0.Add(new Vector4(circumference * i / sides, k * height, circumference, height));
                    Uv1.Add(uv1);
                    Uv2.Add(uv2);
                }
            }
            for (int i = 0; i < sides; i++)
            {
                int a = start + i * 2, b = a + 2;
                Indices.Add(a); Indices.Add(b); Indices.Add(b + 1);
                Indices.Add(a); Indices.Add(b + 1); Indices.Add(a + 1);
            }
            if (cap && radiusTop > 0f)
                Box(baseCentre + Vector3.up * height, new Vector3(radiusTop * 1.6f, 0f, radiusTop * 1.6f), 0f, 0f, uv1, uv2, color, (ref Face f) => f.Skip = !f.Top);
        }

        /// <summary>A low-poly ball (an icosphere, one subdivision) squashed by <paramref name="scale"/>, jittered per vertex.</summary>
        public void Blob(Vector3 centre, Vector3 scale, float jitter, int seed, Vector4 uv1, Vector4 uv2, Color color)
        {
            var (verts, tris) = Icosphere();
            var rng = new System.Random(seed);
            int start = Positions.Count;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 d = verts[i];
                float k = 1f + ((float)rng.NextDouble() - 0.5f) * 2f * jitter;
                Vector3 p = Vector3.Scale(d * k, scale);
                Vector3 n = Vector3.Scale(d, new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z)).normalized;
                Vector3 t = Vector3.Cross(Vector3.up, n);
                if (t.sqrMagnitude < 1e-4f) t = Vector3.right;
                t.Normalize();
                Positions.Add(Mirror(centre + p));
                Normals.Add(Mirror(n));
                Tangents.Add(new Vector4(-t.x, t.y, t.z, -1f));
                Colors.Add(color);
                Uv0.Add(new Vector4(p.x, p.y, 1f, 1f));
                Uv1.Add(uv1);
                Uv2.Add(uv2);
            }
            for (int i = 0; i < tris.Length; i += 3)
            {
                // Icosphere triangles are counter-clockwise from outside in the browser's right-handed frame, like every quad.
                Indices.Add(start + tris[i]); Indices.Add(start + tris[i + 1]); Indices.Add(start + tris[i + 2]);
            }
        }

        static Vector3[] icoVerts;
        static int[] icoTris;

        static (Vector3[], int[]) Icosphere()
        {
            if (icoVerts != null) return (icoVerts, icoTris);
            float t = (1f + Mathf.Sqrt(5f)) / 2f;
            var v = new List<Vector3>
            {
                new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
                new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
                new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
            };
            for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;
            var f = new List<int>
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1,
            };
            var mid = new Dictionary<long, int>();
            int Mid(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (mid.TryGetValue(key, out int m)) return m;
                v.Add(((v[a] + v[b]) * 0.5f).normalized);
                mid[key] = v.Count - 1;
                return v.Count - 1;
            }
            var g = new List<int>();
            for (int i = 0; i < f.Count; i += 3)
            {
                int a = Mid(f[i], f[i + 1]), b = Mid(f[i + 1], f[i + 2]), c = Mid(f[i + 2], f[i]);
                g.AddRange(new[] { f[i], a, c, f[i + 1], b, a, f[i + 2], c, b, a, b, c });
            }
            icoVerts = v.ToArray();
            icoTris = g.ToArray();
            return (icoVerts, icoTris);
        }

        /// <summary>
        /// The index list in Unity's winding. Triangles are written counter-clockwise from outside in the browser frame.
        /// Negating x keeps the picture (it is the change of handedness), so on screen they stay counter-clockwise; Unity's
        /// front faces are clockwise, so each triangle is turned round (as Unity's own importers do when they negate x).
        /// </summary>
        public int[] UnityTriangles()
        {
            var tris = new int[Indices.Count];
            for (int i = 0; i + 2 < tris.Length; i += 3) { tris[i] = Indices[i]; tris[i + 1] = Indices[i + 2]; tris[i + 2] = Indices[i + 1]; }
            return tris;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Vertex
        {
            public Vector3 Position;
            public ushort Nx, Ny, Nz, Nw, Tx, Ty, Tz, Tw, Cr, Cg, Cb, Ca;
            public Vector4 Uv0;
            public ushort A0, A1, A2, A3, B0, B1, B2, B3;
        }

        static ushort H(float v) => Mathf.FloatToHalf(v);

        /// <summary>
        /// Keep the built meshes readable (the city importer's bake saves them into the tile scenes, marked unreadable there);
        /// otherwise a mesh's CPU copy is freed once it is on the GPU.
        /// </summary>
        public static bool KeepReadable;

        /// <summary>Vertices packed in one step of <see cref="BuildSteps"/> (about 5 ms; a tower's glass is 33,000).</summary>
        public const int StepVertices = 8192;

        /// <summary>What <see cref="BuildSteps"/> (and <see cref="BuildingKit.AddSteps"/>) made: null while running, or when empty.</summary>
        public sealed class Built
        {
            public Mesh Mesh;
            public Renderer Renderer;
        }

        /// <summary>
        /// The mesh (null when empty): one interleaved stream, half precision for the normal, tangent, colour and per-box
        /// values; positions and face coordinates stay 32-bit (68 bytes a vertex).
        /// </summary>
        public Mesh Build(string name)
        {
            var built = new Built();
            foreach (var _ in BuildSteps(name, built)) { }
            return built.Mesh;
        }

        /// <summary>
        /// <see cref="Build"/> in steps (a city tile dresses over frames): it yields after every <see cref="StepVertices"/>
        /// vertices packed; the mesh is in <paramref name="built"/> after the last. The streams must not change meanwhile.
        /// </summary>
        public IEnumerable<int> BuildSteps(string name, Built built)
        {
            int count = Positions.Count;
            if (count == 0) yield break;
            var data = new Vertex[count];
            Vector3 min = Positions[0], max = Positions[0];
            for (int i = 0; i < count; i++)
            {
                if (i > 0 && i % StepVertices == 0) yield return i;
                Vector3 p = Positions[i], n = Normals[i];
                Vector4 t = Tangents[i], a = Uv1[i], b = Uv2[i];
                Color c = Colors[i];
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                data[i] = new Vertex
                {
                    Position = p, Nx = H(n.x), Ny = H(n.y), Nz = H(n.z), Nw = 0, Tx = H(t.x), Ty = H(t.y), Tz = H(t.z), Tw = H(t.w),
                    Cr = H(c.r), Cg = H(c.g), Cb = H(c.b), Ca = H(c.a), Uv0 = Uv0[i],
                    A0 = H(a.x), A1 = H(a.y), A2 = H(a.z), A3 = H(a.w), B0 = H(b.x), B1 = H(b.y), B2 = H(b.z), B3 = H(b.w),
                };
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertexBufferParams(count,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float16, 4),
                new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.Float16, 4),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float16, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float16, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float16, 4));
            const MeshUpdateFlags quiet = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontNotifyMeshUsers;
            mesh.SetVertexBufferData(data, 0, 0, count, 0, quiet);
            int[] tris = UnityTriangles();
            bool wide = count > 65000;
            mesh.SetIndexBufferParams(tris.Length, wide ? IndexFormat.UInt32 : IndexFormat.UInt16);
            if (wide) mesh.SetIndexBufferData(tris, 0, 0, tris.Length, quiet);
            else
            {
                var shorts = new ushort[tris.Length];
                for (int i = 0; i < shorts.Length; i++) shorts[i] = (ushort)tris[i];
                mesh.SetIndexBufferData(shorts, 0, 0, shorts.Length, quiet);
            }
            var bounds = new Bounds((min + max) * 0.5f, max - min);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, tris.Length) { bounds = bounds, vertexCount = count }, quiet);
            mesh.bounds = bounds;
            if (!KeepReadable) mesh.UploadMeshData(true);
            built.Mesh = mesh;
        }
    }
}
