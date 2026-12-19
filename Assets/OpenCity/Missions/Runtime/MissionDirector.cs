using System;
using System.Collections.Generic;
using System.Globalization;
using GameSystems.Missions;
using GameSystems.PlayerState;
using OpenCity.Hud;

namespace OpenCity.Missions
{
    /// <summary>
    /// Plays OpenCity's missions in the Unity client: the host of GameSystems com.gamesystems.missions' <see cref="MissionRunner"/>,
    /// the counterpart of OpenCity src/game/missions/index.js (JS frame throughout: the player's position comes in as x east,
    /// z south). It starts a mission when the player stands within the start radius of its start ring and asks (J), steps the
    /// runner each frame, shows the objective text with the seconds left and the contact's line for 7 s, pays out on the last
    /// objective (repeatable missions pay 35 more per earlier run), and on a failure waits for J to retry the objective from its
    /// checkpoint. Plain C#: the Unity parts (input, markers, HUD) are in <see cref="MissionHost"/>, so the whole flow runs in tests.
    /// </summary>
    public sealed class MissionDirector : IDisposable
    {
        public const double DialogueSeconds = 7, ReportSeconds = 6;

        readonly MissionContent content;
        readonly Func<JsPoint> player;
        readonly MissionRunner runner;
        readonly Dictionary<string, int> completed = new Dictionary<string, int>(StringComparer.Ordinal);
        string failure;
        double reportLeft;
        string report = "";
        bool reportFailed;
        int objectivesEntered;

        public IMissionVehicleLeg Vehicles { get; }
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
            foreach (var m in content.Catalog.Missions) if (!HideRefused || Vehicles.Refusal(m) == null) yield return m;
        }

        public MissionDirector(MissionContent content, Func<JsPoint> player, IMissionVehicleLeg vehicles = null, Wallet wallet = null)
        {
            Purse = wallet ?? new Wallet(0);
            this.content = content ?? throw new ArgumentNullException(nameof(content));
            this.player = player ?? throw new ArgumentNullException(nameof(player));
            Vehicles = vehicles ?? new NoVehicleLeg();
            runner = new MissionRunner(new GameSystems.Missions.MissionHost
            {
                World = BuildWorld,
                // Nothing in the world changes between an objective's start and a retry (no actors yet), so the checkpoint is a token.
                Capture = () => objectivesEntered,
                Restore = _ => { },
                Enter = (objective, index, retry) => objectivesEntered++,
                Finish = Finish,
            });
        }

        public void Dispose() => runner.Dispose();

        MissionWorld BuildWorld()
        {
            var objective = runner.Objective;
            var me = player();
            return new MissionWorld
            {
                Position = me.ToWorldPoint(),
                Point = objective?.Anchor != null ? content.Place(objective.Anchor).ToWorldPoint() : (WorldPoint?)null,
                Target = Vehicles.Target(),
                Driving = Vehicles.Driving(),
            };
        }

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
            string refusal = Vehicles.Refusal(near);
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
            var facts = new FailureFacts { Vehicle = m.Vehicle != null, Target = Vehicles.Facts() };
            string reason = runner.State().Status == MissionStatus.Active ? Reason(runner.Objective, facts) : null;
            bool wasFailed = Failed;
            runner.Step(dt, reason);
            if (!wasFailed && Failed)
            {
                var s = runner.State();
                failure = s.FailureKind == MissionFailureKind.Timeout ? "Time ran out." : s.Reason;
            }
        }

        static string Reason(ObjectiveDefinition objective, FailureFacts facts)
        {
            if (objective.Actor != null) facts.Person = new ActorFacts { Alive = true };
            return MissionOutcomes.Failure(objective, facts);
        }

        /// <summary>The goal point of the current objective in the JS frame (its anchor, or the mission car for an enter), or null.</summary>
        public JsPoint? Goal()
        {
            var o = runner.Objective;
            if (o == null) return null;
            if (o.Anchor != null) return content.Place(o.Anchor);
            var t = Vehicles.Target();
            return t?.Position is WorldPoint w ? new JsPoint(w.X, w.Y, w.Z) : (JsPoint?)null;
        }

        /// <summary>The map blips: every start ring while no mission runs, the objective's goal while one does.</summary>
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
        }

        /// <summary>The mission box text, as the browser's (src/game/missions/index.js tick).</summary>
        public void Fill(HudModel m)
        {
            m.MissionText = ""; m.Dialogue = ""; m.Report = ""; m.ReportFailed = false;
            var mission = runner.Mission;
            if (mission != null)
            {
                var state = runner.State();
                var o = runner.Objective;
                if (state.Status == MissionStatus.Failed)
                    m.MissionText = $"Mission failed · {failure} · J to retry";
                else
                {
                    string remaining = o.Limit.HasValue && o.Limit.Value > 0 ? $" · {Math.Ceiling(o.Limit.Value - state.Elapsed).ToString("0", CultureInfo.InvariantCulture)}s"
                        : o.Seconds.HasValue ? $" · {Math.Max(0, Math.Ceiling(o.Seconds.Value - state.Elapsed)).ToString("0", CultureInfo.InvariantCulture)}s" : "";
                    m.MissionText = o.Text + remaining;
                    if (state.Elapsed < DialogueSeconds && !string.IsNullOrEmpty(o.Dialogue)) m.Dialogue = o.Dialogue;
                }
                return;
            }
            if (reportLeft > 0) { m.Report = report; m.ReportFailed = reportFailed; return; }
            var near = NearStart();
            if (near == null) return;
            string refusal = Vehicles.Refusal(near);
            m.MissionText = refusal != null ? $"{near.Name} · {refusal}" : $"J · Start mission · {near.Name}";
        }
    }
}
