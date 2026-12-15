using System;
using System.Collections.Generic;
using GameSystems.Traffic;

namespace OpenCity.CrowdData
{
    /// <summary>
    /// The junctions between running traffic and the walkers (life.js canCross, read once per step instead of by every walker): which
    /// have the walk signal, which have a car in them or about to enter, and where cars have waited for walkers so long that no new
    /// walker steps out (<see cref="CrossingSignals.Shared"/>); and which junctions the cars may not enter because a walker is in the
    /// way of those whose turn it is (<see cref="Crossed"/>). The browser holds a junction while anybody is on any of its crossings;
    /// with this city's crowd somebody always is, and nobody drove.
    /// </summary>
    public sealed class StreetJunctions
    {
        /// <summary>
        /// Junctions further from the observer than this get no walk signal (m). The crowd's far walkers reach 800 m (MEDIUM) and 1,500 m
        /// (HIGH): at 320 m a junction 383 m behind the player had no walk state, its walkers crossed on every green, and its cars stood
        /// 150 s. So it covers the whole city.
        /// </summary>
        public double Range = 2000;
        /// <summary>A car held at a crossing this long (s) gets a gap until it can go, and this long (s) after: a busy sidewalk could otherwise hold a junction for ever. Not during the walk.</summary>
        public double HeldLimit = 4, GapSeconds = 5;
        /// <summary>The same after-time where no signal parts the two (s): the whole queue goes, one car at a time, not its first car only.</summary>
        public double OpenGapSeconds = 14;
        /// <summary>How near the middle of a car's way a standing and a moving walker is in it (m), and how far past the junction's line the crossing reaches (m).</summary>
        public double Standing = 1.4, Moving = 2, Past = 4;
        /// <summary>A car this near the junction (m) is about to enter it; the kit asks from 21 m on.</summary>
        public double Approach = 24;
        public int Gaps { get; private set; }

        /// <summary>A walker on a crossing (its junction), in the browser's frame.</summary>
        public struct Walker { public string Crossing; public double X, Z; public bool Moving; }

        /// <summary>The junctions no car may enter now; the traffic's question (TrafficAdapter.Crossing).</summary>
        public readonly HashSet<string> Crossed = new HashSet<string>(StringComparer.Ordinal);
        private Dictionary<string, List<TrafficEdge>> ways;

        /// <summary>
        /// The walk interval for a street with a crowd (TrafficSystemOptions.Signals): as long to step out as the kit's own, then nothing
        /// moves until the last walker is over (the kit's 1 s is for a handful who run; at 1.4 m/s a street takes 8 s, and the next green
        /// went by behind their backs), and the walk comes round less often.
        /// </summary>
        public static ActuatedOptions CrowdSignals => new ActuatedOptions { Pedestrian = new PedestrianConfig { Walk = 5.5, Clear = 8, Lockout = 45 } };

        private readonly Dictionary<string, double> heldSince = new Dictionary<string, double>(StringComparer.Ordinal), gapUntil = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly HashSet<string> heldNow = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> scratch = new List<string>();
        private readonly HashSet<string> wanted = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Is <paramref name="walker"/> in the way of a car that takes <paramref name="way"/> through the junction?</summary>
        private bool InTheWay(TrafficEdge way, in Walker walker)
        {
            double reach = walker.Moving ? Moving : Standing;
            var at = TrafficGraph.ProjectArc(way, walker.X, walker.Z);
            if (at.Distance <= reach) return true;
            if (at.Distance > reach + Past || at.S > 0.01 && at.S < way.Length - 0.01) return false;
            // before its start or after its end: the crossing lies across the lane there
            var end = at.S > 0.01 ? way.B : way.A;
            double dx = walker.X - end.X, dz = walker.Z - end.Z, sin = Math.Sin(at.Yaw), cos = Math.Cos(at.Yaw);
            return Math.Abs(dx * cos - dz * sin) <= reach && Math.Abs(dx * sin + dz * cos) <= Past;
        }

