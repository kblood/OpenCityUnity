using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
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

        void CheckRider()
        {
            Line($"hand {probe.HandM * 100:0.00} cm, foot {probe.FootM * 100:0.00} cm, planted {probe.PlantedM * 100:0.00} cm, pop {probe.PopM * 100:0.00} cm ({probe.PopAt}), {probe.RidingFrames} frames");
            Assert.Greater(probe.RidingFrames, 60);
            Assert.AreEqual(0, probe.BadNumbers, "NaN");
            Assert.LessOrEqual(probe.HandM, 0.02f, "hand off the grip");
            Assert.LessOrEqual(probe.FootM, 0.02f, "foot off the pedal");
            Assert.LessOrEqual(probe.PopM, 0.05f, "pop " + probe.PopAt);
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
        public IEnumerator WallThrowsTheRiderWhoRidesAgain([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id)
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
            for (int i = 0; i < 60 * 12 && !bike.Crashed; i++) yield return null;
            Assert.IsTrue(bike.Crashed, FormattableString.Invariant($"no crash: {bike.Output.SignedSpeedMps:0.00} m/s at {bike.transform.position}, throttle {bike.Intent.Throttle}, {bike.DistanceM:0.0} m ridden, wall at {wall.transform.position}, {bike.ContactsSeen} contacts ({bike.WorstContactWith})"));
            Keys();
            Line($"{id}: {bike.CrashCause} at {bike.CrashSpeedMps:0.0} m/s");
            yield return Until(() => entry.State == BikeEntry.Phase.OnFoot, 14f, $"get up ({entry.State})");
            Assert.IsTrue(bike.Fallen && motor.enabled);
            Assert.Less(motor.transform.position.z, wall.transform.position.z, "through the wall");
            Assert.LessOrEqual(bike.WorstContactM, 0.02f, "into " + bike.WorstContactWith);
            yield return Seconds(0.5f);
            Assert.IsTrue(motor.Grounded);
            // back to it (the walk with keys is the smoke routes'); F lifts it and gets on
            motor.Teleport(bike.transform.position + new Vector3(-1.5f, 0.05f, -0.5f), 0f);
            probe.Forget();
            yield return Seconds(0.4f);
            yield return Tap(Key.F);
            yield return Until(() => entry.State == BikeEntry.Phase.Riding, 12f, $"get on again ({entry.State}, {entry.Problem})");
            yield return Seconds(1f);
            CheckRider();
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
    }
}
