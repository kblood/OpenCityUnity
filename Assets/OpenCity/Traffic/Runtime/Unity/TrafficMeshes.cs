using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Traffic
{
    /// <summary>
    /// The car meshes (Resources/OpenCityTraffic/Cars, tools/traffic/export_cars.py) as Unity meshes, and the signal face board. The car
    /// files are in OpenCity's frame; Unity's x is the mirror of it, so x is negated and the winding flipped. The vertex colour's red is
    /// the part id times 25 (OCCar in OpenCityLook.hlsl).
    /// </summary>
    public static class TrafficMeshes
    {
        public const string CarFolder = "OpenCityTraffic/Cars/";
        public const string MaterialName = "OpenCityLook/Materials/Car";
        static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();
        static Material material;
        public static CarMeshData[] Last = new CarMeshData[0];

        public static Material CarMaterial => material != null ? material : material = Resources.Load<Material>(MaterialName);

        /// <summary>The model's mesh at the near (0) or far (1) level of detail; null when the resource is missing.</summary>
        public static Mesh Car(int model, int lod)
        {
            string name = CarCatalog.Models[model] + (lod == 0 ? ".near" : ".far");
            if (cache.TryGetValue(name, out var mesh) && mesh != null) return mesh;
            var asset = Resources.Load<TextAsset>(CarFolder + name);
            if (asset == null) return null;
            mesh = Build(CarMeshData.Parse(asset.bytes), name);
            cache[name] = mesh;
            return mesh;
        }

        public static Mesh Build(CarMeshData d, string name)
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
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt16 };
            mesh.SetVertices(pos);
            mesh.SetNormals(nor);
            mesh.SetColors(col);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        static Mesh board;

        /// <summary>
        /// A signal face: a dark housing board and three lamps (red above amber above green, parts 5, 6, 7), looking along local +z. 0.3 x
        /// 0.95 x 0.12 m, centred on the origin.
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
