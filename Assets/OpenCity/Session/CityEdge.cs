using System.Collections.Generic;
using System.Linq;
using OpenCity.City;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Where the imported city ends. Unity has Ledger Heights and the ring of tiles round it (CityImporter); the streets, and the traffic's
    /// lanes, go on past that into the far skyline, where there is no ground to stand on. The outline of the tiles is closed to the
    /// player and the vehicles, and a line on the HUD says so in time to turn or stop.
    /// </summary>
    public sealed class CityEdge
    {
        public const string Notice = "The city ends here";
        /// <summary>How far in from the outline the way is closed (m), and the wall's height and thickness.</summary>
        public const float Inset = 1f, Height = 60f, Thick = 4f;
        /// <summary>The notice comes up this near (m), and this many seconds before one arrives.</summary>
        public const float NearM = 20f, NearSeconds = 3.5f;

        /// <summary>One side of a tile with no tile beyond it, JS frame; (NX, NZ) points out of the city.</summary>
        public readonly struct Side
        {
            public readonly double X0, Z0, X1, Z1, NX, NZ;
            public Side(double x0, double z0, double x1, double z1, double nx, double nz) { X0 = x0; Z0 = z0; X1 = x1; Z1 = z1; NX = nx; NZ = nz; }
        }

        public readonly List<Side> Sides = new List<Side>();

        public CityEdge(IEnumerable<CityManifest.Tile> tiles)
        {
            var all = tiles.ToList();
            var there = new HashSet<(int, int)>(all.Select(t => (t.i, t.j)));
            foreach (var t in all)
            {
                if (!there.Contains((t.i - 1, t.j))) Sides.Add(new Side(t.minX, t.minZ, t.minX, t.maxZ, -1, 0));
                if (!there.Contains((t.i + 1, t.j))) Sides.Add(new Side(t.maxX, t.minZ, t.maxX, t.maxZ, 1, 0));
                if (!there.Contains((t.i, t.j - 1))) Sides.Add(new Side(t.minX, t.minZ, t.maxX, t.minZ, 0, -1));
                if (!there.Contains((t.i, t.j + 1))) Sides.Add(new Side(t.minX, t.maxZ, t.maxX, t.maxZ, 0, 1));
            }
        }

        /// <summary>The walls, under one root object of the scene (the floating origin moves it like any other).</summary>
        public GameObject Build(FloatingOrigin origin)
        {
            var root = new GameObject("City edge") { layer = 2 }; // Ignore Raycast: it stops bodies, no camera sweep, wheel or ground ray meets it
            root.transform.position = origin.ToEngine(0, 0, 0);
            foreach (var s in Sides)
            {
                double cx = (s.X0 + s.X1) / 2 + s.NX * (Thick / 2 - Inset), cz = (s.Z0 + s.Z1) / 2 + s.NZ * (Thick / 2 - Inset);
                var go = new GameObject("Side") { layer = 2 };
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = new Vector3((float)-cx, Height / 2 - 5f, (float)cz);
                float length = (float)(System.Math.Abs(s.X1 - s.X0) + System.Math.Abs(s.Z1 - s.Z0)) + Thick;
                go.AddComponent<BoxCollider>().size = s.NX != 0 ? new Vector3(Thick, Height, length) : new Vector3(length, Height, Thick);
            }
            return root;
        }

        /// <summary>Metres from a JS point to the closed way, negative beyond it; (<paramref name="nx"/>, <paramref name="nz"/>) points out there.</summary>
        public double Distance(double x, double z, out double nx, out double nz)
        {
            double best = double.PositiveInfinity;
            nx = nz = 0;
            foreach (var s in Sides)
            {
                double along = s.NX != 0 ? Gap(z, s.Z0, s.Z1) : Gap(x, s.X0, s.X1);
                double to = s.NX != 0 ? (s.X0 - x) * s.NX - Inset : (s.Z0 - z) * s.NZ - Inset;
                double d = along <= 0 ? to : System.Math.Sqrt(along * along + to * to);
                if (along > 0 && to < 0) continue; // past this side's line but not behind it
                if (d >= best) continue;
                best = d; nx = s.NX; nz = s.NZ;
            }
            return best;
        }

        static double Gap(double v, double a, double b) => v < a ? a - v : v > b ? v - b : 0;

        /// <summary>Whether somebody at (x, z) who moves at (vx, vz) m/s is to be told, JS frame.</summary>
        public bool Near(double x, double z, double vx, double vz)
        {
            double d = Distance(x, z, out double nx, out double nz), toward = vx * nx + vz * nz;
            return d < NearM || toward > 0 && d < toward * NearSeconds;
        }
    }
}
