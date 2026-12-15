using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using GameSystems.Crowd;
using GameSystems.Traffic;
using OpenCity.CityData;

namespace OpenCity.CrowdData
{
    /// <summary>
    /// The junctions as the traffic has them at one moment, for the walkers: built on the main thread, read on the crowd's worker
    /// (never written after it is published).
    /// </summary>
    public sealed class JunctionStates
    {
        /// <summary>The signalled junctions in the traffic's range and whether their walk signal shows.</summary>
        public readonly Dictionary<string, bool> Walk = new Dictionary<string, bool>(StringComparer.Ordinal);
        /// <summary>Junctions with a car in them, and those a car is committed to enter.</summary>
        public readonly HashSet<string> Busy = new HashSet<string>(StringComparer.Ordinal), Committed = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Junctions whose cars have waited for walkers long enough: no new walker steps out.</summary>
        public readonly HashSet<string> Yield = new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Whether walkers may step onto a crossing (life.js canCross on the browser's real profile): a signalled junction is run by
    /// the traffic kit's actuated controller (SIG-1), and a walker refused at it presses the button, a pedestrian call that brings
    /// the walk interval round; any other crossing (a stop or yield junction, a mid-block crossing) is open while no car is in it.
    /// Beside running traffic (the game session) the junctions are the traffic's own: <see cref="Shared"/> has their walk signals and
    /// cars, and the calls go to it through <see cref="PedestrianCalls"/>. Without it (a crowd alone) this runs the signals itself.
    /// </summary>
    public sealed class CrossingSignals : ICrossingGate
    {
        private static readonly OrderedMap<string, List<TrafficCar>> NoCars = new OrderedMap<string, List<TrafficCar>>();

        public readonly TrafficGraph Network;
        public readonly ActuatedSignals Actuated;
        private readonly HashSet<string> signalled = new HashSet<string>(StringComparer.Ordinal);
        private double now;

        /// <summary>A car in (or, when jaywalking, committed to) the junction: (junction id, jaywalk) to blocked.</summary>
        public Func<string, bool, bool> Occupied;
        /// <summary>The traffic's junctions (null: none running; the signals then run here).</summary>
        public volatile JunctionStates Shared;
        /// <summary>Walkers' presses of the button for the traffic's signals, while <see cref="Shared"/> is set.</summary>
        public readonly ConcurrentQueue<string> PedestrianCalls = new ConcurrentQueue<string>();
        public int Calls { get; private set; }
        public IReadOnlyCollection<string> Signalled => signalled;

        public CrossingSignals(Dictionary<string, object> graphJson)
        {
            Network = new TrafficGraph(ReadLaneGraph(graphJson));
            // traffic/index.js majorOf: the axis of the arterial through the junction, when exactly one arterial axis meets it.
            Actuated = new ActuatedSignals(Network, intersection =>
            {
                string axis = null;
                foreach (string id in intersection.Incoming)
                {
                    var edge = Network.Edge(id);
                    if (edge == null || edge.Class != "arterial") continue;
                    if (axis == null) axis = edge.Axis;
                    else if (axis != edge.Axis) return null;
                }
                return axis;
            });
            foreach (var item in Actuated.Signalled) signalled.Add(item.Id);
        }

        /// <summary>Run the signals near the observer up to <paramref name="time"/> (traffic/index.js tick: outer range + 60 m).</summary>
        public void Update(double time, double observerX, double observerZ, double range)
        {
            now = time;
            if (Shared != null) return;
            Actuated.Update(time, observerX, observerZ, range, NoCars);
        }

        /// <summary>The signal state of a signalled junction now, or null for any other crossing.</summary>
        public SignalState? Phase(string id)
        {
            if (!signalled.Contains(id) || !Network.Intersections.TryGetValue(id, out var intersection)) return null;
            return Actuated.Phase(intersection, now);
        }

        public bool CanCross(string crossing, bool jaywalk)
        {
            var traffic = Shared;
            if (traffic != null)
            {
                if (!jaywalk && traffic.Walk.TryGetValue(crossing, out bool walk) && !walk)
                {
                    PedestrianCalls.Enqueue(crossing);
                    Calls++;
                    return false;
                }
                // life.js canCross: a car in the junction holds everyone, one about to enter holds a jaywalker
                return !traffic.Busy.Contains(crossing) && !traffic.Yield.Contains(crossing) && !(jaywalk && traffic.Committed.Contains(crossing));
            }
            if (!jaywalk && Phase(crossing) is SignalState phase && !phase.Pedestrian)
            {
                Actuated.CallPedestrian(crossing);
                Calls++;
                return false;
            }
            return Occupied == null || !Occupied(crossing, jaywalk);
        }

        /// <summary>
        /// The export's lane graph (graph.json nodes, intersections, lanes) as the traffic kit reads it. The export leaves out each
        /// edge's successors; they are the edges that start at its end node, in export order.
        /// </summary>
        public static LaneGraph ReadLaneGraph(Dictionary<string, object> graphJson)
        {
            var graph = new LaneGraph();
            foreach (var n in Jn.Arr(graphJson, "nodes"))
            {
                var o = Jn.Obj(n, "lane node");
                graph.Nodes.Add(new LaneNode { Id = Jn.Str(o, "id"), X = Jn.Num(o, "x"), Z = Jn.Num(o, "z"), Intersection = Jn.OptStr(o, "intersection") });
            }
            foreach (var n in Jn.Arr(graphJson, "intersections"))
            {
                var o = Jn.Obj(n, "intersection");
                graph.Intersections.Add(new LaneIntersection
                {
                    Id = Jn.Str(o, "id"), X = Jn.Num(o, "x"), Z = Jn.Num(o, "z"), Mode = Jn.OptStr(o, "mode"),
                    Incoming = Strings(Jn.Opt(o, "incoming")), Outgoing = Strings(Jn.Opt(o, "outgoing")),
                });
            }
            var startingAt = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var e in Jn.Arr(graphJson, "lanes"))
            {
                var o = Jn.Obj(e, "lane");
                var edge = new LaneEdge
                {
                    Id = Jn.Str(o, "id"), Kind = Jn.OptStr(o, "kind"), From = Jn.Str(o, "from"), To = Jn.Str(o, "to"), SpeedLimit = Jn.Num(o, "speedLimit"),
                    Class = Jn.OptStr(o, "class"), District = Jn.OptStr(o, "district"), Axis = Jn.OptStr(o, "axis"), Street = Jn.OptStr(o, "street"),
                    Link = Jn.OptStr(o, "link"), LaneIndex = Int(o, "laneIndex"), Lanes = Int(o, "lanes"), Sign = Int(o, "sign"),
                    Intersection = Jn.OptStr(o, "intersection"), Turn = Jn.OptStr(o, "turn"), UTurn = Jn.Opt(o, "uTurn") is bool u && u,
                    FromLane = Int(o, "fromLane"), ToLane = Int(o, "toLane"), LaneShift = Jn.Opt(o, "laneShift") is double s ? s : (double?)null,
                };
                if (Jn.Opt(o, "direction") is List<object> d && d.Count >= 2) { edge.DirectionX = (double)d[0]; edge.DirectionZ = (double)d[1]; }
                if (Jn.Opt(o, "path") is List<object> path)
                {
                    edge.Path = new List<GraphPoint>(path.Count);
                    foreach (var p in path) edge.Path.Add(Point(p));
                }
                if (Jn.Opt(o, "control") is List<object> control) edge.Control = Point(control);
                edge.Next = new List<string>();
                graph.Edges.Add(edge);
                if (!startingAt.TryGetValue(edge.From, out var list)) startingAt[edge.From] = list = new List<string>();
                list.Add(edge.Id);
            }
            foreach (var edge in graph.Edges) if (startingAt.TryGetValue(edge.To, out var next)) edge.Next.AddRange(next);
            return graph;
        }

        private static int? Int(Dictionary<string, object> o, string key) => Jn.Opt(o, key) is double v ? (int)v : (int?)null;

        private static List<string> Strings(object value)
        {
            var list = new List<string>();
            if (value is List<object> items) foreach (var item in items) if (item is string s) list.Add(s);
            return list;
        }

        private static GraphPoint Point(object value)
        {
            if (value is List<object> a) return a.Count > 2 ? new GraphPoint((double)a[0], (double)a[1], (double)a[2]) : new GraphPoint((double)a[0], (double)a[1]);
            var o = Jn.Obj(value, "point");
            return Jn.Opt(o, "y") is double y ? new GraphPoint(Jn.Num(o, "x"), Jn.Num(o, "z"), y) : new GraphPoint(Jn.Num(o, "x"), Jn.Num(o, "z"));
        }
    }
}
