using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using OpenCity.City;
using OpenCity.Player;
using OpenCity.TwoWheel.Ride;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// The rideable bikes with the production player at a fixed 60 fps, driven by Input System events: F walks to the parked bike and gets
    /// on, the throttle rides, S stops, F gets off; hands and feet stay within 2 cm and nothing pops; a steady circle leans to
    /// within 5 % of atan(v^2 / (g r)); a wall throws the rider, who gets up and rides again; and the F seam (EntryClaims).
    /// </summary>
    public class PlayerBikeTests
    {
        static readonly Vector3 At = new Vector3(-30f, 0f, 0f);
        GameObject ground, wall, player, cameraObject;
        PlayerMotor motor;
        BikeEntry entry;
        BikeProbe probe;
        PlayerBike bike;
        Keyboard keyboard;
        Gamepad pad;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        [UnitySetUp]
        public IEnumerator Spawn()
        {
            Time.captureFramerate = 60;
            background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            // the batch editor has no focused Game view; without this it keeps the keyboard for itself
            editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            keyboard = InputSystem.AddDevice<Keyboard>();
            pad = InputSystem.AddDevice<Gamepad>();
            EntryClaims.Reset();
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(0f, -1f, 0f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            cameraObject.AddComponent<AudioListener>();
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), At + new Vector3(-1.6f, 0.02f, -0.6f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            cameraObject.AddComponent<PlayerCamera>().target = motor;
            entry = BikeCity.AddEntry(motor, cameraObject.GetComponent<Camera>());
            probe = player.AddComponent<BikeProbe>();
            probe.entry = entry;
            for (int i = 0; i < 20; i++) yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            InputSystem.RemoveDevice(keyboard);
            InputSystem.RemoveDevice(pad);
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            Object.Destroy(player);
            if (bike != null) Object.Destroy(bike.gameObject);
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            if (wall != null) Object.Destroy(wall);
            yield return null;
            Assert.AreNotEqual(SimulationMode.Script, Physics.simulationMode, "the clock was not given back");
        }

        void Keys(params Key[] keys) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));

        void Pad(float x, float throttle) =>
            InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(x, 0f), rightTrigger = throttle });

        static IEnumerator Seconds(float s)
        {
            for (int i = Mathf.CeilToInt(s * 60f); i > 0; i--) yield return null;
        }

        static IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            for (int i = Mathf.CeilToInt(seconds * 60f); i > 0 && !done(); i--) yield return null;
            Assert.IsTrue(done(), what);
        }

        IEnumerator Tap(Key key)
        {
            Keys(key);
            yield return null;
            yield return null;
            Keys();
            yield return null;
        }

        void CheckRider(bool kerbs = false)
        {
            Line($"hand {probe.HandM * 100:0.00} cm, foot {probe.FootM * 100:0.00} cm, planted {probe.PlantedM * 100:0.00} cm, pop {probe.PopM * 100:0.00} cm ({probe.PopAt}), limbs {probe.LimbPopM * 100:0.00} cm ({probe.LimbPopAt}), thrown {probe.CrashPopM * 100:0.00} cm ({probe.CrashPopAt}), bars {probe.BarRate:0.0} rad/s, {probe.BarStepRad * Mathf.Rad2Deg:0.0} deg, {probe.RidingFrames} frames");
            Assert.Greater(probe.RidingFrames, 60);
            Line($"tyres on even ground {bike.WorstTyreEvenM * 100:0.00} cm in, {bike.WorstTyreEvenHoverM * 100:0.00} cm over ({bike.WorstTyreEvenAt}); at a kerb {bike.WorstTyreM * 100:0.0}, {bike.WorstTyreHoverM * 100:0.0} cm");
            if (!kerbs) Assert.LessOrEqual(Mathf.Max(bike.WorstTyreEvenM, bike.WorstTyreEvenHoverM), 0.02f, "a tyre in or over even ground");
            Assert.AreEqual(0, probe.BadNumbers, "NaN");
            Assert.LessOrEqual(probe.HandM, 0.02f, "hand off the grip");
            Assert.LessOrEqual(probe.FootM, 0.02f, "foot off the pedal");
            Assert.LessOrEqual(probe.PopM, 0.05f, "pop " + probe.PopAt);
            Assert.LessOrEqual(probe.LimbPopM, 0.05f, "limb pop " + probe.LimbPopAt);
            Assert.LessOrEqual(probe.CrashPopM, 0.05f, "pop in the crash " + probe.CrashPopAt);
            Assert.LessOrEqual(probe.BarRate, BikeProbe.BarRateLimit(bike), "the bars jump");
        }

        static void Line(FormattableString s) => TestContext.WriteLine(s.ToString(CultureInfo.InvariantCulture));

        [UnityTest]
        public IEnumerator GetsOnRidesAndGetsOff([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id)
        {
            bike = PlayerBike.Spawn(id, At, Quaternion.identity);
            probe.bike = bike;
            Assert.AreEqual(OpenCity.Tiers.PhysicsLayers.Vehicle, bike.gameObject.layer);
            Assert.IsTrue(bike.Parked && bike.Body.isKinematic);
            yield return Seconds(0.3f);
            yield return Tap(Key.F);
            yield return Until(() => entry.State == BikeEntry.Phase.Riding, 12f, $"get on ({entry.State}, {entry.Problem})");
            Assert.AreSame(bike, PlayerBike.ClockOwner);
            Assert.AreEqual(SimulationMode.Script, Physics.simulationMode);
            Assert.IsNotNull(entry.Rider, "the placeholder rides, not the production rider");
            yield return Seconds(0.6f);
            long ticks = bike.Ticks;
            Keys(Key.W);
            yield return Seconds(4f);
            Assert.AreEqual(480, bike.Ticks - ticks, 4, "120 Hz clock");
            Assert.Greater(bike.Output.SpeedMps, bike.Data.IsBicycle ? 3.0 : 15.0);
            Line($"{id}: {bike.Output.SpeedMps:0.0} m/s after 4 s, {bike.DistanceM:0.0} m");
            Keys(Key.W, Key.D);
            yield return Seconds(1.2f);
            Assert.Less(bike.Output.LeanRad, -0.05, "D leans right");
            Keys(Key.S);
            yield return Until(() => bike.Crashed || Math.Abs(bike.Output.SignedSpeedMps) < 0.15, 8f, "stop");
            Keys();
            yield return Seconds(0.6f);
            Line($"stopped: {bike.Output.SignedSpeedMps:0.00} m/s, lean {bike.Output.LeanRad:0.00}");
            Assert.IsFalse(bike.Crashed, bike.CrashCause.ToString());
            yield return Tap(Key.F);
            yield return Until(() => entry.State == BikeEntry.Phase.OnFoot, 6f, $"get off ({entry.Problem})");
            Assert.IsTrue(bike.Parked && motor.enabled);
            yield return Seconds(0.5f);
            Assert.IsTrue(motor.Grounded);
            Assert.Less((motor.transform.position - bike.transform.position).magnitude, 1.6f);
            CheckRider();
        }

        [UnityTest]
        public IEnumerator SteadyCircleLeans([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(-0.5f, 0.5f)] float stick)
        {
            bike = PlayerBike.Spawn(id, At, Quaternion.identity);
            probe.bike = bike;
            Assert.IsTrue(entry.MountNow(bike), entry.Problem);
            float speed = id == BikeCatalog.Bicycle ? 4.5f : 9f, integral = 0f;
            void Drive(float x)
            {
                float e = speed - (float)bike.Output.SignedSpeedMps;
                integral = Mathf.Clamp(integral + e * Time.deltaTime * 0.5f, 0f, 0.8f);
                float t = Mathf.Clamp01(0.9f * e + integral);
                Pad(x, t <= 0.005f ? 0f : 0.13f + 0.87f * t);
            }
            for (int i = 0; i < 60 * 8; i++) { Drive(0f); yield return null; }
            for (int i = 0; i < 60 * 5; i++) { Drive(stick); yield return null; }
            var samples = new List<(Vector2, double, float)>();
            for (int i = 0; i < 60 * 14; i++)
            {
                Drive(stick);
                yield return null;
                var p = bike.Body.position;
                samples.Add((new Vector2(p.x, p.z), bike.Ticks * PlayerBike.Step, (float)bike.Output.LeanRad));
            }
            Assert.IsFalse(bike.Crashed, bike.CrashCause.ToString());
            var c = BikeTrackRoute.Circle.Fit(samples);
            Line($"{id} stick {stick}: {c.SpeedMps:0.00} m/s, R {c.RadiusM:0.00} m (fit {c.FitErrorM:0.00}), lean {c.LeanRad:0.0000}, expected {c.ExpectedRad:0.0000}, {c.Error * 100:0.00} %, {c.TurnRad / 6.2832f:0.0} turns");
            Assert.Greater(c.TurnRad, 2f * Mathf.PI);
            Assert.LessOrEqual(c.Error, 0.05f);
            Assert.AreEqual(Mathf.Sign(-stick), Mathf.Sign((float)bike.Output.LeanRad), "leans into the turn");
            CheckRider();
        }

        /// <summary>Keys are all or nothing: full throttle and full lean held, then full brakes, must not throw the rider.</summary>
        [UnityTest]
        public IEnumerator HeldKeysNeverSlideOut([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(1.5f, 4f, 9f)] float runUp)
        {
            bike = PlayerBike.Spawn(id, At, Quaternion.identity);
            probe.bike = bike;
            Assert.IsTrue(entry.MountNow(bike), entry.Problem);
            yield return Seconds(0.3f);
            Keys(Key.W);
            yield return Seconds(runUp);
            for (int turn = 0; turn < 4; turn++)
            {
                var side = turn % 2 == 0 ? Key.D : Key.A;
                Keys(Key.W, side);
                yield return Seconds(2.5f);
                string at = FormattableString.Invariant($"turn {turn} at {bike.Output.SpeedMps:0.0} m/s, lean {bike.Output.LeanRad:0.00}");
                Line($"{id}: {at}");
                Assert.IsFalse(bike.Crashed, bike.CrashCause + ", " + at);
                Keys(Key.S, side);
                yield return Seconds(turn == 3 ? 6f : 1f);
                Assert.IsFalse(bike.Crashed, bike.CrashCause + " braking, " + at);
            }
            Assert.Greater(bike.MaxAbsLeanRad, 0.2f);
            CheckRider();
        }

        [UnityTest]
        public IEnumerator WallThrowsTheRiderWhoRidesAgain([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(60, 120, 400)] int rate)
        {
            bike = PlayerBike.Spawn(id, At, Quaternion.identity);
            probe.bike = bike;
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.transform.localScale = new Vector3(12f, 3f, 0.4f);
            wall.transform.position = At + new Vector3(0f, 1.5f, 40f);
            Assert.IsTrue(entry.MountNow(bike), entry.Problem);
            bike.Measure = true;
            yield return Seconds(0.3f);
            Keys(Key.W);
            float arrived = 0f;
            for (int i = 0; i < 60 * 12 && !bike.Crashed; i++) { arrived = Mathf.Max(arrived, (float)bike.Output.SpeedMps); yield return null; }
            Assert.IsTrue(bike.Crashed, FormattableString.Invariant($"no crash: {bike.Output.SignedSpeedMps:0.00} m/s at {bike.transform.position}, throttle {bike.Intent.Throttle}, {bike.DistanceM:0.0} m ridden, wall at {wall.transform.position}, {bike.ContactsSeen} contacts ({bike.WorstContactWith})"));
            Keys();
            Time.captureFramerate = rate; // the crash at a smoke's frame rate too: a jump hides in a long frame
            Line($"{id}: {bike.CrashCause} at {bike.CrashSpeedMps:0.0} m/s, rode up to {arrived:0.0} m/s");
            Assert.AreEqual(arrived, bike.CrashSpeedMps, 0.5f, "the crash speed is what the wall left, not what the bike arrived with");
            yield return Until(() => entry.State == BikeEntry.Phase.OnFoot, 14f * rate / 60f, $"get up ({entry.State})");
            Time.captureFramerate = 60;
            Assert.IsTrue(bike.Fallen && motor.enabled);
            Assert.Less(Vector3.Dot(bike.transform.up, Vector3.up), 0.5f, "the bike still stands");
            Assert.Less(motor.transform.position.z, wall.transform.position.z, "through the wall");
            Assert.LessOrEqual(bike.WorstContactM, 0.02f, "into " + bike.WorstContactWith);
            yield return Seconds(0.5f);
            Assert.IsTrue(motor.Grounded);
            // back to it (the walk with keys is the smoke routes'); F lifts it and gets on
            probe.measure = false; // the test's teleport and the drop after it are no pops
            // (at 400: so near that the bike would stand up into the player; at 120: by its front wheel on the far side, so the way
            // goes all round it; at 60 he walks up to it and leans on it: no climbing)
            motor.Teleport(bike.transform.position + new Vector3(rate == 400 ? 0.4f : rate == 120 ? 1f : -2.4f, 0.05f, rate == 120 ? 0.5f : -0.5f), rate > 60 ? 0f : 90f);
            yield return Seconds(0.4f);
            probe.measure = true;
            probe.Forget();
            if (rate == 60)
            {
                float ground = motor.transform.position.y, climbed = 0f;
                Keys(Key.W);
                for (int i = 0; i < 120; i++) { yield return null; climbed = Mathf.Max(climbed, motor.transform.position.y - ground); }
                Keys();
                Line($"{id}: walked against it to {motor.transform.position - bike.transform.position}, {climbed * 100:0} cm up, pop {probe.PopM * 100:0.0} cm ({probe.PopAt})");
                Assert.Less(climbed, 0.05f, "the player climbs the fallen bike");
            }
            yield return Tap(Key.F);
            yield return Until(() => entry.State == BikeEntry.Phase.Riding, 12f, $"get on again ({entry.State}, {entry.Problem})");
            yield return Seconds(1f);
            CheckRider();
        }

        /// <summary>The steering held while pulling away, backing up, riding off again and stopping: the bars change hands from the
        /// arms to the balance at walking pace, and hands and bars go there, they do not jump.</summary>
        [UnityTest]
        public IEnumerator TheBarsNeverJumpAtWalkingPace([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(false, true)] bool gamepad, [Values(60, 90)] int rate)
        {
            Time.captureFramerate = rate; // 90: frames of one and of two physics ticks in turn
            bike = PlayerBike.Spawn(id, At, Quaternion.identity);
            probe.bike = bike;
            Assert.IsTrue(entry.MountNow(bike), entry.Problem);
            yield return Seconds(0.5f);
            foreach (int side in new[] { 1, -1 })
            {
                Drive(gamepad, side, 1);
                yield return Seconds(2.5f);
                Assert.IsFalse(bike.Crashed, $"pulling away: {bike.CrashCause}");
                float fastest = (float)bike.Output.SpeedMps;
                Drive(gamepad, side, -1);
                yield return Until(() => bike.Crashed || bike.Output.SignedSpeedMps < -0.4, 8f, "back up");
                Drive(gamepad, -side, -1);
                yield return Seconds(0.8f);
                Drive(gamepad, -side, 1);
                yield return Seconds(1.6f);
                Drive(gamepad, -side, -1);
                yield return Until(() => bike.Crashed || Math.Abs(bike.Output.SignedSpeedMps) < 0.15, 8f, "stop");
                Drive(gamepad, -side, 0);
                yield return Seconds(0.8f);
                Line($"{id} {(gamepad ? "pad" : "keys")} {side}: rode {fastest:0.0} m/s, stands at {bike.Output.SignedSpeedMps:0.00} m/s, lean {bike.Output.LeanRad:0.00}, bars so far {probe.BarRate:0.0} rad/s, limbs {probe.LimbPopM * 100:0.0} cm");
                Assert.IsFalse(bike.Crashed, bike.CrashCause.ToString());
            }
            Drive(gamepad, 0, 0);
            CheckRider();
        }

        void Drive(bool gamepad, int right, int go)
        {
            if (gamepad) { InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(right, 0f), rightTrigger = go > 0 ? 1f : 0f, leftTrigger = go < 0 ? 1f : 0f }); return; }
            var keys = new List<Key>();
            if (right != 0) keys.Add(right > 0 ? Key.D : Key.A);
            if (go != 0) keys.Add(go > 0 ? Key.W : Key.S);
            Keys(keys.ToArray());
        }

        /// <summary>The foot goes down to the road and back onto its pedal or peg while the bike creeps off, stops and creeps off again:
        /// also when it changes its mind half-way there, and at any frame rate.</summary>
        [UnityTest]
        public IEnumerator TheFootGoesDownAndUpWithoutAJump([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(60, 200)] int rate)
        {
            bike = PlayerBike.Spawn(id, At, Quaternion.identity);
            probe.bike = bike;
            Assert.IsTrue(entry.MountNow(bike), entry.Problem);
            yield return Seconds(0.5f);
            Time.captureFramerate = rate;
            int changes = 0;
            bool down = true;
            for (int side = -1; side <= 1; side++)
                foreach (float go in new[] { 0.1f, 0.2f, 0.4f, 0.8f })
                    foreach (float rest in new[] { 0.2f, 0.4f, 0.8f, 1.6f })
                    {
                        float pop = probe.LimbPopM;
                        for (int part = 0; part < 2; part++)
                        {
                            for (int i = Mathf.CeilToInt((part == 0 ? go : rest) * rate); i > 0; i--)
                            {
                                // off, then the rear brake (the other one walks it back)
                                var state = new GamepadState { leftStick = new Vector2(side, 0f), rightTrigger = part == 0 ? 1f : 0f };
                                InputSystem.QueueStateEvent(pad, part == 1 ? state.WithButton(GamepadButton.South) : state);
                                yield return null;
                                bool now = bike.Output.State == GameSystems.TwoWheel.RiderState.FootDown;
                                if (now != down) { down = now; changes++; }
                            }
                        }
                        if (probe.LimbPopM > Mathf.Max(0.02f, pop)) Line($"{id} at {rate}/s, {go:0.00} s on and {rest:0.00} s off: limbs {probe.LimbPopM * 100:0.0} cm ({probe.LimbPopAt})");
                        Assert.IsFalse(bike.Crashed, bike.CrashCause.ToString());
                    }
            Drive(true, 0, 0);
            Line($"{id} at {rate}/s: the foot changed its mind {changes} times");
            Assert.Greater(changes, 10);
            CheckRider();
        }

        /// <summary>Flat out, hard on the brakes, steered through it all: the tyres neither sink into the road nor hang over it.</summary>
        [UnityTest]
        public IEnumerator TheTyresKeepToTheRoad([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id)
        {
            bike = PlayerBike.Spawn(id, At, Quaternion.identity);
            probe.bike = bike;
            Assert.IsTrue(entry.MountNow(bike), entry.Problem);
            bike.Place(new Vector3(0f, 0f, -950f), Quaternion.identity, 0);
            bike.Measure = true;
            yield return Seconds(0.5f);
            float worst = 0f;
            IEnumerator Part(string what, float x, int go, float seconds, Func<bool> done = null)
            {
                Drive(true, 0, 0);
                for (int i = Mathf.CeilToInt(seconds * 60f); i > 0 && !bike.Crashed && (done == null || !done()); i--)
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(x, 0f), rightTrigger = go > 0 ? 1f : 0f, leftTrigger = go < 0 ? 1f : 0f });
                    yield return null;
                    float now = Mathf.Max(bike.WorstTyreEvenM, bike.WorstTyreEvenHoverM);
                    if (now > worst + 0.001f) { worst = now; Line($"{id}, {what}: {bike.WorstTyreEvenAt}"); }
                }
                Assert.IsFalse(bike.Crashed, $"{what}: {bike.CrashCause}");
            }
            yield return Part("away", 0f, 1, 18f);
            yield return Part("brakes", 0f, -1, 10f, () => bike.Output.SpeedMps < 0.5);
            yield return Part("away again", 0f, 1, 4f);
            yield return Part("leans left", -0.6f, 0, 3f);
            yield return Part("leans right", 0.6f, 0, 2f);
            yield return Part("brakes leaning", 0.3f, -1, 8f, () => bike.Output.SpeedMps < 0.5);
            CheckRider();
            // and up to the wall itself: the last tick before the crash is still the rider's. Where in a tick it arrives (the sixths)
            // decides how many ticks the stop takes
            var runs = id == BikeCatalog.Bicycle ? new[] { (6.1f, 0f, 0) }
                : new[] { (13.5f, 0f, 0), (25.7f, 0f, 0), (44f, 0f, 0), (31.8f, 0.3f, 0), (31.8f, 0.3f, 1), (31.8f, 0.3f, 2), (31.8f, 0.3f, 3), (31.8f, 0.3f, 4), (31.8f, 0.3f, 5) };
            foreach ((float speed, float stick, int sixth) in runs)
            {
                bike.Place(new Vector3(0f, 0f, -900f), Quaternion.identity, speed);
                probe.Forget();
                if (wall != null) Object.DestroyImmediate(wall);
                wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.transform.localScale = new Vector3(14f, 3f, 0.4f);
                wall.transform.position = new Vector3(0f, 1.5f, -900f + speed * (2f + sixth / 720f));
                wall.transform.rotation = Quaternion.Euler(0f, stick * 30f, 0f); // and not square on
                Physics.SyncTransforms();
                for (int i = 0; i < 60 * 5 && !bike.Crashed; i++)
                {
                    Pad(stick == 0f ? 0.02f : (i / 25 & 1) == 0 ? stick : -stick, 1f); // straight, or weaving
                    yield return null;
                }
                Pad(0f, 0f);
                Assert.IsTrue(bike.Crashed);
                float now = Mathf.Max(bike.WorstTyreEvenM, bike.WorstTyreEvenHoverM);
                Line($"{id}, the wall at {bike.CrashSpeedMps:0.0} m/s, lean {bike.Rig.Output.LeanRad:0.00}, {sixth}/6 tick: {now * 100:0.00} cm, {bike.WorstTyreCrashM * 100:0.00} at the stop, {bike.WorstTyreEvenAt}");
                Assert.LessOrEqual(now, 0.02f, "a tyre in or over even ground");
                if (id == BikeCatalog.Bicycle || sixth == 5) break;
                yield return Until(() => entry.State == BikeEntry.Phase.OnFoot, 14f, "up");
                yield return null;
                Object.Destroy(bike.gameObject);
                yield return null;
                bike = PlayerBike.Spawn(id, At, Quaternion.identity);
                probe.bike = bike;
                Assert.IsTrue(entry.MountNow(bike), entry.Problem);
                bike.Measure = true;
            }
        }

        /// <summary>Pulling away the foot leaves the road, the kerb or the gutter 16 cm under the bike for its pedal or peg without a
        /// jerk: its speed against the bike changes by at most 1.2 m/s within 10 ms. Looked at every 2 ms, so it holds at any frame
        /// rate: at 200 frames/s the heel's drop of 4.5 m/s was a step of 2 cm, in a 14 ms frame of the city 5.4 cm.</summary>
        [UnityTest]
        public IEnumerator TheFootLeavesTheRoadWithoutAJerk([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(-0.1f, 0.01f, 0.06f, 0.2f)] float inside)
        {
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Sidewalk";
            wall.transform.localScale = new Vector3(12f, 0.16f, 80f);
            wall.transform.position = At + new Vector3(6f, 0.08f, 30f);
            Physics.SyncTransforms();
            Vector3 from = At + new Vector3(3f, 0.16f, 0f);
            var heading = Quaternion.Euler(0f, -25f, 0f);
            bike = PlayerBike.Spawn(id, from, heading);
            probe.bike = bike;
            Assert.IsTrue(entry.MountNow(bike), entry.Problem);
            Transform foot = null;
            foreach (var t in entry.Rider.Bike.GetComponentsInChildren<Transform>(true)) if (t.name.StartsWith("HP_FootDown")) foot = t;
            bike.Place(new Vector3(At.x - (foot.position.x - bike.transform.position.x) + inside, from.y, 0f), heading, 0); // the foot this far inside the kerb
            yield return Seconds(1.5f);
            const int rate = 500, window = 5;
            Time.captureFramerate = rate;
            var speeds = new List<Vector3>();
            Vector3 last = default;
            float worst = 0f;
            string at = "";
            bool left = entry.Rider.Spec.FootDownLeft, up = false;
            for (int i = 0; i < rate * 0.8f; i++)
            {
                Pad(-0.5f, 1f);
                yield return null;
                var rider = entry.Rider;
                Vector3 p = rider.Bike.InverseTransformPoint((left ? rider.Skeleton.LegL : rider.Skeleton.LegR).C.position);
                if (i > 0) speeds.Add((p - last) * rate);
                last = p;
                up |= rider.FootDownWeight <= 0f;
                int n = speeds.Count;
                if (n <= window) continue;
                float change = (speeds[n - 1] - speeds[n - 1 - window]).magnitude;
                if (change > worst) { worst = change; at = FormattableString.Invariant($"at {i * 1000 / rate} ms, weight {rider.FootDownWeight:0.00}, {speeds[n - 1 - window]} then {speeds[n - 1]} m/s"); }
            }
            Pad(0f, 0f);
            Line($"{id}, foot {inside * 100:0} cm inside the kerb: {worst:0.00} m/s in 10 ms {at}");
            Assert.IsTrue(up, "the foot never came up");
            Assert.LessOrEqual(worst, 1.2f, at);
        }

        /// <summary>Pulling away from beside the kerb's edge the ground under the foot that is just coming up falls away by 16 cm (or
        /// rises): the foot goes there, it does not jump.</summary>
        [UnityTest]
        public IEnumerator TheFootComesUpOverAKerb([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(true, false)] bool down)
        {
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Sidewalk";
            wall.transform.localScale = new Vector3(12f, 0.16f, 80f);
            wall.transform.position = At + new Vector3(down ? 6f : -6f, 0.08f, 30f); // its edge along x = 0, the bike over it to -x
            Physics.SyncTransforms();
            Time.captureFramerate = 200;
            foreach (float inside in new[] { 0.01f, 0.03f, 0.06f, 0.1f, 0.16f, 0.25f })
            {
                Vector3 from = At + new Vector3(3f, down ? 0.16f : 0f, 0f);
                var heading = Quaternion.Euler(0f, -25f, 0f);
                bike = PlayerBike.Spawn(id, from, heading);
                probe.bike = bike;
                Assert.IsTrue(entry.MountNow(bike), entry.Problem);
                Transform foot = null;
                foreach (var t in entry.Rider.Bike.GetComponentsInChildren<Transform>(true)) if (t.name.StartsWith("HP_FootDown")) foot = t;
                Assert.IsNotNull(foot);
                float edge = foot.position.x - bike.transform.position.x;
                bike.Place(new Vector3(At.x - edge + inside, from.y, 0f), heading, 0);
                probe.Forget();
                yield return Seconds(1.5f);
                float before = probe.LimbPopM;
                Pad(0f, 1f);
                for (int i = 0; i < 200; i++) yield return null;
                Pad(0f, 0f);
                Line($"{id} {(down ? "down" : "up")}, {inside * 100:0} cm before the edge: limbs {probe.LimbPopM * 100:0.0} cm ({probe.LimbPopAt})");
                Assert.IsFalse(bike.Crashed, bike.CrashCause.ToString());
                yield return Until(() => { Keys(Key.Space); return bike.Output.SpeedMps < 0.1; }, 20f, "stop");
                Keys();
                CheckRider(kerbs: true);
                Object.Destroy(bike.gameObject);
                yield return null;
                yield return Until(() => entry.State == BikeEntry.Phase.OnFoot && entry.Rider.Current == OpenCity.TwoWheel.BikeRider.Phase.OnFoot, 5f, "off");
                motor.Teleport(At + new Vector3(3f, 0.2f, -6f), 0f);
                yield return Seconds(0.5f);
            }
        }

        /// <summary>Up after the crash, right beside the bike or half over it, the player walks at it and then takes it: he neither
        /// climbs it nor drops off it when it is picked up under him.</summary>
        [UnityTest]
        public IEnumerator WalksAroundTheBikeHeFellOff([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(false, true)] bool leans)
        {
            var bad = new List<string>();
            foreach (float speed in id == BikeCatalog.Bicycle ? new[] { 5.2f, 6f, 7f } : new[] { 8f, 13.5f, 25.7f, 31.8f })
                foreach (float angle in new[] { 0f, 4f, 20f })
                {
                    if (speed * Mathf.Cos(angle * Mathf.Deg2Rad) < 4.7f) continue;
                    probe.measure = false;
                    Time.captureFramerate = 120;
                    bike = PlayerBike.Spawn(id, At, Quaternion.identity);
                    wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    wall.transform.localScale = new Vector3(60f, 6f, 2f);
                    wall.transform.SetPositionAndRotation(At + new Vector3(0f, 3f, 6f + speed * 0.3f), Quaternion.Euler(0f, angle, 0f));
                    Physics.SyncTransforms();
                    Assert.IsTrue(entry.MountNow(bike), entry.Problem);
                    bike.Place(At, Quaternion.identity, speed);
                    Keys(Key.W);
                    string at = FormattableString.Invariant($"{id} {speed:0.0} m/s at {angle:0} deg");
                    for (int i = 0; i < 120 * 4 && !bike.Crashed; i++) yield return null;
                    Keys();
                    for (int i = 0; i < 120 * 14 && entry.State != BikeEntry.Phase.OnFoot; i++) yield return null;
                    Assert.AreEqual(BikeEntry.Phase.OnFoot, entry.State, at);
                    yield return null;
                    Object.Destroy(probe);
                    probe = player.AddComponent<BikeProbe>();
                    probe.entry = entry;
                    probe.bike = bike;
                    float floor = motor.transform.position.y, climbed = 0f;
                    Vector3 to = bike.transform.position - motor.transform.position;
                    string from = FormattableString.Invariant($"{Quaternion.Inverse(Quaternion.Euler(0f, bike.Body.rotation.eulerAngles.y, 0f)) * -to:0.00}");
                    if (leans)
                    {
                        // looks at it all the way: he would slide round it and walk on
                        void Face() { Vector3 d = bike.transform.position - motor.transform.position; motor.cameraYaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg; }
                        Keys(Key.W);
                        for (int i = 0; i < 120 * 5 && Vector3.Distance(motor.transform.position, bike.transform.position) > 1.4f; i++) { Face(); yield return null; }
                        for (int i = 0; i < 120 * 3 / 2; i++) { Face(); yield return null; climbed = Mathf.Max(climbed, motor.transform.position.y - floor); }
                        Keys();
                        yield return null;
                    }
                    if (entry.Nearest(out _) == null)
                    {
                        Vector3 p = Quaternion.Inverse(Quaternion.Euler(0f, bike.Body.rotation.eulerAngles.y, 0f)) * (motor.transform.position - bike.transform.position);
                        Line($"{at}: out of reach at {p:0.00}");
                        if (leans) bad.Add(FormattableString.Invariant($"{at}: F does nothing beside the bike, at {p:0.00}"));
                        to = bike.transform.position - motor.transform.position;
                        motor.cameraYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                        Keys(Key.W);
                        for (int i = 0; i < 120 * 6 && entry.Nearest(out _) == null; i++) yield return null;
                        Keys();
                        yield return null;
                    }
                    yield return Tap(Key.F);
                    for (int i = 0; i < 120 * 14 && entry.State != BikeEntry.Phase.Riding; i++)
                    {
                        yield return null;
                        if (entry.State == BikeEntry.Phase.Walking) climbed = Mathf.Max(climbed, motor.transform.position.y - floor);
                    }
                    Line($"{at}: from {from}, climbed {climbed * 100:0.0} cm, pop {probe.PopM * 100:0.0} cm ({probe.PopAt}), {entry.State} {entry.Problem}");
                    if (climbed > 0.05f) bad.Add(FormattableString.Invariant($"{at}: climbs {climbed * 100:0.0} cm"));
                    if (probe.PopM > 0.05f) bad.Add(FormattableString.Invariant($"{at}: pops {probe.PopM * 100:0.0} cm {probe.PopAt}"));
                    if (entry.State != BikeEntry.Phase.Riding) bad.Add($"{at}: does not get on: {entry.Problem}");
                    else
                    {
                        yield return Seconds(1f);
                        probe.measure = false;
                        yield return Tap(Key.F);
                        for (int i = 0; i < 120 * 6 && entry.State != BikeEntry.Phase.OnFoot; i++) yield return null;
                    }
                    Object.Destroy(bike.gameObject);
                    Object.Destroy(wall);
                    motor.Teleport(At + new Vector3(-1.6f, 0.02f, -0.6f), 0f);
                    yield return null;
                }
            Assert.IsEmpty(bad, string.Join("; ", bad));
        }

        /// <summary>The player on foot with no bike near him: starts, turns and stops, as the routes walk him, in the open or
        /// into and along a wall.</summary>
        [UnityTest]
        public IEnumerator WalksWithoutABike([Values(60, 330)] int rate, [Values(false, true)] bool walled)
        {
            if (walled)
            {
                wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.transform.localScale = new Vector3(4f, 3f, 4f);
            }
            Time.captureFramerate = rate;
            bike = PlayerBike.Spawn(BikeCatalog.Bicycle, At, Quaternion.identity);
            probe.bike = bike;
            Assert.IsTrue(entry.MountNow(bike), entry.Problem); // once on and off: the probe reads the rider's skeleton
            yield return Until(() => entry.Rider.Current == OpenCity.TwoWheel.BikeRider.Phase.Riding, 5f, "on");
            yield return Tap(Key.F);
            yield return Until(() => entry.State == BikeEntry.Phase.OnFoot && entry.Rider.Current == OpenCity.TwoWheel.BikeRider.Phase.OnFoot, 12f, "off");
            Object.Destroy(probe);
            motor.Teleport(At + new Vector3(0f, 0.02f, -60f), 0f);
            yield return Seconds(0.6f);
            probe = player.AddComponent<BikeProbe>();
            probe.entry = entry;
            probe.bike = bike;
            var worst = new List<float>();
            var random = new System.Random(5);
            int walks = rate > 100 ? 15 : 60; // a second at 330 frames is five times the work; the first 15 of the same walks
            for (int walk = 0; walk < walks; walk++)
            {
                probe.Forget();
                if (walled) wall.transform.position = motor.transform.position + Quaternion.Euler(0f, motor.cameraYaw, 0f) * new Vector3((float)random.NextDouble() * 4f - 2f, 1.5f, 3.2f);
                float turn = (walled ? 0.4f : 1f) * (float)(random.NextDouble() * 2.0 - 1.0) * 180f, go = 0.4f + 1.2f * (float)random.NextDouble();
                Keys(Key.W);
                for (float t = 0f; t < go; t += Time.deltaTime)
                {
                    float step = Mathf.Clamp(turn, -240f * Time.deltaTime, 240f * Time.deltaTime);
                    turn -= step;
                    motor.cameraYaw += step;
                    yield return null;
                }
                Keys();
                for (float t = 0f; t < 0.7f; t += Time.deltaTime) yield return null;
                if (probe.PopM > (worst.Count > 0 ? worst[worst.Count - 1] : 0f) + 0.001f) { worst.Add(probe.PopM); Line($"{rate}/s, walk {walk}: {probe.PopM * 100:0.0} cm ({probe.PopAt})"); }
            }
            Assert.LessOrEqual(probe.PopM, 0.04f, probe.PopAt); // into the wall at 60/s 4.4 cm while the gait stopped dead
        }

        /// <summary>No crashed bike stays standing, whatever it hit: fast and slow, square on and at an angle, boxes and the
        /// city's mesh colliders. And the rider lies on the ground, not over it.</summary>
        [UnityTest]
        public IEnumerator ACrashedBikeLiesAndSoDoesItsRider([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(false, true)] bool meshes)
        {
            Time.captureFramerate = 120;
            probe.measure = false;
            if (meshes)
            {
                Object.Destroy(ground.GetComponent<BoxCollider>());
                var plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
                plane.transform.SetParent(ground.transform, false);
                plane.transform.localScale = new Vector3(200f, 1f, 200f);
            }
            var standing = new List<string>();
            float worstHover = 0f, worstSink = 0f;
            string hoverAt = "", sinkAt = "";
            foreach (float speed in id == BikeCatalog.Bicycle ? new[] { 5.2f, 7f } : new[] { 8f, 13.5f, 25.7f, 45f })
                foreach (float angle in new[] { 0f, 4f, 20f, 45f })
                {
                    if (speed * Mathf.Cos(angle * Mathf.Deg2Rad) < 4.7f) continue; // a glancing knock under the crash limit (4 m/s)
                    bike = PlayerBike.Spawn(id, At, Quaternion.identity);
                    wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    wall.transform.localScale = new Vector3(60f, 6f, 2f);
                    wall.transform.SetPositionAndRotation(At + new Vector3(0f, 3f, 6f + speed * 0.3f), Quaternion.Euler(0f, angle, 0f));
                    if (meshes) { Object.DestroyImmediate(wall.GetComponent<BoxCollider>()); wall.AddComponent<MeshCollider>(); }
                    Physics.SyncTransforms();
                    Assert.IsTrue(entry.MountNow(bike), entry.Problem);
                    bike.Place(At, Quaternion.identity, speed);
                    Keys(Key.W);
                    string at = FormattableString.Invariant($"{id} {(meshes ? "mesh" : "box")} {speed:0.0} m/s at {angle:0} deg");
                    for (int i = 0; i < 120 * 4 && !bike.Crashed; i++) yield return null;
                    Assert.IsTrue(bike.Crashed, "no crash: " + at);
                    Keys();
                    var ups = new List<string>();
                    float crashed = Time.time, next = 0f, hung = 0f;
                    bool laid = false;
                    for (int i = 0; i < 120 * 14 && entry.State != BikeEntry.Phase.OnFoot; i++)
                    {
                        yield return null;
                        if (entry.Rider.Current == OpenCity.TwoWheel.BikeRider.Phase.Crashing) hung = Time.time - crashed;
                        if (Time.time - crashed >= next) { ups.Add(bike.Body.transform.up.y.ToString("0.00", CultureInfo.InvariantCulture)); next += 0.5f; }
                        if (laid || entry.Rider.Current != OpenCity.TwoWheel.BikeRider.Phase.Lying || entry.Rider.PhaseTime < 1.2f) continue;
                        laid = true;
                        Line($"{at}: lies {Lies(out float hover, out float sink)}");
                        if (hover > worstHover) { worstHover = hover; hoverAt = at; }
                        if (sink > worstSink) { worstSink = sink; sinkAt = at; }
                    }
                    Assert.AreEqual(BikeEntry.Phase.OnFoot, entry.State, at);
                    yield return Seconds(1f);
                    float up = bike.Body.transform.up.y;
                    Line($"{at}: {bike.CrashCause} at {bike.CrashSpeedMps:0.0} m/s, up.y {string.Join(" ", ups)}, rests {up:0.00}, thrown for {hung:0.00} s");
                    Assert.IsTrue(laid, "never lay down: " + at);
                    Assert.Less(hung, 2.5f, "hung on the bike: " + at);
                    if (up > 0.5f) standing.Add(FormattableString.Invariant($"{at}: up.y {up:0.00}"));
                    Object.Destroy(bike.gameObject);
                    Object.Destroy(wall);
                    motor.Teleport(At + new Vector3(-1.6f, 0.02f, -0.6f), 0f);
                    yield return null;
                }
            Line($"worst: hovers {worstHover * 100:0.0} cm ({hoverAt}), sinks {worstSink * 100:0.0} cm ({sinkAt})");
            Assert.IsEmpty(standing, "bikes left standing");
            Assert.LessOrEqual(worstHover, 0.03f, "the rider hovers: " + hoverAt);
            Assert.LessOrEqual(worstSink, 0.05f, "the rider sinks in: " + sinkAt);
        }

        /// <summary>A 0.3 s frame at the wall throws the rider the way a short one does: not up into the air off his own bike, and not
        /// through the wall.</summary>
        [UnityTest]
        public IEnumerator AHitchAtTheWallThrowsNobodyHigher([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id)
        {
            probe.measure = false;
            foreach (float speed in id == BikeCatalog.Bicycle ? new[] { 4.5f, 7.5f } : new[] { 17f, 28f, 48f })
            {
                float plain = 0f;
                foreach (float hitch in new[] { 0f, 0.15f, 0.3f })
                {
                    Time.captureFramerate = 60;
                    bike = PlayerBike.Spawn(id, At, Quaternion.identity);
                    wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    wall.transform.localScale = new Vector3(60f, 12f, 0.4f);
                    wall.transform.position = At + new Vector3(0f, 6f, 8f + speed * 0.4f);
                    Physics.SyncTransforms();
                    Assert.IsTrue(entry.MountNow(bike), entry.Problem);
                    bike.Place(At, Quaternion.identity, speed);
                    Keys(Key.W);
                    bool hitched = hitch <= 0f;
                    float high = 0f, past = 0f, crashed = -1f;
                    for (int i = 0; i < 60 * 18 && entry.State != BikeEntry.Phase.OnFoot; i++)
                    {
                        bool now = !hitched && wall.transform.position.z - bike.transform.position.z < speed * 0.15f + 1f;
                        if (now) { hitched = true; Time.captureDeltaTime = hitch; }
                        yield return null;
                        if (now) Time.captureFramerate = 60;
                        if (bike.Crashed && crashed < 0f) { crashed = Time.time; Keys(); }
                        if (crashed < 0f) continue;
                        Vector3 hips = entry.Rider.Skeleton.Hips.position;
                        high = Mathf.Max(high, hips.y);
                        past = Mathf.Max(past, hips.z - wall.transform.position.z);
                    }
                    Assert.IsTrue(bike.Crashed && hitched, "no crash");
                    Line($"{id} {speed:0.0} m/s, a frame of {hitch * 1000:0} ms: hips up to {high:0.00} m, up after {Time.time - crashed:0.0} s, bike up.y {bike.Body.transform.up.y:0.00}");
                    Assert.AreEqual(BikeEntry.Phase.OnFoot, entry.State);
                    Assert.LessOrEqual(past, 0f, "through the wall");
                    if (hitch <= 0f) plain = high;
                    else Assert.LessOrEqual(high, plain + 0.5f, FormattableString.Invariant($"launched: {hitch * 1000:0} ms at {speed:0} m/s"));
                    Object.Destroy(bike.gameObject);
                    Object.Destroy(wall);
                    motor.Teleport(At + new Vector3(-1.6f, 0.02f, -0.6f), 0f);
                    yield return null;
                }
            }
        }

        /// <summary>The lying rider's skin against the ground: the lowest vertex round the hips, the chest and the head (each
        /// should touch) and the lowest of all.</summary>
        string Lies(out float hover, out float sink)
        {
            var s = entry.Rider.Skeleton;
            var parts = new (string name, Vector3 at, float within)[] { ("hips", s.Hips.position, 0.2f), ("chest", s.UpperChest.position, 0.2f), ("head", s.Head.position + s.Head.up * 0.08f, 0.17f),
                ("heel L", s.LegL.C.position, 0.14f), ("heel R", s.LegR.C.position, 0.14f), ("elbow L", s.ArmL.B.position, 0.1f), ("elbow R", s.ArmR.B.position, 0.1f), ("hand L", s.ArmL.C.position, 0.12f), ("hand R", s.ArmR.C.position, 0.12f) };
            var low = new float[parts.Length];
            for (int i = 0; i < low.Length; i++) low[i] = float.PositiveInfinity;
            float lowest = float.PositiveInfinity, floor = 0f;
            var mesh = new Mesh();
            foreach (var skin in player.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                skin.BakeMesh(mesh, true);
                foreach (var v in mesh.vertices)
                {
                    Vector3 p = skin.transform.TransformPoint(v);
                    lowest = Mathf.Min(lowest, p.y - floor);
                    for (int i = 0; i < parts.Length; i++) if ((p - parts[i].at).sqrMagnitude < parts[i].within * parts[i].within) low[i] = Mathf.Min(low[i], p.y - floor);
                }
            }
            Object.Destroy(mesh);
            hover = Mathf.Max(low[0], low[1], low[2]);
            sink = -lowest;
            string text = FormattableString.Invariant($"lowest {lowest * 100:0.0} cm");
            for (int i = 0; i < parts.Length; i++) text += FormattableString.Invariant($", {parts[i].name} {low[i] * 100:0.0} (bone {parts[i].at.y * 100:0.0})");
            return text;
        }

        /// <summary>Off the sidewalk (down) or onto it (up) at an angle to the kerb, as out of a parking place: no box scrapes the
        /// bike to a stand along the edge.</summary>
        [UnityTest]
        public IEnumerator CrossesAKerbAtAnAngle([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(10f, 25f)] float degrees, [Values(true, false)] bool down)
        {
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Sidewalk";
            wall.transform.localScale = new Vector3(12f, 0.16f, 80f);
            wall.transform.position = At + new Vector3(down ? 6f : -6f, 0.08f, 30f); // its edge along x = 0
            Physics.SyncTransforms();
            Vector3 from = At + new Vector3(down ? 0.6f : 1.2f, down ? 0.16f : 0f, 0f);
            bike = PlayerBike.Spawn(id, from, Quaternion.Euler(0f, -degrees, 0f));
            probe.bike = bike;
            Assert.IsTrue(entry.MountNow(bike), entry.Problem);
            bike.Measure = true;
            yield return Seconds(0.3f);
            float slowest = float.PositiveInfinity, end = -1f;
            for (int i = 0; i < 60 * 12 && !bike.Crashed; i++)
            {
                float now = (float)bike.Output.SignedSpeedMps, across = bike.transform.position.x - At.x;
                Pad(0f, now < 4f ? 1f : 0f);
                if (i > 90) slowest = Mathf.Min(slowest, now);
                if (across < -1.5f) { end = i / 60f; break; }
                yield return null;
            }
            Line($"{id} {(down ? "down" : "up")} at {degrees} deg: over after {end:0.0} s, slowest {slowest:0.0} m/s, at {bike.transform.position - At}, yaw {bike.transform.eulerAngles.y:0}, contact {bike.WorstContactM * 100:0.0} cm ({bike.WorstContactWith})");
            Assert.IsFalse(bike.Crashed, bike.CrashCause.ToString());
            Assert.Greater(end, 0f, "it never got over the kerb");
            Assert.LessOrEqual(bike.WorstContactM, 0.02f, "into " + bike.WorstContactWith);
            CheckRider(kerbs: true);
        }

        /// <summary>A 16 cm kerb up and down again, as onto and off a sidewalk: the wheels roll over it, no box touches it.</summary>
        [UnityTest]
        public IEnumerator RidesUpAndDownAKerb([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(2.5f, 7f)] float speed)
        {
            bike = PlayerBike.Spawn(id, At, Quaternion.identity);
            probe.bike = bike;
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Sidewalk";
            wall.transform.localScale = new Vector3(12f, 0.16f, 12f);
            wall.transform.position = At + new Vector3(0f, 0.08f, 36f);
            Assert.IsTrue(entry.MountNow(bike), entry.Problem);
            bike.Measure = true;
            yield return Seconds(0.3f);
            float top = 0f, highest = 0f, slowest = float.PositiveInfinity, arrived = 0f, rise = 0f, last = 0f;
            for (int i = 0; i < 60 * 40 && !bike.Crashed && bike.transform.position.z < At.z + 50f; i++)
            {
                float now = (float)bike.Output.SignedSpeedMps, z = bike.transform.position.z - At.z;
                Pad(0f, now < speed ? 1f : 0f);
                if (z <= 28f) arrived = now;
                if (z > 29f && z < 43f) { slowest = Mathf.Min(slowest, now); top = Mathf.Max(top, now); highest = Mathf.Max(highest, bike.transform.position.y); }
                rise = Mathf.Max(rise, Mathf.Abs(bike.transform.position.y - last));
                last = bike.transform.position.y;
                yield return null;
            }
            Line($"{id} at {arrived:0.0} m/s: {slowest:0.0}..{top:0.0} m/s on the kerbs, origin up to {highest * 100:0.0} cm, at most {rise * 100:0.0} cm a frame, contact {bike.WorstContactM * 100:0.0} cm ({bike.WorstContactWith}), tyre in {bike.WorstTyreM * 100:0.0} cm");
            Assert.IsFalse(bike.Crashed, bike.CrashCause.ToString());
            Assert.Greater(bike.transform.position.z, At.z + 49f, "stuck at the kerb");
            Assert.Greater(slowest, arrived * 0.8f, "the kerb stops the bike");
            Assert.LessOrEqual(bike.WorstContactM, 0.02f, "into " + bike.WorstContactWith);
            Assert.Less(highest, 0.45f, "the kerb is a ramp");
            Pad(0f, 0f);
            CheckRider(kerbs: true);
        }

        /// <summary>A jump counts once and at its own size, whatever the lengths of the frames round it.</summary>
        [Test]
        public void AJumpCountsAtItsOwnSize([Values(0.004f, 0.016f, 0.1f)] float before, [Values(0.004f, 0.016f)] float at, [Values(0.004f, 0.031f, 0.23f)] float after)
        {
            Vector3 walk = new Vector3(0f, 0f, 2f);
            foreach (float jump in new[] { 0.04f, 0.1f, 0.3f })
            {
                Vector3 jumped = walk + Vector3.up * (jump / at);
                float first = BikeProbe.Pop(jumped, walk, walk, at), next = BikeProbe.Pop(walk, jumped, walk, after);
                Assert.AreEqual(0f, BikeProbe.Pop(walk, walk, walk, before));
                Assert.AreEqual(jump, first, 60f * at * at + 1e-4f);
                Assert.AreEqual(0f, next, 1e-4f);
            }
        }

        /// <summary>A hitch longer than the clock's catch-up cap (0.25 s): the bike loses the rest of it, the rider stays on.</summary>
        [UnityTest]
        public IEnumerator AHitchAtSpeedKeepsTheRiderOn()
        {
            bike = PlayerBike.Spawn(BikeCatalog.Motorcycle, At, Quaternion.identity);
            probe.bike = bike;
            Assert.IsTrue(entry.MountNow(bike), entry.Problem);
            Keys(Key.W);
            yield return Seconds(7f);
            float speed = bike.Output.SpeedMps > 0 ? (float)bike.Output.SpeedMps : 0f;
            Assert.Greater(speed, 30f);
            long ticks = bike.Ticks;
            Time.captureFramerate = 3;
            yield return null;
            Time.captureFramerate = 60;
            yield return null;
            Line($"at {speed:0.0} m/s: {bike.Ticks - ticks} ticks over the hitch, pop {probe.PopM * 100:0.0} cm ({probe.PopAt})");
            yield return Seconds(0.5f);
            Assert.IsFalse(bike.Crashed);
            Keys();
            CheckRider();
        }

        /// <summary>The floating origin moves the world under a riding bike: no pop, no push, and the ride goes on.</summary>
        [UnityTest]
        public IEnumerator TheOriginShiftsUnderARide()
        {
            var origin = new GameObject("Origin").AddComponent<FloatingOrigin>();
            try
            {
                bike = PlayerBike.Spawn(BikeCatalog.Motorcycle, At, Quaternion.identity);
                probe.bike = bike;
                Assert.IsTrue(entry.MountNow(bike), entry.Problem);
                Keys(Key.W);
                yield return Seconds(3f);
                double speed = bike.Output.SpeedMps;
                Vector3 before = bike.transform.position;
                Assert.IsTrue(origin.Check(new Vector3(0f, 0f, 600f)));
                Assert.AreEqual(before.z - 768f, bike.transform.position.z, 0.01f);
                yield return null;
                Assert.AreEqual(speed, bike.Output.SpeedMps, 0.5);
                yield return Seconds(1f);
                Assert.IsFalse(bike.Crashed);
                Keys();
                CheckRider();
            }
            finally { Object.Destroy(origin.gameObject); }
        }

        /// <summary>Getting on, the camera swings round: the player stays in the picture all the way.</summary>
        [UnityTest]
        public IEnumerator TheCameraKeepsThePlayerInViewGettingOn()
        {
            bike = PlayerBike.Spawn(BikeCatalog.Motorcycle, At, Quaternion.identity);
            probe.bike = bike;
            motor.cameraYaw = 170f; // looking back along the bike
            yield return Seconds(0.5f);
            yield return Tap(Key.F);
            yield return Until(() => entry.State == BikeEntry.Phase.Mounting, 12f, $"reach the bike ({entry.State}, {entry.Problem})");
            var cam = cameraObject.GetComponent<Camera>();
            Vector3 last = cam.transform.position;
            float widest = 0f, step = 0f, nearest = float.PositiveInfinity;
            for (int i = 0; i < 90; i++)
            {
                yield return null;
                Vector3 to = player.transform.position + Vector3.up * 1.1f - cam.transform.position;
                widest = Mathf.Max(widest, Vector3.Angle(cam.transform.forward, to));
                nearest = Mathf.Min(nearest, to.magnitude);
                step = Mathf.Max(step, (cam.transform.position - last).magnitude);
                last = cam.transform.position;
            }
            Line($"player at most {widest:0} deg off the view axis, {nearest:0.0} m at the nearest, camera at most {step * 100:0} cm a frame");
            Assert.Less(widest, 27f, "out of the picture");
            Assert.Greater(nearest, 1.2f);
            Assert.Less(step, 0.4f);
        }

        [UnityTest]
        public IEnumerator NearestVehicleWinsThePress()
        {
            object car = new object(), other = new object();
            EntryClaims.Offer(car, 2f);
            EntryClaims.Offer(other, 1.2f);
            yield return null;
            Assert.IsTrue(EntryClaims.Wins(other));
            Assert.IsFalse(EntryClaims.Wins(car));
            Assert.IsTrue(EntryClaims.Engage(other));
            Assert.IsFalse(EntryClaims.Engage(car));
            EntryClaims.Release(other);
            yield return null;
            yield return null;
            Assert.IsFalse(EntryClaims.Wins(other), "an old offer still counts");

            // a nearer car keeps F from the bike; a farther one does not
            bike = PlayerBike.Spawn(BikeCatalog.Bicycle, At, Quaternion.identity);
            for (int i = 0; i < 4; i++) { EntryClaims.Offer(car, 0.05f); if (i == 2) entry.Press(); yield return null; }
            Assert.AreEqual(BikeEntry.Phase.OnFoot, entry.State);
            for (int i = 0; i < 4; i++) { EntryClaims.Offer(car, 5f); if (i == 2) entry.Press(); yield return null; }
            Assert.AreEqual(BikeEntry.Phase.Walking, entry.State);
        }

        /// <summary>
        /// The owner heard a motor and car sounds on the bicycle (2026-12-15). Ridden past a parked car: the only sources that sound are
        /// the bicycle's chain, freewheel, tyre and brake loops; the parked car's engine never plays. Every source is muted (silent run).
        /// </summary>
        [UnityTest]
        public IEnumerator BicycleSoundsLikeABicycle()
        {
            bike = PlayerBike.Spawn(BikeCatalog.Bicycle, At, Quaternion.identity);
            probe.bike = bike;
            var car = OpenCity.Vehicles.PlayerCar.Spawn("mote_hatch", At + new Vector3(-4.5f, 0.1f, 8f), Quaternion.identity);
            OpenCity.MissionCars.CarVehicleLeg.Park(car);
            var allowed = new HashSet<string> { "cy_chain", "cy_freewheel", "tyre_roll", "brake_rub", "crash_impact" };
            var heard = new HashSet<string>();
            var wrong = new List<string>();
            bool engine = false;
            void Listen()
            {
                foreach (var source in Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
                {
                    source.mute = true;
                    if (!source.isPlaying || source.volume <= 0.001f || source.clip == null) continue;
                    heard.Add(source.clip.name);
                    if (!allowed.Contains(source.clip.name)) wrong.Add($"{source.clip.name} on {source.gameObject.name} at {source.volume:0.00}");
                }
                engine |= car.EngineAudible;
            }
            Listen();
            try
            {
                for (int i = 0; i < 18; i++) { Listen(); yield return null; }
                yield return Tap(Key.F);
                for (int i = 0; i < 12 * 60 && entry.State != BikeEntry.Phase.Riding; i++) { Listen(); yield return null; }
                Assert.AreEqual(BikeEntry.Phase.Riding, entry.State, $"get on ({entry.Problem})");
                Keys(Key.W);
                for (int i = 0; i < 4 * 60; i++) { Listen(); yield return null; }
                Keys();
                for (int i = 0; i < 60; i++) { Listen(); yield return null; }
                Keys(Key.S);
                for (int i = 0; i < 2 * 60; i++) { Listen(); yield return null; }
                Keys();
            }
            finally { if (car != null) Object.Destroy(car.gameObject); }
            Line($"heard {string.Join(", ", heard)}; parked engine {(engine ? "played" : "silent")}");
            Assert.IsEmpty(wrong, "a bicycle sounded like something else: " + string.Join("; ", wrong));
            Assert.IsFalse(engine, "the parked car's engine played");
            Assert.IsTrue(heard.Contains("cy_chain") && heard.Contains("tyre_roll"), "the ride made no chain or tyre sound: " + string.Join(", ", heard));
        }
    }
}
