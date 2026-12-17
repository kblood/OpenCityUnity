using GameSystems.PlayerState;
using NUnit.Framework;
using OpenCity.Session;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane weapon-hold: F9 and the zero-health heal are development-build only (<see cref="DownedPlayer"/>). A release build
    /// has no debug hit and no instant heal: a fade, the spawn, full health.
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

        [Test]
        public void ZeroHealthInAReleaseBuildFadesAndRespawnsInsteadOfHealing()
        {
            DownedPlayer.DevelopmentOverride = false;
            var vitals = new Vitals();
            int respawned = 0;
            var downed = new DownedPlayer(vitals) { Respawn = () => respawned++ };
            vitals.Damage(500, "test");
            Assert.IsTrue(vitals.Dead);
            downed.Tick(false, 1 / 60f);
            Assert.IsTrue(vitals.Dead, "no instant heal");
            Assert.IsTrue(downed.Down);
            float t = 1 / 60f;
            while (t < DownedPlayer.FadeOutSeconds * 0.9f) { downed.Tick(false, 1 / 60f); t += 1 / 60f; }
            Assert.IsTrue(vitals.Dead, "still down while the screen fades");
            Assert.Greater(downed.Fade, 0.8f);
            Assert.AreEqual(0, respawned);
            for (int i = 0; i < 120 && respawned == 0; i++) downed.Tick(false, 1 / 60f);
            Assert.AreEqual(1, respawned, "back at the spawn");
            Assert.AreEqual(100, vitals.Health);
            Assert.IsFalse(downed.Down);
            for (int i = 0; i < 120; i++) downed.Tick(false, 1 / 60f);
            Assert.AreEqual(0f, downed.Fade, 1e-4f, "faded back in");
            Assert.AreEqual(1, downed.Respawns);
        }
    }
}
