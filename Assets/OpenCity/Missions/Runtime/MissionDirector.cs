using System;
using System.Collections.Generic;
using System.Globalization;
using GameSystems.Missions;
using GameSystems.PlayerState;
using OpenCity.Hud;
using OpenCity.Player;

namespace OpenCity.Missions
{
    /// <summary>
    /// Plays OpenCity's missions in the Unity client: the host of GameSystems com.gamesystems.missions' <see cref="MissionRunner"/>,
    /// the counterpart of OpenCity src/game/missions/index.js (JS frame throughout: the player's position comes in as x east,
    /// z south). It starts a mission when the player stands within the start radius of its start ring and asks (J), steps the
    /// runner each frame, shows the objective text with the seconds left and the contact's line for 7 s, pays out on the last
    /// objective (repeatable missions pay 35 more per earlier run), and on a failure waits for J to retry the objective from its
    /// checkpoint. Plain C#: the Unity parts (input, markers, HUD) are in <see cref="MissionHost"/>, so the whole flow runs in tests.
    /// <para>The people and the police come from the <see cref="IMissionCast"/> (lane mission-objectives, BACKLOG 23): a follow
    /// objective's contact and its "stay close" ring, an eliminate objective's guard, the rival car of an escape, the alarm of a
    /// heat objective, the wanted stars a heat or lose-wanted objective goes by, and the player down or busted (both fail the
    /// objective). <see cref="ObjectiveWatch"/> (GameSystems missions 0.2.0) loses a follow target left out of reach and lets a
    /// fleeing guard get away.</para>
    /// </summary>
    public sealed class MissionDirector : IDisposable
    {
        public const double DialogueSeconds = 7, ReportSeconds = 6;
        /// <summary>The stars an alarm (a heat objective, a heat-on-retry retry) gives: the browser's store robbery, 2 stars.</summary>
        public const int AlarmStars = 2;
        /// <summary>An actor the cast has not placed yet (the crowd still starting) counts as there this long (s).</summary>
        public const double CastGraceSeconds = 6;

        readonly MissionContent content;
        readonly Func<JsPoint> player;
        readonly MissionRunner runner;
        readonly Dictionary<string, int> completed = new Dictionary<string, int>(StringComparer.Ordinal);
        string failure;
        double reportLeft;
        string report = "";
        bool reportFailed;
        int objectivesEntered;
        readonly ObjectiveWatch watch = new ObjectiveWatch();
        readonly IMissionCheckpoint checkpoint;
        CastFacts facts;
        bool wantedSeen, actorKilled;
        double castWait;

        public IMissionVehicleLeg Vehicles { get; }
        /// <summary>The mission's people and police (a <see cref="NoCast"/> when the game has none).</summary>
        public IMissionCast Cast { get; }
        /// <summary>The pursuit rules of the running objective (lost target, got away), for the HUD and tests.</summary>
        public ObjectiveWatch Watch => watch;
        /// <summary>The cast's facts of the last <see cref="Tick"/>.</summary>
        public CastFacts Facts => facts;
        /// <summary>Whether the player was wanted since the mission began (or since the last alarm): a lose-wanted objective needs it.</summary>
        public bool WantedSeen => wantedSeen;
        /// <summary>The player's wallet the payouts go into (a game passes its own; without one, an empty wallet of the director's).</summary>
        public Wallet Purse { get; }
        /// <summary>The cash in <see cref="Purse"/>.</summary>
        public int Wallet => Purse.Cash;
        /// <summary>Everything the missions paid since the director was made.</summary>
        public int Earned { get; private set; }
        public IReadOnlyDictionary<string, int> Completed => completed;
        public MissionDefinition Mission => runner.Mission;
        public ObjectiveDefinition Objective => runner.Objective;
        public int ObjectiveIndex => runner.ObjectiveIndex;
        public MissionRunState State => runner.State();
        public bool Failed => runner.Mission != null && runner.State().Status == MissionStatus.Failed;
        /// <summary>Why the running objective failed ("You lost Neri.", "Time ran out."), or null.</summary>
        public string FailureReason => Failed ? failure : null;
        /// <summary>The objectives entered since the director was made (retries count), for tests and the smoke's record.</summary>
        public int ObjectivesEntered => objectivesEntered;
        public string LastPassed { get; private set; }
        public int LastPayout { get; private set; }
        /// <summary>After a mission is passed and paid (the mission is over by then): the session's autosave (BACKLOG 29).</summary>
        public event Action<MissionDefinition, int> Passed;
        public double StartRadius => content.Catalog.Rules.StartRadius;
        /// <summary>Missions this build cannot run (<see cref="IMissionVehicleLeg.Refusal"/>) have no ring, blip or prompt: the game
        /// offers only what can be finished. Off (the mission smokes) they show and say why.</summary>
        public bool HideRefused;

