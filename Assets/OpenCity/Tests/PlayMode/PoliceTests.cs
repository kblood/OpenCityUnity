using System;
using System.Collections;
using System.Collections.Generic;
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
using Object = UnityEngine.Object;
using TrafficGraph = GameSystems.Traffic.TrafficGraph;

namespace OpenCity.Tests
{
    /// <summary>
    /// The police (BACKLOG 19-21, <see cref="PoliceHost"/>) on the city's real lane graph (the pinned export's graph.json) with no civilian
    /// traffic, the production player standing on a flat ground sheet at the spawn and the wanted level of the session
    /// (<see cref="CrimeReporter"/>, an officer's report for the star): a star sends a car that comes to the player with the siren on, an
    /// officer gets out and arrests him (bail $150, back at the police station), patrols drive silent, and once the stars cool off with
    /// the player gone the units are back on patrol. Game time (60 frames a second captured), not the wall clock.
    /// </summary>
    public class PoliceTests
    {
        const double SpawnX = 295.598, SpawnZ = 277.679;
        GameObject ground, player, cameraObject, wanted, traffic;
        PlayerMotor motor;
        CrimeReporter crime;
        TrafficRunner runner;
        PoliceHost police;
        Wallet wallet;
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
            runner.GameClock = true; // the traffic on the captured game time, like the wanted level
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
            wallet = new Wallet();
            police = wanted.AddComponent<PoliceHost>();
            police.Runner = runner;
            police.Crime = crime;
            police.Motor = motor;
            police.Wallet = wallet;
            police.Tier = "HIGH";
            police.Begin();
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

        /// <summary>An officer's report of a carjack where the player stands: a star once it goes through (0.1 s).</summary>
        IEnumerator Wanted()
        {
            crime.Level.Crime(Crimes.Carjack, CrimeReporter.Js(motor.transform.position), new[] { new Witness("test-officer", 0.1, official: true) }, Time.time);
            yield return Until(() => crime.Stars >= 1, 2f, () => "a star: " + Where);
        }

        double Gap(PoliceUnit u)
        {
            var c = police.Force.Car(u);
            var me = CrimeReporter.Js(motor.transform.position);
            return c == null ? double.PositiveInfinity : Math.Sqrt((c.Pose.X - me.X) * (c.Pose.X - me.X) + (c.Pose.Z - me.Z) * (c.Pose.Z - me.Z));
        }

        string Where => FormattableString.Invariant($"stars {crime.Stars} {crime.State}, units [{string.Join(", ", police.Force.Units.Select(u => $"{u} {Gap(u):0} m"))}], officers {police.Officers.Count}, siren {police.SirenPlaying}, busts {police.Busts}, cash {wallet.Cash}, sim {runner.SimTime:0.0} s, time {Time.time:0.0} s");

        [UnityTest]
        public IEnumerator OneStarDispatchesACarThatReachesThePlayer()
        {
            yield return Wanted();
            yield return Until(() => police.Force.Responding > 0, 5f, () => "a unit dispatched: " + Where);
            float from = Time.time;
            yield return Until(() => police.Force.Units.Any(u => u.Responding && u.Arrived), 60f, () => "a unit arrived: " + Where);
            var unit = police.Force.Units.First(u => u.Responding && u.Arrived);
            var car = police.Force.Car(unit);
            Line($"{unit.Id} arrived {Time.time - from:0.0} s after the dispatch, {Gap(unit):0.0} m from the player; {Where}");
            Assert.Less(Gap(unit), PoliceRules.ArriveSeen, "it came to the player");
            Assert.AreEqual(PoliceForce.UnitRole, car.Role, "a responding unit (lights)");
            Assert.IsNotNull(car.Pursuit, "pursuit: runs signals");
            Assert.AreEqual(1, police.Force.Responding, "one star, one unit");
            yield return Until(() => police.Officers.Count > 0, 20f, () => "an officer out: " + Where);
        }

