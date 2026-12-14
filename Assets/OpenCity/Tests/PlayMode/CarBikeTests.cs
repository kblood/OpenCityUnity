using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using OpenCity.City;
using OpenCity.Player;
using OpenCity.Tiers;
using OpenCity.TwoWheel.Ride;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Cars and bikes together, as the player meets them: the production player with both entry systems on it, a car and a bike side
    /// by side, the F key through the Input System. One press goes to one vehicle, the nearest; F to get out takes nothing else;
    /// a refused or broken-off entry leaves the other vehicle free; the camera eases through every hand-over; and everything in the
    /// scene is stepped exactly once a tick (<see cref="VehicleClock"/>), whoever runs it.
    /// </summary>
    public class CarBikeTests
    {
        GameObject ground, player, cameraObject;
        PlayerMotor motor;
        CarEntry cars;
        BikeEntry bikes;
        PlayerCar car;
        PlayerBike bike;
        Watch watch;
        Keyboard keyboard;
        readonly List<Object> extra = new List<Object>();
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        /// <summary>What every frame shows after all the rigs: how often physics really stepped (by the speed a falling body gained), both
        /// entries at once, and how far the camera moved and turned.</summary>
        [DefaultExecutionOrder(5000)]
        sealed class Watch : MonoBehaviour
        {
            public CarEntry cars;
            public BikeEntry bikes;
            public Transform view;
            public Rigidbody scale;
            public long Real, Clock, Cars, Frames;
            public int BothAtOnce, WrongFrames;
            public string Wrong = "", CameraAt = "";
            public float TurnDegPerS, MoveMps, HipPopM, WalkPopM;
            public string HipPopAt = "";
            public Transform hips;
            Vector3 lastHips, hipSpeed, hipSpeedBefore;
            int hipFrames;
            public readonly List<PlayerCar> Counted = new List<PlayerCar>();
            readonly Dictionary<PlayerCar, long> ticks = new Dictionary<PlayerCar, long>();
            long steps;
            Vector3 lastAt, lastPlayer;
            Quaternion lastLook;
            bool first = true;

            void OnEnable() => VehicleClock.Stepping += Push;
            void OnDisable() => VehicleClock.Stepping -= Push;
            void Push() => pushed++;
            int pushed;

            void LateUpdate()
            {
                Frames++;
                // gravity alone: 9.81 / 120 m/s for every step physics makes, whoever asks for it
                long real = Mathf.RoundToInt(-scale.linearVelocity.y / (-Physics.gravity.y * (float)VehicleClock.Step));
                scale.linearVelocity = Vector3.zero;
                long clock = VehicleClock.Steps - steps;
                steps = VehicleClock.Steps;
                if (!first)
                {
                    Real += real;
                    Clock += clock;
                    if (real != clock || pushed != clock) Bad($"physics stepped {real} times, the clock {clock}, announced {pushed}");
                    foreach (var c in Counted)
                    {
                        if (c == null || c.Rig == null) continue;
                        long now = c.Rig.Ticks;
                        if (ticks.TryGetValue(c, out long was) && now - was != clock) Bad($"{c.Data.Id} made {now - was} ticks in {clock} steps");
                        ticks[c] = now;
                        Cars++;
                    }
                }
                pushed = 0;
                if (hips != null)
                {
                    // the rider's own measure (BikeProbe): how far from where the motion before it led
                    Vector3 v = (hips.position - lastHips) / Time.deltaTime;
                    float pop = hipFrames >= 3 ? BikeProbe.Pop(v, hipSpeed, hipSpeedBefore, Time.deltaTime) : 0f;
                    // FootIK lowers the hips at once for a planted foot out of reach: the walk's own, not the hand-over's
                    if (cars.State == CarEntry.Phase.Approach) WalkPopM = Mathf.Max(WalkPopM, pop);
                    else if (pop > HipPopM) { HipPopM = pop; HipPopAt = FormattableString.Invariant($"{cars.State} {cars.ClipTake} at {cars.ClipT:0.000}, {v} after {hipSpeed} m/s"); }
                    hipSpeedBefore = hipSpeed;
                    hipSpeed = v;
                    lastHips = hips.position;
                    hipFrames++;
                }
                if (cars.State != CarEntry.Phase.OnFoot && bikes.State != BikeEntry.Phase.OnFoot) BothAtOnce++;
                if (!first)
                {
                    float dt = Time.deltaTime, turn = Quaternion.Angle(lastLook, view.rotation) / dt;
                    float move = ((view.position - lastAt).magnitude - (transform.position - lastPlayer).magnitude) / dt; // beyond what he moves himself
                    if (turn > TurnDegPerS || move > MoveMps) CameraAt = FormattableString.Invariant($"{turn:0} deg/s, {move:0.0} m/s at {Time.time:0.00} s ({cars.State}, {bikes.State})");
                    TurnDegPerS = Mathf.Max(TurnDegPerS, turn);
                    MoveMps = Mathf.Max(MoveMps, move);
                }
                lastAt = view.position;
                lastLook = view.rotation;
                lastPlayer = transform.position;
                first = false;
            }

            void Bad(string what)
            {
                if (WrongFrames++ == 0) Wrong = $"frame {Frames}: {what} ({cars.State}, {bikes.State})";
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
            cameraObject.AddComponent<AudioListener>();
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(0f, 0.02f, -20f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            cameraObject.AddComponent<PlayerCamera>().target = motor;
            bikes = BikeCity.AddEntry(motor, cameraObject.GetComponent<Camera>());
            cars = player.AddComponent<CarEntry>();
            car = Car("mote_hatch", Vector3.zero);
            yield return Seconds(1.2f);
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
            Object.Destroy(player);
            foreach (var o in extra)
            {
                if (o == null) continue;
                if (o is PlayerCar c)
                {
                    CarEntry.Unregister(c);
                    if (c.Model != null) Object.Destroy(c.Model.gameObject);
                    Object.Destroy(c.gameObject);
                }
                else Object.Destroy(o);
            }
            extra.Clear();
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            yield return null;
            yield return null;
            Assert.IsNull(VehicleClock.Owner);
            Assert.IsNull(EntryClaims.Engaged);
            Assert.AreNotEqual(SimulationMode.Script, Physics.simulationMode, "the clock was not given back");
        }

        // ------------------------------------------------------------------------------------------------- helpers

        static void Line(FormattableString s) => TestContext.WriteLine(s.ToString(CultureInfo.InvariantCulture));

        PlayerCar Car(string id, Vector3 at)
        {
            var c = PlayerCar.Spawn(id, at + Vector3.up * 0.1f, Quaternion.identity);
            c.AcceptInput = false;
            c.Parked = true;
            c.Running = false;
            CarEntry.Register(c);
            extra.Add(c);
            return c;
        }

        PlayerBike Bike(string id, Vector3 at)
        {
            var b = PlayerBike.Spawn(id, at, Quaternion.identity);
            extra.Add(b.gameObject);
            return b;
        }

        GameObject Box(Vector3 at, Vector3 size)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.position = at;
            box.transform.localScale = size;
            extra.Add(box);
            Physics.SyncTransforms();
            return box;
        }

        Vector3 Door(string seat = CarEntry.Driver)
        {
            Vector3 p = car.Model.TransformPoint(CarFrame.Point(CarEntryData.Car(car.Data.Id).Seat(seat).entry));
            return new Vector3(p.x, 0.02f, p.z);
        }

        /// <summary>Which way is out from the car at its driver's door (1 or -1 along x).</summary>
        float Out => Mathf.Sign(Door().x - car.Model.position.x);

        /// <summary>The bike <paramref name="gap"/> m out from the driver's door, its own getting-on side towards the car when the
        /// car is on its left.</summary>
        void BikeBeside(string id, float gap) => bike = Bike(id, Door() + new Vector3(Out * gap, -0.02f, 0f));

        IEnumerator Stand(Vector3 at)
        {
            motor.Teleport(new Vector3(at.x, 0.02f, at.z), 0f);
            yield return Seconds(0.4f);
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

        string Where => FormattableString.Invariant($"car {cars.State} ({cars.Message}), bike {bikes.State} ({bikes.Problem}), player {motor.transform.position}, claim {EntryClaims.Engaged}");

        IEnumerator IntoTheCar()
        {
            yield return Tap(Key.F);
            Assert.AreEqual(CarEntry.Phase.Approach, cars.State, Where);
            yield return Until(() => cars.State == CarEntry.Phase.Seated, 14f, () => "into the car: " + Where);
            Assert.AreSame(cars, EntryClaims.Engaged);
        }

        IEnumerator OntoTheBike()
        {
            yield return Tap(Key.F);
            Assert.AreNotEqual(BikeEntry.Phase.OnFoot, bikes.State, Where);
            yield return Until(() => bikes.State == BikeEntry.Phase.Riding, 14f, () => "onto the bike: " + Where);
            Assert.AreSame(bikes, EntryClaims.Engaged);
            Assert.AreSame(bike, VehicleClock.Owner);
        }

        IEnumerator OnFoot(float seconds = 8f) =>
            Until(() => cars.State == CarEntry.Phase.OnFoot && bikes.State == BikeEntry.Phase.OnFoot, seconds, () => "on foot: " + Where);

        /// <summary>Walks to <paramref name="to"/> with the movement keys, as the camera stands.</summary>
        IEnumerator WalkTo(Func<Vector3> to, float within, float seconds)
        {
            for (int i = Mathf.CeilToInt(seconds * 60f); i > 0; i--)
            {
                Vector3 d = to() - motor.transform.position;
                d.y = 0f;
                if (d.magnitude < within) break;
                Vector3 l = Quaternion.Euler(0f, -motor.cameraYaw, 0f) * d.normalized;
                var keys = new List<Key>();
                if (Mathf.Abs(l.z) > 0.38f) keys.Add(l.z > 0f ? Key.W : Key.S);
                if (Mathf.Abs(l.x) > 0.38f) keys.Add(l.x > 0f ? Key.D : Key.A);
                Keys(keys.ToArray());
                yield return null;
            }
            Keys();
            Vector3 left = to() - motor.transform.position;
            left.y = 0f;
            Assert.Less(left.magnitude, within + 0.3f, "walk: " + Where);
            yield return Seconds(0.5f);
        }

        IEnumerator Watching()
        {
            var ball = new GameObject("Scale") { layer = 2 };
            ball.transform.position = new Vector3(0f, 500f, 0f);
            var body = ball.AddComponent<Rigidbody>();
            body.linearDamping = 0f;
            body.sleepThreshold = 0f;
            extra.Add(ball);
            watch = player.AddComponent<Watch>();
            watch.cars = cars;
            watch.bikes = bikes;
            watch.view = cameraObject.transform;
            watch.scale = body;
            watch.Counted.Add(car);
            yield return null;
            yield return null;
        }

        void CheckClock()
        {
            Line($"{watch.Frames} frames: physics stepped {watch.Real} times, the clock {watch.Clock}, {watch.WrongFrames} frames wrong {watch.Wrong}");
            Assert.AreEqual(0, watch.WrongFrames, watch.Wrong);
            Assert.AreEqual(watch.Clock, watch.Real);
            Assert.AreEqual(2.0 * (watch.Frames - 1), watch.Clock, 4.0, "120 steps a second");
        }

        void CheckCamera()
        {
            Line($"camera: {watch.TurnDegPerS:0} deg/s, {watch.MoveMps:0.0} m/s at most ({watch.CameraAt})");
            Assert.LessOrEqual(watch.TurnDegPerS, CarEntryRoute.CameraDegPerSLimit, watch.CameraAt);
            Assert.LessOrEqual(watch.MoveMps, CarEntryRoute.CameraMpsLimit, watch.CameraAt);
        }

        // ------------------------------------------------------------------------------------------------- one press, one vehicle

        /// <summary>Between the two, nearer to one: F takes that one and the other system never stirs, in or out.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator TheNearestTakesTheKey([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id, [Values(true, false)] bool nearTheCar)
        {
            BikeBeside(id, 1.9f);
            yield return Stand(nearTheCar ? Door() + new Vector3(Out * 0.2f, 0f, -0.3f) : Door() + new Vector3(Out * 1.2f, 0f, -0.3f));
            yield return Watching();
            Assert.IsTrue(cars.Candidate(out _, out _, out _, out float toCar), "the car is out of reach");
            Assert.AreSame(bike, bikes.Nearest(out float toBike), "the bike is out of reach");
            Line($"{id}: door {toCar:0.00} m, bike {toBike:0.00} m");
            Assert.AreEqual(nearTheCar, toCar < toBike, "the test stands at the wrong one");
            Assert.AreEqual(nearTheCar, cars.Prompt != null, "the car's prompt shows for the vehicle that would take the key");
            if (nearTheCar) yield return IntoTheCar(); else yield return OntoTheBike();
            yield return Seconds(1f);
            Assert.AreEqual(nearTheCar ? BikeEntry.Phase.OnFoot : (object)CarEntry.Phase.OnFoot, nearTheCar ? bikes.State : (object)cars.State);

            // out again: the key held from the press to long after standing is still that one press
            Keys(Key.F);
            yield return Seconds(0.2f);
            Assert.AreEqual(nearTheCar ? CarEntry.Phase.Exiting : (object)BikeEntry.Phase.Dismounting, nearTheCar ? cars.State : (object)bikes.State, Where);
            yield return OnFoot();
            yield return Seconds(1.5f);
            Assert.AreEqual(CarEntry.Phase.OnFoot, cars.State, "F to get out got into the car");
            Assert.AreEqual(BikeEntry.Phase.OnFoot, bikes.State, "F to get out got onto the bike");
            Keys();
            yield return Seconds(0.2f);
            Assert.AreEqual(0, watch.BothAtOnce, "both had the player");
            Assert.IsNull(EntryClaims.Engaged);
            CheckClock();
            CheckCamera();
        }

        /// <summary>F hammered through a whole getting-out never reaches the other vehicle while the player is still in this one.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator HammeringTheKeyNeverTakesBoth([Values(true, false)] bool startInTheCar)
        {
            BikeBeside(BikeCatalog.Motorcycle, 1.9f);
            yield return Stand(startInTheCar ? Door() + new Vector3(Out * 0.2f, 0f, -0.3f) : Door() + new Vector3(Out * 1.2f, 0f, -0.3f));
            motor.cameraYaw = 140f; // seen from in front: every hand-over has far to swing
            yield return Seconds(0.2f);
            yield return Watching();
            if (startInTheCar) yield return IntoTheCar(); else yield return OntoTheBike();
            yield return Seconds(0.5f);
            int entries = 0;
            bool wasFoot = false;
            for (int i = 0; i < 60 * 25; i++)
            {
                Keys(i % 6 < 3 ? new[] { Key.F } : Array.Empty<Key>());
                yield return null;
                bool foot = cars.State == CarEntry.Phase.OnFoot && bikes.State == BikeEntry.Phase.OnFoot;
                if (wasFoot && !foot) entries++;
                wasFoot = foot;
                if (cars.State != CarEntry.Phase.OnFoot) Assert.AreSame(cars, EntryClaims.Engaged);
                if (bikes.State != BikeEntry.Phase.OnFoot) Assert.AreSame(bikes, EntryClaims.Engaged);
            }
            Keys();
            Line($"{entries} new entries in 25 s of hammering, {watch.BothAtOnce} frames with both");
            Assert.AreEqual(0, watch.BothAtOnce, "both had the player");
            Assert.Greater(entries, 1);
            CheckClock();
            CheckCamera();
        }

        // ------------------------------------------------------------------------------------------------- refusals

        [UnityTest, Timeout(600000)]
        public IEnumerator ARefusedExitTakesNothingElse()
        {
            BikeBeside(BikeCatalog.Bicycle, 2.1f);
            yield return Stand(Door() + new Vector3(Out * 0.2f, 0f, -0.3f));
            yield return IntoTheCar();
            // both doors blocked
            var one = Box(Door() + new Vector3(Out * 0.2f, 1f, 0f), new Vector3(0.3f, 2f, 3f));
            var other = Box(Door(CarEntry.Passenger) + new Vector3(-Out * 0.2f, 1f, 0f), new Vector3(0.3f, 2f, 3f));
            yield return Seconds(0.3f);
            yield return Tap(Key.F);
            yield return Seconds(1f);
            Assert.AreEqual(CarEntry.Phase.Seated, cars.State, Where);
            Assert.AreEqual(CarEntry.BlockedMessage, cars.Message);
            Assert.AreSame(cars, EntryClaims.Engaged);
            Assert.AreEqual(BikeEntry.Phase.OnFoot, bikes.State);
            Object.Destroy(one);
            Object.Destroy(other);
            yield return null;
            // rolling
            Keys(Key.W);
            yield return Until(() => car.Rig.SignedSpeed > 2.0, 6f, () => "drives off: " + Where);
            Keys(Key.W, Key.F);
            yield return null;
            yield return null;
            Keys(Key.W);
            yield return Seconds(0.3f);
            Assert.AreEqual(CarEntry.Phase.Seated, cars.State, Where);
            Assert.AreEqual(CarEntry.StopMessage, cars.Message);
            Assert.AreEqual(BikeEntry.Phase.OnFoot, bikes.State);
            Keys(Key.Space);
            yield return Until(() => CarEntry.Stopped(car), 8f, () => "stops: " + Where);
            yield return Seconds(0.3f);
            Keys();
            yield return Tap(Key.F);
            yield return OnFoot();
            Assert.IsNull(EntryClaims.Engaged);
        }

        /// <summary>The walk to the door broken off, by the game or by something in the way, gives the key back: the bike can be taken.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator ABrokenOffWalkFreesTheBike([Values(true, false)] bool byTheGame)
        {
            BikeBeside(BikeCatalog.Bicycle, 2.4f);
            yield return Watching();
            yield return Stand(Door() + new Vector3(Out * 0.6f, 0f, -2.2f));
            Assert.IsNotNull(cars.Prompt, Where);
            // too high for the stairs, too low to hide the door
            if (!byTheGame) Box(Door() + new Vector3(Out * 0.3f, 0.3f, -1.6f), new Vector3(2.6f, 0.6f, 0.2f));
            yield return Tap(Key.F);
            Assert.AreEqual(CarEntry.Phase.Approach, cars.State, Where);
            yield return Seconds(0.3f);
            if (byTheGame) cars.Cancel();
            else
            {
                float from = Time.time;
                yield return Until(() => cars.State != CarEntry.Phase.Approach, 10f, () => "gives up: " + Where);
                Line($"gave up after {Time.time - from:0.0} s: {cars.Message}");
                Assert.AreEqual(CarEntry.InTheWayMessage, cars.Message, Where);
            }
            Assert.AreEqual(CarEntry.Phase.OnFoot, cars.State, Where);
            Assert.IsNull(EntryClaims.Engaged);
            yield return Seconds(1f);
            Assert.IsTrue(motor.enabled && motor.readDevices && cameraObject.GetComponent<PlayerCamera>().enabled);
            CheckCamera();
            yield return Stand(bike.EntryWorld() + new Vector3(0f, 0f, 0.4f));
            yield return OntoTheBike();
            Assert.AreEqual(0, watch.BothAtOnce);
            CheckClock();
        }

        /// <summary>At a door with one foot on a slab, the hips low for the other foot: the take begins from that pose, it does not
        /// first jump to the straight one, and the way back to standing is as smooth.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator TheHipsDoNotJumpIntoTheCar([Values(0f, 0.06f, 0.12f)] float slab, [Values(60, 200)] int rate)
        {
            Vector3 a = car.Model.TransformPoint(CarFrame.Point(CarEntryData.Car(car.Data.Id).Seat(CarEntry.Driver).anchors.approach));
            if (slab > 0f) Box(new Vector3(a.x + Out * 1.3f, slab * 0.5f, a.z + 1.5f), new Vector3(3f, slab, 3f));
            yield return Stand(Door() + new Vector3(Out * 0.6f, 0f, -1.2f));
            yield return Watching();
            Time.captureFramerate = rate;
            watch.hips = player.GetComponentInChildren<Animator>().GetBoneTransform(HumanBodyBones.Hips);
            yield return Tap(Key.F);
            float end = Time.time + 14f;
            while (cars.State != CarEntry.Phase.Seated && Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.Seated, cars.State, Where);
            Line($"in: hips {watch.HipPopM * 100f:0.0} cm ({watch.HipPopAt}); on the walk {watch.WalkPopM * 100f:0.0} cm");
            float into = watch.HipPopM;
            watch.HipPopM = 0f;
            end = Time.time + 1f;
            while (Time.time < end) yield return null;
            yield return Tap(Key.F);
            end = Time.time + 8f;
            while (cars.State != CarEntry.Phase.OnFoot && Time.time < end) yield return null;
            end = Time.time + 1f;
            while (Time.time < end) yield return null;
            Assert.AreEqual(CarEntry.Phase.OnFoot, cars.State, Where);
            Line($"out: hips {watch.HipPopM * 100f:0.0} cm ({watch.HipPopAt})");
            Assert.LessOrEqual(into, 0.02f, "getting in");
            Assert.LessOrEqual(watch.HipPopM, 0.02f, "getting out: " + watch.HipPopAt);
        }

        // ------------------------------------------------------------------------------------------------- one run

        /// <summary>Into the car, a drive to the bike, a ride, a walk back, into the car again; all with the keyboard.</summary>
        [UnityTest, Timeout(900000)]
        public IEnumerator CarToBikeToCar([Values(BikeCatalog.Bicycle, BikeCatalog.Motorcycle)] string id)
        {
            bike = Bike(id, new Vector3(Out * 5f, 0f, 22f));
            yield return Stand(Door() + new Vector3(Out * 0.5f, 0f, -0.8f));
            yield return Watching();
            yield return IntoTheCar();
            Keys(Key.W);
            yield return Until(() => car.Model.position.z > 8f, 12f, () => "drives: " + Where);
            Keys(Key.Space);
            yield return Until(() => CarEntry.Stopped(car), 8f, () => "stops: " + Where);
            yield return Seconds(0.4f);
            Keys();
            Line($"parked at {car.Model.position.z:0.0} m");
            yield return Tap(Key.F);
            yield return OnFoot();
            Assert.IsTrue(car.Parked && !car.AcceptInput);
            yield return WalkTo(() => bike.transform.position + new Vector3(-Out * 1.3f, 0f, -0.4f), 0.4f, 30f);
            Vector3 left = car.Model.position;
            yield return OntoTheBike();
            yield return Seconds(0.5f);
            long clock = VehicleClock.Steps, ridden = bike.Ticks, stood = car.Rig.Ticks;
            Keys(Key.W);
            yield return Seconds(1.5f);
            Keys(Key.S);
            yield return Until(() => bike.Crashed || Math.Abs(bike.Output.SignedSpeedMps) < 0.15, 8f, () => "the bike stops: " + Where);
            Keys();
            Assert.AreEqual(VehicleClock.Steps - clock, bike.Ticks - ridden, "the bike's ticks");
            Assert.AreEqual(VehicleClock.Steps - clock, car.Rig.Ticks - stood, "the parked car's ticks during the ride");
            yield return Seconds(0.6f);
            Assert.IsFalse(bike.Crashed, bike.CrashCause.ToString());
            Line($"rode {bike.DistanceM:0.0} m, the car moved {(car.Model.position - left).magnitude * 1000f:0.0} mm meanwhile");
            Assert.Less((car.Model.position - left).magnitude, 0.02f, "the parked car wandered");
            yield return Tap(Key.F);
            yield return OnFoot();
            Assert.IsNull(VehicleClock.Owner);
            // back along the car's side, then to its door
            yield return WalkTo(() => Door() + new Vector3(Out * 1f, 0f, 1f), 0.5f, 60f);
            yield return IntoTheCar();
            float z = car.Model.position.z;
            Keys(Key.W);
            yield return Seconds(1.5f);
            Keys();
            Line($"drove on {car.Model.position.z - z:0.0} m");
            Assert.Greater(car.Model.position.z - z, 1f, "the car drives again after the ride");
            Assert.AreEqual(0, watch.BothAtOnce);
            CheckClock();
            CheckCamera();
        }

        // ------------------------------------------------------------------------------------------------- one clock

        /// <summary>Two parked cars, one more that appears during the ride, and the bike ridden into a car: one physics step a tick for
        /// all of them, before, during and after, and the fallen bike lies down on that clock too.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator EverythingIsSteppedOnce([Values(60, 144)] int rate)
        {
            bike = Bike(BikeCatalog.Motorcycle, new Vector3(0f, 0f, -45f));
            yield return Watching();
            var second = Car("halden_suv", new Vector3(8f, 0f, 0f));
            watch.Counted.Add(second);
            Time.captureFramerate = rate;
            yield return Seconds(1f);
            Assert.IsTrue(bikes.MountNow(bike), bikes.Problem);
            yield return Seconds(0.5f);
            Assert.IsTrue(car.isActiveAndEnabled, "the cars stay on");
            Keys(Key.W);
            yield return Seconds(1f);
            var third = Car("vireo_coupe", new Vector3(-8f, 0f, 0f));
            watch.Counted.Add(third);
            long clock = VehicleClock.Steps, ridden = bike.Ticks;
            yield return null;
            yield return Until(() => bike.Crashed, 20f, () => $"rides into the car: {Where}, bike {bike.transform.position}");
            Keys();
            Assert.AreEqual(VehicleClock.Steps - clock, bike.Ticks - ridden, "the bike's ticks");
            yield return Until(() => bikes.State == BikeEntry.Phase.OnFoot, 30f, () => "gets up: " + Where);
            Assert.IsTrue(bike.Fallen);
            Assert.IsNull(VehicleClock.Owner);
            Assert.AreEqual(SimulationMode.Script, Physics.simulationMode, "the cars' clock");
            yield return Seconds(2f * rate / 60f);
            Line($"hit the car at {bike.CrashSpeedMps:0.0} m/s and pushed it {car.Model.position.z * 100f:0} cm, {car.DentHits} dents");
            Assert.Greater(car.Model.position.z, 0.05f, "the car is a wall to the bike");
            float lies = Vector3.Angle(bike.transform.up, Vector3.up);
            Line($"the bike lies at {lies:0} degrees, {bike.Body.linearVelocity.magnitude * 100f:0.0} cm/s");
            Assert.Greater(lies, 45f, "the fallen bike stands");
            Line($"{watch.Frames} frames: physics stepped {watch.Real} times, the clock {watch.Clock}, {watch.WrongFrames} frames wrong {watch.Wrong}");
            Assert.AreEqual(0, watch.WrongFrames, watch.Wrong);
        }

        // ------------------------------------------------------------------------------------------------- a crash, a jump, a mission's car

        /// <summary>At full speed into the back of a parked car: the bike ends beside or behind it, not under or in it, the car can back off
        /// and the bike can be lifted and ridden again.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator AFullSpeedCrashLeavesTheBikeOutsideTheCar([Values(0f, 0.5f)] float offset)
        {
            bike = Bike(BikeCatalog.Motorcycle, new Vector3(offset, 0f, -260f));
            yield return null;
            Assert.IsTrue(bikes.MountNow(bike), bikes.Problem);
            yield return Seconds(0.5f);
            Keys(Key.W);
            yield return Until(() => bike.Crashed, 40f, () => $"rides into the car: {Where}, bike {bike.transform.position}");
            Keys();
            yield return Until(() => bikes.State == BikeEntry.Phase.OnFoot, 30f, () => "gets up: " + Where);
            yield return Seconds(2f);
            bool inside = bike.InFootprint(car, out _, out float depth);
            Line($"hit at {bike.CrashSpeedMps:0.0} m/s; the bike was {bike.WedgedM * 100f:0} cm in the car's outline and lies at {bike.transform.position - car.Model.position}, {(inside ? depth * 100f : 0f):0.0} cm in it");
            Assert.Greater(bike.CrashSpeedMps, 18f, "full speed");
            Assert.IsTrue(!inside || depth < 0.05f, "the bike lies in the car");
            // the car backs off without it
            Vector3 lay = bike.transform.position;
            yield return Stand(Door() + new Vector3(Out * 0.6f, 0f, 0f));
            yield return IntoTheCar();
            float z = car.Model.position.z;
            Keys(Key.W);
            yield return Seconds(2f);
            Keys(Key.Space);
            yield return Until(() => CarEntry.Stopped(car), 8f, () => "stops: " + Where);
            Keys();
            Assert.Greater(car.Model.position.z - z, 2f, "the car drives off");
            Assert.Less((bike.transform.position - lay).magnitude, 1f, "and drags the bike along");
            yield return Tap(Key.F);
            yield return OnFoot();
            // and the bike is ridden on
            yield return Stand(bike.transform.position + new Vector3(Out * 1.3f, 0f, 0f));
            yield return OntoTheBike();
            Vector3 from = bike.transform.position;
            Keys(Key.W);
            yield return Seconds(2f);
            Keys();
            Assert.Greater((bike.transform.position - from).magnitude, 2f, "the lifted bike rides");
        }

        /// <summary>
        /// A traffic car (a kinematic box put at its place every frame, as TrafficRunner's) that runs into the ridden motorcycle, from the
        /// side as it changes lanes (the kit's traffic slides over in under a second) or from behind: it knocks the bike over or aside, and never through the street, which like the
        /// city's is a sheet with nothing below it.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator ATrafficCarNeverPushesTheBikeThroughTheStreet([Values(0f, 8f, 14f)] float speed, [Values("side", "behind")] string from, [Values(-1.5f, 0f, 2.5f)] float ahead)
        {
            ground.GetComponent<BoxCollider>().enabled = false;
            var sheet = GameObject.CreatePrimitive(PrimitiveType.Plane);
            extra.Add(sheet);
            sheet.transform.localScale = new Vector3(200f, 1f, 200f);
            bike = Bike(BikeCatalog.Motorcycle, new Vector3(-30f, 0f, -300f));
            yield return null;
            Assert.IsTrue(bikes.MountNow(bike), bikes.Problem);
            yield return Seconds(0.5f);
            if (speed > 0f)
            {
                Keys(Key.W);
                yield return Until(() => bike.Body.linearVelocity.magnitude > speed, 30f, () => "gets going: " + Where);
            }
            var box = new GameObject("Car proxy") { layer = PhysicsLayers.Vehicle };
            extra.Add(box);
            box.AddComponent<BoxCollider>().size = new Vector3(1.9f, 1.45f, 4.5f);
            var body = box.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.None;
            bool side = from == "side";
            Vector3 at = bike.transform.position + (side ? new Vector3(3.5f, 0.725f, ahead) : new Vector3(ahead * 0.2f, 0.725f, -5f));
            float low = 0f, worst = 0f;
            for (float t = 0f; t < 4f; t += Time.deltaTime)
            {
                at += new Vector3(side ? -3.5f * (Mathf.Exp(-3.2f * t) - Mathf.Exp(-3.2f * (t + Time.deltaTime))) : 0f, 0f, (speed + (side ? 0f : 4f)) * Time.deltaTime);
                body.position = at;
                low = Mathf.Min(low, bike.transform.position.y);
                worst = Mathf.Max(worst, bike.Body.linearVelocity.magnitude);
                yield return null;
            }
            Line($"{from} {ahead} at {speed} m/s: crashed {bike.Crashed} ({bike.CrashCause}), lowest {low:0.00} m, up to {worst:0.0} m/s, at {bike.transform.position - at}");
            Assert.Greater(low, -0.6f, "under the street");
        }

        /// <summary>F in mid-air beside a car does nothing; on landing it gets in.</summary>
        [UnityTest]
        public IEnumerator FInMidAirTakesNoCar()
        {
            yield return Stand(Door() + new Vector3(Out * 0.5f, 0f, 0f));
            Assert.IsFalse(string.IsNullOrEmpty(cars.Prompt), "no prompt on the ground");
            Keys(Key.Space);
            yield return Until(() => !motor.Grounded, 1f, () => "jumps: " + Where);
            Keys(Key.F);
            yield return null;
            yield return null;
            Keys();
            Assert.AreEqual(CarEntry.Phase.OnFoot, cars.State, "F in mid-air");
            Assert.IsTrue(string.IsNullOrEmpty(cars.Prompt), "a prompt in mid-air");
            yield return Until(() => motor.Grounded, 3f, () => "lands: " + Where);
            yield return Seconds(0.3f);
            yield return IntoTheCar();
        }

        [UnityTest]
        public IEnumerator AMissionsCarFindsAFreeSpot()
        {
            yield return null;
            Vector3 taken = MissionCars.CarVehicleLeg.FreeSpot(car.Model.position, Vector3.back), free = MissionCars.CarVehicleLeg.FreeSpot(new Vector3(40f, 0f, 0f), Vector3.back);
            Line($"beside the car {taken}");
            Assert.AreEqual(new Vector3(40f, 0f, 0f), free);
            Assert.Greater(Mathf.Abs(taken.z - car.Model.position.z), 4f, "in the car that stands there");
            Assert.Less(Mathf.Abs(taken.z - car.Model.position.z), 9f);
        }
    }
}
