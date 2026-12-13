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
        public void WindowGuardRunsOnlyForOffscreenSmokes()
        {
            Assert.IsTrue(SmokeWindowGuard.Requested(new[] { "OpenCity.exe", "-screen-width", "800", "--", "--smoke", "--offscreen" }));
            Assert.IsFalse(SmokeWindowGuard.Requested(new[] { "OpenCity.exe", "--", "--smoke", "--windowed" }));
            Assert.IsFalse(SmokeWindowGuard.Requested(new[] { "OpenCity.exe", "--offscreen", "--", "--smoke" }), "player options before -- are not smoke args");
            Assert.IsTrue(SmokeWindowGuard.Requested(new[] { "OpenCity.exe", "--smoke", "--offscreen" }), "no -- : the whole command line");
        }

        [Test]
        public void OnlyGpuRunsPrivateDesktopCountsAsPrivate()
        {
            Assert.IsTrue(SmokeDesktop.IsPrivateName("OpenCitySmoke-4242"));
            Assert.IsFalse(SmokeDesktop.IsPrivateName("Default"), "the user's desktop");
            Assert.IsFalse(SmokeDesktop.IsPrivateName("Sysinternals Desktop 1"), "another desktop the user can switch to");
            Assert.IsFalse(SmokeDesktop.IsPrivateName("OpenCitySmoke-"));
            Assert.IsFalse(SmokeDesktop.IsPrivateName(null), "not Windows");
            Assert.IsFalse(SmokeDesktop.Private, "the editor is on no private desktop");
        }

        [Test]
        public void ReadsDisplayModeAndScreenSize()
        {
            var a = SmokeArgs.Parse(new[] { "OpenCity.exe", "-batchmode", "-screen-width", "2560", "-screen-height", "1440", "--", "--smoke",
                "city-street", "--offscreen", "--capture-fps", "60" });
            Assert.IsTrue(a.Offscreen);
            Assert.IsFalse(a.Windowed);
            Assert.AreEqual(2560, a.Width);
            Assert.AreEqual(1440, a.Height);
            Assert.AreEqual(60, a.CaptureFps);
            Assert.AreEqual("city-street", a.Route);
            CollectionAssert.IsEmpty(a.Problems);

            // Without -screen-*: the project's default window size; old command lines (no mode flag) still parse clean.
            var b = SmokeArgs.Parse(new[] { "OpenCity.exe", "--", "--smoke", "--tier=LOW", "--windowed" });
            Assert.IsTrue(b.Windowed);
            Assert.AreEqual(1920, b.Width);
            Assert.AreEqual(1080, b.Height);
            CollectionAssert.IsEmpty(b.Problems);

            // A -screen-width after "--" is a route's business, not the screen's; both modes at once are refused.
            var c = SmokeArgs.Parse(new[] { "OpenCity.exe", "--", "--smoke", "--offscreen", "--windowed", "-screen-width", "800" });
            Assert.AreEqual(1920, c.Width);
            Assert.AreEqual(1, c.Problems.Count);
        }

        [Test]
        public void ReadsTheFrameBudget()
        {
            // Unset: -1, the route's default (16.6 ms on player-crowd, off elsewhere); 0 turns it off; a bad value is refused.
            Assert.AreEqual(-1f, SmokeArgs.Parse(new[] { "--", "--smoke", "player-crowd" }).FrameP95BudgetMs);
            Assert.AreEqual(16.6f, SmokeArgs.Parse(new[] { "--", "--smoke", "player-crowd", "--frame-p95-budget=16.6" }).FrameP95BudgetMs);
            Assert.AreEqual(0f, SmokeArgs.Parse(new[] { "--", "--smoke", "--frame-p95-budget", "0" }).FrameP95BudgetMs);
            Assert.AreEqual(1, SmokeArgs.Parse(new[] { "--", "--smoke", "--frame-p95-budget=fast" }).Problems.Count);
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

        [Test]
        public void MinimalKeepsTheBrowserPixelBudget()
        {
            // quality.js MINIMAL: ratio 0.8, at most 1.4e6 pixels. 1080p keeps 0.8; 1440p drops to the budget.
            Assert.AreEqual(0.8f, QualityTiers.BudgetScale(0.8f, 1.4e6f, 1600, 900), 1e-6f);
            Assert.AreEqual(0.8f, QualityTiers.BudgetScale(0.8f, 1.4e6f, 1920, 1080), 1e-6f);
            float s = QualityTiers.BudgetScale(0.8f, 1.4e6f, 2560, 1440);
            Assert.AreEqual(1.4e6f, 2560f * 1440f * s * s, 1e3f);
            Assert.AreEqual(0.8f, QualityTiers.BudgetScale(0.8f, 1.4e6f, 0, 0));
        }
    }
}
