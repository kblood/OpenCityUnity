using System;
using System.Collections.Generic;
using System.Globalization;
using GameSystems.Crowd;
using OpenCity.Combat;

namespace OpenCity.Crowd
{
    /// <summary>What a mission walker does: stands a post (<see cref="Guard"/>) or walks to a meeting point and waits there (<see cref="Contact"/>).</summary>
    public enum MissionWalkerRole { Guard, Contact }

    /// <summary>
    /// A mission walker as the worker last saw it (browser frame): whether the crowd has it (<see cref="Present"/>: false before it is
    /// placed, after a tier change until it is placed again, and once its slot was given to someone else), alive (false once it was
    /// killed), knocked down, running, and for a contact at its goal (a guard: standing its post). <see cref="Id"/> is its witness id
    /// ("walker:slot#generation"), null until placed.
    /// </summary>
    public struct MissionWalkerState
    {
        public bool Present, Alive, Down, Fleeing, Arrived;
        public double X, Z;
        public string Id;
    }

    /// <summary>
    /// Scripted walkers on top of the crowd (lane mission-objectives): a mission's guards and contacts are ordinary crowd walkers
    /// pinned to it (<see cref="CrowdActor.Protected"/> and a <see cref="CrowdActor.Fixture"/>: never recycled or trimmed, not shoved
    /// by the player, never jaywalking). A guard stands its post facing a point (mode "guard") and walks back to it over the walk graph
    /// when pushed off; with <see cref="RunFrom"/> it keeps running from the player. A contact walks the sidewalks (<see cref="Route(WalkGraph, WalkLink, double, double, List{WalkLink})"/>)
    /// to its goal at its own pace and waits there facing the player (mode "contact"). Both run from gunfire as anyone does.
    /// The crowd's simulation runs on its worker: <see cref="Tick"/> (main thread, every frame) posts one pass to it
    /// (<see cref="CrowdDirector.OnWorker"/>, the same delegate each time and never two at once) which places the queued walkers,
    /// re-asserts each one's orders and copies its state into a snapshot the main thread reads under a lock (<see cref="State"/>).
    /// A tier change makes a new <see cref="CrowdDirector"/>: the walkers are placed again in it where they were last seen.
    /// Kills come from <see cref="CrowdDamage.Harmed"/> on the crowd's object. Positions are the browser's frame (x east, z south).
    /// </summary>
    public sealed class MissionWalkers
    {
        /// <summary>The fixture name the crowd sees on a mission walker.</summary>
        public const string FixtureName = "mission";
        /// <summary>A hold lasts this long (s) and is renewed when less than <see cref="HoldRenew"/> s of it is left: a renewal
        /// makes the crowd step everyone at its next tick, so it is not done every frame.</summary>
        public const double HoldSeconds = 2, HoldRenew = 1;
        /// <summary>A guard pushed this far (m, flat) from where it stands walks back to its post, and stops within
        /// <see cref="ReturnReach"/> of it (its post's point on the walk line).</summary>
        public const double PushedOff = 0.6, ReturnReach = 0.5;
        /// <summary>A contact is there within this much (m, flat) of its goal point (or of the goal's point on the walk line); sent more
        /// than <see cref="StrayOff"/> m from it (a flee) it walks back.</summary>
        public const double ArriveReach = 1.2, StrayOff = 3;
        /// <summary>A walker running from the player runs again (the escape planned anew from where the player is) when less than this
        /// is left of its flee (s): the crowd's flee ends in 1.4 s of cowering, which a guard on the run never reaches.</summary>
        public const double RefleeLeft = 1.5;
        /// <summary>A route the crowd cleared is planned again at most this often (s).</summary>
        public const double ReplanSeconds = 0.5;
        /// <summary>What a crossing costs a route on top of its length (m): the wait for the walk signal.</summary>
        public const double CrossingCost = 6;

