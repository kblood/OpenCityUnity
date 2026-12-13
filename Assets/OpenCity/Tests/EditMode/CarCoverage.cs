using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace OpenCity.Tests
{
    /// <summary>
    /// Finds a panel a car mesh lost. A reference file (tools/traffic/reference, written by tools/traffic/export-cars.mjs) holds what the
    /// full model shows in nine orthographic views, as a depth and a part id per 2 cm pixel. Judge() draws a mesh into the same views with
    /// its back faces culled, as Unity draws it, and counts the pixels where the full model is solid but the mesh shows nothing, something
    /// more than 8 cm behind, or another part inside a uniform area. A missing door, a door that only exists as its inner face and a door
    /// painted as trim all show up; an outline that moved by a pixel or two does not. A slit along such an outline is narrower than that, so the
    /// pixels where the mesh shows nothing at all well inside the model's silhouette are also counted on their own (ThroughCm2). Port of compareCoverage in GameSystems
    /// tools/lod/lib/coverage.mjs, where the limits and the file format come from. No engine types, so the dotnet tests compile it too.
    /// </summary>
    public sealed class CarCoverage
    {
        public struct Result
        {
            public string View;
            public int Judged, Lost;
            /// <summary>Lost pixels in per cent of the judged ones, and the largest connected lost piece.</summary>
            public double LostPct, LargestCm2;
            /// <summary>How much of the background the view shows through the car.</summary>
            public double ThroughCm2;
            public override string ToString() => $"{View}: {LostPct:0.00} % lost, largest piece {LargestCm2:0} cm2, see-through {ThroughCm2:0} cm2";
        }

        sealed class View
        {
            public string Name;
            public float[] Right, Up, Back;
            public float MetresPerPixel, OriginX, OriginY;
            public int Width, Height;
            public float[] Depth;
            public byte[] Part;
        }

        const double DepthM = 0.08, StepM = 0.05;
        const int EdgePx = 2;
        const byte Nothing = 255;
        readonly List<View> views = new List<View>();
        public int Views => views.Count;

        public static CarCoverage Read(string path)
        {
            byte[] file = File.ReadAllBytes(path);
            if (file.Length < 8 || System.Text.Encoding.ASCII.GetString(file, 0, 6) != "GSCOV1") throw new InvalidDataException(path + " is not a GSCOV1 reference");
            var raw = new MemoryStream();
            using (var packed = new DeflateStream(new MemoryStream(file, 8, file.Length - 8), CompressionMode.Decompress)) packed.CopyTo(raw);
            raw.Position = 0;
            var result = new CarCoverage();
            using (var r = new BinaryReader(raw))
            {
                float[] Vec() => new[] { r.ReadSingle(), r.ReadSingle(), r.ReadSingle() };
                for (uint n = r.ReadUInt32(); n > 0; n--)
                {
                    var v = new View { Name = System.Text.Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte())), Right = Vec(), Up = Vec(), Back = Vec(), MetresPerPixel = r.ReadSingle(), OriginX = r.ReadSingle(), OriginY = r.ReadSingle() };
                    float from = r.ReadSingle(), step = r.ReadSingle();
                    v.Width = r.ReadUInt16(); v.Height = r.ReadUInt16();
                    v.Depth = new float[v.Width * v.Height];
                    ushort value = 0;
                    for (int i = 0; i < v.Depth.Length; i++) { value = unchecked((ushort)(value + r.ReadUInt16())); v.Depth[i] = value == 0 ? float.NegativeInfinity : from + (value - 1) * step; }
                    v.Part = r.ReadBytes(v.Depth.Length);
                    result.views.Add(v);
                }
            }
            return result;
        }

        /// <summary>
        /// The mesh in every view. Positions are three floats a vertex in the OpenCity frame (right-handed), triangles counter-clockwise from
        /// the front, a part id per vertex (the first corner's counts).
        /// </summary>
        public List<Result> Judge(float[] position, int[] index, byte[] part)
        {
            var results = new List<Result>();
            foreach (var v in views) results.Add(Judge(v, position, index, part));
            return results;
        }

        /// <summary>The worst view's share, the largest piece and the most see-through of any view.</summary>
        public static (double LostPct, double LargestCm2, double ThroughCm2) Worst(List<Result> results)
        {
            double pct = 0, piece = 0, through = 0;
            foreach (var r in results) { pct = Math.Max(pct, r.LostPct); piece = Math.Max(piece, r.LargestCm2); through = Math.Max(through, r.ThroughCm2); }
            return (pct, piece, through);
        }

        static Result Judge(View v, float[] position, int[] index, byte[] part)
        {
            int w = v.Width, h = v.Height, judged = 0, count = 0, through = 0;
            var depth = new float[w * h];
            var shown = new int[w * h];
            Draw(v, position, index, depth, shown);
            var lost = new bool[w * h];
            for (int y = EdgePx; y < h - EdgePx; y++)
                for (int x = EdgePx; x < w - EdgePx; x++)
                {
                    int i = y * w + x;
                    if (v.Part[i] == Nothing) continue;
                    int t = shown[i];
                    if (t < 0 && Within(v, i)) through++;
                    if (!Flat(v, i, out bool uniform)) continue;
                    judged++;
                    if (t >= 0 && depth[i] >= v.Depth[i] - DepthM && !(uniform && part[index[t * 3]] != v.Part[i])) continue;
                    lost[i] = true;
                    count++;
                }
            double cm2 = v.MetresPerPixel * v.MetresPerPixel * 1e4;
            return new Result { View = v.Name, Judged = judged, Lost = count, LostPct = judged == 0 ? 0 : 100.0 * count / judged, LargestCm2 = LargestPiece(lost, w, h) * cm2, ThroughCm2 = through * cm2 };
        }

        /// <summary>False within two pixels of the background.</summary>
        static bool Within(View v, int i)
        {
            for (int dy = -EdgePx; dy <= EdgePx; dy++)
                for (int dx = -EdgePx; dx <= EdgePx; dx++)
                    if (v.Part[i + dy * v.Width + dx] == Nothing) return false;
            return true;
        }

        /// <summary>False within two pixels of the model's outline or of a step in its depth; uniform when those pixels are all one part.</summary>
        static bool Flat(View v, int i, out bool uniform)
        {
            uniform = true;
            for (int dy = -EdgePx; dy <= EdgePx; dy++)
                for (int dx = -EdgePx; dx <= EdgePx; dx++)
                {
                    int j = i + dy * v.Width + dx;
                    if (v.Part[j] == Nothing || Math.Abs(v.Depth[j] - v.Depth[i]) > StepM * (Math.Abs(dx) + Math.Abs(dy))) return false;
                    if (v.Part[j] != v.Part[i]) uniform = false;
                }
            return true;
        }

        static void Draw(View v, float[] p, int[] index, float[] depth, int[] shown)
        {
            for (int i = 0; i < depth.Length; i++) { depth[i] = float.NegativeInfinity; shown[i] = -1; }
            double k = 1.0 / v.MetresPerPixel;
            double Along(float[] axis, int o) => (double)p[o] * axis[0] + (double)p[o + 1] * axis[1] + (double)p[o + 2] * axis[2];
            for (int t = 0; t < index.Length / 3; t++)
            {
                int a = index[t * 3] * 3, b = index[t * 3 + 1] * 3, c = index[t * 3 + 2] * 3;
                double ax = (Along(v.Right, a) - v.OriginX) * k, ay = (v.OriginY - Along(v.Up, a)) * k;
                double bx = (Along(v.Right, b) - v.OriginX) * k, by = (v.OriginY - Along(v.Up, b)) * k;
                double cx = (Along(v.Right, c) - v.OriginX) * k, cy = (v.OriginY - Along(v.Up, c)) * k;
                double area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax); // y runs down, so a front face is negative
                if (!(area < 0)) continue; // culled
                int x0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ax, Math.Min(bx, cx)) - 0.5)), x1 = Math.Min(v.Width - 1, (int)Math.Floor(Math.Max(ax, Math.Max(bx, cx)) - 0.5));
                int y0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ay, Math.Min(by, cy)) - 0.5)), y1 = Math.Min(v.Height - 1, (int)Math.Floor(Math.Max(ay, Math.Max(by, cy)) - 0.5));
                double az = Along(v.Back, a), bz = Along(v.Back, b), cz = Along(v.Back, c);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        double px = x + 0.5, py = y + 0.5;
                        double w0 = ((bx - px) * (cy - py) - (by - py) * (cx - px)) / area, w1 = ((cx - px) * (ay - py) - (cy - py) * (ax - px)) / area, w2 = 1 - w0 - w1;
                        if (w0 < -1e-9 || w1 < -1e-9 || w2 < -1e-9) continue;
                        double z = w0 * az + w1 * bz + w2 * cz;
                        int i = y * v.Width + x;
                        if (z > depth[i]) { depth[i] = (float)z; shown[i] = t; }
                    }
            }
        }

        static int LargestPiece(bool[] lost, int w, int h)
        {
            int best = 0;
            var stack = new Stack<int>();
            void Visit(int i) { if (lost[i]) { lost[i] = false; stack.Push(i); } }
            for (int s = 0; s < lost.Length; s++)
            {
                int n = 0;
                Visit(s);
                while (stack.Count > 0)
                {
                    int i = stack.Pop(), x = i % w;
                    n++;
                    if (x > 0) Visit(i - 1);
                    if (x < w - 1) Visit(i + 1);
                    if (i >= w) Visit(i - w);
                    if (i + w < lost.Length) Visit(i + w);
                }
                best = Math.Max(best, n);
            }
            return best;
        }
    }
}
