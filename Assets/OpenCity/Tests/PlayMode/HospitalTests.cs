using System;
using System.Collections;
using System.Globalization;
using System.IO;
using GameSystems.PlayerState;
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
    /// BACKLOG 14: the player killed with a star on him (the police of the session on the city's real lane graph, the production player
    /// on a flat ground sheet) goes DOWN, and once the screen is black comes to at the nearest hospital (hospital-1, the export's
    /// anchor, from the spawn) with the $75 bill paid and no stars, on full health and with the controls back. Game time.
    /// </summary>
    public class HospitalTests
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
            wallet = new Wallet();
            police = wanted.AddComponent<PoliceHost>();
            police.Runner = runner;
            police.Crime = crime;
            police.Motor = motor;
            police.Wallet = wallet;
            police.Tier = "HIGH";
            police.Begin();
            yield return Seconds(0.5f);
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

        [Test]
        public void TheShippedHospitalsAreTheBrowsersFour()
        {
            var all = Hospitals.All;
            Assert.AreEqual(4, all.Count);
            Assert.AreEqual("hospital-1", all[0].Id);
            Assert.AreEqual(25, all[0].X, 0.01);
            Assert.AreEqual(13.65, all[0].Z, 0.01);
            Assert.AreEqual("hospital-3", Hospitals.Nearest(-500, -40).Id);
        }

        [UnityTest]
        public IEnumerator AKilledPlayerComesToAtTheNearestHospitalWithTheBillPaidAndNoStars()
        {
            crime.Level.Crime(Crimes.Carjack, CrimeReporter.Js(motor.transform.position), new[] { new Witness("test-officer", 0.1, official: true) }, Time.time);
            for (int i = 0; i < 120 && crime.Stars < 1; i++) yield return null;
            Assert.GreaterOrEqual(crime.Stars, 1, "a star before he goes down");
            Assert.AreEqual(350, wallet.Cash);

            var vitals = new Vitals();
            var trip = new HospitalTrip { Motor = motor, Wallet = wallet, Police = police, Crime = crime, Ground = (x, z) => new Vector3((float)-x, groundY, (float)z) };
            bool held = false;
            var downed = new DownedPlayer(vitals) { Downed = () => held = true, Respawn = trip.Arrive, Revived = () => held = false };
            vitals.Damage(1000, "test");
            float from = Time.time;
            bool sawDown = false;
            for (int i = 0; i < 6 * 60 && (downed.Respawns == 0 || downed.Down); i++)
            {
                downed.Tick(false, Time.deltaTime);
                sawDown |= downed.Screen > 0.99f && downed.Fade < 0.01f;
                yield return null;
            }
            Line($"down {Time.time - from:0.00} s; at {trip.Last.Id} ({motor.transform.position}), bill ${trip.LastBill}, cash ${wallet.Cash}, stars {crime.Stars}, health {vitals.Health}");
            Assert.IsTrue(sawDown, "the DOWN screen showed before the black");
            Assert.AreEqual(1, downed.Respawns);
            Assert.IsFalse(downed.Down, "the screen is clear again");
            Assert.IsFalse(held, "the controls are back");
            Assert.AreEqual("hospital-1", trip.Last.Id, "the nearest hospital to the spawn");
            var h = new Vector3((float)-trip.Last.X, groundY, (float)trip.Last.Z);
            Vector3 p = motor.transform.position;
            Assert.Less(new Vector2(p.x - h.x, p.z - h.z).magnitude, 3f, "at the hospital");
            Assert.AreEqual(75, trip.LastBill, "the browser's hospital bill");
            Assert.AreEqual(275, wallet.Cash);
            Assert.AreEqual(0, crime.Stars, "the wanted level cleared");
            Assert.AreEqual(100, vitals.Health);
            Assert.AreEqual(0, police.Officers.Count, "no officer left after him");
        }
    }
}
