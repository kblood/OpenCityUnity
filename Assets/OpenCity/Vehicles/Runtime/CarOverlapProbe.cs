using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Lane U5e (spec 6.2): how deep the player's body goes into the car's exterior during the entry and exit clips.
    /// Character: one CapsuleCollider per major humanoid bone, fitted once to the skinned mesh vertices dominantly weighted to the
    /// bone (or to its nearest listed ancestor: fingers count for the hand, toes for the foot), in the bone's rotation-only frame:
    /// axis = principal axis of the vertices, radius = their 90th-percentile distance from it, length = their extent along it
    /// (<see cref="Fit"/> "mesh"). When the mesh is not readable on the CPU (Player.fbx imported without Read/Write) the
    /// capsules come from the skeleton and a radius table instead (<see cref="Fit"/> "skeleton").
    /// Car: one non-convex MeshCollider per (mesh node, exterior submesh): materials Paint, Glass*, Trim_GlossBlack,
    /// Plastic_Textured, Metal_Chrome, Rubber, Plate, Lens_*, Lamp_*, Cavity_Black, Headliner (not the cabin's Carpet,
    /// Interior_Plastic, Fabric_Seat, Leather, Gauge_Face, Display, Engine_Metal, Reservoir*, Metal_Bare or __ helpers), the
    /// vertices in the node's unscaled frame so the node's live pose places them (doors follow their node).
    /// All of it lives in its own local physics scene, so nothing touches gameplay physics; <see cref="Sample"/> passes the
    /// live bone and node poses to Physics.ComputePenetration (capsule first, mesh second) after a bounds broad phase.
    /// </summary>
    public sealed class CarOverlapProbe : IDisposable
    {
        public const float LimitM = 0.02f;
        public const float RadiusPercentile = 0.9f;

        /// <summary>The worst overlap of one clip.</summary>
        public sealed class Result
        {
            public float MaxM;
            public string Bone = "", Part = "";
            public float T;
            public int Frames;
            public void Reset() { MaxM = 0f; Bone = ""; Part = ""; T = 0f; Frames = 0; }
        }

        public static readonly HumanBodyBones[] Bones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };

        static readonly string[] ExteriorExact = { "Paint", "Trim_GlossBlack", "Plastic_Textured", "Metal_Chrome", "Rubber", "Plate", "Cavity_Black", "Headliner" };
        static readonly string[] ExteriorPrefix = { "Glass", "Lens_", "Lamp_" };

        sealed class Capsule
        {
            public HumanBodyBones Bone;
            public Transform Node;
            public CapsuleCollider Collider;
            public Vector3 Centre;          // in the bone's rotation-only frame
            public Quaternion Axis;         // collider Z along the capsule axis, in the bone frame
            public float Reach;             // half length + radius (bounds)
        }

        sealed class Part
        {
            public string Name;
            public Transform Node;
            public MeshCollider Collider;
            public Bounds Local;
        }

        readonly List<Capsule> capsules = new List<Capsule>();
        readonly List<Part> parts = new List<Part>();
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

        /// <param name="body">The player's humanoid Animator.</param>
        /// <param name="carModel">The car's model root (PlayerCar.Model).</param>
        public CarOverlapProbe(Animator body, Transform carModel)
        {
            scene = CreateScene("CarOverlapProbe " + (++sceneCount));
            if (body != null && body.isHuman) FitBody(body);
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
            foreach (var c in capsules)
            {
                if (c.Node == null) continue;
                Vector3 cp = c.Node.position + c.Node.rotation * c.Centre;
                Quaternion cr = c.Node.rotation * c.Axis;
                var cb = new Bounds(cp, Vector3.one * (2f * c.Reach));
                foreach (var p in parts)
                {
                    if (p.Node == null || !p.Node.gameObject.activeInHierarchy) continue;
                    Vector3 pp = p.Node.position;
                    Quaternion pr = p.Node.rotation;
                    if (!WorldBounds(p.Local, pp, pr).Intersects(cb)) continue;
                    if (!Physics.ComputePenetration(c.Collider, cp, cr, p.Collider, pp, pr, out _, out float depth)) continue;
                    if (depth > into.MaxM)
                    {
                        into.MaxM = depth;
                        into.Bone = c.Bone.ToString();
                        into.Part = p.Name;
                        into.T = t;
                    }
                }
            }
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

        void FitBody(Animator body)
        {
            var nodes = new Dictionary<Transform, HumanBodyBones>();
            foreach (var b in Bones)
            {
                var t = body.GetBoneTransform(b);
                if (t != null && !nodes.ContainsKey(t)) nodes.Add(t, b);
            }
            var points = new Dictionary<HumanBodyBones, List<Vector3>>();
            bool read = false;
            try { read = GatherMesh(body, nodes, points); }
            catch (Exception e) { Debug.LogWarning("CarOverlapProbe: skinned mesh not readable (" + e.Message + "); skeleton capsules"); read = false; }
            if (read)
            {
                foreach (var kv in nodes)
                {
                    if (points.TryGetValue(kv.Value, out var list) && list.Count >= 12) AddFitted(kv.Value, kv.Key, list);
                    else AddSkeleton(body, kv.Value, kv.Key);
                }
                Fit = "mesh";
            }
            else
            {
                foreach (var kv in nodes) AddSkeleton(body, kv.Value, kv.Key);
                Fit = "skeleton";
            }
        }

        /// <summary>Every skinned vertex into the bone frame of its dominant listed bone. False when no mesh could be read.</summary>
        static bool GatherMesh(Animator body, Dictionary<Transform, HumanBodyBones> nodes, Dictionary<HumanBodyBones, List<Vector3>> points)
        {
            bool any = false;
            foreach (var smr in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null) continue;
                if (!mesh.isReadable) continue; // reading a non-readable mesh logs an error (it would fail a test); skeleton instead
                Vector3[] vertices = mesh.vertices;
                BoneWeight[] weights = mesh.boneWeights;
                Matrix4x4[] bindposes = mesh.bindposes;
                Transform[] bones = smr.bones;
                if (vertices == null || weights == null || vertices.Length == 0 || weights.Length != vertices.Length) continue;
                // each skin bone's listed owner (itself or the nearest listed ancestor)
                var owner = new HumanBodyBones?[bones.Length];
                var ownerNode = new Transform[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    for (var t = bones[i]; t != null; t = t.parent)
                        if (nodes.TryGetValue(t, out var hb)) { owner[i] = hb; ownerNode[i] = t; break; }
                }
                for (int v = 0; v < vertices.Length; v++)
                {
                    BoneWeight w = weights[v];
                    int bi = w.boneIndex0;
                    float best = w.weight0;
                    if (w.weight1 > best) { best = w.weight1; bi = w.boneIndex1; }
                    if (w.weight2 > best) { best = w.weight2; bi = w.boneIndex2; }
                    if (w.weight3 > best) { bi = w.boneIndex3; }
                    if (bi < 0 || bi >= bones.Length || bi >= bindposes.Length || bones[bi] == null || owner[bi] == null) continue;
                    HumanBodyBones hb = owner[bi].Value;
                    Transform skinBone = bones[bi];
                    // rigidly with its skin bone, as skinning would place it now, then into the owner's rotation-only frame
                    Vector3 world = skinBone.localToWorldMatrix.MultiplyPoint3x4(bindposes[bi].MultiplyPoint3x4(vertices[v]));
                    Transform node = ownerNode[bi];
                    if (!points.TryGetValue(hb, out var list)) points[hb] = list = new List<Vector3>();
                    list.Add(Quaternion.Inverse(node.rotation) * (world - node.position));
                    any = true;
                }
            }
            return any;
        }

        void AddFitted(HumanBodyBones bone, Transform node, List<Vector3> q)
        {
            Vector3 mean = Vector3.zero;
            foreach (var p in q) mean += p;
            mean /= q.Count;
            // covariance and its principal axis (power iteration)
            float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
            foreach (var p in q)
            {
                Vector3 d = p - mean;
                xx += d.x * d.x; xy += d.x * d.y; xz += d.x * d.z; yy += d.y * d.y; yz += d.y * d.z; zz += d.z * d.z;
            }
            Vector3 axis = new Vector3(0.3f, 0.9f, 0.3f).normalized;
            for (int i = 0; i < 32; i++)
            {
                var next = new Vector3(xx * axis.x + xy * axis.y + xz * axis.z, xy * axis.x + yy * axis.y + yz * axis.z, xz * axis.x + yz * axis.y + zz * axis.z);
                if (next.sqrMagnitude < 1e-12f) break;
                axis = next.normalized;
            }
            float lo = float.MaxValue, hi = float.MinValue;
            var radial = new List<float>(q.Count);
            foreach (var p in q)
            {
                Vector3 d = p - mean;
                float along = Vector3.Dot(d, axis);
                lo = Mathf.Min(lo, along);
                hi = Mathf.Max(hi, along);
                radial.Add((d - axis * along).magnitude);
            }
            radial.Sort();
            float radius = Mathf.Max(0.01f, radial[Mathf.Clamp(Mathf.CeilToInt(RadiusPercentile * radial.Count) - 1, 0, radial.Count - 1)]);
            float length = Mathf.Max(hi - lo, 2f * radius);
            Vector3 centre = mean + axis * ((lo + hi) * 0.5f);
            AddCapsule(bone, node, centre, axis, radius, length);
        }

        /// <summary>A capsule from the bone to its child joint with a table radius (the fallback).</summary>
        void AddSkeleton(Animator body, HumanBodyBones bone, Transform node)
        {
            Vector3 from = node.position, to;
            float radius;
            Transform Child(HumanBodyBones b) => body.GetBoneTransform(b);
            Transform end = null;
            switch (bone)
            {
                case HumanBodyBones.Hips: end = Child(HumanBodyBones.Spine); radius = 0.13f; break;
                case HumanBodyBones.Spine: end = Child(HumanBodyBones.Chest); radius = 0.13f; break;
                case HumanBodyBones.Chest: end = Child(HumanBodyBones.UpperChest); if (end == null) end = Child(HumanBodyBones.Neck); radius = 0.14f; break;
                case HumanBodyBones.UpperChest: end = Child(HumanBodyBones.Neck); radius = 0.14f; break;
                case HumanBodyBones.Neck: end = Child(HumanBodyBones.Head); radius = 0.055f; break;
                case HumanBodyBones.Head: end = null; radius = 0.1f; break;
                case HumanBodyBones.LeftUpperArm: end = Child(HumanBodyBones.LeftLowerArm); radius = 0.05f; break;
                case HumanBodyBones.RightUpperArm: end = Child(HumanBodyBones.RightLowerArm); radius = 0.05f; break;
                case HumanBodyBones.LeftLowerArm: end = Child(HumanBodyBones.LeftHand); radius = 0.04f; break;
                case HumanBodyBones.RightLowerArm: end = Child(HumanBodyBones.RightHand); radius = 0.04f; break;
                case HumanBodyBones.LeftUpperLeg: end = Child(HumanBodyBones.LeftLowerLeg); radius = 0.075f; break;
                case HumanBodyBones.RightUpperLeg: end = Child(HumanBodyBones.RightLowerLeg); radius = 0.075f; break;
                case HumanBodyBones.LeftLowerLeg: end = Child(HumanBodyBones.LeftFoot); radius = 0.055f; break;
                case HumanBodyBones.RightLowerLeg: end = Child(HumanBodyBones.RightFoot); radius = 0.055f; break;
                case HumanBodyBones.LeftFoot: end = Child(HumanBodyBones.LeftToes); radius = 0.045f; break;
                case HumanBodyBones.RightFoot: end = Child(HumanBodyBones.RightToes); radius = 0.045f; break;
                default: radius = 0.04f; break; // hands
            }
            if (end != null) to = end.position;
            else if (bone == HumanBodyBones.Head) to = from + body.transform.up * 0.2f;
            else if (bone == HumanBodyBones.LeftHand || bone == HumanBodyBones.RightHand)
            {
                var lower = Child(bone == HumanBodyBones.LeftHand ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                Vector3 dir = lower != null ? (from - lower.position).normalized : body.transform.forward;
                to = from + dir * 0.17f;
            }
            else to = from + body.transform.forward * 0.15f;
            Quaternion inv = Quaternion.Inverse(node.rotation);
            Vector3 a = inv * (from - node.position), b = inv * (to - node.position);
            Vector3 axis = b - a;
            float span = axis.magnitude;
            if (span < 1e-4f) axis = Vector3.up; else axis /= span;
            AddCapsule(bone, node, (a + b) * 0.5f, axis, radius, span + 2f * radius);
        }

        void AddCapsule(HumanBodyBones bone, Transform node, Vector3 centre, Vector3 axis, float radius, float length)
        {
            var go = new GameObject("Probe " + bone);
            SceneManager.MoveGameObjectToScene(go, scene);
            var col = go.AddComponent<CapsuleCollider>();
            col.direction = 2;
            col.radius = radius;
            col.height = Mathf.Max(length, 2f * radius);
            col.center = Vector3.zero;
            capsules.Add(new Capsule
            {
                Bone = bone, Node = node, Collider = col, Centre = centre,
                Axis = Quaternion.FromToRotation(Vector3.forward, axis),
                Reach = col.height * 0.5f + radius,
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
            parts.Add(new Part { Name = name, Node = node, Collider = col, Local = mesh.bounds });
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
