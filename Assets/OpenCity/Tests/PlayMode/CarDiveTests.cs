using System.Collections;
using System.Globalization;
using NUnit.Framework;
using OpenCity.Combat;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane car-dive (BACKLOG 46) with the real player and car on a long flat floor: the exit key at speed dives out of the driver's
    /// door as a ragdoll that rolls along the road, the car rolls on with nobody at the wheel and coasts to a stop (then stands
    /// parked), and the player gets up where he lies with his controls back. Under 15 km/h the exit still asks to stop; a wall
    /// beside the driver's door sends him out of the passenger's.
    /// </summary>
    public class CarDiveTests
    {
        GameObject floor, player, wall, floorWall;
        PlayerCar car;
        CarEntry entry;
        PlayerMotor motor;

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureDeltaTime = 0f;
            if (car != null) { CarEntry.Unregister(car); if (car.Model != null) Object.Destroy(car.Model.gameObject); Object.Destroy(car.gameObject); }
            foreach (var o in new[] { player, floor, wall, floorWall }) if (o != null) Object.Destroy(o);
            yield return null;
            EntryClaims.Reset();
        }

        static void Line(System.FormattableString s) => TestContext.WriteLine(s.ToString(CultureInfo.InvariantCulture));

        static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        string Where => System.FormattableString.Invariant($"entry {entry.State} diving {entry.Diving} ({entry.Message}), car {(car != null && car.Rig != null ? car.Rig.SignedSpeed : -1):0.0} m/s parked {car?.Parked} driverless {car?.Driverless}, player {motor.transform.position}");

        /// <summary>The car at the far end of a 400 m floor, the player seated at its wheel.</summary>
        IEnumerator Seated(string id)
        {
            Time.captureDeltaTime = 1f / 60f;
            EntryClaims.Reset();
            floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(80f, 1f, 400f);
            car = PlayerCar.Spawn(id, new Vector3(0f, 0.1f, -170f), Quaternion.identity);
            car.AcceptInput = false;
            car.Parked = true;
            car.Running = false;
            CarEntry.Register(car);
            yield return Wait(1.2f);
            var data = CarEntryData.Car(id);
            Vector3 door = car.Model.TransformPoint(CarFrame.Point(data.Seat(CarEntry.Driver).entry)) + new Vector3(0.6f, 0f, 0f);
            door.y = 0.02f;
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), door, Quaternion.Euler(0f, -90f, 0f));
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            motor.readDevices = false;
            entry = player.AddComponent<CarEntry>();
            entry.readKeys = false;
            yield return Wait(0.5f);
            entry.Press();
            yield return null;
            float end = Time.time + 15f;
            while (entry.State != CarEntry.Phase.Seated && Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, "seated: " + Where);
            yield return Wait(0.5f);
        }

        /// <summary>Pushes the car up to <paramref name="speed"/> m/s along its nose (as if driven) and keeps it there a moment.</summary>
        IEnumerator Roll(float speed)
        {
            car.Parked = false;
            car.Running = true;
            for (float end = Time.time + 0.6f; Time.time < end;)
            {
                car.Rig.Body.linearVelocity = car.Model.forward * speed;
                yield return null;
            }
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator FAt40KmhDivesOutTheCarCoastsOnAndHeGetsUp()
        {
            yield return Seated("mote_hatch");
            float dived = -1f;
            PlayerCar divedFrom = null;
            entry.Dived += (c, v) => { divedFrom = c; dived = v; };
            Vector3 right = car.Model.right;
            yield return Roll(11f); // 40 km/h
            Vector3 carAt = car.Model.position, playerAt = motor.transform.position;
            entry.Press();
            yield return null;
            yield return null;
            Assert.IsTrue(entry.Diving, "the exit key at 40 km/h dives: " + Where);
            Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State);
            Assert.AreSame(car, divedFrom);
            Assert.That(dived, Is.EqualTo(11f).Within(1.5f), "the speed the host hurts him by");
            Assert.AreEqual(1, entry.LastDiveSide, "out of his own door, the driver's");
            Assert.IsTrue(car.Driverless && !car.AcceptInput && !car.Running, "nobody drives the car: " + Where);
            var pose = PlayerDeathPose.For(motor);
            Assert.AreEqual(PlayerDeathPose.Kind.Ragdoll, pose.Mode, "he is a ragdoll: " + pose.Problem);
            Assert.IsNull(entry.Prompt, "no prompt while he lies");

            // mid-roll: clear of the car, out on its driver's side, carried along the road
            yield return Wait(0.5f);
            var hips = pose.Ragdoll.Hips;
            Vector3 hipsAt = hips != null ? hips.worldCenterOfMass : motor.transform.position;
            float outSide = Vector3.Dot(hipsAt - car.Model.position, right);
            Line($"0.5 s after the dive: hips {Vector3.Dot(hipsAt - playerAt, car.Model.forward):0.0} m on, {outSide:0.00} m out from the car's centre, car {car.Rig.SignedSpeed:0.0} m/s");
            Assert.Greater(outSide, car.Data.DimensionsM.x * 0.5f, "he left through the driver's side");
            Assert.Greater(Vector3.Dot(hipsAt - playerAt, car.Model.forward), 1.5f, "carried along with the car's speed");

            // the car rolls on and coasts to a stop, then stands parked
            int coasted = PlayerCar.Coasted;
            float end = Time.time + 25f;
            while (car.Driverless && Time.time < end) yield return null;
            float rolled = Vector3.Distance(carAt, car.Model.position);
            Line($"the car coasted {rolled:0.0} m and stopped");
            Assert.IsFalse(car.Driverless, "it stopped: " + Where);
            Assert.IsTrue(car.Parked);
            Assert.AreEqual(coasted + 1, PlayerCar.Coasted);
            Assert.Greater(rolled, 15f, "it rolled on well past where he left it");
            Assert.IsTrue(CarEntry.Cars.Contains(car), "still a car he can get into");

            // he got up meanwhile, where he lay, controls back
            end = Time.time + 8f;
            while (entry.Diving && Time.time < end) yield return null;
            Assert.IsFalse(entry.Diving, "up again: " + Where);
            Assert.AreEqual(PlayerDeathPose.Kind.None, pose.Mode);
            Assert.AreEqual(1, pose.Rises);
            Assert.IsTrue(motor.enabled && motor.Controller.enabled, "his motor and capsule are back");
            Assert.IsNull(EntryClaims.Engaged, "F is free again");
            Vector3 rest = entry.LastDiveRest;
            Line($"up after {entry.LastDiveSeconds:0.0} s, {Vector3.Dot(rest - playerAt, car.Model.forward):0.0} m on, {Vector3.Dot(rest - carAt, right):0.0} m to the side");
            Assert.Less(Mathf.Abs(rest.y - 0f), 0.3f, "on the road");
            yield return Wait(1f);
            Assert.IsTrue(motor.Grounded, "standing on the road");
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator FUnder15KmhStillAsksToStop()
        {
            yield return Seated("mote_hatch");
            yield return Roll(3f); // 11 km/h
            entry.Press();
            yield return null;
            yield return null;
            Assert.IsFalse(entry.Diving, Where);
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, Where);
            Assert.AreEqual(CarEntry.StopMessage, entry.Message);
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator AWallBesideHisDoorSendsHimOutThePassengerSide()
        {
            yield return Seated("halden_suv");
            // a long wall along the driver's side, a hand's width from the mirror
            float half = car.Data.DimensionsM.x * 0.5f;
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.transform.position = car.Model.position + car.Model.right * (half + 0.45f) + Vector3.up * 1.5f + car.Model.forward * 20f;
            wall.transform.rotation = car.Model.rotation;
            wall.transform.localScale = new Vector3(0.3f, 3f, 60f);
            yield return Roll(9f);
            entry.Press();
            yield return null;
            yield return null;
            Assert.IsTrue(entry.Diving, Where);
            Assert.AreEqual(-1, entry.LastDiveSide, "out of the passenger's side");
            float end = Time.time + 25f;
            while ((entry.Diving || car.Driverless) && Time.time < end) yield return null;
            Assert.IsFalse(entry.Diving, Where);
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator BlockedDoorsAndADeadEngineStillLetHimOut()
        {
            yield return Seated("mote_hatch");
            float half = car.Data.DimensionsM.x * 0.5f;
            // a short wall hard against each flank; nose and tail stay open
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floorWall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            foreach (var (o, side) in new[] { (wall, 1f), (floorWall, -1f) })
            {
                o.transform.position = car.Model.position + car.Model.right * (side * (half + 0.3f)) + Vector3.up * 1.5f;
                o.transform.rotation = car.Model.rotation;
                o.transform.localScale = new Vector3(0.3f, 3f, 3f);
            }
            yield return Wait(0.5f);
            car.Running = true;
            entry.Press();
            yield return Wait(0.3f);
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, "a live car can drive out: " + Where);
            Assert.AreEqual(CarEntry.BlockedMessage, entry.Message);
            int escapes = entry.Escapes;
            car.Running = false; // the engine is dead
            entry.Press();
            float end = Time.time + 10f;
            while (entry.State != CarEntry.Phase.OnFoot && Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State, "out past the dead engine: " + Where);
            Assert.AreEqual(escapes + 1, entry.Escapes);
        }

        /// <summary>Smoke 93-dive-up (HIGH): the roll ended against a parked car and he stood up on its roof. The rise spot now
        /// moves to the nearest free ground beside the car.</summary>
        [UnityTest, Timeout(60000)]
        public IEnumerator HeGetsUpBesideAParkedCarNotInsideIt()
        {
            floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(40f, 1f, 40f);
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube); // the parked car: 1.8 m wide, 4.2 m long, on the vehicle layer
            wall.layer = OpenCity.Tiers.PhysicsLayers.Vehicle;
            wall.transform.position = new Vector3(0f, 0.75f, 0f);
            wall.transform.localScale = new Vector3(1.8f, 1.5f, 4.2f);
            yield return new WaitForFixedUpdate();
            Vector3 open = new Vector3(5f, 0f, 0f);
            Assert.AreEqual(open, CarEntry.RiseClear(open, open), "free ground stays where it is");

            // feet in the car's +X half, he lies on that side: up beside the +X flank
            Vector3 at = CarEntry.RiseClear(new Vector3(0.4f, 0f, 0.5f), new Vector3(1.5f, 0f, 0.5f));
            Line($"rise spot inside the car (+X side) moved to {at}");
            Assert.That(at.y, Is.EqualTo(0f).Within(0.05f), "on the ground, not the roof");
            Assert.That(at.x, Is.GreaterThanOrEqualTo(0.9f + CarEntry.RiseRadius - 0.01f), "beside the +X flank");
            Assert.That(Vector2.Distance(new Vector2(at.x, at.z), new Vector2(0.4f, 0.5f)), Is.LessThanOrEqualTo(1.6f), "the nearest free spot");

            // review: feet 0.77 m into the car, hips just off its -X flank: up on his own side, not through the car on the far one
            at = CarEntry.RiseClear(new Vector3(-0.13f, 0f, 0f), new Vector3(-1.05f, 0f, 0f));
            Line($"rise spot (-X side) moved to {at}");
            Assert.That(at.x, Is.LessThanOrEqualTo(-(0.9f + CarEntry.RiseRadius) + 0.01f), "beside the -X flank, his side");

            // a house wall (default layer) along the -X flank: not into the wall, so the far side after all
            floorWall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floorWall.transform.position = new Vector3(-2.6f, 1.5f, 0f);
            floorWall.transform.localScale = new Vector3(2.6f, 3f, 12f); // x from -3.9 to -1.3
            yield return new WaitForFixedUpdate();
            at = CarEntry.RiseClear(new Vector3(-0.13f, 0f, 0f), new Vector3(-1.05f, 0f, 0f));
            Line($"rise spot with a wall on the -X side moved to {at}");
            Assert.That(at.x, Is.GreaterThanOrEqualTo(0.9f + CarEntry.RiseRadius - 0.01f), "the wall's side is not free: the +X flank");
            Assert.That(at.y, Is.EqualTo(0f).Within(0.05f));
        }
    }
}
