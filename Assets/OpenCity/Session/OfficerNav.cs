using System;
using System.Collections.Generic;
using GameSystems.Police;
using GameSystems.Wanted;
using OpenCity.Wanted;
using UnityEngine;
using TrafficCar = GameSystems.Traffic.TrafficCar;

namespace OpenCity.Session
{
    /// <summary>
    /// An officer on foot finding his way to the player: straight at him while a capsule sweep to him is clear; otherwise along the
    /// police navmesh (<see cref="PoliceNavMesh"/>, built at run time round the player while the police are after him, the standing
    /// cars carved out). Until that navmesh is there (its first build is under way) or when it has no way, within <see cref="Local"/>
    /// m a small A* over a 0.5 m grid round him (cells tested lazily with a capsule check against the solid world and the traffic cars'
    /// boxes), farther out along the roads (<see cref="RoadPaths"/>, which never cross a building). A way that stops getting him closer
    /// is planned again on the grid. He heads for the farthest waypoint he can see. Every step is swept as a
    /// capsule against the solid world (buildings, props, the player's and parked vehicles) and checked against the traffic cars' boxes
    /// (they have no colliders, and a moving one is not carved); a blocked step turns aside in 20° steps up to 160° (wall following).
    /// A few raycasts a frame per officer; a navmesh path (or a grid plan of at most <see cref="Budget"/> cells) only when the
    /// straight way is blocked, every <see cref="ReplanEvery"/> s.
    /// </summary>
    public sealed class OfficerNav
    {
        public const float Radius = 0.32f, Knee = 0.45f, Head = 1.7f;
        /// <summary>How far ahead a step is checked (m, past the step itself), and how often the way is looked at again (s).</summary>
        public const float Probe = 0.6f, ReplanEvery = 0.8f;
        /// <summary>A traffic car's half width, and the clearance kept from it (m).</summary>
        public const float CarHalfWidth = 0.95f, CarClear = 0.25f;
        public const int Mask = Physics.DefaultRaycastLayers & ~(1 << 2);
        /// <summary>The grid plan: within this far of the player (m), cell size (m), half the window (cells), cells looked at at most.</summary>
        public const float Local = 40f, Cell = 0.5f;
        public const int Half = 36, Budget = 2600;
        /// <summary>No closer by <see cref="Progress"/> m in <see cref="NoProgress"/> s: planned again on the grid.</summary>
        public const float Progress = 0.6f, NoProgress = 1.5f;

        readonly Func<RoadPaths> paths;
        readonly Func<IEnumerable<TrafficCar>> cars;
        readonly Func<PoliceNavMesh> mesh;
        readonly List<Vector3> way = new List<Vector3>();
        readonly List<TrafficCar> near = new List<TrafficCar>();
        int next;
        float replanAt = float.NegativeInfinity, side = 1f, bestGap = float.PositiveInfinity, bestAt;
        bool direct = true, gridded, meshed;
        // the grid's scratch, reused: g cost, parent cell, walkability (0 not looked at, 1 free, 2 blocked), the open set
        float[] gCost;
        int[] parent;
        byte[] walk;
        readonly SortedSet<(float f, int cell)> open = new SortedSet<(float f, int cell)>();

        /// <summary>Steps taken, steps that had to turn aside, and steps that found no way at all (he waited).</summary>
        public int Steps { get; private set; }
        public int Turned { get; private set; }
        public int Stalled { get; private set; }
        /// <summary>Grid plans made, and the ones that found a way.</summary>
        public int GridPlans { get; private set; }
        public int GridFound { get; private set; }
        /// <summary>Navmesh paths asked for, and the ones found.</summary>
        public int MeshPlans { get; private set; }
        public int MeshFound { get; private set; }
        /// <summary>Whether the way followed now is the navmesh's.</summary>
        public bool Meshed => meshed && !direct;
        /// <summary>Whether he goes straight at the player now (false: along the roads).</summary>
        public bool Direct => direct;
        public IReadOnlyList<Vector3> Way => way;

        public OfficerNav(Func<RoadPaths> paths, Func<IEnumerable<TrafficCar>> cars, Func<PoliceNavMesh> mesh = null)
        {
            this.paths = paths;
            this.cars = cars;
            this.mesh = mesh;
        }

        /// <summary>Is the capsule at <paramref name="at"/> (feet) clear of the solid world?</summary>
        public static bool Free(Vector3 at) =>
            !Physics.CheckCapsule(at + Vector3.up * (Knee + Radius), at + Vector3.up * (Head - Radius), Radius, Mask, QueryTriggerInteraction.Ignore);

        /// <summary>Can the capsule move from <paramref name="at"/> along <paramref name="dir"/> (flat, unit) for <paramref name="distance"/>?</summary>
        public static bool Sweep(Vector3 at, Vector3 dir, float distance) =>
            !Physics.CapsuleCast(at + Vector3.up * (Knee + Radius), at + Vector3.up * (Head - Radius), Radius * 0.96f, dir, distance, Mask, QueryTriggerInteraction.Ignore);

