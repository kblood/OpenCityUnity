using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.Player;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// The wanted level's Unity side (<see cref="CrimeReporter"/>, BACKLOG 16 + 17) with the production player and carjack on flat ground,
    /// one traffic car (no traffic sim) and stand-in witnesses (no crowd): a carjack a walker sees gives a star once their call goes
    /// through (1.25-1.9 s), a carjack nobody sees (the walker behind a wall, an empty car) gives none, and the stars cool off once the
    /// player is out of the search area and unseen for 12 s. Game time (60 frames a second captured), not the wall clock.
    /// </summary>
    public class WantedTests
    {
        GameObject ground, player, cameraObject, wanted;
        readonly List<GameObject> props = new List<GameObject>();
        PlayerMotor motor;
        CarEntry cars;
        CarJack jack;
        Street street;
        People people;
        CrimeReporter crime;
        Keyboard keyboard;
        InputSettings.BackgroundBehavior background;
#if UNITY_EDITOR
        InputSettings.EditorInputBehaviorInPlayMode editorInput;
#endif

        /// <summary>One traffic car; its driver (unless <see cref="Empty"/>) a copy of the player's body without behaviours.</summary>
        sealed class Street : CarJack.IStreet
        {
            public CarJack.TrafficCar Car;
            public bool Gone, Empty;
            public readonly List<GameObject> Bodies = new List<GameObject>();

            public void Near(Vector3 at, float radius, List<CarJack.TrafficCar> into)
            {
                if (!Gone && (Car.Position - at).magnitude < radius) into.Add(Car);
            }

            public bool Take(string id, out CarJack.TrafficCar car)
            {
                car = Car;
                if (Gone || id != Car.Id) return false;
                Gone = true;
                return true;
            }

            public GameObject Driver(out object who)
            {
                who = Empty ? null : "driver";
                if (Empty) return null;
                var body = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource));
                body.name = "Driver";
                var parts = body.GetComponents<Component>();
                for (int i = parts.Length - 1; i >= 0; i--)
                    if (!(parts[i] is Transform)) Object.DestroyImmediate(parts[i]);
                foreach (var b in body.GetComponentsInChildren<MonoBehaviour>(true)) b.enabled = false;
                foreach (var t in body.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
                Bodies.Add(body);
                return body;
            }

            public void Joins(GameObject body, object who, Vector3 feet, float yaw, Vector3 from) => Object.Destroy(body);
        }

        /// <summary>Stand-in witnesses: people standing where the test puts them.</summary>
        sealed class People : CrimeReporter.IWitnesses
        {
            public readonly List<CrimeReporter.Candidate> All = new List<CrimeReporter.Candidate>();
            public readonly List<(string id, float at, float delay, bool phone)> Calls = new List<(string, float, float, bool)>();

            public void Add(string id, Vector3 feet) => All.Add(new CrimeReporter.Candidate { Id = id, Feet = feet });

            public void Near(Vector3 at, float radius, List<CrimeReporter.Candidate> into)
            {
                int first = into.Count;
                foreach (var c in All) if (Vector3.Distance(c.Feet, at) <= radius) into.Add(c);
                into.Sort(first, into.Count - first, Comparer<CrimeReporter.Candidate>.Create((a, b) => Vector3.Distance(a.Feet, at).CompareTo(Vector3.Distance(b.Feet, at))));
            }

            public bool Valid(CrimeReporter.Candidate who) => true;

            public void Calling(CrimeReporter.Candidate who, Vector3 crime, float delay, bool phone) => Calls.Add((who.Id, Time.time, delay, phone));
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
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(0f, 0.02f, -20f), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            cameraObject.AddComponent<PlayerCamera>().target = motor;
            cars = player.AddComponent<CarEntry>();
            jack = player.AddComponent<CarJack>();
            street = new Street { Car = new CarJack.TrafficCar { Id = "traffic-3", Model = "mote_hatch", Paint = "#a1493d", Position = Vector3.zero, Rotation = Quaternion.identity } };
            jack.Street = street;

            // the session's wiring (PlaySession.Compose), with stand-in witnesses
            people = new People();
            wanted = new GameObject("Wanted");
            crime = wanted.AddComponent<CrimeReporter>();
            crime.Reseed(7001);
            crime.Player = player.transform;
            crime.Witnesses = people;
            crime.Vehicle = () => Describe(cars.State == CarEntry.Phase.Seated ? cars.Car : null);
            jack.Jacked += (car, driver) => crime.Carjack(car.Model.position, driver ? "jack:" + jack.StolenId : null, Describe(car));
            yield return Seconds(1f);
        }

        static VehicleDescription Describe(PlayerCar car) => car == null || car.Data == null ? null : VehicleDescription.Of("car-" + car.GetInstanceID(), car.Data.Id, car.Data.Name, car.Paint);

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = background;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
#endif
            var stolen = jack != null ? jack.Stolen : null;
            Object.Destroy(player);
            if (stolen != null)
            {
                CarEntry.Unregister(stolen);
                if (stolen.Model != null) Object.Destroy(stolen.Model.gameObject);
                Object.Destroy(stolen.gameObject);
            }
            foreach (var b in street.Bodies) if (b != null) Object.Destroy(b);
            foreach (var p in props) if (p != null) Object.Destroy(p);
            props.Clear();
            Object.Destroy(wanted);
            Object.Destroy(cameraObject);
            Object.Destroy(ground);
            yield return null;
            yield return null;
        }

        static void Line(FormattableString s) => TestContext.WriteLine(s.ToString(CultureInfo.InvariantCulture));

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

        string Where => FormattableString.Invariant($"stars {crime.Stars} heat {crime.Level.Heat:0.0} {crime.State}, pending {crime.Level.PendingCount}, witnessed {crime.Witnessed}/{crime.Unwitnessed}, last {crime.LastCrime} caller {crime.LastCaller.Id}, entry {cars.State}, jack {jack.Steals}, player {motor.transform.position}");

        /// <summary>Walks up to the traffic car's driver's door and presses F.</summary>
        IEnumerator Jack()
        {
            var c = street.Car;
            Vector3 door = c.Position + c.Rotation * CarFrame.Point(CarEntryData.Car(c.Model).Seat(CarEntry.Driver).entry);
            Vector3 outward = door - c.Position;
            outward.y = 0f;
            outward = Vector3.Project(outward, c.Rotation * Vector3.right).normalized;
            Vector3 at = door + outward * 1.2f;
            motor.Teleport(new Vector3(at.x, 0.02f, at.z), Mathf.Atan2(-outward.x, -outward.z) * Mathf.Rad2Deg);
            yield return Seconds(0.4f);
            Assert.AreEqual(CarJack.StealPrompt, jack.Prompt, Where);
            yield return Tap(Key.F);
            Assert.AreEqual(1, jack.Steals, Where);
        }

        GameObject Wall(Vector3 centre, Vector3 size)
        {
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Wall";
            wall.transform.position = centre;
            wall.transform.localScale = size;
            props.Add(wall);
            return wall;
        }

        [UnityTest]
        public IEnumerator ACarjackAWalkerSeesGivesAStarOnceTheirCallGoesThrough()
        {
            people.Add("walker-1", new Vector3(9f, 0f, 6f));
            yield return Jack();
            Assert.AreEqual(Crimes.Carjack, crime.LastCrime);
            Assert.AreEqual(1, crime.Witnessed, Where);
            Assert.AreEqual("walker-1", crime.LastCaller.Id, "the walker (nearer than the driver's 2.05 s, first in line) calls: " + Where);
            Assert.AreEqual(1, people.Calls.Count, "the caller pulls out the phone");
            var call = people.Calls[0];
            Assert.IsTrue(call.phone);
            Assert.That(call.delay, Is.InRange((float)WitnessRules.CivilianDelay - 0.02f, (float)(WitnessRules.CivilianDelay + WitnessRules.CivilianSpread) + 0.02f), "a civilian's delay");
            Assert.AreEqual(0, crime.Stars, "no star before the call: " + Where);
            Assert.IsTrue(crime.Reporting, "a call is being made (the HUD blinks): " + Where);
            Assert.AreEqual(1, crime.Level.PendingStars, "the call will make one star");

            float through = call.at + call.delay;
            while (Time.time < through - 0.05f)
            {
                Assert.AreEqual(0, crime.Stars, FormattableString.Invariant($"a star at {Time.time - call.at:0.00} s, the call takes {call.delay:0.00} s: ") + Where);
                yield return null;
            }
            yield return Until(() => crime.Stars == 1, 0.3f, () => "a star once the call went through: " + Where);
            Line($"walker's call took {call.delay:0.00} s; star at {Time.time - call.at:0.00} s; heat {crime.Level.Heat:0.0}, state {crime.State}");
            Assert.IsFalse(crime.Reporting);
            Assert.IsTrue(crime.LastSeenEngine(out var seen), "the police know where");
            Assert.Less(Vector3.Distance(seen, street.Car.Position), 3f, "reported where the car was taken");
            Assert.IsNotNull(crime.Level.Description, "the stolen car is described");
            Assert.AreEqual("mote_hatch", crime.Level.Description.ModelId);
        }

        [UnityTest]
        public IEnumerator ACarjackNobodySeesGivesNoStar()
        {
            street.Empty = true; // nobody in the car to call it in
            people.Add("walker-behind-the-wall", new Vector3(0f, 0f, 14f));
            Wall(new Vector3(0f, 2f, 9f), new Vector3(16f, 4f, 0.4f));
            yield return Jack();
            Assert.AreEqual(0, crime.Witnessed, Where);
            Assert.AreEqual(1, crime.Unwitnessed, Where);
            Assert.AreEqual(0, people.Calls.Count, "nobody calls");
            Assert.IsFalse(crime.Reporting);
            yield return Seconds(5f);
            Assert.AreEqual(0, crime.Stars, Where);
            Assert.AreEqual(WantedState.Clear, crime.State, Where);
            Assert.IsFalse(crime.LastSeenEngine(out _));
        }

        [UnityTest]
        public IEnumerator StarsCoolOffOnceThePlayerIsUnseenAndAway()
        {
            people.Add("walker-1", new Vector3(5f, 0f, -18f));
            Assert.IsTrue(crime.Report(Crimes.Carjack, motor.transform.position));
            float reported = Time.time;
            yield return Until(() => crime.Stars == 1, 2.5f, () => "the star: " + Where);
            // in the search area the stars stay
            yield return Seconds(3f);
            Assert.AreEqual(1, crime.Stars, Where);
            Assert.AreNotEqual(WantedState.Cooling, crime.State, Where);

            // away beyond the escape radius (56 m x 2.2), nobody sees the player: after 12 s unseen the heat cools
            float far = (float)(56 * CrimeReporter.RealCityRangeScale) + 30f;
            motor.Teleport(new Vector3(0f, 0.02f, -20f + far), 0f);
            yield return Until(() => crime.State == WantedState.Cooling, 13f, () => "cooling: " + Where);
            float cooling = Time.time - reported;
            Assert.GreaterOrEqual(cooling, 11.9f, "not before 12 s unseen");
            Assert.AreEqual(1, crime.Stars, "grey star while cooling: " + Where);
            yield return Until(() => crime.Stars == 0, 3f, () => "the star gone: " + Where);
            Line($"cooling {cooling:0.00} s after the report, clear {Time.time - reported:0.00} s");
            Assert.AreEqual(WantedState.Clear, crime.State);
            Assert.AreEqual(1, crime.Level.EscapedCount);
            Assert.IsFalse(crime.LastSeenEngine(out _));
        }
    }
}
