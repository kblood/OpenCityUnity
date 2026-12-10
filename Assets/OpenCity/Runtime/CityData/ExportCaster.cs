using System;
using System.Collections.Generic;

namespace OpenCity.CityData
{
    /// <summary>
    /// An analytic ray caster over the export rows themselves (JS frame): tile ground, road surfaces, kerbed slabs and solid boxes,
    /// the same set the importer turns into colliders. It answers CityMeasure without Unity, so the measurements can be checked
    /// against the export headless, and the Unity colliders can be checked against it.
    /// </summary>
    public sealed class ExportCaster
    {
        readonly struct Solid
        {
            public readonly V3 C, R, U, F;
            public readonly double Hx, Hy, Hz;
            public readonly SurfaceKind Kind;
            public readonly double MinX, MinZ, MaxX, MaxZ;

            public Solid(V3 c, V3 r, V3 u, V3 f, double hx, double hy, double hz, SurfaceKind kind)
            {
                C = c; R = r; U = u; F = f; Hx = hx; Hy = hy; Hz = hz; Kind = kind;
                double ex = Math.Abs(r.X) * hx + Math.Abs(u.X) * hy + Math.Abs(f.X) * hz;
                double ez = Math.Abs(r.Z) * hx + Math.Abs(u.Z) * hy + Math.Abs(f.Z) * hz;
                MinX = c.X - ex; MaxX = c.X + ex; MinZ = c.Z - ez; MaxZ = c.Z + ez;
            }
        }

        const double CellSize = 8;
        readonly List<Solid> solids = new List<Solid>();
        readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
        int[] stamp = Array.Empty<int>();
        int stampNow;

        public int Count => solids.Count;

        public void AddTile(CityLayout layout, CityTile tile)
        {
            double curb = layout.Curb;
            var tb = tile.Bounds;
            // Ground and road surfaces as thin slabs whose top is the surface.
            Add(new Solid(new V3(tb.CentreX, CityMeshBuilder.GroundY - 0.05, tb.CentreZ), V3.Right, V3.Up, V3.Forward, tb.Width / 2, 0.05, tb.Depth / 2, SurfaceKind.Ground));
            foreach (var r in tile.Roads)
                Add(new Solid(new V3((r.X0 + r.X1) / 2, -0.05, (r.Z0 + r.Z1) / 2), V3.Right, V3.Up, V3.Forward, Math.Abs(r.X1 - r.X0) / 2, 0.05, Math.Abs(r.Z1 - r.Z0) / 2, SurfaceKind.Road));
            foreach (var s in tile.Slabs)
                Add(new Solid(new V3((s.X0 + s.X1) / 2, curb / 2, (s.Z0 + s.Z1) / 2), V3.Right, V3.Up, V3.Forward, Math.Abs(s.X1 - s.X0) / 2, curb / 2, Math.Abs(s.Z1 - s.Z0) / 2,
                    s.Kind == SlabRow.Median ? SurfaceKind.Median : SurfaceKind.Sidewalk));
            foreach (var b in tile.Boxes)
            {
                if (!b.IsSolid) continue;
                // JS frame: three.js YXZ is Ry(yaw) * Rx(pitch), the same numeric product CityMeshBuilder.Axes builds.
                CityMeshBuilder.Axes(b.Pitch * 180 / Math.PI, b.Yaw * 180 / Math.PI, out var r, out var u, out var f);
                Add(new Solid(new V3(b.X, b.Y, b.Z), r, u, f, b.Width / 2, b.Height / 2, b.Depth / 2, SurfaceKind.Building));
            }
        }

        void Add(Solid s)
        {
            int index = solids.Count;
            solids.Add(s);
            for (int cx = Cell(s.MinX); cx <= Cell(s.MaxX); cx++)
                for (int cz = Cell(s.MinZ); cz <= Cell(s.MaxZ); cz++)
                {
                    long key = Key(cx, cz);
                    if (!cells.TryGetValue(key, out var list)) { list = new List<int>(); cells[key] = list; }
                    list.Add(index);
                }
        }

        static int Cell(double v) => (int)Math.Floor(v / CellSize);
        static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        /// <summary>CityRay over the added tiles. Only the cells the ray's ground-plane segment crosses are tested.</summary>
        public bool Cast(V3 o, V3 d, double max, out double distance, out SurfaceKind kind)
        {
            distance = double.PositiveInfinity;
            kind = SurfaceKind.Ground;
            if (stamp.Length < solids.Count) stamp = new int[solids.Count * 2];
            if (++stampNow == int.MaxValue) { Array.Clear(stamp, 0, stamp.Length); stampNow = 1; }
            double ex = o.X + d.X * max, ez = o.Z + d.Z * max;
            int x0 = Cell(Math.Min(o.X, ex)), x1 = Cell(Math.Max(o.X, ex)), z0 = Cell(Math.Min(o.Z, ez)), z1 = Cell(Math.Max(o.Z, ez));
            bool found = false;
            for (int cx = x0; cx <= x1; cx++)
                for (int cz = z0; cz <= z1; cz++)
                {
                    if (!cells.TryGetValue(Key(cx, cz), out var list)) continue;
                    foreach (int i in list)
                    {
                        if (stamp[i] == stampNow) continue;
                        stamp[i] = stampNow;
                        var s = solids[i];
                        if (Hit(s, o, d, max, out double t) && t < distance) { distance = t; kind = s.Kind; found = true; }
                    }
                }
            return found;
        }

        static bool Hit(in Solid s, in V3 o, in V3 d, double max, out double t)
        {
            t = 0;
            var p = o - s.C;
            double tmin = 0, tmax = max;
            if (!Slab(V3.Dot(p, s.R), V3.Dot(d, s.R), s.Hx, ref tmin, ref tmax)) return false;
            if (!Slab(V3.Dot(p, s.U), V3.Dot(d, s.U), s.Hy, ref tmin, ref tmax)) return false;
            if (!Slab(V3.Dot(p, s.F), V3.Dot(d, s.F), s.Hz, ref tmin, ref tmax)) return false;
            if (tmin <= 0) return false; // starts inside: Physics.Raycast ignores the collider it starts in
            t = tmin;
            return true;
        }

        static bool Slab(double p, double d, double h, ref double tmin, ref double tmax)
        {
            if (Math.Abs(d) < 1e-12) return Math.Abs(p) <= h;
            double a = (-h - p) / d, b = (h - p) / d;
            if (a > b) { double x = a; a = b; b = x; }
            if (a > tmin) tmin = a;
            if (b < tmax) tmax = b;
            return tmin <= tmax;
        }
    }
}