        [UnityTest]
        public IEnumerator TheSirenSoundsOnlyWhileTheUnitsRespond()
        {
            yield return Seconds(6f);
            Assert.IsFalse(police.SirenPlaying, "no siren with nobody wanted: " + Where);
            Assert.IsTrue(police.Force.Units.All(u => !u.Responding && !u.Siren), "patrols only: " + Where);
            yield return Wanted();
            yield return Until(() => police.SirenPlaying, 45f, () => "the siren of the unit coming: " + Where);
            var from = police.Siren.transform.position;
            Line($"siren at {Time.time:0.0} s, pitch {police.Siren.pitch:0.00}, {Where}");
            Assert.Less(Vector3.Distance(from, motor.transform.position), (float)PoliceRules.SirenRange + 2f, "heard within 70 m");
            crime.Level.Clear();
            yield return Until(() => !police.SirenPlaying, 0.5f, () => "silent once the stars are gone: " + Where);
            yield return Seconds(2f);
            Assert.IsFalse(police.SirenPlaying, Where);
            Assert.AreEqual(0, police.Force.Responding, Where);
        }

        [UnityTest]
        public IEnumerator BustedTakesTheBailAndRespawnsAtThePoliceStation()
        {
            Assert.AreEqual(350, wallet.Cash);
            int busted = -1;
            police.Busted += bail => busted = bail;
            yield return Wanted();
            yield return Until(() => police.Busts > 0, 90f, () => "busted: " + Where);
            Line($"busted at {Time.time:0.0} s: {Where}");
            Assert.AreEqual(150, busted, "the bail");
            Assert.AreEqual(200, wallet.Cash, "$150 off the cash");
            Assert.AreEqual("BUSTED · Bail $150", police.Banner);
            yield return Until(() => !police.Busting, 3f, () => "respawned: " + Where);
            var at = CrimeReporter.Js(motor.transform.position);
            double off = Math.Sqrt((at.X - PoliceHost.StationJs.x) * (at.X - PoliceHost.StationJs.x) + (at.Z - PoliceHost.StationJs.z) * (at.Z - PoliceHost.StationJs.z));
            Line($"respawned {off:0.00} m from the station; {Where}");
            Assert.Less(off, 1.5, "at the police station");
            Assert.AreEqual(0, crime.Stars, "the stars gone");
            Assert.AreEqual(0, police.Force.Responding, "every unit back on patrol");
            Assert.AreEqual(0, police.Officers.Count, "the officers gone");
            Assert.IsNotEmpty(police.Banner, "the screen still up a moment after the respawn");
            yield return Seconds(PoliceHost.BannerAfter + 0.2f);
            Assert.IsEmpty(police.Banner);
        }

        [UnityTest]
        public IEnumerator StarsExpireAndThePoliceGoBackOnPatrol()
        {
            int released = 0;
            police.Force.Released += _ => released++;
            yield return Wanted();
            yield return Until(() => police.Force.Responding > 0, 5f, () => "a unit dispatched: " + Where);
            yield return Seconds(2f);
            // away beyond the escape radius (56 m x 2.2) and out of the units' sight: 12 s unseen, then the heat cools
            float far = (float)(56 * CrimeReporter.RealCityRangeScale) + 25f;
            motor.Teleport(motor.transform.position + new Vector3(0f, 0f, far), 0f);
            // and out of their sight: the test's flat sheet has no buildings to hide behind, so a patrol passing within 97 m would see him
            crime.UnitSees = (u, p) => false;
            yield return Until(() => crime.State == WantedState.Cooling, 20f, () => "cooling: " + Where);
            Assert.IsFalse(police.SirenPlaying, "no siren while the level cools: " + Where);
            yield return Until(() => crime.Stars == 0, 6f, () => "the stars gone: " + Where);
            yield return Seconds(0.5f);
            Line($"cleared at {Time.time:0.0} s: released {released}; {Where}");
            Assert.Greater(released, 0, "the unit stood down");
            Assert.AreEqual(0, police.Force.Responding, Where);
            foreach (var u in police.Force.Units)
            {
                var car = police.Force.Car(u);
                Assert.AreEqual(PoliceForce.PatrolRole, car.Role, "on patrol: " + u);
                Assert.IsNull(car.Pursuit);
                Assert.IsNull(car.Response);
            }
            Assert.IsFalse(police.SirenPlaying);
        }
    }
}
