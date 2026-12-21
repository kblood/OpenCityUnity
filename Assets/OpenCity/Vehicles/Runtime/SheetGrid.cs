using System;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Which cells of a coarse grid a triangle sheet passes through (lane test-diet). A mesh collider that is not convex has no
    /// inside: something touches it only where it touches a triangle. So a capsule near no marked cell cannot overlap the sheet, and
    /// <see cref="CarOverlapProbe"/> need not ask the physics engine. Conservative on purpose: a cell is marked when the triangle's
    /// box and plane both pass through it, so "no" is certain and "maybe" still has to be measured.
    /// </summary>
    public sealed class SheetGrid
    {
        public const float DefaultCell = 0.04f;
        const float Slack = 1e-3f;

        readonly Vector3 min;
        readonly float cell;
        readonly int nx, ny, nz;
        readonly bool[] marked;

        public SheetGrid(Vector3[] vertices, int[] triangles, float cell = DefaultCell)
        {
            this.cell = cell;
            if (triangles.Length < 3) { marked = Array.Empty<bool>(); return; }
            Vector3 lo = vertices[triangles[0]], hi = lo;
            foreach (int i in triangles) { lo = Vector3.Min(lo, vertices[i]); hi = Vector3.Max(hi, vertices[i]); }
            min = lo - Vector3.one * (2f * Slack);
            Vector3 size = hi - min;
            nx = Mathf.FloorToInt((size.x + 2f * Slack) / cell) + 1;
            ny = Mathf.FloorToInt((size.y + 2f * Slack) / cell) + 1;
            nz = Mathf.FloorToInt((size.z + 2f * Slack) / cell) + 1;
            marked = new bool[nx * ny * nz];
            for (int i = 0; i + 2 < triangles.Length; i += 3) Mark(vertices[triangles[i]], vertices[triangles[i + 1]], vertices[triangles[i + 2]]);
        }

        static int Clamp(int v, int n) => v < 0 ? 0 : v >= n ? n - 1 : v;

        void Mark(Vector3 a, Vector3 b, Vector3 c)
        {
            a -= min; b -= min; c -= min;
            int x0 = Clamp((int)((Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - Slack) / cell), nx), x1 = Clamp((int)((Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + Slack) / cell), nx);
            int y0 = Clamp((int)((Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - Slack) / cell), ny), y1 = Clamp((int)((Mathf.Max(a.y, Mathf.Max(b.y, c.y)) + Slack) / cell), ny);
            int z0 = Clamp((int)((Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - Slack) / cell), nz), z1 = Clamp((int)((Mathf.Max(a.z, Mathf.Max(b.z, c.z)) + Slack) / cell), nz);
            Vector3 n = Vector3.Cross(b - a, c - a).normalized; // zero for a sliver: every cell of its box is marked
            float d = Vector3.Dot(n, a), half = cell * 0.5f, reach = half * (Mathf.Abs(n.x) + Mathf.Abs(n.y) + Mathf.Abs(n.z)) + Slack;
            for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                {
                    int row = (z * ny + y) * nx;
                    float yz = n.y * (y * cell + half) + n.z * (z * cell + half) - d;
                    for (int x = x0; x <= x1; x++)
                        if (Mathf.Abs(n.x * (x * cell + half) + yz) <= reach) marked[row + x] = true;
                }
        }

        /// <summary>Could a capsule from <paramref name="a"/> to <paramref name="b"/> (the sheet's own frame) touch it? False is certain.</summary>
        public bool MayTouch(Vector3 a, Vector3 b, float radius)
        {
            if (marked.Length == 0) return false;
            a -= min; b -= min;
            float r = radius + Slack;
            int x0 = Mathf.FloorToInt((Mathf.Min(a.x, b.x) - r) / cell), x1 = Mathf.FloorToInt((Mathf.Max(a.x, b.x) + r) / cell);
            int y0 = Mathf.FloorToInt((Mathf.Min(a.y, b.y) - r) / cell), y1 = Mathf.FloorToInt((Mathf.Max(a.y, b.y) + r) / cell);
            int z0 = Mathf.FloorToInt((Mathf.Min(a.z, b.z) - r) / cell), z1 = Mathf.FloorToInt((Mathf.Max(a.z, b.z) + r) / cell);
            if (x1 < 0 || y1 < 0 || z1 < 0 || x0 >= nx || y0 >= ny || z0 >= nz) return false;
            x0 = Clamp(x0, nx); x1 = Clamp(x1, nx); y0 = Clamp(y0, ny); y1 = Clamp(y1, ny); z0 = Clamp(z0, nz); z1 = Clamp(z1, nz);
            // the cell's far corner is half a diagonal from its centre
            float half = cell * 0.5f, reach = r + half * 1.7321f, reach2 = reach * reach;
            Vector3 ab = b - a;
            float len2 = Vector3.Dot(ab, ab);
            for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                {
                    int row = (z * ny + y) * nx;
                    for (int x = x0; x <= x1; x++)
                    {
                        if (!marked[row + x]) continue;
                        float px = x * cell + half - a.x, py = y * cell + half - a.y, pz = z * cell + half - a.z;
                        float t = len2 > 1e-10f ? (px * ab.x + py * ab.y + pz * ab.z) / len2 : 0f;
                        t = t < 0f ? 0f : t > 1f ? 1f : t;
                        px -= ab.x * t; py -= ab.y * t; pz -= ab.z * t;
                        if (px * px + py * py + pz * pz <= reach2) return true;
                    }
                }
            return false;
        }
    }
}
