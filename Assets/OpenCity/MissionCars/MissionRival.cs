using System;
using System.Globalization;
using GameSystems.Police;
using GameSystems.Traffic;
using OpenCity.Traffic;

namespace OpenCity.MissionCars
{
    /// <summary>
    /// A mission's car in the traffic sim: the rival that hunts the player (a race, a getaway gone wrong) or the lead car the player
    /// follows to a place. Both are ordinary traffic cars of their own role ("rival", "lead": drawn with a civilian model, never
    /// density-culled, held for good so gridlock never clears them away, with priority at junctions).
    /// <para>
    /// The rival comes as the police do (GameSystems.Police PoliceForce): spawned 45-110 m from the player on a lane heading his way, out of
    /// his view; while far it is routed every <see cref="RetargetEvery"/> s to the lane nearest a point <see cref="LeadMetres"/> m ahead of him
    /// (he drives) at pursuit pace, running signals; within <see cref="CloseIn"/> m (or held up on its lane for <see cref="LaneStuck"/> s)
    /// it leaves its lane and is steered along the roads either way (<see cref="RoadPaths"/>) at the player himself, up to
    /// <see cref="ClosingSpeed"/> m/s, never braking to pull up short as a police unit does: it cuts him off and rams him, only the sim's
    /// own obstacle braking holds it back. Fallen more than <see cref="RespawnBehind"/> m behind (or stuck <see cref="StuckRespawn"/> s),
    /// it is spawned again nearer him, out of view (<see cref="Respawns"/> counts those).
    /// </para>
    /// <para>
    /// The lead car drives from the lane nearest one point to the lane nearest another at about the speed asked for and stops there
    /// (TrafficSystem.StopAt); <see cref="Arrived"/> once it stands at its goal. Main thread; the traffic frame (the JS frame) throughout.
    /// </para>
    /// </summary>
    public sealed class MissionRival
    {
        public const string RivalPrefix = "mission-rival-", LeadPrefix = "mission-lead-";
        /// <summary>The traffic roles of the two cars (anything but "civilian" is never density-culled; neither is a police role).</summary>
        public const string RivalRole = "rival", LeadRole = "lead";

        /// <summary>The spawn ring round the player (m): nearer than <see cref="SpawnMin"/> it would appear in his face, the ideal between.</summary>
        public const double SpawnMin = 45, SpawnMax = 110, SpawnIdeal = 75;
        /// <summary>The rival's pursuit pace (times the lane's limit) and the lead point ahead of a driving player (m), past
        /// <see cref="LeadMinSpeed"/> m/s.</summary>
        public const double ChasePace = 1.35, LeadMetres = 14, LeadMinSpeed = 2;
        /// <summary>How often a lane-driving rival is routed again, and a closing one's road path planned again (s); it plans again sooner
        /// (but not before <see cref="ReplanMin"/> s) once its aim moved <see cref="ReplanMoved"/> m.</summary>
        public const double RetargetEvery = 1.2, ReplanEvery = 1.2, ReplanMin = 0.35, ReplanMoved = 10;
        /// <summary>It closes in off its lane within <see cref="CloseIn"/> m of its aim (or held up <see cref="LaneStuck"/> s), and goes back to
        /// its lane past <see cref="OpenOut"/> m of the player; within <see cref="Ram"/> m it aims at the player himself, not the lead point.</summary>
        public const double CloseIn = 40, OpenOut = 90, LaneStuck = 3, Ram = 25;
        /// <summary>The closing rival's top speed (m/s), the slowest it takes a sharp turn, and how fast it stands still (m/s) for "held up".</summary>
        public const double ClosingSpeed = 16, TurnSpeed = 4.5, StuckSpeed = 0.5;
        /// <summary>Past this distance behind the player (m), or stuck this long (s), the rival is spawned again nearer him.</summary>
        public const double RespawnBehind = 260, StuckRespawn = 15, RespawnCheckEvery = 1;
        /// <summary>The lead car: within this distance (m) of its goal and slower than <see cref="ArriveSpeed"/> m/s it has arrived.</summary>
        public const double ArriveNear = 8, ArriveSpeed = 0.35;

