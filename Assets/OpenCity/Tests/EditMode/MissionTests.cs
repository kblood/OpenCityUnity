using System;
using System.Collections.Generic;
using GameSystems.Missions;
using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.Missions;

namespace OpenCity.Tests
{
    /// <summary>U8: the mission data in the build, its re-mapped anchors, and Corner Courier through the director with a scripted player.</summary>
    public class MissionTests
    {
        MissionContent content;
        JsPoint me;

        [SetUp] public void Load() { content = MissionContent.Load(); me = content.Place("corner-courier/start"); }

        MissionDirector Director(IMissionVehicleLeg leg = null) => new MissionDirector(content, () => me, leg);

        [Test]
        public void TheExportAndItsPlacesAgree()
        {
            Assert.AreEqual(4, content.Catalog.Missions.Count);
            Assert.AreEqual(22, content.Catalog.Anchors.Count);
            foreach (var name in content.Catalog.Anchors.Keys) Assert.DoesNotThrow(() => content.Place(name), name);
            Assert.AreEqual("1704", content.PlacesSeed);
        }

        [Test]
        public void TheDistrictLabelNamesTheDistrictUnderThePlayerLikeTheBrowser()
        {
            var d = content.Districts;
            Assert.AreEqual(4, d.Entries.Count);
            // The Corner Courier start and the player spawn are in downtown: the browser prints "Ledger Heights" there.
            Assert.AreEqual("Ledger Heights", d.NameAt(me.X, me.Z));
            Assert.AreEqual("Ledger Heights", d.NameAt(295.598, 277.679));
            // The other real-world districts, by their boxes (OpenCity districts.js DISTRICTS names).
            Assert.AreEqual("Midrise", d.NameAt(-300, 300));
            Assert.AreEqual("Corridor", d.NameAt(-300, -300));
            Assert.AreEqual("Alderbank", d.NameAt(300, -300));
            // Off the map the nearest box wins, never a district the real world does not have.
            Assert.AreEqual("Ledger Heights", d.NameAt(2000, 300));
            Assert.AreEqual("Alderbank", d.NameAt(300, -2000));
        }

        [Test]
        public void CornerCourierAnchorsAreOnTheRealDowntownGrid()
        {
            var start = content.Place("corner-courier/start");
            var drop = content.Place("corner-courier/1");
            // OpenCity src/game/missions/places.js missionPlaces on the real city (pinned by tools/mission-places.mjs).
            Assert.AreEqual(310.248, start.X, 1e-3); Assert.AreEqual(272.679, start.Z, 1e-3);
            Assert.AreEqual(455.483, drop.X, 1e-3); Assert.AreEqual(20.0, drop.Z, 1e-3);
            Assert.AreEqual(0.16, start.Y, 1e-6);
        }

        [Test]
        public void EveryWalkLegHasARouteThatStartsAndEndsAtItsAnchors()
        {
            var r = content.Route("corner-courier/0", "corner-courier/1");
            Assert.NotNull(r);
            var a = content.Place("corner-courier/0"); var b = content.Place("corner-courier/1");
            Assert.AreEqual(a.X, r.Points[0][0], 1e-3); Assert.AreEqual(a.Z, r.Points[0][1], 1e-3);
            Assert.AreEqual(b.X, r.Points[r.Points.Length - 1][0], 1e-3); Assert.AreEqual(b.Z, r.Points[r.Points.Length - 1][1], 1e-3);
            double sum = 0;
            for (int i = 1; i < r.Points.Length; i++) sum += Math.Sqrt(Math.Pow(r.Points[i][0] - r.Points[i - 1][0], 2) + Math.Pow(r.Points[i][1] - r.Points[i - 1][1], 2));
            Assert.AreEqual(r.Length, sum, 0.01);
            // The limit fits the route (lane weapon-hold: the export's 160 s was too tight with traffic): a jog with lights
            // and 60 s to spare (a 1.5 m/s jog), rounded up to 10 s: about 335 s, so 340 s.
            double limit = 0;
            foreach (var mission in content.Catalog.Missions) if (mission.Id == "corner-courier") limit = mission.Objectives[1].Limit.Value;
            Assert.AreEqual(340, limit, 1e-9);
            Assert.Greater(limit, r.Length / MissionContent.LimitPace + MissionContent.LimitSlack - 1e-9);
            Assert.Less(r.Length / 4.55, limit * 0.4, "sprinting it takes about 91 s");
            Assert.NotNull(content.Route("spawn", "corner-courier/start"));
        }

