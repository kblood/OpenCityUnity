using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// Finds steps in the ground on the player's way. A probe casts rays down along a line through the player (1.2 m behind to
    /// 1.6 m ahead, along the heading) and cuts the height profile at every riser: a jump of 6 to 45 cm between two samples
    /// whose ground faces up. Each riser is refined by bisection to under a centimetre, on the line and 15 cm to each side, which
    /// gives a world-space edge: a point, the horizontal normal across it (pointing along the probe line) and the ground height
    /// before and after it. Two or more risers in a row of the same sign, 18 to 60 cm apart, are a flight of stairs: FootIK
    /// plans footholds on its treads and the motor slows to a stair gait. A single riser (a kerb) is an edge that the feet keep
    /// their soles above. Cost: 4 rays per probe on plain ground or a ramp; about 40 plus 20 per riser where the ground steps.
    /// A probe runs when the player has moved 20 cm, turned 10 degrees, or every 0.3 s.
    /// </summary>
    public sealed class StairSense
    {
        public struct Edge
        {
            /// <summary>On the edge, at the height of the higher side.</summary>
            public Vector3 Point;
            /// <summary>Horizontal, across the edge, pointing the way the probe line ran.</summary>
            public Vector3 Normal;
            /// <summary>Ground height on the side the normal points away from, and on the side it points to.</summary>
            public float Before, After;
            public float Rise => After - Before;
        }

        public float back = 1.2f, ahead = 1.6f, sampleStep = 0.06f;
        public float minRise = 0.06f, maxRise = 0.45f, minRun = 0.18f, maxRun = 0.6f;
        /// <summary>Vehicles (layer 8) are no stairs: a bike lying on its side read as a flight, and leaving it dropped the hips 13 cm.</summary>
        public LayerMask mask = ~(1 << 2 | 1 << 8 | OpenCity.Tiers.PhysicsLayers.StreetSolidMask); // a street tree trunk (layer 9) is no step either

        /// <summary>Every riser the last probe found, sorted along the probe line.</summary>
        public readonly List<Edge> Edges = new List<Edge>();
        /// <summary>The flight (two or more risers) nearest the player, or empty.</summary>
        public readonly List<Edge> Flight = new List<Edge>();
        public bool HasFlight => Flight.Count >= 2;
        /// <summary>The flight's frame: s along <see cref="Dir"/> from <see cref="Origin"/> (the first edge).</summary>
        public Vector3 Origin { get; private set; }
        public Vector3 Dir { get; private set; } = Vector3.forward;
        /// <summary>Mean riser height (signed along <see cref="Dir"/>: positive goes up) and tread depth of the flight.</summary>
        public float Rise { get; private set; }
        public float Run { get; private set; }
        public int Probes { get; private set; }
        public int Rays { get; private set; }

        readonly List<float> edgeS = new List<float>();
        Vector3 probeAt, probeDir;
        float sinceProbe;
        bool probed;

        public void Clear()
        {
            Edges.Clear();
            Flight.Clear();
            edgeS.Clear();
            probed = false;
        }

        /// <summary>Probes again when the player has moved or turned enough (or the last probe is old).</summary>
        public void Update(Vector3 root, Vector3 heading, float dt)
        {
            sinceProbe += dt;
            heading.y = 0f;
            if (heading.sqrMagnitude < 1e-6f) heading = probed ? probeDir : Vector3.forward;
            heading.Normalize();
            Vector3 moved = root - probeAt;
            moved.y = 0f;
            if (probed && moved.sqrMagnitude < 0.04f && Vector3.Angle(heading, probeDir) < 10f && sinceProbe < 0.3f) return;
            Probe(root, heading);
        }

        /// <summary>Probes the line through <paramref name="root"/> along <paramref name="dir"/> now.</summary>
        public void Probe(Vector3 root, Vector3 dir)
        {
            dir.y = 0f;
            dir.Normalize();
            probed = true;
            probeAt = root;
            probeDir = dir;
            sinceProbe = 0f;
            Probes++;
            Edges.Clear();
            Flight.Clear();
            edgeS.Clear();
            float top = root.y + 1.4f, depth = 2.8f;
            Vector3 lat = new Vector3(dir.z, 0f, -dir.x);

            // Plain ground or a ramp: four collinear heights with the ground facing up. Nothing to cut.
            if (Quick(root, dir, top, depth)) return;

            int n = Mathf.CeilToInt((back + ahead) / sampleStep) + 1;
            float prevS = 0f, prevH = 0f;
            bool prevOk = false;
            for (int i = 0; i < n; i++)
            {
                float s = -back + i * sampleStep;
                bool ok = Height(root + dir * s, top, depth, out float h, out float ny) && ny > 0.85f;
                if (ok && prevOk)
                {
                    float d = h - prevH;
                    if (Mathf.Abs(d) >= minRise && Mathf.Abs(d) <= maxRise)
                    {
                        float es = Bisect(root, dir, Vector3.zero, prevS, s, prevH, h, top, depth);
                        Vector3 normal = dir;
                        // The edge's own direction from two more cuts beside the line (a kerb met at an angle).
                        if (BisectNear(root, dir, lat * 0.15f, es, prevH, h, top, depth, out float sl) &&
                            BisectNear(root, dir, -lat * 0.15f, es, prevH, h, top, depth, out float sr))
                        {
                            Vector3 a = dir * sl + lat * 0.15f, b = dir * sr - lat * 0.15f;
                            Vector3 along = (a - b).normalized;
                            Vector3 nn = new Vector3(along.z, 0f, -along.x);
                            if (Vector3.Dot(nn, dir) < 0f) nn = -nn;
                            if (Vector3.Dot(nn, dir) > 0.5f) normal = nn.normalized;
                        }
                        Vector3 p = root + dir * es;
                        p.y = Mathf.Max(prevH, h);
                        Edges.Add(new Edge { Point = p, Normal = normal, Before = prevH, After = h });
                        edgeS.Add(es);
                    }
                }
                prevOk = ok;
                if (ok) { prevS = s; prevH = h; }
            }
            FindFlight();
        }

        /// <summary>
        /// Plain ground or a ramp along the probe line: four heights on one line, each ground face tilted as that line is. The
        /// tilt check matters: four points of a stair (whose treads are level) can fall on a line when their spacing is close
        /// to a multiple of the tread depth.
        /// </summary>
        bool Quick(Vector3 root, Vector3 dir, float top, float depth)
        {
            float[] at = { -0.6f, 0f, 0.6f, 1.4f };
            var h = new float[at.Length];
            var ny = new float[at.Length];
            for (int i = 0; i < at.Length; i++)
            {
                if (!Height(root + dir * at[i], top, depth, out h[i], out ny[i]) || ny[i] < 0.85f) return false;
            }
            // Least-squares line through the four, then the largest residual.
            float ms = 0f, mh = 0f;
            for (int i = 0; i < at.Length; i++) { ms += at[i]; mh += h[i]; }
            ms /= at.Length; mh /= at.Length;
            float sxy = 0f, sxx = 0f;
            for (int i = 0; i < at.Length; i++) { sxy += (at[i] - ms) * (h[i] - mh); sxx += (at[i] - ms) * (at[i] - ms); }
            float slope = sxy / sxx;
            for (int i = 0; i < at.Length; i++) if (Mathf.Abs(mh + slope * (at[i] - ms) - h[i]) > 0.025f) return false;
            // The faces must lean at least as far as the line does (a ramp leans; stair treads are level).
            float lineNy = 1f / Mathf.Sqrt(1f + slope * slope);
            for (int i = 0; i < at.Length; i++) if (ny[i] > lineNy + 0.02f) return false;
            return true;

        }

        bool Height(Vector3 at, float top, float depth, out float h, out float ny)
        {
            Rays++;
            if (Physics.Raycast(new Vector3(at.x, top, at.z), Vector3.down, out var hit, depth, mask, QueryTriggerInteraction.Ignore))
            {
                h = hit.point.y;
                ny = hit.normal.y;
                return true;
            }
            h = 0f;
            ny = 0f;
            return false;
        }

        /// <summary>The riser between s0 (height h0) and s1 (height h1) on the line offset by <paramref name="side"/>, to 2 mm.</summary>
        float Bisect(Vector3 root, Vector3 dir, Vector3 side, float s0, float s1, float h0, float h1, float top, float depth)
        {
            for (int k = 0; k < 6; k++)
            {
                float m = (s0 + s1) / 2f;
                if (!Height(root + side + dir * m, top, depth, out float h, out _)) break;
                if (Mathf.Abs(h - h0) <= Mathf.Abs(h - h1)) s0 = m; else s1 = m;
            }
            return (s0 + s1) / 2f;
        }

        bool BisectNear(Vector3 root, Vector3 dir, Vector3 side, float s, float h0, float h1, float top, float depth, out float edge)
        {
            edge = s;
            float a = s - 0.2f, b = s + 0.2f;
            if (!Height(root + side + dir * a, top, depth, out float ha, out _) || !Height(root + side + dir * b, top, depth, out float hb, out _)) return false;
            if (Mathf.Abs(ha - h0) > 0.03f || Mathf.Abs(hb - h1) > 0.03f) return false;
            edge = Bisect(root, dir, side, a, b, h0, h1, top, depth);
            return true;
        }

        void FindFlight()
        {
            // Runs of risers of one sign, tread depths in range and tread heights that join up; the run nearest s = 0 wins.
            int bestStart = -1, bestCount = 0;
            float bestDist = float.MaxValue;
            int i = 0;
            while (i < Edges.Count)
            {
                int j = i + 1;
                while (j < Edges.Count)
                {
                    var a = Edges[j - 1];
                    var b = Edges[j];
                    float gap = edgeS[j] - edgeS[j - 1];
                    if (Mathf.Sign(a.Rise) != Mathf.Sign(b.Rise) || gap < minRun || gap > maxRun || Mathf.Abs(a.After - b.Before) > 0.04f) break;
                    j++;
                }
                int count = j - i;
                if (count >= 2)
                {
                    float s0 = edgeS[i], s1 = edgeS[j - 1];
                    float dist = s0 > 0f ? s0 : s1 < 0f ? -s1 : 0f;
                    if (dist < bestDist) { bestDist = dist; bestStart = i; bestCount = count; }
                }
                i = j;
            }
            if (bestStart < 0) return;
            for (int k = 0; k < bestCount; k++) Flight.Add(Edges[bestStart + k]);
            Origin = Flight[0].Point;
            Vector3 d = Vector3.zero;
            foreach (var e in Flight) d += e.Normal;
            d.y = 0f;
            Dir = d.normalized;
            float rise = 0f;
            foreach (var e in Flight) rise += e.Rise;
            Rise = rise / Flight.Count;
            Run = (S(Flight[Flight.Count - 1].Point) - S(Flight[0].Point)) / (Flight.Count - 1);
        }

        /// <summary>Position along the flight's direction, from its first edge.</summary>
        public float S(Vector3 p) => Vector3.Dot(p - Origin, Dir);

        /// <summary>s of the flight's edge k.</summary>
        public float EdgeS(int k) => S(Flight[k].Point);

        /// <summary>Tread index under s: 0 before the first edge, k between edge k-1 and edge k, Flight.Count after the last.</summary>
        public int TreadAt(float s)
        {
            int k = 0;
            while (k < Flight.Count && s >= EdgeS(k)) k++;
            return k;
        }

        public float TreadHeight(int k) => k <= 0 ? Flight[0].Before : Flight[Mathf.Min(k, Flight.Count) - 1].After;

        /// <summary>The flight's ground height at s (its treads, flat beyond them).</summary>
        public float FlightHeight(float s) => TreadHeight(TreadAt(s));

        /// <summary>
        /// A smooth line under the flight for the hips: through the middle of each tread at its height, flat before the first
        /// tread's middle and after the last's.
        /// </summary>
        public float LineHeight(float s)
        {
            int n = Flight.Count;
            if (n < 2) return n == 1 ? Flight[0].Before : 0f;
            float run = Run;
            // Tread k (1..n-1) has its middle at EdgeS(k-1) + run/2; before the flight, the floor at Before; after, After.
            float first = EdgeS(0) - run / 2f, last = EdgeS(n - 1) + run / 2f;
            if (s <= first) return TreadHeight(0);
            if (s >= last) return TreadHeight(n);
            float u = (s - first) / run; // 0 at the floor's middle point, k at tread k's middle
            int k = Mathf.FloorToInt(u);
            float t = u - k;
            return Mathf.Lerp(TreadHeight(k), TreadHeight(k + 1), t);
        }

        /// <summary>
        /// The ground height at a world point from the edges the last probe found (a flight or a kerb), when one is within
        /// <paramref name="range"/> across it; false away from any edge.
        /// </summary>
        public bool HeightNear(Vector3 p, float range, out float height)
        {
            height = 0f;
            float best = range;
            bool found = false;
            foreach (var e in Edges)
            {
                Vector3 d = p - e.Point;
                d.y = 0f;
                float across = Vector3.Dot(d, e.Normal);
                if (Mathf.Abs(across) > best) continue;
                Vector3 along = d - e.Normal * across;
                if (along.magnitude > 0.6f) continue; // the probe only saw this edge near its line
                best = Mathf.Abs(across);
                height = across < 0f ? e.Before : e.After;
                found = true;
            }
            return found;
        }
    }
}