        /// <summary>
        /// One step from <paramref name="at"/> towards <paramref name="goal"/> (he stops <paramref name="reach"/> short of it, so a seated
        /// player's car is not in the way) of at most <paramref name="step"/> m; the flat direction taken.
        /// </summary>
        public Vector3 Step(Vector3 at, Vector3 goal, float reach, float step, float now, out Vector3 heading)
        {
            heading = Vector3.zero;
            if (step <= 0f) return at;
            Steps++;
            Gather(at);
            float gap = Flat(goal - at);
            if (gap < bestGap - Progress) { bestGap = gap; bestAt = now; }
            bool stuck = now - bestAt > NoProgress;
            if (now >= replanAt || stuck) Plan(at, goal, reach, now, stuck);
            Vector3 target = Target(at, goal);
            Vector3 to = target - at;
            to.y = 0f;
            if (to.sqrMagnitude < 1e-6f) return at;
            Vector3 dir = to.normalized;
            float probe = step + Probe;
            if (Clear(at, dir, probe))
            {
                heading = dir;
                return at + dir * step;
            }
            for (int k = 1; k <= 8; k++)
            {
                for (int s = 0; s < 2; s++)
                {
                    float sign = s == 0 ? side : -side;
                    Vector3 d = Quaternion.Euler(0f, sign * 20f * k, 0f) * dir;
                    if (!Clear(at, d, probe)) continue;
                    side = sign;
                    Turned++;
                    heading = d;
                    // a turned step stays short, so a gap he squeezes into is checked again before he is in it
                    return at + d * Mathf.Min(step, 0.5f);
                }
            }
            Stalled++;
            return at;
        }

        void Gather(Vector3 at)
        {
            near.Clear();
            var all = cars?.Invoke();
            if (all == null) return;
            var js = CrimeReporter.Js(at);
            foreach (var c in all)
            {
                double dx = c.Pose.X - js.X, dz = c.Pose.Z - js.Z;
                if (dx * dx + dz * dz < 26 * 26) near.Add(c);
            }
        }

        void Plan(Vector3 at, Vector3 goal, float reach, float now, bool stuck)
        {
            replanAt = now + ReplanEvery;
            if (stuck) { bestGap = Flat(goal - at); bestAt = now; }
            Vector3 to = goal - at;
            to.y = 0f;
            float clear = to.magnitude - reach - 0.2f;
            direct = !stuck && (clear < 1f || Clear(at, to.normalized, clear));
            if (direct) { way.Clear(); next = 0; meshed = false; return; }
            // a grid way already being followed is kept until it is done or stops getting him closer
            if (gridded && !stuck && next < way.Count) return;
            // stuck on a navmesh way (a moving car in it): the grid round him first, then the navmesh again
            if (stuck && Grid(at, goal, reach)) { meshed = false; return; }
            var m = mesh?.Invoke();
            if (m != null && m.Ready)
            {
                MeshPlans++;
                if (m.Path(at, goal, way, out _))
                {
                    MeshFound++;
                    next = 0;
                    meshed = true;
                    gridded = false;
                    return;
                }
            }
            meshed = false;
            if (to.magnitude < Local || stuck)
            {
                if (Grid(at, goal, reach)) return;
            }
            gridded = false;
            if (paths == null) { way.Clear(); next = 0; return; }
            var p = paths();
            if (p == null) return;
            var a = CrimeReporter.Js(at);
            var b = CrimeReporter.Js(goal);
            var road = p.Find(a.X, a.Z, double.NaN, b.X, b.Z, a.Y, b.Y, 600);
            way.Clear();
            next = 0;
            if (road == null) return;
            // every few metres of the road path, then the player himself
            for (double along = 0; along < road.Length; along += 3) way.Add(Engine(road.Sample(along), at.y));
            way.Add(Engine(road.End, at.y));
        }

        static Vector3 Engine(GameSystems.Traffic.TrafficPose p, float y)
        {
            var e = CrimeReporter.Engine(new WantedPoint(p.X, 0, p.Z));
            e.y = y;
            return e;
        }

