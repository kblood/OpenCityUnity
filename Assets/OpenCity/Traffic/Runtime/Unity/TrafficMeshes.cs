using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Traffic
{
    /// <summary>
    /// The car meshes (Resources/OpenCityTraffic/Cars, tools/traffic/export-cars.mjs) as Unity meshes, and the signal face board. The car
    /// files are in OpenCity's frame; Unity's x is the mirror of it, so x is negated and the winding flipped. The vertex colour's red is
    /// the part id times 25 (OCCar in OpenCityCar.hlsl).
    /// </summary>
    public static class TrafficMeshes
    {
        public const string CarFolder = "OpenCityTraffic/Cars/";
        public const string MaterialName = "OpenCityLook/Materials/Car";
        static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();
        static Material material;

        public static Material CarMaterial => material != null ? material : material = Resources.Load<Material>(MaterialName);

        /// <summary>The model's mesh at the near (0) or far (1) level of detail; null when the resource is missing.</summary>
        public static Mesh Car(int model, int lod)
        {
            string name = FileName(model, lod);
            if (cache.TryGetValue(name, out var mesh) && mesh != null) return mesh;
            var asset = Resources.Load<TextAsset>(CarFolder + name);
            if (asset == null) return null;
            mesh = Build(CarMeshData.Parse(asset.bytes), name);
            cache[name] = mesh;
            return mesh;
        }

        public static string FileName(int model, int lod) => CarCatalog.Models[model] + (lod == 0 ? ".near" : ".far");

        /// <param name="keepReadable">Leave the arrays on the CPU side, for a test that reads the mesh back.</param>
        public static Mesh Build(CarMeshData d, string name, bool keepReadable = false)
        {
            int n = d.Vertices;
            var pos = new Vector3[n];
            var nor = new Vector3[n];
            var col = new Color32[n];
            for (int i = 0; i < n; i++)
            {
                pos[i] = new Vector3(-d.Position[i * 3], d.Position[i * 3 + 1], d.Position[i * 3 + 2]);
                nor[i] = new Vector3(-d.Normal[i * 3], d.Normal[i * 3 + 1], d.Normal[i * 3 + 2]);
                col[i] = new Color32((byte)(d.Part[i] * 25), 0, 0, 255);
            }
            var tri = new int[d.Index.Length];
            for (int i = 0; i + 2 < tri.Length; i += 3) { tri[i] = d.Index[i]; tri[i + 1] = d.Index[i + 2]; tri[i + 2] = d.Index[i + 1]; }
            RepairNormals(pos, nor, tri);
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt16 };
            mesh.SetVertices(pos);
            mesh.SetNormals(nor);
            mesh.SetColors(col);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(!keepReadable);
            return mesh;
        }

        /// <summary>
        /// A vertex normal of (near) zero length, or not finite, becomes the area-weighted normal of its triangles. The shader normalises the
        /// interpolated normal per pixel, so a triangle whose corners carry zero normals draws NaN: on LOW (no temporal AA to hide it) a NaN
        /// pixel went through the bloom as a white blob (the first Mote far mesh had 18 such triangles). export-cars.mjs writes none; this
        /// covers a file from elsewhere. Returns the number of normals replaced.
        /// </summary>
        public static int RepairNormals(Vector3[] pos, Vector3[] nor, int[] tri)
        {
            int bad = 0;
            for (int i = 0; i < nor.Length; i++)
            {
                var n = nor[i];
                if (!(n.sqrMagnitude > 1e-6f) || float.IsNaN(n.x) || float.IsNaN(n.y) || float.IsNaN(n.z)) { nor[i] = Vector3.zero; bad++; }
            }
            if (bad == 0) return 0;
            var sum = new Vector3[nor.Length];
            for (int i = 0; i + 2 < tri.Length; i += 3)
            {
                // Unity's winding (clockwise from the front): the face normal is the cross of the two edges in this order
                var face = Vector3.Cross(pos[tri[i + 1]] - pos[tri[i]], pos[tri[i + 2]] - pos[tri[i]]);
                for (int k = 0; k < 3; k++) if (nor[tri[i + k]] == Vector3.zero) sum[tri[i + k]] += face;
            }
            for (int i = 0; i < nor.Length; i++)
                if (nor[i] == Vector3.zero) nor[i] = sum[i].sqrMagnitude > 1e-20f ? sum[i].normalized : Vector3.up;
            return bad;
        }

        static Mesh board;

        /// <summary>The middle of a lamp's front on the <see cref="SignalBoard"/> (local metres); the arrow's is on its shaft.</summary>
        public static Vector3 LampCentre(GameSystems.Traffic.SignalLamp lamp)
        {
            switch (lamp)
            {
                case GameSystems.Traffic.SignalLamp.Red: return new Vector3(0f, 0.3f, 0.072f);
                case GameSystems.Traffic.SignalLamp.Amber: return new Vector3(0f, 0f, 0.072f);
                case GameSystems.Traffic.SignalLamp.Green: return new Vector3(0f, -0.3f, 0.072f);
                default: return new Vector3(-0.005f, -0.625f, 0.072f);
            }
        }

        /// <summary>
        /// A signal face: a dark housing board and three lamps (red above amber above green, parts 5, 6, 7), looking along local +z, 0.3 x
        /// 0.95 x 0.12 m centred on the origin, with a 0.3 m section under it for the protected-left arrow (part 9).
        /// </summary>
        public static Mesh SignalBoard()
        {
            if (board != null) return board;
            var pos = new List<Vector3>();
            var nor = new List<Vector3>();
            var col = new List<Color32>();
            var tri = new List<int>();
            void Box(Vector3 c, Vector3 size, int part)
            {
                Vector3 h = size / 2;
                Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
                for (int a = 0; a < 3; a++)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector3 nrm = axes[a] * s, u = axes[(a + 1) % 3], v = axes[(a + 2) % 3];
                        if (s < 0) { var t = u; u = v; v = t; }
                        Vector3 centre = c + nrm * Mathf.Abs(Vector3.Dot(h, axes[a]));
                        float hu = Mathf.Abs(Vector3.Dot(h, u)), hv = Mathf.Abs(Vector3.Dot(h, v));
                        int b = pos.Count;
                        pos.Add(centre - u * hu - v * hv); pos.Add(centre + u * hu - v * hv); pos.Add(centre + u * hu + v * hv); pos.Add(centre - u * hu + v * hv);
                        for (int k = 0; k < 4; k++) { nor.Add(nrm); col.Add(new Color32((byte)(part * 25), 0, 0, 255)); }
                        // Unity's front is where Cross(first edge, second edge) points; Cross(u, v) is nrm here
                        tri.Add(b); tri.Add(b + 1); tri.Add(b + 2); tri.Add(b); tri.Add(b + 2); tri.Add(b + 3);
                    }
            }
            Box(Vector3.zero, new Vector3(0.3f, 0.95f, 0.12f), 8);
            Box(new Vector3(0f, 0.3f, 0.062f), new Vector3(0.2f, 0.2f, 0.02f), 5);
            Box(new Vector3(0f, 0f, 0.062f), new Vector3(0.2f, 0.2f, 0.02f), 6);
            Box(new Vector3(0f, -0.3f, 0.062f), new Vector3(0.2f, 0.2f, 0.02f), 7);
            // the protected-left section under the green: a housing and an arrow (part 9) pointing to the viewer's left, local +x
            // (the face looks along +z, so a driver facing it has +x on the left)
            Box(new Vector3(0f, -0.625f, 0f), new Vector3(0.3f, 0.3f, 0.12f), 8);
            Box(new Vector3(-0.02f, -0.625f, 0.062f), new Vector3(0.12f, 0.04f, 0.02f), 9);
            Box(new Vector3(0.05f, -0.625f, 0.062f), new Vector3(0.03f, 0.13f, 0.02f), 9);
            Box(new Vector3(0.075f, -0.625f, 0.062f), new Vector3(0.025f, 0.08f, 0.02f), 9);
            Box(new Vector3(0.095f, -0.625f, 0.062f), new Vector3(0.02f, 0.03f, 0.02f), 9);
            board = new Mesh { name = "SignalBoard" };
            board.SetVertices(pos);
            board.SetNormals(nor);
            board.SetColors(col);
            board.SetTriangles(tri, 0);
            board.RecalculateBounds();
            board.UploadMeshData(true);
            return board;
        }
    }
}
