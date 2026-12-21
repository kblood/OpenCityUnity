using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameSystems.Crowd;
using GameSystems.Traffic;
using NUnit.Framework;
using OpenCity.CityData;
using OpenCity.CrowdData;
using OpenCity.Traffic;

namespace OpenCity.Crowd.Tests
{
    /// <summary>
    /// The two columns of the catalogue (WorldObjects) that no collider can check. Traffic and police cars drive the lane graph and
    /// meet no collider, so every lane and turn must keep clear of the kinds marked Traffic. The crowd steers by its own solids, so
    /// a kind marked Crowd must be among them, and one that is not must stand off every walk line.
    /// </summary>
    public class LaneClearanceTests
    {
        /// <summary>Half the width of a traffic or police car's body (m); the widest one's box is 2.0 m.</summary>
        const double HalfCar = 1.0;

        /// <summary>The walk signals' posts, as the session's StreetLife places them (PedestrianHeads.PostRadius).</summary>
        public static ObstacleField WalkSignals(CrowdCity city, LaneGraph lanes)
        {
            var field = new ObstacleField();
            foreach (var h in PedestrianHeadLayout.Heads(city.SignalledCrossings(lanes).Select(c => new SignalCrossing
            {
                Junction = c.Junction.Id, JunctionX = c.Junction.X, JunctionZ = c.Junction.Z,
                FromX = c.Link.From.X, FromZ = c.Link.From.Z, ToX = c.Link.To.X, ToZ = c.Link.To.Z, Width = c.Link.Width,
            }), city.PostRoom)) field.AddCircle(h.X, h.Z, 0.08, 0, city.Curb + 2.6, "walk signal");
            return field;
        }

        static CityExport export;
        static CrowdCity city;
        static LaneGraph lanes;

        [OneTimeSetUp]
        public void Load()
        {
            string dir = Path.Combine(Project.Root, "Assets", "OpenCity", "Imported", "CityExport~");
            export = CityExport.Open(dir, verify: false);
            city = CrowdCity.Load(export);
            lanes = CityLaneGraph.Parse(File.ReadAllText(Path.Combine(dir, "graph.json")));
        }

        /// <summary>The tiles the game imports: Ledger Heights and one ring round it.</summary>
        static IEnumerable<CityTile> Tiles() => export.Layout.Tiles.Where(t => t.I >= -1 && t.I <= 4 && t.J >= -1 && t.J <= 3).Select(t => export.LoadTile(t.Key));

        /// <summary>The static kinds with <paramref name="want"/>, each a field of its own (flat shapes with a height range).</summary>
        static Dictionary<string, ObstacleField> Fields(Func<WorldObject, bool> want)
        {
            var fields = new Dictionary<string, ObstacleField>();
            ObstacleField Of(string kind, string where)
            {
                if (!want(WorldObjects.Of(kind, where))) return null;
                if (!fields.TryGetValue(kind, out var f)) fields[kind] = f = new ObstacleField();
                return f;
            }
            double curb = export.Layout.Curb;
            foreach (var t in Tiles())
            {
                foreach (var p in t.Props)
                    if (p.Kind == "bench") Of(p.Kind, t.Key)?.AddBox(p.X, p.Z, 1.8, 0.6, p.Yaw, 0, 1);
                    else Of(p.Kind, t.Key)?.AddCircle(p.X, p.Z, p.Kind == "bin" ? 0.35 : 0.2, 0, 2);
                foreach (var p in t.SignalPoles) Of("signal pole", t.Key)?.AddCircle(p.X, p.Z, 0.14, 0, 3);
                foreach (var p in t.Trees) Of("tree", t.Key)?.AddCircle(p.X, p.Z, 0.3, 0, 3);
                foreach (var b in t.Boxes)
                {
                    if (!WorldObjects.TileBody(b, curb, out var body) || Math.Abs(body.Pitch) > 0.02) continue; // a pitched box is a ramp's deck
                    var kind = WorldObjects.OfBox(b);
                    Of(kind.Name, t.Key)?.AddBox(body.X, body.Z, body.Width, body.Depth, body.Yaw, body.Y - body.Height / 2, body.Y + body.Height / 2);
                }
            }
            if (WorldObjects.Of("walk signal").Traffic) fields["walk signal"] = WalkSignals(city, lanes);
            return fields;
        }

