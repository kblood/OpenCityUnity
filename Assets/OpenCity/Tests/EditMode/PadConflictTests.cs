using GameSystems.Missions;
using NUnit.Framework;
using OpenCity.Missions;
using MissionHost = OpenCity.Missions.MissionHost;
using OpenCity.Player;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane pad-indicators: one pad button does one thing in each context (conflicts the controls sheet found). On foot X with LT
    /// held is the reload only, never a car door; at a mission ring (or after a fail) d-pad right is the mission's, not the next gun.
    /// The device-level runs are in the PlayMode PadConflictPlayTests.
    /// </summary>
    public class PadConflictTests
    {
        [Test]
        public void XWithLtHeldIsTheReloadOnlyAndWithoutItTheDoor()
        {
            Assert.AreEqual(PadRules.XAction.None, PadRules.FootXAction(false, 0f));
            Assert.AreEqual(PadRules.XAction.None, PadRules.FootXAction(false, 1f), "LT alone does nothing to X");
            Assert.AreEqual(PadRules.XAction.Door, PadRules.FootXAction(true, 0f), "X alone: the car door, the bike, the window, the driver");
            Assert.AreEqual(PadRules.XAction.Door, PadRules.FootXAction(true, PadRules.TriggerHeld - 0.01f), "LT barely touched is not aiming");
            Assert.AreEqual(PadRules.XAction.Reload, PadRules.FootXAction(true, PadRules.TriggerHeld + 0.01f), "LT held: the reload");
            Assert.AreEqual(PadRules.XAction.Reload, PadRules.FootXAction(true, 1f));
        }

        [Test]
        public void DpadRightIsTheMissionsAtItsRingOrAfterAFailOnly()
        {
            var content = MissionContent.Load();
            JsPoint me = content.Place("corner-courier/start");
            using var director = new MissionDirector(content, () => me);
            Assert.IsNotNull(director.NearStart(), "standing in Corner Courier's start ring");
            Assert.IsTrue(MissionHost.ClaimsDpadRight(director, true, false, false), "at a ring d-pad right starts the mission (no gun step)");
            Assert.IsFalse(MissionHost.ClaimsDpadRight(director, true, true, false), "in a car d-pad right is the radio's dial");
            Assert.IsFalse(MissionHost.ClaimsDpadRight(director, false, false, false), "a menu up: the mission does not read the pad");
            Assert.IsFalse(MissionHost.ClaimsDpadRight(null, true, false, false), "no missions: the gun steps");

            Assert.IsTrue(director.Interact(), "the press starts Corner Courier");
            Assert.IsNull(director.NearStart(), "on a mission no ring is offered");
            Assert.IsTrue(MissionHost.ClaimsDpadRight(director, true, false, true), "the frame it started, the press is still the mission's");
            Assert.IsFalse(MissionHost.ClaimsDpadRight(director, true, false, false), "under way: d-pad right steps the gun again");
            director.Abandon();

            me = new JsPoint(me.X + 400.0, me.Y, me.Z + 400.0);
            Assert.IsNull(director.NearStart());
            Assert.IsFalse(director.Failed);
            Assert.IsFalse(MissionHost.ClaimsDpadRight(director, true, false, false), "away from any ring d-pad right steps the gun");
        }
    }
}
