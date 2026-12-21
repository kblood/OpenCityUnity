using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Lane U5e (spec 6.2): how deep the player's body goes into the car's exterior during the entry and exit clips.
    /// Character: the capsules of Resources/player-body-capsules.json (tools/character/vehicle-clearance, the same ones the takes
    /// were cleared with): fitted to the skin of the player body, several per limb, one per finger joint, placed on the bones by
    /// their turn from the bind pose. How well they cover the skin is in the file (coverageMm).
    /// Car: one non-convex MeshCollider per (mesh node, exterior submesh): materials Paint, Glass*, Trim_GlossBlack,
    /// Plastic_Textured, Metal_Chrome, Rubber, Plate, Lens_*, Lamp_*, Cavity_Black, Headliner, Trim_SatinBlack, Metal_Bright (not the cabin's Carpet,
    /// Interior_Plastic, Fabric_Seat, Leather, Gauge_Face, Display, Engine_Metal, Reservoir*, Metal_Bare or __ helpers), the
    /// vertices in the node's unscaled frame so the node's live pose places them (doors follow their node).
    /// All of it lives in its own local physics scene, so nothing touches gameplay physics; <see cref="Sample"/> passes the
    /// live bone and node poses to Physics.ComputePenetration (capsule first, mesh second) after a bounds broad phase and a
    /// <see cref="SheetGrid"/>, which drops the pairs that cannot touch: a sample was nearly all questions about panels the limb was
    /// nowhere near. What is measured, and so every number, is the same with and without it (<see cref="WronglyDropped"/>).
    /// </summary>
    public sealed class CarOverlapProbe : IDisposable
    {
        public const float LimitM = 0.02f;
        public const string BodyResource = "player-body-capsules";

        [Serializable]
        public sealed class Body
        {
            public string schema = "";
            public Entry[] capsules = Array.Empty<Entry>();

            /// <summary>One capsule: from a to b (m) from the joint, in the rest pose's axes (JS: +X left, +Z forward), radius r.</summary>
            [Serializable]
            public sealed class Entry
            {
                public string bone = "", label = "";
                public float[] a, b;
                public float r;
            }
        }

        /// <summary>The worst overlap of one clip.</summary>
        public sealed class Result
        {
            public float MaxM;
            public string Bone = "", Part = "";
            public float T;
            public int Frames;
            public void Reset() { MaxM = 0f; Bone = ""; Part = ""; T = 0f; Frames = 0; }
        }

        static readonly string[] ExteriorExact = { "Paint", "Trim_GlossBlack", "Plastic_Textured", "Metal_Chrome", "Rubber", "Plate", "Cavity_Black", "Headliner", "Trim_SatinBlack", "Metal_Bright" };
        static readonly string[] ExteriorPrefix = { "Glass", "Lens_", "Lamp_" };

        sealed class Capsule
        {
            public string Label;
            public Transform Node;
            public CapsuleCollider Collider;
            public Vector3 Centre;          // in the bone's rotation-only frame
            public Quaternion Axis;         // collider Z along the capsule axis, in the bone frame
            public float Reach;             // half length + radius (bounds)
            public Vector3 End;             // the far end's centre, in the bone's rotation-only frame
            public float Radius;
            public Vector3 A, B;            // the ends of its middle line, in the bone's rotation-only frame
        }

        sealed class Part
        {
            public string Name;
            public Transform Node;
            public MeshCollider Collider;
            public Bounds Local;
            public SheetGrid Grid;
            // this sample's pose
            public bool Active;
            public Vector3 At;
            public Quaternion Turn, Back;
            public Bounds World;
        }

        readonly List<Capsule> capsules = new List<Capsule>();
        readonly List<Part> parts = new List<Part>();
        readonly List<Capsule> tipsL = new List<Capsule>(), tipsR = new List<Capsule>();
        Scene scene;
        bool disposed;

        public string Fit { get; private set; } = "";
        public int CapsuleCount => capsules.Count;
        public int PartCount => parts.Count;
        /// <summary>Car meshes that could not be read (and so were not probed).</summary>
        public int SkippedMeshes { get; private set; }

        /// <summary>An isolated physics scene (its colliders never meet the default scene's).</summary>
        public static Scene CreateScene(string name) =>
            SceneManager.CreateScene(name, new CreateSceneParameters(LocalPhysicsMode.Physics3D));

        static int sceneCount;

        /// <param name="player">The player's root (its skinned bones are found by name).</param>
        /// <param name="carModel">The car's model root (PlayerCar.Model).</param>
        public CarOverlapProbe(Transform player, Transform carModel)
        {
            scene = CreateScene("CarOverlapProbe " + (++sceneCount));
            if (player != null) BuildBody(player);
            if (carModel != null) BuildCar(carModel);
        }

        /// <summary>The material names the probe treats as the car's outside.</summary>
        public static bool Exterior(string material)
        {
            if (string.IsNullOrEmpty(material)) return false;
            string m = Clean(material);
            if (m.StartsWith("__", StringComparison.Ordinal)) return false;
            foreach (var e in ExteriorExact) if (m == e) return true;
            foreach (var p in ExteriorPrefix) if (m.StartsWith(p, StringComparison.Ordinal)) return true;
            return false;
        }

        static string Clean(string name)
        {
            const string instance = " (Instance)";
            while (name.EndsWith(instance, StringComparison.Ordinal)) name = name.Substring(0, name.Length - instance.Length);
            return name;
        }

        /// <summary>Probes the current poses; keeps the deepest overlap in <paramref name="into"/> (clip time <paramref name="t"/>).</summary>
        public void Sample(Result into, float t)
        {
            if (disposed || into == null) return;
            into.Frames++;
            PoseParts();
            foreach (var c in capsules)
            {
                if (c.Node == null) continue;
                Vector3 at = c.Node.position;
                Quaternion turn = c.Node.rotation, cr = turn * c.Axis;
                Vector3 cp = at + turn * c.Centre, a = at + turn * c.A, b = at + turn * c.B;
                var cb = new Bounds(cp, Vector3.one * (2f * c.Reach));
                foreach (var p in parts)
                {
                    if (!p.Active || !p.World.Intersects(cb) || !MayTouch(c, p, a, b)) continue;
                    if (!Physics.ComputePenetration(c.Collider, cp, cr, p.Collider, p.At, p.Turn, out _, out float depth)) continue;
                    if (depth > into.MaxM)
                    {
                        into.MaxM = depth;
                        into.Bone = c.Label;
                        into.Part = p.Name;
                        into.T = t;
                    }
                }
            }
        }

        void PoseParts()
        {
            foreach (var p in parts)
            {
                p.Active = p.Node != null && p.Node.gameObject.activeInHierarchy;
                if (!p.Active) continue;
                p.At = p.Node.position;
                p.Turn = p.Node.rotation;
                p.Back = Quaternion.Inverse(p.Turn);
                p.World = WorldBounds(p.Local, p.At, p.Turn);
            }
        }

        // PhysX looks for triangles with the capsule blown up by 15 %
        static bool MayTouch(Capsule c, Part p, Vector3 a, Vector3 b) => p.Grid.MayTouch(p.Back * (a - p.At), p.Back * (b - p.At), c.Radius * 1.15f);

        /// <summary>The check on the grid: in the current pose, every pair it drops is measured after all. Returns how many of them
        /// overlap (must be 0); <paramref name="asked"/> and <paramref name="dropped"/> count the pairs.</summary>
        public int WronglyDropped(ref int asked, ref int dropped, out string first)
        {
            first = "";
            int wrong = 0;
            PoseParts();
            foreach (var c in capsules)
            {
                if (c.Node == null) continue;
                Vector3 at = c.Node.position;
                Quaternion turn = c.Node.rotation;
                var cb = new Bounds(at + turn * c.Centre, Vector3.one * (2f * c.Reach));
                foreach (var p in parts)
                {
                    if (!p.Active || !p.World.Intersects(cb)) continue;
                    if (MayTouch(c, p, at + turn * c.A, at + turn * c.B)) { asked++; continue; }
                    dropped++;
                    if (!Physics.ComputePenetration(c.Collider, at + turn * c.Centre, turn * c.Axis, p.Collider, p.At, p.Turn, out _, out float depth)) continue;
                    if (wrong++ == 0) first = $"{c.Label} in {p.Name}: {depth * 100f:0.00} cm";
                }
            }
            return wrong;
        }

        static readonly string[] TipBones = { "index_03", "middle_03", "ring_03", "pinky_03" };

        /// <summary>The hand from something box-shaped it holds (the handle's bar, the lever): how far the four fingertips' skin is
        /// from it, on average, and the nearest one (m; negative: pressed in). <paramref name="toBox"/> takes a world point into the
        /// box' frame.</summary>
        public bool Fingertips(bool left, Func<Vector3, Vector3> toBox, Vector3 centre, Vector3 half, out float mean, out float nearest)
        {
            mean = nearest = 0f;
            if (disposed) return false;
            var tips = left ? tipsL : tipsR;
            if (tips.Count == 0) return false;
            nearest = float.MaxValue;
            foreach (var c in tips)
            {
                Vector3 p = toBox(c.Node.position + c.Node.rotation * c.End) - centre;
                var q = new Vector3(Mathf.Abs(p.x) - half.x, Mathf.Abs(p.y) - half.y, Mathf.Abs(p.z) - half.z);
                float d = Vector3.Max(q, Vector3.zero).magnitude + Mathf.Min(0f, Mathf.Max(q.x, Mathf.Max(q.y, q.z))) - c.Radius;
                mean += Mathf.Abs(d) / tips.Count;
                nearest = Mathf.Min(nearest, d);
            }
            return true;
        }

        static Bounds WorldBounds(Bounds local, Vector3 position, Quaternion rotation)
        {
            Matrix4x4 m = Matrix4x4.Rotate(rotation);
            Vector3 e = local.extents;
            var extents = new Vector3(
                Mathf.Abs(m.m00) * e.x + Mathf.Abs(m.m01) * e.y + Mathf.Abs(m.m02) * e.z,
                Mathf.Abs(m.m10) * e.x + Mathf.Abs(m.m11) * e.y + Mathf.Abs(m.m12) * e.z,
                Mathf.Abs(m.m20) * e.x + Mathf.Abs(m.m21) * e.y + Mathf.Abs(m.m22) * e.z);
            return new Bounds(position + rotation * local.center, 2f * extents);
        }

        // ---- the body ----

        void BuildBody(Transform player)
        {
            var asset = Resources.Load<TextAsset>(BodyResource);
            var body = asset != null ? JsonUtility.FromJson<Body>(asset.text) : null;
            if (body == null || body.capsules.Length == 0) { Debug.LogError($"CarOverlapProbe: no Resources/{BodyResource}.json, nothing is probed"); return; }
            var bind = VehiclePose.BindPose(player, out var byName);
            foreach (var c in body.capsules)
            {
                if (!byName.TryGetValue(c.bone, out var node)) { Debug.LogError($"CarOverlapProbe: no skinned bone {c.bone}"); continue; }
                Quaternion toBone = Quaternion.Inverse(bind[node]);
                AddCapsule(c.label, node, toBone * CarFrame.Point(c.a), toBone * CarFrame.Point(c.b), c.r);
                foreach (var tip in TipBones)
                {
                    var tips = c.bone == tip + "_l" ? tipsL : c.bone == tip + "_r" ? tipsR : null;
                    if (tips != null && !tips.Exists(t => t.Node == node)) tips.Add(capsules[capsules.Count - 1]);
                }
            }
            Fit = $"{capsules.Count} skin capsules";
        }

        void AddCapsule(string label, Transform node, Vector3 a, Vector3 b, float radius)
        {
            var go = new GameObject("Probe " + label);
            SceneManager.MoveGameObjectToScene(go, scene);
            float span = Vector3.Distance(a, b);
            var col = go.AddComponent<CapsuleCollider>();
            col.direction = 2;
            col.radius = radius;
            col.height = span + 2f * radius;
            col.center = Vector3.zero;
            capsules.Add(new Capsule
            {
                Label = label, Node = node, Collider = col, Centre = (a + b) * 0.5f,
                Axis = span < 1e-4f ? Quaternion.identity : Quaternion.FromToRotation(Vector3.forward, (b - a) / span),
                Reach = col.height * 0.5f, End = b, Radius = radius, A = a, B = b,
            });
        }

        // ---- the car ----

        void BuildCar(Transform carModel)
        {
            foreach (var mf in carModel.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = mf.sharedMesh;
                var mr = mf.GetComponent<MeshRenderer>();
                if (mesh == null || mr == null) continue;
                if (!mesh.isReadable) { SkippedMeshes++; continue; }
                Vector3[] vertices;
                try { vertices = mesh.vertices; }
                catch (Exception) { SkippedMeshes++; continue; }
                if (vertices == null || vertices.Length == 0) { SkippedMeshes++; continue; }
                var materials = mr.sharedMaterials;
                Vector3 scale = mf.transform.lossyScale;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var material = materials.Length > 0 ? materials[Mathf.Min(s, materials.Length - 1)] : null;
                    string name = material != null ? Clean(material.name) : "";
                    if (!Exterior(name)) continue;
                    int[] triangles = mesh.GetTriangles(s);
                    if (triangles.Length < 3) continue;
                    AddPart($"{mf.name}/{name}", mf.transform, vertices, triangles, scale);
                }
            }
        }

        void AddPart(string name, Transform node, Vector3[] vertices, int[] triangles, Vector3 scale)
        {
            var map = new Dictionary<int, int>();
            var verts = new List<Vector3>();
            var tris = new int[triangles.Length];
            for (int i = 0; i < triangles.Length; i++)
            {
                int v = triangles[i];
                if (!map.TryGetValue(v, out int k))
                {
                    k = verts.Count;
                    map.Add(v, k);
                    verts.Add(Vector3.Scale(vertices[v], scale));
                }
                tris[i] = k;
            }
            var mesh = new Mesh { name = "Probe " + name };
            if (verts.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            var go = new GameObject("Probe " + name);
            SceneManager.MoveGameObjectToScene(go, scene);
            var col = go.AddComponent<MeshCollider>();
            col.convex = false;
            col.sharedMesh = mesh;
            parts.Add(new Part { Name = name, Node = node, Collider = col, Local = mesh.bounds, Grid = new SheetGrid(verts.ToArray(), tris) });
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (var p in parts)
            {
                if (p.Collider == null) continue;
                var mesh = p.Collider.sharedMesh;
                UnityEngine.Object.Destroy(p.Collider.gameObject);
                if (mesh != null) UnityEngine.Object.Destroy(mesh);
            }
            foreach (var c in capsules) if (c.Collider != null) UnityEngine.Object.Destroy(c.Collider.gameObject);
            parts.Clear();
            capsules.Clear();
            if (scene.IsValid() && scene.isLoaded) SceneManager.UnloadSceneAsync(scene);
        }
    }
}
