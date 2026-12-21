using System.Collections;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane car-models (BACKLOG 24): each car the lane brought in (the Linden saloon, the Skarv GT, the Tolvan box truck) with the real
    /// player on a flat floor: F at the driver's door seats him, W (a virtual keyboard) drives it off, F gets him out, Shift+F at the
    /// passenger's door seats him as a passenger and F gets him out again.
    /// </summary>
    public class CarModelsPlayTests
    {
        GameObject floor, player;
        PlayerCar car;
        CarEntry entry;
        Keyboard keyboard;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        [UnitySetUp]
        public IEnumerator Make()
        {
            background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            keyboard = InputSystem.AddDevice<Keyboard>();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureDeltaTime = 0f;
            if (keyboard != null) { InputSystem.QueueStateEvent(keyboard, new KeyboardState()); InputSystem.RemoveDevice(keyboard); }
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            if (car != null) { CarEntry.Unregister(car); if (car.Model != null) Object.Destroy(car.Model.gameObject); Object.Destroy(car.gameObject); }
            foreach (var o in new[] { player, floor }) if (o != null) Object.Destroy(o);
            yield return null;
        }

        static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        IEnumerator Until(System.Func<bool> done, float seconds)
        {
            float end = Time.time + seconds;
            while (!done() && Time.time < end) yield return null;
        }

        void StandAtSeat(string seatId)
        {
            var seat = CarEntryData.Car(car.Data.Id).Seat(seatId);
            Vector3 at = car.Model.TransformPoint(CarFrame.Point(seat.entry));
            at.y = 0.02f;
            Vector3 toCar = car.Model.position - at;
            toCar.y = 0f;
            player.GetComponent<PlayerMotor>().Teleport(at, Mathf.Atan2(toCar.x, toCar.z) * Mathf.Rad2Deg);
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator EnterDrivePassengerAndExit([Values("linden_saloon", "skarv_gt", "tolvan_box")] string id)
        {
            Time.captureDeltaTime = 1f / 60f;
            floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            // room for the quickest (the Skarv runs 70 m on 3 s of W and the stop): 200 x 300 m
            floor.transform.position = new Vector3(0f, -0.5f, 100f);
            floor.transform.localScale = new Vector3(200f, 1f, 300f);
            car = PlayerCar.Spawn(id, Vector3.up * 0.1f, Quaternion.identity);
            Assert.IsNotNull(car, $"{id} spawns");
            Assert.IsNotNull(car.Model, $"{id} has its model (run node tools/fetch-vehicles.mjs)");
            car.AcceptInput = false;
            car.Parked = true;
            car.Running = false;
            CarEntry.Register(car);
            yield return Wait(1.2f);
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(6f, 0.02f, 0f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            player.GetComponent<PlayerMotor>().readDevices = false;
            entry = player.AddComponent<CarEntry>();
            entry.readKeys = false;
            yield return Wait(0.5f);

            // F at the driver's door
            StandAtSeat(CarEntry.Driver);
            yield return Wait(0.4f);
            Assert.IsFalse(string.IsNullOrEmpty(entry.Prompt), $"a prompt at the {id}'s driver's door");
            entry.Press();
            yield return null;
            yield return Until(() => entry.State == CarEntry.Phase.Seated || entry.State == CarEntry.Phase.OnFoot, 20f);
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, entry.Message);
            Assert.IsFalse(entry.Riding, "the driver");
            Assert.AreEqual(CarEntry.Driver, entry.ClaimSeat.id);
            Assert.IsTrue(car.AcceptInput, "the driver drives");
            // the seat error is measured a few frames after the take ends (CarEntry's seatMeasureAt)
            yield return Until(() => entry.Log.Enter.SeatErrM >= 0f, 3f);
            Assert.GreaterOrEqual(entry.Log.Enter.SeatErrM, 0f, "the driver's seat error measured");
            Assert.LessOrEqual(entry.Log.Enter.SeatErrM, CarEntryRoute.SeatLimitM, "hips on the driver's seat");
            yield return Wait(0.5f);

            // W: off along the floor
            Vector3 from = car.Model.position;
            float top = 0f, lowestUp = 1f;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
            for (float until = Time.time + 3f; Time.time < until;)
            {
                top = Mathf.Max(top, car.Rig.Body.linearVelocity.magnitude);
                lowestUp = Mathf.Min(lowestUp, car.Model.up.y);
                yield return null;
            }
            // brake and handbrake together, as the drive routes stop (CarDriveRoute, CarEntryRoute)
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.S, Key.Space));
            for (float until = Time.time + 8f; car.Rig.Body.linearVelocity.magnitude >= 0.3f && Time.time < until;)
            {
                lowestUp = Mathf.Min(lowestUp, car.Model.up.y);
                yield return null;
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            float moved = Vector3.ProjectOnPlane(car.Model.position - from, Vector3.up).magnitude;
            float ahead = Vector3.Dot(car.Model.position - from, car.Model.forward);
            TestContext.WriteLine($"[models] {id}: drove {moved:0.0} m ({ahead:0.0} m ahead), top {top * 3.6f:0} km/h, lowest up.y {lowestUp:0.00}, seat {entry.Log.Enter.SeatErrM * 100f:0.0} cm");
            Assert.Greater(ahead, 5f, $"W drove the {id} forward");
            Assert.Greater(lowestUp, 0.8f, $"the {id} stayed on its wheels through the stop (top {top * 3.6f:0} km/h)");
            Assert.Greater(car.Model.up.y, 0.95f, "on its wheels");
            yield return Wait(0.5f);

            // F: out
            entry.Press();
            yield return null;
            yield return Until(() => entry.State == CarEntry.Phase.OnFoot, 12f);
            Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State, entry.Message);
            Vector3 feet = car.Model.InverseTransformPoint(player.transform.position);
            Assert.Greater(Mathf.Abs(feet.x), car.Data.DimensionsM.x * 0.5f - 0.1f, "standing beside the car");
            yield return Wait(0.5f);

            // Shift+F at the passenger's door, then F out
            StandAtSeat(CarEntry.Passenger);
            yield return Wait(0.4f);
            StringAssert.Contains(CarEntry.PassengerPrompt, entry.Prompt ?? "", "Shift+F offers the passenger's seat");
            entry.PressRide();
            yield return null;
            yield return Until(() => entry.State == CarEntry.Phase.Seated || entry.State == CarEntry.Phase.OnFoot, 20f);
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, entry.Message);
            Assert.IsTrue(entry.Riding, "a passenger");
            Assert.AreEqual(CarEntry.Passenger, entry.ClaimSeat.id);
            Assert.IsFalse(car.AcceptInput, "a passenger does not drive");
            yield return Until(() => entry.Log.Enter.SeatErrM >= 0f, 3f);
            Assert.GreaterOrEqual(entry.Log.Enter.SeatErrM, 0f, "the passenger's seat error measured");
            Assert.LessOrEqual(entry.Log.Enter.SeatErrM, CarEntryRoute.SeatLimitM, "hips on the passenger's seat");
            yield return Wait(0.6f);
            entry.Press();
            yield return null;
            yield return Until(() => entry.State == CarEntry.Phase.OnFoot, 12f);
            Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State, entry.Message);
            Assert.IsFalse(entry.Riding);
            Assert.AreEqual(CarEntry.Passenger, entry.Log.ExitSeat);
        }
    }
}
