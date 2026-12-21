using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using GameSystems.PlayerState;
using GameSystems.Reactions;
using GameSystems.Traffic;
using NUnit.Framework;
using OpenCity.Combat;
using OpenCity.Crowd;
using OpenCity.Player;
using OpenCity.Session;
using OpenCity.Traffic;
using OpenCity.TwoWheel;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane street-reactions with the production player on a flat floor and one straight street of real traffic (no city): cars and
    /// drops knock him about (<see cref="PlayerKnock"/>), a hit is felt (<see cref="ImpactFeedback"/>), the traffic's horns are heard
    /// from the right car and only a few at once (<see cref="StreetHorns"/>), and his own horn is answered
    /// (<see cref="StreetReactions"/>). Giving up to the police is in PoliceTests. Game time, 60 frames a second.
    /// </summary>
    [PrebuildSetup(typeof(CrowdMeshesReady))]
    public class StreetReactionTests
    {
        const float LaneM = 300f;
        readonly List<GameObject> made = new List<GameObject>();
        PlayerMotor motor;
        Vitals vitals;
        ImpactFeedback feel;
        PlayerKnock knock;
        Camera cam;
        TrafficRunner runner;
        StreetReactions street;
        StreetHorns horns;
        bool held;
        int holds, frees;

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            ReducedMotion.Override = false;
            RumbleSettings.Set(true);
            held = false;
            holds = frees = 0;
            var ground = Make("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(0f, -1f, 0f);
            var cameraObject = Make("Main Camera");
            cameraObject.tag = "MainCamera";
            cam = cameraObject.AddComponent<Camera>();
            var player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), new Vector3(0f, 0.02f, 70f), Quaternion.identity);
            made.Add(player);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            motor.readDevices = false;
            cameraObject.AddComponent<PlayerCamera>().target = motor;
            vitals = new Vitals(armour: 0);
            var host = Make("Reactions");
            feel = ImpactFeedback.Attach(host, new VisualElement());
            feel.View = () => cam;
            feel.Player = player.transform;
            feel.Motors = (_, __) => { };
            knock = host.AddComponent<PlayerKnock>();
            knock.Motor = motor;
            knock.Vitals = vitals;
            knock.Feel = feel;
            knock.Held = () => held;
            knock.Hold = on => { held = on; if (on) holds++; else frees++; };
            for (int i = 0; i < 30; i++) yield return null;
            Assert.IsTrue(motor.Grounded, "standing on the floor");
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            ReducedMotion.Override = null;
            RumbleSettings.Set(true);
            foreach (var o in made) if (o != null) Object.Destroy(o);
            made.Clear();
            yield return null;
            yield return null;
        }

        GameObject Make(string name)
        {
            var o = new GameObject(name);
            made.Add(o);
            return o;
        }

        static void Line(FormattableString s) => TestContext.WriteLine(s.ToString(CultureInfo.InvariantCulture));

        static IEnumerator Seconds(float s)
        {
            for (int i = Mathf.CeilToInt(s * 60f); i > 0; i--) yield return null;
        }

        static IEnumerator Until(Func<bool> done, float seconds, Func<string> what)
        {
            for (int i = Mathf.CeilToInt(seconds * 60f); i > 0 && !done(); i--) yield return null;
            Assert.IsTrue(done(), what());
        }

        /// <summary>A car coming up the street (+z) at so many m/s meets him from behind.</summary>
        KnockLevel FromBehind(double speed, string id = "traffic-1") =>
            knock.Hit(id, 0, speed, 0, 0, 0, 1, motor.transform.position - Vector3.forward * 2f);

        string Now => FormattableString.Invariant($"falls {knock.Falls}, stumbles {knock.Stumbles}, phase {(knock.Rider != null ? knock.Rider.Current.ToString() : "-")}, health {vitals.Health:0.0}, at {motor.transform.position}");

        // ---- knocked about ------------------------------------------------------------------------------------------------------

        [UnityTest]
        public IEnumerator ACarAtTownSpeedKnocksHimDownAndHeGetsUpWithHisControls()
        {
            Vector3 stood = motor.transform.position;
            var hips = motor.Animator.GetBoneTransform(HumanBodyBones.Hips);
            float hipsUp = hips.position.y, low = hipsUp;
            Assert.AreEqual(KnockLevel.Fall, FromBehind(8), Now);
            Assert.IsTrue(knock.Down);
            Assert.IsTrue(held, "his controls are held while he is down");
            Assert.IsFalse(motor.enabled, "the motor stops under the body");
            double after = vitals.Health;
            Assert.Less(after, 80, "it hurts");
            Assert.Greater(after, 50, "one hit at 29 km/h does not kill");
            Assert.AreEqual(KnockLevel.None, FromBehind(8), "not hit again while he lies there");
            float jump = 0f;
            Vector3 was = hips.position;
            float started = Time.time;
            for (int i = 0; i < 12 * 60 && knock.Down; i++)
            {
                yield return null;
                jump = Mathf.Max(jump, Vector3.Distance(was, hips.position));
                was = hips.position;
                low = Mathf.Min(low, hips.position.y);
            }
            Line($"down {Time.time - started:0.0} s, hips {hipsUp:0.00} -> {low:0.00} m, moved {Vector3.Distance(stood, motor.transform.position):0.0} m, most in a frame {jump * 100f:0} cm; {Now}");
            Assert.IsFalse(knock.Down, "up again: " + Now);
            Assert.Less(low, 0.45f, "he lay on the ground");
            Assert.Less(jump, 0.3f, "no jump of the body");
            Assert.Greater(motor.transform.position.z, stood.z + 0.8f, "thrown the way the car went");
            yield return null;
            yield return null;
            Assert.IsFalse(held, "his controls are back");
            Assert.AreEqual(1, holds);
            Assert.AreEqual(1, frees);
            Assert.IsTrue(motor.enabled);
            Assert.AreEqual(after, vitals.Health, 1e-6, "hurt once");
            Assert.AreEqual(KnockLevel.None, FromBehind(8), "a moment to get out of the road");
            Vector3 from = motor.transform.position;
            motor.Intent.Move = new Vector2(0f, 1f);
            yield return Seconds(1f);
            motor.Intent.Move = Vector2.zero;
            Assert.Greater(Vector3.Distance(from, motor.transform.position), 0.8f, "he walks: " + Now);
            yield return Seconds(1f);
            Assert.AreEqual(KnockLevel.Fall, FromBehind(8), "and can be hit again: " + Now);
        }

        [UnityTest]
        public IEnumerator ASlowCarMakesHimStumbleAndOneStandingOrPassingDoesNothing()
        {
            Assert.AreEqual(KnockLevel.None, FromBehind(0), "a standing car");
            Assert.AreEqual(KnockLevel.None, knock.Hit("traffic-1", 0, 12, 0, 0, 1, 0, Vector3.zero), "the flank of a passing car");
            Assert.AreEqual(100, vitals.Health, 1e-9);
            Assert.AreEqual(KnockLevel.Stumble, FromBehind(2.4));
            Assert.IsFalse(knock.Down);
            Assert.IsFalse(held, "he keeps his controls");
            float most = 0f;
            Vector3 stood = motor.transform.position;
            for (int i = 0; i < 90; i++) { yield return null; most = Mathf.Max(most, knock.LeanDeg); }
            Line($"stumble: lean {most:0.0} deg, now {knock.LeanDeg:0.0}, moved {motor.transform.position.z - stood.z:0.00} m; {Now}");
            Assert.Greater(most, 6f, "seen");
            Assert.Less(knock.LeanDeg, 3f, "and over");
            Assert.That(vitals.Health, Is.InRange(95.0, 99.0));
            Assert.Greater(motor.transform.position.z, stood.z + 0.05f, "shoved on");
        }

        [UnityTest]
        public IEnumerator ADropHurtsByItsHeightAndAHopDoesNot()
        {
            foreach (var (height, level, least, most) in new[] { (0.8f, KnockLevel.None, 0.0, 0.0), (8f, KnockLevel.Fall, 15.0, 70.0) })
            {
                double before = vitals.Health;
                int falls = knock.Falls;
                motor.Teleport(new Vector3(0f, height, 70f), 0f);
                yield return Until(() => !motor.Grounded || knock.Down, 1f, () => "in the air: " + Now);
                yield return Until(() => knock.Down || motor.enabled && motor.Grounded, 4f, () => "landed: " + Now);
                yield return null;
                double lost = before - vitals.Health;
                Line($"drop {height:0.0} m: landed at {knock.LastLanding:0.0} m/s, cost {lost:0}; {Now}");
                Assert.AreEqual(level == KnockLevel.Fall, knock.Falls > falls, Now);
                Assert.That(lost, Is.InRange(least, most));
            }
            Assert.AreEqual(ImpactCause.Fall, feel.LastCause);
            yield return Until(() => !knock.Down, 12f, () => "up again: " + Now);
        }

        [UnityTest]
        public IEnumerator KilledWhileDownHeGoesLimpFromThere()
        {
            Assert.AreEqual(KnockLevel.Fall, FromBehind(12));
            yield return Seconds(0.3f);
            var pose = PlayerDeathPose.For(motor);
            Assert.IsTrue(knock.Die(pose, cam.GetComponent<PlayerCamera>()), pose.Problem);
            Assert.AreEqual(PlayerDeathPose.Kind.Ragdoll, pose.Mode);
            Assert.IsFalse(knock.Down, "the fall lets go of him");
            yield return Seconds(2f);
            Assert.IsTrue(pose.Down, "he lies there");
            Assert.IsFalse(motor.enabled, "he does not get up");
            Assert.Less(motor.Animator.GetBoneTransform(HumanBodyBones.Hips).position.y, 0.6f);
            pose.Restore();
            yield return null;
        }

        // ---- a hit is felt ------------------------------------------------------------------------------------------------------

        [UnityTest]
        public IEnumerator AHitShowsWhereItCameFromAndRespectsTheSettings()
        {
            float low = 0f, high = 0f;
            feel.Motors = (l, h) => { low = Mathf.Max(low, l); high = Mathf.Max(high, h); };
            Vector3 me = motor.transform.position, right = Vector3.ProjectOnPlane(cam.transform.right, Vector3.up).normalized;
            feel.Hit(ImpactCause.Round, 14, me + right * 10f);
            yield return null;
            Assert.AreEqual(1, feel.Arcs.Count);
            Assert.AreEqual(90f, feel.Arcs[0].Bearing, 3f, "on the right of the screen");
            Assert.Greater(feel.Arcs[0].Alpha, 0.3f);
            var shake = cam.GetComponent<CameraShake>();
            Assert.IsNotNull(shake);
            Assert.AreEqual(1, shake.Shakes, "the camera jolts");
            Assert.Greater(high, 0.2f, "the pad ticks");
            feel.Hit(ImpactCause.Punch, 8, me - right * 1f);
            Assert.AreEqual(2, feel.Arcs.Count, "another from the left");
            feel.Hit(ImpactCause.Round, 14, me + right * 12f);
            Assert.AreEqual(2, feel.Arcs.Count, "the same way: one arc");
            yield return Seconds(2f);
            Assert.AreEqual(0, feel.Arcs.Count, "gone");
            Assert.AreEqual(0f, feel.Low + feel.High, "the motors stop");

            int shakes = shake.Shakes;
            low = high = 0f;
            ReducedMotion.Override = true;
            RumbleSettings.Set(false);
            feel.Hit(ImpactCause.Car, 40, me + Vector3.forward);
            yield return Seconds(0.2f);
            Assert.AreEqual(shakes, shake.Shakes, "reduced motion: the camera stays still");
            Assert.AreEqual(0f, low + high, "rumble off");
            Assert.AreEqual(1, feel.Arcs.Count, "the arc still says where from");
            feel.Clear();
            Assert.AreEqual(0, feel.Arcs.Count);
        }

        // ---- horns --------------------------------------------------------------------------------------------------------------

        void Traffic()
        {
            var graph = new LaneGraph();
            graph.Nodes.Add(new LaneNode { Id = "n0", X = 0, Z = 0 });
            graph.Nodes.Add(new LaneNode { Id = "n1", X = 0, Z = LaneM });
            graph.Edges.Add(new LaneEdge
            {
                Id = "lane:test#0:f0", Kind = "lane", From = "n0", To = "n1", SpeedLimit = 13.4, DirectionX = 0, DirectionZ = 1,
                Path = new List<GraphPoint> { new GraphPoint(0, 0), new GraphPoint(0, LaneM) }, Class = "local", LaneIndex = 0, Lanes = 1, Next = new List<string>(),
            });
            runner = Make("Traffic").AddComponent<TrafficRunner>();
            runner.observer = motor.transform;
            runner.ProxyFocus = motor.transform;
            runner.Density = 0;
            runner.GameClock = true;
            runner.Record = false;
            Assert.IsTrue(runner.Begin(graph, 5, GameSystems.Traffic.Quality.High));
            var host = Make("Street");
            horns = host.AddComponent<StreetHorns>();
            horns.Ears = motor.transform;
            horns.At = id =>
            {
                var c = runner.Traffic.Get(id);
                if (c == null) return null;
                runner.EnginePose(c, out Vector3 at, out _);
                return at;
            };
            street = host.AddComponent<StreetReactions>();
            street.Runner = runner;
            street.Horns = horns;
            street.Knock = knock;
        }

        TrafficCar Spawn(double s, double speed)
        {
            var car = runner.Traffic.Spawn("lane:test#0:f0", s, new SpawnOptions { Speed = speed });
            Assert.IsNotNull(car, "spawned");
            return car;
        }

        Vector3 Place(TrafficCar car) { runner.EnginePose(car, out Vector3 at, out _); return at; }

        [UnityTest]
        public IEnumerator ACarHeldUpByThePlayerHonksFromWhereItStandsAndNotAllTheTime()
        {
            Traffic();
            var car = Spawn(45, 8);
            float sounding = 0f, from = Time.time;
            int heard = 0;
            string was = null;
            for (int i = 0; i < 25 * 60; i++)
            {
                runner.SetAgent("player", "player", 0, 70, 0, 0, 0.6);
                yield return null;
                Assert.LessOrEqual(horns.Playing, HornVoices.Voices);
                if (horns.Playing > 0) sounding += Time.deltaTime;
                string now = null;
                foreach (var v in horns.Voices)
                {
                    if (!v.Busy) continue;
                    now = v.Id;
                    Assert.AreEqual(car.Id, v.Id, "the blocked car");
                    Assert.Less(Vector3.Distance(v.Source.transform.position, Place(car)), 1.6f, "heard from it");
                    Assert.IsNotNull(v.Source.clip, "a voice");
                    Assert.AreEqual(1f, v.Source.spatialBlend, "placed in the street");
                }
                if (now != null && was == null) heard++;
                was = now;
            }
            Line($"held up {Time.time - from:0} s: {runner.Honks} honks, {heard} heard, {sounding:0.0} s of horn; car at {car.S:0.0} m, {car.Speed:0.0} m/s; {Now}");
            Assert.Greater(heard, 1, "he honks, and again");
            Assert.Less(sounding, 7f, "no constant noise");
            Assert.AreEqual(0, knock.Falls + knock.Stumbles, "the traffic braked for him");
        }

        [UnityTest]
        public IEnumerator AJamIsAFewHornsNotAWall()
        {
            Traffic();
            yield return null;
            int most = 0, passed = 0;
            for (int i = 0; i < 10 * 60; i++)
            {
                if (i % 5 == 0 && horns.Honk("jam-" + i / 5 % 24, "mote_hatch", motor.transform.position + Vector3.forward * (6 + i % 40))) passed++;
                yield return null;
                most = Mathf.Max(most, horns.Playing);
            }
            Line($"120 honks asked in 10 s: {passed} heard, at most {most} at once");
            Assert.LessOrEqual(most, HornVoices.Voices);
            Assert.LessOrEqual(passed, HornVoices.Budget + 1);
            Assert.Greater(passed, 3);
            yield return Seconds(2f);
            Assert.AreEqual(0, horns.Playing);
            Assert.IsFalse(horns.Honk("far", "mote_hatch", motor.transform.position + Vector3.forward * 95f), "too far to hear");
        }

        [UnityTest]
        public IEnumerator TheDriverAheadAnswersThePlayersHorn()
        {
            Traffic();
            var car = Spawn(90, 0);
            Assert.IsTrue(runner.Traffic.Halt(car.Id, 60), "he waits there");
            yield return Seconds(1f);
            Vector3 nose = Place(car) - Vector3.forward * 6f;
            double stood = car.S;
            Assert.Less(Math.Abs(car.Speed), 0.1);

            // behind him but pointing away: nothing
            street.Roll = () => 0.6;
            street.Honked(nose, Vector3.back);
            Assert.AreEqual(0, street.Counts.Count, "a horn pointing the other way");
            // he honks back
            street.Honked(nose, Vector3.forward);
            yield return Until(() => horns.Playing > 0, 1.5f, () => "he honks back");
            Assert.AreEqual(car.Id, horns.LastId);
            Assert.AreEqual(Reaction.HonkBack, street.LastReaction);
            Assert.Less(Math.Abs(car.S - stood), 0.2, "and stays");
            // leaning on it does not ask him every frame
            street.Roll = () => 0.1;
            street.Honked(nose, Vector3.forward);
            Assert.AreEqual(Reaction.HonkBack, street.LastReaction, "he has just answered");
            yield return Seconds((float)ReactionTable.Cooldown + 0.2f);
            // asked again: he moves on
            street.Honked(nose, Vector3.forward);
            Assert.AreEqual(Reaction.Move, street.LastReaction);
            yield return Seconds(4f);
            Line($"moved on {car.S - stood:0.0} m, {car.Speed:0.0} m/s");
            Assert.Greater(car.S - stood, 5, "he drives on");
        }

        [UnityTest]
        public IEnumerator TheDriverWhoKnockedHimDownStopsAndNeverDrivesOverHim()
        {
            Traffic();
            foreach (double roll in new[] { 0.1, 0.8 }) // he stops for him; he drives off, once the player is up
            {
                street.Roll = () => roll;
                motor.Teleport(new Vector3(0f, 0.02f, 70f), 0f);
                yield return Seconds(1.8f);
                var car = Spawn(62, 9);
                yield return null;
                knock.Met(car, 0, 1);
                Assert.IsTrue(knock.Down, Now);
                double hit = car.S;
                float still = 0f;
                for (int i = 0; i < 12 * 60 && knock.Down; i++)
                {
                    yield return null;
                    if (Math.Abs(car.Speed) < 0.1) still += Time.deltaTime;
                }
                Line($"roll {roll}: went on {car.S - hit:0.0} m, stood {still:0.0} s while he was down, {street.LastReaction}; {Now}");
                Assert.IsFalse(knock.Down, Now);
                Assert.Greater(still, 1f, "he stood while the player lay there");
                Assert.Less(car.S - hit, 12, "braked");
                if (roll > 0.5)
                {
                    double at = car.S;
                    motor.Teleport(new Vector3(8f, 0.02f, 70f), 0f);
                    yield return Seconds(4f);
                    Assert.AreEqual(Reaction.DriveOff, street.LastReaction);
                    Assert.Greater(car.S - at, 5, "and then drives off");
                }
                else Assert.AreEqual(Reaction.Stop, street.LastReaction);
                vitals.Heal(100);
                runner.Traffic.Remove(car.Id);
            }
        }

        [UnityTest, Timeout(400000)]
        public IEnumerator WalkersBeforeTheCarHurryOnAtTheHorn()
        {
            motor.Teleport(new Vector3(-295.6f, 0.02f, 277.7f), 0f);
            var crowdObject = Make("Crowd");
            var crowd = crowdObject.AddComponent<CrowdDirector>();
            crowd.tier = "MINIMAL";
            crowd.focus = motor.transform;
            for (int i = 0; i < 60 * 60 && !(crowd.Running && crowd.DrawnCount > 3); i++) yield return null;
            Assert.IsNull(crowd.Problem, crowd.Problem);
            Assert.Greater(crowd.DrawnCount, 3, "walkers in the street");
            Traffic();
            street.Crowd = () => crowd;
            street.Roll = () => 0.1;
            yield return null;
            var w = crowd.DrawnAt(0);
            Vector3 at = crowd.EngineOf(w);
            street.Honked(at - Vector3.forward * 6f, Vector3.back);
            int away = street.Counts.TryGetValue(Reaction.Hurry, out int n) ? n : 0;
            street.Memory.Clear();
            street.Honked(at - Vector3.forward * 6f, Vector3.forward);
            Assert.Greater(street.Counts.TryGetValue(Reaction.Hurry, out n) ? n - away : 0, 0, "the walker before the car is hurried");
            yield return Until(() => crowd.Dodged > 0, 5f, () => "and runs aside");
        }
    }
}
