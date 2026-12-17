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
    /// The wanted level's Unity side (<see cref="CrimeReporter"/>, BACKLOG 16 + 17, the staged calls of the witness-stop lane) with the
    /// production player and carjack on flat ground, one traffic car (no traffic sim) and stand-in witnesses (no crowd): a carjack a walker
    /// sees gives a star only once the first call goes through (5-12 s: react, phone out, talk), the player can stop a call (E up close,
    /// a gun aimed at the caller, a hit) or keep it from being made (out of sight before the phone is out), a carjack nobody sees gives no
    /// star, and the stars cool off once the player is out of the search area and unseen for 12 s. Game time (60 frames a second
    /// captured), not the wall clock.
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
            public readonly List<(string id, float at, CallTimeline call, bool phone)> Calls = new List<(string, float, CallTimeline, bool)>();
            public readonly List<(string id, CallStop why, bool cower)> Stops = new List<(string, CallStop, bool)>();

            public void Add(string id, Vector3 feet) => All.Add(new CrimeReporter.Candidate { Id = id, Feet = feet });

            public void Near(Vector3 at, float radius, List<CrimeReporter.Candidate> into)
            {
                int first = into.Count;
                foreach (var c in All) if (Vector3.Distance(c.Feet, at) <= radius) into.Add(c);
                into.Sort(first, into.Count - first, Comparer<CrimeReporter.Candidate>.Create((a, b) => Vector3.Distance(a.Feet, at).CompareTo(Vector3.Distance(b.Feet, at))));
            }

            public bool Valid(CrimeReporter.Candidate who) => true;

            public void Calling(CrimeReporter.Candidate who, Vector3 crime, CallTimeline call, bool phone, bool gunOut) => Calls.Add((who.Id, Time.time, call, phone));

            public bool Where(CrimeReporter.Candidate who, out Vector3 feet)
            {
                foreach (var c in All) if (c.Id == who.Id) { feet = c.Feet; return true; }
                feet = who.Feet;
                return false;
            }

            public void Stopped(CrimeReporter.Candidate who, Vector3 from, CallStop why, bool cower) => Stops.Add((who.Id, why, cower));

            // the stand-in driver is gone once out of the car: his call is made where nobody can get at it
            public bool Victim(string victim, Vector3 at, out CrimeReporter.Candidate who)
            {
                who = default;
                return false;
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
        public IEnumerator ACarjackGivesNoStarUntilTheFirstCallGoesThrough()
        {
            people.Add("walker-1", new Vector3(9f, 0f, 6f));
            yield return Jack();
            Assert.AreEqual(Crimes.Carjack, crime.LastCrime);
            Assert.AreEqual(1, crime.Witnessed, Where);
            Assert.AreEqual(CrimeReporter.Callers, crime.LastCallers.Count, "the driver and the walker both call: " + Where);
            Assert.AreEqual(CrimeReporter.VictimPrefix + "jack:traffic-3", crime.LastCaller.Id, "the driver first: " + Where);
            Assert.That(crime.LastCaller.Call.Total, Is.InRange(5.0, 8.0), "the driver gets up, dials and calls");
            Assert.AreEqual(1, people.Calls.Count, "the walker takes the phone out");
            var call = people.Calls[0];
            Assert.IsTrue(call.phone);
            Assert.That(call.call.Total, Is.InRange(6.0, 12.5), "a walker's staged call");
            Assert.AreEqual(0, crime.Stars, "no star before the call: " + Where);
            Assert.IsTrue(crime.Reporting, "a call is being made (the HUD blinks): " + Where);
            Assert.AreEqual(1, crime.Level.PendingStars, "two calls about one carjack make one star");
            Assert.IsTrue(crime.NearestCall(out var view), "the call is shown");
            Assert.AreEqual(CallStage.Reacting, view.Stage);

            float through = call.at + (float)Math.Min(call.call.Total, crime.LastCaller.Call.Total);
            while (Time.time < through - 0.05f)
            {
                Assert.AreEqual(0, crime.Stars, FormattableString.Invariant($"a star at {Time.time - call.at:0.00} s, the first call takes {through - call.at:0.00} s: ") + Where);
                yield return null;
            }
            yield return Until(() => crime.Stars == 1, 0.3f, () => "a star once the first call went through: " + Where);
            float took = Time.time - call.at;
            Line($"driver's call {crime.LastCaller.Call.Total:0.00} s, walker's {call.call.Total:0.00} s; star at {took:0.00} s; heat {crime.Level.Heat:0.0}, state {crime.State}");
            Assert.GreaterOrEqual(took, 5f, "a call takes at least 5 s");
            Assert.IsTrue(crime.LastSeenEngine(out var seen), "the police know where");
            Assert.Less(Vector3.Distance(seen, street.Car.Position), 3f, "reported where the car was taken");
            Assert.IsNotNull(crime.Level.Description, "the stolen car is described");
            Assert.AreEqual("mote_hatch", crime.Level.Description.ModelId);
            double heat = crime.Level.Heat;
            yield return Until(() => !crime.Reporting, 8f, () => "the other call: " + Where);
            Assert.That(crime.Level.Heat - heat, Is.LessThan(Crimes.HeatOf(Crimes.Carjack) * 0.3), "the second call adds little");
            Assert.AreEqual(1, crime.Stars, Where);
        }

        [UnityTest]
        public IEnumerator ThreateningTheCallerUpCloseStopsTheCall()
        {
            Vector3 me = motor.transform.position;
            people.Add("walker-1", me + new Vector3(3f, 0f, 0f));
            Assert.IsTrue(crime.Report(Crimes.Carjack, me), Where);
            yield return Seconds(1.5f);
            Assert.IsTrue(crime.NearestCall(out var view) && view.Located, "the call is shown at the caller");
            yield return Tap(Key.E);
            Assert.AreEqual(1, crime.Threatened, "E 3 m from the caller: " + Where);
            Assert.AreEqual(0, crime.Level.PendingCount, Where);
            Assert.AreEqual(1, people.Stops.Count);
            Assert.AreEqual("walker-1", people.Stops[0].id);
            Assert.AreEqual(CallStop.Threatened, people.Stops[0].why);
            Assert.AreEqual(Crimes.Carjack, crime.LastCrime, "words up close are no crime");
            yield return Seconds(13f);
            Assert.AreEqual(0, crime.Stars, Where);
            Assert.AreEqual(WantedState.Clear, crime.State, Where);
        }

        [UnityTest]
        public IEnumerator AimingAGunAtTheCallerStopsTheCallButIsACrimeOthersSee()
        {
            Vector3 me = motor.transform.position;
            Vector3 caller = me + new Vector3(0f, 0f, 3f);
            people.Add("walker-1", caller);
            Assert.IsTrue(crime.Report(Crimes.Carjack, me), Where);
            yield return Seconds(1f);
            people.Add("walker-2", me + new Vector3(-9f, 0f, 4f)); // came round the corner after the carjack
            crime.Aim = () =>
            {
                Vector3 eye = motor.transform.position + Vector3.up * 1.4f;
                return new Ray(eye, (caller + Vector3.up * 1.25f - eye).normalized);
            };
            yield return null;
            yield return null;
            crime.Aim = null;
            Assert.AreEqual(1, crime.Threatened, "a gun aimed at the caller 3 m off: " + Where);
            Assert.AreEqual(CallStop.Threatened, people.Stops[0].why);
            Assert.IsTrue(people.Stops[0].cower, "with a gun on them they stay down");
            Assert.AreEqual(Crimes.Menacing, crime.LastCrime, "pointing the gun is a crime: " + Where);
            Assert.IsFalse(crime.LastWitnesses.Exists(w => w.Id == "walker-1"), "the one threatened does not call about it");
            Assert.IsTrue(crime.LastCallers.Exists(w => w.Id == "walker-2"), "the passer-by does: " + Where);
            yield return Until(() => crime.Stars == 1, 13f, () => "the threat's star: " + Where);
        }

        [UnityTest]
        public IEnumerator HittingTheCallerStopsTheCallButOthersReportTheHit()
        {
            Vector3 me = motor.transform.position;
            Vector3 caller = me + new Vector3(2f, 0f, 1f);
            people.Add("walker-1", caller);
            Assert.IsTrue(crime.Report(Crimes.Carjack, me), Where);
            yield return Seconds(2.5f);
            people.Add("walker-2", me + new Vector3(-10f, 0f, 3f));
            // the damage hook (lane npc-damage: PlaySession.OnHurt reports a hit on a walker with its crowd id)
            Assert.IsTrue(crime.Hit(caller, "walker-1", killed: false), Where);
            Assert.AreEqual(1, crime.HitCallers, Where);
            Assert.AreEqual("walker-1", people.Stops[0].id);
            Assert.AreEqual(CallStop.Hit, people.Stops[0].why);
            Assert.AreEqual(Crimes.Assault, crime.LastCrime);
            Assert.IsFalse(crime.LastWitnesses.Exists(w => w.Id == "walker-1"), "the one hit does not call");
            Assert.IsTrue(crime.LastCallers.Exists(w => w.Id == "walker-2"), "the other calls about the hit: " + Where);
            Assert.AreEqual(1, crime.Level.PendingCount, "the carjack's call is gone: " + Where);
            yield return Until(() => crime.Stars == 1, 13f, () => "the hit's star: " + Where);
        }

        [UnityTest]
        public IEnumerator LeavingSightBeforeThePhoneIsOutGivesNoCall()
        {
            Vector3 me = motor.transform.position;
            people.Add("walker-1", me + new Vector3(6f, 0f, 4f));
            Assert.IsTrue(crime.Report(Crimes.Carjack, me), Where);
            yield return Seconds(0.1f);
            Assert.IsTrue(crime.NearestCall(out var view) && view.Stage == CallStage.Reacting, Where);
            motor.Teleport(me + new Vector3(0f, 0f, 80f), 0f);
            yield return Until(() => crime.LostSight == 1, 1.2f, () => "out of sight before the phone: " + Where);
            Assert.AreEqual(0, crime.Level.PendingCount, Where);
            yield return Seconds(13f);
            Assert.AreEqual(0, crime.Stars, Where);

            // once the phone is out, running does not stop it
            motor.Teleport(me, 0f);
            yield return Seconds(0.3f);
            Assert.IsTrue(crime.Report(Crimes.Carjack, me), Where);
            yield return Until(() => crime.NearestCall(out var v) && v.Stage != CallStage.Reacting, 3f, () => "the phone out: " + Where);
            motor.Teleport(me + new Vector3(0f, 0f, 80f), 0f);
            yield return Until(() => crime.Stars == 1, 12f, () => "the call goes through: " + Where);
            Assert.AreEqual(1, crime.LostSight, Where);
        }

        /// <summary>Lane polish-1: "E  Stop call" within reach of a caller, and E stops nothing while the session says no (in a car, on a
        /// bike, in the pause menu).</summary>
        [UnityTest]
        public IEnumerator TheStopCallPromptShowsInReachAndEStopsOnlyWhenAllowed()
        {
            Vector3 me = motor.transform.position;
            people.Add("walker-1", me + new Vector3(3f, 0f, 0f));
            Assert.IsTrue(crime.Report(Crimes.Carjack, me), Where);
            yield return Seconds(1f);
            Assert.AreEqual(CrimeReporter.StopCallPrompt, crime.Prompt, "3 m from the caller: " + Where);
            bool allowed = false;
            crime.CanInteract = () => allowed;
            Assert.AreEqual("", crime.Prompt, "no prompt while E may not stop the call");
            yield return Tap(Key.E);
            Assert.AreEqual(0, crime.Threatened, "E in a car or the menu stops nothing: " + Where);
            Assert.AreEqual(1, crime.Level.PendingCount, Where);
            allowed = true;
            motor.Teleport(me + new Vector3(-3f, 0f, 0f), 0f);
            yield return Seconds(0.1f);
            Assert.AreEqual("", crime.Prompt, "6 m off: out of reach");
            yield return Tap(Key.E);
            Assert.AreEqual(0, crime.Threatened, "E 6 m off: " + Where);
            motor.Teleport(me, 0f);
            yield return Seconds(0.1f);
            Assert.AreEqual(CrimeReporter.StopCallPrompt, crime.Prompt, Where);
            yield return Tap(Key.E);
            Assert.AreEqual(1, crime.Threatened, "E on foot within reach: " + Where);
            Assert.AreEqual("", crime.Prompt, "the call is over");
        }

        /// <summary>Lane polish-1: the player shoots from behind a wall; a walker who cannot see him but sees the victim fall (and heard
        /// the shot) still calls it in, more slowly; such a caller loses him only when he moves well away before the phone is out.</summary>
        [UnityTest]
        public IEnumerator ShootingFromCoverIsReportedByThoseWhoSeeTheVictimFall()
        {
            Vector3 me = motor.transform.position; // (0, 0, -20)
            Vector3 victim = me + new Vector3(0f, 0f, 12f);
            people.Add("walker-1", me + new Vector3(10f, 0f, 8f));
            // a slab beside the player: it hides him from the walker, not the victim
            Wall(me + new Vector3(2.5f, 2f, 3f), new Vector3(0.4f, 4f, 4f));
            yield return Seconds(0.1f);
            Assert.IsFalse(crime.LineOfSight(people.All[0].Feet + Vector3.up * 1.55f, me + Vector3.up * 1.15f), "the wall hides the player");
            Assert.IsTrue(crime.LineOfSight(people.All[0].Feet + Vector3.up * 1.55f, victim + Vector3.up * 1.15f), "the victim is in sight");

            crime.Gunfire(me + Vector3.up * 1.4f, 60f);
            Assert.IsTrue(crime.Hit(victim, "walker-victim", killed: true), "the killing is called in: " + Where);
            Assert.AreEqual(Crimes.Killing, crime.LastCrime);
            Assert.AreEqual(1, crime.LastBlindCallers, Where);
            Assert.IsTrue(crime.LastCallers.Exists(w => w.Id == "walker-1"), Where);
            var call = crime.LastCallers.Find(w => w.Id == "walker-1").Call;
            Assert.GreaterOrEqual(call.Talk, WitnessRules.TalkSeconds(Crimes.Killing) + CrimeReporter.BlindTalkExtra - 1e-6, "a slower call: they tell what they heard");
            Assert.GreaterOrEqual(call.React, WitnessRules.ReactBase + WitnessRules.HeardReactExtra - 1e-6, "they look round for the shooter first");
            yield return Until(() => crime.Stars >= 1, (float)call.Total + 1f, () => "the killing's stars, the shooter unseen: " + Where);
            Line($"from cover: call {call}, stars {crime.Stars}, lost sight {crime.LostSight}");
            Assert.IsNull(crime.Level.Description, "nobody saw a car");

            // the same from cover, but the player walks off before the phone is out: no call
            crime.Level.Clear();
            yield return Seconds(0.5f);
            int lost = crime.LostSight;
            crime.Gunfire(me + Vector3.up * 1.4f, 60f);
            Assert.IsTrue(crime.Hit(victim, "walker-victim-2", killed: false), Where);
            Assert.AreEqual(1, crime.LastBlindCallers, Where);
            motor.Teleport(me + new Vector3(0f, 0f, -80f), 0f);
            var calls = new List<CallInfo>();
            bool Assaulting()
            {
                calls.Clear();
                crime.Level.Calls(calls);
                return calls.Exists(c => c.Witness.Id == "walker-1" && c.Kind == Crimes.Assault);
            }
            Assert.IsTrue(Assaulting(), Where);
            yield return Until(() => !Assaulting(), 1.5f, () => "the assault call dropped once he left: " + Where);
            Assert.Greater(crime.LostSight, lost, Where);
            yield return Seconds(12f);
            Assert.AreEqual(0, crime.Stars, Where);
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
            yield return Seconds(8f);
            Assert.AreEqual(0, crime.Stars, Where);
            Assert.AreEqual(WantedState.Clear, crime.State, Where);
            Assert.IsFalse(crime.LastSeenEngine(out _));
        }

        [UnityTest]
        public IEnumerator StarsCoolOffOnceThePlayerIsUnseenAndAway()
        {
            people.Add("walker-1", new Vector3(5f, 0f, -18f));
            Assert.IsTrue(crime.Report(Crimes.Carjack, motor.transform.position));
            yield return Until(() => crime.Stars == 1, 13f, () => "the star: " + Where);
            float reported = Time.time; // the call's sighting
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
