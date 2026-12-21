using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using OpenCity.MissionCars;
using OpenCity.Session;
using OpenCity.Traffic;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using UnityEngine;
using UnityEngine.TestTools;
using CarCatalog = OpenCity.Traffic.CarCatalog;
using Object = UnityEngine.Object;
using TrafficGraph = GameSystems.Traffic.TrafficGraph;

namespace OpenCity.Tests
{
    /// <summary>
    /// BACKLOG 106: the fire truck (<see cref="FireResponse"/>) on the city's real lane graph with no other traffic: a car blows up at the
    /// spawn's kerb, the truck comes with its siren, puts the wreck out, goes home and leaves the traffic; and one the player takes keeps
    /// its kit. Game time (60 frames a second captured).
    /// </summary>
    public class FireResponseTests
    {
        const double X = 298.65, Z = 265;
        GameObject ground, traffic, host, me;
        TrafficRunner runner;
        CarWrecks wrecks;
        FireResponse fire;
        PlayerCar car;

        [UnitySetUp]
        public IEnumerator Scene()
        {
            string path = Path.Combine(Application.dataPath, "OpenCity/Imported/CityExport~/graph.json");
            if (!File.Exists(path)) Assert.Ignore("no city export (node tools/fetch-opencity.mjs)");
            Time.captureFramerate = 60;
            traffic = new GameObject("TrafficHost");
            runner = traffic.AddComponent<TrafficRunner>();
            runner.Density = 0;
            runner.Record = false;
            runner.GameClock = true;
            Assert.IsTrue(runner.Begin(CityLaneGraph.Parse(File.ReadAllText(path)), 7, GameSystems.Traffic.Quality.High), "the traffic starts");
            var lane = runner.Traffic.NearestLane(X, Z);
            var on = TrafficGraph.SampleArc(lane, TrafficGraph.ProjectArc(lane, X, Z).S);
            float y = on.HasY ? (float)on.Y : 0f;
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2400f, 2f, 2400f);
            box.center = new Vector3((float)-X, y - 1f, (float)Z);
            me = new GameObject("Me");
            me.transform.position = new Vector3((float)-X - 12f, y, (float)Z);
            runner.observer = me.transform;
            host = new GameObject("Car wrecks");
            wrecks = host.AddComponent<CarWrecks>();
            wrecks.Runner = runner;
            wrecks.Player = me.transform;
            fire = host.AddComponent<FireResponse>();
            fire.Runner = runner;
            fire.Wrecks = wrecks;
            fire.Player = me.transform;
            wrecks.Awaited = fire.Tends;
            wrecks.Ignited = (at, _) => fire.Call(at);
            wrecks.Exploded = (at, _) => fire.Call(at);
            car = PlayerCar.Spawn("mote_hatch", new Vector3((float)-X, y + 0.1f, (float)Z), Quaternion.identity);
            CarVehicleLeg.Park(car);
            CarEntry.Register(car);
            yield return Seconds(1f);
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            if (car != null) { CarEntry.Unregister(car); Object.Destroy(car.gameObject); }
            foreach (var o in new[] { host, traffic, ground, me }) if (o != null) Object.Destroy(o);
            yield return null;
            yield return null;
        }

        static IEnumerator Seconds(float s) { for (int i = Mathf.CeilToInt(s * 60f); i > 0; i--) yield return null; }

        IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            for (int i = Mathf.CeilToInt(seconds * 60f); i > 0 && !done(); i--) yield return null;
            Assert.IsTrue(done(), what + ": " + Where());
        }

        string Where()
        {
            var t = fire.TruckId != null ? runner.Traffic.Get(fire.TruckId) : null;
            return FormattableString.Invariant($"{fire.State}, truck {(t == null ? "none" : $"{t.Id} {t.Role} at ({t.Pose.X:0.0}, {t.Pose.Z:0.0}) {t.Speed:0.0} m/s")}, calls {fire.Calls}, sent {fire.Dispatches}, came {fire.Arrivals}, out {fire.PutOut}");
        }

        [UnityTest]
        public IEnumerator ItComesToAnExplosionPutsTheWreckOutAndGoesHome()
        {
            wrecks.Detonate(car);
            yield return null;
            Assert.AreEqual(1, fire.Calls, Where());
            Assert.AreEqual(0, fire.Dispatches, "it takes a moment to turn out");
            yield return Until(() => fire.Dispatches == 1, 15f, "a truck is sent");
            var truck = runner.Traffic.Get(fire.TruckId);
            Assert.AreEqual("tolvan_box", truck.ModelId);
            Assert.IsTrue(CarCatalog.Flashing(truck.Role));
            float sent = Time.time;
            yield return Seconds(1f);
            Assert.IsTrue(truck.Siren, "the traffic makes way for it");
            yield return Until(() => fire.Arrivals == 1, FireResponse.LongestDrive, "it gets there");
            var js = CrimeReporter.Js(car.Model.position);
            double d = Math.Sqrt((truck.Pose.X - js.X) * (truck.Pose.X - js.X) + (truck.Pose.Z - js.Z) * (truck.Pose.Z - js.Z));
            TestContext.WriteLine(FormattableString.Invariant($"there in {Time.time - sent:0} s, {d:0.0} m from the wreck"));
            Assert.That(d, Is.InRange(7.0, (double)FireResponse.There), "short of the wreck: " + Where());
            Assert.IsFalse(truck.Siren, "quiet at the fire");
            Assert.IsTrue(wrecks.Smouldering(car.Model.position, 5f, out _), "the wreck has not died down before the water came");
            fire.Call(car.Model.position + Vector3.right * 6f);
            Assert.AreEqual(1, fire.Dispatches, "a fire beside it is its too");
            yield return Until(() => fire.PutOut == 1, 30f, "the wreck is put out");
            Assert.Greater(CarFireEffects.Get().WaterPuffs, 10, "with water");
            yield return Until(() => fire.State == FireResponse.Phase.Leaving, 20f, "it leaves");
            Assert.AreEqual(CarCatalog.FireHomeRole, runner.Traffic.Get(fire.TruckId).Role);
            string id = fire.TruckId;
            yield return Until(() => fire.TruckId == null, 120f, "it goes home");
            Assert.IsNull(runner.Traffic.Get(id));
            Assert.AreEqual(1, fire.Dispatches);
        }

        [UnityTest]
        public IEnumerator ATruckTheTrafficLostIsLetGoAndSwitchedOffItLeavesNone()
        {
            wrecks.Detonate(car);
            yield return Until(() => fire.TruckId != null, 15f, "a truck is sent");
            Assert.IsTrue(runner.Take(fire.TruckId, out _, out _, out _), "as the carjack takes it");
            yield return null;
            Assert.AreEqual(FireResponse.Phase.Idle, fire.State);
            Assert.IsNull(fire.TruckId);
            fire.Call(car.Model.position);
            yield return Seconds(12f);
            Assert.AreEqual(1, fire.Dispatches, "the next one is some time in coming");
            fire.enabled = false;
            fire.Call(car.Model.position);
            Assert.AreEqual(2, fire.Calls, "switched off it takes no calls");
        }

        [UnityTest]
        public IEnumerator AStolenFireTruckKeepsItsKit()
        {
            var truck = PlayerCar.Spawn("tolvan_box", car.Model.position + Vector3.right * 12f, Quaternion.Euler(0f, 40f, 0f), null, CarCatalog.FireHex);
            try
            {
                yield return null;
                Assert.IsNull(StreetJack.FitFireKit(car), "not on a hatch");
                var kit = StreetJack.FitFireKit(truck);
                Assert.IsNotNull(kit);
                Assert.IsNull(truck.Model.Find("LightBar"), "the garage takes a LightBar for the police's");
                Bounds b = kit.GetComponent<MeshFilter>().sharedMesh.bounds;
                Assert.That(b.max.y, Is.InRange(truck.Data.DimensionsM.y, truck.Data.DimensionsM.y + 0.5f), "the ladder lies on its roof");
                Assert.That(b.size.x, Is.InRange(2.4f, 2.7f), "the panels lie on its sides");
            }
            finally { Object.Destroy(truck.gameObject); }
        }
    }
}