        enum Mode { None, Chase, Lead }

        static readonly DispatchWindow Window = new DispatchWindow(SpawnMin, SpawnMax, SpawnIdeal);
        static int serial;

        readonly TrafficRunner runner;
        readonly Func<TrafficCar, InterceptGoal?> goal;
        readonly PursuitState pursuit = new PursuitState { Pace = ChasePace, Reckless = true };
        RoadPaths paths;
        TrafficSystem pathsFor;

        Mode mode;
        string id;
        int model = -1;
        double lastX, lastZ;
        // chase
        bool closing, halted;
        RoadPath path;
        double pathAt, replanAt, planAt = double.NegativeInfinity, planX, planZ, retargetAt, respawnAt, stillSince = double.NaN;
        double playerX, playerZ, aimX, aimZ;
        // lead
        string goalLane;
        double toX, toZ, leadSpeed;
        bool arrived;

        /// <summary>Injected by the session: the car is a wreck (engine dead, burning or exploded; CarWrecks.Dead).</summary>
        public Func<string, bool> Wrecked;
        /// <summary>Optional: the JS point (x, z) is in the player's view (a rival spawns out of it); null spawns without the check.</summary>
        public Func<double, double, bool> InView;

        public MissionRival(TrafficRunner runner)
        {
            this.runner = runner != null ? runner : throw new ArgumentNullException(nameof(runner));
            goal = Goal;
        }

        /// <summary>The car's id in the traffic (the last one spawned; null before any or after <see cref="Remove"/>).</summary>
        public string Id => id;
        /// <summary>Spawned and still in the traffic (false once the traffic dropped it: wrecked and towed, exploded, taken by the player).</summary>
        public bool Present => Car() != null;
        /// <summary>Present and not a wreck.</summary>
        public bool Alive => Present && !IsWrecked();
        /// <summary>The lead car stands at its goal (latched once it did).</summary>
        public bool Arrived => mode == Mode.Lead && (arrived || LeadArrived(Car()));
        /// <summary>The rival is driven off its lane at the player (closing in).</summary>
        public bool Closing => mode == Mode.Chase && closing;
        public bool Chasing => mode == Mode.Chase;
        public bool Leading => mode == Mode.Lead;
        /// <summary>Times the rival was spawned again nearer the player (fallen behind or stuck), since the last <see cref="Chase"/>.</summary>
        public int Respawns { get; private set; }
        /// <summary>The car's place in the traffic frame (its last known one once it is gone).</summary>
        public double X { get { var car = Car(); return car != null ? car.Pose.X : lastX; } }
        public double Z { get { var car = Car(); return car != null ? car.Pose.Z : lastZ; } }

        TrafficCar Car()
        {
            if (mode == Mode.None || id == null) return null;
            return runner.Traffic?.Get(id);
        }

        bool IsWrecked() => id != null && Wrecked != null && Wrecked(id);

        // ---- the rival --------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// A rival spawned 45-110 m from the player (on a lane heading his way, out of <see cref="InView"/>) that hunts him from now on;
        /// <paramref name="model"/> picks the catalogue model (-1: any). False when no lane qualifies or the traffic is not running.
        /// </summary>
        public bool Chase(double playerX, double playerZ, int model = -1)
        {
            Remove();
            var traffic = runner.Traffic;
            if (traffic == null) return false;
            this.model = model;
            this.playerX = playerX; this.playerZ = playerZ;
            aimX = playerX; aimZ = playerZ;
            Respawns = 0;
            // the road graph either way, built now (a few ms once) rather than in the frame it first closes in
            Paths(traffic);
            if (!SpawnRival(traffic, playerX, playerZ)) return false;
            mode = Mode.Chase;
            return true;
        }

        RoadPaths Paths(TrafficSystem traffic)
        {
            if (paths == null || pathsFor != traffic) { paths = new RoadPaths(traffic.Network); pathsFor = traffic; }
            return paths;
        }