        /// <summary>The missions the player is offered.</summary>
        public IEnumerable<MissionDefinition> Offered()
        {
            foreach (var m in content.Catalog.Missions) if (!HideRefused || Refusal(m) == null) yield return m;
        }

        /// <summary>Why <paramref name="mission"/> cannot be played here (its car is not in the build, its people are not), or null.</summary>
        public string Refusal(MissionDefinition mission) => Vehicles.Refusal(mission) ?? Cast.Refusal(mission);

        public MissionDirector(MissionContent content, Func<JsPoint> player, IMissionVehicleLeg vehicles = null, Wallet wallet = null, IMissionCast cast = null)
        {
            Purse = wallet ?? new Wallet(0);
            this.content = content ?? throw new ArgumentNullException(nameof(content));
            this.player = player ?? throw new ArgumentNullException(nameof(player));
            Vehicles = vehicles ?? new NoVehicleLeg();
            Cast = cast ?? new NoCast();
            checkpoint = Cast as IMissionCheckpoint;
            runner = new MissionRunner(new GameSystems.Missions.MissionHost
            {
                World = BuildWorld,
                // The checkpoint: the objectives entered (a token) and the cast's world (the player and the mission car where the
                // objective began), put back on a retry as the browser's vehicles.restoreCheckpoint.
                Capture = () => new Checkpoint(objectivesEntered, checkpoint?.Capture()),
                Restore = point => { if (point is Checkpoint c && c.World != null) checkpoint?.Restore(c.World); },
                Enter = Enter,
                Finish = Finish,
            });
        }

        sealed class Checkpoint
        {
            public readonly int Entered;
            public readonly object World;
            public Checkpoint(int entered, object world) { Entered = entered; World = world; }
        }

        /// <summary>An objective begins or is retried (the browser's enter()): the cast's people, the alarm, the watch.</summary>
        void Enter(ObjectiveDefinition objective, int index, bool retry)
        {
            objectivesEntered++;
            OpenCity.Smoke.StallWatch.Main = $"director: enter {objective.Type} #{index}{(retry ? " retry" : "")}";
            Cast.Clear();
            watch.Reset(objective);
            actorKilled = false;
            castWait = 0;
            var mission = runner.Mission;
            facts = Cast.Facts();
            if (index == 0 && !retry) wantedSeen = facts.Stars > 0;
            var places = new CastPlaces { Player = player() };
            if (objective.Anchor != null) places.At = places.Goal = content.Place(objective.Anchor);
            if (index > 0 && mission.Objectives[index - 1].Anchor != null) places.From = content.Place(mission.Objectives[index - 1].Anchor);
            OpenCity.Smoke.StallWatch.Main = "director: cast enter";
            Cast.Enter(mission, objective, index, retry, places);
            OpenCity.Smoke.StallWatch.Main = "director: entered";
            if (objective.Heat || retry && objective.HeatOnRetry)
            {
                wantedSeen = false;
                Cast.Alarm(AlarmStars);
            }
        }

        public void Dispose() => runner.Dispose();

        static readonly WorldEnemy[] NoEnemies = new WorldEnemy[0];
        readonly WorldEnemy[] oneEnemy = new WorldEnemy[1];

