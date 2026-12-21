using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using GameSystems.PlayerState;
using GameSystems.Police;
using GameSystems.Vehicles;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.CityData;
using OpenCity.Player;
using OpenCity.Session;
using OpenCity.Traffic;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
using TrafficGraph = GameSystems.Traffic.TrafficGraph;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane police-escalation (BACKLOG 40, 56, 58) on <see cref="PolicePerceptionTests"/>' fixture (the real lane graph, no civilian
    /// traffic, the production player on a flat sheet at the spawn): a roadblock goes ahead of where the police believe he is heading,
    /// not where he is, with two cars across the road at three stars (three at four, the middle one the Tolvan box truck), closed lanes, a spike strip and
    /// posted officers, and all of it goes again; a car's front wheels on the strip burst their tyres; a shot tyre goes down in 4 s,
    /// is drawn squashed and pulls the car to its side; the helicopter circles the believed position and whoever it lights is known.
    /// Game time (60 frames a second captured).
    /// </summary>
    public class PoliceEscalationTests
    {
        const double SpawnX = 295.598, SpawnZ = 277.679;
        const string Tan = "tan-jacket";

        GameObject ground, player, cameraObject, wanted, traffic;
        PlayerMotor motor;
        CrimeReporter crime;
        TrafficRunner runner;
        PoliceHost police;
        PolicePerception perception;
        PlayerCar carA, carB;
        float groundY;

        [UnitySetUp]
        public IEnumerator Scene()
        {
            string path = Path.Combine(Application.dataPath, "OpenCity/Imported/CityExport~/graph.json");
            if (!File.Exists(path)) Assert.Ignore("no city export (node tools/fetch-opencity.mjs)");
            Time.captureFramerate = 60;
            var graph = CityLaneGraph.Parse(File.ReadAllText(path));
            traffic = new GameObject("TrafficHost");
            runner = traffic.AddComponent<TrafficRunner>();
            runner.Density = 0;
            runner.Record = false;
            runner.GameClock = true;
            Assert.IsTrue(runner.Begin(graph, 7, GameSystems.Traffic.Quality.High), "the traffic starts");
            var lane = runner.Traffic.NearestLane(SpawnX, SpawnZ);
            var on = TrafficGraph.SampleArc(lane, TrafficGraph.ProjectArc(lane, SpawnX, SpawnZ).S);
            groundY = on.HasY ? (float)on.Y : 0f;

            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2400f, 2f, 2400f);
            box.center = new Vector3((float)-SpawnX, groundY - 1f, (float)SpawnZ);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3((float)-SpawnX, groundY + 0.02f, (float)SpawnZ), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            motor.readDevices = false;
            cameraObject.AddComponent<PlayerCamera>().target = motor;
            runner.observer = player.transform;

            wanted = new GameObject("Wanted");
            crime = wanted.AddComponent<CrimeReporter>();
            crime.Reseed(7001);
            crime.Player = player.transform;
            crime.Look = () => Tan;
            police = wanted.AddComponent<PoliceHost>();
            police.Runner = runner;
            police.Crime = crime;
            police.Motor = motor;
            police.Wallet = new Wallet();
            police.Tier = "HIGH";
            police.Begin();
            perception = wanted.AddComponent<PolicePerception>();
            perception.Police = police;
            perception.Crime = crime;
            perception.Motor = motor;
            perception.Tier = "HIGH";
            police.Perception = perception;
            yield return Seconds(0.5f);
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            if (carA != null) Object.Destroy(carA.gameObject);
            if (carB != null) Object.Destroy(carB.gameObject);
            carA = carB = null;
            Object.Destroy(wanted);
            Object.Destroy(player);
            Object.Destroy(traffic);
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            yield return null;
            yield return null;
        }

        static void Line(FormattableString s) => TestContext.WriteLine(s.ToString(CultureInfo.InvariantCulture));

        static IEnumerator Seconds(float s)
        {
            for (int i = Mathf.CeilToInt(s * 60f); i > 0; i--) yield return null;
        }

        static IEnumerator Until(Func<bool> done, float seconds, Func<string> what)
        {
            for (int i = Mathf.CeilToInt(seconds * 60f); i > 0 && !done(); i--) yield return null;
            Assert.IsTrue(done(), what());
        }

        /// <summary>The police believe he is on the longest lane, 20 m in, heading along it, at <paramref name="stars"/>.</summary>
        WantedPoint Believe(int stars, out double heading)
        {
            var lane = runner.Traffic.Network.Lanes.Where(l => l.Length > 60).OrderByDescending(l => l.Length).First();
            var at = TrafficGraph.SampleArc(lane, 20);
            var p = new WantedPoint(at.X, at.HasY ? at.Y : 0, at.Z);
            heading = at.Yaw;
            crime.Level.Witnessed(Crimes.PoliceAssault, p, Time.time, atLeastStars: stars, officer: "test-officer");
            crime.Level.Identify("test-officer", p, null, Tan, heading, Time.time);
            Assert.AreEqual(stars, crime.Stars, "the stars");
            Assert.IsTrue(crime.Level.Heading.HasValue, "a believed heading");
            return p;
        }

        [UnityTest]
        public IEnumerator ARoadblockStandsAheadOfWhereTheyBelieveHeIsHeadingNotWhereHeIs()
        {
            police.enabled = false; // by hand: the host would raise its own the next frame
            perception.enabled = false;
            var believed = Believe(3, out double heading);
            var net = runner.Traffic.Network;
            var expected = RoadblockPlanner.Plan(net, believed.X, believed.Z, heading, 3, 30, 400);
            Assert.IsNotNull(expected, "a site on the road ahead of the belief");
            var truth = CrimeReporter.Js(motor.transform.position);
            var b = police.RaiseRoadblock(3, 30, 400, inSight: true);
            Assert.IsNotNull(b, "a roadblock");
            Line($"{b.Plan}; believed ({believed.X:0.0}, {believed.Z:0.0}), the player at ({truth.X:0.0}, {truth.Z:0.0})");
            Assert.AreEqual(expected.Lane, b.Plan.Lane, "the planner's site for the belief");
            Assert.AreEqual(expected.S, b.Plan.S, 1e-6);
            Assert.Less(b.Plan.Past(believed.X, believed.Z), -20, "ahead of where they believe he is");
            var fromTruth = RoadblockPlanner.Plan(net, truth.X, truth.Z, heading, 3, 30, 400);
            if (fromTruth != null) Assert.AreNotEqual(fromTruth.Lane + fromTruth.S, b.Plan.Lane + b.Plan.S, "not where he really is");
            var cars = runner.Traffic.Cars.Where(c => c.Role == "roadblock").ToList();
            Assert.AreEqual(2, cars.Count, "two police cars across the road at three stars");
            foreach (var c in cars)
            {
                Assert.IsTrue(c.Stationary && c.Speed == 0, c.Id + " stands");
                Assert.IsTrue(net.IsClosed(c.Edge), c.Id + "'s lane is closed to routing");
                Assert.IsTrue(OpenCity.Traffic.CarCatalog.IsPolice(c.Role) && OpenCity.Traffic.CarCatalog.Flashing(c.Role), "a police car with its bar flashing");
            }
            Assert.IsNotNull(b.Spikes, "a spike strip");
            Assert.IsTrue(b.Plan.HasSpikes);
            Assert.IsNull(b.HeavyId, "no truck at three stars");
            Assert.GreaterOrEqual(b.Posts.Count, 1, "an officer posted");
            foreach (var o in b.Posts)
            {
                Assert.IsTrue(o.Post && police.Officers.Contains(o));
                Assert.Greater(b.Plan.Past(CrimeReporter.Js(o.At).X, CrimeReporter.Js(o.At).Z), 0.5, "behind the cars");
            }
            var closed = cars.Select(c => c.Edge).ToList();
            police.ClearRoadblock("test");
            yield return null;
            Assert.IsNull(police.Block);
            Assert.AreEqual(0, runner.Traffic.Cars.Count(c => c.Role == "roadblock"), "the cars gone");
            foreach (string lane in closed) Assert.IsFalse(net.IsClosed(lane), lane + " open again");
            Assert.IsTrue(b.Spikes == null, "the strip gone");
            Assert.IsFalse(b.Posts.Any(o => police.Officers.Contains(o)), "the posted officers gone");
            // every lane across the road was closed, and is open again
            Assert.GreaterOrEqual(b.Closed.Count, closed.Distinct().Count(), "the lanes across closed");
            foreach (string lane in b.Plan.Lanes) Assert.IsFalse(net.IsClosed(lane), lane + " open again");
            // he stands where the block would go: it does not go up before his eyes
            Vector3 site = CrimeReporter.Engine(new WantedPoint(b.Plan.X, groundY, b.Plan.Z));
            motor.Teleport(site + Vector3.up * 0.05f, 0f);
            yield return null;
            Assert.IsNull(police.RaiseRoadblock(3, 30, 400), "never raised on top of him");
            Assert.IsNull(police.Block);
        }

        [UnityTest]
        public IEnumerator FourStarsCloseTheRoadWithThreeAndATruck()
        {
            police.enabled = false;
            perception.enabled = false;
            Believe(4, out _);
            var b = police.RaiseRoadblock(4, 30, 400, inSight: true);
            Assert.IsNotNull(b, "a roadblock");
            Line($"{b.Plan}");
            var cars = runner.Traffic.Cars.Where(c => c.Role == "roadblock").ToList();
            Assert.AreEqual(3, cars.Count, "three vehicles across the road, even where two share a lane");
            Assert.AreEqual(b.Plan.Cars.Count, b.Cars.Count, "every planned vehicle stands");
            Assert.IsNotNull(b.HeavyId, "a heavy vehicle in the middle");
            var heavy = cars.First(c => c.Id == b.HeavyId);
            // BACKLOG 24/56: the heavy unit is the Tolvan box truck in police paint, a traffic car the runner draws like the others
            Assert.AreEqual(PoliceHost.HeavyModel, heavy.ModelId);
            Assert.AreEqual(OpenCity.Traffic.CarCatalog.Tolvan, OpenCity.Traffic.CarCatalog.ModelOf(heavy), "its model over the police role");
            Assert.AreEqual(OpenCity.Traffic.CarCatalog.PolicePaint, OpenCity.Traffic.CarCatalog.PaintOf(heavy.Paint, heavy.Role), "police paint");
            Assert.IsTrue(OpenCity.Traffic.CarCatalog.Flashing(heavy.Role), "its bar flashing");
            Assert.AreEqual(7.75, heavy.Length, 1e-6, "the truck's traffic length (catalog.js TRAFFIC_PROFILES)");
            foreach (var c in cars.Where(c => c.Id != b.HeavyId))
                Assert.AreEqual(OpenCity.Traffic.CarCatalog.PoliceModel, OpenCity.Traffic.CarCatalog.ModelOf(c), c.Id + " is the police SUV");
            Assert.Greater(b.Plan.Past(heavy.Pose.X, heavy.Pose.Z), 3.0, "the truck stands behind the SUVs' line");
            // and on its lane, out of the junction: its box ends PoliceHost.HeavyEndClear m short of either end
            var lane = runner.Traffic.Network.Edge(heavy.Edge);
            OpenCity.Traffic.CarCatalog.LaneReach(OpenCity.Traffic.CarCatalog.Tolvan, heavy.YawOffset, out double ahead, out double behind);
            Line($"truck at s {heavy.S:0.00} of {lane.Length:0.00} m, reaching {behind:0.00} back and {ahead:0.00} on");
            Assert.GreaterOrEqual(heavy.S - behind, PoliceHost.HeavyEndClear - 1e-6, "clear of its lane's start");
            Assert.LessOrEqual(heavy.S + ahead, lane.Length - PoliceHost.HeavyEndClear + 1e-6, "clear of its lane's end");
            // no two of the block's vehicles stand through each other (their proxy boxes, CarCatalog.ProxyBoxes)
            for (int i = 0; i < cars.Count; i++)
                for (int j = i + 1; j < cars.Count; j++)
                {
                    double gap = Gap(Footprint(cars[i]), Footprint(cars[j]));
                    Line($"{cars[i].Id} / {cars[j].Id}: {gap:0.00} m apart");
                    Assert.Greater(gap, 0.0, $"{cars[i].Id} and {cars[j].Id} overlap");
                }
            police.ClearRoadblock("test");
            yield return null;
            Assert.IsNull(runner.Traffic.Get(heavy.Id), "the truck gone");
        }

        /// <summary>A roadblock car's box on the ground (JS frame: forward is (sin yaw, cos yaw)), its corners.</summary>
        static double[][] Footprint(GameSystems.Traffic.TrafficCar car)
        {
            var b = OpenCity.Traffic.CarCatalog.ProxyBoxes[OpenCity.Traffic.CarCatalog.ModelOf(car)];
            double yaw = car.Pose.Yaw, fx = Math.Sin(yaw), fz = Math.Cos(yaw), rx = fz, rz = -fx;
            double cx = car.Pose.X + fx * b[3], cz = car.Pose.Z + fz * b[3], hl = b[2] / 2, hw = b[0] / 2;
            return new[]
            {
                new[] { cx + fx * hl + rx * hw, cz + fz * hl + rz * hw }, new[] { cx + fx * hl - rx * hw, cz + fz * hl - rz * hw },
                new[] { cx - fx * hl - rx * hw, cz - fz * hl - rz * hw }, new[] { cx - fx * hl + rx * hw, cz - fz * hl + rz * hw },
            };
        }

        /// <summary>How far apart two convex footprints are (m, separating axes); negative: how deep they overlap.</summary>
        static double Gap(double[][] p, double[][] q)
        {
            double best = double.NegativeInfinity;
            foreach (var poly in new[] { p, q })
                for (int i = 0; i < poly.Length; i++)
                {
                    var a = poly[i];
                    var c = poly[(i + 1) % poly.Length];
                    double nx = c[1] - a[1], nz = a[0] - c[0], l = Math.Sqrt(nx * nx + nz * nz);
                    nx /= l; nz /= l;
                    double pMin = double.MaxValue, pMax = double.MinValue, qMin = double.MaxValue, qMax = double.MinValue;
                    foreach (var v in p) { double d = v[0] * nx + v[1] * nz; pMin = Math.Min(pMin, d); pMax = Math.Max(pMax, d); }
                    foreach (var v in q) { double d = v[0] * nx + v[1] * nz; qMin = Math.Min(qMin, d); qMax = Math.Max(qMax, d); }
                    best = Math.Max(best, Math.Max(qMin - pMax, pMin - qMax));
                }
            return best;
        }

        [UnityTest]
        public IEnumerator TheSpikeStripBurstsTheTyresThatRollOntoIt()
        {
            perception.enabled = false;
            Believe(3, out _);
            var b = police.RaiseRoadblock(3, 30, 400, inSight: true);
            Assert.IsNotNull(b, "a roadblock");
            var strip = b.Plan.Spikes;
            Vector3 middle = CrimeReporter.Engine(new WantedPoint(strip.X, 0, strip.Z));
            Vector3 forward = Quaternion.Euler(0f, CityPlacement.YawDegrees(strip.Yaw), 0f) * Vector3.forward;
            middle.y = groundY;
            // ground under the car wherever the strip lies
            var pad = ground.AddComponent<BoxCollider>();
            pad.size = new Vector3(40f, 2f, 40f);
            pad.center = middle - Vector3.up;
            carA = PlayerCar.Spawn("halden_suv", middle - forward * 3.4f + Vector3.up * 0.1f, Quaternion.LookRotation(forward));
            carA.AcceptInput = false;
            yield return Seconds(0.4f);
            Assert.AreEqual(0, carA.Tyres.Damaged, "not on it yet");
            // rolled on until the front wheels stand on the strip
            float front = Vector3.Dot(carA.Tyres.Contact(0) - middle, forward);
            carA.Place(carA.Model.position - forward * front + Vector3.up * 0.05f, carA.Model.rotation);
            yield return Until(() => carA.Tyres.Damaged >= 2, 1f, () => $"the front tyres burst: {carA.Tyres.Condition(0)}/{carA.Tyres.Condition(1)}, {police.SpikeHits} hit(s)");
            Assert.AreEqual(TireCondition.Flat, carA.Tyres.Condition(0));
            Assert.AreEqual(TireCondition.Flat, carA.Tyres.Condition(1));
            Assert.AreEqual(TireCondition.Intact, carA.Tyres.Condition(2), "the rear wheels are not on it");
            Assert.GreaterOrEqual(police.SpikeHits, 2);
            Assert.Less(carA.Rig.Chassis.TireProfiles[0].Grip, 0.5, "a flat grips less");
            Assert.AreEqual(2, carA.Tyres.Bursts);
        }

        [UnityTest]
        public IEnumerator AShotTyreGoesDownIsDrawnSquashedAndPullsToItsSide()
        {
            police.enabled = false;
            perception.enabled = false;
            Vector3 at = new Vector3((float)-SpawnX, groundY + 0.1f, (float)SpawnZ);
            carA = PlayerCar.Spawn("halden_suv", at + Vector3.right * 6f, Quaternion.identity);
            carB = PlayerCar.Spawn("halden_suv", at - Vector3.right * 6f, Quaternion.identity);
            carA.AcceptInput = carB.AcceptInput = false;
            yield return Seconds(0.5f);
            Assert.AreEqual(-1, carA.Tyres.Shot(carA.Model.position + Vector3.up * 3f), "a round over the roof misses the tyres");
            int wheel = carA.Tyres.Shot(carA.Tyres.Hub(0) + carA.Model.right * 0.1f);
            Assert.AreEqual(0, wheel, "the round by the front wheel hits its tyre");
            Assert.AreEqual(TireCondition.Punctured, carA.Tyres.Condition(0));
            yield return Seconds(2f);
            Assert.AreEqual(TireCondition.Punctured, carA.Tyres.Condition(0), "still going down at 2 s");
            Assert.Less(carA.Tyres.Pressure(0), 0.8);
            yield return Until(() => carA.Tyres.Condition(0) == TireCondition.Flat, 3f, () => "flat after 4 s: " + carA.Tyres.Condition(0));
            Transform steer = carA.Model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Steer_FL");
            Transform whole = carB.Model.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Steer_FL");
            // drawn flat (CarTyres.Look): the wheel sits lower with its rim round, the tyre squashed in a frame that does not spin
            if (steer != null && whole != null) Assert.Less(steer.position.y, whole.position.y - 0.05f, "drawn low on its flat");
            if (steer != null && whole != null) Assert.AreEqual(whole.localScale, steer.localScale, "the rim is not squashed with the tyre");
            // both coast from 14 m/s straight ahead: the flat one drifts toward the flat side
            float side = Mathf.Sign(Vector3.Dot(carA.Tyres.Hub(0) - carA.Model.position, carA.Model.right));
            Vector3 a0 = carA.Model.position, b0 = carB.Model.position;
            carA.Rig.Body.linearVelocity = Vector3.forward * 14f;
            carB.Rig.Body.linearVelocity = Vector3.forward * 14f;
            yield return Seconds(2.5f);
            float driftA = carA.Model.position.x - a0.x, driftB = carB.Model.position.x - b0.x;
            float yawA = Mathf.DeltaAngle(0f, carA.Model.eulerAngles.y), yawB = Mathf.DeltaAngle(0f, carB.Model.eulerAngles.y);
            Line($"flat FL (side {side}): drift {driftA:0.00} m, yaw {yawA:0.0} deg, {carA.Model.position.z - a0.z:0.0} m on; intact: drift {driftB:0.00} m, yaw {yawB:0.0} deg, {carB.Model.position.z - b0.z:0.0} m on");
            Assert.Less(Mathf.Abs(driftB), 0.3f, "the intact car runs straight");
            Assert.Greater(driftA * side, Mathf.Abs(driftB) + 0.25f, "the flat one pulls to its side");
            Assert.Less(carA.Model.position.z - a0.z, carB.Model.position.z - b0.z, "and drags");
        }

        [UnityTest]
        public IEnumerator TheHelicopterLightsHimAndThePoliceKnowHim()
        {
            var heli = wanted.AddComponent<PoliceHelicopter>();
            heli.Police = police;
            heli.Crime = crime;
            heli.Perception = perception;
            heli.Motor = motor;
            heli.SetTier("HIGH");
            perception.Helicopter = heli;
            police.Helicopter = heli;
            var me = CrimeReporter.Js(motor.transform.position);
            crime.Level.Witnessed(Crimes.PoliceAssault, me, Time.time, atLeastStars: 5, officer: "test-officer");
            Assert.AreEqual(5, crime.Stars);
            yield return null;
            Assert.IsTrue(heli.Flying, "five stars call the helicopter");
            Assert.AreEqual(HeliPhase.Arriving, heli.Pilot.Phase);
            Assert.AreEqual(LightShadows.Hard, heli.Spot.shadows, "HIGH: the searchlight casts a shadow");
            heli.SetTier("MINIMAL");
            Assert.AreEqual(LightShadows.None, heli.Spot.shadows, "MINIMAL: none");
            heli.SetTier("HIGH");
            // it comes in from 260 m and circles the believed position at its height
            yield return Until(() => heli.Pilot.Phase == HeliPhase.Overhead, 25f, () => $"overhead: {heli.Pilot.Phase} at ({heli.Pilot.X:0}, {heli.Pilot.Z:0})");
            Assert.That(heli.At.y - motor.transform.position.y, Is.EqualTo((float)HeliRules.Altitude).Within(4f));
            // the beam is where they believe he is (he stands there): it finds him, the helicopter knows him, and so do the police
            yield return Until(() => heli.Lit, 20f, () => $"lit: beam at {heli.BeamPoint}, the player at {motor.transform.position}");
            yield return Until(() => perception.Identified(PolicePerception.HelicopterId), 2f, () => "the helicopter identifies him in its beam");
            Assert.IsTrue(crime.Level.Identified, "the wanted level knows where he is");
            Assert.IsTrue(perception.KnownPosition(out var known));
            Assert.Less(Vector3.Distance(Flat(known), Flat(motor.transform.position)), 2f, "known where he stands");
            Assert.IsTrue(heli.Model != null && heli.Model.Find("Beam cone") != null && heli.Model.Find("Beam cone").gameObject.activeSelf, "the cone of light");
            // gone somewhere it never looked: the light stays on what they know, never on him
            Vector3 away = motor.transform.position + new Vector3(70f, 0f, 0f);
            motor.Teleport(away, 0f);
            Assert.IsTrue(perception.KnownPosition(out var before));
            for (int i = 0; i < 180; i++)
            {
                yield return null;
                if (!perception.KnownPosition(out var now) || Vector3.Distance(Flat(now), Flat(before)) > 1f) break; // someone saw him: fair
                Assert.Less(Vector3.Distance(Flat(heli.BeamPoint), Flat(before)), (float)(HeliRules.SweepRadius + HeliRules.BeamRadius + 4), "the beam searches the believed place");
                Assert.IsFalse(heli.Lit, "70 m off the beam is not lit");
            }
            // the stars go: it leaves
            police.StandDown();
            yield return null;
            Assert.IsFalse(heli.Flying, "sent home with the stand-down");
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
