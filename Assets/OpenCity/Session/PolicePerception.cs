using System;
using System.Collections.Generic;
using GameSystems.Police;
using GameSystems.Wanted;
using OpenCity.Player;
using OpenCity.Wanted;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane police-perception (BACKLOG 54, 59): what each police unit and officer on foot sees and hears of the player, on the engine-free
    /// <see cref="Sighting"/> of GameSystems.Police. A car looks ahead in a 130 degree cone, an officer on foot in a 120 degree one, out
    /// to 60 m by day and 35 m at night, and all round within 8 m; a line of sight (city geometry, not cars) is cast only for those with
    /// the player in their field, at most a few rays a frame and each eye every 0.15-0.4 s by tier (<see cref="PerceptionBudget"/>).
    /// Seeing him builds the eye's confidence over 0.5-1.5 s by distance (at once while he shoots, or when it saw the crime: the
    /// <see cref="CrimeReporter.Committed"/> crime in its sight). Full confidence identifies him when he fits the description (<see cref="Fits"/>) inside the
    /// wanted area, or after a 2.2 s close look (9 m); an identification goes to the wanted level (<see cref="WantedLevel.Identify"/>:
    /// pursuit) every step it is kept. Gunshots (150 m), crashes (70 m) and close sprinting (10 m) are heard, half as far through a wall:
    /// the eye turns round for a moment, and a shot or crash moves the wanted area (<see cref="WantedLevel.Heard"/>). Sirens are not
    /// listened for. The combat lane gates on <see cref="Identified(PoliceHost.Officer)"/> (an officer engages only a player he has
    /// identified himself) and <see cref="KnownPosition"/> (where the police believe he is).
    /// </summary>
    [DefaultExecutionOrder(120)]
    public sealed class PolicePerception : MonoBehaviour
    {
        /// <summary>Above an officer's feet and a car's road point, the eyes (m); the player's chest the eyes look for (m).</summary>
        public const float OfficerEye = 1.6f, CarEye = 1.35f, Target = 1.2f;
        /// <summary>He counts as shooting this long after a shot (s).</summary>
        public const float ShootingFor = 0.6f;
        /// <summary>On foot faster than this (m/s) he is heard sprinting; a crash at least this hard (delta-v, m/s) is heard.</summary>
        public const float SprintSpeed = 5.2f, CrashDeltaV = 4f;
        /// <summary>Within this (m) an eye sees his clothes from a car too.</summary>
        public const float LookRange = 20f;

        public PoliceHost Police;
        public CrimeReporter Crime;
        public PlayerMotor Motor;
        /// <summary>0 by day .. 1 at night (the session's).</summary>
        public Func<float> Night;
        /// <summary>The quality tier: how often and how many lines of sight (<see cref="PerceptionBudget"/>).</summary>
        public string Tier = "HIGH";
        public PerceptionRules Rules = PerceptionRules.Default;
        /// <summary>The police helicopter (five stars): an all-round air eye that sees him only in its beam; whoever sees him lit knows him.</summary>
        public PoliceHelicopter Helicopter;
        public const string HelicopterId = "air-1";

        /// <summary>One observer: a unit's car or an officer on foot.</summary>
        public sealed class Eye
        {
            public string Id;
            public Sighting Sighting;
            /// <summary>The eyes (engine) and the heading (JS radians) this frame.</summary>
            public Vector3 At;
            public double Yaw;
            public float Distance;
            public bool Line, InField;
            public float NextRay = float.NegativeInfinity;
            public int Frame;
            /// <summary>It identified him last step.</summary>
            public bool Had;
            public object Tag;
        }

        readonly Dictionary<string, Eye> eyes = new Dictionary<string, Eye>();
        readonly List<Eye> list = new List<Eye>();
        readonly List<string> gone = new List<string>();
        int rayCursor, frame, starsWere;
        float nextSprint;

        /// <summary>Every eye this frame (units first, then officers on foot).</summary>
        public IReadOnlyList<Eye> Eyes => list;
        /// <summary>How close the police are to recognising him: the highest confidence of any eye (1 while one identifies him).</summary>
        public float Detection { get; private set; }
        /// <summary>One eye identifies him now.</summary>
        public bool AnyIdentified { get; private set; }
        /// <summary>Line-of-sight rays cast this frame (the budget's test).</summary>
        public int RaysThisFrame { get; private set; }
        public int Identifications { get; private set; }
        public int Heard { get; private set; }

        public bool Identified(string id) => id != null && eyes.TryGetValue(id, out var e) && e.Sighting.Identified;
        /// <summary>The officer on foot has identified the player himself (he may arrest or fight him; otherwise he searches).</summary>
        public bool Identified(PoliceHost.Officer o) => o != null && Identified(OfficerId(o));
        public bool Identified(PoliceUnit u) => u != null && Identified(u.Id);
        public bool Sees(string id) => id != null && eyes.TryGetValue(id, out var e) && e.Sighting.Sees;
        public bool Sees(PoliceHost.Officer o) => o != null && Sees(OfficerId(o));
        public bool Sees(PoliceUnit u) => u != null && Sees(u.Id);
        public float Confidence(string id) => id != null && eyes.TryGetValue(id, out var e) ? (float)e.Sighting.Confidence : 0f;
        public static string OfficerId(PoliceHost.Officer o) => "officer-" + o.Id;

        /// <summary>
        /// Whether what an eye sees of him fits what the police know (<see cref="Suspicion.Matches"/>): the description matches
        /// (<see cref="WantedLevel.Matches"/>), or nothing is known of him at all (a crime nobody saw him do, or a first star an
        /// officer witnessed before the wanted level ever looked at him). Then whoever is seen clearly inside the wanted area is the
        /// suspect, so a unit driving past him in the search finds him (lane polish-4: before, only a 2.2 s close look could, which a
        /// car at search pace never gives). A description he no longer fits (a car or clothes changed unseen,
        /// <see cref="WantedLevel.ChangedDescription"/>, "Description broken") still needs a close look.
        /// </summary>
        public static bool Fits(WantedLevel level, VehicleDescription car, string look)
            => level != null && (level.Matches(car, look) || level.Description == null && level.Look == null);

        /// <summary>Where the police believe the player is (engine): the last sighting, report or noise; false while nobody is after him.</summary>
        public bool KnownPosition(out Vector3 at)
        {
            at = default;
            return Crime != null && Crime.Stars > 0 && Crime.LastSeenEngine(out at);
        }

        void Start()
        {
            if (Crime != null) Crime.Committed += OnCommitted;
        }

        void OnDestroy()
        {
            if (Crime != null) Crime.Committed -= OnCommitted;
        }

        void Update()
        {
            RaysThisFrame = 0;
            if (Police == null || Police.Force == null || Crime == null || Motor == null) return;
            frame++;
            int stars = Crime.Stars;
            if (stars == 0 && starsWere > 0) Forget();
            starsWere = stars;
            Gather();
            if (stars == 0)
            {
                // a crime seen that nobody called in (yet): forgotten after a few seconds
                foreach (var e in list) if (e.Sighting.Identified && Time.time - e.Sighting.IdentifiedAt > 3f) e.Sighting.Reset();
                Detection = 0f; AnyIdentified = false;
                return;
            }

            float now = Time.time, dt = Time.deltaTime;
            Vector3 me = Motor.transform.position, chest = me + Vector3.up * Target;
            var js = CrimeReporter.Js(me);
            var car = Crime.Vehicle?.Invoke();
            string look = Crime.Look?.Invoke();
            var level = Crime.Level;
            var suspicion = new Suspicion
            {
                Matches = Fits(level, car, look),
                InArea = level.InArea(js),
                Shooting = now - Crime.LastShot < ShootingFor,
                Lit = Helicopter != null && Helicopter.Lit,
            };
            double night = Night != null ? Night() : 0;
            var budget = PerceptionBudget.For(Tier);
            int rays = 0, n = list.Count;
            float best = 0f;
            bool any = false;
            Sprinting(me, now);
            for (int k = 0; k < n; k++)
            {
                var e = list[(k + rayCursor) % n];
                Vector3 flat = me - e.At;
                flat.y = 0f;
                e.Distance = flat.magnitude;
                double off = PerceptionRules.OffAxis(e.Yaw, -flat.x, flat.z);
                e.InField = Rules.InField(e.Sighting.Kind, e.Distance, off, night, e.Sighting.Alerted(now));
                if (!e.InField) e.Line = false;
                // the helicopter's line is its beam, read fresh every frame (no ray of the budget): a stale one would follow him out of it
                else if (e.Tag is PoliceHelicopter lit) e.Line = lit.Lit;
                else if (now >= e.NextRay && rays < budget.RaysPerFrame)
                {
                    e.Line = Line(e, chest, js);
                    e.NextRay = now + (float)budget.Interval * (0.85f + 0.3f * Hash01(e.Id));
                    rays++;
                }
                e.Sighting.Step(Rules, now, dt, e.Distance, off, e.Line, night, suspicion);
                if (e.Sighting.Identified && !e.Had)
                {
                    Identifications++;
                    Debug.Log(FormattableString.Invariant($"[police] {e.Id} identified the player at {e.Distance:0} m ({(suspicion.Shooting ? "shooting" : suspicion.Matches ? "matches" : "close look")})"));
                }
                e.Had = e.Sighting.Identified;
                if (e.Sighting.Identified)
                {
                    any = true;
                    if (e.Sighting.Sees) level.Identify(e.Id, js, car, look, Crime.PlayerHeading, now, car == null || e.Distance <= LookRange);
                }
                best = Mathf.Max(best, (float)e.Sighting.Confidence);
            }
            if (n > 0) rayCursor = (rayCursor + rays) % n;
            RaysThisFrame = rays;
            Detection = best;
            AnyIdentified = any;
        }

        /// <summary>The units' cars (not while their officer is out) and the officers on foot, this frame.</summary>
        void Gather()
        {
            list.Clear();
            var force = Police.Force;
            foreach (var u in force.Units)
            {
                if (u.Officers > 0 || u.Abandoned) continue; // an emptied car sees nothing (lane playtest-fix)
                var c = force.Car(u);
                if (c == null) continue;
                var p = CrimeReporter.Engine(new WantedPoint(c.Pose.X, c.Pose.HasY ? c.Pose.Y : 0, c.Pose.Z));
                Take(u.Id, ObserverKind.Car, p + Vector3.up * CarEye, c.Pose.Yaw, u);
            }
            foreach (var o in Police.Officers)
            {
                if (o.Body == null) continue;
                Take(OfficerId(o), ObserverKind.Foot, o.At + Vector3.up * OfficerEye, OpenCity.CityData.CityPlacement.JsYawFromDegrees(o.Yaw), o);
            }
            if (Helicopter != null && Helicopter.Flying) Take(HelicopterId, ObserverKind.Air, Helicopter.At, Helicopter.Yaw, Helicopter);
            gone.Clear();
            foreach (var kv in eyes) if (kv.Value.Frame != frame) gone.Add(kv.Key);
            foreach (var id in gone) eyes.Remove(id);
        }

        void Take(string id, ObserverKind kind, Vector3 at, double yaw, object tag)
        {
            if (!eyes.TryGetValue(id, out var e))
            {
                e = new Eye { Id = id, Sighting = new Sighting(id, kind) };
                eyes[id] = e;
            }
            e.At = at; e.Yaw = yaw; e.Tag = tag; e.Frame = frame;
            list.Add(e);
        }

        bool Line(Eye e, Vector3 chest, WantedPoint js)
        {
            // the helicopter sees him only where its light is (its own line of sight is in Lit)
            if (e.Tag is PoliceHelicopter heli) return heli.Lit;
            if (Crime.UnitSees != null) return Crime.UnitSees(new WantedUnit(e.Id, CrimeReporter.Js(e.At), tag: e.Tag), js);
            return Crime.LineOfSight(e.At, chest);
        }

        static float Hash01(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char ch in s) h = (h ^ ch) * 16777619;
                return (h & 0xffff) / 65535f;
            }
        }

        /// <summary>Everything the eyes had forgotten (the stars gone: busted, escaped, cleared).</summary>
        void Forget()
        {
            foreach (var e in eyes.Values) { e.Sighting.Reset(); e.Line = false; e.NextRay = float.NegativeInfinity; }
            Detection = 0f;
            AnyIdentified = false;
        }

        // ---- crimes and noises ----------------------------------------------------------------------------------------------------

        /// <summary>A crime: whoever has the player in sight now saw it (identified at once); a shot is heard far round.</summary>
        void OnCommitted(string kind, Vector3 at, bool described)
        {
            if (Police == null || Police.Force == null || Motor == null) return;
            if (list.Count == 0 || list[0].Frame != frame) Gather();
            float now = Time.time;
            double night = Night != null ? Night() : 0;
            Vector3 me = Motor.transform.position, chest = me + Vector3.up * Target;
            var js = CrimeReporter.Js(me);
            foreach (var e in list)
            {
                Vector3 flat = me - e.At;
                flat.y = 0f;
                double off = PerceptionRules.OffAxis(e.Yaw, -flat.x, flat.z);
                if (Rules.InField(e.Sighting.Kind, flat.magnitude, off, night, e.Sighting.Alerted(now)) && Line(e, chest, js))
                {
                    bool knew = e.Sighting.Identified;
                    e.Sighting.Witness(now);
                    e.Line = true;
                    if (!knew) Debug.Log(FormattableString.Invariant($"[police] {e.Id} saw the {kind} ({flat.magnitude:0} m)"));
                }
            }
            if (kind == Crimes.Gunshot) Noise(NoiseKind.Gunshot, at);
        }

        /// <summary>A noise the player made at <paramref name="at"/> (engine): those within earshot turn to it; a shot or a crash heard
        /// while he is wanted and unseen moves the wanted area there.</summary>
        public void Noise(NoiseKind kind, Vector3 at)
        {
            if (Police == null || Police.Force == null || Crime == null) return;
            if (list.Count == 0 || list[0].Frame != frame) Gather();
            float now = Time.time;
            var js = CrimeReporter.Js(at);
            bool heard = false;
            double far = PerceptionRules.Earshot(kind);
            foreach (var e in list)
            {
                Vector3 flat = at - e.At;
                flat.y = 0f;
                float d = flat.magnitude;
                if (d > far) continue;
                bool clear = d <= far * 0.5 || Crime.LineOfSight(e.At, at + Vector3.up * 0.5f);
                if (!PerceptionRules.Hears(kind, d, clear)) continue;
                e.Sighting.Hear(kind, js.X, js.Z, now, Rules);
                heard = true;
            }
            if (!heard) return;
            Heard++;
            if (kind == NoiseKind.Gunshot || kind == NoiseKind.Crash) Crime.Level.Heard(js, now);
        }

        /// <summary>The player's car hit something (delta-v, m/s): a hard one is heard.</summary>
        public void Crash(Vector3 at, double deltaV)
        {
            if (deltaV >= CrashDeltaV) Noise(NoiseKind.Crash, at);
        }

        void Sprinting(Vector3 me, float now)
        {
            if (now < nextSprint || Crime.Vehicle?.Invoke() != null || Motor.PlanarSpeed < SprintSpeed) return;
            nextSprint = now + 0.5f;
            Noise(NoiseKind.Sprint, me);
        }
    }
}