        /// <summary>A rival car on the best lane round the player (PoliceDispatch's pick, then any lane in the ring), set to hunt him.</summary>
        bool SpawnRival(TrafficSystem traffic, double px, double pz)
        {
            var lane = PoliceDispatch.PickLane(traffic, px, pz, Window, InView);
            if (lane == null)
            {
                var lanes = PoliceDispatch.LanesWithin(traffic, px, pz, SpawnMin, SpawnMax, InView);
                double best = double.PositiveInfinity;
                foreach (var l in lanes)
                {
                    var at = TrafficGraph.SampleArc(l, l.Length * 0.52);
                    double d = Math.Abs(Dist(at.X, at.Z, px, pz) - SpawnIdeal);
                    if (d < best) { best = d; lane = l; }
                }
            }
            if (lane == null) return false;
            string newId = NextId(traffic, RivalPrefix, model);
            if (newId == null) return false;
            var target = traffic.NearestLane(aimX, aimZ);
            var car = traffic.Spawn(lane.Id, lane.Length * 0.52, new SpawnOptions
            {
                Id = newId, Role = RivalRole, Goal = target != null && target.Id != lane.Id ? target.Id : null, Speed = lane.SpeedLimit * 0.8,
                // the model by name too (lane car-models): the traffic draws a car by its lane's district mix, which the serial's
                // city-wide roll need not match
                ModelId = model >= 0 && model < OpenCity.Traffic.CarCatalog.Models.Length ? OpenCity.Traffic.CarCatalog.Models[model] : null,
            });
            if (car == null) return false;
            id = car.Id;
            lastX = car.Pose.X; lastZ = car.Pose.Z;
            // as PoliceForce.Enlist: held for good (gridlock never clears it), priority, and pursuit pace running signals
            car.HeldUntil = double.PositiveInfinity;
            traffic.SetPriority(id, true);
            traffic.SetPursuit(id, pursuit);
            closing = halted = false;
            path = null;
            pathAt = 0;
            replanAt = 0;
            planAt = double.NegativeInfinity;
            retargetAt = traffic.Now;
            respawnAt = traffic.Now + RespawnCheckEvery;
            stillSince = double.NaN;
            return true;
        }

        void ChaseTick(TrafficSystem traffic, TrafficCar car, double headingX, double headingZ, double playerSpeed)
        {
            double now = traffic.Now;
            if (IsWrecked())
            {
                // a wreck drives no more: CarWrecks halts it; a closing one is steered nowhere (Goal gives speed 0), never put back on its lane
                if (!halted) { halted = true; traffic.SetPursuit(id, null); traffic.Halt(id, 3600); }
                return;
            }
            double dPlayer = Dist(car.Pose.X, car.Pose.Z, playerX, playerZ);
            bool held = closing ? car.Blocked : Math.Abs(car.Speed) < StuckSpeed;
            if (!held) stillSince = double.NaN;
            else if (double.IsNaN(stillSince)) stillSince = now;
            double heldFor = double.IsNaN(stillSince) ? 0 : now - stillSince;

            // fallen far behind, or stuck for long away from him (pinned against his car is where it wants to be): again, nearer him
            // and out of his view
            if ((dPlayer > RespawnBehind || heldFor >= StuckRespawn && dPlayer > SpawnMin) && now >= respawnAt)
            {
                respawnAt = now + RespawnCheckEvery;
                // the new car first, then the old one goes: no lane for it now keeps the old one (tried again next check)
                string old = id;
                if ((InView == null || !InView(car.Pose.X, car.Pose.Z)) && SpawnRival(traffic, playerX, playerZ))
                {
                    traffic.Remove(old, "respawn");
                    Respawns++;
                    return;
                }
            }

            // where it heads: a point ahead of him while he drives, himself when it is close
            if (dPlayer < Ram) { aimX = playerX; aimZ = playerZ; }
            else LeadPoint(playerX, playerZ, headingX, headingZ, playerSpeed, out aimX, out aimZ);

            if (!closing && (Dist(car.Pose.X, car.Pose.Z, aimX, aimZ) < CloseIn || heldFor >= LaneStuck && dPlayer <= OpenOut))
            {
                Close(traffic);
            }
            else if (closing && dPlayer > OpenOut) Open(traffic, now);

            if (closing)
            {
                if (now >= replanAt || now - planAt >= ReplanMin && Dist(planX, planZ, aimX, aimZ) > ReplanMoved) Plan(car, now);
            }
            else if (now >= retargetAt)
            {
                retargetAt = now + RetargetEvery;
                var lane = PoliceDispatch.ApproachLane(traffic, car, aimX, aimZ);
                if (lane != null) traffic.Retarget(id, lane.Id);
            }
        }

