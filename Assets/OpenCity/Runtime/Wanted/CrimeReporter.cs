// CrimeReporter: the player's crimes, who saw them, and the wanted level (BACKLOG 16 + 17). The rules and numbers are the browser
// build's (src/game/city/life.js crime(), witnesses(), officerReports(); src/systems/wanted/index.js), kept engine-free in GameSystems
// com.gamesystems.wanted (WantedLevel); this is the Unity side:
//  - Other systems call Report / Carjack / Gunfire / Hit at the moment of the crime, in engine coordinates.
//  - Witnesses: police units within 33 m with a line of sight (official, 0.32 s), then people of the crowd within 30 m with a line of
//    sight from their eyes (1.55 m) to the crime (1.15 m up), nearest first (1.25-1.9 s; 0.35 s for a guard), then the victim of a
//    crime against them (2.05 s) when it happened within 5 m of the player. A gunshot is heard instead: by anyone within its loudness
//    (half of it through a wall: the browser's hearing model is not ported), 1.15-2.05 s. The first of them who can report is the
//    caller (WantedLevel takes the first); the crowd shows them stopping, pointing at the crime and phoning it in (WitnessGestures),
//    and a couple of the others who saw it point too.
//  - The call goes through when its delay is up if the caller is still there (the crowd slot is the same person): the heat is added,
//    the stars follow. Each frame WantedLevel.Tick sees the player (position, vehicle described) and the police units in Units.
//  - Frames: the wanted level works in the browser frame (x mirrored, like the crowd and the traffic: Js), unmoved by the floating origin.
//  - Saves nothing (saves are minimal).
// For the police lane: Level (stars, state, last sighting, description, heading, search radius, every event), LastSeenEngine, and Units
// for its cars and officers to sight the player.

