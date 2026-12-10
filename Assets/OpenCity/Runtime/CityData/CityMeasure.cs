using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenCity.CityData
{
    /// <summary>
    /// A ray query against the built city, in the export's JS frame: origin and unit direction in, distance and the surface kind
    /// hit out. The Unity side answers it with Physics.Raycast on the imported colliders; the dotnet tests with an analytic caster
    /// over the export rows (ExportCaster).
    /// </summary>
    public delegate bool CityRay(V3 origin, V3 direction, double maxDistance, out double distance, out SurfaceKind kind);

    public sealed class RoadWidthSample
    {
        public string Street, Class;
        public double X, Z, Measured, Expected;
        public double Error => Math.Abs(Measured - Expected) / Expected;
        public override string ToString() => $"{Street} ({Class}) at {X:0.0},{Z:0.0}: {Measured:0.000} m vs {Expected:0.000} m ({Error * 100:0.00}%)";
    }

    public sealed class StoreySample
    {
        public string Site;
        /// <summary>Storey index (1 = the storey above the ground storey) whose height was measured.</summary>
        public int Storey;
        public double Measured, Expected;
        public double Error => Math.Abs(Measured - Expected) / Expected;
    }

    public sealed class BuildingHeight
    {
        public string Site;
        public double Measured, Expected, StoreySum;
        public double Error => Math.Abs(Measured - Expected) / Expected;
    }

    /// <summary>
    /// Measures the built city the way a player would see it: kerb-to-kerb road widths by casting down across each street,
    /// storey heights by casting at a facade bottom to top, building heights by casting down on the roof.
    /// </summary>
    public static class CityMeasure
    {
        /// <summary>
        /// Kerb-to-kerb width across every street of <paramref name="area"/>, sampled every <paramref name="spacing"/> metres along
        /// its centre line. A sample counts only when both kerbs are found within half the right-of-way (so samples inside a
        /// junction, where there is no kerb, drop out).
        /// </summary>
        public static List<RoadWidthSample> RoadWidths(CityLayout layout, Rect2 area, CityRay ray, double spacing = 8, double step = 0.05)
        {
            var samples = new List<RoadWidthSample>();
            foreach (var street in layout.Streets)
            {
                if (!layout.Profiles.TryGetValue(street.Class, out var profile)) continue;
                double len = Math.Sqrt((street.X1 - street.X0) * (street.X1 - street.X0) + (street.Z1 - street.Z0) * (street.Z1 - street.Z0));
                if (len < 1) continue;
                double ux = (street.X1 - street.X0) / len, uz = (street.Z1 - street.Z0) / len;
                // Perpendicular, in the ground plane.
                double px = -uz, pz = ux;
                for (double t = spacing / 2; t < len; t += spacing)
                {
                    double x = street.X0 + ux * t, z = street.Z0 + uz * t;
                    if (!area.Contains(x, z)) continue;
                    double reach = profile.RightOfWay / 2;
                    double left = Kerb(ray, x, z, px, pz, reach, step), right = Kerb(ray, x, z, -px, -pz, reach, step);
                    if (double.IsNaN(left) || double.IsNaN(right)) continue;
                    samples.Add(new RoadWidthSample { Street = street.Id, Class = street.Class, X = x, Z = z, Measured = left + right, Expected = profile.KerbToKerb });
                }
            }
            return samples;
        }

        /// <summary>Distance from (x, z) along (dx, dz) to the first kerb: where the surface under a downward ray stops being road
        /// or median. NaN when the walk leaves through anything but a raised sidewalk, or never leaves the road within reach.</summary>
        static double Kerb(CityRay ray, double x, double z, double dx, double dz, double reach, double step)
        {
            SurfaceKind Under(double s, out bool hit)
            {
                hit = ray(new V3(x + dx * s, 20, z + dz * s), new V3(0, -1, 0), 40, out _, out var kind);
                return kind;
            }
            bool IsCarriageway(SurfaceKind k) => k == SurfaceKind.Road || k == SurfaceKind.Median;
            var start = Under(0, out bool h0);
            if (!h0 || !IsCarriageway(start)) return double.NaN;
            double inside = 0;
            for (double s = step; s <= reach; s += step)
            {
                var k = Under(s, out bool hit);
                if (hit && IsCarriageway(k)) { inside = s; continue; }
                if (!hit || k != SurfaceKind.Sidewalk) return double.NaN;
                double lo = inside, hi = s;
                while (hi - lo > 0.0005)
                {
                    double mid = (lo + hi) / 2;
                    var km = Under(mid, out bool hm);
                    if (hm && IsCarriageway(km)) lo = mid; else hi = mid;
                }
                return (lo + hi) / 2;
            }
            return double.NaN;
        }

        /// <summary>
        /// Storey heights of a site with a storey list, measured on its facade: a column of horizontal rays from outside the lot,
        /// bottom to top, sees the spandrel bands (near) and the glazing (far or nothing) alternate once per storey; the spacing of
        /// consecutive band tops is a storey height. Tries each of the four sides at a few columns and keeps the side whose bands
        /// line up with the most storeys.
        /// </summary>
        public static List<StoreySample> StoreyHeights(CitySite site, double baseY, CityRay ray, double step = 0.02)
        {
            var best = new List<StoreySample>();
            if (site.Storeys.Length < 2) return best;
            var floors = new double[site.Storeys.Length + 1];
            floors[0] = baseY;
            for (int k = 0; k < site.Storeys.Length; k++) floors[k + 1] = floors[k] + site.Storeys[k];
            var b = site.Bounds;
            var sides = new (double ox, double oz, double dx, double dz, double alongX, double alongZ, double span)[]
            {
                (0, b.MaxZ + 2, 0, -1, 1, 0, b.Width), (0, b.MinZ - 2, 0, 1, 1, 0, b.Width),
                (b.MaxX + 2, 0, -1, 0, 0, 1, b.Depth), (b.MinX - 2, 0, 1, 0, 0, 1, b.Depth),
            };
            foreach (var side in sides)
            {
                foreach (double frac in new[] { 0.5 + 0.0617, 0.5 - 0.1883, 0.5 + 0.2311 })
                {
                    double ox = side.dx != 0 ? side.ox : b.MinX + b.Width * frac;
                    double oz = side.dz != 0 ? side.oz : b.MinZ + b.Depth * frac;
                    var tops = BandTops(ray, ox, oz, side.dx, side.dz, baseY, floors[floors.Length - 1] + 1, step, Math.Max(b.Width, b.Depth) + 4);
                    var samples = Match(site, floors, tops);
                    if (samples.Count > best.Count) best = samples;
                }
            }
            return best;
        }

        /// <summary>The y of each top edge of a near band in a column scan (near = within 0.25 m of the closest hit within 4 m in y).</summary>
        static List<double> BandTops(CityRay ray, double x, double z, double dx, double dz, double y0, double y1, double step, double reach)
        {
            int n = (int)Math.Ceiling((y1 - y0) / step) + 1;
            var dist = new double[n];
            for (int i = 0; i < n; i++)
            {
                double y = y0 + i * step;
                dist[i] = ray(new V3(x, y, z), new V3(dx, 0, dz), reach, out double d, out _) ? d : double.PositiveInfinity;
            }
            int w = (int)Math.Round(4 / step);
            var near = new bool[n];
            for (int i = 0; i < n; i++)
            {
                double min = double.PositiveInfinity;
                for (int k = Math.Max(0, i - w); k <= Math.Min(n - 1, i + w); k++) min = Math.Min(min, dist[k]);
                near[i] = !double.IsInfinity(dist[i]) && dist[i] <= min + 0.25;
            }
            var tops = new List<double>();
            for (int i = 0; i + 1 < n; i++) if (near[i] && !near[i + 1]) tops.Add(y0 + (i + 0.5) * step);
            return tops;
        }

        /// <summary>
        /// Pairs consecutive band tops with storeys: the offset of the band top above its floor (the sill) is taken from the first
        /// top above the ground storey; a top belongs to storey k when it lies within 0.3 m of floor k plus that offset.
        /// </summary>
        static List<StoreySample> Match(CitySite site, double[] floors, List<double> tops)
        {
            var result = new List<StoreySample>();
            var first = tops.FirstOrDefault(t => t > floors[1]);
            if (first == 0) return result;
            double sill = first - floors[1];
            if (sill < 0 || sill > site.Storeys[1]) return result;
            var at = new double?[floors.Length];
            foreach (double t in tops)
                for (int k = 1; k < floors.Length - 1; k++)
                    if (Math.Abs(t - (floors[k] + sill)) < 0.3) at[k] = t;
            for (int k = 1; k + 1 < floors.Length - 1; k++)
                if (at[k].HasValue && at[k + 1].HasValue)
                    result.Add(new StoreySample { Site = site.Id, Storey = k, Measured = at[k + 1].Value - at[k].Value, Expected = site.Storeys[k] });
            return result;
        }

        /// <summary>Roof height above <paramref name="baseY"/> by casting down at the lot centre (the tallest part of a stepped tower).</summary>
        public static BuildingHeight Height(CitySite site, double baseY, CityRay ray)
        {
            double top = baseY + site.Height + 50;
            double best = double.NaN;
            var b = site.Bounds;
            for (int ix = 1; ix < 8; ix++)
                for (int iz = 1; iz < 8; iz++)
                {
                    double x = b.MinX + b.Width * ix / 8, z = b.MinZ + b.Depth * iz / 8;
                    if (ray(new V3(x, top, z), new V3(0, -1, 0), top + 10, out double d, out var kind) && kind == SurfaceKind.Building)
                    {
                        double y = top - d;
                        if (double.IsNaN(best) || y > best) best = y;
                    }
                }
            return new BuildingHeight { Site = site.Id, Measured = best - baseY, Expected = site.Height, StoreySum = site.Storeys.Sum() };
        }
    }
}
