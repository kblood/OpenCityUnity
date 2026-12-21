using System;
using System.Collections;
using GameSystems.Bindings;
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
    /// BACKLOG 76 through the devices: get-in rebound from F to G, the production player at a parked car's door, a virtual keyboard.
    /// F alone now does nothing; G gets in, and the door's prompt names G. The table and the settings file are the EditMode
    /// KeyBindingsTests.
    /// </summary>
    public class RebindPlayTests
    {
        GameObject ground, player, cameraObject;
        PlayerMotor motor;
        CarEntry cars;
        PlayerCar car;
        Keyboard keyboard;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        [UnitySetUp]
        public IEnumerator Scene()
        {
            KeyBindings.Set.ResetAll();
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
            car = PlayerCar.Spawn("mote_hatch", Vector3.up * 0.1f, Quaternion.identity);
            car.AcceptInput = false;
            car.Parked = true;
            car.Running = false;
            CarEntry.Register(car);
            yield return Seconds(1.2f);
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            KeyBindings.Set.ResetAll();
            Time.captureFramerate = 0;
            InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            Object.Destroy(player);
            if (car != null)
            {
                CarEntry.Unregister(car);
                if (car.Model != null) Object.Destroy(car.Model.gameObject);
                Object.Destroy(car.gameObject);
            }
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            yield return null;
            yield return null;
        }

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

        string Where => FormattableString.Invariant($"car {cars.State} ({cars.Message}), prompt '{cars.Prompt}', player {motor.transform.position}, claim {EntryClaims.Engaged}");

        [UnityTest, Timeout(120000)]
        public IEnumerator GetInReboundToGTakesGAndNotF()
        {
            Assert.IsTrue(KeyBindings.Set.Set(Act.Enter, BindingSide.Keys, Chord.Parse("G")));
            Vector3 door = car.Model.TransformPoint(CarFrame.Point(CarEntryData.Car(car.Data.Id).Seat(CarEntry.Driver).entry));
            float outward = Mathf.Sign(door.x - car.Model.position.x);
            motor.Teleport(new Vector3(door.x + outward * 0.6f, 0.02f, door.z - 0.3f), 0f);
            yield return Seconds(0.4f);
            Assert.IsNotNull(cars.Prompt, "at the driver's door: " + Where);
            StringAssert.StartsWith(KeyBindings.Prompt(Act.Enter, "Enter"), cars.Prompt, "the prompt names G");
            StringAssert.StartsWith("G  ", cars.Prompt);

            yield return Tap(Key.F);
            yield return Seconds(0.5f);
            Assert.AreEqual(CarEntry.Phase.OnFoot, cars.State, "F no longer gets in: " + Where);

            yield return Tap(Key.G);
            Assert.AreNotEqual(CarEntry.Phase.OnFoot, cars.State, "G gets in: " + Where);
            yield return Until(() => cars.State == CarEntry.Phase.Seated, 14f, () => "into the car: " + Where);
            Assert.IsFalse(cars.Riding, "G is the driver's seat");
        }
    }
}
