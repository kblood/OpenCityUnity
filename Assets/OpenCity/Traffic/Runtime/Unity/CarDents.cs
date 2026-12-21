using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GameSystems.Vehicles;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OpenCity.Traffic
{
    /// <summary>
    /// BACKLOG 80: one traffic car's own dented near mesh. The crumple is the player car's (GameSystems.Vehicles <see cref="Crumple"/>),
    /// on the traffic mesh with its wheels left alone; a lamp crushed more than <see cref="LampBreaksM"/> goes dark. The work runs on a
    /// worker thread, one job a car at a time; the frame only pays for the upload, one mesh a frame (<see cref="Pump"/>).
    /// </summary>
    public sealed class CarDents : IDisposable
    {
        public const float LampBreaksM = 0.05f;
        /// <summary>A blow under this change of speed (m/s) leaves no dent.</summary>
        public const double LeastDeltaV = 1.2;

        /// <summary>A model's undented mesh, split into what crumples and what does not. Built once, on the worker.</summary>
        public sealed class Source
        {
            public readonly Vector3[] Position, Normal;
            public readonly Color32[] Colour;
            public readonly int[] Triangles;
            /// <summary>The vertices that crumple (indices into the mesh), and their triangles.</summary>
            public readonly int[] Shell, ShellTriangles;
            public readonly float[] ShellPosition, ShellNormal;
            /// <summary>The lamp each vertex belongs to: 0 none, 1..4 (head left, head right, tail left, tail right).</summary>
            public readonly byte[] Lamp;

            public Source(CarMeshData data, int model)
            {
                TrafficMeshes.Arrays(data, model, 0, out Position, out Normal, out Colour, out Triangles);
                var wheel = Wheels(Position, Triangles);
                int n = Position.Length;
                var slot = new int[n];
                var shell = new List<int>(n);
                Lamp = new byte[n];
                for (int i = 0; i < n; i++)
                {
                    slot[i] = -1;
                    if (wheel[i]) continue;
                    slot[i] = shell.Count;
                    shell.Add(i);
                    int part = data.Part[i];
                    if (part == 3 || part == 4) Lamp[i] = (byte)((part == 3 ? 1 : 3) + (Position[i].x > 0f ? 1 : 0));
                }
                Shell = shell.ToArray();
                ShellPosition = new float[Shell.Length * 3];
                ShellNormal = new float[Shell.Length * 3];
                for (int k = 0; k < Shell.Length; k++)
                {
                    // the crumple works in the model's own frame (Unity's x is its mirror)
                    Vector3 p = Position[Shell[k]], m = Normal[Shell[k]];
                    ShellPosition[k * 3] = -p.x; ShellPosition[k * 3 + 1] = p.y; ShellPosition[k * 3 + 2] = p.z;
                    ShellNormal[k * 3] = -m.x; ShellNormal[k * 3 + 1] = m.y; ShellNormal[k * 3 + 2] = m.z;
                }
                var tris = new List<int>(Triangles.Length);
                for (int t = 0; t + 2 < Triangles.Length; t += 3)
                {
                    int a = slot[Triangles[t]], b = slot[Triangles[t + 1]], c = slot[Triangles[t + 2]];
                    if (a < 0 || b < 0 || c < 0) continue;
                    tris.Add(a); tris.Add(c); tris.Add(b);
                }
                ShellTriangles = tris.ToArray();
            }

            /// <summary>
            /// Which vertices belong to a wheel: the pieces (welded by place) that reach the road and are no bigger than one, and everything
            /// inside their bounds (rims, discs, bolts).
            /// </summary>
            public static bool[] Wheels(Vector3[] pos, int[] tri)
            {
                int n = pos.Length;
                var up = new int[n];
                for (int i = 0; i < n; i++) up[i] = i;
                int Root(int a) { while (up[a] != a) a = up[a] = up[up[a]]; return a; }
                var seen = new Dictionary<(int, int, int), int>(n);
                for (int i = 0; i < n; i++)
                {
                    var key = (Mathf.RoundToInt(pos[i].x * 5000f), Mathf.RoundToInt(pos[i].y * 5000f), Mathf.RoundToInt(pos[i].z * 5000f));
                    if (seen.TryGetValue(key, out int first)) up[Root(i)] = Root(first); else seen[key] = i;
                }
                for (int t = 0; t + 2 < tri.Length; t += 3) { up[Root(tri[t])] = Root(tri[t + 1]); up[Root(tri[t + 1])] = Root(tri[t + 2]); }
                var min = new Dictionary<int, Vector3>();
                var max = new Dictionary<int, Vector3>();
                for (int i = 0; i < n; i++)
                {
                    int r = Root(i);
                    min[r] = min.TryGetValue(r, out var lo) ? Vector3.Min(lo, pos[i]) : pos[i];
                    max[r] = max.TryGetValue(r, out var hi) ? Vector3.Max(hi, pos[i]) : pos[i];
                }
                var boxes = new List<Bounds>();
                foreach (var kv in min)
                {
                    Vector3 size = max[kv.Key] - kv.Value;
                    if (kv.Value.y > 0.03f || size.x > 0.5f || size.y > 1.1f || size.z > 1.1f || size.y < 0.4f || size.z < 0.4f) continue;
                    var b = new Bounds();
                    b.SetMinMax(kv.Value - Vector3.one * 0.01f, max[kv.Key] + Vector3.one * 0.01f);
                    boxes.Add(b);
                }
                var wheel = new bool[n];
                foreach (var kv in min)
                {
                    bool inside = false;
                    foreach (var b in boxes) inside |= b.Contains(kv.Value) && b.Contains(max[kv.Key]);
                    wheel[kv.Key] = inside;
                }
                for (int i = 0; i < n; i++) wheel[i] = wheel[Root(i)];
                return wheel;
            }
        }

        sealed class Result
        {
            public Vector3[] Position, Normal;
            public Color32[] Colour;
        }

        static readonly Dictionary<int, Task<Source>> sources = new Dictionary<int, Task<Source>>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => sources.Clear();

        static Task<Source> SourceOf(int model)
        {
            if (sources.TryGetValue(model, out var s)) return s;
            var asset = Resources.Load<TextAsset>(TrafficMeshes.CarFolder + TrafficMeshes.FileName(model, 0));
            if (asset == null) return sources[model] = Task.FromResult<Source>(null);
            byte[] bytes = asset.bytes;
            return sources[model] = Task.Run(() => new Source(CarMeshData.Parse(bytes), model));
        }

        readonly int model;
        readonly CrumpleTier tier;
        readonly Task<Source> source;
        readonly Queue<DentHit> waiting = new Queue<DentHit>();
        /// <summary>Every dent so far, in order (the model's frame): what another copy of the car needs to look the same.</summary>
        public readonly List<DentHit> Hits = new List<DentHit>();
        Crumple crumple;
        DentMesh shell;
        Task<Result> job;
        bool gone;

        /// <summary>The dented mesh, null until the first dent is ready.</summary>
        public Mesh Mesh { get; private set; }
        public bool Busy => job != null || waiting.Count > 0;
        public int Uploads { get; private set; }

        public CarDents(int model, string quality)
        {
            this.model = model;
            tier = CrumpleTier.ForQuality(quality);
            source = SourceOf(model);
        }

        /// <summary>A blow at a point of the body (Unity's local frame), from outside along <paramref name="normal"/>.</summary>
        public static DentHit Hit(Vector3 point, Vector3 normal, double deltaV, int crash)
        {
            normal.y = Mathf.Max(0f, normal.y) * 0.3f; // a car is struck from the side, not pressed flat
            normal = normal.sqrMagnitude > 1e-4f ? normal.normalized : Vector3.up;
            return new DentHit { LocalPoint = new Vec3(-point.x, point.y, point.z), LocalNormal = new Vec3(-normal.x, normal.y, normal.z), DeltaV = deltaV, Crash = crash };
        }

        public void Add(DentHit hit)
        {
            Hits.Add(hit);
            waiting.Enqueue(hit);
        }

        /// <summary>Starts the next job, or uploads a finished one when <paramref name="mayUpload"/>. True when it uploaded.</summary>
        public bool Pump(bool mayUpload)
        {
            if (gone) return false;
            if (job != null)
            {
                if (!job.IsCompleted || !mayUpload) return false;
                var done = job;
                job = null;
                if (done.IsFaulted) { Debug.LogException(done.Exception); return false; }
                if (done.Result == null) return false;
                Upload(done.Result);
                return true;
            }
            if (waiting.Count == 0) return false;
            var hits = waiting.ToArray();
            waiting.Clear();
            job = Task.Run(() => Crush(hits));
            return false;
        }

        Result Crush(DentHit[] hits)
        {
            var s = source.Result;
            if (s == null) return null;
            if (crumple == null)
            {
                shell = new DentMesh("shell", DentMeshKind.Body, s.ShellPosition, s.ShellNormal, s.ShellTriangles);
                crumple = new Crumple(new[] { shell }, tier);
            }
            foreach (var hit in hits) crumple.Hit(hit);
            var r = new Result { Position = (Vector3[])s.Position.Clone(), Normal = (Vector3[])s.Normal.Clone(), Colour = (Color32[])s.Colour.Clone() };
            var broken = new bool[5];
            for (int k = 0; k < s.Shell.Length; k++)
            {
                int i = s.Shell[k];
                r.Position[i] = new Vector3(-shell.Positions[k * 3], shell.Positions[k * 3 + 1], shell.Positions[k * 3 + 2]);
                r.Normal[i] = new Vector3(-shell.Normals[k * 3], shell.Normals[k * 3 + 1], shell.Normals[k * 3 + 2]);
                if (s.Lamp[i] != 0 && (r.Position[i] - s.Position[i]).sqrMagnitude > LampBreaksM * LampBreaksM) broken[s.Lamp[i]] = true;
            }
            // a broken lamp is a dark hole: drawn as trim, it neither glows nor blinks
            for (int i = 0; i < s.Lamp.Length; i++) if (broken[s.Lamp[i]]) r.Colour[i] = new Color32(25, 0, 0, 255);
            return r;
        }

        void Upload(Result r)
        {
            if (Mesh == null)
            {
                Mesh = new Mesh { name = TrafficMeshes.FileName(model, 0) + " (dented)", indexFormat = UnityEngine.Rendering.IndexFormat.UInt16 };
                Mesh.MarkDynamic();
                Mesh.SetVertices(r.Position);
                Mesh.SetTriangles(source.Result.Triangles, 0);
            }
            else Mesh.SetVertices(r.Position);
            Mesh.SetNormals(r.Normal);
            Mesh.SetColors(r.Colour);
            Mesh.RecalculateBounds();
            Uploads++;
        }

        public void Dispose()
        {
            gone = true;
            if (Mesh != null) Object.Destroy(Mesh);
            Mesh = null;
        }
    }
}
