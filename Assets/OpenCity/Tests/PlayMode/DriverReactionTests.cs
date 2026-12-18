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
            // the hands are up: both above the shoulders
            Assert.Greater(d.ArmL.End.position.y, d.ArmL.Upper.position.y + 0.1f, "left hand up: " + Where);
            Assert.Greater(d.ArmR.End.position.y, d.ArmR.Upper.position.y + 0.1f, "right hand up: " + Where);
            Assert.Contains(DriverReactions.Menacing + " " + DriverReactions.VictimId("traffic-5"), street.Reports, "he reports the gun");
            Assert.AreEqual(DriverReactions.Stage.Seated, d.Stage);
            // the gun away and the player off: he drives on
            aiming = false;
            motor.Teleport(new Vector3(-30f, 0.02f, 6f), 90f);
            yield return Until(() => street.Returned == 1, DriverReactions.ThreatOver + 2f, () => "back into the traffic: " + Where);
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
    }
}
