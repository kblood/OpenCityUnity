using System;
using System.Collections.Generic;
using GameSystems.Traffic;

namespace OpenCity.CrowdData
{
    /// <summary>
    /// The junctions between running traffic and the walkers, read once per step instead of by every walker: what the pedestrian
    /// heads of each signalled junction show (walk beside the parallel car green, per axis), which junctions have a car in them or
    /// about to enter, and which ways through a junction a car may not take now because a walker is on the crossing it cuts
    /// (<see cref="Crossed"/>): a turner yields to the walkers on its crossing while the through cars beside the walk go on.
    /// At a signal a walker holds a turn while its walk runs (WALK and the flashing clearance) or while it still moves; one standing
    /// after the clearance no longer does (the car's own obstacle scan still brakes for it), so a signal's cars are held at most the
    /// clearance. At an unsignalled junction (stop, yield, a mid-block crossing) any walker in the way holds the junction, and a
    /// car held there long gets a gap.
    /// </summary>
    public sealed class StreetJunctions
    {
        /// <summary>
        /// Junctions further from the observer than this get no walk signal (m). The crowd's far walkers reach 800 m (MEDIUM) and 1,500 m
        /// (HIGH): at 320 m a junction 383 m behind the player had no walk state, its walkers crossed on every green, and its cars stood
        /// 150 s. So it covers the whole city.
        /// </summary>
        public double Range = 2000;
        /// <summary>A car held at an unsignalled crossing this long (s) gets a gap until it can go, and this long (s) after: the whole queue goes, one car at a time.</summary>
        public double HeldLimit = 4, OpenGapSeconds = 14;
        /// <summary>How near the middle of a car's way a standing and a moving walker is in it (m), and how far past the junction's line the crossing reaches (m).</summary>
        public double Standing = 1.4, Moving = 2, Past = 4;
        /// <summary>A car this near the junction (m) is about to enter it; the kit asks from 21 m on.</summary>
        public double Approach = 24;
        public int Gaps { get; private set; }
        /// <summary>Ways held for a walker at a signal since the start (a way counted once per reading it is held in).</summary>
        public int TurnHolds { get; private set; }

        /// <summary>A walker on a crossing (its junction), in the browser's frame, and the axis it walks along ("x", "z"; null: not known).</summary>
        public struct Walker { public string Crossing, Axis; public double X, Z; public bool Moving; }

        /// <summary>The ways (connector ids) at signals no car may take now: a walker is on the crossing they cut.</summary>
        public readonly HashSet<string> Crossed = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The unsignalled junctions no car may enter now; and every junction with a way held (for notes).</summary>
        public readonly HashSet<string> CrossedJunction = new HashSet<string>(StringComparer.Ordinal), HeldAt = new HashSet<string>(StringComparer.Ordinal);
        private Dictionary<string, List<TrafficEdge>> ways;

        /// <summary>
        /// The signals for a street with a crowd (TrafficSystemOptions.Signals): the walk beside the parallel car green (no all-red
        /// scramble), 7 s of WALK started at most 2 s into the green (or any time the green rests uncontested), then a flashing
        /// clearance timed for the crossing at 1.4 m/s plus 1 s. A crossing walked along x crosses the streets whose lanes run along
        /// z: its length is their kerb-to-kerb width (<paramref name="halfKerb"/> of their class, SignalHeadLayout.HalfKerb).
        /// </summary>
        public static ActuatedOptions CrowdSignals(LaneGraph graph, Func<string, double> halfKerb)
        {
            var byId = new Dictionary<string, LaneEdge>(StringComparer.Ordinal);
            foreach (var e in graph.Edges) byId[e.Id] = e;
            return new ActuatedOptions
            {
                Pedestrian = new PedestrianConfig { Concurrent = true, Walk = 7, Clear = 10, LateWalk = 2 },
                CrossingLength = (junction, axis) =>
                {
                    string across = axis == "x" ? "z" : "x";
                    double half = 0;
                    foreach (var list in new[] { junction.Incoming, junction.Outgoing })
                        if (list != null)
                            foreach (string id in list)
                                if (byId.TryGetValue(id, out var lane) && lane.Axis == across) half = Math.Max(half, halfKerb(lane.Class));
                    return 2 * half;
                },
            };
        }

        private readonly Dictionary<string, double> heldSince = new Dictionary<string, double>(StringComparer.Ordinal), gapUntil = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly HashSet<string> heldNow = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> scratch = new List<string>();
        private readonly HashSet<string> wanted = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Is <paramref name="walker"/> in the way of a car that takes <paramref name="way"/> through the junction?</summary>
        private bool InTheWay(TrafficEdge way, in Walker walker)
        {
            double reach = walker.Moving ? Moving : Standing;
            var at = TrafficGraph.ProjectArc(way, walker.X, walker.Z);
            // a walker going the car's way there (the crossing beside a through car, at the corner it starts from) is not across it
            if (walker.Axis != null && Math.Abs(walker.Axis == "x" ? Math.Sin(at.Yaw) : Math.Cos(at.Yaw)) > 0.7) return false;
            if (at.Distance <= reach) return true;
            if (at.Distance > reach + Past || at.S > 0.01 && at.S < way.Length - 0.01) return false;
            // before its start or after its end: the crossing lies across the lane there
            var end = at.S > 0.01 ? way.B : way.A;
            double dx = walker.X - end.X, dz = walker.Z - end.Z, sin = Math.Sin(at.Yaw), cos = Math.Cos(at.Yaw);
            return Math.Abs(dx * cos - dz * sin) <= reach && Math.Abs(dx * sin + dz * cos) <= Past;
        }

