using System;
using System.Collections.Generic;

namespace OpenCity.CityData
{
    /// <summary>
    /// The catalogue check on a tile's boxes: what is drawn where a car or a walker can reach it is solid, stands against something
    /// solid, or is a kind whose row says why it has no body. Engine-free, so the dotnet and the EditMode tests share it.
    /// </summary>
    public static class WorldObjectAudit
    {
        /// <summary>A drawn box this near something solid is trim on it (m): a car or walker meets the solid first or with it.</summary>
        public const double Trim = 0.25;
        const double Cell = 8;

        /// <summary>The faults of <paramref name="tile"/>, one line each: the shape, the tile and the place (browser frame).</summary>
        public static List<string> Boxes(CityTile tile, double ground, out int reachable, Dictionary<string, int> kinds = null)
        {
            var bodies = new Dictionary<(int, int), List<BoxRow>>();
            foreach (var b in tile.Boxes)
            {
                if (!WorldObjects.TileBody(b, ground, out var body)) continue;
                double r = Math.Sqrt(body.Width * body.Width + body.Depth * body.Depth) / 2 + Trim;
                for (int i = Of(body.X - r); i <= Of(body.X + r); i++)
                    for (int j = Of(body.Z - r); j <= Of(body.Z + r); j++)
                    {
                        if (!bodies.TryGetValue((i, j), out var list)) bodies[(i, j)] = list = new List<BoxRow>();
                        list.Add(body);
                    }
            }

            var faults = new List<string>();
            reachable = 0;
            foreach (var b in tile.Boxes)
            {
                double lo = Math.Max(b.Y - b.Height / 2, ground + WorldObjects.ReachLow - 0.15), hi = Math.Min(b.Y + b.Height / 2, ground + WorldObjects.ReachHigh - 0.15);
                var kind = WorldObjects.OfBox(b);
                if (kind != null && kinds != null) kinds[kind.Name] = kinds.TryGetValue(kind.Name, out int n) ? n + 1 : 1;
                if (b.IsSolid || b.IsHidden || hi <= lo) continue;
                reachable++;
                if (kind != null) continue; // its row gives it a body (TileBody) or says why it has none
                if (Covered(b, (lo + hi) / 2, bodies)) continue;
                faults.Add(FormattableString.Invariant(
                    $"uncatalogued shape {b.Width:0.00} x {b.Height:0.00} x {b.Depth:0.00} m in tile {tile.Key} at ({b.X:0.0}, {b.Y:0.0}, {b.Z:0.0}): drawn in reach, not solid and no solid behind it"));
            }
            return faults;
        }

        /// <summary>Is every part of the box's footprint within <see cref="Trim"/> of a body at height <paramref name="y"/>?</summary>
        static bool Covered(in BoxRow b, double y, Dictionary<(int, int), List<BoxRow>> bodies)
        {
            double c = Math.Cos(b.Yaw), s = Math.Sin(b.Yaw);
            int nx = Math.Max(1, (int)Math.Ceiling(b.Width / 0.3)), nz = Math.Max(1, (int)Math.Ceiling(b.Depth / 0.3));
            for (int i = 0; i <= nx; i++)
                for (int k = 0; k <= nz; k++)
                {
                    double lx = b.Width * ((double)i / nx - 0.5), lz = b.Depth * ((double)k / nz - 0.5);
                    double x = b.X + lx * c + lz * s, z = b.Z - lx * s + lz * c;
                    bool hit = false;
                    if (bodies.TryGetValue((Of(x), Of(z)), out var list))
                        foreach (var o in list) if (Near(o, x, y, z)) { hit = true; break; }
                    if (!hit) return false;
                }
            return true;
        }

        static bool Near(in BoxRow o, double x, double y, double z)
        {
            double c = Math.Cos(o.Yaw), s = Math.Sin(o.Yaw), dx = x - o.X, dy = y - o.Y, dz = z - o.Z;
            double lx = dx * c - dz * s, lz = dx * s + dz * c;
            if (o.Pitch != 0)
            {
                // three.js order YXZ: undo the pitch about the box's own x
                double cp = Math.Cos(o.Pitch), sp = Math.Sin(o.Pitch);
                (dy, lz) = (dy * cp + lz * sp, -dy * sp + lz * cp);
            }
            return Math.Abs(lx) <= o.Width / 2 + Trim && Math.Abs(dy) <= o.Height / 2 + Trim && Math.Abs(lz) <= o.Depth / 2 + Trim;
        }

        static int Of(double v) => (int)Math.Floor(v / Cell);
    }
}