        /// <summary>
        /// A* over a grid of <see cref="Cell"/> m round him to the free cell within reach of the goal (or, if the budget runs out or
        /// the goal is off the grid, the one nearest it); the way is the cells' centres. False when no cell gets him closer.
        /// </summary>
        bool Grid(Vector3 at, Vector3 goal, float reach)
        {
            GridPlans++;
            int w = 2 * Half + 1, n = w * w;
            if (gCost == null) { gCost = new float[n]; parent = new int[n]; walk = new byte[n]; }
            for (int i = 0; i < n; i++) { gCost[i] = float.PositiveInfinity; parent[i] = -1; walk[i] = 0; }
            open.Clear();
            origin = at;
            int start = Half * w + Half;
            walk[start] = 1;
            gCost[start] = 0f;
            float H(int cell) => Flat(goal - Pos(cell));
            int best = start;
            float bestH = H(start);
            open.Add((bestH, start));
            int looked = 0;
            while (open.Count > 0 && looked < Budget)
            {
                var top = open.Min;
                open.Remove(top);
                int c = top.cell;
                float h = H(c);
                if (h < bestH) { bestH = h; best = c; }
                if (h <= reach + 0.35f) break;
                int ci = c % w, cj = c / w;
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        if (di == 0 && dj == 0) continue;
                        int ni = ci + di, nj = cj + dj;
                        if (ni < 0 || nj < 0 || ni >= w || nj >= w) continue;
                        int nc = nj * w + ni;
                        if (!Walkable(nc, ref looked)) continue;
                        // no corner cutting past a blocked cell
                        if (di != 0 && dj != 0 && (!Walkable(cj * w + ni, ref looked) || !Walkable(nj * w + ci, ref looked))) continue;
                        float ng = gCost[c] + (di != 0 && dj != 0 ? 1.4142f : 1f) * Cell;
                        if (ng >= gCost[nc]) continue;
                        if (!float.IsPositiveInfinity(gCost[nc])) open.Remove((gCost[nc] + H(nc), nc));
                        gCost[nc] = ng;
                        parent[nc] = c;
                        open.Add((ng + H(nc), nc));
                    }
            }
            if (best == start || bestH > Flat(goal - at) - 0.25f) return false;
            way.Clear();
            for (int c = best; c != start && c >= 0; c = parent[c]) way.Add(Pos(c));
            way.Reverse();
            next = 0;
            gridded = true;
            GridFound++;
            return true;
        }

        Vector3 origin;

        Vector3 Pos(int cell)
        {
            const int w = 2 * Half + 1;
            return new Vector3(origin.x + (cell % w - Half) * Cell, origin.y, origin.z + (cell / w - Half) * Cell);
        }

        bool Walkable(int cell, ref int looked)
        {
            if (walk[cell] != 0) return walk[cell] == 1;
            looked++;
            Vector3 p = Pos(cell);
            // from 0.8 m up: kerbs, steps and a little slope over the grid do not block it; cars, walls and posts do
            bool free = !Physics.CheckCapsule(p + Vector3.up * (0.8f + Radius), p + Vector3.up * (Head - Radius), Radius, Mask, QueryTriggerInteraction.Ignore);
            if (free && near.Count > 0)
            {
                var js = CrimeReporter.Js(p);
                foreach (var c in near) if (Depth(c, js.X, js.Z) > 0) { free = false; break; }
            }
            walk[cell] = free ? (byte)1 : (byte)2;
            return free;
        }

        Vector3 Target(Vector3 at, Vector3 goal)
        {
            if (direct || next >= way.Count) return goal;
            // past the waypoints he is at, and ahead to the farthest of the next few he can see
            float passed = gridded || meshed ? 0.6f : 1.5f;
            while (next < way.Count && Flat(way[next] - at) < passed) next++;
            if (next >= way.Count) return goal;
            int seen = next;
            for (int i = next + 1; i < Math.Min(way.Count, next + (gridded || meshed ? 12 : 5)); i++)
            {
                Vector3 d = way[i] - at;
                d.y = 0f;
                if (!Clear(at, d.normalized, d.magnitude)) break;
                seen = i;
            }
            next = seen;
            return way[next];
        }

        static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

        /// <summary>The way clear of the solid world and of the traffic cars' boxes.</summary>
        bool Clear(Vector3 at, Vector3 dir, float distance)
        {
            if (!Sweep(at, dir, distance)) return false;
            if (near.Count == 0) return true;
            // the traffic cars: the segment's end and its middle outside every car's box grown by the capsule; where he already
            // stands in one (just out of his own car's door, a car pulled up beside him) a step may only take him further out
            var from = CrimeReporter.Js(at);
            for (int i = 1; i <= 2; i++)
            {
                var p = CrimeReporter.Js(at + dir * (distance * i / 2f));
                foreach (var c in near)
                {
                    double depth = Depth(c, p.X, p.Z);
                    if (depth > 0 && depth >= Depth(c, from.X, from.Z) - 1e-4) return false;
                }
            }
            return true;
        }

        /// <summary>How deep (m) a JS point is inside the car's box grown by the capsule and the clearance (0 or less: outside).</summary>
        static double Depth(TrafficCar c, double x, double z)
        {
            double dx = x - c.Pose.X, dz = z - c.Pose.Z;
            double fx = Math.Sin(c.Pose.Yaw), fz = Math.Cos(c.Pose.Yaw);
            double along = dx * fx + dz * fz, across = dx * fz - dz * fx;
            double half = (double.IsNaN(c.Length) ? 4.6 : c.Length) / 2 + Radius + CarClear;
            return Math.Min(half - Math.Abs(along), CarHalfWidth + Radius + CarClear - Math.Abs(across));
        }
    }
}
