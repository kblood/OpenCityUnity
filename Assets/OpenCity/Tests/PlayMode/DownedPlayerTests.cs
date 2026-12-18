using GameSystems.PlayerState;
using NUnit.Framework;
using OpenCity.Session;

namespace OpenCity.Tests
{
    /// <summary>
    /// F9 is development-build only (<see cref="DownedPlayer"/>). Zero health in any build (BACKLOG 14): the DOWN screen for the
    /// browser's 1.8 s, a fade to black, the respawn (the hospital), full health, a fade back in; no instant heal.
    /// </summary>
    public class DownedPlayerTests
    {
        [TearDown] public void Clean() => DownedPlayer.DevelopmentOverride = null;

        [Test]
        public void F9DoesNothingInAReleaseBuild()
        {
            DownedPlayer.DevelopmentOverride = false;
            var vitals = new Vitals();
            var downed = new DownedPlayer(vitals);
            for (int i = 0; i < 10; i++) downed.Tick(true, 1 / 60f);
            Assert.AreEqual(100, vitals.Health);
            Assert.AreEqual(40, vitals.Armour);
            Assert.AreEqual(0, downed.DebugHits);
        }

        [Test]
        public void F9HitsInADevelopmentBuild()
        {
            DownedPlayer.DevelopmentOverride = true;
            var vitals = new Vitals();
            var downed = new DownedPlayer(vitals);
            downed.Tick(true, 1 / 60f);
            Assert.AreEqual(94.75, vitals.Health, 1e-9);
            Assert.AreEqual(30.25, vitals.Armour, 1e-9);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ZeroHealthShowsDownThenRespawnsAtTheHospital(bool development)
        {
            DownedPlayer.DevelopmentOverride = development;
            var vitals = new Vitals();
            int down = 0, respawned = 0, revived = 0;
            var downed = new DownedPlayer(vitals) { Downed = () => down++, Respawn = () => respawned++, Revived = () => revived++ };
            vitals.Damage(500, "test");
            Assert.IsTrue(vitals.Dead);
            downed.Tick(false, 1 / 60f);
            Assert.IsTrue(downed.Down);
            Assert.AreEqual(1, down, "the host takes the controls");
            float t = 0f;
            while (t < DownedPlayer.DownSeconds * 0.95f) { downed.Tick(false, 1 / 60f); t += 1 / 60f; }
            Assert.IsTrue(vitals.Dead, "no instant heal, in any build");
            Assert.AreEqual(1f, downed.Screen, 1e-4f, "the DOWN screen shows");
            Assert.AreEqual(0f, downed.Fade, 1e-4f, "not black yet");
            Assert.AreEqual(0, respawned);
            for (int i = 0; i < 120 && respawned == 0; i++) downed.Tick(false, 1 / 60f);
            Assert.AreEqual(1, respawned, "at the hospital once black");
            Assert.AreEqual(1f, downed.Fade, 1e-4f);
            Assert.AreEqual(100, vitals.Health);
            for (int i = 0; i < 180; i++) downed.Tick(false, 1 / 60f);
            Assert.IsFalse(downed.Down);
            Assert.AreEqual(0f, downed.Fade, 1e-4f, "faded back in");
            Assert.AreEqual(0f, downed.Screen, 1e-4f);
            Assert.AreEqual(1, revived, "controls back");
            Assert.AreEqual(1, downed.Respawns);
            Assert.AreEqual(1, downed.Deaths);
        }
    }
}
