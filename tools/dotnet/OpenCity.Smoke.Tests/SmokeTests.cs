using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.Smoke;

namespace OpenCity.Smoke.Tests
{
    public class SmokeArgsTests
    {
        [Test]
        public void OffWithoutTheSmokeFlag()
        {
            Assert.IsFalse(SmokeArgs.Parse(new[] { "OpenCity.exe", "-screen-width", "2560" }).Enabled);
        }

        [Test]
        public void ReadsTheFarmCommandLine()
        {
            // What the GPU farm runner passes (the --tier X form is rewritten to --tier=X by the farm).
            var a = SmokeArgs.Parse(new[] { "OpenCity.exe", "-screen-fullscreen", "0", "-screen-width", "2560", "-screen-height", "1440",
                "-force-d3d12", "-logFile", "C:/w/test-results/smoke/high/player.log", "--", "--smoke", "--tier=high", "--warmup", "300",
                "--frames", "1200", "--out", "C:/w/test-results/smoke/high", "--shot", "n09-high" });
            Assert.IsTrue(a.Enabled);
            Assert.AreEqual("test-scene", a.Route);
            Assert.AreEqual("HIGH", a.Tier);
            Assert.AreEqual(300, a.Warmup);
            Assert.AreEqual(1200, a.Frames);
            Assert.AreEqual("C:/w/test-results/smoke/high", a.Out);
            Assert.AreEqual("n09-high", a.Shot);
            CollectionAssert.IsEmpty(a.Problems);
        }

        [TestCase("--frames", "0")]
        [TestCase("--warmup", "-1")]
        [TestCase("--timeout", "5")]
        [TestCase("--shot", "../x")]
        public void RefusesBadValues(string name, string value)
        {
            CollectionAssert.IsNotEmpty(SmokeArgs.Parse(new[] { "--", "--smoke", name, value }).Problems);
        }
    }

    public class FrameStatsTests
    {
        [Test]
        public void NearestRankPercentilesAndHitches()
        {
            var values = new List<double>();
            for (int i = 1; i <= 100; i++) values.Add(i);
            values.Add(double.NaN); // dropped
            var s = FrameStats.Summarize(values);
            Assert.AreEqual(100, s.Count);
            Assert.AreEqual(50, s.P50);
            Assert.AreEqual(95, s.P95);
            Assert.AreEqual(99, s.P99);
            Assert.AreEqual(100, s.Max);
            Assert.AreEqual(50.5, s.Mean, 1e-12);
            Assert.AreEqual(67, s.Over33Ms);
            Assert.AreEqual(50, s.Over50Ms);
            Assert.AreEqual(0, s.Over100Ms);
        }

        [Test]
        public void EmptyGivesNaN()
        {
            Assert.IsNaN(FrameStats.Summarize(new double[0]).P50);
        }
    }
}
