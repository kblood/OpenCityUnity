using System;
using System.Collections;
using GameSystems.Missions;
using NUnit.Framework;
using OpenCity.Missions;
using MissionHost = OpenCity.Missions.MissionHost;
using OpenCity.Player;
using OpenCity.Vehicles;
using OpenCity.Weapons;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane pad-indicators with a virtual pad and the real player: on foot LT + X reloads and opens no door, X alone gets in, X held
    /// takes the passenger seat and a tap the driver's; at a mission ring d-pad right starts the mission and does not step the gun,
    /// away from it the gun steps. The rules are in the EditMode PadConflictTests; these run them through the devices.
    /// </summary>
    public class PadConflictPlayTests
    {
        GameObject floor, player, host;
        PlayerCar car;
        Gamepad pad;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        /// <summary>The pad's frame as the on-foot readers see it: did X reload this frame.</summary>
        sealed class ReloadWatch : MonoBehaviour
        {
            public int Reloads;
            void Update() { if (PadRules.ReloadX(Gamepad.current)) Reloads++; }
        }

        [SetUp]
        public void Devices()
        {
            background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            pad = InputSystem.AddDevice<Gamepad>();
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureDeltaTime = 0f;
            if (car != null) { CarEntry.Unregister(car); if (car.Model != null) Object.Destroy(car.Model.gameObject); Object.Destroy(car.gameObject); }
            foreach (var o in new[] { player, floor, host }) if (o != null) Object.Destroy(o);
            InputSystem.RemoveDevice(pad);
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            yield return null;
        }

        static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        void Pad(GamepadState state) => InputSystem.QueueStateEvent(pad, state);

        static GamepadState Buttons(float leftTrigger, params GamepadButton[] held)
        {
            var s = new GamepadState { leftTrigger = leftTrigger };
            foreach (var b in held) s = s.WithButton(b);
            return s;
        }

        IEnumerator Floor(Vector3 at)
        {
            Time.captureDeltaTime = 1f / 60f;
            floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.position = at + new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(60f, 1f, 60f);
            yield return null;
        }

        IEnumerator Player(Vector3 at, bool readDevices)
        {
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), at, Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            player.GetComponent<PlayerMotor>().readDevices = readDevices;
            yield return Wait(0.5f);
        }

        IEnumerator CarAndPlayer(string id, string seatId, Vector3 offset)
        {
            yield return Floor(Vector3.zero);
            car = PlayerCar.Spawn(id, Vector3.up * 0.1f, Quaternion.identity);
            car.AcceptInput = false;
            car.Parked = true;
            car.Running = false;
            CarEntry.Register(car);
            yield return Wait(1.2f);
            var seat = CarEntryData.Car(id).Seat(seatId);
            Vector3 at = car.Model.TransformPoint(CarFrame.Point(seat.entry)) + offset;
            at.y = 0.02f;
            yield return Player(at, false);
            player.GetComponent<PlayerMotor>().Teleport(at, 0f);
            yield return Wait(0.4f);
        }

        CarEntry Entry()
        {
            var entry = player.AddComponent<CarEntry>();
            entry.readKeys = true; // the virtual pad is Gamepad.current
            return entry;
        }

        static IEnumerator Until(Func<bool> done, float seconds)
        {
            for (float end = Time.time + seconds; !done() && Time.time < end;) yield return null;
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator LtAndXReloadsWithoutADoorAndXAloneGetsIn()
        {
            yield return CarAndPlayer("mote_hatch", CarEntry.Driver, new Vector3(1.0f, 0f, 0f)); // Unity +X is the driver's side
            var entry = Entry();
            var watch = player.AddComponent<ReloadWatch>();
            yield return Wait(0.3f);
            StringAssert.Contains("Enter", entry.Prompt ?? "", "at the driver's door");

            Pad(Buttons(1f));
            yield return Wait(0.2f);
            Pad(Buttons(1f, GamepadButton.West));
            yield return Wait(0.6f); // longer than a hold, too
            Pad(Buttons(1f));
            yield return Wait(0.2f);
            Pad(Buttons(0f));
            yield return Wait(0.5f);
            Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State, "LT + X opened no door");
            Assert.AreEqual(1, watch.Reloads, "LT + X reloaded once");

            Pad(Buttons(0f, GamepadButton.West));
            yield return null;
            yield return null;
            Pad(Buttons(0f));
            yield return Until(() => entry.State == CarEntry.Phase.Seated, 15f);
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, "X alone gets in: " + entry.Message);
            Assert.IsFalse(entry.Riding, "a tap is the driver's seat");
            Assert.AreEqual(1, watch.Reloads, "X alone does not reload");
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator XHeldTakesThePassengerSeat()
        {
            yield return CarAndPlayer("mote_hatch", "rear-left", new Vector3(0.6f, 0f, -0.6f));
            var entry = Entry();
            yield return Wait(0.3f);
            StringAssert.Contains(CarEntry.BackSeatPrompt, entry.Prompt ?? "", "a back seat is offered");

            Pad(Buttons(0f, GamepadButton.West));
            yield return Wait(CarEntry.HoldX + 0.25f);
            Pad(Buttons(0f));
            yield return Until(() => entry.State == CarEntry.Phase.Seated || entry.State == CarEntry.Phase.OnFoot && entry.Message != null, 15f);
            Assert.AreEqual(CarEntry.Phase.Seated, entry.State, entry.Message);
            Assert.IsTrue(entry.Riding, "held X: a passenger");
            Assert.AreEqual("rear-left", entry.ClaimSeat.id);
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator DpadRightAtTheRingStartsTheMissionNotTheNextGun()
        {
            var content = MissionContent.Load();
            JsPoint start = content.Place("corner-courier/start");
            var at = new Vector3((float)-start.X, (float)start.Y, (float)start.Z); // Unity x is -JS x (no floating origin here)
            yield return Floor(at);
            yield return Player(at + Vector3.up * 0.02f, true);
            var motor = player.GetComponent<PlayerMotor>();
            var mission = MissionHost.Create(motor, null, content);
            host = mission.gameObject;
            var weapons = PlayerWeapons.Install(motor, null);
            Assert.IsNotNull(weapons, "the weapon catalog is in the build");
            weapons.DpadRightTaken = mission.ClaimsDpadRight;
            yield return Wait(0.3f);
            Assert.IsNotNull(mission.Director.NearStart(), "in Corner Courier's start ring");

            int changes = weapons.Slots.Changes;
            Pad(Buttons(0f, GamepadButton.DpadRight));
            yield return null;
            yield return null;
            Pad(Buttons(0f));
            yield return Wait(0.2f);
            Assert.IsNotNull(mission.Director.Mission, "d-pad right started the mission");
            Assert.AreEqual(changes, weapons.Slots.Changes, "and did not step the gun");

            mission.Director.Abandon();
            motor.Teleport(at + new Vector3(20f, 0.02f, 20f), 0f);
            yield return Wait(0.3f);
            Assert.IsNull(mission.Director.NearStart(), "out of the ring");
            Pad(Buttons(0f, GamepadButton.DpadRight));
            yield return null;
            yield return null;
            Pad(Buttons(0f));
            yield return Wait(0.2f);
            Assert.AreEqual(changes + 1, weapons.Slots.Changes, "away from a ring d-pad right steps the gun");
        }
    }
}
