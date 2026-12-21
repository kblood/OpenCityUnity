// CrimeReporter: the player's crimes, who saw them, and the wanted level (BACKLOG 16 + 17). The rules and numbers are the browser
// build's (src/game/city/life.js crime(), witnesses(), officerReports(); src/systems/wanted/index.js), kept engine-free in GameSystems
// com.gamesystems.wanted (WantedLevel); this is the Unity side:
//  - Other systems call Report / Carjack / Gunfire / Hit at the moment of the crime, in engine coordinates.
//  - Witnesses: police units within 33 m with a line of sight (official, 0.32 s), then the victim of a crime against them (a
//    pulled-out driver) when it happened within 5 m of the player, then people of the crowd within 30 m with a line of sight from
//    their eyes (1.55 m) to the crime (1.15 m up), nearest first. A gunshot is heard instead: by anyone within its loudness (half
//    of it through a wall: the browser's hearing model is not ported).
//  - Staged calls (lane witness-stop, owner: "there must be a chance to stop the police being called"): the first two who can
//    report call it in (WantedLevel.MaxCallers); each reacts first (startled, runs a few steps, or ducks with a gun out), then takes
//    the phone out, then talks: about 6-12 s in all by crime and distance (WitnessRules.Staged), the pulled-out driver 5-8 s. The
//    first call through counts, a later one adds a little heat. A couple of the others who saw it point at it for a moment.
//  - Stopping a call: walk up within 4 m and press E (pad B), or aim a gun at the caller (15 m): they drop the phone and run, or
//    duck with a gun on them; a gun pointed at someone is itself a smaller crime (menacing) the others may report. A caller hit or
//    killed (Hit, called by the damage to people) makes no call, but the hit is a new crime for everyone else. A caller still
//    reacting who loses sight of the player for 0.5 s makes no call; once the phone is out the call goes through. Official calls
//    (the police saw it) are never stopped.
//  - Lane polish-1: "E  Stop call" shows (Prompt) within reach of a caller while the player may press it (CanInteract: on foot,
//    outside the pause menu); E / B does nothing otherwise. Shooting from cover: a round that hits someone is seen by those who
//    see the victim; one of them who cannot see the shooter still calls it in when they heard the shot (within its loudness, half of
//    it through a wall), but the call is slower (they explain what they heard: WitnessRules.Staged heard, plus BlindTalkExtra) and,
//    when nobody saw the shooter, describes no car and no heading. Such a caller loses the player only when he moves BlindMove m
//    from where he fired before the phone is out (or comes into view: then the usual sight rule).
//  - The call goes through at the end of the talk if the caller is still there (the crowd slot is the same person): the heat is
//    added, the stars follow. Each frame WantedLevel.Tick sees the player (position, vehicle described) and the police units in Units.
//  - Calls (each frame: who, where, stage, progress) for the phone markers, the minimap and the HUD's "Witness calling" bar.
//  - Frames: the wanted level works in the browser frame (x mirrored, like the crowd and the traffic: Js), unmoved by the floating origin.
//  - Saves nothing (saves are minimal).
//  - Lane polish-4: clearing the wanted level stops the calls still in progress (CallStop.Other: the caller puts the phone away and
//    walks on), so a call about a crime before the clear never lands after it and gives a star again: NewLevel wires the stars
//    cooling to nothing (the kit's escape forgets all but the calls), ClearWanted is the respray out of sight, busted, the hospital
//    and a load (the kit's Clear drops them without a word). A call taken after the clear, for a new crime, goes through.
// For the police lane: Level (stars, state, last sighting, description, heading, search radius, every event), LastSeenEngine, and Units
// for its cars and officers to sight the player.
// Lane police-perception: the level runs in its knowledge mode (WantedLevel.Knowledge): a report sends the police to the place, only
// the police's own perception (OpenCity.Session.PolicePerception) identifies the player, the description holds his car and his
// clothes (Look, the outfit id), and Committed tells the perception what happened where (an officer who sees it identifies him).

