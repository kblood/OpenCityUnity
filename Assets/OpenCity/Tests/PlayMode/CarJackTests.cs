using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// The carjack (<see cref="CarJack"/>) with the production player on a flat ground and a street of one traffic car (no traffic sim, no
    /// crowd: <see cref="Street"/> stands in for both and plays the driver with a copy of the player's body). F at a stopped car takes it
    /// out of the traffic, pulls the driver out (he ends up beside the car, handed to the street as a pedestrian), seats the player,
    /// and the car drives and stays parked where he leaves it; F at a car going by fast does nothing.
    /// </summary>
    public class CarJackTests
    {
        GameObject ground, player, cameraObject;
        PlayerMotor motor;
        CarEntry cars;
        CarJack jack;
        Street street;
        Keyboard keyboard;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        /// <summary>One traffic car; the driver is a copy of the player's body without its behaviours.</summary>
        sealed class Street : CarJack.IStreet
        {
            public CarJack.TrafficCar Car;
            public bool Gone;
            public string Taken;
            public int Joined;
            public Vector3 JoinedAt, JoinedFrom;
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
                Taken = id;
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
                JoinedAt = feet;
                JoinedFrom = from;
                Object.Destroy(body);
            }
        }

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            keyboard = InputSystem.AddDevice<Keyboard>();
            EntryClaims.Reset();
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(0f, -1f, 0f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(0f, 0.02f, -20f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            cameraObject.AddComponent<PlayerCamera>().target = motor;
            cars = player.AddComponent<CarEntry>();
            jack = player.AddComponent<CarJack>();
            street = new Street { Car = new CarJack.TrafficCar { Id = "traffic-3", Model = "mote_hatch", Paint = "#a1493d", Position = Vector3.zero, Rotation = Quaternion.identity } };
            jack.Street = street;
            yield return Seconds(1f);
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            var stolen = jack != null ? jack.Stolen : null;
            Object.Destroy(player);
            if (stolen != null)
            {
                CarEntry.Unregister(stolen);
                if (stolen.Model != null) Object.Destroy(stolen.Model.gameObject);
                Object.Destroy(stolen.gameObject);
            }
            foreach (var b in street.Bodies) if (b != null) Object.Destroy(b);
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            yield return null;
            yield return null;
            Assert.IsNull(EntryClaims.Engaged);
        }

        static void Line(FormattableString s) => TestContext.WriteLine(s.ToString(CultureInfo.InvariantCulture));

        void Keys(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

        static IEnumerator Seconds(float s)
        {
            for (int i = Mathf.CeilToInt(s * 60f); i > 0; i--) yield return null;
        }

        static IEnumerator Until(Func<bool> done, float seconds, Func<string> what)
        {
            for (int i = Mathf.CeilToInt(seconds * 60f); i > 0 && !done(); i--) yield return null;
            Assert.IsTrue(done(), what());
        }

        IEnumerator Tap(Key key)
        {
            Keys(key);
            yield return null;
            yield return null;
            Keys();
            yield return null;
        }

        string Where => FormattableString.Invariant($"entry {cars.State} ({cars.Message}), jack {jack.Driver} prompt '{jack.Prompt}', player {motor.transform.position}, claim {EntryClaims.Engaged}");

        /// <summary>The traffic car's driver's door (the entry point on the ground) and the way out from the car there.</summary>
        Vector3 Door(out Vector3 outward) => Door(CarEntry.Driver, out outward);

        /// <summary>The traffic car's door of <paramref name="seat"/> (the entry point on the ground) and the way out from the car there.</summary>
        Vector3 Door(string seat, out Vector3 outward)
        {
            var c = street.Car;
            Vector3 door = c.Position + c.Rotation * CarFrame.Point(CarEntryData.Car(c.Model).Seat(seat).entry);
            outward = door - c.Position;
            outward.y = 0f;
            outward = Vector3.Project(outward, c.Rotation * Vector3.right).normalized;
            door.y = 0.02f;
            return door;
        }

        IEnumerator Stand(Vector3 at, Vector3 facing)
        {
            motor.Teleport(new Vector3(at.x, 0.02f, at.z), Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg);
            yield return Seconds(0.4f);
        }

        /// <summary>
        /// A stolen police car keeps its light bar, on its roof: the player car's dent copies carry bounds 0.8 m past the rest shape,
        /// and a bar fitted to them floated 0.8 m over the roof (ps-high12 play-62, lane playtest-fix).
        /// </summary>
        [UnityTest]
        public IEnumerator AStolenPoliceCarsLightBarStandsOnItsRoof()
        {
            string model = OpenCity.Traffic.CarCatalog.Models[OpenCity.Traffic.CarCatalog.PoliceModel];
            var car = PlayerCar.Spawn(model, new Vector3(30f, 0.1f, 30f), Quaternion.Euler(0f, 40f, 0f));
            try
            {
                yield return null;
                var bar = OpenCity.Session.StreetJack.FitLightBar(car);
                Assert.IsNotNull(bar, "no light bar");
                Bounds b = bar.GetComponent<Renderer>().bounds;
                Vector3 local = car.Model.InverseTransformPoint(b.center);
                float bottom = car.Model.InverseTransformPoint(new Vector3(b.center.x, b.min.y, b.center.z)).y;
                Assert.That(bottom, Is.EqualTo(car.Data.DimensionsM.y).Within(0.05f), $"the bar's foot {bottom:0.00} m up, the roof {car.Data.DimensionsM.y:0.00} m");
                Assert.That(Mathf.Abs(local.x), Is.LessThan(0.05f), $"the bar {local.x:0.00} m off the middle");
                Assert.That(Mathf.Abs(local.z), Is.LessThan(0.3f), $"the bar {local.z:0.00} m along from the middle");
            }
            finally { Object.Destroy(car.gameObject); }
        }

        [UnityTest]
        public IEnumerator StealsAStoppedTrafficCarDrivesItAndLeavesItParked()
        {
            Vector3 door = Door(out Vector3 outward);
            yield return Stand(door + outward * 1.2f, -outward);
            Assert.AreEqual(CarJack.StealPrompt, jack.Prompt, Where);
            Assert.IsNull(cars.Prompt, "no parked car here: " + Where);

            yield return Tap(Key.F);
            Assert.AreEqual(1, jack.Steals, Where);
            Assert.AreEqual("traffic-3", street.Taken);
            var car = jack.Stolen;
            Assert.IsNotNull(car);
            Assert.AreEqual("mote_hatch", car.Data.Id);
            Assert.AreEqual("#a1493d", car.Paint, "the traffic car's paint");
            Assert.IsTrue(CarEntry.Cars.Contains(car));
            Assert.AreEqual(CarEntry.Phase.Approach, cars.State, Where);
            Assert.AreEqual(CarJack.DriverState.Seated, jack.Driver, "the driver sits in the car");

            // at the door: the take holds with the door open while the driver is pulled out
            yield return Until(() => cars.Pulling, 12f, () => "the pull: " + Where);
            Assert.AreEqual(CarJack.DriverState.Pulled, jack.Driver, Where);
            Assert.Greater(cars.DoorFraction, 0.5f, "the door is open");
            var hips = motor.Animator.GetBoneTransform(HumanBodyBones.Hips);
            float closest = float.MaxValue;
            for (int i = 0; i < 60 * 8 && cars.State != CarEntry.Phase.Seated; i++)
            {
                var body = jack.DriverBody;
                if (body != null && jack.Driver != CarJack.DriverState.Seated)
                {
                    var anim = body.GetComponentInChildren<Animator>();
                    Vector3 d = anim.GetBoneTransform(HumanBodyBones.Hips).position - hips.position;
                    d.y = 0f;
                    closest = Mathf.Min(closest, d.magnitude);
                }
                yield return null;
            }
            yield return Until(() => cars.State == CarEntry.Phase.Seated, 12f, () => "into the seat: " + Where);
            yield return Until(() => street.Joined == 1, 3f, () => "the driver to the street: " + Where);
            Vector3 fromCar = street.JoinedAt - car.Model.position;
            fromCar.y = 0f;
            Line($"driver's hips came within {closest:0.00} m of the player's; joined the street {fromCar.magnitude:0.00} m from the car's centre, {Vector3.Dot(fromCar, outward):0.00} m out");
            Assert.AreEqual(1, jack.DriversOut);
            Assert.AreEqual(CarJack.DriverState.None, jack.Driver);
            Assert.Greater(Vector3.Dot(fromCar, outward), car.Data.DimensionsM.x / 2f + 0.3f, "the driver stands clear of the car's side");
            Assert.Greater(closest, 0.2f, "the driver went through the player");
            Assert.AreSame(car, cars.Car);
            Assert.IsTrue(car.AcceptInput);

            // drive it
            Vector3 from = car.Model.position;
            Keys(Key.W);
            yield return Seconds(2f);
            Keys(Key.Space);
            yield return Until(() => CarEntry.Stopped(car), 8f, () => "stops: " + Where);
            yield return Seconds(0.3f);
            Keys();
            float moved = (car.Model.position - from).magnitude;
            Line($"drove {moved:0.0} m");
            Assert.Greater(moved, 2f, "W drives the stolen car");

            // out, and it stays parked
            yield return Tap(Key.F);
            yield return Until(() => cars.State == CarEntry.Phase.OnFoot, 12f, () => "out: " + Where);
            Vector3 left = car.Model.position;
            yield return Seconds(1.5f);
            Assert.IsTrue(car != null && car.Model != null, "the stolen car is gone");
            Assert.IsTrue(CarEntry.Cars.Contains(car), "the stolen car is no longer a car the player can get into");
            Assert.IsTrue(car.Parked);
            Assert.Less((car.Model.position - left).magnitude, 0.2f, "the stolen car rolled away");
            Assert.AreEqual(1, jack.Steals);
        }

        /// <summary>
        /// Lane playtest-fix: the owner could steal nothing. A car going by at 14 km/h, the player on the pavement side: the prompt comes
        /// at its front passenger's door, the real F key takes it, the driver gets out of his own door and the player climbs in, seated
        /// at the wheel; the car he took stops.
        /// </summary>
        [UnityTest]
        public IEnumerator StealsAMovingCarFromThePavementSideWithTheFKey()
        {
            const float speed = 4f; // 14 km/h
            Vector3 door = Door(CarEntry.Passenger, out Vector3 outward);
            float z = -16f;
            street.Car.Position = new Vector3(0f, 0f, z);
            street.Car.Speed = speed;
            yield return Stand(door + outward * 1.3f, -outward);
            bool pressed = false;
            float promptAt = float.NaN;
            while (!street.Gone && z < 16f)
            {
                street.Car.Position = new Vector3(0f, 0f, z);
                street.Car.Speed = speed;
                if (jack.Prompt != null && float.IsNaN(promptAt)) promptAt = z;
                // the key goes down on the frame after the prompt shows (a player's reaction is slower; the window is what counts)
                if (!pressed && jack.Prompt != null) { Keys(Key.F); pressed = true; }
                else Keys();
                yield return null;
                z += speed * Time.deltaTime;
            }
            Keys();
            Line($"prompt with the car's centre {promptAt:0.0} m along, taken at {z:0.0} m through the {jack.StolenThrough} door");
            Assert.IsFalse(float.IsNaN(promptAt), "no prompt at a car going by at 14 km/h, from the pavement side: " + Where);
            Assert.AreEqual(1, jack.Steals, Where);
            Assert.AreEqual(CarEntry.Passenger, jack.StolenThrough, "the door on his side");
            var car = jack.Stolen;
            Assert.IsNotNull(car);
            // he gets out of his own door: it opens for him (it used to stay shut, his body through it) and shuts again
            var exitD = VehicleClips.Get(VehicleClips.Take(car.Data.Id, "exit_d"));
            var ownDoor = exitD != null && !string.IsNullOrEmpty(exitD.doorNode) ? CarEntry.FindDeep(car.Model, exitD.doorNode) : null;
            var prefabDoor = ownDoor != null && OpenCity.Vehicles.CarCatalog.Model(car.Data.Id) != null ? CarEntry.FindDeep(OpenCity.Vehicles.CarCatalog.Model(car.Data.Id).transform, exitD.doorNode) : null;
            Quaternion shut = prefabDoor != null ? prefabDoor.localRotation : ownDoor != null ? ownDoor.localRotation : Quaternion.identity;
            float widest = 0f;
            for (int i = 0; i < 60 * 20 && cars.State != CarEntry.Phase.Seated; i++)
            {
                if (ownDoor != null) widest = Mathf.Max(widest, Quaternion.Angle(shut, ownDoor.localRotation));
                yield return null;
            }
            yield return Until(() => cars.State == CarEntry.Phase.Seated, 1f, () => "into the seat: " + Where);
            yield return Until(() => street.Joined == 1, 4f, () => "the driver to the street: " + Where);
            Line($"the driver's own door ({exitD?.doorNode}) opened up to {widest:0} degrees, {(ownDoor != null ? Quaternion.Angle(shut, ownDoor.localRotation) : -1f):0} now");
            if (ownDoor != null)
            {
                Assert.Greater(widest, 20f, "the driver's door opened as he got out of it");
                Assert.Less(Quaternion.Angle(shut, ownDoor.localRotation), 3f, "and shut behind him");
            }
            Assert.AreEqual(CarEntry.Driver, cars.ClaimSeat.id, "at the wheel");
            Assert.AreSame(car, cars.Car);
            Assert.IsTrue(CarEntry.Stopped(car), "the car he took stopped");
            Vector3 fromCar = street.JoinedAt - car.Model.position;
            fromCar.y = 0f;
            Assert.Less(Vector3.Dot(fromCar, outward), 0f, "the driver got out of his own door, the far side");
        }

        /// <summary>A car pulling away from a light at 11 km/h as the player reaches its driver's door: the real F key still takes it and
        /// he pulls the driver out.</summary>
        [UnityTest]
        public IEnumerator StealsACarPullingAwayFromALightAtTheDriversDoor()
        {
            Vector3 door = Door(out Vector3 outward);
            yield return Stand(door + outward * 1.1f, -outward);
            Assert.AreEqual(CarJack.StealPrompt, jack.Prompt, "stopped: " + Where);
            float z = 0f, v = 0f;
            // up to 11 km/h (3 m/s), past the browser's old CARJACK_SPEED of 2.2 m/s, the door still in reach
            for (int i = 0; i < 240 && v < 3f; i++)
            {
                v = Mathf.Min(3f, v + 2.5f * Time.deltaTime);
                z += v * Time.deltaTime;
                street.Car.Position = new Vector3(0f, 0f, z);
                street.Car.Speed = v;
                Keys();
                yield return null;
            }
            Assert.GreaterOrEqual(v, 2.9f, "it pulls away, faster than the old 2.2 m/s cap");
            Assert.AreEqual(CarJack.StealPrompt, jack.Prompt, "moving off: " + Where);
            Keys(Key.F);
            yield return null;
            street.Car.Position = new Vector3(0f, 0f, z + v * Time.deltaTime);
            yield return null;
            Keys();
            Assert.AreEqual(1, jack.Steals, Where);
            Assert.AreEqual(CarEntry.Driver, jack.StolenThrough);
            yield return Until(() => cars.State == CarEntry.Phase.Seated, 15f, () => "into the seat: " + Where);
            Assert.AreEqual(1, jack.DriversOut, "the driver pulled out");
        }

        /// <summary>An empty car (a police car whose crew was killed) is taken without a driver to pull out.</summary>
        [UnityTest]
        public IEnumerator TakesAnEmptyCarWithNoOneToPullOut()
        {
            street.Car.Empty = true;
            Vector3 door = Door(out Vector3 outward);
            yield return Stand(door + outward * 1.1f, -outward);
            yield return Tap(Key.F);
            Assert.AreEqual(1, jack.Steals, Where);
            Assert.IsNull(jack.DriverBody, "no one at the wheel");
            yield return Until(() => cars.State == CarEntry.Phase.Seated, 12f, () => "into the seat: " + Where);
            Assert.AreEqual(0, jack.DriversOut);
            Assert.AreEqual(0, street.Bodies.Count, "no driver body made");
        }

        [UnityTest]
        public IEnumerator FAtAFastCarDoesNothing()
        {
            Vector3 door = Door(out Vector3 outward);
            const float speed = 7f; // 25 km/h, over CarJack.MaxSpeed (18 km/h)
            float z = -14f;
            street.Car.Position = new Vector3(0f, 0f, z);
            street.Car.Speed = speed;
            yield return Stand(door + outward * 0.9f, -outward);
            bool prompted = false;
            int presses = 0;
            while (z < 14f)
            {
                street.Car.Position = new Vector3(0f, 0f, z);
                street.Car.Speed = speed;
                prompted |= jack.Prompt != null;
                if (Mathf.Abs(z) < 2f && presses++ % 6 == 0) Keys(Key.F); else Keys();
                yield return null;
                z += speed * Time.deltaTime;
            }
            Keys();
            yield return Seconds(0.5f);
            Assert.IsFalse(prompted, "a prompt at a fast car");
            Assert.AreEqual(0, jack.Steals);
            Assert.IsNull(street.Taken);
            Assert.AreEqual(CarEntry.Phase.OnFoot, cars.State, Where);
            Assert.IsNull(jack.Stolen);

            // the same car stopped where it is: now it can be stolen
            street.Car.Speed = 0f;
            street.Car.Position = Vector3.zero;
            yield return Seconds(0.3f);
            Assert.AreEqual(CarJack.StealPrompt, jack.Prompt, Where);
        }
    }
}