        [Test]
        public void OnlyCornerCourierPlaysOnFoot()
        {
            foreach (var m in content.Catalog.Missions) Assert.AreEqual(m.Id != "corner-courier", MissionNeeds.NeedsCar(m), m.Id);
        }

        [Test]
        public void StartingTakesTheStartRingAndJ()
        {
            using var d = Director();
            me = new JsPoint(me.X + 10, me.Y, me.Z);
            Assert.IsFalse(d.Interact(), "10 m from the ring");
            me = content.Place("corner-courier/start");
            Assert.AreEqual("corner-courier", d.NearStart().Id);
            var model = new HudModel();
            d.Fill(model);
            Assert.AreEqual("J · Start mission · Corner Courier", model.MissionText);
            Assert.IsTrue(d.Interact());
            Assert.AreEqual("corner-courier", d.Mission.Id);
            Assert.AreEqual(1, d.ObjectivesEntered);
        }

        [Test]
        public void CornerCourierRunsToThePayout()
        {
            using var d = Director();
            d.Interact();
            var model = new HudModel();
            d.Fill(model);
            Assert.AreEqual("Pick up the envelope.", model.MissionText);
            StringAssert.StartsWith("Pax:", model.Dialogue);
            // objective 0 is where the player stands: clears after the 0.1 s hold
            for (int i = 0; i < 20 && d.ObjectiveIndex == 0; i++) d.Tick(1 / 60.0);
            Assert.AreEqual(1, d.ObjectiveIndex);
            d.Fill(model);
            Assert.AreEqual("Take the envelope to the courier drop. · 340s", model.MissionText);
            // walk to the drop in 100 s of game time, in steps
            var drop = content.Place("corner-courier/1");
            var from = me;
            for (int s = 0; s < 6000 && d.Mission != null; s++)
            {
                double f = s / 6000.0;
                me = new JsPoint(from.X + (drop.X - from.X) * f, from.Y, from.Z + (drop.Z - from.Z) * f);
                d.Tick(1 / 60.0);
            }
            Assert.IsNull(d.Mission);
            Assert.AreEqual(115, d.Wallet);
            d.Fill(model);
            Assert.AreEqual("Mission passed · Corner Courier · $115", model.Report);
            // again: repeatable, 35 more
            me = content.Place("corner-courier/start");
            d.Interact();
            for (int i = 0; i < 20 && d.ObjectiveIndex == 0; i++) d.Tick(1 / 60.0);
            me = drop;
            for (int i = 0; i < 20 && d.Mission != null; i++) d.Tick(1 / 60.0);
            Assert.AreEqual(115 + 150, d.Wallet);
            Assert.AreEqual(2, d.Completed["corner-courier"]);
        }

        [Test]
        public void TheTimeLimitFailsTheDropAndJRetriesIt()
        {
            using var d = Director();
            d.Interact();
            for (int i = 0; i < 20 && d.ObjectiveIndex == 0; i++) d.Tick(1 / 60.0);
            for (int i = 0; i < 340 * 60 + 30 && !d.Failed; i++) d.Tick(1 / 60.0);
            Assert.IsTrue(d.Failed);
            var model = new HudModel();
            d.Fill(model);
            Assert.AreEqual("Mission failed · Time ran out. · J to retry", model.MissionText);
            Assert.IsTrue(d.Interact());
            Assert.IsFalse(d.Failed);
            Assert.AreEqual(1, d.ObjectiveIndex);
            d.Fill(model);
            Assert.AreEqual("Take the envelope to the courier drop. · 340s", model.MissionText);
        }

