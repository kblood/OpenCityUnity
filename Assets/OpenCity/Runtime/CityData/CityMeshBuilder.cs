using System;
using System.Collections.Generic;

namespace OpenCity.CityData
{
    /// <summary>What a collider surface is, for raycast measurements and footstep / tyre lookups (SurfaceTag at runtime).</summary>
    /// <summary>What a collider part is. <see cref="Canopy"/> (a bus shelter's roof plate) blocks only the on-foot camera: the importer puts
    /// it on the Ignore Raycast layer, which every ground probe, the NavMesh and the walkers leave out.</summary>
    public enum SurfaceKind { Ground = 0, Road = 1, Sidewalk = 2, Median = 3, Building = 4, Canopy = 5 }

    /// <summary>Engine-free mesh data in tile-local Unity space (left-handed; front faces wind clockwise seen from outside).</summary>
    public sealed class MeshPart
    {
        public readonly List<float> Positions = new List<float>();
        public readonly List<float> Normals = new List<float>();
        /// <summary>Triangle lists per material key, in first-use order.</summary>
        public readonly List<string> Keys = new List<string>();
        public readonly Dictionary<string, List<int>> Indices = new Dictionary<string, List<int>>(StringComparer.Ordinal);

        public int VertexCount => Positions.Count / 3;
        public int TriangleCount { get { int n = 0; foreach (var l in Indices.Values) n += l.Count / 3; return n; } }

        List<int> List(string key)
        {
            if (!Indices.TryGetValue(key, out var list)) { list = new List<int>(); Indices[key] = list; Keys.Add(key); }
            return list;
        }

        int Vertex(in V3 p, in V3 n)
        {
            Positions.Add((float)p.X); Positions.Add((float)p.Y); Positions.Add((float)p.Z);
            Normals.Add((float)n.X); Normals.Add((float)n.Y); Normals.Add((float)n.Z);
            return VertexCount - 1;
        }

        /// <summary>A rectangle centred at c spanning +-a and +-b, facing n (n need not be a x b; the winding follows n).</summary>
        public void Quad(string key, in V3 c, in V3 a, in V3 b, in V3 n)
        {
            var v0 = c - a - b; var v1 = c - a + b; var v2 = c + a + b; var v3 = c + a - b;
            int i0 = Vertex(v0, n), i1 = Vertex(v1, n), i2 = Vertex(v2, n), i3 = Vertex(v3, n);
            var list = List(key);
            // Unity: the front face's normal is cross(v1 - v0, v2 - v0).
            if (V3.Dot(V3.Cross(v1 - v0, v2 - v0), n) > 0) { list.Add(i0); list.Add(i1); list.Add(i2); list.Add(i0); list.Add(i2); list.Add(i3); }
            else { list.Add(i0); list.Add(i2); list.Add(i1); list.Add(i0); list.Add(i3); list.Add(i2); }
        }

        /// <summary>An oriented box: centre, half extents along the unit axes r, u, f; faces in <paramref name="faces"/> (Box* flags).</summary>
        public void Box(string key, in V3 c, in V3 r, in V3 u, in V3 f, double hx, double hy, double hz, int faces = AllFaces)
        {
            if ((faces & XPos) != 0) Quad(key, c + r * hx, u * hy, f * hz, r);
            if ((faces & XNeg) != 0) Quad(key, c - r * hx, u * hy, f * hz, -r);
            if ((faces & YPos) != 0) Quad(key, c + u * hy, r * hx, f * hz, u);
            if ((faces & YNeg) != 0) Quad(key, c - u * hy, r * hx, f * hz, -u);
            if ((faces & ZPos) != 0) Quad(key, c + f * hz, r * hx, u * hy, f);
            if ((faces & ZNeg) != 0) Quad(key, c - f * hz, r * hx, u * hy, -f);
        }

        public const int XPos = 1, XNeg = 2, YPos = 4, YNeg = 8, ZPos = 16, ZNeg = 32, AllFaces = 63, Sides = XPos | XNeg | ZPos | ZNeg;
    }