        /// <summary>What the head of a walker's crossing shows: its axis's lamp; a walker of no known axis walks only in an all-way walk.</summary>
        public static WalkLamp LampOf(SignalState phase, string axis) =>
            axis == "x" ? phase.WalkX : axis == "z" ? phase.WalkZ : phase.WalkX == WalkLamp.Walk && phase.WalkZ == WalkLamp.Walk ? WalkLamp.Walk : WalkLamp.DontWalk;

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
            CrossedJunction.Clear();
            HeldAt.Clear();
            foreach (var walker in walkers)
            {
                if (walker.Crossing == null || CrossedJunction.Contains(walker.Crossing) || !ways.TryGetValue(walker.Crossing, out var list)) continue;
                if (traffic.Phase(walker.Crossing) is SignalState s)
                {
                    // a turner yields to the walkers its crossing's head lets go (WALK and the clearance). One still out there on DON'T
                    // WALK, standing or not, holds nobody here: the cars' obstacle scan brakes for it. Held for it, a protected left
                    // at j:303.198:379.579 (HIGH) lost its whole stage to the walkers jammed at the far kerb, and a car stood 135 s.
                    if (LampOf(s, walker.Axis) == WalkLamp.DontWalk && !s.Pedestrian) continue;
                    foreach (var way in list)
                    {
                        if (!MayGo(traffic, way, s.Green) || Crossed.Contains(way.Id) || !wanted.Contains(way.Id) || !InTheWay(way, walker)) continue;
                        Crossed.Add(way.Id);
                        HeldAt.Add(walker.Crossing);
                        TurnHolds++;
                    }
                    continue;
                }
                foreach (var way in list)
                {
                    if (!wanted.Contains(way.Id) || !InTheWay(way, walker)) continue;
                    CrossedJunction.Add(walker.Crossing);
                    HeldAt.Add(walker.Crossing);
                    break;
                }
            }
        }

        /// <summary>
        /// Whether a car may take <paramref name="way"/> on signal group <paramref name="green"/>: its own group's green, or, with the
        /// traffic's permitted lefts (TrafficSystemOptions.PermittedLefts), a left its approach permits (TrafficSystem.PermitsLeft) on its
        /// axis's through green. Such a turner yields to the walkers on its crossing as one on its own green does.
        /// </summary>
        private static bool MayGo(TrafficSystem traffic, TrafficEdge way, string green) =>
            green != null && (green == way.Group || traffic.PermitsLeft(way) && SignalFaces.IsLeftOf(way.Group, green, out _));

        /// <summary>May a car take <paramref name="way"/> through junction <paramref name="junction"/> now (the traffic's TrafficAdapter.Crossing)?</summary>
        public bool Holds(string junction, TrafficEdge way) => CrossedJunction.Contains(junction) || way != null && Crossed.Contains(way.Id);

        /// <summary>One reading at <paramref name="now"/> for an observer at (x, z); <paramref name="walkers"/>: everybody on a crossing.</summary>
        public JunctionStates Read(TrafficSystem traffic, List<Walker> walkers, double now, double x, double z)
        {
            var net = traffic.Network;
            Cross(traffic, walkers);
            var states = new JunctionStates();
            foreach (var junction in net.Intersections.Values)
            {
                if (junction.Mode != "signal" || Math.Abs(junction.X - x) > Range || Math.Abs(junction.Z - z) > Range) continue;
                if (traffic.Phase(junction.Id) is SignalState phase) states.Walk[junction.Id] = (phase.WalkX, phase.WalkZ);
            }
            heldNow.Clear();
            foreach (var car in traffic.Cars)
            {
                var edge = net.Edge(car.Edge);
                if (edge == null) continue;
                if (!edge.IsLane) { if (edge.Intersection != null) states.Busy.Add(edge.Intersection); continue; }
                if (car.Committed != null && net.Edge(car.Committed)?.Intersection is string into) states.Committed.Add(into);
                if (car.Speed > 0.5 || edge.Length - car.S > 9 || edge.Next.Count == 0) continue;
                if (net.Edge(edge.Next[0])?.Intersection is string ahead && CrossedJunction.Contains(ahead)) heldNow.Add(ahead);
            }
            foreach (string id in heldNow) if (!heldSince.ContainsKey(id)) heldSince[id] = now;
            scratch.Clear();
            foreach (var kv in heldSince)
            {
                if (!heldNow.Contains(kv.Key)) { scratch.Add(kv.Key); continue; }
                if (now - kv.Value < HeldLimit) continue;
                // until the cars are off: a four-lane crossing takes a walker longer to clear than any fixed gap
                if (!gapUntil.TryGetValue(kv.Key, out double until) || until <= now) Gaps++;
                gapUntil[kv.Key] = now + OpenGapSeconds;
            }
            foreach (string id in scratch) heldSince.Remove(id);
            foreach (var kv in gapUntil) if (kv.Value > now) states.Yield.Add(kv.Key);
            return states;
        }
    }
}