        private void Cross(TrafficSystem traffic, List<Walker> walkers)
        {
            if (ways == null)
            {
                ways = new Dictionary<string, List<TrafficEdge>>(StringComparer.Ordinal);
                foreach (var edge in traffic.Network.ById.Values)
                {
                    if (!edge.IsConnector || edge.Intersection == null) continue;
                    if (!ways.TryGetValue(edge.Intersection, out var list)) ways[edge.Intersection] = list = new List<TrafficEdge>();
                    list.Add(edge);
                }
            }
            // only the ways a car at the line is about to take: one walker by the kerb of a turn nobody makes held four lanes
            wanted.Clear();
            foreach (var car in traffic.Cars)
            {
                var lane = traffic.Network.Edge(car.Edge);
                if (lane != null && lane.IsLane && lane.Length - car.S < Approach && car.Route != null && car.Route.Count > 1) wanted.Add(car.Route[1]);
            }
            Crossed.Clear();
            foreach (var walker in walkers)
            {
                if (walker.Crossing == null || Crossed.Contains(walker.Crossing) || !ways.TryGetValue(walker.Crossing, out var list)) continue;
                var phase = traffic.Phase(walker.Crossing);
                foreach (var way in list)
                {
                    if (phase is SignalState s && s.Green != way.Group || !wanted.Contains(way.Id) || !InTheWay(way, walker)) continue;
                    Crossed.Add(walker.Crossing);
                    break;
                }
            }
        }

        /// <summary>One reading at <paramref name="now"/> for an observer at (x, z); <paramref name="walkers"/>: everybody on a crossing.</summary>
        public JunctionStates Read(TrafficSystem traffic, List<Walker> walkers, double now, double x, double z)
        {
            var net = traffic.Network;
            Cross(traffic, walkers);
            var states = new JunctionStates();
            foreach (var junction in net.Intersections.Values)
            {
                if (junction.Mode != "signal" || Math.Abs(junction.X - x) > Range || Math.Abs(junction.Z - z) > Range) continue;
                if (traffic.Phase(junction.Id) is SignalState phase) states.Walk[junction.Id] = phase.Pedestrian;
            }
            heldNow.Clear();
            foreach (var car in traffic.Cars)
            {
                var edge = net.Edge(car.Edge);
                if (edge == null) continue;
                if (!edge.IsLane) { if (edge.Intersection != null) states.Busy.Add(edge.Intersection); continue; }
                if (car.Committed != null && net.Edge(car.Committed)?.Intersection is string into) states.Committed.Add(into);
                if (car.Speed > 0.5 || edge.Length - car.S > 9 || edge.Next.Count == 0) continue;
                if (net.Edge(edge.Next[0])?.Intersection is string ahead && Crossed.Contains(ahead)) heldNow.Add(ahead);
            }
            foreach (string id in heldNow) if (!heldSince.ContainsKey(id)) heldSince[id] = now;
            scratch.Clear();
            foreach (var kv in heldSince)
            {
                if (!heldNow.Contains(kv.Key)) { scratch.Add(kv.Key); continue; }
                if (now - kv.Value < HeldLimit) continue;
                // until the cars are off: a four-lane crossing takes a walker longer to clear than any fixed gap
                if (!gapUntil.TryGetValue(kv.Key, out double until) || until <= now) Gaps++;
                gapUntil[kv.Key] = now + (net.Intersections.Get(kv.Key)?.Mode == "signal" ? GapSeconds : OpenGapSeconds);
            }
            foreach (string id in scratch) heldSince.Remove(id);
            // the walk is the walkers' own turn, every car has red: a gap left over from the last green ate 5 of its 5.5 s, the
            // corner filled up, the next walkers over found no room to step onto it and stood on the road in front of the cars
            foreach (var kv in gapUntil) if (kv.Value > now && !(states.Walk.TryGetValue(kv.Key, out bool walk) && walk)) states.Yield.Add(kv.Key);
            return states;
        }
    }
}