        /// <summary>The rival leaves its lane: the traffic steers it to <see cref="Goal"/> from now on.</summary>
        void Close(TrafficSystem traffic)
        {
            closing = true;
            path = null;
            pathAt = 0;
            replanAt = 0;
            stillSince = double.NaN;
            traffic.SetIntercept(id, goal);
        }

        /// <summary>Back to its lane (he got away from it): routed after him again at once.</summary>
        void Open(TrafficSystem traffic, double now)
        {
            traffic.SetIntercept(id, null);
            closing = false;
            path = null;
            retargetAt = now;
            stillSince = double.NaN;
        }

        void Plan(TrafficCar car, double now)
        {
            replanAt = now + ReplanEvery;
            planAt = now;
            planX = aimX; planZ = aimZ;
            var traffic = runner.Traffic;
            if (traffic == null) return;
            var found = Paths(traffic).Find(car.Pose.X, car.Pose.Z, car.Pose.Yaw, aimX, aimZ, car.Pose.HasY ? car.Pose.Y : (double?)null);
            // none: straight at the aim (Goal)
            path = found;
            pathAt = found != null ? found.Project(car.Pose.X, car.Pose.Z, 0, 12) : 0;
        }

        /// <summary>
        /// Where the closing rival steers and how fast: a point a little ahead along its road path, the aim itself past the path's end or
        /// within <see cref="Ram"/> m of the player; up to <see cref="ClosingSpeed"/> m/s, slower into a turn, never braking to pull up
        /// (the traffic's steered cars still brake for what stands in their corridor). Speed 0 once it is a wreck.
        /// </summary>
        InterceptGoal? Goal(TrafficCar car)
        {
            if (mode != Mode.Chase || !closing || car == null || car.Id != id) return null;
            double yaw = car.Pose.Yaw;
            if (halted || IsWrecked()) return new InterceptGoal { X = car.Pose.X + Math.Sin(yaw) * 5, Z = car.Pose.Z + Math.Cos(yaw) * 5, Speed = 0 };
            double gx = planX, gz = planZ;
            double toPlayer = Dist(car.Pose.X, car.Pose.Z, playerX, playerZ);
            if (path != null && path.Points.Count >= 2)
            {
                double at = path.Project(car.Pose.X, car.Pose.Z, pathAt - 4, pathAt + 25, car.Pose.HasY ? car.Pose.Y : (double?)null);
                pathAt = at;
                double look = Math.Max(5, Math.Min(13, 4.5 + car.Speed * 0.55));
                // near him with the road between them about as long as the straight line (the same street): at him, not the path
                bool direct = toPlayer < Ram && path.Length - at < toPlayer + 8;
                if (direct) { gx = playerX; gz = playerZ; }
                else if (at + look < path.Length)
                {
                    var carrot = path.Sample(at + look);
                    gx = carrot.X; gz = carrot.Z;
                }
            }
            else if (toPlayer < Ram) { gx = playerX; gz = playerZ; }
            return new InterceptGoal { X = gx, Z = gz, Speed = ChaseSpeed(car.Pose.X, car.Pose.Z, yaw, gx, gz) };
        }

