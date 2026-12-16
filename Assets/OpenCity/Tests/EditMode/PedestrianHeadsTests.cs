using System.Linq;
using GameSystems.Traffic;
using NUnit.Framework;
using OpenCity.Traffic;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>The pedestrian signal heads: a pole at each end of a signalled crossing, the pair looking at each other across it from
    /// the pavement, lit as the junction's walk along the crossing's axis.</summary>
    public class PedestrianHeadsTests
    {
        GameObject root;

        [TearDown]
        public void TearDown()
        {
            if (root != null) Object.DestroyImmediate(root);
            PedestrianHeads.GroundY = 0.15f;
        }

        // A junction at (40, -12) (JS frame), carriageways 12 m wide: the crossing over the z+ arm walked along x at z = -2 between
        // walk nodes 1.9 m back from the kerbs (x 34 and 46), the one over the x+ arm walked along z at x = 50.
        static readonly SignalCrossing[] Crossings =
        {
            new SignalCrossing { Junction = "j:test", JunctionX = 40, JunctionZ = -12, FromX = 32.1, FromZ = -2, ToX = 47.9, ToZ = -2, Width = 3 },
            new SignalCrossing { Junction = "j:test", JunctionX = 40, JunctionZ = -12, FromX = 50, FromZ = -19.9, ToX = 50, ToZ = -4.1, Width = 3 },
        };

        [Test]
        public void TwoHeadsPerCrossingLookAtEachOtherFromThePavement()
        {
            var heads = PedestrianHeadLayout.Heads(Crossings);
            Assert.That(heads.Count, Is.EqualTo(4));
            var x = heads.Where(h => h.Axis == "x").ToArray();
            var z = heads.Where(h => h.Axis == "z").ToArray();
            Assert.That(x.Length, Is.EqualTo(2));
            Assert.That(z.Length, Is.EqualTo(2));
            foreach (var h in x)
            {
                // on the pavement beyond the kerb, out of the junction's side of the crossing
                Assert.That(h.X < 34 || h.X > 46, Is.True, $"x head at {h.X}");
                Assert.That(h.Z, Is.GreaterThan(-2 + 1.5));
                // looking across the crossing, at the far kerb
                Assert.That(h.LookX * (40 - h.X), Is.GreaterThan(0));
            }
            foreach (var h in z)
            {
                Assert.That(h.Z < -18 || h.Z > -6, Is.True, $"z head at {h.Z}");
                Assert.That(h.X, Is.GreaterThan(50 + 1.5));
                Assert.That(h.LookZ * (-12 - h.Z), Is.GreaterThan(0));
            }
            Assert.That(x[0].LookX * x[1].LookX + x[0].LookZ * x[1].LookZ, Is.EqualTo(-1).Within(1e-9));

            // a crossing well off the grid gets none
            var skew = new SignalCrossing { Junction = "j:test", JunctionX = 40, JunctionZ = -12, FromX = 30, FromZ = 0, ToX = 40, ToZ = 8, Width = 3 };
            Assert.That(PedestrianHeadLayout.Heads(new[] { skew }), Is.Empty);
        }

        [Test]
        public void HeadsShowTheWalkOfTheirAxis()
        {
            root = new GameObject("pedestrian heads");
            var heads = new PedestrianHeads();
            heads.Build(Crossings, root.transform);
            Assert.That(heads.Heads, Is.EqualTo(4));
            Assert.That(heads.Junctions, Is.EqualTo(1));
            var built = heads.HeadsOf("j:test");
            // JS x mirrored into Unity: the pair's faces look at each other
            var xs = built.Where(b => b.axis == "x").Select(b => b.renderer.transform).ToArray();
            Assert.That(Vector3.Dot(xs[0].forward, xs[1].forward), Is.LessThan(-0.99f));
            Assert.That(Vector3.Dot(xs[0].forward, xs[1].position - xs[0].position), Is.GreaterThan(0f), "a head looks towards the far kerb");

            Assert.That(heads.Apply("j:test", new SignalState { Green = "x", Interval = "green", WalkX = WalkLamp.Walk }), Is.True);
            Assert.That(heads.Describe("j:test"), Is.EqualTo("x=Walk(2) z=DontWalk(2)"));
            Assert.That(heads.Shown("j:test", "x"), Is.EqualTo(WalkLamp.Walk));
            heads.Apply("j:test", new SignalState { Green = "z", Interval = "green", WalkZ = WalkLamp.Clear });
            Assert.That(heads.Describe("j:test"), Is.EqualTo("x=DontWalk(2) z=Clear(2)"));
            Assert.That(heads.Apply("j:none", new SignalState()), Is.False);
        }

        [Test]
        public void TheFiguresHaveTheirOwnLampBits()
        {
            Assert.That(CarCatalog.PackWalk(WalkLamp.DontWalk), Is.EqualTo(16u));
            Assert.That(CarCatalog.PackWalk(WalkLamp.Walk), Is.EqualTo(32u));
            Assert.That(CarCatalog.PackWalk(WalkLamp.Clear), Is.EqualTo(96u));
            // the car lamps' bits stay clear of them
            foreach (SignalLamp lamp in System.Enum.GetValues(typeof(SignalLamp))) Assert.That(CarCatalog.PackLamp(lamp) & 112u, Is.Zero, lamp.ToString());
            var mesh = TrafficMeshes.PedestrianSignal();
            var colors = mesh.colors32;
            Assert.That(colors.Count(c => c.g == 255), Is.GreaterThan(0), "figure vertices");
            Assert.That(mesh.bounds.size.y, Is.GreaterThan(2.5f));
        }
    }
}
