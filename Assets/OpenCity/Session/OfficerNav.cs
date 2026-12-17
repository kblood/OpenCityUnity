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
    /// An officer on foot finding his way to the player without a navmesh (the city streams in chunks; a runtime bake per chunk costs
    /// more than this on MINIMAL): straight at him while a capsule sweep to him is clear, otherwise along the roads
    /// (<see cref="RoadPaths"/>, which never cross a building) to the road point nearest him, skipping ahead to the farthest waypoint he
    /// can see. Every step is swept as a capsule against the solid world (buildings, props, the player's and parked vehicles) and
    /// checked against the traffic cars' boxes (they have no colliders); a blocked step turns aside in 20° steps up to 160°, keeping to
    /// the side it chose (wall following), so he goes round a car or a corner instead of through it. A few raycasts a frame per officer.
    /// </summary>
    public sealed class OfficerNav
    {
        public const float Radius = 0.32f, Knee = 0.45f, Head = 1.7f;
        /// <summary>How far ahead a step is checked (m, past the step itself), and how often the way is looked at again (s).</summary>
        public const float Probe = 0.6f, ReplanEvery = 0.8f;
        /// <summary>A traffic car's half width, and the clearance kept from it (m).</summary>
        public const float CarHalfWidth = 0.95f, CarClear = 0.25f;
        public const int Mask = Physics.DefaultRaycastLayers & ~(1 << 2);

        readonly Func<RoadPaths> paths;
        readonly Func<IEnumerable<TrafficCar>> cars;
        readonly List<Vector3> way = new List<Vector3>();
        readonly List<TrafficCar> near = new List<TrafficCar>();
        int next;
        float replanAt = float.NegativeInfinity, side = 1f;
        bool direct = true;

        /// <summary>Steps taken, steps that had to turn aside, and steps that found no way at all (he waited).</summary>
        public int Steps { get; private set; }
        public int Turned { get; private set; }
        public int Stalled { get; private set; }
        /// <summary>Whether he goes straight at the player now (false: along the roads).</summary>
        public bool Direct => direct;
        public IReadOnlyList<Vector3> Way => way;

        public OfficerNav(Func<RoadPaths> paths, Func<IEnumerable<TrafficCar>> cars)
        {
            this.paths = paths;
            this.cars = cars;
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
            if (now >= replanAt) Plan(at, goal, reach, now);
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
                if (dx * dx + dz * dz < 12 * 12) near.Add(c);
            }
        }

        void Plan(Vector3 at, Vector3 goal, float reach, float now)
        {
            replanAt = now + ReplanEvery;
            Vector3 to = goal - at;
            to.y = 0f;
            float open = to.magnitude - reach - 0.2f;
            direct = open < 1f || Clear(at, to.normalized, open);
            if (direct || paths == null) { way.Clear(); next = 0; return; }
            var p = paths();
            if (p == null) return;
            var a = CrimeReporter.Js(at);
            var b = CrimeReporter.Js(goal);
            var road = p.Find(a.X, a.Z, double.NaN, b.X, b.Z, a.Y, b.Y, 600);
            way.Clear();
            next = 0;
            if (road == null) return;
            // every few metres of the road path, then the player himself
            for (double m = 0; m < road.Length; m += 3) way.Add(Engine(road.Sample(m), at.y));
            way.Add(Engine(road.End, at.y));
        }

        static Vector3 Engine(GameSystems.Traffic.TrafficPose p, float y)
        {
            var e = CrimeReporter.Engine(new WantedPoint(p.X, 0, p.Z));
            e.y = y;
            return e;
        }

        Vector3 Target(Vector3 at, Vector3 goal)
        {
            if (direct || next >= way.Count) return goal;
            // past the waypoints he is at, and ahead to the farthest of the next few he can see
            while (next < way.Count && Flat(way[next] - at) < 1.5f) next++;
            if (next >= way.Count) return goal;
            int seen = next;
            for (int i = next + 1; i < Math.Min(way.Count, next + 5); i++)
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
            // the traffic cars: the segment's end and its middle outside every car's box grown by the capsule
            for (int i = 1; i <= 2; i++)
            {
                var p = CrimeReporter.Js(at + dir * (distance * i / 2f));
                foreach (var c in near)
                {
                    double dx = p.X - c.Pose.X, dz = p.Z - c.Pose.Z;
                    double fx = Math.Sin(c.Pose.Yaw), fz = Math.Cos(c.Pose.Yaw);
                    double along = dx * fx + dz * fz, across = dx * fz - dz * fx;
                    double half = (double.IsNaN(c.Length) ? 4.6 : c.Length) / 2 + Radius + CarClear;
                    if (Math.Abs(along) < half && Math.Abs(across) < CarHalfWidth + Radius + CarClear) return false;
                }
            }
            return true;
        }
    }
}