        MissionWorld BuildWorld()
        {
            var objective = runner.Objective;
            var me = player();
            var world = new MissionWorld
            {
                Position = me.ToWorldPoint(),
                Point = objective?.Anchor != null ? content.Place(objective.Anchor).ToWorldPoint() : (WorldPoint?)null,
                Target = Vehicles.Target(),
                Driving = Vehicles.Driving(),
                Stars = facts.Stars,
                WantedSeen = wantedSeen,
                Enemies = NoEnemies,
            };
            if (objective == null) return world;
            switch (objective.Type)
            {
                case ObjectiveTypes.Follow:
                case ObjectiveTypes.Chase:
                {
                    // the browser's target 'actor': the contact; without one, a lead car the cast drives
                    var who = Followed(objective);
                    // arrived (on the walk line nearest the corner, which can be a few metres off the anchor): she is at the point
                    var at = who.Arrived && objective.Anchor != null ? content.Place(objective.Anchor) : who.Position;
                    world.Target = who.Spawned && who.Present ? new WorldTarget { Id = "actor", Position = at.ToWorldPoint() } : null;
                    break;
                }
                case ObjectiveTypes.Escape:
                    world.Target = facts.Car.Spawned && facts.Car.Present ? new WorldTarget { Id = "rival", Position = facts.Car.Position.ToWorldPoint() } : null;
                    break;
                case ObjectiveTypes.Eliminate:
                    if (objective.Actor != null)
                    {
                        oneEnemy[0] = facts.Actor.Spawned && (actorKilled || facts.Actor.Present) ? new WorldEnemy { Alive = !actorKilled && facts.Actor.Alive } : null;
                        world.Enemies = oneEnemy;
                    }
                    break;
            }
            return world;
        }

        /// <summary>Who a follow objective follows: its actor, else the cast's lead car.</summary>
        CastMember Followed(ObjectiveDefinition objective) => objective.Actor != null || !facts.Car.Spawned ? facts.Actor : facts.Car;

        void Finish(MissionDefinition mission)
        {
            completed.TryGetValue(mission.Id, out int count);
            completed[mission.Id] = count + 1;
            int payout = MissionOutcomes.Payout(mission, count);
            Purse.Credit(payout);
            Earned += payout;
            LastPassed = mission.Id;
            LastPayout = payout;
            Vehicles.EndMission();
            Cast.Clear();
            Say($"Mission passed · {mission.Name} · ${payout.ToString("N0", CultureInfo.InvariantCulture)}", false);
            Passed?.Invoke(mission, payout);
        }

        /// <summary>Ends the running mission without pay or failure (a loaded save: the world it ran in is gone). Returns whether one ran.</summary>
        public bool Abandon()
        {
            if (runner.Mission == null) return false;
            runner.Cancel();
            failure = null;
            reportLeft = 0;
            Vehicles.EndMission();
            Cast.Clear();
            return true;
        }

        /// <summary>The story so far from a save: how often each mission was passed (what later payouts go by). Replaces what there was.</summary>
        public void RestorePasses(IEnumerable<KeyValuePair<string, int>> passes)
        {
            completed.Clear();
            if (passes == null) return;
            foreach (var p in passes)
                if (!string.IsNullOrEmpty(p.Key) && p.Value > 0) completed[p.Key] = p.Value;
        }

        void Say(string text, bool bad)
        {
            report = text; reportFailed = bad; reportLeft = ReportSeconds;
        }

        /// <summary>The mission whose start ring the player stands in, or null.</summary>
        public MissionDefinition NearStart()
        {
            if (runner.Mission != null) return null;
            var me = player();
            foreach (var m in Offered())
                if (JsPoint.Distance(me, content.Place(m.Start)) < StartRadius) return m;
            return null;
        }

        /// <summary>The J key: retry a failed objective, or start the mission at the player's feet. Returns whether anything happened.</summary>
        public bool Interact()
        {
            if (Failed)
            {
                if (runner.Retry()) { reportLeft = 0; return true; }
                return false;
            }
            var near = NearStart();
            if (near == null) return false;
            string refusal = Refusal(near);
            if (refusal != null)
            {
                Say($"{near.Name} · {refusal}", true);
                return true;
            }
            Vehicles.BeginMission(near, near.Vehicle != null ? content.Place(near.Vehicle.Anchor) : default);
            reportLeft = 0;
            return runner.Start(near);
        }

