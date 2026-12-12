using NUnit.Framework;
using OpenCity.Smoke;

namespace OpenCity.Tests
{
    /// <summary>The crowd route's frame gate (U7b follow-up 3): the whole route and each view, instrumentation left out.</summary>
    public class FrameGateTests
    {
        static void Fill(FrameGate g, string view, int n, double ms) { for (int i = 0; i < n; i++) g.Add(view, ms); }

        [Test]
        public void PassesWhenRouteAndViewsAreInBudget()
        {
            var g = new FrameGate(16.6);
            Fill(g, "downtown", 100, 8);
            Fill(g, "plaza", 100, 12);
            Assert.IsTrue(g.Passes(out string problem), problem);
            Assert.AreEqual(200, g.Route.Count);
            CollectionAssert.AreEqual(new[] { "downtown", "plaza" }, g.Order);
        }

        [Test]
        public void ASlowViewFailsEvenWhenTheRouteIsFine()
        {
            var g = new FrameGate(16.6);
            Fill(g, "downtown", 900, 6);
            Fill(g, "plaza", 40, 26); // 4% of the route: the whole route's p95 stays at 6 ms
            Assert.AreEqual(6, g.Whole.P95, 1e-9);
            Assert.IsFalse(g.Passes(out string problem));
            StringAssert.Contains("view plaza", problem);
            StringAssert.DoesNotContain("route frame", problem);
            CollectionAssert.AreEqual(new[] { "plaza" }, g.FailingViews());
        }

        [Test]
        public void ASlowRouteFails()
        {
            var g = new FrameGate(16.6);
            for (int v = 0; v < 10; v++) { Fill(g, "v" + v, 18, 20); Fill(g, "v" + v, 2, 5); } // 10 views of 20 frames, each 90% slow
            Assert.IsFalse(g.Passes(out string problem));
            StringAssert.Contains("route frame p95 20.00", problem);
        }

        [Test]
        public void ShortViewsAreReportedNotGated()
        {
            var g = new FrameGate(16.6) { MinViewFrames = 20 };
            Fill(g, "long", 500, 5);
            Fill(g, "blip", 3, 40);
            Assert.IsTrue(g.Passes(out string problem), problem);
            StringAssert.Contains("\"blip\":{\"gated\":false", g.Json());
        }

        [Test]
        public void ExcludedFramesAreCountedNotGated()
        {
            var g = new FrameGate(16.6);
            Fill(g, "stop", 100, 7);
            for (int i = 0; i < 30; i++) g.Exclude();
            Assert.AreEqual(30, g.Excluded);
            Assert.AreEqual(100, g.Route.Count);
            Assert.IsTrue(g.Passes(out _));
            StringAssert.Contains("\"excludedFrames\":30", g.Json());
        }

        [Test]
        public void ZeroBudgetIsOff()
        {
            var g = new FrameGate(0);
            Fill(g, "x", 100, 50);
            Assert.IsTrue(g.Passes(out _));
            CollectionAssert.IsEmpty(g.FailingViews());
        }

        [Test]
        public void ThreadTimesAreKeptPerView()
        {
            var g = new FrameGate(16.6);
            g.Add("a", 10, 4, 5, 3, 2);
            g.Add("a", 11);
            var v = g.Get("a");
            Assert.AreEqual(2, v.Frame.Count);
            Assert.AreEqual(1, v.Main.Count);
            Assert.AreEqual(1, v.Gpu.Count);
            StringAssert.Contains("\"presentWait\":{\"n\":1", g.Json());
        }
    }
}