using System;
using System.Collections.Generic;
using GameSystems.Wanted;
using OpenCity.City;
using OpenCity.Tiers;
using UnityEngine;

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
        /// <summary>Other witnesses who point at the crime for a moment (besides the caller).</summary>
        public const int Pointers = 2;
        public const string VictimPrefix = "victim:";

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
        }

        /// <summary>The people who can witness crimes (the session's crowd, a test's stand-ins).</summary>
        public interface IWitnesses
        {
            /// <summary>The people within <paramref name="radius"/> m of <paramref name="at"/>, nearest first.</summary>
            void Near(Vector3 at, float radius, List<Candidate> into);
            /// <summary>Whether a witness taken from <see cref="Near"/> can still make their call (the same person, about).</summary>
            bool Valid(Candidate who);
            /// <summary><paramref name="who"/> saw the crime at <paramref name="crime"/>: with <paramref name="phone"/>, they stop, point and phone it in
            /// (the call goes through <paramref name="delay"/> s from now); without, they only point at it for a moment.</summary>
            void Calling(Candidate who, Vector3 crime, float delay, bool phone);
        }

        public IWitnesses Witnesses;
        /// <summary>The player's root (it moves with what the player drives); its hierarchy never blocks a line of sight.</summary>
        public Transform Player;
        /// <summary>The vehicle the player is in now, described (null on foot).</summary>
        public Func<VehicleDescription> Vehicle;
        /// <summary>Where the player is heading (radians in the browser frame, atan2(x, z)), null when standing.</summary>
        public Func<double?> Heading;
        /// <summary>Police who may see the player, filled by the police each frame (browser frame); empty until there are police.</summary>
        public readonly List<WantedUnit> Units = new List<WantedUnit>();
        /// <summary>Whether a unit sees a point (null: a line of sight from 1.55 m above the unit to 1.15 m above the point).</summary>
        public Func<WantedUnit, WantedPoint, bool> UnitSees;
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
        /// <summary>The caller of the last crime that had one.</summary>
        public Witness LastCaller { get; private set; }

        System.Random rng;
        readonly List<Candidate> near = new List<Candidate>();
        readonly List<Witness> list = new List<Witness>();
        readonly WantedObservation seen = new WantedObservation();
        Vector3 crimeAt;

        void Awake()
        {
            Level = new WantedLevel(rangeScale: RealCityRangeScale);
            rng = new System.Random(Seed);
            Level.ReportPending += OnPending;
            Active = this;
            seen.Units = Units;
            seen.ValidWitness = ValidWitness;
            seen.Visible = (u, p) => UnitSees != null ? UnitSees(u, p) : LineOfSight(Engine(u.Position) + Vector3.up * (float)WitnessRules.EyeHeight, Engine(p) + Vector3.up * (float)WitnessRules.TargetHeight);
        }

        void OnDestroy()
        {
            if (Active == this) Active = null;
        }

        /// <summary>Restarts the witnesses' delays from <paramref name="seed"/> (tests).</summary>
        public void Reseed(int seed) { Seed = seed; rng = new System.Random(seed); }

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

        // ---- crimes ---------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// A crime of <paramref name="kind"/> (<see cref="Crimes"/>) at <paramref name="at"/> by the player now. <paramref name="victim"/>: who it
        /// was done to (they are no witness of their own crime from the crowd, but call it in themselves, see the note at the top);
        /// <paramref name="vehicle"/>: the car it was done with or to (default: the one the player is in). True when someone will call it in.
        /// </summary>
        public bool Report(string kind, Vector3 at, string victim = null, VehicleDescription vehicle = null)
        {
            Begin(kind, at);
            Officers(at);
            near.Clear();
            Witnesses?.Near(at, (float)WitnessRules.Radius, near);
            int saw = 0;
            Vector3 target = at + Vector3.up * (float)WitnessRules.TargetHeight;
            foreach (var c in near)
            {
                if (victim != null && c.Id == victim) continue;
                if (!LineOfSight(c.Feet + Vector3.up * (float)WitnessRules.EyeHeight, target)) continue;
                list.Add(new Witness(c.Id, c.Guard ? WitnessRules.GuardDelay : WitnessRules.Civilian(rng.NextDouble()), tag: c));
                saw++;
            }
            if (victim != null && Crimes.VictimReports(kind) && Player != null && Flat(at, Player.position) < WitnessRules.VictimRange)
                list.Add(new Witness(VictimPrefix + victim, WitnessRules.VictimDelay));
            return Commit(kind, at, vehicle ?? Vehicle?.Invoke());
        }

        /// <summary>The player took a car from its driver (<paramref name="victim"/>, null for an empty car) at <paramref name="at"/>; the stolen car is the one described.</summary>
        public bool Carjack(Vector3 at, string victim, VehicleDescription stolen) => Report(Crimes.Carjack, at, victim, stolen);

        /// <summary>The player fired a gun at <paramref name="at"/> (the muzzle or chest), heard within <paramref name="loudness"/> m.</summary>
        public bool Gunfire(Vector3 at, float loudness)
        {
            Begin(Crimes.Gunshot, at);
            Officers(at);
            near.Clear();
            Witnesses?.Near(at, loudness, near);
            Vector3 source = at + Vector3.up * 0.2f;
            foreach (var c in near)
            {
                bool clear = LineOfSight(c.Feet + Vector3.up * (float)WitnessRules.EyeHeight, source);
                if (!clear && Flat(c.Feet, at) > loudness * 0.5f) continue;
                list.Add(new Witness(c.Id, WitnessRules.Heard(rng.NextDouble()), tag: c));
            }
            return Commit(Crimes.Gunshot, at, Vehicle?.Invoke());
        }

        /// <summary>The player hurt (or killed) someone at <paramref name="at"/>: an assault, a killing, or an assault on the police.</summary>
        public bool Hit(Vector3 at, string victim, bool killed, bool police = false) =>
            Report(police ? Crimes.PoliceAssault : killed ? Crimes.Killing : Crimes.Assault, at, victim);

        void Begin(string kind, Vector3 at)
        {
            list.Clear();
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

        bool Commit(string kind, Vector3 at, VehicleDescription vehicle)
        {
            LastWitnesses.Clear();
            LastWitnesses.AddRange(list);
            crimeAt = at;
            bool taken = Level.Crime(kind, Js(at), list, Time.time, vehicle, CurrentHeading());
            // not taken with witnesses: the same report is already being called in (a burst of shots), not a crime nobody saw
            if (taken) Witnessed++; else if (list.Count == 0) Unwitnessed++;
            // a couple of the others who saw it point at it for a moment
            if (taken && Witnesses != null)
            {
                int shown = 0;
                foreach (var w in list)
                {
                    if (shown >= Pointers) break;
                    if (w.Official || !(w.Tag is Candidate c) || w.Id == LastCaller.Id) continue;
                    Witnesses.Calling(c, at, 0f, false);
                    shown++;
                }
            }
            if (taken || list.Count == 0 && kind != Crimes.Gunshot)
                Debug.Log(FormattableString.Invariant($"[wanted] {kind} at JS {Js(at)}: {list.Count} witness(es){(taken ? FormattableString.Invariant($", {LastCaller.Id} calls in {LastCaller.Delay:0.00} s") : ", nobody can report it")}"));
            return taken;
        }

        void OnPending(Witness who, double at)
        {
            LastCaller = who;
            if (who.Tag is Candidate c) Witnesses?.Calling(c, crimeAt, (float)Math.Max(0, at - Time.time), true);
        }

        bool ValidWitness(Witness w)
        {
            if (w.Id != null && w.Id.StartsWith(VictimPrefix, StringComparison.Ordinal)) return true;
            return !(w.Tag is Candidate c) || Witnesses == null || Witnesses.Valid(c);
        }

        // ---- every frame ----------------------------------------------------------------------------------------------------------

        void Update()
        {
            if (Player == null) return;
            seen.HasPosition = true;
            seen.Position = Js(Player.position);
            seen.Vehicle = Vehicle?.Invoke();
            Moved();
            seen.Heading = CurrentHeading();
            int before = Level.Stars;
            Level.Tick(Time.time, seen);
            if (Level.Stars != before) Debug.Log(FormattableString.Invariant($"[wanted] {before} -> {Level.Stars} stars (heat {Level.Heat:0}, {Level.State})"));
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
