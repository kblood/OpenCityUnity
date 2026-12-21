using System.Collections.Generic;
using GameSystems.Missions;
using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.Missions;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane mission-objectives (BACKLOG 23): the follow, eliminate, survive, escape, heat and lose-wanted objectives through the
    /// <see cref="MissionDirector"/> with a scripted cast (the people, the rival car, the stars): how each passes, how each
    /// fails (the target lost, the guard got away, down, busted, time), the HUD lines, the blips and the ring.
    /// </summary>
    public class MissionObjectiveTests
    {
        const double Frame = 1 / 60.0;
        MissionContent content;
        JsPoint me;

        [SetUp] public void Load() => content = MissionContent.Load();

        sealed class Leg : IMissionVehicleLeg
        {
            public bool DrivingNow;
            public double Speed = 5;
            public JsPoint Car;
            public string Refusal(MissionDefinition m) => null;
            public void BeginMission(MissionDefinition m, JsPoint at) => Car = at;
            public void EndMission() { }
            public WorldTarget Target() => new WorldTarget { Id = "vehicle", Position = new WorldPoint(Car.X, Car.Y, Car.Z) };
            public WorldDriving Driving() => DrivingNow ? new WorldDriving { Id = "vehicle", Speed = Speed } : null;
            public VehicleFacts Facts() => new VehicleFacts { Health = 1 };
            public VehicleHud Hud() => default;
        }

        sealed class Cast : IMissionCast
        {
            public CastMember Actor, Car;
            public int Stars;
            public bool Dead, Arrested;
            public readonly List<(string Type, int Index, bool Retry, CastPlaces Places)> Entered = new List<(string, int, bool, CastPlaces)>();
            public readonly List<int> Alarms = new List<int>();
            public int Clears;
            /// <summary>False: an alarm the police never answer (the stars stay where they are).</summary>
            public bool AlarmRaises = true;
            public string Refusal(MissionDefinition mission) => null;
            public void Enter(MissionDefinition mission, ObjectiveDefinition objective, int index, bool retry, CastPlaces places) => Entered.Add((objective.Type, index, retry, places));
            public void Alarm(int stars) { Alarms.Add(stars); if (AlarmRaises) Stars = Mathf.Max(Stars, stars); }
            public void Clear() { Clears++; Actor = default; Car = default; }
            public CastFacts Facts() => new CastFacts { Dead = Dead, Arrested = Arrested, Stars = Stars, Actor = Actor, Car = Car };
        }

        static CastMember Person(JsPoint at, string label) => new CastMember { Spawned = true, Present = true, Alive = true, Position = at, Label = label };
        static JsPoint Off(JsPoint p, double dx, double dz = 0) => new JsPoint(p.X + dx, p.Y, p.Z + dz);

        MissionDirector Start(string id, Leg leg, Cast cast, MissionContent with = null)
        {
            var c = with ?? content;
            me = c.Place(id + "/start");
            var d = new MissionDirector(c, () => me, leg, null, cast);
            Assert.IsTrue(d.Interact());
            Assert.AreEqual(id, d.Mission.Id);
            return d;
        }

        static void Run(MissionDirector d, double seconds, System.Func<bool> until = null)
        {
            for (int i = 0; i < seconds * 60 && (until == null || !until()); i++) d.Tick(Frame);
        }

        /// <summary>Through objective <paramref name="to"/>: each go is walked to, each enter is driven off.</summary>
        void Advance(MissionDirector d, Leg leg, int to)
        {
            while (d.Mission != null && d.ObjectiveIndex < to)
            {
                int at = d.ObjectiveIndex;
                var o = d.Objective;
                if (o.Type == ObjectiveTypes.Enter) leg.DrivingNow = true;
                else if (o.Anchor != null) me = content.Place(o.Anchor);
                Run(d, o.Type == ObjectiveTypes.Survive ? o.Seconds.Value + 1 : 1, () => d.ObjectiveIndex != at);
                Assert.AreNotEqual(at, d.ObjectiveIndex, $"objective {at} ({o.Type}) did not clear");
            }
        }

        [Test]
        public void WithoutACastTheMissionsWithPeopleAreRefused()
        {
            me = content.Place("glass-invoice/start");
            using var d = new MissionDirector(content, () => me, new Leg());
            Assert.AreEqual(NoCast.NoPeople, d.Refusal(content.Catalog.Find("glass-invoice")));
            Assert.AreEqual(NoCast.NoPeople, d.Refusal(content.Catalog.Find("last-address")));
            Assert.IsNull(d.Refusal(content.Catalog.Find("corner-courier")));
            using var cast = new MissionDirector(content, () => me, new Leg(), null, new Cast());
            Assert.IsNull(cast.Refusal(content.Catalog.Find("glass-invoice")));
            Assert.IsNull(cast.Refusal(content.Catalog.Find("last-address")));
        }

        [Test]
        public void TheGuardIsTakenDownAndStaysDownWhenHisBodyIsGone()
        {
            var leg = new Leg(); var cast = new Cast();
            using var d = Start("glass-invoice", leg, cast);
            Advance(d, leg, 1);
            Assert.AreEqual(ObjectiveTypes.Eliminate, d.Objective.Type);
            var (type, index, retry, places) = cast.Entered[cast.Entered.Count - 1];
            Assert.AreEqual(1, index); Assert.IsFalse(retry);
            Assert.AreEqual(content.Place("glass-invoice/1").X, places.At.Value.X, 1e-9);
            var guard = Off(me, 12);
            cast.Actor = Person(guard, "the guard");
            Run(d, 2);
            Assert.AreEqual(1, d.ObjectiveIndex, "alive: not done");
            Assert.IsNull(d.Goal(), "the guard is the goal, not the anchor");
            Assert.AreEqual(guard.X, d.Target(out bool enemy, out bool car).Value.X, 1e-9);
            Assert.IsTrue(enemy); Assert.IsFalse(car);
            var blips = new List<MapBlip>();
            d.Blips(blips);
            Assert.IsTrue(blips.Exists(b => b.Kind == BlipKind.MissionEnemy && System.Math.Abs(b.X - guard.X) < 1e-6));
            // shot: dead, and the crowd takes the body away the next frame; he stays taken down
            cast.Actor.Alive = false;
            d.Tick(Frame);
            cast.Actor.Present = false;
            Run(d, 1, () => d.ObjectiveIndex != 1);
            Assert.AreEqual(2, d.ObjectiveIndex);
            Assert.AreEqual(ObjectiveTypes.Enter, d.Objective.Type);
            Assert.IsFalse(d.Failed);
        }

        [Test]
        public void AFleeingGuardFarEnoughAwayGetsAwayAndJRetries()
        {
            var leg = new Leg(); var cast = new Cast();
            using var d = Start("glass-invoice", leg, cast);
            Advance(d, leg, 1);
            cast.Actor = Person(Off(me, 20), "the guard");
            cast.Actor.Fleeing = true;
            Run(d, 1);
            var m = new HudModel();
            d.Fill(m);
            StringAssert.Contains("The guard is running · 20 m", m.MissionText);
            cast.Actor.Position = Off(me, 120);
            Run(d, 1.5);
            d.Fill(m);
            StringAssert.Contains("The guard is getting away · 120 m", m.MissionText);
            Run(d, 2, () => d.Failed);
            Assert.IsTrue(d.Failed);
            d.Fill(m);
            Assert.AreEqual("Mission failed · The guard got away. · J to retry", m.MissionText);
            Assert.IsNull(d.Target(out _, out _), "no marker on a failed objective");
            Assert.IsTrue(d.Interact());
            Assert.IsFalse(d.Failed);
            Assert.AreEqual(1, d.ObjectiveIndex);
            Assert.IsTrue(cast.Entered[cast.Entered.Count - 1].Retry);
        }

        [Test]
        public void NeriIsFollowedToThePickupCornerInsideTheRing()
        {
            var leg = new Leg(); var cast = new Cast();
            using var d = Start("last-address", leg, cast);
            Advance(d, leg, 1);
            Assert.AreEqual(ObjectiveTypes.Follow, d.Objective.Type);
            var places = cast.Entered[cast.Entered.Count - 1].Places;
            var from = content.Place("last-address/0"); var corner = content.Place("last-address/1");
            Assert.AreEqual(from.Z, places.From.Value.Z, 1e-9);
            Assert.AreEqual(corner.Z, places.Goal.Value.Z, 1e-9);
            cast.Actor = Person(from, "Neri");
            me = Off(from, 4);
            Run(d, 1.5);
            Assert.AreEqual(1, d.ObjectiveIndex, "Neri is not at the corner yet");
            var m = new HudModel();
            d.Fill(m);
            Assert.AreEqual("Follow Neri to the pickup corner. · 89s\nNeri · 4 m", m.MissionText);
            Assert.IsTrue(m.MissionRing); Assert.IsFalse(m.MissionRingEnemy);
            Assert.AreEqual(45, m.MissionRingRadius, 1e-9, "max(45 m, 3 x the 11 m radius)");
            Assert.AreEqual(from.X, m.MissionRingX, 1e-9);
            var blips = new List<MapBlip>();
            d.Blips(blips);
            Assert.IsTrue(blips.Exists(b => b.Kind == BlipKind.MissionTarget));
            Assert.IsFalse(blips.Exists(b => b.Kind == BlipKind.MissionObjective), "Neri is the way, not the corner");
            // she walks to the corner, the player beside her
            cast.Actor.Position = Off(corner, 0.5); cast.Actor.Arrived = true;
            me = Off(corner, 5);
            Run(d, 1, () => d.ObjectiveIndex != 1);
            Assert.AreEqual(2, d.ObjectiveIndex);
        }

        [Test]
        public void NeriLeftOutOfReachIsLost()
        {
            var leg = new Leg(); var cast = new Cast();
            using var d = Start("last-address", leg, cast);
            Advance(d, leg, 1);
            cast.Actor = Person(content.Place("last-address/0"), "Neri");
            me = Off(cast.Actor.Position, 60);
            Run(d, 3.5);
            var m = new HudModel();
            d.Fill(m);
            StringAssert.Contains("Too far from Neri · catch up · 5s", m.MissionText);
            Run(d, 6, () => d.Failed);
            d.Fill(m);
            Assert.AreEqual("Mission failed · You lost Neri. · J to retry", m.MissionText);
        }

        [Test]
        public void AContactTheStreetNeverPlacedMakesTheObjectiveUnavailable()
        {
            var leg = new Leg(); var cast = new Cast();
            using var d = Start("last-address", leg, cast);
            Advance(d, leg, 1);
            Run(d, MissionDirector.CastGraceSeconds - 1);
            Assert.IsFalse(d.Failed, "a moment for the crowd to place her");
            Run(d, 2, () => d.Failed);
            Assert.IsTrue(d.Failed);
            var m = new HudModel();
            d.Fill(m);
            StringAssert.Contains("The mission contact is unavailable.", m.MissionText);
        }

        [Test]
        public void TheHeatSurviveEscapeAndLoseWantedRunToTheRendezvous()
        {
            var leg = new Leg(); var cast = new Cast();
            using var d = Start("last-address", leg, cast);
            Advance(d, leg, 1);
            cast.Actor = Person(content.Place("last-address/1"), "Neri");
            me = Off(content.Place("last-address/1"), 3);
            Run(d, 1, () => d.ObjectiveIndex != 1);
            Advance(d, leg, 3);
            // survive: the alarm raises 2 stars; 25 s alive and free
            Assert.AreEqual(ObjectiveTypes.Survive, d.Objective.Type);
            CollectionAssert.AreEqual(new[] { MissionDirector.AlarmStars }, cast.Alarms);
            Run(d, 1.5);
            var m = new HudModel();
            d.Fill(m);
            Assert.AreEqual("Stay alive while the police close in. · 24s\nWanted · 2 stars", m.MissionText);
            Run(d, 25, () => d.ObjectiveIndex != 3);
            Assert.AreEqual(4, d.ObjectiveIndex);
            Assert.AreEqual(1, cast.Alarms.Count, "heat on retry only on a retry");
            // escape: the rival on the player at the point does not do; far behind does
            Assert.AreEqual(ObjectiveTypes.Escape, d.Objective.Type);
            me = content.Place("last-address/4");
            cast.Car = new CastMember { Spawned = true, Present = true, Alive = true, Position = Off(me, 20), Label = "the rival" };
            Run(d, 1);
            Assert.AreEqual(4, d.ObjectiveIndex);
            d.Fill(m);
            StringAssert.Contains("The rival is on you · 20 m", m.MissionText);
            Assert.IsTrue(m.MissionRing); Assert.IsTrue(m.MissionRingEnemy);
            Assert.AreEqual(52, m.MissionRingRadius, 1e-9);
            d.Target(out bool enemy, out bool car);
            Assert.IsTrue(enemy && car);
            cast.Car.Position = Off(me, 140);
            Run(d, 1, () => d.ObjectiveIndex != 4);
            Assert.AreEqual(5, d.ObjectiveIndex);
            // lose the police: wanted since the survive, clean once the stars are gone
            Assert.AreEqual(ObjectiveTypes.LoseWanted, d.Objective.Type);
            Run(d, 1);
            Assert.AreEqual(5, d.ObjectiveIndex);
            d.Fill(m);
            StringAssert.Contains("Wanted · 2 stars", m.MissionText);
            cast.Stars = 0;
            Run(d, 1, () => d.ObjectiveIndex != 5);
            Assert.AreEqual(6, d.ObjectiveIndex);
            me = content.Place("last-address/6");
            leg.Speed = 0.5;
            Run(d, 1, () => d.Mission == null);
            Assert.IsNull(d.Mission);
            Assert.Greater(d.Wallet, 0);
            Assert.Greater(cast.Clears, 0, "the cast goes with the mission");
        }

        [Test]
        public void LoseWantedNeedsTheStarsFirst()
        {
            // an alarm nobody answers: the player was never wanted, so there is nothing to lose yet
            var leg = new Leg(); var cast = new Cast { AlarmRaises = false };
            using var d = Start("last-address", leg, cast);
            Advance(d, leg, 1);
            cast.Actor = Person(content.Place("last-address/1"), "Neri");
            me = Off(content.Place("last-address/1"), 3);
            Run(d, 1, () => d.ObjectiveIndex != 1);
            Advance(d, leg, 5);
            Assert.AreEqual(ObjectiveTypes.LoseWanted, d.Objective.Type);
            Run(d, 2);
            Assert.AreEqual(5, d.ObjectiveIndex);
            Assert.IsFalse(d.WantedSeen);
            var m = new HudModel();
            d.Fill(m);
            StringAssert.EndsWith("\nWait for the police to notice you", m.MissionText);
            cast.Stars = 1;
            d.Tick(Frame);
            Assert.IsTrue(d.WantedSeen);
            Assert.AreEqual(5, d.ObjectiveIndex);
            cast.Stars = 0;
            Run(d, 1, () => d.ObjectiveIndex != 5);
            Assert.AreEqual(6, d.ObjectiveIndex);
        }

        [Test]
        public void BeingBustedOrDownFailsTheObjective()
        {
            var leg = new Leg(); var cast = new Cast();
            using var d = Start("last-address", leg, cast);
            Advance(d, leg, 1);
            cast.Actor = Person(content.Place("last-address/1"), "Neri");
            me = Off(content.Place("last-address/1"), 3);
            Run(d, 1, () => d.ObjectiveIndex != 1);
            Advance(d, leg, 4);
            Assert.AreEqual(ObjectiveTypes.Escape, d.Objective.Type);
            cast.Arrested = true;
            d.Tick(Frame);
            var m = new HudModel();
            d.Fill(m);
            Assert.AreEqual("Mission failed · You were arrested. · J to retry", m.MissionText);
            // the retry of an escape sounds the alarm again (heat on retry), the wanted seen starts over
            cast.Arrested = false; cast.Stars = 0;
            int alarms = cast.Alarms.Count;
            Assert.IsTrue(d.Interact());
            Assert.AreEqual(alarms + 1, cast.Alarms.Count);
            Assert.IsFalse(d.WantedSeen, "the alarm starts the wanted seen over");
            cast.Dead = true;
            d.Tick(Frame);
            d.Fill(m);
            Assert.AreEqual("Mission failed · You were hospitalized. · J to retry", m.MissionText);
        }

        [Test]
        public void TheEscapeHasATimeLimit()
        {
            var leg = new Leg(); var cast = new Cast();
            using var d = Start("last-address", leg, cast);
            Advance(d, leg, 1);
            cast.Actor = Person(content.Place("last-address/1"), "Neri");
            me = Off(content.Place("last-address/1"), 3);
            Run(d, 1, () => d.ObjectiveIndex != 1);
            Advance(d, leg, 4);
            double limit = d.Objective.Limit.Value;
            Run(d, limit - 1);
            Assert.IsFalse(d.Failed);
            Run(d, 2, () => d.Failed);
            var m = new HudModel();
            d.Fill(m);
            Assert.AreEqual("Mission failed · Time ran out. · J to retry", m.MissionText);
        }

        [Test]
        public void AHeatObjectiveIsMetAtItsStars()
        {
            // the export has no heat objective yet: last-address with its survive made a 3-star heat (no alarm of its own)
            string Text(string name) => Resources.Load<TextAsset>(MissionContent.Folder + name).text;
            string missions = Text("missions");
            const string survive = "\"type\": \"survive\"";
            Assert.AreEqual(1, missions.Split(new[] { survive }, System.StringSplitOptions.None).Length - 1);
            missions = missions.Replace(survive, "\"type\": \"heat\", \"stars\": 3").Replace("\"heat\": true,", "");
            var heat = MissionContent.Parse(missions, Text("mission-places"), Text("mission-routes"), Text("minimap-base"));
            content = heat;
            var leg = new Leg(); var cast = new Cast();
            using var d = Start("last-address", leg, cast, heat);
            Advance(d, leg, 1);
            cast.Actor = Person(heat.Place("last-address/1"), "Neri");
            me = Off(heat.Place("last-address/1"), 3);
            Run(d, 1, () => d.ObjectiveIndex != 1);
            Advance(d, leg, 3);
            Assert.AreEqual(ObjectiveTypes.Heat, d.Objective.Type);
            Assert.IsEmpty(cast.Alarms);
            Assert.IsNull(d.Goal());
            cast.Stars = 2;
            Run(d, 1);
            Assert.AreEqual(3, d.ObjectiveIndex);
            var m = new HudModel();
            d.Fill(m);
            StringAssert.EndsWith("\nWanted 2 / 3 stars", m.MissionText);
            cast.Stars = 3;
            Run(d, 1, () => d.ObjectiveIndex != 3);
            Assert.AreEqual(4, d.ObjectiveIndex);
        }
    }
}
