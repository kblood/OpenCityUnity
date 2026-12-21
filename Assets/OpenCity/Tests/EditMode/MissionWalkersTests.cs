using System;
using System.Collections.Generic;
using GameSystems.Crowd;
using NUnit.Framework;
using OpenCity.Crowd;

namespace OpenCity.Tests
{
    /// <summary>Lane mission-objectives: the mission walkers' route search (<see cref="MissionWalkers.Route(WalkGraph, WalkLink, double, double, List{WalkLink})"/>)
    /// over a hand-built walk graph: a 10 m block, an island nobody can reach and a crossing with a sidewalk detour.</summary>
    public class MissionWalkersTests
    {
        WalkGraph graph;
        readonly List<WalkLink> route = new List<WalkLink>();

        [SetUp]
        public void Build()
        {
            var nodes = new List<WalkNodeData>
            {
                // the block a b c d
                new WalkNodeData("a", 0, 0), new WalkNodeData("b", 10, 0), new WalkNodeData("c", 10, 10), new WalkNodeData("d", 0, 10),
                // an island
                new WalkNodeData("f", 50, 50), new WalkNodeData("g", 60, 50),
                // a crossing p-q, a detour p r s q, and a sidewalk on from q to t
                new WalkNodeData("p", 100, 0), new WalkNodeData("q", 110, 0), new WalkNodeData("r", 100, -2), new WalkNodeData("s", 110, -2),
                new WalkNodeData("t", 120, 0),
            };
            var edges = new List<WalkEdgeData>
            {
                Walk("a", "b"), Walk("b", "c"), Walk("c", "d"), Walk("d", "a"),
                Walk("f", "g"),
                new WalkEdgeData("p", "q", "crossing", "x1", null), Walk("p", "r"), Walk("r", "s"), Walk("s", "q"), Walk("q", "t"),
            };
            graph = WalkGraph.Build(nodes, edges, 0.15);
        }

        static WalkEdgeData Walk(string a, string b) => new WalkEdgeData(a, b, "sidewalk", null, null);

        WalkLink Link(string from, string to)
        {
            foreach (var l in graph.ById[from].Links) if (l.To.Id == to) return l;
            throw new ArgumentException($"no link {from}->{to}");
        }

        static string Path(List<WalkLink> links)
        {
            var parts = new List<string>();
            foreach (var l in links) parts.Add(l.ToString());
            return string.Join(" ", parts);
        }

        [Test]
        public void TheShortWayRoundTheBlockEndsAlongTheGoalsLine()
        {
            // from d to a, then to (10, 5) on b-c: a b c (15 m), not a d c (25 m)
            Assert.IsTrue(MissionWalkers.Route(graph, Link("d", "a"), 10.4, 5, route));
            Assert.AreEqual("a->b b->c", Path(route));
        }

        [Test]
        public void AGoalOnTheFirstLineIsOneLinkAndOneBehindTurnsAtTheCorner()
        {
            Assert.IsTrue(MissionWalkers.Route(graph, Link("d", "a"), 4, 0.5, route));
            Assert.AreEqual("a->b", Path(route));
            // walking a to b, the goal at 3 m behind: back from b along the same line
            Assert.IsTrue(MissionWalkers.Route(graph, Link("a", "b"), 3, 0.2, route));
            Assert.AreEqual("b->a", Path(route));
            Assert.AreSame(Link("a", "b").Twin, route[0]);
        }

        [Test]
        public void AnIslandCannotBeReached()
        {
            route.Add(Link("a", "b"));
            Assert.IsFalse(MissionWalkers.Route(graph, Link("d", "a"), 55, 50.3, route));
            Assert.AreEqual(0, route.Count);
        }

        [Test]
        public void ACrossingCostsItsWaitSoAShortDetourWins()
        {
            // over the crossing 10 + 6 m and 5 m on; round by r and s 14 m and 5 m on
            Assert.IsTrue(MissionWalkers.Route(graph, Link("r", "p"), 115, 0.3, route));
            Assert.AreEqual("p->r r->s s->q q->t", Path(route));
            foreach (var l in route) Assert.IsFalse(l.IsCrossing, l.ToString());
            // the detour is 4 m longer than the crossing: the wait must cost more than that
            Assert.Greater(MissionWalkers.CrossingCost, 4.0);
        }

        [Test]
        public void CornerToCornerRoutes()
        {
            Assert.IsTrue(MissionWalkers.Route(graph, graph.ById["a"], graph.ById["c"], route));
            Assert.AreEqual(2, route.Count);
            Assert.AreSame(graph.ById["a"], route[0].From);
            Assert.AreSame(graph.ById["c"], route[1].To);
            Assert.AreSame(route[0].To, route[1].From);
            Assert.IsTrue(MissionWalkers.Route(graph, graph.ById["a"], graph.ById["a"], route));
            Assert.AreEqual(0, route.Count);
            Assert.IsFalse(MissionWalkers.Route(graph, graph.ById["a"], graph.ById["g"], route));
        }
    }
}
