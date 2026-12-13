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
            CheckRider();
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
            CheckRider();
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
    }
}