        /// <summary>The closing rival's speed towards (gx, gz) from (x, z) facing <paramref name="yaw"/>: <see cref="ClosingSpeed"/>, less into a
        /// turn (as PoliceForce.Goal: 13 - 9 x the angle off, here 14 - 9 x, never under <see cref="TurnSpeed"/>).</summary>
        public static double ChaseSpeed(double x, double z, double yaw, double gx, double gz)
        {
            double bearing = Math.Atan2(gx - x, gz - z) - yaw;
            double off = Math.Abs(Math.Atan2(Math.Sin(bearing), Math.Cos(bearing)));
            double v = ClosingSpeed;
            if (off > 0.3) v = Math.Min(v, Math.Max(TurnSpeed, 14 - 9 * off));
            return v;
        }

        /// <summary>
        /// The point the rival heads for: <see cref="LeadMetres"/> m ahead of the player along his heading (<paramref name="headingX"/>,
        /// <paramref name="headingZ"/>, any length; behind him when <paramref name="speed"/> is negative, reversing) while he drives faster
        /// than <see cref="LeadMinSpeed"/> m/s; the player himself otherwise.
        /// </summary>
        public static void LeadPoint(double playerX, double playerZ, double headingX, double headingZ, double speed, out double x, out double z)
        {
            x = playerX; z = playerZ;
            if (!(Math.Abs(speed) >= LeadMinSpeed)) return;
            double length = Math.Sqrt(headingX * headingX + headingZ * headingZ);
            if (!(length > 1e-6)) return;
            double k = LeadMetres / length * (speed < 0 ? -1 : 1);
            x += headingX * k; z += headingZ * k;
        }

        // ---- the lead car -----------------------------------------------------------------------------------------------------------

        /// <summary>
        /// A lead car on the lane nearest (<paramref name="fromX"/>, <paramref name="fromZ"/>) that drives at about
        /// <paramref name="speed"/> m/s to the lane nearest (<paramref name="toX"/>, <paramref name="toZ"/>) and stops there, by that
        /// point; the player follows it. False when there is no lane or the traffic is not running.
        /// </summary>
        public bool Lead(double fromX, double fromZ, double toX, double toZ, double speed = 9)
        {
            Remove();
            var traffic = runner.Traffic;
            if (traffic == null) return false;
            var start = traffic.NearestLane(fromX, fromZ);
            var end = traffic.NearestLane(toX, toZ);
            if (start == null || end == null) return false;
            string newId = NextId(traffic, LeadPrefix, -1);
            if (newId == null) return false;
            double s = Clamp(TrafficGraph.ProjectArc(start, fromX, fromZ).S, Math.Min(1, start.Length * 0.5), Math.Max(start.Length * 0.5, start.Length - 1));
            s = FreeS(traffic, start, s);
            leadSpeed = Math.Max(1, speed);
            var car = traffic.Spawn(start.Id, s, new SpawnOptions
            {
                Id = newId, Role = LeadRole, Goal = end.Id != start.Id ? end.Id : null, Speed = Math.Min(leadSpeed, start.SpeedLimit),
            });
            if (car == null) return false;
            id = car.Id;
            lastX = car.Pose.X; lastZ = car.Pose.Z;
            car.HeldUntil = double.PositiveInfinity;
            traffic.SetPriority(id, true);
            Pace(car, traffic);
            double stop = Clamp(TrafficGraph.ProjectArc(end, toX, toZ).S, Math.Min(0.5, end.Length * 0.5), Math.Max(end.Length * 0.5, end.Length - 0.5));
            traffic.StopAt(id, end.Id, stop);
            goalLane = end.Id;
            this.toX = toX; this.toZ = toZ;
            arrived = false;
            mode = Mode.Lead;
            return true;
        }

        /// <summary>A spot on <paramref name="lane"/> near <paramref name="s"/> with no car within 7 m (s itself when none is free).</summary>
        static double FreeS(TrafficSystem traffic, TrafficEdge lane, double s)
        {
            for (int i = 0; i < 7; i++)
            {
                double at = s + (i + 1) / 2 * 8 * (i % 2 == 0 ? -1 : 1);
                if (at < 0 || at > lane.Length) continue;
                var p = TrafficGraph.SampleArc(lane, at);
                bool free = true;
                foreach (var car in traffic.Cars) if (Dist(car.Pose.X, car.Pose.Z, p.X, p.Z) < 7) { free = false; break; }
                if (free) return at;
            }
            return s;
        }

