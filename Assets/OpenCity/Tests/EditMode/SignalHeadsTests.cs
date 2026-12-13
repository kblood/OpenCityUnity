using System.Linq;
using GameSystems.Traffic;
using NUnit.Framework;
using OpenCity.Traffic;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>Lane U6: the signal faces show each approach its own lamp, so a protected left lights only the turning approach.</summary>
    public class SignalHeadsTests
    {
        GameObject root;

        [TearDown]
        public void TearDown()
        {
            if (root != null) Object.DestroyImmediate(root);
        }

        /// <summary>A four-way signalled junction at (40, -12) in the JS frame, one arterial lane in from each side.</summary>
        static LaneGraph Junction()
        {
            var j = new LaneIntersection { Id = "j:test", Mode = "signal", X = 40, Z = -12 };
            var g = new LaneGraph();
            g.Intersections.Add(j);
            (string id, double dx, double dz)[] ins = { ("in:x+", 1, 0), ("in:x-", -1, 0), ("in:z+", 0, 1), ("in:z-", 0, -1) };
            foreach (var (id, dx, dz) in ins)
            {
                g.Edges.Add(new LaneEdge { Id = id, Kind = "lane", Class = "arterial", DirectionX = dx, DirectionZ = dz });
                j.Incoming.Add(id);
            }
            return g;
        }

        [Test]
        public void ProtectedLeftLightsOnlyTheMatchingApproach()
        {
            root = new GameObject("signals");
            var heads = new SignalHeads();
            heads.Build(Junction(), null, root.transform);
            Assert.That(heads.Faces, Is.EqualTo(16));

            foreach (var (axis, sign) in new[] { ("x", 1), ("x", -1), ("z", 1), ("z", -1) })
            {
                string group = axis + ":" + sign;
                Assert.That(heads.Apply("j:test", new SignalState { Green = group, Interval = "green" }), Is.True);
                var faces = heads.FacesOf("j:test");
                Assert.That(faces.Count, Is.EqualTo(16));
                int arrows = 0;
                foreach (var (head, lamp, renderer) in faces)
                {
                    bool turning = head.Axis == axis && SignalHeadLayout.Approach(head) == sign;
                    Assert.That(lamp, Is.EqualTo(turning ? SignalLamp.Left : SignalLamp.Red), $"{group}: face {head.Axis} facing {head.Facing}");
                    if (!turning) continue;
                    arrows++;
                    // the arrow face looks back at the turning cars: against their travel (JS x mirrored into Unity)
                    var travel = axis == "x" ? new Vector3(-sign, 0, 0) : new Vector3(0, 0, sign);
                    Assert.That(Vector3.Dot(renderer.transform.forward, travel), Is.LessThan(-0.99f), $"{group}: arrow face direction");
                }
                Assert.That(arrows, Is.EqualTo(4), group);
                Assert.That(heads.Shown("j:test", out var lamps), Is.True);
                int index = (axis == "x" ? 0 : 2) + (sign > 0 ? 0 : 1);
                for (int a = 0; a < 4; a++) Assert.That(lamps[a], Is.EqualTo(a == index ? SignalLamp.Left : SignalLamp.Red), $"{group}: approach {a}");
            }

            // the left's clearance: amber for the turning approach, the held one stays red
            heads.Apply("j:test", new SignalState { Green = "x:-1", Interval = "clear" });
            Assert.That(heads.Describe("j:test"), Is.EqualTo("x+=Red x-=Amber z+=Red z-=Red"));
            // the through stage: both approaches of the axis green
            heads.Apply("j:test", new SignalState { Green = "z", Interval = "green" });
            Assert.That(heads.Describe("j:test"), Is.EqualTo("x+=Red x-=Red z+=Green z-=Green"));
        }

        [Test]
        public void LeftArrowHasItsOwnLampBit()
        {
            Assert.That(CarCatalog.PackLamp(SignalLamp.Left), Is.EqualTo(8u));
            Assert.That(CarCatalog.PackLamp(SignalLamp.Green), Is.EqualTo(4u));
            var board = TrafficMeshes.SignalBoard();
            var parts = board.colors32.Select(c => c.r / 25).Distinct().OrderBy(p => p).ToArray();
            Assert.That(parts, Is.EqualTo(new[] { 5, 6, 7, 8, 9 }), "red, amber, green, housing, left arrow");
        }
    }
}
