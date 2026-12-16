using System;
using System.Collections;
using NUnit.Framework;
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
    /// Lane aim-weapons (BACKLOG 4-5): the real player with <see cref="PlayerWeapons"/> on a flat floor. Slots 1-3 by key and
    /// wheel, holstered at the start, the gun in the hand; the over-the-shoulder camera blends in and out; no aim in a car.
    /// </summary>
    public class WeaponsPlayTests
    {
        GameObject ground, cameraObject, player;
        PlayerMotor motor;
        PlayerCamera follow;
        PlayerWeapons weapons;
        Keyboard keyboard;
        Mouse mouse;
        PlayerCar car;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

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
            mouse = InputSystem.AddDevice<Mouse>();
            keyboard.MakeCurrent();
            mouse.MakeCurrent();
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(0f, -1f, 0f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(0f, 0.02f, -20f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            follow = cameraObject.AddComponent<PlayerCamera>();
            follow.target = motor;
            yield return Seconds(0.5f);
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            InputSystem.RemoveDevice(keyboard);
            InputSystem.RemoveDevice(mouse);
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            if (car != null) { CarEntry.Unregister(car); if (car.Model != null) Object.Destroy(car.Model.gameObject); Object.Destroy(car.gameObject); }
            foreach (var o in new[] { player, cameraObject, ground }) if (o != null) Object.Destroy(o);
            yield return null;
        }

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
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        void Buttons(bool right = false, bool left = false, float scroll = 0f)
        {
            var state = new MouseState { scroll = new Vector2(0f, scroll) };
            if (right) state = state.WithButton(MouseButton.Right);
            if (left) state = state.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(mouse, state);
        }

        IEnumerator Wheel(float scroll)
        {
            Buttons(scroll: scroll);
            yield return null;
            Buttons();
            yield return null;
            yield return null;
        }

        void Install(Func<bool> onFoot = null)
        {
            weapons = PlayerWeapons.Install(motor, follow, onFoot);
            Assert.IsNotNull(weapons, "PlayerWeapons.Install: the catalog is in Resources");
        }

        string Where => FormattableString.Invariant($"slot {weapons.Slots.Selected} ({weapons.Slots.Current}), aim {follow.aimWeight:0.00} side {follow.aimSide:0.00}, boom {follow.Distance:0.00} m, fov {cameraObject.GetComponent<Camera>().fieldOfView:0.0}, shown {weapons.Shown}, on foot {weapons.IsOnFoot}");

        [UnityTest]
        public IEnumerator SlotsByKeysAndWheelHolsteredAtTheStart()
        {
            Install();
            yield return Seconds(0.2f);
            Assert.IsTrue(weapons.Slots.Holstered, "holstered at the start: " + Where);
            Assert.IsFalse(weapons.Shown, Where);
            Assert.IsNull(weapons.ShownModel);

            yield return Tap(Key.Digit1);
            Assert.AreEqual("kestrel", weapons.Slots.Current, Where);
            yield return null;
            Assert.IsTrue(weapons.Shown, Where);
            var model = weapons.ShownModel;
            Assert.IsNotNull(model);
            Assert.IsTrue(model.activeInHierarchy);
            // in the right hand: the grip within a hand's width of the wrist
            var hand = motor.Animator.GetBoneTransform(HumanBodyBones.RightHand);
            Assert.IsTrue(weapons.Current.TryAnchor("grip_primary", out var grip));
            float off = Vector3.Distance(model.transform.TransformPoint(WeaponCatalog.ToUnity(grip)), hand.position);
            Assert.Less(off, 0.16f, "grip to the right wrist, m: " + Where);

            yield return Tap(Key.Digit3);
            Assert.AreEqual("corvid", weapons.Slots.Current, Where);
            yield return Wheel(-120f); // down: the next, round the ring, which has the bare hands in it (GTA's fists)
            Assert.IsTrue(weapons.Slots.Holstered, "wheel down from 3: holstered: " + Where);
            yield return Wheel(-120f);
            Assert.AreEqual("kestrel", weapons.Slots.Current, "and on to 1: " + Where);
            yield return Wheel(-120f);
            Assert.AreEqual("brant", weapons.Slots.Current, Where);
            yield return Wheel(120f); // up: the previous
            Assert.AreEqual("kestrel", weapons.Slots.Current, Where);
            yield return null;
            Assert.IsTrue(weapons.ShownModel != null && weapons.ShownModel.name.Contains("kestrel"), Where);

            yield return Tap(Key.Digit1); // the same key again holsters
            Assert.IsTrue(weapons.Slots.Holstered, Where);
            yield return null;
            Assert.IsFalse(weapons.Shown, Where);
            Assert.IsFalse(model.activeSelf, "the pistol is put away");

            // the trigger with a gun out: a dry click, no shot
            yield return Tap(Key.Digit2);
            Buttons(left: true);
            yield return null;
            yield return null;
            Buttons();
            yield return null;
            Assert.AreEqual(1, weapons.DryClicks, Where);
        }

        [UnityTest]
        public IEnumerator AimBlendsTheCameraInAndOut()
        {
            Install();
            var cam = cameraObject.GetComponent<Camera>();
            yield return Seconds(0.3f);
            float hipBoom = follow.Distance;
            Assert.Greater(hipBoom, 4.3f, Where);
            Assert.AreEqual(PlayerCamera.Fov, cam.fieldOfView, 0.01f);

            // right mouse while holstered draws the last weapon and aims
            Buttons(right: true);
            yield return Seconds(0.1f);
            Assert.AreEqual("kestrel", weapons.Slots.Current, "aiming draws the last weapon: " + Where);
            Assert.That(follow.aimWeight, Is.InRange(0.01f, 0.99f), "half way, not a cut: " + Where);
            yield return Seconds(0.6f);
            Assert.AreEqual(1f, follow.aimWeight, 1e-4f, Where);
            Assert.AreEqual(1f, follow.aimSide, 1e-4f, "right shoulder: " + Where);
            Assert.Less(follow.Distance, 2.8f, "over the shoulder: " + Where);
            Assert.AreEqual(follow.aimFov, cam.fieldOfView, 0.01f, Where);
            Assert.IsTrue(motor.aimFacing, "the body faces the aim");
            Assert.IsTrue(weapons.Shown, Where);

            // the shoulder swaps over a quarter second, not a cut
            yield return Tap(Key.Q);
            Assert.That(follow.aimSide, Is.InRange(-0.99f, 0.99f), Where);
            yield return Seconds(0.4f);
            Assert.AreEqual(-1f, follow.aimSide, 1e-4f, "left shoulder: " + Where);

            Buttons();
            yield return Seconds(0.1f);
            Assert.That(follow.aimWeight, Is.InRange(0.01f, 0.99f), "blending out: " + Where);
            yield return Seconds(0.8f);
            Assert.AreEqual(0f, follow.aimWeight, 1e-4f, Where);
            Assert.AreEqual(PlayerCamera.Fov, cam.fieldOfView, 0.01f, "the hip FOV back: " + Where);
            Assert.Greater(follow.Distance, 4.3f, "the hip boom back: " + Where);
            Assert.IsFalse(motor.aimFacing);
            Assert.AreEqual("kestrel", weapons.Slots.Current, "the gun stays out after aiming");
        }

        [UnityTest, Timeout(180000)]
        public IEnumerator NoAimWhileDriving()
        {
            const string id = "mote_hatch";
            car = PlayerCar.Spawn(id, Vector3.up * 0.1f, Quaternion.identity);
            car.AcceptInput = false;
            car.Parked = true;
            CarEntry.Register(car);
            yield return Seconds(1.2f);
            var anchors = CarEntryData.Car(id).Seat(CarEntry.Driver);
            Vector3 at = car.Model.TransformPoint(CarFrame.Point(anchors.entry)) + new Vector3(0.9f, 0f, -1f);
            at.y = 0.02f;
            motor.Teleport(at, 0f);
            var entry = player.AddComponent<CarEntry>();
            entry.readKeys = false;
            Install(() => entry.State == CarEntry.Phase.OnFoot);
            yield return Seconds(0.5f);
            yield return Tap(Key.Digit3);
            Assert.AreEqual("corvid", weapons.Slots.Current, Where);

            entry.Press();
            yield return Until(() => entry.State == CarEntry.Phase.Seated, 15f, () => $"{entry.State} {entry.Message}");
            yield return Seconds(0.5f);
            Assert.IsFalse(weapons.IsOnFoot, Where);
            Assert.IsFalse(weapons.Shown, "no gun in the hand at the wheel: " + Where);

            Buttons(right: true);
            yield return Tap(Key.Digit1); // the keys do not change the slot in a car either
            yield return Wheel(-120f);
            yield return Seconds(0.6f);
            Assert.AreEqual(0f, follow.aimWeight, 1e-4f, "no aim while driving: " + Where);
            Assert.IsFalse(weapons.Aim.Aiming, Where);
            Assert.IsFalse(motor.aimFacing, Where);
            Assert.AreEqual("corvid", weapons.Slots.Current, Where);
            Buttons(left: true, right: true);
            yield return null;
            yield return null;
            Buttons();
            yield return null;
            Assert.AreEqual(0, weapons.DryClicks, "no trigger in the car: " + Where);
        }
    }
}