        sealed class Entry
        {
            public int Handle;
            public MissionWalkerRole Role;
            public double PostX, PostZ, FaceX, FaceZ, GoalX, GoalZ, Pace;
            public bool HasGoal;
            /// <summary>Where it is placed next: the spawn point, or after a tier change where it was last seen.</summary>
            public double SpawnX, SpawnZ;
            /// <summary>Main thread's orders and what it heard.</summary>
            public bool Run, Releasing, Killed;
            // worker side (under the lock too)
            public CrowdActor Actor;
            public int Generation;
            public string Id;
            /// <summary>The slot was lost (expired, recycled): never placed again in this crowd.</summary>
            public bool Gone;
            public bool WasDead, Seen, Arrived, Returning;
            /// <summary>The goal (contact) or post (guard) on its walk line, and the line.</summary>
            public WalkLink Target;
            public double TargetX, TargetZ;
            /// <summary>The last link of the route planned to <see cref="Target"/> (null: none planned).</summary>
            public WalkLink Final;
            public double ReplanAt;
            /// <summary>Where a guard stands now (its post, or where it stopped on the way back to it).</summary>
            public double AnchorX, AnchorZ;
            public MissionWalkerState State;
        }

        readonly Func<CrowdDirector> crowd;
        readonly object gate = new object();
        readonly List<Entry> entries = new List<Entry>();
        readonly Action<CrowdSim, double> step;
        readonly Action<CrowdDamage.Report> onHarmed;
        readonly Search search = new Search();
        int nextHandle = 1;
        CrowdDirector director;
        CrowdDamage damage;
        /// <summary>Under the lock: a pass is posted to the worker and has not run; the simulation it was posted for.</summary>
        bool inFlight;
        CrowdSim expected;
        double playerX, playerZ;

        /// <param name="crowd">The crowd now (<c>() =&gt; CrowdDirector.Active</c> works): read every <see cref="Tick"/>, so a new one
        /// after a tier change is found.</param>
        public MissionWalkers(Func<CrowdDirector> crowd)
        {
            this.crowd = crowd ?? throw new ArgumentNullException(nameof(crowd));
            step = Step;
            onHarmed = OnHarmed;
        }

        /// <summary>The walkers spawned and not yet released.</summary>
        public int Count { get { lock (gate) return entries.Count; } }

        /// <summary>
        /// A mission walker at (<paramref name="x"/>, <paramref name="z"/>) (browser frame), facing point (<paramref name="faceX"/>,
        /// <paramref name="faceZ"/>): a guard holds there; a contact walks to (<paramref name="goalX"/>, <paramref name="goalZ"/>) at
        /// <paramref name="pace"/> m/s (without a goal it waits where it stands). Queued until the crowd runs; returns its handle (1 and up).
        /// </summary>
        /// <summary>Worker passes posted and run, and why the last placing failed (for the smoke and tests).</summary>
        public int Posted, Stepped;
        public string Miss;

        public int Spawn(MissionWalkerRole role, double x, double z, double faceX, double faceZ, double? goalX = null, double? goalZ = null, double pace = 1.35)
        {
            if (!(pace > 0) || double.IsInfinity(pace)) pace = 1.35;
            var e = new Entry
            {
                Role = role, PostX = x, PostZ = z, SpawnX = x, SpawnZ = z, FaceX = faceX, FaceZ = faceZ, Pace = pace,
                HasGoal = goalX.HasValue && goalZ.HasValue, GoalX = goalX ?? x, GoalZ = goalZ ?? z,
                AnchorX = x, AnchorZ = z,
            };
            e.State = new MissionWalkerState { Alive = true, X = x, Z = z };
            lock (gate)
            {
                e.Handle = nextHandle++;
                entries.Add(e);
            }
            return e.Handle;
        }

        /// <summary>The walker's state as the worker last saw it; false for an unknown (or released) handle.</summary>
        public bool State(int handle, out MissionWalkerState state)
        {
            lock (gate)
            {
                var e = Find(handle);
                state = e != null ? e.State : default;
                return e != null;
            }
        }

