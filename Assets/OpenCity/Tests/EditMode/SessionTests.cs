using System;
using System.Collections.Generic;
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

        /// <summary>
        /// Lane polish-3: play-session runs in groups (the whole route ran past the 1800 s job limit on HIGH): core by default, every
        /// leg key in exactly the groups that name it, all of them for all, the user's --skip on top, and an unknown group refused.
        /// </summary>
        [Test]
        public void ThePlaySessionRouteRunsInGroups()
        {
            var core = PlaySessionRoute.SkipFor(null, null, out var chosen);
            CollectionAssert.AreEqual(new[] { "core" }, chosen);
            foreach (string leg in new[] { "walk", "save", "weapons", "harm", "polish", "deaths", "car", "map", "upright", "death", "costs", "weather" }) Assert.IsFalse(core.Contains(leg), leg);
            foreach (string leg in new[] { "bike", "mission", "witness", "jack", "police", "evade", "escalate", "drivers", "wreck", "parked", "doors", "indicators", "shops" }) Assert.IsTrue(core.Contains(leg), leg);
            var mission = PlaySessionRoute.SkipFor("mission", null, out _);
            Assert.IsFalse(mission.Contains("car") || mission.Contains("mission") || mission.Contains("mission-save"), "the mission drives the hatch over first");
            Assert.IsTrue(mission.Contains("map") && mission.Contains("walk"));
            Assert.IsEmpty(PlaySessionRoute.SkipFor("all", null, out var every));
            Assert.AreEqual(PlaySessionRoute.Groups.Length, every.Length);
            var some = PlaySessionRoute.SkipFor("police,vehicles", "save,polish", out _);
            Assert.IsFalse(some.Contains("jack") || some.Contains("doors") || some.Contains("indicators"));
            Assert.IsTrue(some.Contains("mission-save") && some.Contains("rotor"), "the older keys still leave out what they did");
            Assert.IsNull(PlaySessionRoute.SkipFor("core,nope", null, out _));
        }

        /// <summary>Lane test-diet: --legs runs those legs and the ones they need, nothing else; only tools/play-smoke.mjs may start the route.</summary>
        [Test]
        public void OneLegRunsWithTheLegsItNeeds()
        {
            var all = new HashSet<string>(PlaySessionRoute.Groups.SelectMany(g => g.Keys));
            string[] Run(string legs) => all.Except(PlaySessionRoute.SkipForLegs(legs, out _)).OrderBy(k => k, System.StringComparer.Ordinal).ToArray();
            CollectionAssert.AreEqual(new[] { "dealer" }, Run("dealer"));
            CollectionAssert.AreEqual(new[] { "car", "mission", "mission-save" }, Run(" Mission-Save "));
            CollectionAssert.AreEqual(new[] { "dealer", "harm", "weapons" }, Run("dealer,harm"));
            Assert.IsNull(PlaySessionRoute.SkipForLegs("dealer,nope", out _));
            Assert.IsNull(PlaySessionRoute.SkipForLegs(",", out _));
            foreach (var need in PlaySessionRoute.Needs) Assert.IsTrue(all.Contains(need.Key) && need.Value.All(all.Contains), need.Key);
            Assert.IsNull(PlaySessionRoute.Refusal("play-smoke"));
            StringAssert.Contains("tools/play-smoke.mjs", PlaySessionRoute.Refusal(null));
        }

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
        public void TheCityIsClosedWhereItsTilesEnd()
        {
            OpenCity.City.CityManifest.Tile T(int i, int j) => new OpenCity.City.CityManifest.Tile { i = i, j = j, minX = i * 100, maxX = i * 100 + 100, minZ = j * 100, maxZ = j * 100 + 100 };
            // an L: (0, 0), (1, 0), (0, 1)
            var edge = new CityEdge(new[] { T(0, 0), T(1, 0), T(0, 1) });
            Assert.AreEqual(8, edge.Sides.Count);
            Assert.AreEqual(49, edge.Distance(50, 50, out double nx, out double nz), 1e-9);
            Assert.AreEqual(9, edge.Distance(190, 50, out nx, out nz), 1e-9);
            Assert.AreEqual(1, nx);
            Assert.AreEqual(9, edge.Distance(150, 90, out nx, out nz), 1e-9, "the inner corner's side");
            Assert.AreEqual(1, nz);
            Assert.Less(edge.Distance(150, 101, out _, out _), 0);
            Assert.IsFalse(edge.Near(150, 50, 0, 0));
            Assert.IsTrue(edge.Near(150, 50, 20, 0), "20 m/s toward the edge");
            Assert.IsFalse(edge.Near(150, 50, -20, 0), "away from it");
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
    
        /// <summary>
        /// What the traffic kit's drivers see of the player's car: an obstacle's point within 2.05 m of their line and 0 to 19 m ahead.
        /// A car standing half way round a turn, its centre 2.7 m to the side of a passing car's line, is seen by a corner; one parked at
        /// the kerb beside the lane (centre 2.85 m off its middle) is not, so the lane is not stopped by it.
        /// </summary>
        [TestCase(2.7, 1.8, 50, true)]
        [TestCase(-2.7, 1.8, -50, true)]
        [TestCase(2.85, 6, 0, false)]
        [TestCase(-2.85, 6, 180, false)]
        [TestCase(4.5, 6, 0, false)]
        public void ThePlayersCarIsSeenByItsCorners(double side, double ahead, double degrees, bool seen)
        {
            // a traffic car at the origin heading +z (JS yaw 0): forward (sin, cos), its right (cos, -sin)
            var at = OpenCity.Traffic.TrafficRunner.Corners(side, ahead, degrees * Math.PI / 180, 3.85, 1.75);
            bool centre = Math.Abs(side) <= 2.05;
            bool corner = at.Any(p => p.y >= 0 && p.y < 19 && Math.Abs(p.x) <= 2.05);
            Assert.IsFalse(centre, "the centre alone is seen");
            Assert.AreEqual(seen, corner, string.Join(" ", at.Select(p => $"({p.x:0.00}, {p.y:0.00})")));
        }

        /// <summary>
        /// The box truck parked at the kerb (vehicles smoke, HIGH: a car passing it stood beside it 150 s, held "until he goes" when
        /// the player sat in): its body (2.44 x 7.58 m) 2.87 m off a passing car's line is seen neither by its outline (a point within
        /// 0.95 + 0.6 m of the line) nor by its corners (the centre test, 2.05 m). Pulled 0.4 m out into the lane, or turned out of the
        /// kerb, it is. Its mirror-to-mirror width (3.11 m) put the outline in the lane: the traffic kit gets the body.
        /// </summary>
        [TestCase(2.87, 0, 2.44, false)]
        [TestCase(-2.87, 0, 2.44, false)]
        [TestCase(2.87, 0, 3.11, true)]   // by the mirrors
        [TestCase(2.45, 0, 2.44, true)]   // out in the lane
        [TestCase(2.87, 25, 2.44, true)]  // its nose turned out into the lane
        public void AWideCarAtTheKerbIsSeenByItsBody(double side, double degrees, double width, bool seen)
        {
            const double length = 7.58, reach = GameSystems.Traffic.TrafficSystem.HalfWidth + GameSystems.Traffic.TrafficSystem.PassClearance;
            // beside the car's body: a traffic car at the origin heading +z, the truck's centre 1 m ahead of it
            double yaw = -degrees * Math.PI / 180 * Math.Sign(side); // + degrees: its nose toward the lane
            var truck = new GameSystems.Traffic.SpatialAgent { Id = "player-car", Kind = "player-car", Obstacle = true, Length = length, Width = width,
                Pose = new GameSystems.Traffic.TrafficPose(side, 1, yaw) };
            var outline = new System.Collections.Generic.List<(double X, double Z)>();
            Assert.IsTrue(GameSystems.Traffic.TrafficSystem.Outline(truck, outline));
            bool byOutline = outline.Any(p => p.Z >= 0 && p.Z < 19 && Math.Abs(p.X) < reach);
            var at = OpenCity.Traffic.TrafficRunner.Corners(side, 1, yaw, length, width);
            bool byCorner = at.Any(p => p.y >= 0 && p.y < 19 && Math.Abs(p.x) <= GameSystems.Traffic.TrafficSystem.PlayerPath);
            Assert.AreEqual(seen, byOutline || byCorner, $"outline {byOutline}, corners " + string.Join(" ", at.Select(p => $"({p.x:0.00}, {p.y:0.00})")));
            // a corner never reaches further into the lane than the outline does
            if (byCorner) Assert.IsTrue(byOutline, "a corner is seen where the outline is not");
        }

        /// <summary>
        /// Lane polish-4: the session meter's "cars ahead" of a standing traffic car counts the parked cars in its way too. A car 20 m
        /// along a 50 m lane heading +z; a car standing in the lane ahead, half out of it, or on the connector it takes next counts; one
        /// behind it, one drawn at the kerb (its side 1.8 m off the line), one in the next lane, or one past the junction with no
        /// connector given does not.
        /// </summary>
        [TestCase(0.0, 30.0, 0.95, true)]   // left in the lane, 10 m ahead
        [TestCase(1.9, 30.0, 0.95, true)]   // half out of the lane: the kit's drivers stop for its centre (2.05 m)
        [TestCase(2.0, 30.0, 1.16, true)]   // an SUV out from the kerb, its mirror 0.84 m off the line
        [TestCase(0.0, 10.0, 0.95, false)]  // behind it
        [TestCase(2.75, 30.0, 0.95, false)] // at the kerb beside the lane
        [TestCase(-3.5, 30.0, 0.95, false)] // in the next lane
        public void ParkedCarsInTheLaneAheadAreCounted(double x, double z, double halfWidth, bool counted)
        {
            var lane = Straight("lane", "lane", 0, 0, 0, 50);
            Assert.AreEqual(counted, SessionMeter.InTheWay(lane, 20, null, x, z, halfWidth));
        }

        [Test]
        public void AParkedCarInTheJunctionIsAheadOfTheCarAtItsLine()
        {
            var lane = Straight("lane", "lane", 0, 0, 0, 50);
            var across = Straight("across", "connector", 0, 50, 0, 62);
            Assert.IsFalse(SessionMeter.InTheWay(lane, 46, null, 0, 56, 0.95), "past the lane's end, no connector given");
            Assert.IsTrue(SessionMeter.InTheWay(lane, 46, across, 0, 56, 0.95), "in the box on its way across");
            Assert.IsFalse(SessionMeter.InTheWay(lane, 46, across, 6, 56, 0.95), "beside the box");
        }

        static GameSystems.Traffic.TrafficEdge Straight(string id, string kind, double x0, double z0, double x1, double z1)
        {
            var a = new GameSystems.Traffic.GraphPoint(x0, z0);
            var b = new GameSystems.Traffic.GraphPoint(x1, z1);
            double size = Math.Sqrt((x1 - x0) * (x1 - x0) + (z1 - z0) * (z1 - z0));
            var edge = new GameSystems.Traffic.TrafficEdge { Id = id, Kind = kind, A = a, B = b, Length = size };
            edge.Segments.Add(new GameSystems.Traffic.ArcSegment { A = a, B = b, Start = 0, Size = size, Yaw = Math.Atan2(x1 - x0, z1 - z0) });
            return edge;
        }
}
}
