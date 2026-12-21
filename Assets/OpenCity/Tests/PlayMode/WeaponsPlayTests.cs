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
    /// Lane shooting (BACKLOG 6): magazine, reserve and reload, the shotgun's pellets, the rifle's automatic fire, no shot in a car.
    /// </summary>
    [PrebuildSetup(typeof(CrowdMeshesReady))]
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
            Assert.IsTrue(weapons.Shown, "out of the holster at once: " + Where);
            var model = weapons.ShownModel;
            Assert.IsNotNull(model);
            Assert.IsTrue(model.activeInHierarchy);
            yield return Seconds(0.6f); // drawn (lane weapon-hold: from the hip holster into the hand)
            Assert.AreEqual(1f, weapons.DrawProgress, 1e-4f, Where);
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
            yield return Seconds(0.6f); // drawn again

            yield return Tap(Key.Digit1); // the same key again holsters
            Assert.IsTrue(weapons.Slots.Holstered, Where);
            yield return null;
            Assert.IsTrue(weapons.Shown, "put back into the holster, not gone at once: " + Where);
            yield return Seconds(0.6f);
            Assert.IsFalse(weapons.Shown, Where);
            Assert.IsFalse(model.activeSelf, "the pistol is put away");

            // the trigger from the hip with the shotgun out: the gun comes up and fires once, nine pellets
            yield return Tap(Key.Digit2);
            Buttons(left: true);
            yield return null;
            yield return null;
            Buttons();
            yield return Seconds(0.6f);
            Assert.AreEqual(1, weapons.Shots, "one shot for one press from the hip: " + Where);
            Assert.AreEqual(9, weapons.PelletsFired, "the shotgun's nine pellets: " + Where);
            Assert.AreEqual(0, weapons.DryClicks, Where);
            Assert.AreEqual(5, weapons.CurrentAmmo.Rounds, "6 in the tube, one fired");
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
            Assert.AreEqual(0, weapons.Shots, "no shot while driving: " + Where);
            Assert.AreEqual(30, weapons.Ammo("corvid").Rounds, "the magazine untouched: " + Where);

            // lane weapon-hold: out of the car the rifle comes back into the hands
            entry.Press();
            bool seenHidden = true;
            for (int i = 0; i < 15 * 60 && entry.State != CarEntry.Phase.OnFoot; i++)
            {
                seenHidden &= !weapons.Shown;
                yield return null;
            }
            Assert.AreEqual(CarEntry.Phase.OnFoot, entry.State, entry.Message);
            Assert.IsTrue(seenHidden, "hidden while getting out: " + Where);
            yield return Seconds(1f);
            Assert.IsTrue(weapons.Shown, "the rifle back in the hands on foot: " + Where);
            Assert.AreEqual("corvid", weapons.ShownModel != null ? weapons.ShownModel.name.Replace("Weapon ", "") : null, Where);
        }

        string PoseText => FormattableString.Invariant(
            $"{weapons.Current?.Id}: draw {weapons.DrawProgress:0.00}, aim {weapons.Aim.Weight:0.00}, pulled back {weapons.ReachPull:0.000} m, support {weapons.SupportWeight:0.00} at {Vector3.Distance(weapons.LeftPalm, weapons.SupportWorld):0.000} m, grip {Vector3.Distance(weapons.RightPalm, weapons.GripWorld):0.000} m");

        /// <summary>Lane weapon-hold: the muzzle socket is on the gun model (inside its mesh bounds) and ahead of the grip hand,
        /// carried and aimed, for each of the three guns.</summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator TheMuzzleIsOnTheGunAheadOfTheHand()
        {
            Install();
            yield return Seconds(0.2f);
            var hand = motor.Animator.GetBoneTransform(HumanBodyBones.RightHand);
            foreach (var key in new[] { Key.Digit1, Key.Digit2, Key.Digit3 })
            {
                yield return Tap(key);
                for (int aimed = 0; aimed < 2; aimed++)
                {
                    Buttons(right: aimed == 1);
                    yield return Seconds(1f);
                    var model = weapons.ShownModel;
                    Assert.IsNotNull(model, Where);
                    Assert.IsTrue(weapons.Current.TryAnchor("muzzle", out var m));
                    Vector3 muzzle = model.transform.TransformPoint(WeaponCatalog.ToUnity(m));
                    Assert.Less(Vector3.Distance(muzzle, weapons.MuzzleWorld), 1e-3f, "MuzzleWorld is the model's muzzle socket");
                    var bounds = new Bounds(model.transform.position, Vector3.zero);
                    bool any = false;
                    foreach (var r in model.GetComponentsInChildren<Renderer>())
                    {
                        if (!any) bounds = r.bounds; else bounds.Encapsulate(r.bounds);
                        any = true;
                    }
                    Assert.IsTrue(any, "the gun has a mesh");
                    bounds.Expand(0.04f);
                    Assert.IsTrue(bounds.Contains(muzzle), $"muzzle {muzzle} outside the gun's bounds {bounds} ({(aimed == 1 ? "aimed" : "carried")}): {PoseText}");
                    Vector3 barrel = -model.transform.forward;
                    float ahead = Vector3.Dot(muzzle - hand.position, barrel);
                    Assert.Greater(ahead, 0.08f, $"the muzzle ahead of the hand along the barrel ({(aimed == 1 ? "aimed" : "carried")}): {PoseText}");
                    Assert.Less(Vector3.Distance(weapons.RightPalm, weapons.GripWorld), 0.03f, "the right palm on the grip: " + PoseText);
                    if (aimed == 1)
                    {
                        Vector3 toAim = (weapons.AimPoint - muzzle).normalized;
                        Assert.Greater(Vector3.Dot(toAim, barrel), 0.97f, "aimed: the bore at the crosshair's point: " + PoseText);
                    }
                }
                Buttons();
                yield return Seconds(0.8f);
            }
        }

        /// <summary>Lane weapon-hold: aiming the shotgun or the rifle, the left palm is on the fore grip (grip_support) within a few cm.</summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator TheLeftHandHoldsTheForegripAiming()
        {
            Install();
            yield return Seconds(0.2f);
            var left = motor.Animator.GetBoneTransform(HumanBodyBones.LeftHand);
            foreach (var key in new[] { Key.Digit2, Key.Digit3 })
            {
                yield return Tap(key);
                Buttons(right: true);
                yield return Seconds(1.2f);
                Assert.Greater(weapons.Aim.Weight, 0.99, Where);
                Assert.Greater(weapons.SupportWeight, 0.99f, "the support hand holds: " + PoseText);
                Assert.Less(Vector3.Distance(weapons.LeftPalm, weapons.SupportWorld), 0.04f, "the left palm on the fore grip: " + PoseText);
                Assert.Less(Vector3.Distance(left.position, weapons.SupportWorld), 0.16f, "the left hand bone at the fore grip: " + PoseText);
                // and the fore grip is where the manifest says on the model
                Assert.IsTrue(weapons.Current.TryAnchor("grip_support", out var g));
                Assert.Less(Vector3.Distance(weapons.ShownModel.transform.TransformPoint(WeaponCatalog.ToUnity(g)), weapons.SupportWorld), 1e-3f);
                Buttons();
                yield return Seconds(0.6f);
                Assert.Greater(weapons.SupportWeight, 0.99f, "carried, the long gun stays in both hands: " + PoseText);
                Assert.Less(Vector3.Distance(weapons.LeftPalm, weapons.SupportWorld), 0.06f, "carried: " + PoseText);
            }
        }

        IEnumerator Trigger(bool aim = true)
        {
            Buttons(right: aim, left: true);
            yield return null;
            yield return null;
            Buttons(right: aim);
            yield return null;
        }

        string Rounds => weapons.CurrentAmmo == null ? "holstered" : FormattableString.Invariant(
            $"{weapons.CurrentAmmo.Rounds} / {weapons.CurrentAmmo.Reserve}{(weapons.CurrentAmmo.Reloading ? " reloading" : "")}, shots {weapons.Shots}, dry {weapons.DryClicks}, {Where}");

        [UnityTest]
        public IEnumerator PistolMagazineReserveAndReload()
        {
            Install();
            yield return Tap(Key.Digit1);
            Buttons(right: true);
            yield return Seconds(0.5f);
            var a = weapons.CurrentAmmo;
            Assert.AreEqual(15, a.Rounds, Rounds);
            Assert.AreEqual(30, a.Reserve, "two spare magazines: " + Rounds);
            for (int i = 0; i < 3; i++) { yield return Trigger(); yield return Seconds(0.2f); }
            Assert.AreEqual(3, weapons.Shots, Rounds);
            Assert.AreEqual(12, a.Rounds, Rounds);
            var fx = ShotEffects.Get();
            Assert.Greater(fx.TracersDrawn, 0, "tracers");
            Assert.Greater(fx.Flashes, 0, "muzzle flashes");
            Assert.Greater(GunshotAudio.Get().Played, 0, "the gunshot sounded");

            yield return Tap(Key.R);
            Assert.IsTrue(a.Reloading, "R reloads: " + Rounds);
            yield return Trigger();
            Assert.AreEqual(3, weapons.Shots, "no shot during a magazine change: " + Rounds);
            yield return Seconds(1.3f);
            Assert.IsFalse(a.Reloading, Rounds);
            Assert.AreEqual(15, a.Rounds, Rounds);
            Assert.AreEqual(27, a.Reserve, "the three came out of the reserve: " + Rounds);

            // empty: a dry click starts the reload
            for (int i = 0; i < 15; i++) { yield return Trigger(); yield return Seconds(0.15f); }
            Assert.AreEqual(0, a.Rounds, Rounds);
            yield return Trigger();
            Assert.AreEqual(1, weapons.DryClicks, "the empty trigger clicks: " + Rounds);
            Assert.IsTrue(a.Reloading, "and reloads: " + Rounds);
            yield return Seconds(1.3f);
            Assert.AreEqual(15, a.Rounds, Rounds);
            Assert.AreEqual(12, a.Reserve, Rounds);

            // putting the gun away stops a reload; the rounds stay where they were
            yield return Trigger();
            yield return Tap(Key.R);
            Assert.IsTrue(a.Reloading, Rounds);
            yield return Tap(Key.Digit1);
            yield return Seconds(1.5f);
            Assert.AreEqual(14, a.Rounds, "holstered mid-reload: " + Rounds);
            Buttons();
        }

        [UnityTest]
        public IEnumerator ShotgunPelletsAndRifleAutomatic()
        {
            Install();
            yield return Tap(Key.Digit2);
            Buttons(right: true);
            yield return Seconds(0.6f);
            yield return Trigger();
            Assert.AreEqual(1, weapons.Shots, Rounds);
            Assert.AreEqual(9, weapons.PelletsFired, "nine pellets in one shot: " + Rounds);
            Assert.Greater(weapons.PelletHits, 0, "the camera looks down at the floor: pellets hit it: " + Rounds);
            Assert.Greater(ShotEffects.Get().SparkBursts, 0, "sparks where they hit");
            yield return Trigger(); // the pump's interval (0.78 s) has not passed: the press is dropped after half a second
            yield return Seconds(0.9f);
            Assert.AreEqual(1, weapons.Shots, Rounds);
            yield return Trigger();
            yield return null;
            Assert.AreEqual(2, weapons.Shots, Rounds);
            Assert.AreEqual(4, weapons.CurrentAmmo.Rounds, Rounds);
            yield return Tap(Key.R); // round by round
            yield return Seconds(0.6f);
            Assert.AreEqual(5, weapons.CurrentAmmo.Rounds, "one shell per 0.48 s: " + Rounds);
            yield return Seconds(0.6f);
            Assert.AreEqual(6, weapons.CurrentAmmo.Rounds, Rounds);

            // the rifle fires automatic while the trigger is held
            yield return Tap(Key.Digit3);
            Buttons(right: true);
            yield return Seconds(0.6f);
            int before = weapons.Shots;
            float pitch = motor.cameraPitch;
            Buttons(right: true, left: true);
            yield return Seconds(0.5f);
            Buttons(right: true);
            yield return Seconds(0.2f);
            int burst = weapons.Shots - before;
            Assert.That(burst, Is.InRange(4, 8), "0.5 s held at 0.086 s a round: " + Rounds);
            Assert.AreEqual(30 - burst, weapons.CurrentAmmo.Rounds, Rounds);
            Assert.Less(motor.cameraPitch, pitch - 0.02f, "the recoil kicked the camera up");
            Buttons();
        }
    }

    /// <summary>Lane shooting (BACKLOG 15): an ammunition box, a magazine for each gun, taken once by walking over it.</summary>
    public class AmmoPickupPlayTests
    {
        GameObject ground, cameraObject, player;
        AmmoPickups pickups;

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(200f, 2f, 200f);
            box.center = new Vector3(0f, -1f, 0f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(0f, 0.02f, 0f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            foreach (var o in new[] { pickups != null ? pickups.gameObject : null, player, cameraObject, ground }) if (o != null) Object.Destroy(o);
            yield return null;
        }

        [UnityTest]
        public IEnumerator WalkingOverABoxTopsUpEveryGun()
        {
            var motor = player.GetComponent<PlayerMotor>();
            motor.readDevices = false;
            var follow = cameraObject.AddComponent<PlayerCamera>();
            follow.target = motor;
            var weapons = PlayerWeapons.Install(motor, follow);
            Assert.IsNotNull(weapons);
            pickups = AmmoPickups.Create(weapons, new[] { new Vector3(0f, 0f, 4f) });
            // lane polish-1: the primitive's default material is stripped from URP builds (magenta): the case and its band use
            // the URP Lit assets under Resources, which every build carries
            Assert.AreEqual(Resources.Load<Material>(AmmoPickups.BoxMaterial), pickups.BoxMaterialOf(0), "the olive case");
            Assert.AreEqual(Resources.Load<Material>(AmmoPickups.StripeMaterial), pickups.StripeMaterialOf(0), "the yellow band");
            Assert.AreEqual("Universal Render Pipeline/Lit", pickups.BoxMaterialOf(0).shader.name);
            Assert.AreEqual("Universal Render Pipeline/Lit", pickups.StripeMaterialOf(0).shader.name);
            for (int i = 0; i < 30; i++) yield return null;
            Assert.AreEqual(0, pickups.Collected, "4 m away");
            Assert.AreEqual(30, weapons.Ammo("kestrel").Reserve);
            motor.Teleport(new Vector3(0f, 0.02f, 4f), 0f);
            for (int i = 0; i < 10; i++) yield return null;
            Assert.AreEqual(1, pickups.Collected, "taken by walking over it");
            Assert.IsFalse(pickups.Box(0).gameObject.activeSelf);
            Assert.AreEqual(45, weapons.Ammo("kestrel").Reserve, "a pistol magazine");
            Assert.AreEqual(18, weapons.Ammo("brant").Reserve, "six shells");
            Assert.AreEqual(90, weapons.Ammo("corvid").Reserve, "a rifle magazine");
        }
    }

    /// <summary>
    /// Lane shooting (BACKLOG 10): a gunshot among the real crowd (the pinned export's walk graph, the editor's tier) sends the
    /// walkers within earshot running or cowering.
    /// </summary>
    public class GunshotCrowdPlayTests
    {
        GameObject ground, cameraObject, player, crowdObject;
        Keyboard keyboard;
        Mouse mouse;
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
            box.center = new Vector3(-300f, -1f, 280f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            // the session's spawn on the plaza (browser 295.6, 277.7; the engine's x mirrored)
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(-295.6f, 0.02f, 277.7f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            yield return null;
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
            foreach (var o in new[] { crowdObject, player, cameraObject, ground }) if (o != null) Object.Destroy(o);
            yield return null;
        }

        [UnityTest, Timeout(300000)]
        public IEnumerator AShotSendsNearbyWalkersRunning()
        {
            var motor = player.GetComponent<PlayerMotor>();
            var follow = cameraObject.AddComponent<PlayerCamera>();
            follow.target = motor;
            var weapons = PlayerWeapons.Install(motor, follow);
            Assert.IsNotNull(weapons);
            crowdObject = new GameObject("Crowd");
            var crowd = crowdObject.AddComponent<OpenCity.Crowd.CrowdDirector>();
            crowd.focus = player.transform;
            weapons.Fired += shot => crowd.Alarm(shot.Origin, shot.Loudness);
            Vector3 at = player.transform.position;
            int near = 0, fleeing = 0, cowering = 0;
            // the crowd loads the export on a worker, then fills in: counted in frames, not the wall clock
            for (int i = 0; i < 60 * 60 && near < 4; i++)
            {
                yield return null;
                if (crowd.Running) near = crowd.Near(at, 30f, out fleeing, out cowering);
            }
            Assert.IsNull(crowd.Problem, crowd.Problem);
            Assert.GreaterOrEqual(near, 4, "walkers within 30 m of the plaza spawn");
            Assert.AreEqual(0, fleeing + cowering, "nobody runs before the shot");

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Digit1));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));
            for (int i = 0; i < 30; i++) yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right).WithButton(MouseButton.Left));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState());
            yield return null;
            Assert.AreEqual(1, weapons.Shots, "the pistol fired");
            for (int i = 0; i < 45; i++) yield return null;
            Assert.Greater(crowd.AlarmsHeard, 0, "the crowd heard it");
            near = crowd.Near(at, 30f, out fleeing, out cowering);
            Assert.GreaterOrEqual(fleeing + cowering, Mathf.Max(1, near / 2), $"{near} walkers within 30 m: {fleeing} fleeing, {cowering} cowering");
            Assert.Greater(fleeing, 0, "most run");
        }
    }
}