using System;
using System.Collections.Generic;
using GameSystems.Wanted;
using OpenCity.City;
using OpenCity.Tiers;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Wanted
{
    /// <summary>Reports the player's crimes and keeps the wanted level (see the note at the top of this file).</summary>
    [DefaultExecutionOrder(150)]
    [DisallowMultipleComponent]
    public sealed class CrimeReporter : MonoBehaviour
    {
        /// <summary>The real city's police ranges against the browser's 48 m legacy blocks (src/game/city/real-city.js policeScale).</summary>
        public const double RealCityRangeScale = 2.2;
        /// <summary>A caller keeps talking this long after the call goes through (s).</summary>
        public const float TalkSeconds = 2.5f;
        /// <summary>Other witnesses who point at the crime for a moment (besides the callers).</summary>
        public const int Pointers = 2;
        /// <summary>Witnesses of one crime who call it in (the first call through counts).</summary>
        public const int Callers = 2;
        /// <summary>The player stops a call by pressing the interact key this close to the caller (m, flat).</summary>
        public const float InteractRange = 4f;
        /// <summary>A gun aimed at a caller this close (m, flat from the player) and passing this near their chest (m) stops the call.</summary>
        public const float AimRange = 15f, AimWidth = 0.85f;
        /// <summary>A witness still reacting farther from the player than this (m) has lost them (besides a blocked line of sight).</summary>
        public const float SightRange = 45f;
        public const string VictimPrefix = "victim:";
        /// <summary>The prompt within <see cref="InteractRange"/> of a caller (lane polish-1).</summary>
        public const string StopCallPrompt = "E  Stop call";
        /// <summary>A hit within this long of the player's last shot (s) is that shot's: heard by those within its loudness.</summary>
        public const float ShotHitWindow = 1f;
        /// <summary>A caller who saw the victim fall but not the shooter: the extra talk (s), and how far (m, flat) the player may move
        /// from where he fired before such a caller, still reacting, has lost him.</summary>
        public const float BlindTalkExtra = 1.5f, BlindMove = 12f;

        public static CrimeReporter Active { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active = null;

        /// <summary>Someone of the crowd who may have seen or heard a crime.</summary>
        public struct Candidate
        {
            /// <summary>Who it is for the crowd (stable while they are that person).</summary>
            public string Id;
            public Vector3 Feet;
            /// <summary>An officer on foot among the crowd: calls at once.</summary>
            public bool Guard;
            public object Tag;
            /// <summary>Set by the reporter: they saw the victim fall but not the shooter, who stood at <see cref="ShooterAt"/> (lane polish-1).</summary>
            public bool Blind;
            public Vector3 ShooterAt;
        }

        /// <summary>Optional for <see cref="IWitnesses"/>: where a witness's head is now (the call marker sits just above it).</summary>
        public interface IWitnessHeads
        {
            /// <summary>The head bone of <paramref name="who"/> as drawn now; false when they are not drawn as a rig.</summary>
            bool Head(Candidate who, out Vector3 head);
        }

        /// <summary>The people who can witness crimes (the session's crowd, a test's stand-ins).</summary>
        public interface IWitnesses
        {
            /// <summary>The people within <paramref name="radius"/> m of <paramref name="at"/>, nearest first.</summary>
            void Near(Vector3 at, float radius, List<Candidate> into);
            /// <summary>Whether a witness taken from <see cref="Near"/> can still make their call (the same person, about).</summary>
            bool Valid(Candidate who);
            /// <summary><paramref name="who"/> saw the crime at <paramref name="crime"/>: with <paramref name="phone"/> they react for
            /// <paramref name="call"/>.React s (run a few steps, or duck with <paramref name="gunOut"/>), take the phone out and call
            /// (the stages from now); without, they only point at it for a moment.</summary>
            void Calling(Candidate who, Vector3 crime, CallTimeline call, bool phone, bool gunOut);
            /// <summary>Where <paramref name="who"/> stands now (they move while reacting); false when unknown.</summary>
            bool Where(Candidate who, out Vector3 feet);
            /// <summary><paramref name="who"/>'s call was stopped for <paramref name="why"/>: the phone goes, they run from
            /// <paramref name="from"/> or, with <paramref name="cower"/>, stay down.</summary>
            void Stopped(Candidate who, Vector3 from, CallStop why, bool cower);
            /// <summary>The victim <paramref name="victim"/> of a crime at <paramref name="at"/> once they are among the people (the
            /// driver pulled out of his car joins the crowd a moment later); false while not (yet).</summary>
            bool Victim(string victim, Vector3 at, out Candidate who);
        }

        /// <summary>A call being made now, as the markers and the HUD show it.</summary>
        public struct CallView
        {
            public string Id;
            /// <summary>The caller's feet (engine) when <see cref="Located"/>.</summary>
            public Vector3 Feet;
            public bool Located, Official, FollowUp;
            public CallStage Stage;
            /// <summary>0 at the crime, 1 when the call goes through.</summary>
            public float Progress;
            public float SecondsLeft;
            /// <summary>The caller (when <see cref="Located"/>): for <see cref="CallerHead"/>.</summary>
            public Candidate Caller;
            /// <summary>They saw the victim fall but not the shooter.</summary>
            public bool Blind;
        }

        public IWitnesses Witnesses;
        /// <summary>The player's root (it moves with what the player drives); its hierarchy never blocks a line of sight.</summary>
        public Transform Player;
        /// <summary>The vehicle the player is in now, described (null on foot).</summary>
        public Func<VehicleDescription> Vehicle;
        /// <summary>Where the player is heading (radians in the browser frame, atan2(x, z)), null when standing.</summary>
        public Func<double?> Heading;
        /// <summary>What the player wears (an outfit id, part of the description); null: nothing to tell.</summary>
        public Func<string> Look;
        /// <summary>A crime was committed: its kind, where (engine) and whether the player was seen doing it (lane police-perception).</summary>
        public event Action<string, Vector3, bool> Committed;
        /// <summary>Police who may see the player, filled by the police each frame (browser frame); empty until there are police.</summary>
        public readonly List<WantedUnit> Units = new List<WantedUnit>();
        /// <summary>Whether a unit sees a point (null: a line of sight from 1.55 m above the unit to 1.15 m above the point).</summary>
        public Func<WantedUnit, WantedPoint, bool> UnitSees;
        /// <summary>The interact key pressed this frame (null: E or the pad's B; tests set their own).</summary>
        public Func<bool> Interact;
        /// <summary>Whether the interact key may stop a call now (null: always): on foot, not in a menu (the session's).</summary>
        public Func<bool> CanInteract;
        /// <summary>The player's aim while a gun is up (from the camera through the crosshair), null otherwise.</summary>
        public Func<Ray?> Aim;
        /// <summary>The player has a gun out (witnesses duck instead of running).</summary>
        public Func<bool> GunOut;
        /// <summary>Seed of the witnesses' delays.</summary>
        public int Seed = 7001;

        public WantedLevel Level { get; private set; }
        /// <summary>Crimes reported to the level (a witness took each in) and crimes nobody saw (a report already being made is neither).</summary>
        public int Witnessed { get; private set; }
        public int Unwitnessed { get; private set; }
        /// <summary>The last crime's place, kind and the witnesses it had (for logs and tests).</summary>
        public Vector3 LastCrimeAt { get; private set; }
        public string LastCrime { get; private set; }
        public readonly List<Witness> LastWitnesses = new List<Witness>();
        /// <summary>The first caller of the last crime that had one, and every caller of it.</summary>
        public Witness LastCaller { get; private set; }
        public readonly List<Witness> LastCallers = new List<Witness>();
        /// <summary>The calls being made now (refreshed every frame after the level's step).</summary>
        public readonly List<CallView> Calls = new List<CallView>();
        /// <summary>Calls the player stopped (threat, hit) and calls dropped because the caller lost sight of them.</summary>
        public int Threatened { get; private set; }
        public int HitCallers { get; private set; }
        public int LostSight { get; private set; }
        /// <summary>The last stopped call: when (game time), why and where the caller stood.</summary>
        public float LastStopTime { get; private set; } = float.NegativeInfinity;
        public CallStop LastStop { get; private set; }
        public Vector3 LastStopAt { get; private set; }

        System.Random rng;
        readonly List<Candidate> near = new List<Candidate>();
        readonly List<Witness> list = new List<Witness>();
        readonly List<CallInfo> infos = new List<CallInfo>();
        readonly WantedObservation seen = new WantedObservation();
        /// <summary>Victims who joined the crowd while their call goes on (victim id to who they are now).</summary>
        readonly Dictionary<string, Candidate> victims = new Dictionary<string, Candidate>();
        Vector3 crimeAt;
        bool menacing;
        /// <summary>The player's last shot: when (game time), where from, how far it was heard (m).</summary>
        float shotTime = float.NegativeInfinity, shotLoudness;
        Vector3 shotAt;
        /// <summary>Callers of the last crime who saw the victim fall but not the shooter (lane polish-1).</summary>
        public int LastBlindCallers { get; private set; }

        void Awake()
        {
            // lane police-perception: what the police know (tests may switch it off for the browser's rules)
            Level = NewLevel();
            rng = new System.Random(Seed);
            Level.ReportPending += OnPending;
            Level.CallStopped += OnStopped;
            Active = this;
            seen.Units = Units;
            seen.ValidWitness = ValidWitness;
            seen.WitnessSees = WitnessSees;
            seen.Visible = (u, p) => UnitSees != null ? UnitSees(u, p) : LineOfSight(Engine(u.Position) + Vector3.up * (float)WitnessRules.EyeHeight, Engine(p) + Vector3.up * (float)WitnessRules.TargetHeight);
        }

        void OnDestroy()
        {
            if (Active == this) Active = null;
        }

        /// <summary>Restarts the witnesses' delays from <paramref name="seed"/> (tests).</summary>
        public void Reseed(int seed) { Seed = seed; rng = new System.Random(seed); }

        // ---- clearing (lane polish-4) ---------------------------------------------------------------------------------------------

        /// <summary>The session's wanted level: the real city's ranges, <see cref="Callers"/> callers a crime, knowledge mode, and the
        /// stars cooling to nothing (<see cref="WantedLevel.Escaped"/>) stop the calls still in progress.</summary>
        public static WantedLevel NewLevel()
        {
            var level = new WantedLevel(rangeScale: RealCityRangeScale) { MaxCallers = Callers, Knowledge = true };
            level.Escaped += () => CancelCalls(level);
            return level;
        }

        /// <summary>Stops every civilian call in progress on <paramref name="level"/> (<see cref="CallStop.Other"/>: the caller puts the
        /// phone away and walks on); official ones are the level's (its Clear drops them). A call taken after this goes through as
        /// usual. Returns how many callers were stopped.</summary>
        public static int CancelCalls(WantedLevel level)
        {
            if (level == null || level.PendingCount == 0) return 0;
            var calls = new List<CallInfo>();
            level.Calls(calls);
            int stopped = 0;
            foreach (var c in calls) if (level.Cancel(c.Witness.Id, CallStop.Other)) stopped++;
            return stopped;
        }

        /// <summary>The wanted level cleared at once (a respray out of sight, busted, the hospital, a load): the calls in progress are
        /// stopped first so their callers are told, then everything is forgotten (<see cref="WantedLevel.Clear"/>).</summary>
        public static void ClearWanted(WantedLevel level)
        {
            if (level == null) return;
            CancelCalls(level);
            level.Clear();
        }

        /// <summary><see cref="ClearWanted(WantedLevel)"/> on this reporter's level.</summary>
        public void ClearWanted() => ClearWanted(Level);

        // ---- frames ---------------------------------------------------------------------------------------------------------------

        /// <summary>An engine position in the browser frame (x mirrored, the floating origin taken out).</summary>
        public static WantedPoint Js(Vector3 engine)
        {
            double x = engine.x, y = engine.y, z = engine.z;
            if (FloatingOrigin.Active != null) FloatingOrigin.Active.ToWorld(engine, out x, out y, out z);
            return new WantedPoint(-x, y, z);
        }

        /// <summary>A browser-frame point as an engine position.</summary>
        public static Vector3 Engine(WantedPoint p) =>
            FloatingOrigin.Active != null ? FloatingOrigin.Active.ToEngine(-p.X, p.Y, p.Z) : new Vector3((float)-p.X, (float)p.Y, (float)p.Z);

        // ---- the police's view ----------------------------------------------------------------------------------------------------

        public int Stars => Level.Stars;
        public WantedState State => Level.State;
        /// <summary>Where the player was last reported or seen, engine coordinates; false when nobody is after them.</summary>
        public bool LastSeenEngine(out Vector3 at)
        {
            bool known = Level.TryLastSeen(out var p);
            at = known ? Engine(p) : default;
            return known;
        }
        /// <summary>A witness is on the phone about the player right now (the HUD flashes).</summary>
        public bool Reporting => Level.PendingCount > 0;

        /// <summary>"E  Stop call" while a caller is within reach and the key may stop it, else "".</summary>
        public string Prompt => StoppableCall(out _) ? StopCallPrompt : "";

        /// <summary>The located civilian call nearest the player within <see cref="InteractRange"/>, when the interact key may stop it now.</summary>
        public bool StoppableCall(out CallView call)
        {
            call = default;
            if (Player == null || CanInteract != null && !CanInteract()) return false;
            float best = InteractRange;
            bool any = false;
            Vector3 me = Player.position;
            foreach (var c in Calls)
            {
                if (!c.Located || c.Official) continue;
                float d = Flat(c.Feet, me);
                if (d <= best) { best = d; call = c; any = true; }
            }
            return any;
        }

        /// <summary>Where the caller of <paramref name="call"/> has their head now (the witnesses tell, <see cref="IWitnessHeads"/>).</summary>
        public bool CallerHead(in CallView call, out Vector3 head)
        {
            head = default;
            return call.Located && Witnesses is IWitnessHeads heads && heads.Head(call.Caller, out head);
        }

        /// <summary>The call the player should worry about: the located civilian call nearest the player (any call when none is located).</summary>
        public bool NearestCall(out CallView call)
        {
            call = default;
            float best = float.PositiveInfinity;
            bool any = false;
            Vector3 at = Player != null ? Player.position : Vector3.zero;
            foreach (var c in Calls)
            {
                float d = c.Located && !c.Official ? Flat(c.Feet, at) : 1e6f + c.SecondsLeft;
                if (d < best) { best = d; call = c; any = true; }
            }
            return any;
        }

        // ---- crimes ---------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// A crime of <paramref name="kind"/> (<see cref="Crimes"/>) at <paramref name="at"/> by the player now. <paramref name="victim"/>: who it
        /// was done to (they are no witness of their own crime from the crowd, but call it in themselves, see the note at the top);
        /// <paramref name="vehicle"/>: the car it was done with or to (default: the one the player is in). True when someone will call it in.
        /// </summary>
        public bool Report(string kind, Vector3 at, string victim = null, VehicleDescription vehicle = null) => Report(kind, at, victim, vehicle, true);

        /// <param name="shot">The crime came with the player's last shot (a round hit someone): those who see it but not the shooter
        /// still call it in when they heard the shot (see the note at the top).</param>
        bool Report(string kind, Vector3 at, string victim, VehicleDescription vehicle, bool victimCalls, bool shot = false)
        {
            Begin(kind, at);
            Officers(at);
            if (victimCalls && victim != null && Crimes.VictimReports(kind) && Player != null && (Flat(at, Player.position) < WitnessRules.VictimRange || kind == Crimes.Mugging))
                list.Add(new Witness(VictimPrefix + victim, WitnessRules.Victim(rng.NextDouble(), rng.NextDouble(), rng.NextDouble())));
            near.Clear();
            Witnesses?.Near(at, (float)WitnessRules.Radius, near);
            Vector3 target = at + Vector3.up * (float)WitnessRules.TargetHeight;
            Vector3 shooter = Player != null ? Player.position : at;
            bool seen = list.Count > 0; // the police, or the victim right beside the player
            int blind = 0;
            foreach (var c0 in near)
            {
                var c = c0;
                if (victim != null && c.Id == victim) continue;
                Vector3 eye = c.Feet + Vector3.up * (float)WitnessRules.EyeHeight;
                if (!LineOfSight(eye, target)) continue;
                CallTimeline call;
                if (shot && !c.Guard && Player != null && !LineOfSight(eye, shooter + Vector3.up * (float)WitnessRules.TargetHeight))
                {
                    // the victim falls, the shooter unseen (in cover): a call only from those who heard the shot, slower
                    if (!HeardShot(c.Feet)) continue;
                    var heard = WitnessRules.Staged(kind, Flat(c.Feet, at), rng.NextDouble(), rng.NextDouble(), rng.NextDouble(), heard: true);
                    call = new CallTimeline(heard.React, heard.Dial, heard.Talk + BlindTalkExtra);
                    c.Blind = true;
                    c.ShooterAt = shooter;
                    blind++;
                }
                else
                {
                    call = c.Guard ? CallTimeline.Instant(WitnessRules.GuardDelay) : WitnessRules.Staged(kind, Flat(c.Feet, at), rng.NextDouble(), rng.NextDouble(), rng.NextDouble());
                    seen = true;
                }
                list.Add(new Witness(c.Id, call, tag: c));
            }
            bool taken = seen ? Commit(kind, at, vehicle ?? Vehicle?.Invoke()) : Commit(kind, at, null, described: false);
            LastBlindCallers = 0;
            foreach (var w in LastCallers) if (w.Tag is Candidate b && b.Blind) LastBlindCallers++;
            if (blind > 0) Debug.Log(FormattableString.Invariant($"[wanted] {kind}: {blind} saw the victim but not the shooter, {LastBlindCallers} of them call{(seen ? "" : " (no description)")}"));
            return taken;
        }

        /// <summary>Someone at <paramref name="feet"/> heard the player's last shot (within <see cref="ShotHitWindow"/> s): within its
        /// loudness with a clear line to it, half of it through a wall (as <see cref="Gunfire"/>).</summary>
        bool HeardShot(Vector3 feet)
        {
            if (Time.time - shotTime > ShotHitWindow) return false;
            float d = Flat(feet, shotAt);
            if (d <= shotLoudness * 0.5f) return true;
            return d <= shotLoudness && LineOfSight(feet + Vector3.up * (float)WitnessRules.EyeHeight, shotAt + Vector3.up * 0.2f);
        }

        /// <summary>The player took a car from its driver (<paramref name="victim"/>, null for an empty car) at <paramref name="at"/>; the stolen car is the one described.</summary>
        public bool Carjack(Vector3 at, string victim, VehicleDescription stolen) => Report(Crimes.Carjack, at, victim, stolen);

        /// <summary>The player held up <paramref name="victim"/> at gunpoint at <paramref name="at"/> (lane mugging): seen by those near,
        /// and with <paramref name="victimCalls"/> the victim calls it in too once <see cref="IWitnesses.Victim"/> finds them (from
        /// as far as a gun holds someone up, not only beside the player as a pulled-out driver).</summary>
        public bool Mugging(Vector3 at, string victim, bool victimCalls) => Report(Crimes.Mugging, at, victim, null, victimCalls);

        /// <summary>The player fired a gun at <paramref name="at"/> (the muzzle or chest), heard within <paramref name="loudness"/> m.</summary>
        public bool Gunfire(Vector3 at, float loudness)
        {
            shotTime = Time.time;
            shotAt = at;
            shotLoudness = loudness;
            Begin(Crimes.Gunshot, at);
            Officers(at);
            near.Clear();
            Witnesses?.Near(at, loudness, near);
            Vector3 source = at + Vector3.up * 0.2f;
            foreach (var c in near)
            {
                bool clear = LineOfSight(c.Feet + Vector3.up * (float)WitnessRules.EyeHeight, source);
                if (!clear && Flat(c.Feet, at) > loudness * 0.5f) continue;
                var call = c.Guard ? CallTimeline.Instant(WitnessRules.GuardDelay) : WitnessRules.Staged(Crimes.Gunshot, Flat(c.Feet, at), rng.NextDouble(), rng.NextDouble(), rng.NextDouble(), heard: !clear);
                list.Add(new Witness(c.Id, call, tag: c));
            }
            return Commit(Crimes.Gunshot, at, Vehicle?.Invoke());
        }

        /// <summary>
        /// The player hurt (or killed) someone at <paramref name="at"/>: an assault, a killing, or an assault on the police. A victim who was
        /// calling the police about the player is stopped (no call), but the others who see the hit report it, a bigger crime.
        /// </summary>
        public bool Hit(Vector3 at, string victim, bool killed, bool police = false)
        {
            bool silenced = victim != null && Stop(victim, CallStop.Hit);
            // a round's hit (the player fired just now), not his car's: heard by those who cannot see him
            bool shot = Time.time - shotTime <= ShotHitWindow && Vehicle?.Invoke() == null;
            return Report(police ? Crimes.PoliceAssault : killed ? Crimes.Killing : Crimes.Assault, at, victim, null, !silenced, shot);
        }

        /// <summary>
        /// Stops every call <paramref name="witnessId"/> (a crowd id like "walker:12#3", or a victim's) is making, for <paramref name="why"/>.
        /// False when they make none (or only official ones). Threats and hits by the player come here.
        /// </summary>
        public bool Stop(string witnessId, CallStop why)
        {
            if (witnessId == null) return false;
            bool any = Level.Cancel(witnessId, why);
            // a cancel tells OnStopped, which drops the victim from the map: its keys are taken first (a shotgun pellet into a mugged
            // victim on the phone threw 'Collection was modified' and lost the rest of the shot; lane tree-colliders)
            List<string> keys = null;
            foreach (var kv in victims)
                if (kv.Value.Id == witnessId) (keys ??= new List<string>()).Add(kv.Key);
            if (keys != null)
                foreach (var key in keys)
                    if (Level.Cancel(key, why)) any = true;
            return any;
        }

        void Begin(string kind, Vector3 at)
        {
            list.Clear();
            LastCallers.Clear();
            LastCrime = kind;
            LastCrimeAt = at;
        }

        /// <summary>Police units who see the crime report it officially.</summary>
        void Officers(Vector3 at)
        {
            var p = Js(at);
            foreach (var u in Units)
            {
                if (WantedPoint.Flat(u.Position, p) >= WitnessRules.OfficerRange) continue;
                bool sees = UnitSees != null ? UnitSees(u, p) : LineOfSight(Engine(u.Position) + Vector3.up * (float)WitnessRules.EyeHeight, at + Vector3.up * (float)WitnessRules.TargetHeight);
                if (sees) list.Add(new Witness(u.Id, WitnessRules.OfficerDelay, official: true, tag: u));
            }
        }

        /// <param name="described">False: nobody saw the player (only the victim fall), so no heading either.</param>
        bool Commit(string kind, Vector3 at, VehicleDescription vehicle, bool described = true)
        {
            LastWitnesses.Clear();
            LastWitnesses.AddRange(list);
            crimeAt = at;
            bool taken = Level.Crime(kind, Js(at), list, Time.time, vehicle, described ? CurrentHeading() : null, described ? Look?.Invoke() : null, described);
            Committed?.Invoke(kind, at, described);
            // not taken with witnesses: the same report is already being called in (a burst of shots), not a crime nobody saw
            if (taken) Witnessed++; else if (list.Count == 0) Unwitnessed++;
            // a couple of the others who saw it point at it for a moment
            if (taken && Witnesses != null)
            {
                int shown = 0;
                foreach (var w in list)
                {
                    if (shown >= Pointers) break;
                    if (w.Official || !(w.Tag is Candidate c) || IsCaller(w.Id)) continue;
                    Witnesses.Calling(c, at, default, false, false);
                    shown++;
                }
            }
            if (taken || list.Count == 0 && kind != Crimes.Gunshot)
                Debug.Log(FormattableString.Invariant($"[wanted] {kind} at JS {Js(at)}: {list.Count} witness(es){(taken ? FormattableString.Invariant($", {LastCallers.Count} call(s), first {LastCaller.Id}: {LastCaller.Call}") : ", nobody can report it")}"));
            return taken;
        }

        bool IsCaller(string id)
        {
            foreach (var c in LastCallers) if (c.Id == id) return true;
            return false;
        }

        void OnPending(Witness who, double at)
        {
            if (LastCallers.Count == 0) LastCaller = who;
            LastCallers.Add(who);
            if (who.Tag is Candidate c) Witnesses?.Calling(c, crimeAt, who.Call, true, GunOut != null && GunOut());
        }

        void OnStopped(Witness who, string kind, CallStop why)
        {
            if (why == CallStop.Threatened) Threatened++;
            else if (why == CallStop.Hit) HitCallers++;
            else if (why == CallStop.LostSight) LostSight++;
            LastStop = why;
            LastStopTime = Time.time;
            bool located = CandidateOf(who, out var c);
            Vector3 feet = located && Witnesses != null && Witnesses.Where(c, out var f) ? f : c.Feet;
            LastStopAt = feet;
            // still on the phone about another crime (a shot heard unseen, then the victim seen to fall): they go on with that one
            if (located && StillCalling(who.Id)) located = false;
            if (located && why != CallStop.LostSight)
            {
                bool cower = why == CallStop.Threatened && menacing;
                Witnesses?.Stopped(c, Player != null ? Player.position : crimeAt, why, cower);
            }
            else if (located) Witnesses?.Stopped(c, crimeAt, why, false);
            if (who.Id != null) victims.Remove(who.Id);
            Debug.Log(FormattableString.Invariant($"[wanted] {who.Id}'s call about the {kind} stopped: {why}"));
        }

        readonly List<CallInfo> others = new List<CallInfo>();

        bool StillCalling(string id)
        {
            if (id == null) return false;
            others.Clear();
            Level.Calls(others);
            foreach (var o in others) if (o.Witness.Id == id) return true;
            return false;
        }

        bool CandidateOf(Witness w, out Candidate c)
        {
            if (w.Tag is Candidate t) { c = t; return true; }
            if (w.Id != null && victims.TryGetValue(w.Id, out c)) return true;
            c = default;
            return false;
        }

        bool ValidWitness(Witness w)
        {
            if (w.Id != null && w.Id.StartsWith(VictimPrefix, StringComparison.Ordinal))
                return !victims.TryGetValue(w.Id, out var v) || Witnesses == null || Witnesses.Valid(v);
            return !(w.Tag is Candidate c) || Witnesses == null || Witnesses.Valid(c);
        }

        /// <summary>A reacting witness still sees the player: within <see cref="SightRange"/> and a clear line from their eyes.</summary>
        bool WitnessSees(Witness w)
        {
            if (Player == null || !CandidateOf(w, out var c)) return true;
            Vector3 feet = Witnesses != null && Witnesses.Where(c, out var f) ? f : c.Feet;
            // one who never saw the shooter keeps calling while he stays about where he fired from
            if (c.Blind && Flat(Player.position, c.ShooterAt) <= BlindMove) return true;
            if (Flat(feet, Player.position) > SightRange) return false;
            return LineOfSight(feet + Vector3.up * (float)WitnessRules.EyeHeight, Player.position + Vector3.up * (float)WitnessRules.TargetHeight);
        }

        // ---- every frame ----------------------------------------------------------------------------------------------------------

        void Update()
        {
            if (Player == null) return;
            seen.HasPosition = true;
            seen.Position = Js(Player.position);
            seen.Vehicle = Vehicle?.Invoke();
            seen.Look = Look?.Invoke();
            Moved();
            seen.Heading = CurrentHeading();
            if (Level.PendingCount > 0)
            {
                ResolveVictims();
                Threats();
            }
            int before = Level.Stars;
            Level.Tick(Time.time, seen);
            if (Level.Stars != before) Debug.Log(FormattableString.Invariant($"[wanted] {before} -> {Level.Stars} stars (heat {Level.Heat:0}, {Level.State})"));
            View();
        }

        /// <summary>A pulled-out driver calling it in joins the crowd a moment after the crime: from then on they can be seen and stopped.</summary>
        void ResolveVictims()
        {
            if (Witnesses == null) return;
            infos.Clear();
            Level.Calls(infos);
            foreach (var call in infos)
            {
                var id = call.Witness.Id;
                if (id == null || !id.StartsWith(VictimPrefix, StringComparison.Ordinal) || victims.ContainsKey(id)) continue;
                if (!Witnesses.Victim(id.Substring(VictimPrefix.Length), Engine(call.Position), out var who)) continue;
                victims[id] = who;
                Witnesses.Calling(who, Engine(call.Position), Remaining(call, Time.time), true, GunOut != null && GunOut());
            }
        }

        /// <summary>The rest of a call's stages from <paramref name="now"/>.</summary>
        static CallTimeline Remaining(in CallInfo call, double now)
        {
            double react = Math.Max(0, call.PhoneAt - now), from = Math.Max(now, call.PhoneAt);
            double dial = Math.Max(0, call.TalkAt - from), talk = Math.Max(0, call.DoneAt - Math.Max(from, call.TalkAt));
            return new CallTimeline(react, dial, talk);
        }

        /// <summary>The player stopping calls: the interact key up close, or a gun aimed at the caller.</summary>
        void Threats()
        {
            if (Witnesses == null) return;
            bool pressed = (CanInteract == null || CanInteract()) && (Interact != null ? Interact() : InteractPressed());
            Ray? aim = Aim?.Invoke();
            if (!pressed && aim == null) return;
            infos.Clear();
            Level.Calls(infos);
            Vector3 me = Player.position;
            string closest = null;
            float closestAt = InteractRange;
            foreach (var call in infos)
            {
                if (call.Witness.Official || !CandidateOf(call.Witness, out var c)) continue;
                Vector3 feet = Witnesses.Where(c, out var f) ? f : c.Feet;
                float d = Flat(feet, me);
                Vector3 chest = feet + Vector3.up * 1.25f;
                if (aim is Ray ray && d <= AimRange)
                {
                    Vector3 v = chest - ray.origin;
                    float along = Vector3.Dot(v, ray.direction);
                    if (along > 0f && (v - ray.direction * along).magnitude <= AimWidth && LineOfSight(me + Vector3.up * 1.4f, chest))
                    {
                        // a gun on them: they give up the call; pointing it is itself a crime the others may see
                        menacing = true;
                        string id = c.Id;
                        bool stopped = Stop(call.Witness.Id, CallStop.Threatened);
                        menacing = false;
                        if (stopped) Report(Crimes.Menacing, feet, id, null, false);
                        return;
                    }
                }
                if (pressed && d <= closestAt) { closestAt = d; closest = call.Witness.Id; }
            }
            if (closest != null) Stop(closest, CallStop.Threatened);
        }

        static bool InteractPressed()
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            return kb != null && kb.eKey.wasPressedThisFrame || pad != null && pad.buttonEast.wasPressedThisFrame;
        }

        void View()
        {
            Calls.Clear();
            if (Level.PendingCount == 0) return;
            infos.Clear();
            Level.Calls(infos);
            double now = Time.time;
            foreach (var call in infos)
            {
                var v = new CallView
                {
                    Id = call.Witness.Id, Official = call.Witness.Official, FollowUp = call.FollowUp, Stage = call.Stage(now),
                    Progress = (float)call.Progress(now), SecondsLeft = (float)Math.Max(0, call.DoneAt - now),
                };
                if (!v.Official && CandidateOf(call.Witness, out var c))
                {
                    v.Caller = c;
                    v.Blind = c.Blind;
                    if (Witnesses != null && Witnesses.Where(c, out var feet)) { v.Feet = feet; v.Located = true; }
                }
                Calls.Add(v);
            }
        }

        WantedPoint lastAt;
        bool hasLast;
        double? moving;

        /// <summary>The player's heading from their movement since the last frame (kept while they move faster than 0.5 m/s).</summary>
        void Moved()
        {
            var p = Js(Player.position);
            float dt = Time.deltaTime;
            if (hasLast && dt > 1e-4f)
            {
                double dx = p.X - lastAt.X, dz = p.Z - lastAt.Z;
                if (dx * dx + dz * dz > 0.25 * dt * dt) moving = Math.Atan2(dx, dz);
                else moving = null;
            }
            lastAt = p;
            hasLast = true;
        }

        double? CurrentHeading() => Heading != null ? Heading() : moving;
        /// <summary>Where the player is heading now (radians in the browser frame), null when standing.</summary>
        public double? PlayerHeading => CurrentHeading();
        /// <summary>When the player last fired (game time).</summary>
        public float LastShot => shotTime;

        static readonly RaycastHit[] Hits = new RaycastHit[16];

        /// <summary>Nothing of the city (vehicles and the player's own hierarchy do not count) between <paramref name="a"/> and <paramref name="b"/>.</summary>
        public bool LineOfSight(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float length = d.magnitude;
            if (length < 1e-3f) return true;
            int n = Physics.RaycastNonAlloc(a, d / length, Hits, length, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var t = Hits[i].collider.transform;
                if (Player != null && t.IsChildOf(Player)) continue;
                return false;
            }
            return true;
        }

        static float Flat(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
    }
}