        /// <summary>One frame: steps the active objective by <paramref name="dt"/> seconds.</summary>
        public void Tick(double dt)
        {
            if (reportLeft > 0) reportLeft -= dt;
            var m = runner.Mission;
            if (m == null) return;
            facts = Cast.Facts();
            if (facts.Stars > 0) wantedSeen = true;
            bool active = runner.State().Status == MissionStatus.Active;
            string reason = null;
            if (active)
            {
                var o = runner.Objective;
                if (o.Actor != null && facts.Actor.Spawned && !facts.Actor.Alive) actorKilled = true;
                reason = Reason(o, m) ?? WatchReason(o, dt);
            }
            bool wasFailed = Failed;
            runner.Step(dt, reason);
            if (!wasFailed && Failed)
            {
                var s = runner.State();
                failure = s.FailureKind == MissionFailureKind.Timeout ? "Time ran out." : s.Reason;
            }
        }

        /// <summary>The browser's failure rules (MissionOutcomes): down, busted, the car lost or too damaged, the contact gone.</summary>
        string Reason(ObjectiveDefinition objective, MissionDefinition mission)
        {
            var f = new FailureFacts { Dead = facts.Dead, Arrested = facts.Arrested, Vehicle = mission.Vehicle != null, Target = Vehicles.Facts() };
            if (objective.Actor != null)
            {
                var a = facts.Actor;
                // not placed yet (the crowd starting): there for a grace; killed stays killed even once the body is gone
                if (!a.Spawned) f.Person = castWait < CastGraceSeconds ? new ActorFacts { Alive = true } : null;
                else if (actorKilled) f.Person = new ActorFacts { Alive = false };
                else f.Person = a.Present ? new ActorFacts { Alive = a.Alive } : null;
            }
            // a minHealth objective without the car's state is the host's error in the kit (the JS reads it unguarded): a lost car fails first
            if (objective.MinHealth is double min && min != 0 && f.Target == null) return f.Vehicle ? "The mission vehicle was lost." : null;
            return MissionOutcomes.Failure(objective, f);
        }

        /// <summary>The pursuit rules: a follow target left out of reach is lost, a fleeing guard far enough away got away.</summary>
        string WatchReason(ObjectiveDefinition objective, double dt)
        {
            if (objective.Actor != null && !facts.Actor.Spawned) castWait += dt;
            var who = objective.Type == ObjectiveTypes.Follow ? Followed(objective) : objective.Type == ObjectiveTypes.Eliminate ? facts.Actor : default;
            if (!who.Spawned) return watch.Step(dt, null);
            var me = player();
            return watch.Step(dt, new WatchFacts
            {
                Present = who.Present, Alive = who.Alive && !actorKilled, Fleeing = who.Fleeing, Label = who.Label,
                Distance = JsPoint.Distance(me, who.Position),
            });
        }

        /// <summary>
        /// The goal point of the current objective in the JS frame (its anchor, or the mission car for an enter), or null. A follow
        /// objective has none (the contact is the target: <see cref="Target"/>), nor an eliminate one (the guard) or a heat one.
        /// </summary>
        public JsPoint? Goal()
        {
            var o = runner.Objective;
            if (o == null || Failed) return null;
            if (o.Type == ObjectiveTypes.Follow || o.Type == ObjectiveTypes.Chase || o.Type == ObjectiveTypes.Heat) return null;
            if (o.Type == ObjectiveTypes.Eliminate && o.Actor != null) return null;
            if (o.Anchor != null) return content.Place(o.Anchor);
            var t = Vehicles.Target();
            return t?.Position is WorldPoint w ? new JsPoint(w.X, w.Y, w.Z) : (JsPoint?)null;
        }

