using NUnit.Framework;
using OpenCity.Smoke;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Tests
{
    public class SmokeArgsTests
    {
        [Test]
        public void OffWithoutSmokeFlag()
        {
            Assert.IsFalse(SmokeArgs.Parse(new[] { "OpenCity.exe", "-screen-width", "2560" }).Enabled);
        }

        [Test]
        public void ReadsBothFormsAfterTheSeparator()
        {
            var a = SmokeArgs.Parse(new[] { "OpenCity.exe", "-logFile", "x.log", "--", "--smoke", "--tier=high", "--warmup", "10",
                "--frames=1500", "--out", "test-results/a", "--shot", "high-1" });
            Assert.IsTrue(a.Enabled);
            Assert.AreEqual("HIGH", a.Tier);
            Assert.AreEqual(10, a.Warmup);
            Assert.AreEqual(1500, a.Frames);
            Assert.AreEqual("test-results/a", a.Out);
            Assert.AreEqual("high-1", a.Shot);
            CollectionAssert.IsEmpty(a.Problems);
        }

        [Test]
        public void RejectsBadNumbersAndShotNames()
        {
            var a = SmokeArgs.Parse(new[] { "--", "--smoke", "--frames", "zero", "--shot", "../evil" });
            Assert.AreEqual(2, a.Problems.Count);
        }

        [Test]
        public void PercentilesAndHitches()
        {
            var s = FrameStats.Summarize(new double[] { 10, 10, 10, 10, 10, 10, 10, 10, 40, 120 });
            Assert.AreEqual(10, s.P50);
            Assert.AreEqual(120, s.P95);
            Assert.AreEqual(120, s.Max);
            Assert.AreEqual(2, s.Over33Ms);
            Assert.AreEqual(1, s.Over100Ms);
        }

        [Test]
        public void ProjectHasTheFourTiersWithUrpAssets()
        {
            CollectionAssert.AreEqual(QualityTiers.Names, QualitySettings.names);
            for (int i = 0; i < QualityTiers.Names.Length; i++)
            {
                var asset = QualitySettings.GetRenderPipelineAssetAt(i);
                Assert.IsNotNull(asset, QualityTiers.Names[i]);
                StringAssert.StartsWith(QualityTiers.Names[i], asset.name);
            }
        }
    }
}