        static IEnumerable<GraphPoint> Along(LaneEdge e, Dictionary<string, LaneNode> nodes)
        {
            var points = e.Path != null && e.Path.Count > 1 ? e.Path
                : new List<GraphPoint> { new GraphPoint(nodes[e.From].X, nodes[e.From].Z), new GraphPoint(nodes[e.To].X, nodes[e.To].Z) };
            for (int i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                int n = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z)) / 0.5));
                for (int k = 0; k <= n; k++) yield return new GraphPoint(a.X + (b.X - a.X) * k / n, a.Z + (b.Z - a.Z) * k / n);
            }
        }

        /// <summary>The nearest a lane comes to each kind: (kind, clearance, the lane, the place).</summary>
        static List<(string Kind, double Clear, string Lane, double X, double Z)> Nearest(Dictionary<string, ObstacleField> fields)
        {
            var nodes = lanes.Nodes.ToDictionary(n => n.Id);
            var worst = fields.Keys.ToDictionary(k => k, k => (k, 9.0, "", 0.0, 0.0));
            foreach (var e in lanes.Edges)
                foreach (var p in Along(e, nodes))
                    foreach (var f in fields)
                    {
                        // over the bumper's height range: from the kerb's top to a car's roof
                        double clear = f.Value.Clearance(p.X, p.Z, 0.3, 1.5, 3, out _, out _);
                        if (clear < worst[f.Key].Item2) worst[f.Key] = (f.Key, clear, e.Id, p.X, p.Z);
                    }
            return worst.Values.Select(w => (w.k, w.Item2, w.Item3, w.Item4, w.Item5)).ToList();
        }

        [Test]
        public void EveryLaneAndTurnKeepsClearOfEverySolidKind()
        {
            var near = Nearest(Fields(k => k.Traffic));
            foreach (var n in near) TestContext.WriteLine(FormattableString.Invariant($"{n.Kind}: {n.Clear:0.00} m, lane {n.Lane} at ({n.X:0.0}, {n.Z:0.0})"));
            int posts = WalkSignals(city, lanes).Count;
            TestContext.WriteLine($"{posts} walk signals");
            Assert.That(posts, Is.GreaterThan(280), "nearly every signalled crossing has its two");
            Assert.That(near.Count, Is.GreaterThanOrEqualTo(9), "kinds checked");
            Assert.That(near.Where(n => n.Clear < HalfCar).Select(n => FormattableString.Invariant($"a {n.Kind} {n.Clear:0.00} m from the middle of lane {n.Lane} at ({n.X:0.0}, {n.Z:0.0})")), Is.Empty);
        }

        [Test]
        public void ALampInALaneGoesRed()
        {
            var e = lanes.Edges.First(l => l.Kind == "lane" && l.Path != null && l.Path.Count > 1);
            var field = new ObstacleField();
            field.AddCircle(e.Path[0].X, e.Path[0].Z, 0.2, 0, 2);
            Assert.That(Nearest(new Dictionary<string, ObstacleField> { ["lamp"] = field }).Single().Clear, Is.LessThan(HalfCar));
        }

        [Test]
        public void TheCrowdKnowsItsSolidsAndMeetsNoOther()
        {
            foreach (string kind in new[] { "lamp", "hydrant", "bin", "bench", "tree" }) Assert.That(city.SolidCounts.TryGetValue(kind, out int n) ? n : 0, Is.GreaterThan(0), kind);
            // every solid the crowd does not know stands off its walk lines
            var other = Fields(k => k.Solid && !k.Crowd);
            other.Remove("walk signal");
            Assert.That(other.Keys, Is.Not.Empty);
            // and the walk signals, which it steers round, keep off the middle of every line too: a post on the line would jam the corner
            other["walk signal"] = WalkSignals(city, lanes);
            var faults = new List<string>();
            foreach (var link in city.Graph.Edges)
            {
                if (link.Reverse) continue;
                int steps = Math.Max(1, (int)Math.Ceiling(link.Length / 0.4));
                for (int i = 0; i <= steps; i++)
                {
                    double x = link.From.X + (link.To.X - link.From.X) * i / steps, z = link.From.Z + (link.To.Z - link.From.Z) * i / steps;
                    foreach (var f in other)
                        if (f.Value.Clearance(x, z, 0.3, 1.8, 2, out _, out _) < CrowdCity.BodyRadius)
                        {
                            faults.Add(FormattableString.Invariant($"{f.Key} on a walk line at ({x:0.0}, {z:0.0})"));
                            i = steps;
                            break;
                        }
                }
            }
            Assert.That(faults, Is.Empty);
        }
    }
}