        /// <summary>The lead car's pace for its lane: the limit times the pace is the speed asked for (the traffic's IDM target).</summary>
        void Pace(TrafficCar car, TrafficSystem traffic)
        {
            var edge = traffic.Network.Edge(car.Edge);
            if (edge != null && edge.SpeedLimit > 0.5) car.Pace = Clamp(leadSpeed / edge.SpeedLimit, 0.3, 1.2);
        }

        bool LeadArrived(TrafficCar car) =>
            car != null && (car.StopAt != null && car.StopAt.Edge == goalLane && car.StopAt.Reached ||
                            Math.Abs(car.Speed) < ArriveSpeed && Dist(car.Pose.X, car.Pose.Z, toX, toZ) < ArriveNear);

        // ---- both ---------------------------------------------------------------------------------------------------------------------

        /// <summary>Takes the car out of the traffic (either kind) and forgets it.</summary>
        public void Remove()
        {
            var traffic = runner.Traffic;
            if (traffic != null && id != null && traffic.Get(id) != null)
            {
                if (closing) traffic.SetIntercept(id, null);
                traffic.Remove(id, "mission");
            }
            mode = Mode.None;
            id = null;
            closing = halted = arrived = false;
            path = null;
            goalLane = null;
        }

        /// <summary>
        /// One frame (main thread): the player's place, heading (a vector in the traffic frame, any length) and signed speed (m/s). The
        /// rival is routed and steered after him, the lead car kept to its speed; a car the traffic dropped is left gone (<see cref="Present"/>).
        /// </summary>
        public void Tick(double dt, double playerX, double playerZ, double playerHeadingX, double playerHeadingZ, double playerSpeed)
        {
            if (mode == Mode.None) return;
            var traffic = runner.Traffic;
            if (traffic == null) return;
            this.playerX = playerX; this.playerZ = playerZ;
            var car = id != null ? traffic.Get(id) : null;
            if (car == null) { closing = false; path = null; return; }
            lastX = car.Pose.X; lastZ = car.Pose.Z;
            if (mode == Mode.Chase) ChaseTick(traffic, car, playerHeadingX, playerHeadingZ, playerSpeed);
            else
            {
                Pace(car, traffic);
                if (!arrived && LeadArrived(car)) arrived = true;
            }
        }

        /// <summary>
        /// A fresh id of <paramref name="prefix"/> + serial for a car of catalogue <paramref name="model"/> (-1: any): the serial is one
        /// CarCatalog.ModelOf gives that model for "traffic-serial" (as TrafficRunner.Join picks one). Null when none came in 256 tries.
        /// </summary>
        static string NextId(TrafficSystem traffic, string prefix, int model)
        {
            for (int k = 0; k < 256; k++)
            {
                int next = SerialFor(model, ++serial);
                serial = next;
                string candidate = prefix + next.ToString(CultureInfo.InvariantCulture);
                if (traffic.Get(candidate) == null) return candidate;
            }
            return null;
        }

        /// <summary>The first serial from <paramref name="from"/> on whose "traffic-serial" the catalogue draws as <paramref name="model"/>
        /// (CarCatalog.ModelOf); <paramref name="from"/> itself for any model (below 0) or after 4096 misses.</summary>
        public static int SerialFor(int model, int from)
        {
            if (model < 0) return from;
            for (int s = from; s < from + 4096; s++)
                if (OpenCity.Traffic.CarCatalog.ModelOf("traffic-" + s.ToString(CultureInfo.InvariantCulture)) == model) return s;
            return from;
        }

        static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
        static double Dist(double ax, double az, double bx, double bz) { double dx = ax - bx, dz = az - bz; return Math.Sqrt(dx * dx + dz * dz); }
    }
}
