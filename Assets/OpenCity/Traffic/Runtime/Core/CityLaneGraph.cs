using System;
using System.Collections.Generic;
using GameSystems.Traffic;
using OpenCity.CityData;

namespace OpenCity.Traffic
{
    /// <summary>
    /// The city export's graph.json (opencity.city-export.v1) as the traffic kit's lane graph: its "lanes" are the lane and connector edges
    /// of OpenCity's createRealLaneGraph (path polylines, groups, turns), its "nodes" and "intersections" the junctions and their control.
    /// Everything stays in the JS world frame (right-handed, +z south); only the views convert to Unity's.
    /// </summary>
    public static class CityLaneGraph
    {
        public static LaneGraph Parse(string json)
        {
            var root = Jn.Obj(MiniJson.Parse(json), "graph.json");
            var graph = new LaneGraph();
            foreach (var item in Jn.Arr(root, "nodes"))
            {
                var n = Jn.Obj(item, "node");
                graph.Nodes.Add(new LaneNode { Id = Jn.Str(n, "id"), X = Jn.Num(n, "x"), Z = Jn.Num(n, "z"), Intersection = Jn.OptStr(n, "intersection") });
            }
            foreach (var item in Jn.Arr(root, "intersections"))
            {
                var n = Jn.Obj(item, "intersection");
                graph.Intersections.Add(new LaneIntersection
                {
                    Id = Jn.Str(n, "id"), X = Jn.Num(n, "x"), Z = Jn.Num(n, "z"), Mode = Jn.OptStr(n, "mode"),
                    Incoming = Strings(Jn.Arr(n, "incoming")), Outgoing = Strings(Jn.Arr(n, "outgoing")),
                });
            }
            foreach (var item in Jn.Arr(root, "lanes"))
            {
                var e = Jn.Obj(item, "lane");
                var edge = new LaneEdge
                {
                    Id = Jn.Str(e, "id"), Kind = Jn.OptStr(e, "kind"), From = Jn.OptStr(e, "from"), To = Jn.OptStr(e, "to"), SpeedLimit = Jn.Num(e, "speedLimit"),
                    Class = Jn.OptStr(e, "class"), District = Jn.OptStr(e, "district"), Axis = Jn.OptStr(e, "axis"), Type = Jn.OptStr(e, "type"), Neighbor = Jn.OptStr(e, "neighbor"),
                    Street = Jn.OptStr(e, "street"), Link = Jn.OptStr(e, "link"), LaneIndex = Int(e, "laneIndex"), Lanes = Int(e, "lanes"), Sign = Int(e, "sign"),
                    Intersection = Jn.OptStr(e, "intersection"), Turn = Jn.OptStr(e, "turn"), UTurn = Jn.Opt(e, "uTurn") is bool u && u, FromLane = Int(e, "fromLane"), ToLane = Int(e, "toLane"),
                    LaneShift = Jn.Opt(e, "laneShift") is double s ? s : (double?)null,
                };
                if (Jn.Opt(e, "direction") is List<object> dir) { edge.DirectionX = (double)dir[0]; edge.DirectionZ = (double)dir[1]; }
                if (Jn.Opt(e, "path") is List<object> path) { edge.Path = new List<GraphPoint>(path.Count); foreach (var p in path) edge.Path.Add(Point(p)); }
                if (Jn.Opt(e, "control") != null) edge.Control = Point(Jn.Opt(e, "control"));
                if (Jn.Opt(e, "next") is List<object> next) edge.Next = Strings(next);
                graph.Edges.Add(edge);
            }
            return graph;
        }

        /// <summary>The signalled junction nearest a JS-frame point (the first of equals), or null when none signals.</summary>
        public static LaneIntersection NearestSignal(LaneGraph graph, double x, double z)
        {
            LaneIntersection best = null;
            double bestSquared = double.PositiveInfinity;
            foreach (var j in graph.Intersections)
            {
                if (j.Mode != "signal") continue;
                double d = (j.X - x) * (j.X - x) + (j.Z - z) * (j.Z - z);
                if (d < bestSquared) { bestSquared = d; best = j; }
            }
            return best;
        }

        static int? Int(Dictionary<string, object> d, string key) => Jn.Opt(d, key) is double v ? (int)v : (int?)null;

        static List<string> Strings(List<object> list)
        {
            var result = new List<string>(list.Count);
            foreach (var o in list) result.Add(o as string);
            return result;
        }

        static GraphPoint Point(object o)
        {
            if (o is List<object> a) return a.Count > 2 ? new GraphPoint((double)a[0], (double)a[1], (double)a[2]) : new GraphPoint((double)a[0], (double)a[1]);
            var d = Jn.Obj(o, "point");
            return Jn.Opt(d, "y") is double y ? new GraphPoint(Jn.Num(d, "x"), Jn.Num(d, "z"), y) : new GraphPoint(Jn.Num(d, "x"), Jn.Num(d, "z"));
        }
    }
}