    public readonly struct V3
    {
        public readonly double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V3 operator +(in V3 a, in V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(in V3 a, in V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator -(in V3 a) => new V3(-a.X, -a.Y, -a.Z);
        public static V3 operator *(in V3 a, double s) => new V3(a.X * s, a.Y * s, a.Z * s);
        public static double Dot(in V3 a, in V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static V3 Cross(in V3 a, in V3 b) => new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static readonly V3 Right = new V3(1, 0, 0), Up = new V3(0, 1, 0), Forward = new V3(0, 0, 1);
    }

    /// <summary>The meshes of one tile: what is drawn (keyed by material) and what collides (one part per SurfaceKind).</summary>
    public sealed class TileMeshes
    {
        public readonly MeshPart Visual = new MeshPart();
        public readonly Dictionary<SurfaceKind, MeshPart> Colliders = new Dictionary<SurfaceKind, MeshPart>();
        public int BoxesDrawn, BoxesSolid;

        public MeshPart Collider(SurfaceKind kind)
        {
            if (!Colliders.TryGetValue(kind, out var part)) { part = new MeshPart(); Colliders[kind] = part; }
            return part;
        }
    }

    /// <summary>
    /// Builds a tile's road surfaces, kerbed islands (sidewalk blocks, edge bands, medians), painted flats and building massing
    /// (the export's boxes) as tile-local Unity meshes. Material keys: "road", "sidewalk", "kerb", "median", "ground" and
    /// "c:rrggbb" for a box or flat colour.
    /// </summary>
    public static class CityMeshBuilder
    {
        public const string Road = "road", Sidewalk = "sidewalk", Kerb = "kerb", Median = "median", Ground = "ground";
        /// <summary>The tile ground sits just under the road surface so gaps between export rectangles never show the void.</summary>
        public const double GroundY = -0.02;
        /// <summary>Paint and planting lift above the surface they lie on, against z-fighting.</summary>
        public const double FlatLift = 0.004;

        public static string ColourKey(int rgb) => rgb < 0 ? "c:808080" : "c:" + (rgb & 0xffffff).ToString("x6");

        public static TileMeshes Build(CityLayout layout, CityTile tile)
        {
            var m = new TileMeshes();
            var grid = layout.Grid;
            double curb = layout.Curb;
            CityPlacement.TileRoot(grid, tile.I, tile.J, out double rootX, out double rootZ);
            // A JS-frame point to tile-local Unity (doubles; MeshPart stores floats).
            V3 P(double jsX, double y, double jsZ) => new V3(-jsX - rootX, y, jsZ - rootZ);

            // Ground: the whole tile, under everything.
            var tb = tile.Bounds;
            var groundCentre = P(tb.CentreX, GroundY, tb.CentreZ);
            m.Visual.Quad(Ground, groundCentre, V3.Right * (tb.Width / 2), V3.Forward * (tb.Depth / 2), V3.Up);
            m.Collider(SurfaceKind.Ground).Quad(Ground, groundCentre, V3.Right * (tb.Width / 2), V3.Forward * (tb.Depth / 2), V3.Up);

            foreach (var r in tile.Roads)
            {
                var c = P((r.X0 + r.X1) / 2, 0, (r.Z0 + r.Z1) / 2);
                var a = V3.Right * (Math.Abs(r.X1 - r.X0) / 2); var b = V3.Forward * (Math.Abs(r.Z1 - r.Z0) / 2);
                m.Visual.Quad(Road, c, a, b, V3.Up);
                m.Collider(SurfaceKind.Road).Quad(Road, c, a, b, V3.Up);
            }

            foreach (var s in tile.Slabs)
            {
                string key = s.Kind == SlabRow.Median ? Median : Sidewalk;
                var kind = s.Kind == SlabRow.Median ? SurfaceKind.Median : SurfaceKind.Sidewalk;
                double hx = Math.Abs(s.X1 - s.X0) / 2, hz = Math.Abs(s.Z1 - s.Z0) / 2, hy = curb / 2;
                var c = P((s.X0 + s.X1) / 2, hy, (s.Z0 + s.Z1) / 2);
                m.Visual.Box(key, c, V3.Right, V3.Up, V3.Forward, hx, hy, hz, MeshPart.YPos);
                m.Visual.Box(Kerb, c, V3.Right, V3.Up, V3.Forward, hx, hy, hz, MeshPart.Sides);
                m.Collider(kind).Box(key, c, V3.Right, V3.Up, V3.Forward, hx, hy, hz, MeshPart.YPos | MeshPart.Sides);
            }

            foreach (var f in tile.Flats)
            {
                var c = P(f.X, f.Y + FlatLift, f.Z);
                m.Visual.Quad(ColourKey(f.Colour), c, V3.Right * (f.Width / 2), V3.Forward * (f.Depth / 2), V3.Up);
            }

            foreach (var box in tile.Boxes)
            {
                CityPlacement.BoxEuler(box.Yaw, box.Pitch, out float pitchDeg, out float yawDeg);
                Axes(pitchDeg, yawDeg, out var r, out var u, out var f);
                var c = P(box.X, box.Y, box.Z);
                double hx = box.Width / 2, hy = box.Height / 2, hz = box.Depth / 2;
                if (!box.IsHidden)
                {
                    m.Visual.Box(ColourKey(box.Colour), c, r, u, f, hx, hy, hz);
                    m.BoxesDrawn++;
                }
                // solid in the export, or a drawn kind the catalogue gives a body (a bus stop's pole and bench, a lounger)
                if (WorldObjects.TileBody(box, curb, out var body))
                {
                    m.Collider(SurfaceKind.Building).Box("building", P(body.X, body.Y, body.Z), r, u, f, hx, body.Height / 2, hz);
                    m.BoxesSolid++;
                }
                else if (IsShelterRoof(box)) m.Collider(SurfaceKind.Canopy).Box("canopy", c, r, u, f, hx, hy, hz);
            }
            return m;
        }

        /// <summary>
        /// A bus shelter's roof plate (GameSystems extensions/transit/shelter.js: 0.08 m thick, 1.91 m across, 4.44 m along, on the
        /// 2.42 m frame). The export draws it but does not make it solid, so the on-foot camera's boom went through it and a pitched-down
        /// camera sat over the roof looking at its top (play-04-car-door). It gets a <see cref="SurfaceKind.Canopy"/> collider: the camera
        /// stops under it, while the ground probes that cast down from above roof height (spawns, officers, parked cars) still find the
        /// pavement under it.
        /// </summary>
        public static bool IsShelterRoof(in BoxRow b)
        {
            static bool Is(double v, double want) => Math.Abs(v - want) < 0.01;
            return !b.IsHidden && Is(b.Height, 0.08) && Is(b.Width, 1.91) && Is(b.Depth, 4.44) && Math.Abs(b.Pitch) < 0.02;
        }

        /// <summary>The unit axes of Unity's Quaternion.Euler(pitch, yaw, 0) = Ry(yaw) * Rx(pitch), numerically.</summary>
        public static void Axes(double pitchDegrees, double yawDegrees, out V3 right, out V3 up, out V3 forward)
        {
            double p = pitchDegrees * Math.PI / 180, y = yawDegrees * Math.PI / 180;
            double cp = Math.Cos(p), sp = Math.Sin(p), cy = Math.Cos(y), sy = Math.Sin(y);
            // Rx(p): (1,0,0) -> (1,0,0); (0,1,0) -> (0,cp,sp); (0,0,1) -> (0,-sp,cp). Then Ry(y): (x,y,z) -> (x cy + z sy, y, -x sy + z cy).
            right = new V3(cy, 0, -sy);
            up = new V3(sp * sy, cp, sp * cy);
            forward = new V3(cp * sy, -sp, cp * cy);
        }
    }
}
