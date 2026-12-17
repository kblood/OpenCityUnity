using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using GameSystems.PlayerState;
using GameSystems.Police;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Session;
using OpenCity.Traffic;
using OpenCity.Wanted;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;
using TrafficGraph = GameSystems.Traffic.TrafficGraph;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane police-perception (BACKLOG 54, 59, 108): the police know only what they see and hear. The fixture is
    /// <see cref="PoliceTests"/>' (the real lane graph, no civilian traffic, the production player on a flat sheet at the spawn) with
    /// <see cref="PolicePerception"/> and the session's knowledge mode: a report sends the units to the reported place, not to the
    /// player; an officer behind a wall does not identify him, one in view does within 1.5 s; a car or clothes changed unseen break the
    /// description, so a unit that sees him from outside close range does not identify him; out of the area unseen the stars cool.
    /// Game time (60 frames a second captured).
    /// </summary>
    public class PolicePerceptionTests
    {
        const double SpawnX = 295.598, SpawnZ = 277.679;
        const string Tan = "tan-jacket";
        static readonly VehicleDescription Blue = VehicleDescription.Of("car-blue", "mote_hatch", "hatchback", 0x2a4fb0);
        static readonly VehicleDescription Red = VehicleDescription.Of("car-red", "vireo_coupe", "coupe", 0xa1493d);

        GameObject ground, player, cameraObject, wanted, traffic, walls;
        PlayerMotor motor;
        CrimeReporter crime;
        TrafficRunner runner;
        PoliceHost police;
        PolicePerception perception;
        PoliceSearchHud hud;
        Wallet wallet;
        float groundY;
        VehicleDescription inCar;
        string wears = Tan;

        [UnitySetUp]
        public IEnumerator Scene()
        {
            string path = Path.Combine(Application.dataPath, "OpenCity/Imported/CityExport~/graph.json");
            if (!File.Exists(path)) Assert.Ignore("no city export (node tools/fetch-opencity.mjs)");
            Time.captureFramerate = 60;
            // NUnit keeps one fixture instance for every test: on foot in the reported clothes again
            inCar = null;
            wears = Tan;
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
            crime.Vehicle = () => inCar;
            crime.Look = () => wears;
            wallet = new Wallet();
            police = wanted.AddComponent<PoliceHost>();
            police.Runner = runner;
            police.Crime = crime;
            police.Motor = motor;
            police.Wallet = wallet;
            police.Tier = "HIGH";
            police.Begin();
            perception = wanted.AddComponent<PolicePerception>();
            perception.Police = police;
            perception.Crime = crime;
            perception.Motor = motor;
            perception.Tier = "HIGH";
            police.Perception = perception;
            hud = PoliceSearchHud.Attach(perception, crime, new VisualElement());
            Assert.IsTrue(crime.Level.Knowledge, "the session's knowledge mode");
            yield return Seconds(1f);
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            Object.Destroy(wanted);
            Object.Destroy(player);
            Object.Destroy(traffic);
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            if (walls != null) Object.Destroy(walls);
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

        /// <summary>An officer's report of a carjack at <paramref name="at"/> (engine; default where the player stands), described.</summary>
        IEnumerator Report(Vector3? at = null, VehicleDescription car = null)
        {
            var p = CrimeReporter.Js(at ?? motor.transform.position);
            crime.Level.Crime(Crimes.Carjack, p, new[] { new Witness("test-officer", 0.1, official: true) }, Time.time, car, null, Tan, true);
            yield return Until(() => crime.Stars >= 1, 2f, () => "a star: " + Where);
        }

        /// <summary>The police force frozen with no unit about: only the officers and units a test puts out look.</summary>
        void OnlyMine()
        {
            police.StandDown();
            police.enabled = false;
        }

        double Gap(PoliceUnit u)
        {
            var c = police.Force.Car(u);
            var me = CrimeReporter.Js(motor.transform.position);
            return c == null ? double.PositiveInfinity : Math.Sqrt((c.Pose.X - me.X) * (c.Pose.X - me.X) + (c.Pose.Z - me.Z) * (c.Pose.Z - me.Z));
        }

        string Where => FormattableString.Invariant($"stars {crime.Stars} {crime.State}, identified {crime.Level.Identified}, broken {crime.Level.ChangedDescription}, area {crime.Level.AreaRadius:0} m, units [{string.Join(", ", police.Force.Units.Select(u => $"{u} {Gap(u):0} m"))}], officers {police.Officers.Count}, eyes [{string.Join(", ", perception.Eyes.Select(e => e.Sighting + $" {e.Distance:0} m"))}], busts {police.Busts}, time {Time.time:0.0} s");

        /// <summary>An officer on foot <paramref name="metres"/> from the player, facing him.</summary>
        PoliceHost.Officer Facing(float metres, float bearing = 0f)
        {
            Vector3 me = motor.transform.position;
            Vector3 at = me + Quaternion.Euler(0f, bearing, 0f) * Vector3.forward * metres;
            at.y = groundY;
            Vector3 to = me - at;
            return police.PutOut(null, at, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
        }

        [UnityTest]
        public IEnumerator AReportSendsTheUnitsToThePlaceNotToTheUnseenPlayer()
        {
            // the crime reported at a road point about 75 m from where the player now stands (inside the area the police will search),
            // out of every unit's sight: they drive to the place, not to him
            var me = CrimeReporter.Js(motor.transform.position);
            var net = runner.Traffic.Network;
            var place = net.Lanes.Where(l => !net.IsClosed(l.Id)).Select(l => TrafficGraph.SampleArc(l, l.Length * 0.5))
                .OrderBy(p => Math.Abs(Math.Sqrt((p.X - me.X) * (p.X - me.X) + (p.Z - me.Z) * (p.Z - me.Z)) - 75)).First();
            double placeGap = Math.Sqrt((place.X - me.X) * (place.X - me.X) + (place.Z - me.Z) * (place.Z - me.Z));
            var placeEngine = CrimeReporter.Engine(new WantedPoint(place.X, groundY, place.Z));
            crime.UnitSees = (u, p) => false;
            yield return Report(placeEngine, Blue);
            Assert.AreEqual(WantedState.Reported, crime.State, Where);
            double arrivedAt = double.NaN, arrivedGap = double.NaN;
            float scene = float.NaN;
            for (int i = 0; i < 70 * 60 && (float.IsNaN(scene) || Time.time - scene < 3f); i++)
            {
                yield return null;
                foreach (var u in police.Force.Units)
                {
                    var c = police.Force.Car(u);
                    if (!u.Responding || !u.Arrived || !double.IsNaN(arrivedAt) || c == null) continue;
                    arrivedAt = Math.Sqrt((c.Pose.X - place.X) * (c.Pose.X - place.X) + (c.Pose.Z - place.Z) * (c.Pose.Z - place.Z));
                    arrivedGap = Gap(u);
                }
                if (float.IsNaN(scene) && police.OnScenes > 0) scene = Time.time;
                foreach (var o in police.Officers) Assert.IsFalse(perception.Identified(o), "nobody sees him: " + Where);
                Assert.AreNotEqual(WantedState.Pursuit, crime.State, "no pursuit of a player nobody sees: " + Where);
            }
            Line($"place {placeGap:0} m from the player; a unit arrived {arrivedAt:0.0} m from it and {arrivedGap:0} m from the player; on scene {police.OnScenes}; {Where}");
            Assert.IsFalse(double.IsNaN(arrivedAt), "a unit got to the reported place: " + Where);
            Assert.Less(arrivedAt, PoliceRules.ArriveSeen + 5, "at the reported place");
            Assert.Greater(arrivedGap, placeGap - PoliceRules.ArriveSeen - 5, "stopped at the place, not by the player");
            Assert.Greater(police.OnScenes, 0, "on scene");
            Assert.AreEqual(WantedState.Search, crime.State, "searching the area now: " + Where);
            Assert.IsFalse(crime.Level.Identified);
            Assert.AreEqual(0, police.Busts);
        }

        [UnityTest]
        public IEnumerator AnOfficerBehindAWallDoesNotIdentifyThePlayer()
        {
            OnlyMine();
            yield return Report();
            Vector3 me = motor.transform.position;
            walls = new GameObject("Wall");
            walls.transform.position = me + Vector3.forward * 7f + Vector3.up * (2f - 0.02f);
            walls.AddComponent<BoxCollider>().size = new Vector3(24f, 4f, 1f);
            var o = Facing(16f);
            float most = 0f;
            for (int i = 0; i < 5 * 60; i++)
            {
                yield return null;
                most = Mathf.Max(most, perception.Confidence(PolicePerception.OfficerId(o)));
                Assert.IsFalse(perception.Identified(o), "identified through a wall: " + Where);
            }
            Line($"most confidence {most:0.00}; {Where}");
            Assert.AreEqual(0f, most, "he never saw him");
            Assert.IsFalse(crime.Level.Identified);
            Assert.AreNotEqual(WantedState.Pursuit, crime.State);
        }

        [UnityTest]
        public IEnumerator AnOfficerInViewIdentifiesThePlayerWithinASecondAndAHalf()
        {
            OnlyMine();
            yield return Report();
            var o = Facing(25f);
            float from = Time.time;
            yield return Until(() => perception.Identified(o), 1.6f, () => "identified within 1.5 s: " + Where);
            float took = Time.time - from;
            Line($"identified at 25 m in {took:0.00} s; {Where}");
            Assert.Greater(took, 0.4f, "not at once");
            yield return Seconds(0.1f);
            Assert.AreEqual(WantedState.Pursuit, crime.State, "pursuit: " + Where);
            Assert.AreEqual(PolicePerception.OfficerId(o), crime.Level.IdentifiedBy);
            Assert.AreEqual(1f, perception.Detection, 1e-3f);
        }

        [UnityTest]
        public IEnumerator ACarSwappedUnseenBreaksTheDescriptionAndAUnitAtADistanceDoesNotIdentifyHim()
        {
            OnlyMine();
            inCar = Blue;
            yield return Report(null, Blue);
            Assert.IsTrue(crime.Level.Matches(Blue, Tan));
            yield return Seconds(0.5f);
            // into another car where nobody sees him
            inCar = Red;
            yield return Until(() => crime.Level.ChangedDescription, 1f, () => "broken: " + Where);
            yield return null;
            Assert.Contains(PoliceSearchHud.BrokenToast, hud.Toasts, "the HUD says so");
            // a unit 35 m off, looking his way
            var lane = runner.Traffic.NearestLane(SpawnX, SpawnZ);
            var unit = police.Force.SendFrom(lane.Id, Math.Min(lane.Length - 1, TrafficGraph.ProjectArc(lane, SpawnX, SpawnZ).S));
            Assert.IsNotNull(unit, "a unit");
            runner.Traffic.Halt(unit.Id, 1e6);
            yield return Seconds(0.2f);
            var car = police.Force.Car(unit);
            var ahead = new WantedPoint(car.Pose.X + Math.Sin(car.Pose.Yaw) * 35, groundY, car.Pose.Z + Math.Cos(car.Pose.Yaw) * 35);
            var spot = CrimeReporter.Engine(ahead);
            spot.y = groundY + 0.02f;
            motor.Teleport(spot, 0f);
            bool saw = false;
            for (int i = 0; i < 5 * 60; i++)
            {
                yield return null;
                saw |= perception.Sees(unit);
                Assert.IsFalse(perception.Identified(unit), "identified in another car at 35 m: " + Where);
            }
            Line($"seen {saw}, confidence {perception.Confidence(unit.Id):0.00}; {Where}");
            Assert.IsTrue(saw, "the unit saw him: " + Where);
            Assert.IsFalse(crime.Level.Identified);
            // a long close look still does it
            var close = CrimeReporter.Engine(new WantedPoint(car.Pose.X + Math.Sin(car.Pose.Yaw) * 6, groundY, car.Pose.Z + Math.Cos(car.Pose.Yaw) * 6));
            close.y = groundY + 0.02f;
            motor.Teleport(close, 0f);
            yield return Until(() => perception.Identified(unit), 4f, () => "identified on a close look: " + Where);
            yield return Seconds(0.1f);
            Assert.AreSame(Red, crime.Level.Description, "the new car is the wanted one now");
            Assert.IsFalse(crime.Level.ChangedDescription);
        }

        [UnityTest]
        public IEnumerator AnOutfitChangedOutOfSightIsNotRecognisedFromADistance()
        {
            OnlyMine();
            var outfit = player.AddComponent<PlayerOutfit>();
            outfit.Wallet = wallet;
            crime.Look = () => outfit.Id;
            yield return null;
            Assert.AreEqual(Tan, outfit.Id);
            Assert.IsTrue(outfit.JacketTint(out var before), "the jacket found on the player");
            yield return Report();
            Assert.AreEqual(Tan, crime.Level.Look);
            outfit.Wear(1);
            Assert.IsTrue(outfit.JacketTint(out var after));
            Line($"jacket {before} -> {after}, now {outfit.Id}");
            Assert.Greater(Mathf.Abs(before.r - after.r) + Mathf.Abs(before.g - after.g) + Mathf.Abs(before.b - after.b), 0.3f, "the jacket looks different");
            yield return Until(() => crime.Level.ChangedDescription, 1f, () => "broken: " + Where);
            var o = Facing(25f);
            bool saw = false;
            for (int i = 0; i < 4 * 60; i++)
            {
                yield return null;
                saw |= perception.Sees(o);
                Assert.IsFalse(perception.Identified(o), "recognised in other clothes at 25 m: " + Where);
            }
            Assert.IsTrue(saw, "the officer saw him: " + Where);
            Line($"not recognised; {Where}");
        }

        [UnityTest]
        public IEnumerator UnseenInsideTheAreaTheySearchAndOutsideItTheStarsCool()
        {
            crime.UnitSees = (u, p) => false;
            yield return Report();
            float from = Time.time;
            // a little way off, still inside the area: searched, not cooling
            motor.Teleport(motor.transform.position + new Vector3(0f, 0f, 30f), 0f);
            yield return Seconds((float)crime.Level.QuietSeconds + 3f);
            Line($"after {Time.time - from:0.0} s inside: {Where}");
            Assert.AreNotEqual(WantedState.Cooling, crime.State, "inside the area the stars do not cool: " + Where);
            Assert.AreNotEqual(WantedState.Pursuit, crime.State);
            Assert.IsTrue(crime.Level.InArea(CrimeReporter.Js(motor.transform.position)));
            // out of it, unseen
            motor.Teleport(motor.transform.position + new Vector3(0f, 0f, 260f), 0f);
            yield return Until(() => crime.State == WantedState.Cooling, 1f, () => "cooling once out of the area: " + Where);
            yield return Until(() => crime.Stars == 0, 8f, () => "the stars gone: " + Where);
            Line($"cleared at {Time.time - from:0.0} s; {Where}");
        }
    }
}
