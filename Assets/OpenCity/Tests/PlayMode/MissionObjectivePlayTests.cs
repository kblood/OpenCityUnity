using System.Collections;
using System.Collections.Generic;
using GameSystems.HitReact;
using GameSystems.Missions;
using GameSystems.Wanted;
using NUnit.Framework;
using OpenCity.Combat;
using OpenCity.Crowd;
using OpenCity.Missions;
using OpenCity.Player;
using OpenCity.Session;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane mission-objectives (BACKLOG 23): the session's cast (<see cref="SessionCast"/>) with the real crowd and a real wanted
    /// level on a flat floor, game time at 60 frames a second, the director stepped each frame. Last Address's contact walks to the
    /// pickup corner and is followed; Glass Invoice's guard holds his post, runs when told to, and taken down passes the eliminate;
    /// the survive's alarm makes the player wanted and the lose-the-police passes once the stars are gone.
    /// </summary>
    public class MissionObjectivePlayTests
    {
        GameObject ground, cameraObject, player, crowdObject, castObject;
        PlayerMotor motor;
        CrowdDirector crowd;
        CrowdDamage harm;
        SessionCast cast;
        WantedLevel level;
        MissionContent content;
        MissionDirector director;
        Leg leg;

        sealed class Leg : IMissionVehicleLeg
        {
            public bool DrivingNow;
            public JsPoint Car;
            public string Refusal(MissionDefinition m) => null;
            public void BeginMission(MissionDefinition m, JsPoint at) => Car = at;
            public void EndMission() { }
            public WorldTarget Target() => new WorldTarget { Id = "vehicle", Position = new WorldPoint(Car.X, Car.Y, Car.Z) };
            public WorldDriving Driving() => DrivingNow ? new WorldDriving { Id = "vehicle", Speed = 0.5 } : null;
            public VehicleFacts Facts() => new VehicleFacts { Health = 1 };
            public VehicleHud Hud() => default;
        }

        [UnitySetUp]
        public IEnumerator Scene()
        {
            Time.captureFramerate = 60;
            content = MissionContent.Load();
            ground = new GameObject("Ground");
            var box = ground.AddComponent<BoxCollider>();
            box.size = new Vector3(2000f, 2f, 2000f);
            box.center = new Vector3(-300f, -1f, 280f);
            cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraObject.AddComponent<Camera>();
            player = Object.Instantiate(Resources.Load<GameObject>(PlayerRoute.PrefabResource), Engine(content.Place("last-address/start")), Quaternion.identity);
            foreach (var t in player.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 2;
            motor = player.GetComponent<PlayerMotor>();
            level = new WantedLevel();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            Time.captureFramerate = 0;
            director?.Dispose();
            director = null;
            foreach (var o in new[] { castObject, crowdObject, player, cameraObject, ground }) if (o != null) Object.Destroy(o);
            yield return null;
        }

        static Vector3 Engine(JsPoint p) => new Vector3((float)-p.X, 0.02f, (float)p.Z);
        JsPoint Me { get { var p = player.transform.position; return new JsPoint(-p.x, p.y, p.z); } }
        void Put(JsPoint p) => motor.Teleport(Engine(p), 0f);
        static JsPoint Off(JsPoint p, double dx, double dz = 0) => new JsPoint(p.X + dx, p.Y, p.Z + dz);

        /// <summary>The crowd round the player (its near walkers as rigs), the cast on it and the director.</summary>
        IEnumerator Start(string id)
        {
            Put(content.Place(id + "/start"));
            crowdObject = new GameObject("Crowd");
            crowd = crowdObject.AddComponent<CrowdDirector>();
            crowd.focus = player.transform;
            harm = crowdObject.AddComponent<CrowdDamage>();
            // the city loads on a worker (real time), so the wait is on the clock rather than the captured frames
            float until = Time.realtimeSinceStartup + 180f;
            while (Time.realtimeSinceStartup < until && !(crowd.Running && crowd.Rigs != null && crowd.Rigs.Ready && crowd.Ticks >= 3 && crowd.DrawnCount > 0))
            {
                yield return null;
                if (crowd.Rigs != null && crowd.Rigs.NearCull)
                {
                    crowd.Rigs.NearCull = false;
                    foreach (var r in crowd.Rigs.All) r.NearCull = false;
                }
            }
            Assert.IsNull(crowd.Problem, crowd.Problem);
            Assert.IsTrue(crowd.Running, "the crowd runs");
            Assert.Greater(crowd.DrawnCount, 0, "the crowd has ticked");
            castObject = new GameObject("Cast");
            cast = SessionCast.Create(castObject, () => crowd);
            cast.Feet = () => player.transform.position;
            cast.Wanted = () => level;
            leg = new Leg();
            director = new MissionDirector(content, () => Me, leg, null, cast);
            Assert.IsTrue(director.Interact(), "J at the ring");
            Assert.AreEqual(id, director.Mission.Id);
        }

        /// <summary>Frames with the director stepped, up to <paramref name="seconds"/> of game time or until <paramref name="done"/>; as fast as
        /// they come when the crowd has no part in what is waited for.</summary>
        IEnumerator Run(float seconds, System.Func<bool> done = null, bool crowdPace = true)
        {
            for (int i = 0; i < seconds * 60 && (done == null || !done()); i++)
            {
                // at about the real 60 Hz: the crowd's worker runs on the clock, the captured frames do not wait for it
                float frame = Time.realtimeSinceStartup;
                yield return null;
                int left = (int)((frame + 1f / 60f - Time.realtimeSinceStartup) * 1000f);
                if (crowdPace && left > 0) System.Threading.Thread.Sleep(left);
                director.Tick(Time.deltaTime);
            }
        }

        IEnumerator Placed(string who)
        {
            yield return Run(10f, () => director.Facts.Actor.Spawned && director.Facts.Actor.Present || director.Failed);
            var w = cast.Walkers;
            string why = $"{director.FailureReason}; walkers {w.Count}, posted {w.Posted}, stepped {w.Stepped}, miss {w.Miss}, crowd running {crowd.Running}, drawn {crowd.DrawnCount}";
            Assert.IsFalse(director.Failed, why);
            Assert.IsTrue(director.Facts.Actor.Present, $"the crowd placed {who}: {why}");
        }

        /// <summary>Last Address up to its follow, followed to the corner.</summary>
        IEnumerator FollowNeri()
        {
            yield return Start("last-address");
            yield return Run(2f, () => director.ObjectiveIndex != 0);
            Assert.AreEqual(ObjectiveTypes.Follow, director.Objective.Type);
            yield return Placed("Neri");
            Assert.AreEqual("Neri", director.Facts.Actor.Label);
            var from = director.Facts.Actor.Position;
            var corner = content.Place("last-address/1");
            // the player waits by the corner: she walks the 13 m to it
            Put(Off(corner, 4, 2));
            double walked = 0;
            yield return Run(40f, () =>
            {
                walked = System.Math.Max(walked, JsPoint.Distance(from, director.Facts.Actor.Position));
                return director.ObjectiveIndex != 1 || director.Failed;
            });
            Assert.IsFalse(director.Failed, director.FailureReason);
            Assert.AreEqual(2, director.ObjectiveIndex, "followed to the corner");
            Assert.Greater(walked, 6, "Neri walked to the corner");
            Assert.AreEqual(ObjectiveTypes.Enter, director.Objective.Type);
            Assert.IsFalse(director.Facts.Actor.Spawned, "she is let go with the objective");
        }

        [UnityTest]
        public IEnumerator TheGuardHoldsHisPostRunsAndIsTakenDown()
        {
            yield return Start("glass-invoice");
            var post = content.Place("glass-invoice/0");
            Put(Off(post, 7, -5));
            yield return Run(3f, () => director.ObjectiveIndex != 0);
            Assert.AreEqual(ObjectiveTypes.Eliminate, director.Objective.Type);
            yield return Placed("the guard");
            yield return Run(2f);
            var guard = director.Facts.Actor;
            Assert.IsTrue(guard.Alive);
            Assert.Less(JsPoint.Distance(guard.Position, post), 6, "he stands his post");
            Assert.IsNotNull(director.Target(out bool enemy, out _));
            Assert.IsTrue(enemy);
            // a gun on him: he runs
            cast.Walkers.RunFrom(cast.Actor, true);
            yield return Run(2f, () => director.Facts.Actor.Fleeing);
            Assert.IsTrue(director.Facts.Actor.Fleeing, "he runs from the player");
            // taken down where he is
            Assert.IsTrue(cast.Walkers.State(cast.Actor, out var st));
            Assert.IsTrue(CrowdVictims.Parse(st.Id, out int slot, out int generation), st.Id);
            var hits = new List<PersonHit>();
            Vector3 at = new Vector3((float)-st.X, 1.1f, (float)st.Z);
            for (int tries = 0; tries < 30 && !hits.Exists(h => h.Id == slot && h.Generation == generation); tries++)
            {
                hits.Clear();
                Put(Off(new JsPoint(st.X, 0, st.Z), 4));
                yield return Run(0.1f);
                cast.Walkers.State(cast.Actor, out st);
                at = new Vector3((float)-st.X, 1.1f, (float)st.Z);
                harm.Near(at, 2.5f, hits);
            }
            var hit = hits.Find(h => h.Id == slot && h.Generation == generation);
            Assert.AreEqual(slot, hit.Id, "the guard is among the people near him");
            harm.Hurt(hit, 500, Vector3.forward, 3f, HitCause.Shot, true);
            yield return Run(3f, () => director.ObjectiveIndex != 1 || director.Failed);
            Assert.IsFalse(director.Failed, director.FailureReason);
            Assert.AreEqual(ObjectiveTypes.Enter, director.Objective.Type, "the guard down passes the eliminate");
        }

        /// <summary>Neri walks to the corner and is followed, then the alarm and the escape: one play, as the walk alone took half of it.</summary>
        [UnityTest]
        public IEnumerator TheAlarmMakesHimWantedAndLosingTheStarsPasses()
        {
            yield return FollowNeri();
            leg.DrivingNow = true;
            yield return Run(2f, () => director.ObjectiveIndex != 2);
            Assert.AreEqual(ObjectiveTypes.Survive, director.Objective.Type);
            Assert.GreaterOrEqual(level.Stars, MissionDirector.AlarmStars, "the survive's alarm: a store robbery reported");
            yield return Run(30f, () => director.ObjectiveIndex != 3 || director.Failed, false);
            Assert.IsFalse(director.Failed, director.FailureReason);
            Assert.AreEqual(ObjectiveTypes.Escape, director.Objective.Type);
            // no traffic: no rival; at the point it is escaped
            Put(content.Place("last-address/4"));
            yield return Run(3f, () => director.ObjectiveIndex != 4, false);
            Assert.AreEqual(ObjectiveTypes.LoseWanted, director.Objective.Type);
            yield return Run(2f, null, false);
            Assert.AreEqual(ObjectiveTypes.LoseWanted, director.Objective.Type, "still wanted");
            Assert.IsTrue(director.WantedSeen);
            level.Clear();
            yield return Run(2f, () => director.ObjectiveIndex != 5, false);
            Assert.AreEqual(ObjectiveTypes.Deliver, director.Objective.Type, "the police lost");
        }
    }
}
