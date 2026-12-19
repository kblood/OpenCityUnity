using System.Collections;
using System.Collections.Generic;
using GameSystems.PlayerState;
using GameSystems.Vehicles;
using NUnit.Framework;
using OpenCity.MissionCars;
using OpenCity.Player;
using OpenCity.Session;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane car-damage (BACKLOG 41): rounds into a car run it through white smoke, black smoke with power loss and fire to an explosion
    /// after the fuse and a charred wreck; the blast hurts by distance (the player, the cars near: a close one catches fire, a far one is
    /// untouched) and shakes the camera unless reduced motion is on; a wreck has no power, does not move under full throttle, offers
    /// no seat and goes once it has stood a minute out of sight. Silent: every source muted, the automated run at volume 0.
    /// </summary>
    public class CarWreckTests
    {
        readonly List<Object> made = new List<Object>();
        GameObject ground, cameraObject, player;
        Camera cam;
        Keyboard keyboard;
        CarWrecks wrecks;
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
            EntryClaims.Reset();
            ReducedMotion.Override = false;
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(0f, -1f, 0f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cam = cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            cameraObject.transform.SetPositionAndRotation(new Vector3(0f, 6f, -26f), Quaternion.Euler(12f, 0f, 0f));
            wrecks = new GameObject("Car wrecks").AddComponent<CarWrecks>();
            wrecks.View = cam;
            made.Add(wrecks.gameObject);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            ReducedMotion.Override = null;
            InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            foreach (var o in made)
            {
                if (o == null) continue;
                if (o is PlayerCar c)
                {
                    CarEntry.Unregister(c);
                    Object.Destroy(c.gameObject);
                }
                else Object.Destroy(o);
            }
            made.Clear();
            foreach (var fx in Object.FindObjectsByType<CarFireEffects>(FindObjectsSortMode.None)) Object.Destroy(fx.gameObject);
            foreach (var a in Object.FindObjectsByType<CarFireAudio>(FindObjectsSortMode.None)) Object.Destroy(a.gameObject);
            if (player != null) Object.Destroy(player);
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            yield return null;
            yield return null;
        }

        PlayerCar Car(Vector3 at, string id = "mote_hatch")
        {
            var c = PlayerCar.Spawn(id, at + Vector3.up * 0.1f, Quaternion.identity);
            CarVehicleLeg.Park(c);
            CarEntry.Register(c);
            made.Add(c);
            return c;
        }

        static void Silent()
        {
            foreach (var s in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None)) s.mute = true;
            if (OpenCity.Audio.AutomationMute.Active) Assert.AreEqual(0f, AudioListener.volume, "an automated run is silent");
        }

        static IEnumerator Seconds(float s)
        {
            for (float t = 0f; t < s; t += Time.deltaTime > 0 ? Time.deltaTime : 1f / 60f)
            {
                Silent();
                yield return null;
            }
        }

        static Vector3 BonnetPoint(PlayerCar car) => car.Model.TransformPoint(0f, car.Data.DimensionsM.y * 0.6f, car.Data.DimensionsM.z * 0.45f);

        [UnityTest]
        public IEnumerator RoundsRunTheStagesToAWreck()
        {
            var car = Car(Vector3.zero);
            yield return Seconds(0.8f);
            var fx = CarFireEffects.Get();
            var seen = new List<EngineStage> { car.Burn.Stage };
            int shots = 0, puffsAtLight = -1, puffsAtDark = -1;
            double powerAtDark = 1;
            while (!car.Burn.Burning && shots < 30)
            {
                Assert.IsTrue(wrecks.Hit(BonnetPoint(car), 0.105, true), "a round at the bonnet hits the car");
                shots++;
                if (seen[seen.Count - 1] != car.Burn.Stage) seen.Add(car.Burn.Stage);
                yield return Seconds(0.35f);
                if (car.Burn.Stage == EngineStage.Light && puffsAtLight < 0) puffsAtLight = fx.Puffs;
                if (car.Burn.Stage == EngineStage.Dark && puffsAtDark < 0)
                {
                    puffsAtDark = fx.Puffs;
                    double sum = 0;
                    for (long t = 0; t < 600; t++) sum += car.Burn.PowerScale(car.Rig.Ticks + t, car.Data.Id);
                    powerAtDark = sum / 600;
                }
            }
            TestContext.WriteLine($"stages {string.Join(" > ", seen)} after {shots} rounds; puffs {fx.Puffs}, power at Dark {powerAtDark:0.00}");
            CollectionAssert.AreEqual(new[] { EngineStage.Clean, EngineStage.Light, EngineStage.Dark, EngineStage.Fire }, seen, "white smoke, black smoke, fire");
            Assert.LessOrEqual(shots, 8, "a pistol magazine into the engine bay sets it alight");
            Assert.Greater(puffsAtLight, 0, "white smoke shows");
            Assert.Greater(fx.Puffs, puffsAtDark, "black smoke shows");
            Assert.Less(powerAtDark, 0.85, "black smoke: the engine misfires and loses power");
            Assert.IsFalse(car.Wrecked);
            Assert.AreEqual(1, wrecks.Ignitions);

            // the fuse: flames for a few seconds, then the explosion
            int flames = fx.FlamePuffs;
            yield return Seconds((float)CarBurn.FireFuseSeconds - 1f);
            Assert.IsFalse(car.Wrecked, "the fuse is still burning");
            Assert.Greater(fx.FlamePuffs, flames, "the engine bay is on fire");
            yield return Seconds(1.6f);
            Assert.IsTrue(car.Wrecked, "the fuse ran out: it blew up");
            Assert.AreEqual(EngineStage.Wreck, car.Burn.Stage);
            Assert.AreEqual(1, wrecks.Explosions);
            Assert.AreEqual(1, fx.Blasts);
            Assert.IsTrue(car.Charred, "the wreck is charred");
            Assert.IsFalse(car.Running);
            Assert.AreEqual(0.0, car.Power, "a wreck has no engine");
            double engine = car.Burn.State.Engine;
            Assert.AreEqual(BurnEvents.None, car.Burn.Hit(0.105, new Vec3(0, 0, 1.5), car.Rig.Tuning.ChassisSizeM), "a wreck takes no more rounds");
            Assert.AreEqual(engine, car.Burn.State.Engine);
        }

        [UnityTest]
        public IEnumerator ARoundAtTheLowRearSideHolesTheTank()
        {
            var car = Car(Vector3.zero);
            yield return Seconds(0.8f);
            Physics.SyncTransforms();
            // as the route shoots it: from 11 m off the car's side, at eye height
            Vector3 side = car.Model.right;
            Vector3 eye = car.Rig.Body.position + side * 11f + Vector3.up * (1.7f - car.Rig.Body.position.y);
            Vector3 aim = CarWrecks.TankAim(car, side);
            Assert.IsTrue(Physics.Raycast(eye, (aim - eye).normalized, out RaycastHit hit, 20f), "the round lands");
            Assert.AreEqual(car.Rig.Body, hit.rigidbody, "the round lands on the car, not under it");
            Vec3 local = CarWrecks.ShellLocal(car, hit.point, out Vec3 shell);
            TestContext.WriteLine(System.FormattableString.Invariant($"tank round ends at shell ({local.X:0.00}, {local.Y:0.00}, {local.Z:0.00}) of ({shell.X:0.00}, {shell.Y:0.00}, {shell.Z:0.00})"));
            Assert.AreEqual(HitSpot.Tank, CarBurn.SpotOf(local, shell), "the low rear quarter of the shell is the tank");
            Assert.IsTrue(wrecks.Hit(hit.point, 0.105, true));
            Assert.AreEqual(1, car.Burn.TankHits);
            Assert.IsTrue(car.Burn.Leaking, "a holed tank leaks");
            Assert.AreEqual(1, wrecks.Leaks);
            // and a round at the bonnet from the same spot is the engine's
            Vector3 bonnet = BonnetPoint(car);
            Assert.IsTrue(Physics.Raycast(eye, (bonnet - eye).normalized, out hit, 20f));
            Assert.AreEqual(HitSpot.Engine, CarBurn.SpotOf(CarWrecks.ShellLocal(car, hit.point, out shell), shell), "the front quarter is the engine");
        }

        [UnityTest]
        public IEnumerator TheBlastFallsOffWithDistance()
        {
            var bomb = Car(Vector3.zero);
            var near = Car(new Vector3(3.6f, 0f, 0f));
            var mid = Car(new Vector3(-9f, 0f, 0f));
            var far = Car(new Vector3(0f, 0f, 24f));
            var body = new GameObject("player stand-in");
            body.transform.position = new Vector3(0f, 0f, -6f);
            made.Add(body);
            var vitals = new Vitals();
            wrecks.Player = body.transform;
            wrecks.Vitals = vitals;
            yield return Seconds(0.8f);

            wrecks.Detonate(bomb);
            yield return null;
            Silent();
            Vector3 at = wrecks.LastBlastAt;
            double expected = CarWrecks.PlayerBlastDamage * CarBurn.BlastFalloff(Vector3.Distance(body.transform.position + Vector3.up * 1.1f, at));
            TestContext.WriteLine($"player took {wrecks.LastPlayerDamage:0.0} (health {vitals.Health:0.0}, armour {vitals.Armour:0.0}); near {near.Burn.State.Health:0.00} burning {near.Burn.Burning}, mid {mid.Burn.State.Health:0.00}, far {far.Burn.State.Health:0.00}");
            Assert.AreEqual(expected, wrecks.LastPlayerDamage, 1e-6, "the player's damage by distance");
            Assert.Greater(wrecks.LastPlayerDamage, 5.0);
            Assert.Less(wrecks.LastPlayerDamage, CarWrecks.PlayerBlastDamage * 0.6, "6 m off is not the heart of it");
            Assert.Less(vitals.Health + vitals.Armour, Vitals.DefaultMaxHealth + Vitals.DefaultMaxArmour, "the vitals took it");
            Assert.IsTrue(near.Burn.Burning, "a car 3.6 m off catches fire");
            Assert.IsFalse(mid.Burn.Burning, "a car 9 m off does not");
            Assert.Less(near.Burn.State.Health, mid.Burn.State.Health, "nearer is worse");
            Assert.Less(mid.Burn.State.Health, 1.0, "9 m off still feels it");
            Assert.AreEqual(1.0, far.Burn.State.Health, "24 m off is out of reach");
            Assert.AreEqual(2, wrecks.LastCarsReached);
            Assert.Greater(CarBurn.BlastFalloff(2), CarBurn.BlastFalloff(5));
            Assert.Greater(CarBurn.BlastFalloff(5), CarBurn.BlastFalloff(9));

            // the camera shook (26 m off), and does not with reduced motion
            var shake = cam.GetComponent<CameraShake>();
            Assert.IsNotNull(shake, "the blast shook the camera");
            Assert.AreEqual(1, shake.Shakes);
            ReducedMotion.Override = true;
            wrecks.Detonate(near);
            yield return null;
            Assert.AreEqual(1, shake.Shakes, "reduced motion: no shake");
            Assert.AreEqual(2, wrecks.Explosions);
        }

        [UnityTest]
        public IEnumerator AWreckIsNeverDrivenAndGoesOutOfSight()
        {
            var wreck = Car(Vector3.zero);
            var good = Car(new Vector3(12f, 0f, 0f));
            yield return Seconds(1f);
            wrecks.Detonate(wreck);
            yield return Seconds(3f); // the hop settles
            Assert.IsTrue(wreck.Wrecked);
            Assert.IsFalse(wreck.Burn.Drivable);

            // full throttle in both: the good car drives off, the wreck stays
            foreach (var c in new[] { wreck, good }) { c.AcceptInput = true; c.Parked = false; c.Running = true; }
            Vector3 w0 = wreck.Model.position, g0 = good.Model.position;
            for (int i = 0; i < 150; i++)
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                Silent();
                yield return null;
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            float wMoved = Vector3.Distance(w0, wreck.Model.position), gMoved = Vector3.Distance(g0, good.Model.position);
            TestContext.WriteLine($"under throttle: wreck {wMoved:0.00} m, good car {gMoved:0.00} m; wreck power {wreck.Power}");
            Assert.Greater(gMoved, 2f, "the good car drives");
            Assert.Less(wMoved, 0.4f, "the wreck does not");
            Assert.AreEqual(0.0, wreck.Power);
            Assert.IsFalse(wreck.Running, "the host keeps a wreck's engine off");

            // no seat in a wreck: the entry passes it over
            good.AcceptInput = false; good.Parked = true; good.Running = false;
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), wreck.Model.position + wreck.Model.right * -2.2f, Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            var entry = player.AddComponent<CarEntry>();
            entry.readKeys = false;
            yield return Seconds(0.3f);
            bool any = entry.Candidate(out var best, out _, out _);
            Assert.IsFalse(any && best == wreck, "a wreck offers no seat");
            // the same stand by a good car finds its seat (the check above is not empty)
            yield return Seconds(2f);
            player.GetComponent<PlayerMotor>().Teleport(good.Model.position + good.Model.right * -2.2f, 0f);
            yield return Seconds(0.3f);
            Assert.IsTrue(entry.Candidate(out best, out _, out _) && best == good, "a good car offers its seat");

            // out of sight for a minute: gone; seen, it stays
            wreck.Burn.Update(CarBurn.WreckSeconds + 1);
            cameraObject.transform.SetPositionAndRotation(wreck.Model.position + new Vector3(0f, 4f, -15f), Quaternion.Euler(10f, 0f, 0f));
            yield return Seconds(0.2f);
            Assert.IsTrue(wreck != null && CarEntry.Cars.Contains(wreck), "a wreck in view stays");
            cameraObject.transform.rotation = Quaternion.Euler(10f, 180f, 0f);
            yield return Seconds(0.2f);
            Assert.IsTrue(wreck == null, "out of sight after a minute: gone");
            Assert.IsFalse(CarEntry.Cars.Contains(wreck));
            Assert.AreEqual(1, wrecks.Despawns);
        }
    }
}
