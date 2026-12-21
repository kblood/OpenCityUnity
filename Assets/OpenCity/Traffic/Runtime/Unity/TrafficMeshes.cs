using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace OpenCity.Traffic
{
    /// <summary>
    /// The car meshes (Resources/OpenCityTraffic/Cars, tools/traffic/export-cars.mjs) as Unity meshes, and the signal face board. The car
    /// files are in OpenCity's frame; Unity's x is the mirror of it, so x is negated and the winding flipped. The vertex colour's red is
    /// the part id times 25 (OCCar in OpenCityCar.hlsl). On the head and tail lamps (parts 3 and 4) the green says the car's side (255 its
    /// left, Unity -x) and the alpha 0 marks an indicator lens (<see cref="CarCatalog.IsIndicator"/>, BACKLOG 82); every other vertex
    /// has green 0 and alpha 255. The green is constant over each side's lamps, so only the alpha blends across a lens's edge.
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
            mesh = Build(CarMeshData.Parse(asset.bytes), name, false, model, lod);
            cache[name] = mesh;
            return mesh;
        }

        public static string FileName(int model, int lod) => CarCatalog.Models[model] + (lod == 0 ? ".near" : ".far");

        /// <param name="keepReadable">Leave the arrays on the CPU side, for a test that reads the mesh back.</param>
        /// <param name="model">The catalogue model (<see cref="CarCatalog.Models"/>), for its indicator lenses; -1: none marked.</param>
        /// <param name="lod">0 near, 1 far (the far mesh's coarse lenses are marked with a wider margin).</param>
        public static Mesh Build(CarMeshData d, string name, bool keepReadable = false, int model = -1, int lod = 0)
        {
            float margin = lod == 0 ? CarCatalog.IndicatorMarginNear : CarCatalog.IndicatorMarginFar;
            int n = d.Vertices;
            var pos = new Vector3[n];
            var nor = new Vector3[n];
            var col = new Color32[n];
            for (int i = 0; i < n; i++)
            {
                pos[i] = new Vector3(-d.Position[i * 3], d.Position[i * 3 + 1], d.Position[i * 3 + 2]);
                nor[i] = new Vector3(-d.Normal[i * 3], d.Normal[i * 3 + 1], d.Normal[i * 3 + 2]);
                byte part = d.Part[i];
                bool lamp = part == 3 || part == 4;
                float fx = d.Position[i * 3], fy = d.Position[i * 3 + 1], fz = d.Position[i * 3 + 2];
                bool indicator = lamp && CarCatalog.IsIndicator(model, part, fx, fy, fz, margin);
                col[i] = new Color32((byte)(part * 25), (byte)(lamp && fx > 0f ? 255 : 0), 0, (byte)(indicator ? 0 : 255));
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

        static readonly Dictionary<int, Mesh> bars = new Dictionary<int, Mesh>();

        /// <summary>
        /// A police light bar for car model <paramref name="model"/>, in the car's frame, on its roof: a dark base and two lenses (the
        /// browser's 0.41 x 0.1 x 0.2 m boxes at +-0.23 m), red (part 5) and blue (part 6) with the vertex colour's blue at 255, which
        /// OCCar reads as a police lens (lit while user value bit 8 is set, red and blue in turn at 4 Hz). Null without the car mesh.
        /// </summary>
        public static Mesh LightBar(int model)
        {
            if (bars.TryGetValue(model, out var bar) && bar != null) return bar;
            var car = Car(model, 0);
            if (car == null) return null;
            var b = car.bounds;
            var pos = new List<Vector3>();
            var nor = new List<Vector3>();
            var col = new List<Color32>();
            var tri = new List<int>();
            float roof = b.max.y, z = b.center.z - b.extents.z * 0.05f;
            // a body whose top is not its roof (the Tolvan's box behind the cab): the catalogue's seat
            if (CarCatalog.BarSeat(model, out float seatRoof, out float seatZ)) { roof = seatRoof; z = seatZ; }
            // a full-width bar (1.2 m) with two big lenses: it has to read from 60 m out on MINIMAL
            AddBox(pos, nor, col, tri, new Vector3(0f, roof + 0.035f, z), new Vector3(1.2f, 0.07f, 0.3f), 1, 0);
            AddBox(pos, nor, col, tri, new Vector3(0.29f, roof + 0.13f, z), new Vector3(0.54f, 0.14f, 0.26f), 5, 255);
            AddBox(pos, nor, col, tri, new Vector3(-0.29f, roof + 0.13f, z), new Vector3(0.54f, 0.14f, 0.26f), 6, 255);
            bar = new Mesh { name = "police-bar." + CarCatalog.Models[model] };
            bar.SetVertices(pos);
            bar.SetNormals(nor);
            bar.SetColors(col);
            bar.SetTriangles(tri, 0);
            bar.RecalculateBounds();
            bar.UploadMeshData(true);
            bars[model] = bar;
            return bar;
        }

        static readonly Mesh[] fireKits = new Mesh[2];

        /// <summary>
        /// The fire truck's kit for the Tolvan (BACKLOG 106), in the car's frame, all of boxes: red panels over its bare aluminium box,
        /// three roller-shutter lockers a side with a bright stripe over them, a two-section ladder and an equipment box on the roof, the
        /// water monitor behind the cab, and a light bar on the cab. The bar's lenses are red only (part 5; the police's are red and blue),
        /// the right one with the vertex colour's green at 255: it flashes in the other half of the beat. No lettering, no insignia.
        /// <paramref name="lod"/> 0 near, 1 far (the same outline with a third of the boxes). The panels take the user value's paint
        /// (<see cref="CarCatalog.FireRed"/>).
        /// </summary>
        public static Mesh FireKit(int lod)
        {
            lod = Mathf.Clamp(lod, 0, 1);
            if (fireKits[lod] != null) return fireKits[lod];
            bool near = lod == 0;
            var pos = new List<Vector3>();
            var nor = new List<Vector3>();
            var col = new List<Color32>();
            var tri = new List<int>();
            void Box(float x, float y, float z, float w, float h, float l, int part, byte blue = 0) =>
                AddBox(pos, nor, col, tri, new Vector3(x, y, z), new Vector3(w, h, l), part, blue);
            // the Tolvan's box: x +-1.22, y 1.15..3.40, z -4.00..1.49 (its doors stay bare: a rear shutter)
            for (int side = -1; side <= 1; side += 2)
            {
                Box(side * 1.24f, 2.235f, -1.25f, 0.04f, 2.17f, 5.44f, 0);
                for (int i = 0; i < 3; i++)
                {
                    float z = -3.05f + i * 1.75f;
                    if (near) Box(side * 1.262f, 1.98f, z, 0.012f, 1.52f, 1.56f, 1); // the locker's dark frame
                    Box(side * 1.268f, 2f, z, 0.016f, 1.42f, 1.46f, 10);
                    if (!near) continue;
                    for (int k = 0; k < 6; k++) Box(side * 1.277f, 1.44f + k * 0.22f, z, 0.006f, 0.02f, 1.44f, 8); // the slats' seams
                    Box(side * 1.285f, 1.38f, z, 0.03f, 0.05f, 0.5f, 1); // the pull bar
                }
                Box(side * 1.264f, 2.98f, -1.25f, 0.012f, 0.14f, 5.3f, 10); // the stripe
                Box(side * 1.0f, 3.46f, -3.85f, 0.2f, 0.12f, 0.2f, 5, 255); // a beacon on each rear corner
            }
            Box(0f, 2.85f, 1.505f, 2.3f, 1f, 0.03f, 0); // over the cab
            Box(0f, 3.25f, -4.02f, 2.44f, 0.2f, 0.04f, 0); // over the rear shutter
            // the ladder, two sections, on its rests
            void Ladder(float x, float y, float half, float z0, float z1, int rungs)
            {
                for (int side = -1; side <= 1; side += 2) Box(x + side * half, y, (z0 + z1) / 2, 0.05f, 0.09f, z1 - z0, 10);
                for (int i = 0; i < rungs; i++) Box(x, y, Mathf.Lerp(z0 + 0.2f, z1 - 0.2f, i / (rungs - 1f)), half * 2f, 0.035f, 0.045f, 10);
            }
            Ladder(-0.45f, 3.62f, 0.3f, -4.25f, 1.1f, near ? 17 : 6);
            Ladder(-0.45f, 3.73f, 0.24f, -3.7f, 1.3f, near ? 16 : 5);
            Box(-0.45f, 3.49f, -3.4f, 0.8f, 0.18f, 0.12f, 1);
            Box(-0.45f, 3.49f, 0.4f, 0.8f, 0.18f, 0.12f, 1);
            // the equipment box beside it, and the monitor that throws the water
            Box(0.65f, 3.57f, -1.9f, 0.62f, 0.34f, 2.6f, 0);
            if (near) Box(0.65f, 3.75f, -1.9f, 0.66f, 0.03f, 2.64f, 10);
            Box(0.45f, 3.5f, 0.75f, 0.3f, 0.2f, 0.3f, 1);
            Box(0.45f, 3.68f, 0.95f, 0.12f, 0.14f, 0.75f, 10);
            // the bar on the cab's flat roof
            CarCatalog.BarSeat(CarCatalog.FireModel, out float roof, out float bz);
            Box(0f, roof + 0.035f, bz, 1.7f, 0.07f, 0.32f, 1);
            Box(-0.44f, roof + 0.14f, bz, 0.72f, 0.15f, 0.28f, 5, 255);
            int right = col.Count;
            Box(0.44f, roof + 0.14f, bz, 0.72f, 0.15f, 0.28f, 5, 255);
            for (int i = right; i < col.Count; i++) col[i] = new Color32(col[i].r, 255, 255, 255);
            var kit = new Mesh { name = near ? "fire-kit.near" : "fire-kit.far" };
            kit.SetVertices(pos);
            kit.SetNormals(nor);
            kit.SetColors(col);
            kit.SetTriangles(tri, 0);
            kit.RecalculateBounds();
            kit.UploadMeshData(true);
            return fireKits[lod] = kit;
        }

        /// <summary>Where the fire kit's monitor throws its water from (the car's frame).</summary>
        public static readonly Vector3 FireMonitor = new Vector3(0.45f, 3.75f, 1.3f);

        static void AddBox(List<Vector3> pos, List<Vector3> nor, List<Color32> col, List<int> tri, Vector3 c, Vector3 size, int part, byte blue)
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
                    int k0 = pos.Count;
                    pos.Add(centre - u * hu - v * hv); pos.Add(centre + u * hu - v * hv); pos.Add(centre + u * hu + v * hv); pos.Add(centre - u * hu + v * hv);
                    for (int k = 0; k < 4; k++) { nor.Add(nrm); col.Add(new Color32((byte)(part * 25), 0, blue, 255)); }
                    tri.Add(k0); tri.Add(k0 + 1); tri.Add(k0 + 2); tri.Add(k0); tri.Add(k0 + 2); tri.Add(k0 + 3);
                }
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

        // ---- pedestrian signal heads ----

        /// <summary>The figures' pixels (7 x 11, top row first): a standing figure (red) and a walking one (green). Drawn for OpenCity, CC0.</summary>
        static readonly string[] Standing =
        {
            "..XXX..", "..XXX..", ".......", ".XXXXX.", "X.XXX.X", "X.XXX.X", "..XXX..", "..X.X..", "..X.X..", "..X.X..", ".XX.XX.",
        };
        static readonly string[] Walking =
        {
            "...XX..", "...XX..", ".......", "..XXXX.", ".X.XX.X", "X..XX..", "...XX..", "..X..X.", ".X....X", "X.....X", "X......",
        };

        /// <summary>The figure pixel's size (m) and the middle of each lens on the <see cref="PedestrianSignal"/> (local metres).</summary>
        public const float FigurePixel = 0.024f;
        public static readonly Vector3 RedLens = new Vector3(0f, 2.5f, 0.085f), GreenLens = new Vector3(0f, 2.2f, 0.085f);
        public const float PoleHeight = 2.75f;

        static Mesh pedestrian;

        /// <summary>
        /// A pedestrian signal on its pole, origin at the pole's foot, the head looking along local +z: an 8-sided pole (bright metal,
        /// part 10), a dark housing with two dark lenses (part 8), the red standing figure in the upper lens and the green walking figure
        /// in the lower one, and a push-button box on the pole. The figures' lamps are parts 5 (red) and 7 (green) with the vertex
        /// colour's green at 255, the shader's flag for a pedestrian lamp (user value bit 4 red lit, 5 green lit, 6 green flashing).
        /// </summary>
        public static Mesh PedestrianSignal()
        {
            if (pedestrian != null) return pedestrian;
            var b = new Builder();
            b.Cylinder(Vector3.zero, 0.045f, PoleHeight, 8, 10);
            b.Box(new Vector3(0f, 2.35f, 0.02f), new Vector3(0.26f, 0.62f, 0.12f), 8);
            b.Box(new Vector3(0f, PoleHeight + 0.01f, 0.02f), new Vector3(0.28f, 0.02f, 0.15f), 8); // the visor's top
            b.Box(RedLens - new Vector3(0f, 0f, 0.005f), new Vector3(0.21f, 0.27f, 0.01f), 1);
            b.Box(GreenLens - new Vector3(0f, 0f, 0.005f), new Vector3(0.21f, 0.27f, 0.01f), 1);
            Figure(b, Standing, RedLens, 5);
            Figure(b, Walking, GreenLens, 7);
            b.Box(new Vector3(0f, 1.1f, 0.07f), new Vector3(0.1f, 0.16f, 0.06f), 8); // the push-button box
            b.Box(new Vector3(0f, 1.13f, 0.103f), new Vector3(0.04f, 0.04f, 0.006f), 10);
            pedestrian = b.Mesh("PedestrianSignal");
            return pedestrian;
        }

        static void Figure(Builder b, string[] rows, Vector3 centre, int part)
        {
            float p = FigurePixel;
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < rows[r].Length; c++)
                {
                    if (rows[r][c] != 'X') continue;
                    // the head looks along +z: a viewer facing it has local +x on the left, so column 0 (the figure's left as drawn) is at +x
                    float x = (3 - c) * p, y = (5 - r) * p;
                    b.Quad(centre + new Vector3(x, y, 0.002f), p * 0.92f, part, true);
                }
        }

        /// <summary>Boxes and quads in the car shader's vertex format (red: part x 25; green 255: a pedestrian lamp).</summary>
        sealed class Builder
        {
            readonly List<Vector3> pos = new List<Vector3>(), nor = new List<Vector3>();
            readonly List<Color32> col = new List<Color32>();
            readonly List<int> tri = new List<int>();

            static Color32 Colour(int part, bool walker) => new Color32((byte)(part * 25), walker ? (byte)255 : (byte)0, 0, 255);

            void Face(Vector3 centre, Vector3 nrm, Vector3 u, Vector3 v, float hu, float hv, Color32 c)
            {
                int i = pos.Count;
                pos.Add(centre - u * hu - v * hv); pos.Add(centre + u * hu - v * hv); pos.Add(centre + u * hu + v * hv); pos.Add(centre - u * hu + v * hv);
                for (int k = 0; k < 4; k++) { nor.Add(nrm); col.Add(c); }
                // Unity's front is where Cross(first edge, second edge) points; Cross(u, v) is nrm here
                tri.Add(i); tri.Add(i + 1); tri.Add(i + 2); tri.Add(i); tri.Add(i + 2); tri.Add(i + 3);
            }

            public void Box(Vector3 c, Vector3 size, int part)
            {
                Vector3 h = size / 2;
                Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
                for (int a = 0; a < 3; a++)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector3 nrm = axes[a] * s, u = axes[(a + 1) % 3], v = axes[(a + 2) % 3];
                        if (s < 0) { var t = u; u = v; v = t; }
                        Face(c + nrm * Mathf.Abs(Vector3.Dot(h, axes[a])), nrm, u, v, Mathf.Abs(Vector3.Dot(h, u)), Mathf.Abs(Vector3.Dot(h, v)), Colour(part, false));
                    }
            }

            /// <summary>A square facing +z, <paramref name="size"/> on a side.</summary>
            public void Quad(Vector3 c, float size, int part, bool walker) =>
                Face(c, Vector3.forward, Vector3.right, Vector3.up, size / 2, size / 2, Colour(part, walker));

            /// <summary>An upright prism of <paramref name="sides"/> sides standing on <paramref name="foot"/>, with a cap.</summary>
            public void Cylinder(Vector3 foot, float radius, float height, int sides, int part)
            {
                var c = Colour(part, false);
                for (int k = 0; k < sides; k++)
                {
                    float a0 = k * Mathf.PI * 2 / sides, a1 = (k + 1) * Mathf.PI * 2 / sides, am = (a0 + a1) / 2;
                    var p0 = foot + new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)) * radius;
                    var p1 = foot + new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1)) * radius;
                    var nrm = new Vector3(Mathf.Cos(am), 0f, Mathf.Sin(am));
                    Face((p0 + p1) / 2 + Vector3.up * height / 2, nrm, Vector3.up, (p1 - p0).normalized, height / 2, (p1 - p0).magnitude / 2, c);
                }
                Face(foot + Vector3.up * height, Vector3.up, Vector3.forward, Vector3.right, radius, radius, c);
            }

            public Mesh Mesh(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(pos);
                mesh.SetNormals(nor);
                mesh.SetColors(col);
                mesh.SetTriangles(tri, 0);
                mesh.RecalculateBounds();
                // kept readable (a few hundred vertices): the tests read the lamp flags back
                mesh.UploadMeshData(false);
                return mesh;
            }
        }
    }
}
