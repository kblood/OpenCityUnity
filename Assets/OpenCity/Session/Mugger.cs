using System;
using System.Collections.Generic;
using GameSystems.Crowd;
using GameSystems.Wanted;
using OpenCity.Crowd;
using OpenCity.Player;
using OpenCity.Wanted;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Mugging (lane mugging, BACKLOG 52): a gun aimed at a pedestrian within <see cref="MuggingRules.Reach"/> m makes them put their
    /// hands up; held on them for <see cref="MuggingRules.Hold"/> s they act on who they are (<see cref="MuggingEncounter"/>, GameSystems
    /// wanted 0.5.0): most drop their cash at their feet (<see cref="CashPickups"/>) and run, a student runs without paying, a regular
    /// squares up and swings at the player, a shopper pays and calls the police herself once she has run off. The crime is reported
    /// as the hands go up (<see cref="Crimes.Mugging"/>): whoever sees it can call it in, and E stops a call as for any crime. The hands
    /// up and the fists are laid over the walker's animated pose by two-bone IK after the Animator (as <see cref="WitnessGestures"/>).
    /// </summary>
    [DefaultExecutionOrder(410)]
    public sealed class Mugger : MonoBehaviour
    {
        /// <summary>The gun on someone: the aim ray passes this close to their middle (m), and still on them once held up (m).</summary>
        public const float AimWidth = 0.85f, HeldWidth = 1.2f;
        /// <summary>Eased in and out (s).</summary>
        public const float Ease = 0.25f;
        /// <summary>A note on the HUD after the encounter (s).</summary>
        public const float NoteSeconds = 2.5f;
        /// <summary>A victim who calls it in is let be found by the police's call (the phone out) this long after running (s).</summary>
        public const float CallAfter = 1.5f;
        public const string HandsUpPrompt = "Hands up!  Keep the gun on them";

        /// <summary>A person who could be held up: who and where their feet are (engine frame).</summary>
        public struct Person { public string Id; public Vector3 Feet; }

        /// <summary>The people on the street as the mugger sees them (the crowd, a test's stand-ins).</summary>
        public interface IVictims
        {
            /// <summary>People within <paramref name="radius"/> m of <paramref name="at"/> who can be held up now: standing, not running,
            /// cowering, fighting or on the phone.</summary>
            void Near(Vector3 at, float radius, List<Person> into);
            /// <summary>Where <paramref name="id"/> stands now; false once they are gone, down or someone else.</summary>
            bool Where(string id, out Vector3 feet);
            /// <summary>Nothing solid between <paramref name="a"/> and <paramref name="b"/>.</summary>
            bool Clear(Vector3 a, Vector3 b);
            /// <summary>Stops <paramref name="id"/> where they are, facing <paramref name="face"/>, for <paramref name="seconds"/>.</summary>
            void Hold(string id, Vector3 face, double seconds);
            /// <summary><paramref name="id"/> runs from <paramref name="from"/>.</summary>
            void RunFrom(string id, Vector3 from);
            /// <summary>The humanoid drawing <paramref name="id"/> now (null when not drawn as a rig).</summary>
            Animator Body(string id);
        }

        public IVictims Victims;
        public Transform Player;
        /// <summary>The camera's line through the crosshair while aiming a gun (null otherwise).</summary>
        public Func<Ray?> Aim;
        /// <summary>The player can mug now: on foot, in play, not down.</summary>
        public Func<bool> CanMug;
        /// <summary>The gun out is a long gun (shotgun, rifle).</summary>
        public Func<bool> LongGun;
        /// <summary>The district at an engine point (CashDrops.DistrictFactors' ids), for the cash dropped.</summary>
        public Func<Vector3, string> District;
        /// <summary>Where the cash goes.</summary>
        public CashPickups Cash;
        /// <summary>The crime, as the hands go up: where, the victim's id, whether the victim calls it in themselves.</summary>
        public event Action<Vector3, string, bool> Reported;
        /// <summary>A punch landed on the player (damage before the armour's share).</summary>
        public event Action<float> Punched;
        /// <summary>The same punch with where it came from (lane street-reactions: the impact's arc); before <see cref="Punched"/>.</summary>
        public event Action<Vector3, float> PunchedFrom;
        /// <summary>The encounter's events as they happen (the route and tests watch them).</summary>
        public event Action<MugEvent, string> Happened;

        public readonly MuggingEncounter Encounter = new MuggingEncounter();
        public int Seed = 5201;
        System.Random rng;

        /// <summary>The last cash dropped by a victim (0: none yet), and where.</summary>
        public int LastDropped { get; private set; }
        public Vector3 LastDropAt { get; private set; }
        public int Reports { get; private set; }
        /// <summary>Poses laid over a rig this frame.</summary>
        public int PosedThisFrame { get; private set; }

        /// <summary>The note on the HUD: the hands-up prompt while someone is held up, then what came of it for a moment.</summary>
        public string Prompt => Encounter.State == MuggingEncounter.Phase.HandsUp ? HandsUpPrompt : Time.time < noteUntil ? note : "";

        string note = "";
        float noteUntil;
        readonly List<Person> near = new List<Person>();
        /// <summary>Someone's arms posed: hands up or fists, from when, until when.</summary>
        struct Posed { public string Id; public bool Fists; public float Start, End; }
        readonly List<Posed> posed = new List<Posed>();
        readonly Dictionary<Animator, (LimbIK left, LimbIK right)> arms = new Dictionary<Animator, (LimbIK, LimbIK)>();
        /// <summary>Victims who call it in themselves, by when they ran off (released to the call after <see cref="CallAfter"/> s).</summary>
        readonly Dictionary<string, float> ranOff = new Dictionary<string, float>();
        readonly Dictionary<string, float> left = new Dictionary<string, float>();

        void Awake() => rng = new System.Random(Seed);

        public void Reseed(int seed) { Seed = seed; rng = new System.Random(seed); }

        /// <summary>Whether the victim <paramref name="id"/> is free to make their call (CrowdWitnesses.WalkerVictims): not while their
        /// hands are up, only once they have run off.</summary>
        public bool Released(string id) => id != null && id != Encounter.Target && ranOff.TryGetValue(id, out float at) && Time.time - at >= CallAfter;

        /// <summary>How long a victim who ran off is no ordinary witness (the crowd's flee lasts 5.2 s).</summary>
        public const float RunSeconds = 6f;

        /// <summary>Whether <paramref name="id"/> is the mugging's victim now: the gun on them, or running off (CrowdWitnesses.Busy),
        /// so the crime's witness search does not make them duck where they stand.</summary>
        public bool Involved(string id) =>
            id != null && (id == Encounter.Target || (left.TryGetValue(id, out float at) && Time.time - at < RunSeconds));

        void Update()
        {
            if (Victims == null || Player == null) return;
            double now = Time.timeAsDouble;
            bool can = CanMug == null || CanMug();
            if (!can)
            {
                var phase = Encounter.State;
                if (phase == MuggingEncounter.Phase.HandsUp || phase == MuggingEncounter.Phase.Fighting) End(Encounter.Target, phase == MuggingEncounter.Phase.HandsUp ? MugEvent.Cancelled : MugEvent.FightOver);
                else if (phase == MuggingEncounter.Phase.Tracking) Encounter.Abort();
                return;
            }
            Ray? aim = Aim?.Invoke();
            string target = Encounter.Target;
            bool held = false;
            string aimed = null;
            if (aim.HasValue)
            {
                if (target != null && Encounter.State == MuggingEncounter.Phase.HandsUp) held = OnThem(aim.Value, target, MuggingRules.KeepReach, HeldWidth);
                aimed = Aimed(aim.Value);
            }
            if (target != null && !Victims.Where(target, out _) && Encounter.State != MuggingEncounter.Phase.Tracking)
            {
                // the person went down (shot) or is gone: no outcome
                Encounter.Abort();
                Unpose(target);
                return;
            }
            var e = Encounter.Tick(now, aimed, held, LongGun != null && LongGun());
            if (e == MugEvent.None || e == MugEvent.Tracking) return;
            Handle(e);
        }

        void Handle(MugEvent e)
        {
            string id = e == MugEvent.HandsUp || e == MugEvent.FightBack || e == MugEvent.Punch ? Encounter.Target : Encounter.LastTarget;
            Vector3 me = Player.position;
            Victims.Where(id, out Vector3 feet);
            switch (e)
            {
                case MugEvent.HandsUp:
                    Victims.Hold(id, me, MuggingRules.Hold + MuggingRules.FightSeconds + 1.0);
                    Pose(id, false, (float)MuggingRules.Hold + 0.6f);
                    Reports++;
                    Reported?.Invoke(feet, id, MuggingRules.VictimCalls(Encounter.Outcome));
                    Debug.Log(FormattableString.Invariant($"[mugging] {id} ({Encounter.Archetype}) puts their hands up, will {Encounter.Outcome}"));
                    break;
                case MugEvent.Paid:
                    Drop(id, feet, me);
                    RunOff(id, me);
                    if (MuggingRules.VictimCalls(Encounter.LastOutcome)) Note("They dropped their cash - and will call the police");
                    else Note("They dropped their cash");
                    break;
                case MugEvent.Fled:
                    RunOff(id, me);
                    Note("They ran");
                    break;
                case MugEvent.Cancelled:
                    RunOff(id, me);
                    Note("You let them go");
                    break;
                case MugEvent.FightBack:
                    Victims.Hold(id, me, MuggingRules.FightSeconds + 0.3);
                    Pose(id, true, (float)MuggingRules.FightSeconds);
                    Note("They fight back!");
                    break;
                case MugEvent.Punch:
                    if (Flat(feet, me) > MuggingRules.PunchReach) break;
                    PunchedFrom?.Invoke(feet, (float)MuggingRules.PunchDamage);
                    Punched?.Invoke((float)MuggingRules.PunchDamage);
                    break;
                case MugEvent.FightOver:
                    RunOff(id, me);
                    break;
            }
            Happened?.Invoke(e, id);
        }

        void End(string id, MugEvent e)
        {
            Encounter.Abort();
            if (id == null) return;
            RunOff(id, Player.position);
            Happened?.Invoke(e, id);
        }

        void RunOff(string id, Vector3 from)
        {
            Unpose(id);
            Victims.RunFrom(id, from);
            if (MuggingRules.VictimCalls(Encounter.LastOutcome) && Encounter.LastTarget == id) ranOff[id] = Time.time;
            if (ranOff.Count > 32) ranOff.Clear();
            if (left.Count > 32) left.Clear();
            left[id] = Time.time;
        }

        /// <summary>The victim's cash at their feet, a step toward the player (so it lies clear of where they stood).</summary>
        void Drop(string id, Vector3 feet, Vector3 me)
        {
            if (Cash == null) return;
            var arch = Encounter.Archetype ?? MuggingRules.ArchetypeOf(id);
            int amount = GameSystems.PlayerState.CashDrops.Amount(arch.Cash, District?.Invoke(feet), rng.NextDouble());
            Vector3 to = me - feet;
            to.y = 0f;
            Vector3 at = feet + (to.sqrMagnitude > 1e-3f ? to.normalized * 0.45f : Vector3.zero);
            if (Cash.Drop(amount, at, "mugging") > 0)
            {
                LastDropped = amount;
                LastDropAt = at;
                Debug.Log(FormattableString.Invariant($"[mugging] {id} dropped ${amount} at ({at.x:0.0}, {at.z:0.0})"));
            }
        }

        void Note(string text) { note = text; noteUntil = Time.time + NoteSeconds; }

        /// <summary>The person the aim is on within reach, in sight and free to be held up (the nearest to the line).</summary>
        string Aimed(Ray aim)
        {
            near.Clear();
            Vector3 me = Player.position;
            Victims.Near(me, (float)MuggingRules.Reach, near);
            string best = null;
            float bestOff = AimWidth;
            foreach (var p in near)
            {
                if (!Encounter.Muggable(p.Id)) continue;
                if (Flat(p.Feet, me) > MuggingRules.Reach) continue;
                float off = Off(aim, p.Feet);
                if (off >= bestOff) continue;
                if (!Victims.Clear(me + Vector3.up * 1.4f, p.Feet + Vector3.up * 1.2f)) continue;
                best = p.Id;
                bestOff = off;
            }
            return best;
        }

        bool OnThem(Ray aim, string id, double reach, float width)
        {
            if (!Victims.Where(id, out Vector3 feet)) return false;
            Vector3 me = Player.position;
            return Flat(feet, me) <= reach && Off(aim, feet) <= width && Victims.Clear(me + Vector3.up * 1.4f, feet + Vector3.up * 1.2f);
        }

        /// <summary>How far the aim line passes from a person's middle (their body from the hips to the head), in front of the camera.</summary>
        public static float Off(Ray aim, Vector3 feet)
        {
            float best = float.PositiveInfinity;
            for (float h = 0.8f; h <= 1.61f; h += 0.4f)
            {
                Vector3 to = feet + Vector3.up * h - aim.origin;
                float along = Vector3.Dot(to, aim.direction);
                if (along <= 0f) continue;
                best = Mathf.Min(best, (to - aim.direction * along).magnitude);
            }
            return best;
        }

        static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }

        // ---- the poses ------------------------------------------------------------------------------------------------------------

        void Pose(string id, bool fists, float seconds)
        {
            Unpose(id);
            float now = Time.time;
            posed.Add(new Posed { Id = id, Fists = fists, Start = now, End = now + seconds });
        }

        /// <summary>Eases the pose of <paramref name="id"/> out from now.</summary>
        void Unpose(string id)
        {
            float now = Time.time;
            for (int i = 0; i < posed.Count; i++)
            {
                var p = posed[i];
                if (p.Id != id || p.End <= now) continue;
                p.End = now;
                posed[i] = p;
            }
        }

        void LateUpdate()
        {
            PosedThisFrame = 0;
            if (Victims == null) return;
            float now = Time.time;
            for (int i = posed.Count - 1; i >= 0; i--)
            {
                var p = posed[i];
                if (now > p.End + Ease) { posed.RemoveAt(i); continue; }
                var anim = Victims.Body(p.Id);
                if (anim == null || !anim.isHuman) continue;
                if (!arms.TryGetValue(anim, out var arm)) arms[anim] = arm = (LimbIK.LeftArm(anim), LimbIK.RightArm(anim));
                if (arm.left.Upper == null || arm.right.Upper == null) continue;
                float w = Mathf.Clamp01((now - p.Start) / Ease) * Mathf.Clamp01((p.End + Ease - now) / Ease);
                if (w <= 0f) continue;
                if (p.Fists) Fists(anim, arm.left, arm.right, w, now - p.Start);
                else HandsUp(arm.left, arm.right, w);
                PosedThisFrame++;
            }
            if (arms.Count > 32) arms.Clear();
        }

        /// <summary>Both hands up by the head, palms out, elbows bent out to the sides (DriverReactions' standing hands up).</summary>
        public static void HandsUp(LimbIK left, LimbIK right, float w)
        {
            float e = w * w * (3f - 2f * w);
            Vector3 l = left.Upper.position, r = right.Upper.position, up = Vector3.up;
            Vector3 side = Vector3.ProjectOnPlane(r - l, up);
            if (side.sqrMagnitude < 1e-4f) return;
            side.Normalize();
            Vector3 fwd = Vector3.Cross(side, up);
            left.Solve(l + up * 0.42f + fwd * 0.08f - side * 0.2f, e, l - side * 0.4f - up * 0.05f + fwd * 0.15f);
            right.Solve(r + up * 0.42f + fwd * 0.08f + side * 0.2f, e, r + side * 0.4f - up * 0.05f + fwd * 0.15f);
        }

        /// <summary>Fists up before the face, the right one thrown forward at each punch.</summary>
        void Fists(Animator anim, LimbIK left, LimbIK right, float w, float t)
        {
            float e = w * w * (3f - 2f * w);
            Vector3 l = left.Upper.position, r = right.Upper.position, up = Vector3.up;
            Vector3 side = Vector3.ProjectOnPlane(r - l, up);
            if (side.sqrMagnitude < 1e-4f) return;
            side.Normalize();
            Vector3 fwd = Vector3.Cross(side, up);
            float jab = 0f;
            foreach (double at in MuggingRules.PunchTimes)
            {
                float d = t - (float)at + 0.12f; // the fist lands at the punch time
                if (d > 0f && d < 0.3f) jab = Mathf.Max(jab, Mathf.Sin(d / 0.3f * Mathf.PI));
            }
            left.Solve(l + up * 0.12f + fwd * 0.3f + side * 0.08f, e, l - side * 0.3f - up * 0.3f);
            right.Solve(r + up * (0.12f + 0.05f * jab) + fwd * (0.3f + 0.3f * jab) - side * (0.08f + 0.1f * jab), e, r + side * 0.3f - up * 0.3f);
        }
    }

    /// <summary>The session's crowd as the mugger's people (<see cref="Mugger.IVictims"/>).</summary>
    public sealed class CrowdVictims : Mugger.IVictims
    {
        readonly Func<CrowdDirector> crowd;
        readonly Func<OpenCity.Combat.CrowdDamage> harm;
        readonly CrimeReporter crime;
        readonly List<CrowdDirector.Walker> walkers = new List<CrowdDirector.Walker>();

        public CrowdVictims(Func<CrowdDirector> crowd, Func<OpenCity.Combat.CrowdDamage> harm, CrimeReporter crime)
        {
            this.crowd = crowd;
            this.harm = harm;
            this.crime = crime;
        }

        public static string Id(int slot, int generation) => $"walker:{slot}#{generation}";

        /// <summary>The slot and generation of a walker id ("walker:12#3").</summary>
        public static bool Parse(string id, out int slot, out int generation)
        {
            slot = generation = -1;
            if (id == null || !id.StartsWith("walker:", StringComparison.Ordinal)) return false;
            int hash = id.IndexOf('#');
            return hash > 7 && int.TryParse(id.Substring(7, hash - 7), out slot) && int.TryParse(id.Substring(hash + 1), out generation);
        }

        static bool Busy(string mode) => mode == "flee" || mode == "cower" || mode == "fight" || mode == "report";

        /// <summary>Lane mission-objectives: walkers who are no victims (a mission's guard or contact), by id.</summary>
        public Func<string, bool> Exclude;

        public void Near(Vector3 at, float radius, List<Mugger.Person> into)
        {
            var c = crowd();
            if (c == null || !c.Running) return;
            walkers.Clear();
            c.WalkersNear(at, radius, walkers);
            var h = harm();
            foreach (var w in walkers)
            {
                if (Busy(w.Mode)) continue;
                if (Exclude != null && Exclude(Id(w.Slot, w.Generation))) continue;
                if (h != null && h.StateOf(w.Slot, w.Generation) != GameSystems.HitReact.BodyState.Standing) continue;
                into.Add(new Mugger.Person { Id = Id(w.Slot, w.Generation), Feet = Feet(c, w) });
            }
        }

        static Vector3 Feet(CrowdDirector c, in CrowdDirector.Walker w) =>
            c.Rigs != null && c.Rigs.TryBound(w.Slot, out var body) && body != null && body.Generation == w.Generation ? body.transform.position : c.EngineOf(w);

        public bool Where(string id, out Vector3 feet)
        {
            feet = default;
            var c = crowd();
            if (c == null || !c.Running || !Parse(id, out int slot, out int generation)) return false;
            int i = c.Present(slot, generation);
            if (i < 0) return false;
            var h = harm();
            if (h != null && h.StateOf(slot, generation) != GameSystems.HitReact.BodyState.Standing) return false;
            feet = Feet(c, c.DrawnAt(i));
            return true;
        }

        public bool Clear(Vector3 a, Vector3 b) => crime == null || crime.LineOfSight(a, b);

        public void Hold(string id, Vector3 face, double seconds)
        {
            var c = crowd();
            if (c == null || !c.Running || !Parse(id, out int slot, out int generation)) return;
            c.ToBrowser(face, out double fx, out double fz);
            c.OnWorker((sim, now) =>
            {
                var a = Actor(sim, slot, generation);
                if (a == null) return;
                a.FleeUntil = 0;
                sim.Hold(a, seconds, now, true, fx, fz, "mugged");
            });
        }

        public void RunFrom(string id, Vector3 from)
        {
            var c = crowd();
            if (c == null || !c.Running || !Parse(id, out int slot, out int generation)) return;
            c.ToBrowser(from, out double fx, out double fz);
            c.OnWorker((sim, now) =>
            {
                var a = Actor(sim, slot, generation);
                if (a == null) return;
                a.ActivityUntil = 0;
                sim.Flee(a, fx, fz, now);
            });
        }

        static CrowdActor Actor(CrowdSim sim, int slot, int generation)
        {
            foreach (var a in sim.Actors) if (a.Index == slot) return a.Generation == generation && !a.Dead && !a.Expired ? a : null;
            return null;
        }

        public Animator Body(string id)
        {
            var c = crowd();
            if (c == null || c.Rigs == null || !Parse(id, out int slot, out int generation)) return null;
            return c.Rigs.TryBound(slot, out var body) && body != null && body.Generation == generation && !body.Culled ? body.Animator : null;
        }
    }
}
