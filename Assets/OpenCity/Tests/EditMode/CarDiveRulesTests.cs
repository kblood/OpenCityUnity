using GameSystems.PlayerState;
using GameSystems.Traffic;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Session;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane car-dive (BACKLOG 46): the rules the game takes from GameSystems for diving out of a moving car (BailOut) and jacking a
    /// moving one (CarjackOdds), as OpenCity uses them: the speeds, the hurt, the answers drivers give, and the facing that picks the
    /// door the player walks up to.
    /// </summary>
    public class CarDiveRulesTests
    {
        [Test]
        public void TheExitKeyDivesOutFrom15KmhAndNotBelow()
        {
            Assert.That(CarEntry.DiveSpeed * 3.6f, Is.EqualTo(15f).Within(0.01f));
            Assert.IsFalse(BailOut.Dives(CarEntry.StopSpeed), "a car rolling to a stop is left by the door");
            Assert.IsFalse(BailOut.Dives(4.0), "14 km/h: stop first");
            Assert.IsTrue(BailOut.Dives(4.2), "15 km/h and up: a dive");
        }

        [Test]
        public void TheDiveHurtsMoreTheFasterButNeverKillsFromFullHealth()
        {
            double slow = BailOut.Hurt(16 / 3.6), town = BailOut.Hurt(50 / 3.6), fast = BailOut.Hurt(100 / 3.6), wild = BailOut.Hurt(250 / 3.6);
            Assert.Greater(slow, 0);
            Assert.Less(slow, town);
            Assert.Less(town, fast);
            Assert.LessOrEqual(wild, BailOut.MaxHurt);
            var v = new Vitals();
            v.Damage(wild, "dive");
            Assert.IsFalse(v.Dead, "a dive alone never kills from full health");
            Assert.That(BailOut.LieSeconds(30 / 3.6), Is.InRange(BailOut.LieMin, BailOut.LieMax));
        }

        [Test]
        public void TheDiveGoesOutOfTheFreeDoorPreferringHisOwn()
        {
            Assert.AreEqual(1, BailOut.Side(true, true));
            Assert.AreEqual(-1, BailOut.Side(false, true));
            Assert.AreEqual(0, BailOut.Side(false, false));
            var (side, up, along) = BailOut.Launch(20);
            Assert.Greater(side, 0);
            Assert.Greater(up, 0);
            Assert.That(along, Is.EqualTo(20 * BailOut.CarryShare).Within(1e-9), "most of the car's speed carries on with him");
        }

        [Test]
        public void ASlowCarIsTakenWithATapAFasterOneWithFHeldUpTo25Kmh()
        {
            Assert.That(CarJack.MaxSpeed, Is.EqualTo((float)CarjackOdds.TapMaxMps).Within(1e-4f), "the standing steal keeps its 18 km/h");
            Assert.That(CarJack.HoldMaxSpeed * 3.6f, Is.EqualTo(25f).Within(0.01f));
            Assert.IsFalse(CarjackOdds.NeedsHold(3.0));
            Assert.IsTrue(CarjackOdds.NeedsHold(6.0));
            Assert.IsTrue(CarjackOdds.Takes(6.0, true));
            Assert.IsFalse(CarjackOdds.Takes(6.0, false), "a tap does not take a car at 22 km/h");
            Assert.IsFalse(CarjackOdds.Takes(9.0, true), "nor does a hold at 32 km/h");
            Assert.Greater(CarjackOdds.NoticeMetres, 2.45 + CarJack.ReachExtra, "the driver notices before the player is at the door");
            Assert.Less(CarjackOdds.NoticeMetres, CarJack.ChaseReach, "and not before the run begins");
        }

        [Test]
        public void SomeDriversFightSomeFleeMostGiveIn()
        {
            int comply = 0, resist = 0, flee = 0, standingFlee = 0;
            for (int i = 0; i < 2000; i++)
            {
                switch (CarjackOdds.For("traffic-" + i, 6.0, true))
                {
                    case CarjackResponse.Comply: comply++; break;
                    case CarjackResponse.Resist: resist++; break;
                    case CarjackResponse.Flee: flee++; break;
                }
                if (CarjackOdds.For("traffic-" + i, 0.0, false) == CarjackResponse.Flee) standingFlee++;
            }
            TestContext.WriteLine($"comply {comply}, resist {resist}, flee {flee} of 2000");
            Assert.That(flee, Is.InRange(200, 400), "about 15 % floor it");
            Assert.That(resist, Is.InRange(300, 500), "about 20 % fight");
            Assert.Greater(comply, flee + resist);
            Assert.AreEqual(0, standingFlee, "a standing car's driver cannot floor it away from a tap");
            Assert.AreEqual(CarjackOdds.For("traffic-77", 6.0, true), CarjackOdds.For("traffic-77", 6.0, true), "the same car answers the same way");
        }

        /// <summary>The crew-down follow-up from polish-4: of two doors about as near, the one the player faces gets the prompt.</summary>
        [Test]
        public void TheDoorHeFacesBeatsOneASpanNearerBehindHim()
        {
            Vector3 feet = Vector3.zero, forward = Vector3.forward;
            Vector3 ahead = new Vector3(0f, 0f, 1.05f), behind = new Vector3(0f, 0f, -0.95f);
            Assert.Less(EntryClaims.Score(1.05f, feet, forward, ahead), EntryClaims.Score(0.95f, feet, forward, behind));
            // a door plainly nearer still wins, faced or not
            Assert.Less(EntryClaims.Score(0.6f, feet, forward, -ahead * 0.6f), EntryClaims.Score(2.2f, feet, forward, ahead * 2.2f));
        }

        [Test]
        public void AFightAtTheDoorHurtsALittle()
        {
            Assert.That(PlaySession.JackStruggleHurt, Is.InRange(1.0, 10.0));
            Assert.That(CarjackOdds.ResistSeconds, Is.InRange(0.8, 3.0));
        }
    }
}
