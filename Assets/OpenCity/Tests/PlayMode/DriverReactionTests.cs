using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// BACKLOG 12, <see cref="DriverReactions"/>: the production player on a flat ground with a gun aimed (the aim ray, as the session's
    /// crosshair gives it) at a street of one traffic car driving by (the fake street plays the driver with a copy of the player's
    /// body). The driver stops and puts his hands up within 2 s and reports the menacing; a driver who bails out leaves the car in the
    /// road with the engine running, free to take (registered with CarEntry, no carjack), and runs. Game time.
    /// </summary>
    public class DriverReactionTests
    {
        GameObject ground, player, cameraObject, host;
        PlayerMotor motor;
        DriverReactions drivers;
        Street street;
        Vector3 aimFrom;
        bool aiming;

        sealed class Street : DriverReactions.IStreet
        {
            public CarJack.TrafficCar Car;
            public bool Gone;
            public int Joined, Returned;
            public readonly List<string> Reports = new List<string>();
            public readonly List<GameObject> Bodies = new List<GameObject>();

            public void Near(Vector3 at, float radius, List<CarJack.TrafficCar> into)
            {
                if (!Gone && (Car.Position - at).magnitude < radius) into.Add(Car);
            }

            public bool Take(string id, out CarJack.TrafficCar car)
            {
                car = Car;
                if (Gone || id != Car.Id) return false;
                Gone = true;
                return true;
            }

            public GameObject Driver(out object who)
            {
                who = "driver";
                var body = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource));
                body.name = "Driver";
                var parts = body.GetComponents<Component>();
                for (int i = parts.Length - 1; i >= 0; i--)
                    if (!(parts[i] is Transform)) Object.DestroyImmediate(parts[i]);
                foreach (var b in body.GetComponentsInChildren<MonoBehaviour>(true)) b.enabled = false;
                foreach (var t in body.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
                Bodies.Add(body);
                return body;
            }

            public void Joins(GameObject body, object who, Vector3 feet, float yaw, Vector3 from)
            {
                Joined++;
                Object.Destroy(body);
            }

            public bool Flee(string id, float seconds, bool reckless) => true;

            public bool Return(string id, PlayerCar car)
            {
                Returned++;
                return true;
            }

            public void Report(string kind, Vector3 at, string victim, PlayerCar car) => Reports.Add(kind + " " + victim);
        }

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            EntryClaims.Reset();
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(0f, -1f, 0f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(-9f, 0.02f, 6f), Quaternion.Euler(0f, 90f, 0f));
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            motor.readDevices = false;
            cameraObject.AddComponent<PlayerCamera>().target = motor;
            // one car coming up the street at 7 m/s (+z), the player on the pavement beside its way
            street = new Street { Car = new CarJack.TrafficCar { Id = "traffic-5", Model = "mote_hatch", Paint = "#2d4664", Position = new Vector3(0f, 0f, -6f), Rotation = Quaternion.identity, Speed = 7f } };
            host = new GameObject("Drivers");
            drivers = host.AddComponent<DriverReactions>();
            drivers.Street = street;
            drivers.Player = player.transform;
            drivers.OnFoot = () => true;
            drivers.Driving = () => null;
            aimFrom = new Vector3(-9f, 1.55f, 6f);
            drivers.Aim = () =>
            {
                if (!aiming) return null;
                var d = drivers.Last;
                Vector3 at = d?.Car != null && d.Car.Model != null ? d.Car.Model.position : street.Car.Position;
                at += Vector3.up * 0.9f;
                return new Ray(aimFrom, (at - aimFrom).normalized);
            };
            yield return Seconds(0.5f);
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            aiming = false;
            var cars = new List<PlayerCar>();
            foreach (var d in drivers.Drivers) if (d.Car != null) cars.Add(d.Car);
            foreach (var c in drivers.Left) if (c != null && !cars.Contains(c)) cars.Add(c);
            Object.Destroy(host);
            foreach (var c in cars)
            {
                CarEntry.Unregister(c);
                if (c.Model != null) Object.Destroy(c.Model.gameObject);
                Object.Destroy(c.gameObject);
            }
            foreach (var b in street.Bodies) if (b != null) Object.Destroy(b);
            Object.Destroy(player);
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

        static float Speed(PlayerCar car) => car != null && car.Rig?.Body != null ? car.Rig.Body.linearVelocity.magnitude : -1f;

        string Where
        {
            get
            {
                var d = drivers.Last;
                return d == null ? "nobody reacted" : FormattableString.Invariant($"{d.Id} {d.Reaction} {d.Stage}, speed {Speed(d.Car):0.00} m/s, hands {d.HandsUp:0.00}, body {(d.Body != null)}, reports [{string.Join(", ", street.Reports)}]");
            }
        }

        [UnityTest]
        public IEnumerator AGunAimedAtADriverStopsHimWithHisHandsUpWithinTwoSeconds()
        {
            drivers.Force = DriverReactions.Reaction.HandsUp;
            aiming = true;
            float from = Time.time;
            yield return Until(() => drivers.Last != null, 0.25f, () => "the driver sees the gun: " + Where);
            var d = drivers.Last;
            Assert.AreEqual(DriverReactions.Reaction.HandsUp, d.Reaction, Where);
            Assert.IsNotNull(d.Car, "his car left the traffic for a player car");
            Assert.IsNotNull(d.Body, "a driver at the wheel");
            Assert.IsFalse(CarEntry.Cars.Contains(d.Car), "nobody's car to take while he sits in it");
            yield return Until(() => Speed(d.Car) < 0.3f && d.HandsUp >= 0.99f, 2f - (Time.time - from), () => "stopped, hands up: " + Where);
            Line($"stopped with the hands up {Time.time - from:0.00} s after the aim; {Where}");
            // the hands are up: both above the shoulders, and under the roof
            HandsUnderTheRoof(d);
            Assert.Contains(DriverReactions.Menacing + " " + DriverReactions.VictimId("traffic-5"), street.Reports, "he reports the gun");
            Assert.AreEqual(DriverReactions.Stage.Seated, d.Stage);
            // the gun away and the player off: he drives on
            aiming = false;
            motor.Teleport(new Vector3(-30f, 0.02f, 6f), 90f);
            yield return Until(() => street.Returned == 1, DriverReactions.ThreatOver + 2f, () => "back into the traffic: " + Where);
        }

        /// <summary>Both wrists over the shoulders, and the hands (<see cref="DriverReactions.HandOverWrist"/> over the wrist, fingers up)
        /// under the roof edge over the seat (the car data's anchor).</summary>
        static void HandsUnderTheRoof(DriverReactions.Driver d)
        {
            var car = d.Car.Model;
            float roof = CarFrame.Point(CarEntryData.Car(d.Car.Data.Id).Seat("driver").anchors.roofEdge).y;
            foreach (var arm in new[] { d.ArmL, d.ArmR })
            {
                float wrist = car.InverseTransformPoint(arm.End.position).y, shoulder = car.InverseTransformPoint(arm.Upper.position).y;
                Line($"{d.Car.Data.Id}: wrist {wrist:0.000} m, shoulder {shoulder:0.000} m, roof edge {roof:0.000} m (car frame)");
                Assert.Greater(wrist, shoulder + 0.04f, $"{arm.End.name} up over the shoulder");
                Assert.Less(wrist + DriverReactions.HandOverWrist, roof + 0.01f, $"{arm.End.name}'s fingers under the roof of the {d.Car.Data.Id}");
            }
        }

        /// <summary>2026-12-18: in the low Vireo coupe the hands went up through the roof (LOW): the lift follows the cabin.</summary>
        [UnityTest]
        public IEnumerator HandsUpStayUnderALowRoof()
        {
            street.Car = new CarJack.TrafficCar { Id = "traffic-6", Model = "vireo_coupe", Paint = "#7a1f1f", Position = new Vector3(0f, 0f, -6f), Rotation = Quaternion.identity, Speed = 7f };
            drivers.Force = DriverReactions.Reaction.HandsUp;
            aiming = true;
            yield return Until(() => drivers.Last != null, 0.25f, () => "the driver sees the gun: " + Where);
            var d = drivers.Last;
            Assert.AreEqual(DriverReactions.Reaction.HandsUp, d.Reaction, Where);
            yield return Until(() => d.HandsUp >= 0.99f, 2f, () => "hands up: " + Where);
            yield return null;
            HandsUnderTheRoof(d);
        }

        [Test]
        public void TheSeatedLiftFollowsTheCabin()
        {
            Assert.AreEqual(DriverReactions.SeatedLiftMax, DriverReactions.SeatedLift(1.0f, float.NaN), 1e-6f, "no roof known: the full lift");
            Assert.AreEqual(DriverReactions.SeatedLiftMax, DriverReactions.SeatedLift(1.0f, 2.0f), 1e-6f, "a high roof: the full lift");
            Assert.AreEqual(1.25f - DriverReactions.HandOverWrist - 1.0f, DriverReactions.SeatedLift(1.0f, 1.25f), 1e-6f, "a low roof: what it leaves");
            Assert.AreEqual(DriverReactions.SeatedLiftMin, DriverReactions.SeatedLift(1.2f, 1.25f), 1e-6f, "never below the least lift");
        }

        /// <summary>A driver who floored it is left alone while he flees, and a car released from the traffic (its id reused) reacts again:
        /// the floored set was never cleared.</summary>
        [UnityTest]
        public IEnumerator AFlooredDriversIdIsFreeAgainOnceReleased()
        {
            drivers.Force = DriverReactions.Reaction.FloorIt;
            Assert.AreEqual(1, drivers.Gunfire(street.Car.Position));
            Assert.AreEqual(1, drivers.Floored);
            Assert.IsTrue(drivers.IsFloored(street.Car.Id));
            Assert.AreEqual(0, drivers.Gunfire(street.Car.Position), "fleeing: not set off again");
            drivers.Release(street.Car.Id);
            Assert.IsFalse(drivers.IsFloored(street.Car.Id));
            Assert.AreEqual(1, drivers.Gunfire(street.Car.Position), "the id released: the car reacts afresh");
            Assert.AreEqual(2, drivers.Floored);
            // and with no release, once his flee is over
            yield return Seconds(DriverReactions.FleeSeconds + DriverReactions.FlooredGrace + 1.2f);
            Assert.IsFalse(drivers.IsFloored(street.Car.Id), "the flee over: free again");
            Assert.AreEqual(0, drivers.FlooredHeld, "nothing kept for good");
        }

        [UnityTest]
        public IEnumerator ADriverWhoBailsOutLeavesTheCarRunningForTheTaking()
        {
            drivers.Force = DriverReactions.Reaction.BailOut;
            aiming = true;
            yield return Until(() => drivers.Last != null, 0.25f, () => "the driver sees the gun: " + Where);
            var d = drivers.Last;
            var car = d.Car;
            Assert.AreEqual(DriverReactions.Reaction.BailOut, d.Reaction, Where);
            yield return Until(() => street.Joined == 1, 8f, () => "out and running: " + Where);
            Line($"{Where}");
            Assert.IsTrue(CarEntry.Cars.Contains(car), "the car is free to take (no carjack)");
            Assert.IsTrue(car.Running, "the engine runs");
            Assert.IsFalse(car.AcceptInput);
            Assert.Less(Speed(car), 0.5f, "left standing in the road");
            Assert.Contains(car, drivers.Left);
            Assert.AreEqual(1, drivers.Bailed);
            // nobody takes it: with the player well off and the car behind him, it is towed (the traffic cannot drive round it)
            aiming = false;
            yield return Seconds(1f);
            Assert.AreEqual(1, drivers.Left.Count, "still there while the player is close");
            motor.Teleport(car.Model.position + new Vector3(0f, 0.02f, -40f), 180f);
            cameraObject.transform.SetPositionAndRotation(motor.transform.position + Vector3.up * 2f, Quaternion.Euler(0f, 180f, 0f));
            yield return Until(() => drivers.Towed == 1, DriverReactions.TowSeconds + 1f, () => $"towed: left {drivers.Left.Count}, towed {drivers.Towed}");
            Assert.IsFalse(CarEntry.Cars.Contains(car), "no longer a car to take");
            Assert.AreEqual(0, drivers.Left.Count);
        }

        /// <summary>Lane smoke-flakes: sitting in a left car without driving it off does not make it his. It used to leave the tow
        /// list the moment he sat in it, and one left 12 m before a stop line held the car behind it for the rest of the session.</summary>
        [UnityTest]
        public IEnumerator ALeftCarHeOnlySatInIsStillTowed()
        {
            drivers.Force = DriverReactions.Reaction.BailOut;
            aiming = true;
            yield return Until(() => drivers.Last != null, 0.25f, () => "the driver sees the gun: " + Where);
            var car = drivers.Last.Car;
            yield return Until(() => street.Joined == 1, 8f, () => "out and running: " + Where);
            aiming = false;
            Assert.Contains(car, drivers.Left);
            // in the seat (the car stands still), then out again
            drivers.Driving = () => car;
            yield return Seconds(DriverReactions.TowSeconds * 0.5f);
            Assert.Contains(car, drivers.Left, "sat in, not driven: still a left car");
            drivers.Driving = () => null;
            motor.Teleport(car.Model.position + new Vector3(0f, 0.02f, -40f), 180f);
            cameraObject.transform.SetPositionAndRotation(motor.transform.position + Vector3.up * 2f, Quaternion.Euler(0f, 180f, 0f));
            yield return Seconds(DriverReactions.TowSeconds * 0.6f);
            Assert.AreEqual(0, drivers.Towed, "the clock runs from when he got out, not from when the driver did");
            yield return Until(() => drivers.Towed == 1, DriverReactions.TowSeconds + 1f, () => $"towed: left {drivers.Left.Count}, towed {drivers.Towed}");
            Assert.IsFalse(CarEntry.Cars.Contains(car), "towed off the street");
        }

        /// <summary>The other side of the rule: driven off (HisAfterMetres from where he sat down) a left car is his like any other,
        /// never towed under him when he parks it and walks away.</summary>
        [UnityTest]
        public IEnumerator ALeftCarHeDroveOffIsHisAndNotTowed()
        {
            drivers.Force = DriverReactions.Reaction.BailOut;
            aiming = true;
            yield return Until(() => drivers.Last != null, 0.25f, () => "the driver sees the gun: " + Where);
            var car = drivers.Last.Car;
            yield return Until(() => street.Joined == 1, 8f, () => "out and running: " + Where);
            aiming = false;
            Assert.Contains(car, drivers.Left);
            drivers.Driving = () => car;
            yield return Seconds(0.3f);
            Assert.Contains(car, drivers.Left, "only sat in so far");
            // he drives it off down the street
            car.Place(car.Model.position + car.Model.forward * (DriverReactions.HisAfterMetres + 4f), car.Model.rotation);
            yield return Seconds(0.3f);
            Assert.IsFalse(drivers.Left.Contains(car), "driven off: his now");
            drivers.Driving = () => null;
            motor.Teleport(car.Model.position + new Vector3(0f, 0.02f, -40f), 180f);
            cameraObject.transform.SetPositionAndRotation(motor.transform.position + Vector3.up * 2f, Quaternion.Euler(0f, 180f, 0f));
            yield return Seconds(DriverReactions.TowSeconds + 1.5f);
            Assert.AreEqual(0, drivers.Towed, "his car is never towed");
            Assert.IsTrue(CarEntry.Cars.Contains(car), "still there to take");
        }
    }
}
