using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.Session;
using OpenCity.Vehicles;

namespace OpenCity.Tests
{
    /// <summary>Lane perf-dealer: the numbers the owner build's "8-13 fps at the dealer" was read from.</summary>
    public class PerfMeasureTests
    {
        [Test]
        public void AScreenshotsFrameIsNotInTheHudsFps()
        {
            var fps = new FpsWindow();
            for (int i = 0; i < 40; i++) fps.Add(0.016);
            Assert.AreEqual(62.5, fps.Value, 0.5);
            fps.Add(0.45, false); // the picture read back and written
            for (int i = 0; i < 40; i++) fps.Add(0.016);
            Assert.AreEqual(62.5, fps.Value, 0.5, "left out with its time");
            for (int i = 0; i < 8; i++) fps.Add(0.1);
            Assert.AreEqual(10, fps.Value, 1.5, "slow frames of the game still show");
        }

        [Test]
        public void OtherProgramsOnTheCoresMakeAPhaseBusyNotTheGameItself()
        {
            var start = new CpuLoad { WallMs = 1000, MachineMs = 5000, OwnMs = 100, MainMs = 50, Frames = 10 };
            // 1 s: the game on 3 cores, the others on 10, 20 frames of 12 ms on the main thread
            var loaded = default(CpuLoad).Add(start, new CpuLoad { WallMs = 2000, MachineMs = 18000, OwnMs = 3100, MainMs = 290, Frames = 30 });
            Assert.AreEqual(3, loaded.OwnCores, 1e-9);
            Assert.AreEqual(10, loaded.OtherCores, 1e-9);
            Assert.AreEqual(12, loaded.MainCpuMs, 1e-9);
            Assert.IsTrue(loaded.Busy(16));
            // the game alone on 10 cores: its own cost
            var own = default(CpuLoad).Add(start, new CpuLoad { WallMs = 2000, MachineMs = 15500, OwnMs = 10100, MainMs = 950, Frames = 30 });
            Assert.IsFalse(own.Busy(16));
            Assert.IsFalse(default(CpuLoad).Busy(16));
        }

        [Test]
        public void TheMachinesAndTheProcesssClocksRunTogether()
        {
            if (!CpuClock.Available) Assert.Ignore("Windows only");
            var a = CpuLoad.Take(0);
            var w = System.Diagnostics.Stopwatch.StartNew();
            double x = 0;
            while (w.ElapsedMilliseconds < 400) x += System.Math.Sqrt(w.ElapsedTicks);
            var l = default(CpuLoad).Add(a, CpuLoad.Take(1));
            Assert.Greater(x, 0);
            Assert.GreaterOrEqual(l.WallMs, 399);
            Assert.Greater(l.OwnCores, 0.02, "this thread spun (little of it on a loaded PC)");
            Assert.LessOrEqual(l.MainMs, l.WallMs * 1.1);
            Assert.Greater(l.MachineMs, l.MainMs * 0.5);
        }

        [Test]
        public void TheControlsListStopsAtALine()
        {
            var tops = new float[] { 6, 28, 60, 92, 124 };
            Assert.AreEqual(0, ControlsPage.Stop(tops, 0, false), "the list's own top");
            Assert.AreEqual(60, ControlsPage.Stop(tops, 41, false), "down: the next line");
            Assert.AreEqual(28, ControlsPage.Stop(tops, 41, true), "up: the line before");
            Assert.AreEqual(60, ControlsPage.Stop(tops, 60, false));
            Assert.AreEqual(60, ControlsPage.Stop(tops, 60, true));
            Assert.AreEqual(124, ControlsPage.Stop(tops, 500, false), "never past the last line");
            Assert.AreEqual(0, ControlsPage.Stop(tops, 20, true));
            Assert.AreEqual(0, ControlsPage.Stop(new float[0], 20, true));
        }
    }
}