        /// <summary>Who the objective is about, for the overhead marker and the blip: the contact or lead car to follow (a target),
        /// the guard to take down or the rival car to escape (an enemy). Null when there is none (or not yet, or no longer).</summary>
        public JsPoint? Target(out bool enemy, out bool car)
        {
            enemy = car = false;
            var o = runner.Objective;
            if (o == null || Failed) return null;
            switch (o.Type)
            {
                case ObjectiveTypes.Follow:
                case ObjectiveTypes.Chase:
                {
                    var who = Followed(o);
                    car = o.Actor == null && facts.Car.Spawned;
                    return who.Spawned && who.Present && who.Alive ? who.Position : (JsPoint?)null;
                }
                case ObjectiveTypes.Eliminate:
                    enemy = true;
                    return facts.Actor.Spawned && facts.Actor.Present && facts.Actor.Alive && !actorKilled ? facts.Actor.Position : (JsPoint?)null;
                case ObjectiveTypes.Escape:
                    enemy = car = true;
                    return facts.Car.Spawned && facts.Car.Present && facts.Car.Alive ? facts.Car.Position : (JsPoint?)null;
                default:
                    return null;
            }
        }

        /// <summary>The map blips: every start ring while no mission runs, the objective's goal and its target or enemy while one does.</summary>
        public void Blips(List<MapBlip> into)
        {
            if (runner.Mission == null)
            {
                foreach (var m in Offered())
                {
                    var p = content.Place(m.Start);
                    into.Add(new MapBlip { X = p.X, Z = p.Z, Kind = BlipKind.MissionStart });
                }
                return;
            }
            var goal = Goal();
            if (goal.HasValue) into.Add(new MapBlip { X = goal.Value.X, Z = goal.Value.Z, Kind = BlipKind.MissionObjective });
            var target = Target(out bool enemy, out _);
            if (target.HasValue)
                into.Add(new MapBlip { X = target.Value.X, Z = target.Value.Z, Kind = enemy ? BlipKind.MissionEnemy : BlipKind.MissionTarget, Pulse = watch.Warning > 0 ? (float)watch.Warning : 0f });
        }

        /// <summary>The map's mission ring: a follow objective's "stay close" ring round the contact, an escape objective's reach
        /// round the rival car (its radius). False when there is none.</summary>
        public bool Ring(out JsPoint centre, out double radius, out bool enemy)
        {
            centre = default; radius = 0; enemy = false;
            var o = runner.Objective;
            var target = Target(out bool isEnemy, out _);
            if (o == null || !target.HasValue) return false;
            if (o.Type == ObjectiveTypes.Follow) radius = watch.FollowDistance(o);
            else if (o.Type == ObjectiveTypes.Escape) radius = o.Radius ?? Objectives.DefaultRadius;
            if (radius <= 0) return false;
            centre = target.Value;
            enemy = isEnemy;
            return true;
        }

        /// <summary>The key that starts or retries a mission now (J by default; BACKLOG 76, <see cref="KeyBindings"/>).</summary>
        static string MissionKey
        {
            get
            {
                string l = KeyBindings.Label(Act.Mission);
                return l.Length > 0 ? l : KeyBindings.Unbound;
            }
        }

        /// <summary>The mission box text, as the browser's (src/game/missions/index.js tick).</summary>
        public void Fill(HudModel m)
        {
            m.MissionText = ""; m.Dialogue = ""; m.Report = ""; m.ReportFailed = false;
            m.MissionRing = false; m.MissionRingRadius = 0; m.MissionRingEnemy = false;
            var mission = runner.Mission;
            if (mission != null)
            {
                var state = runner.State();
                var o = runner.Objective;
                if (state.Status == MissionStatus.Failed)
                    m.MissionText = $"Mission failed · {failure} · {MissionKey} to retry";
                else
                {
                    string remaining = o.Limit.HasValue && o.Limit.Value > 0 ? $" · {Math.Ceiling(o.Limit.Value - state.Elapsed).ToString("0", CultureInfo.InvariantCulture)}s"
                        : o.Seconds.HasValue ? $" · {Math.Max(0, Math.Ceiling(o.Seconds.Value - state.Elapsed)).ToString("0", CultureInfo.InvariantCulture)}s" : "";
                    m.MissionText = Text(o) + remaining;
                    string status = Status(o);
                    if (status != null) m.MissionText += "\n" + status;
                    if (state.Elapsed < DialogueSeconds && !string.IsNullOrEmpty(o.Dialogue)) m.Dialogue = o.Dialogue;
                    if (Ring(out var c, out double r, out bool enemy))
                    {
                        m.MissionRing = true; m.MissionRingX = c.X; m.MissionRingZ = c.Z; m.MissionRingRadius = r; m.MissionRingEnemy = enemy;
                    }
                }
                return;
            }
            if (reportLeft > 0) { m.Report = report; m.ReportFailed = reportFailed; return; }
            var near = NearStart();
            if (near == null) return;
            string refusal = Refusal(near);
            m.MissionText = refusal != null ? $"{near.Name} · {refusal}" : $"{MissionKey} · Start mission · {near.Name}";
        }