        /// <summary>The walker runs from the player, and keeps running while <paramref name="on"/> (any role; meant for a guard). Off,
        /// its flee runs out and it goes back to its orders.</summary>
        public void RunFrom(int handle, bool on)
        {
            lock (gate)
            {
                var e = Find(handle);
                if (e != null) e.Run = on;
            }
        }

        /// <summary>
        /// Lets the walker go: unpinned, it walks on as anyone (one the player never saw leaves the crowd instead). Its handle is
        /// unknown from then on.
        /// </summary>
        public void Release(int handle)
        {
            lock (gate)
            {
                for (int i = 0; i < entries.Count; i++)
                    if (entries[i].Handle == handle) { ReleaseAt(i); return; }
            }
        }

        /// <summary><see cref="Release"/> for every walker.</summary>
        public void ReleaseAll()
        {
            lock (gate)
                for (int i = entries.Count - 1; i >= 0; i--) ReleaseAt(i);
        }

        /// <summary>Whether <paramref name="walkerId"/> ("walker:slot#generation") is a mission walker now: keep it out of witnesses
        /// and muggings.</summary>
        public bool Involved(string walkerId)
        {
            if (walkerId == null) return false;
            lock (gate)
            {
                foreach (var e in entries)
                    if (!e.Gone && e.Id != null && string.Equals(e.Id, walkerId, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// Main thread, every frame, with the player's position (browser frame): follows the crowd (a new one after a tier change gets
        /// the walkers again, where they were last seen; its <see cref="CrowdDamage"/> is listened to) and posts the next worker pass
        /// once the last one ran.
        /// </summary>
        public void Tick(double playerX, double playerZ)
        {
            var c = crowd();
            if (c == null) c = null; // a destroyed crowd is none
            if (!ReferenceEquals(c, director)) Follow(c);
            if (director == null || !director.Running) return;
            if (damage == null)
            {
                damage = director.GetComponent<CrowdDamage>();
                if (damage != null) damage.Harmed += onHarmed;
            }
            var sim = director.Sim;
            lock (gate)
            {
                this.playerX = playerX;
                this.playerZ = playerZ;
                if (inFlight || entries.Count == 0 || sim == null) return;
                inFlight = true;
                expected = sim;
                Posted++;
            }
            director.OnWorker(step);
        }

        // ---- main thread ---------------------------------------------------------------------------------------------------------

        Entry Find(int handle)
        {
            foreach (var e in entries) if (e.Handle == handle) return e;
            return null;
        }

        /// <summary>Under the lock: one never placed goes at once, a placed one at the next worker pass.</summary>
        void ReleaseAt(int i)
        {
            var e = entries[i];
            if (e.Actor == null) entries.RemoveAt(i);
            else e.Releasing = true;
        }

        /// <summary>A new crowd (or none): the old one's walkers are forgotten and placed again in the new one where they were.</summary>
        void Follow(CrowdDirector c)
        {
            if ((object)damage != null) damage.Harmed -= onHarmed;
            damage = null;
            director = c;
            lock (gate)
            {
                inFlight = false;
                expected = null;
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    var e = entries[i];
                    if (e.Releasing) { entries.RemoveAt(i); continue; }
                    // placed again in the new crowd where last seen (one whose slot was lost too: it is still in the mission)
                    e.SpawnX = e.State.X;
                    e.SpawnZ = e.State.Z;
                    e.Gone = e.Killed;
                    e.Actor = null;
                    e.Id = null;
                    e.Target = e.Final = null;
                    e.Returning = false;
                    e.WasDead = false;
                    e.ReplanAt = 0;
                    e.State.Present = false;
                    e.State.Down = e.State.Fleeing = false;
                    e.State.Id = null;
                }
            }
        }

        void OnHarmed(CrowdDamage.Report r)
        {
            if (!r.Killed || r.Victim == null) return;
            lock (gate)
            {
                foreach (var e in entries)
                {
                    if (e.Id == null || !string.Equals(e.Id, r.Victim, StringComparison.Ordinal)) continue;
                    e.Killed = true;
                    e.State.Alive = false;
                    e.State.Down = false;
                }
            }
        }

        // ---- worker --------------------------------------------------------------------------------------------------------------

        /// <summary>The worker's pass (before the crowd's tick): places, orders and reads every mission walker.</summary>
        void Step(CrowdSim sim, double now)
        {
            lock (gate)
            {
                if (!ReferenceEquals(sim, expected)) return; // posted to a crowd since replaced
                inFlight = false;
                Stepped++;
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    var e = entries[i];
                    OpenCity.Smoke.StallWatch.Worker = "walkers: #" + e.Handle + (e.Actor == null ? " place" : " orders");
                    if (e.Releasing)
                    {
                        Let(sim, e);
                        entries.RemoveAt(i);
                        continue;
                    }
                    if (e.Actor == null)
                    {
                        if (e.Gone || e.Killed || !Place(sim, e, now)) continue;
                    }
                    var a = e.Actor;
                    if (a.Expired || a.Generation != e.Generation)
                    {
                        // the slot is someone else's (or nobody's): taken down and then gone is a death
                        if (e.WasDead) e.Killed = true;
                        e.Actor = null;
                        e.Gone = true;
                        e.State.Present = false;
                        e.State.Alive = !e.Killed;
                        e.State.Down = e.State.Fleeing = false;
                        continue;
                    }
                    e.WasDead = a.Dead;
                    if (a.Visible && !a.HiddenSimulated) e.Seen = true;
                    a.Protected = true;
                    a.Fixture = FixtureName;
                    if (!a.Dead && !e.Killed)
                    {
                        a.Pace = e.Pace;
                        if (e.Run) RunAway(sim, e, a, now);
                        else if (e.Role == MissionWalkerRole.Guard) Guard(sim, e, a, now);
                        else Contact(sim, e, a, now);
                    }
                    e.State.Present = true;
                    e.State.Alive = !e.Killed;
                    e.State.Down = a.Dead && !e.Killed;
                    e.State.Fleeing = !a.Dead && a.FleeUntil > now;
                    e.State.Arrived = !a.Dead && !e.Killed && (e.Role == MissionWalkerRole.Contact
                        ? e.Arrived
                        : !e.Run && !e.Returning && !(a.FleeUntil > now));
                    e.State.X = a.X;
                    e.State.Z = a.Z;
                    e.State.Id = e.Id;
                }
                OpenCity.Smoke.StallWatch.Worker = "walkers: out";
            }
        }

        /// <summary>A slot for the walker (a free one first, else the farthest ordinary walker, one out of sight before one in it),
        /// made a new person standing at its spawn point on its walk line, pinned.</summary>
        bool Place(CrowdSim sim, Entry e, double now)
        {
            var graph = sim.Graph;
            var line = graph.Nearest(e.SpawnX, e.SpawnZ);
            if (line.Edge == null) { Miss = "no walk line near the spawn"; return false; }
            var pick = Pick(sim, e.SpawnX, e.SpawnZ, now);
            if (pick == null) { Miss = $"no walker free of {sim.Ambient.Count}"; return false; }
            Miss = null;
            // stand on the line facing the way it goes: toward the goal (a contact) or the point it faces (a guard)
            double wx = e.Role == MissionWalkerRole.Contact && e.HasGoal ? e.GoalX : e.FaceX;
            double wz = e.Role == MissionWalkerRole.Contact && e.HasGoal ? e.GoalZ : e.FaceZ;
            var edge = line.Edge;
            if ((edge.To.X - edge.From.X) * (wx - e.SpawnX) + (edge.To.Z - edge.From.Z) * (wz - e.SpawnZ) < 0) edge = edge.Twin;
            sim.Recycle(pick, e.SpawnX, graph.Curb, e.SpawnZ, edge, true, line.X, line.Y, line.Z);
            pick.Protected = true; // after Recycle, which clears both
            pick.Fixture = FixtureName;
            pick.Pace = e.Pace;
            e.Actor = pick;
            e.Generation = pick.Generation;
            e.Id = "walker:" + pick.Index.ToString(CultureInfo.InvariantCulture) + "#" + pick.Generation.ToString(CultureInfo.InvariantCulture);
            e.Gone = false;
            e.WasDead = false;
            e.Final = null;
            e.ReplanAt = 0;
            e.Returning = false;
            var target = e.Role == MissionWalkerRole.Contact ? graph.Nearest(e.GoalX, e.GoalZ) : graph.Nearest(e.PostX, e.PostZ);
            e.Target = target.Edge;
            e.TargetX = target.X;
            e.TargetZ = target.Z;
            if (e.Role == MissionWalkerRole.Contact)
            {
                if (!e.HasGoal) e.Arrived = true;
                else if (e.Arrived && !There(e, pick)) e.Arrived = false;
                if (!e.Arrived) Steer(sim, e, pick, now);
                else Keep(sim, pick, now, playerX, playerZ, "contact");
            }
            else if (WalkGraph.Flat(pick.X, pick.Z, e.AnchorX, e.AnchorZ) <= PushedOff) Keep(sim, pick, now, e.FaceX, e.FaceZ, "guard");
            return true;
        }

        static CrowdActor Pick(CrowdSim sim, double x, double z, double now)
        {
            CrowdActor best = null;
            double far = -1;
            bool bestHidden = false;
            foreach (var a in sim.Ambient)
            {
                if (a.Reserved) continue;
                if (a.Expired) return a;
                if (a.Dead || a.Protected || a.Fixture != null || a.FleeUntil > now || a.Conversation != null || a.OnCrossing ||
                    a.ReportUntil > now || a.FightUntil > now || a.ActivityUntil > now) continue;
                bool hidden = a.HiddenSimulated;
                double d = WalkGraph.Flat(a.X, a.Z, x, z);
                if (best == null || hidden && !bestHidden || hidden == bestHidden && d > far)
                {
                    best = a;
                    far = d;
                    bestHidden = hidden;
                }
            }
            return best;
        }

        /// <summary>A released walker: unpinned and walking on, or gone if the player never saw it.</summary>
        void Let(CrowdSim sim, Entry e)
        {
            var a = e.Actor;
            e.Actor = null;
            e.Gone = true;
            if (a == null || a.Expired || a.Generation != e.Generation) return;
            a.Protected = false;
            a.Fixture = null;
            if (a.Dead) return; // the body is CrowdDamage's
            if (!e.Seen)
            {
                sim.Expire(a);
                return;
            }
            a.ActivityUntil = 0;
            a.Activity = "idle";
            a.IdleUntil = 0;
            a.Route.Clear();
            a.Destination = null; // the next corner plans an ordinary walk
            a.Pace = 1.08 + 0.13 * (a.Index % 3); // the crowd's own pace for the slot (CrowdSim.Recycle)
        }

        void RunAway(CrowdSim sim, Entry e, CrowdActor a, double now)
        {
            e.Returning = false;
            e.Final = null;
            if (a.FleeUntil - now >= RefleeLeft) return;
            a.FleeUntil = now; // a fresh escape from where the player is now
            sim.Flee(a, playerX, playerZ, now);
        }

        void Guard(CrowdSim sim, Entry e, CrowdActor a, double now)
        {
            if (a.FleeUntil > now)
            {
                // running from gunfire (or the last of a run from the player): back to the post once it is over
                e.Returning = false;
                e.Final = null;
                return;
            }
            if (!e.Returning && WalkGraph.Flat(a.X, a.Z, e.AnchorX, e.AnchorZ) > PushedOff)
            {
                e.Returning = true;
                e.Final = null;
                e.ReplanAt = 0;
                a.ActivityUntil = 0;
                a.Activity = "idle";
            }
            if (e.Returning)
            {
                if (!Reached(e, a, ReturnReach))
                {
                    Steer(sim, e, a, now);
                    return;
                }
                // back (or nowhere to walk to): it stands here now
                e.Returning = false;
                e.Final = null;
                e.AnchorX = a.X;
                e.AnchorZ = a.Z;
                a.Route.Clear();
                a.Destination = a.Goal;
            }
            Keep(sim, a, now, e.FaceX, e.FaceZ, "guard");
        }

        void Contact(CrowdSim sim, Entry e, CrowdActor a, double now)
        {
            if (a.FleeUntil > now)
            {
                e.Final = null; // the flee cleared its route
                return;
            }
            if (e.Arrived && e.HasGoal && e.Target != null && WalkGraph.Flat(a.X, a.Z, e.TargetX, e.TargetZ) > StrayOff &&
                WalkGraph.Flat(a.X, a.Z, e.GoalX, e.GoalZ) > StrayOff)
            {
                e.Arrived = false; // run off from its goal: walk back
                e.Final = null;
                e.ReplanAt = 0;
                a.ActivityUntil = 0;
                a.Activity = "idle";
            }
            if (!e.Arrived)
            {
                if (!There(e, a))
                {
                    Steer(sim, e, a, now);
                    return;
                }
                e.Arrived = true;
                e.Final = null;
                a.Route.Clear();
                a.Destination = a.Goal;
            }
            Keep(sim, a, now, playerX, playerZ, "contact");
        }

        static bool There(Entry e, CrowdActor a) => WalkGraph.Flat(a.X, a.Z, e.GoalX, e.GoalZ) <= ArriveReach || Reached(e, a, ArriveReach);

        /// <summary>Within <paramref name="reach"/> (m, flat) of the target point, or level with it on its line (within the line's
        /// width): a walker off the line by its steering still gets there. True without a target.</summary>
        static bool Reached(Entry e, CrowdActor a, double reach)
        {
            if (e.Target == null) return true;
            if (WalkGraph.Flat(a.X, a.Z, e.TargetX, e.TargetZ) <= reach) return true;
            var edge = a.Edge;
            if (edge == null || edge.Edge != e.Target.Edge || !(edge.Length > 0)) return false;
            double ux = (edge.To.X - edge.From.X) / edge.Length, uz = (edge.To.Z - edge.From.Z) / edge.Length;
            double dx = e.TargetX - a.X, dz = e.TargetZ - a.Z;
            double along = dx * ux + dz * uz, side = dx * uz - dz * ux;
            return Math.Abs(along) <= reach && Math.Abs(side) <= Math.Max(0, edge.Width) + reach;
        }

        /// <summary>Holds the walker where it stands facing (<paramref name="fx"/>, <paramref name="fz"/>) in <paramref name="mode"/>:
        /// the hold renewed when it runs low, the facing every pass (a walker running from something is left alone).</summary>
        static void Keep(CrowdSim sim, CrowdActor a, double now, double fx, double fz, string mode)
        {
            if (a.FleeUntil > now || a.FightUntil > now) return;
            if (!string.Equals(a.Activity, mode, StringComparison.Ordinal) || a.ActivityUntil - now < HoldRenew)
            {
                sim.Hold(a, HoldSeconds, now, true, fx, fz, mode);
                return;
            }
            double dx = fx - a.X, dz = fz - a.Z;
            if (dx * dx + dz * dz > 1e-6) a.Yaw = a.Face = Math.Atan2(dx, dz);
        }

        /// <summary>Keeps the walker on its way to <see cref="Entry.Target"/>: a route the crowd cleared or replaced (a flee, a turn
        /// back, a wander at a corner) is planned again (at most every <see cref="ReplanSeconds"/>).</summary>
        void Steer(CrowdSim sim, Entry e, CrowdActor a, double now)
        {
            if (e.Target == null || a.Edge == null || a.Goal == null) return;
            // on its way nothing holds it (an ambient talk it was drawn into ends once it has walked off)
            if (a.ActivityUntil > now) a.ActivityUntil = 0;
            if (OnCourse(e, a) || now < e.ReplanAt) return;
            e.ReplanAt = now + ReplanSeconds;
            a.IdleUntil = 0;
            a.Escape.Clear();
            if (a.Edge.Edge == e.Target.Edge)
            {
                // on the target's own line: face along it toward the point and walk
                if ((a.Edge.To.X - a.Edge.From.X) * (e.TargetX - a.X) + (a.Edge.To.Z - a.Edge.From.Z) * (e.TargetZ - a.Z) < 0)
                {
                    a.Edge = a.Edge.Twin;
                    a.Goal = a.Edge.To;
                    a.HasSpot = false; // as CrowdSim.Flee leaves a spot (Bodies.Leave)
                    a.SpotKind = 0;
                }
                a.Route.Clear();
                a.Destination = a.Goal;
                e.Final = a.Edge;
                return;
            }
            if (!search.Run(sim.Graph, a.Goal, null, e.Target, e.TargetX, e.TargetZ, a.Route) || a.Route.Count == 0)
            {
                a.Route.Clear(); // out of reach from here: it walks on and tries again
                e.Final = null;
                return;
            }
            e.Final = a.Route[a.Route.Count - 1];
            a.Destination = e.Final.To;
        }

        static bool OnCourse(Entry e, CrowdActor a)
        {
            if (e.Final == null) return false;
            var r = a.Route;
            if (r.Count > 0) return r[r.Count - 1] == e.Final && r[0].From == a.Goal;
            return a.Edge == e.Final; // on the last leg
        }

        // ---- routes --------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The shortest walk (a crossing costs <see cref="CrossingCost"/> m more than its length) from the end of
        /// <paramref name="from"/> (its <see cref="WalkLink.To"/>, where a walker on it is going) to the walk line point nearest
        /// (<paramref name="goalX"/>, <paramref name="goalZ"/>) (<see cref="WalkGraph.Nearest"/>): <paramref name="into"/> (cleared)
        /// gets its links in order, the last one along the goal's line toward the point (a walker stops at the point, short of the
        /// link's end). False (and <paramref name="into"/> empty) when the line cannot be reached. Allocates its scratch; the walkers
        /// keep their own.
        /// </summary>
        public static bool Route(WalkGraph graph, WalkLink from, double goalX, double goalZ, List<WalkLink> into)
        {
            if (into == null) throw new ArgumentNullException(nameof(into));
            into.Clear();
            if (graph == null || from == null) return false;
            var hit = graph.Nearest(goalX, goalZ);
            return hit.Edge != null && new Search().Run(graph, from.To, null, hit.Edge, hit.X, hit.Z, into);
        }

        /// <summary>The shortest walk from corner <paramref name="start"/> to corner <paramref name="goal"/> (as
        /// <see cref="Route(WalkGraph, WalkLink, double, double, List{WalkLink})"/>; empty when they are the same corner).</summary>
        public static bool Route(WalkGraph graph, WalkNode start, WalkNode goal, List<WalkLink> into)
        {
            if (into == null) throw new ArgumentNullException(nameof(into));
            into.Clear();
            if (graph == null || start == null || goal == null) return false;
            return new Search().Run(graph, start, goal, null, goal.X, goal.Z, into);
        }

        /// <summary>A* over the walk graph's corners with reused buffers (worker only once owned by the walkers).</summary>
        sealed class Search
        {
            double[] cost;
            WalkLink[] via;
            int[] seen, done;
            int pass;
            int[] heapAt = new int[64];
            double[] heapKey = new double[64];
            int heapCount;

            /// <summary>To corner <paramref name="goalNode"/>, or (null) to point (<paramref name="tx"/>, <paramref name="tz"/>) on
            /// <paramref name="goalLine"/>: a virtual corner past the line's two ends, reached along it.</summary>
            public bool Run(WalkGraph graph, WalkNode start, WalkNode goalNode, WalkLink goalLine, double tx, double tz, List<WalkLink> into)
            {
                into.Clear();
                if (graph == null || start == null || goalNode == null && goalLine == null) return false;
                int n = graph.Nodes.Count;
                if (start.Index < 0 || start.Index >= n || graph.Nodes[start.Index] != start) return false;
                if (goalNode != null && (goalNode.Index < 0 || goalNode.Index >= n || graph.Nodes[goalNode.Index] != goalNode)) return false;
                if (goalNode == start) return true;
                int target = goalNode != null ? goalNode.Index : n;
                if (cost == null || cost.Length < n + 1)
                {
                    cost = new double[n + 1];
                    via = new WalkLink[n + 1];
                    seen = new int[n + 1];
                    done = new int[n + 1];
                    pass = 0;
                }
                if (++pass == int.MaxValue)
                {
                    Array.Clear(seen, 0, seen.Length);
                    Array.Clear(done, 0, done.Length);
                    pass = 1;
                }
                heapCount = 0;
                Reach(start.Index, 0, null, WalkGraph.Flat(start.X, start.Z, tx, tz));
                bool found = false;
                while (heapCount > 0)
                {
                    int u = Pop();
                    if (done[u] == pass) continue;
                    done[u] = pass;
                    if (u == target) { found = true; break; }
                    var node = graph.Nodes[u];
                    double g = cost[u];
                    if (goalLine != null)
                    {
                        if (node == goalLine.From) Reach(n, g + WalkGraph.Flat(node.X, node.Z, tx, tz), goalLine, 0);
                        if (node == goalLine.To) Reach(n, g + WalkGraph.Flat(node.X, node.Z, tx, tz), goalLine.Twin, 0);
                    }
                    foreach (var link in node.Links)
                    {
                        int v = link.To.Index;
                        if (v < 0 || v >= n || done[v] == pass) continue;
                        Reach(v, g + link.Length + (link.IsCrossing ? CrossingCost : 0), link, WalkGraph.Flat(link.To.X, link.To.Z, tx, tz));
                    }
                }
                if (!found) return false;
                for (int at = target; at != start.Index;)
                {
                    var link = via[at];
                    if (link == null) { into.Clear(); return false; }
                    into.Add(link);
                    at = link.From.Index;
                    if (into.Count > n + 1) { into.Clear(); return false; } // never: a broken chain
                }
                into.Reverse();
                return true;
            }

            void Reach(int v, double g, WalkLink link, double h)
            {
                if (seen[v] == pass && cost[v] <= g) return;
                seen[v] = pass;
                cost[v] = g;
                via[v] = link;
                Push(v, g + h);
            }

            void Push(int v, double key)
            {
                if (heapCount == heapAt.Length)
                {
                    Array.Resize(ref heapAt, heapAt.Length * 2);
                    Array.Resize(ref heapKey, heapKey.Length * 2);
                }
                int i = heapCount++;
                while (i > 0)
                {
                    int parent = (i - 1) >> 1;
                    if (heapKey[parent] <= key) break;
                    heapAt[i] = heapAt[parent];
                    heapKey[i] = heapKey[parent];
                    i = parent;
                }
                heapAt[i] = v;
                heapKey[i] = key;
            }

            int Pop()
            {
                int top = heapAt[0];
                int last = --heapCount;
                if (last > 0)
                {
                    int v = heapAt[last];
                    double key = heapKey[last];
                    int i = 0;
                    while (true)
                    {
                        int child = 2 * i + 1;
                        if (child >= last) break;
                        if (child + 1 < last && heapKey[child + 1] < heapKey[child]) child++;
                        if (heapKey[child] >= key) break;
                        heapAt[i] = heapAt[child];
                        heapKey[i] = heapKey[child];
                        i = child;
                    }
                    heapAt[i] = v;
                    heapKey[i] = key;
                }
                return top;
            }
        }
    }
}
