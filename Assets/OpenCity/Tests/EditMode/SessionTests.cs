using System;
using System.Linq;
using NUnit.Framework;
using OpenCity.MissionCars;
using OpenCity.Missions;
using OpenCity.Session;
using OpenCity.Smoke;

namespace OpenCity.Tests
{
    /// <summary>The playable session: when it starts, what it offers, where its vehicles stand (play-session drives the rest of it).</summary>
    public class SessionTests
    {
        [TestCase(true, new[] { "OpenCity.exe" })]
        [TestCase(true, new[] { "OpenCity.exe", "-screen-fullscreen", "0", "-screen-width", "1920" })]
        [TestCase(true, new[] { "OpenCity.exe", "--", "--smoke", "plain-start", "--offscreen" })]
        [TestCase(false, new[] { "OpenCity.exe", "--", "--smoke" })]
        [TestCase(false, new[] { "OpenCity.exe", "--", "--smoke", "play-session" })]
        [TestCase(false, new[] { "OpenCity.exe", "--", "--smoke", "car-entry" })]
        public void StartingTheGameStartsTheSessionAndASmokeDoesNot(bool starts, string[] args) =>
            Assert.AreEqual(starts, PlayBoot.ShouldStart(SmokeArgs.Parse(args)));

        /// <summary>The cars of this build, without a player: which missions can be played is all it is asked.</summary>
        sealed class Leg : IMissionVehicleLeg
        {
            public string Refusal(GameSystems.Missions.MissionDefinition mission) => CarVehicleLeg.RefusalFor(mission);
            public void BeginMission(GameSystems.Missions.MissionDefinition mission, JsPoint at) { }
            public void EndMission() { }
            public GameSystems.Missions.WorldTarget Target() => null;
            public GameSystems.Missions.WorldDriving Driving() => null;
            public GameSystems.Missions.VehicleFacts Facts() => null;
            public VehicleHud Hud() => default;
        }

        [Test]
        public void OnlyMissionsThatCanBeFinishedAreOffered()
        {
            var content = MissionContent.Load();
            JsPoint me = content.Place("corner-courier/start");
            var all = new MissionDirector(content, () => me, new Leg());
            Assert.AreEqual(4, all.Offered().Count());
            var game = new MissionDirector(content, () => me, new Leg()) { HideRefused = true };
            CollectionAssert.AreEqual(new[] { "corner-courier" }, game.Offered().Select(m => m.Id).ToArray());
        }

        [Test]
        public void TheGapBetweenTwoFootprints()
        {
            // nose to tail, side by side, a corner over the other, and turned
            Assert.AreEqual(1.0, SessionMeter.BoxGap(0, 0, 0, 4, 2, 0, 5, 0, 4, 2), 1e-9);
            Assert.AreEqual(0.5, SessionMeter.BoxGap(0, 0, 0, 4, 2, 2.5, 1, 0, 4, 2), 1e-9);
            Assert.AreEqual(-0.5, SessionMeter.BoxGap(0, 0, 0, 4, 2, 1.5, 3, 0, 4, 2), 1e-9);
            Assert.AreEqual(1.0, SessionMeter.BoxGap(0, 0, 0, 4, 2, 4, 0, Math.PI / 2, 4, 2), 1e-9);
            Assert.AreEqual(0.0, SessionMeter.BoxGap(0, 0, Math.PI / 2, 4, 2, 0, 3, 0, 4, 2), 1e-9);
        }

        [Test]
        public void NoCarOrBikeStandsInAnotherNorInTheTraffic()
        {
            var cars = PlaySession.CarSpots;
            for (int i = 0; i < cars.Length; i++)
            {
                for (int k = i + 1; k < cars.Length; k++)
                    Assert.Greater(SessionMeter.BoxGap(cars[i].X, cars[i].Z, cars[i].Yaw, 4.9, 2, cars[k].X, cars[k].Z, cars[k].Yaw, 4.9, 2), 1.5, $"{cars[i].Id} and {cars[k].Id}");
                // a traffic car on the southbound lane (x 301.5)
                Assert.Greater(SessionMeter.BoxGap(cars[i].X, cars[i].Z, cars[i].Yaw, 4.9, 2, 301.5, cars[i].Z, 0, 4.5, 1.9), 0.5, cars[i].Id);
            }
        }
    }
}