        /// <summary>The objective's line: the export's text, a heat objective's made up when the export has none.</summary>
        static string Text(ObjectiveDefinition o)
        {
            if (!string.IsNullOrEmpty(o.Text)) return o.Text;
            int stars = (int)Objectives.HeatStars(o);
            return o.Type == ObjectiveTypes.Heat ? (stars == 1 ? "Get the police after you." : $"Raise your wanted level to {stars} stars.")
                : o.Type == ObjectiveTypes.LoseWanted ? "Lose the police." : "";
        }

        static string StarsText(int n) => n == 1 ? "1 star" : n.ToString(CultureInfo.InvariantCulture) + " stars";

        /// <summary>The line under the objective: how far the target is and the catch-up warning, the rival's distance, the stars.</summary>
        string Status(ObjectiveDefinition o)
        {
            var me = player();
            switch (o.Type)
            {
                case ObjectiveTypes.Follow:
                case ObjectiveTypes.Chase:
                {
                    var who = Followed(o);
                    if (!who.Spawned || !who.Present) return null;
                    string name = Capital(Label(who, "the target"));
                    string d = Metres(JsPoint.Distance(me, who.Position));
                    return watch.Left is double left
                        ? $"Too far from {Label(who, "the target")} · catch up · {Math.Ceiling(left).ToString("0", CultureInfo.InvariantCulture)}s"
                        : who.Arrived ? $"{name} is there · {d}" : $"{name} · {d}";
                }
                case ObjectiveTypes.Eliminate:
                {
                    var a = facts.Actor;
                    if (!a.Spawned || !a.Present || !a.Alive || actorKilled) return null;
                    string d = Metres(JsPoint.Distance(me, a.Position));
                    return watch.Left is double left ? $"{Capital(Label(a, "the target"))} is getting away · {d} · {Math.Ceiling(left).ToString("0", CultureInfo.InvariantCulture)}s"
                        : a.Fleeing ? $"{Capital(Label(a, "the target"))} is running · {d}" : null;
                }
                case ObjectiveTypes.Escape:
                {
                    var c = facts.Car;
                    if (!c.Spawned || !c.Present || !c.Alive) return null;
                    double gap = JsPoint.Distance(me, c.Position), reach = o.Radius ?? Objectives.DefaultRadius;
                    return gap <= reach ? $"{Capital(Label(c, "the rival"))} is on you · {Metres(gap)}" : $"{Capital(Label(c, "the rival"))} · {Metres(gap)}";
                }
                case ObjectiveTypes.Heat:
                    return $"Wanted {facts.Stars.ToString(CultureInfo.InvariantCulture)} / {StarsText((int)Objectives.HeatStars(o))}";
                case ObjectiveTypes.LoseWanted:
                    return facts.Stars > 0 ? $"Wanted · {StarsText(facts.Stars)}" : wantedSeen ? null : "Wait for the police to notice you";
                case ObjectiveTypes.Survive:
                    return facts.Stars > 0 ? $"Wanted · {StarsText(facts.Stars)}" : null;
                default:
                    return null;
            }
        }

        static string Label(CastMember who, string fallback) => string.IsNullOrEmpty(who.Label) ? fallback : who.Label;
        static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        static string Metres(double d) => Math.Round(d).ToString("0", CultureInfo.InvariantCulture) + " m";
    }
}