        [Test]
        public void ACarMissionIsRefusedWithoutADriveLeg()
        {
            using var d = Director();
            me = content.Place("glass-invoice/start");
            var model = new HudModel();
            d.Fill(model);
            StringAssert.Contains("needs a car", model.MissionText);
            Assert.IsTrue(d.Interact());
            Assert.IsNull(d.Mission);
            d.Fill(model);
            StringAssert.Contains("needs a car", model.Report);
        }

        sealed class FakeLeg : IMissionVehicleLeg
        {
            public string Refusal(MissionDefinition m) => null;
            public bool Began, Ended, DrivingNow;
            public double Speed = 5;
            public JsPoint Car;
            public void BeginMission(MissionDefinition m, JsPoint at) { Began = true; Car = at; }
            public void EndMission() => Ended = true;
            public WorldTarget Target() => new WorldTarget { Id = "vehicle", Position = new WorldPoint(Car.X, Car.Y, Car.Z) };
            public WorldDriving Driving() => DrivingNow ? new WorldDriving { Id = "vehicle", Speed = Speed } : null;
            public VehicleFacts Facts() => new VehicleFacts { Health = 1 };
            public VehicleHud Hud() => new VehicleHud { Gear = "2", Heading = 1.5 };
        }

        [Test]
        public void ADriveLegPlugsInThroughTheInterface()
        {
            // Night Manifest: go to the truck, enter it, drive to the north transfer street, stop at the drop-off.
            var leg = new FakeLeg();
            me = content.Place("night-manifest/start");
            using var d = Director(leg);
            Assert.IsTrue(d.Interact());
            Assert.IsTrue(leg.Began);
            Assert.AreEqual(content.Place("night-manifest/vehicle").X, leg.Car.X, 1e-6);
            me = content.Place("night-manifest/0");
            for (int i = 0; i < 20 && d.ObjectiveIndex == 0; i++) d.Tick(1 / 60.0);
            Assert.AreEqual("enter", d.Objective.Type);
            leg.DrivingNow = true;
            for (int i = 0; i < 20 && d.ObjectiveIndex == 1; i++) d.Tick(1 / 60.0);
            Assert.AreEqual("go", d.Objective.Type);
            me = content.Place("night-manifest/2");
            for (int i = 0; i < 20 && d.ObjectiveIndex == 2; i++) d.Tick(1 / 60.0);
            Assert.AreEqual("deliver", d.Objective.Type);
            me = content.Place("night-manifest/3");
            leg.Speed = 0.5;
            for (int i = 0; i < 20 && d.Mission != null; i++) d.Tick(1 / 60.0);
            Assert.IsNull(d.Mission);
            Assert.IsTrue(leg.Ended);
            Assert.AreEqual(1050, d.Wallet);
        }

        [Test]
        public void TheMinimapUsesTheBrowsersZoom()
        {
            Assert.AreEqual(52.0, Minimap.RadiusFor(0), 1e-9);
            Assert.AreEqual(52 + 42.0, Minimap.RadiusFor(100), 1e-9);
            Assert.AreEqual(52 + 16.5, Minimap.RadiusFor(10), 1e-9);
            // a wanted area zooms the map out so its circle fits (90 m round the player: 108 m), never past 240 m
            Assert.AreEqual(52.0, Minimap.ViewRadius(0, 0, 0), 1e-9);
            Assert.AreEqual(108.0, Minimap.ViewRadius(0, 90, 0), 1e-9);
            Assert.AreEqual(Minimap.MaxWantedRadius, Minimap.ViewRadius(0, 150, 400), 1e-9);
            Assert.AreEqual(52 + 42.0, Minimap.ViewRadius(100, 20, 0), 1e-9);
            // Facing +z (JS yaw 0, heading 0) the map turns by 180 degrees, so a point ahead (+z) is up the panel (-y).
            var ahead = Minimap.Offset(0, 10, 0, 1);
            Assert.AreEqual(0, ahead.x, 1e-4); Assert.AreEqual(-10, ahead.y, 1e-4);
            // Facing +x (east, heading pi/2) a point east is up.
            var east = Minimap.Offset(10, 0, Math.PI / 2, 1);
            Assert.AreEqual(0, east.x, 1e-4); Assert.AreEqual(-10, east.y, 1e-4);
        }
    }
}
