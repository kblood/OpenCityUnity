using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GameSystems.Crowd;
using GameSystems.Traffic;
using OpenCity.CityData;

namespace OpenCity.CrowdData
{
    /// <summary>
    /// The street's fixed solids with the vehicles standing in it now (<see cref="Parked"/>, replaced whole when one is left or
    /// driven off; the crowd's worker and the main thread read it). Without any it answers as the fixed field does.
    /// </summary>
    public sealed class StreetSolids : IObstacleQuery, IObstacleClearance
    {
        private readonly ObstacleField street;
        public volatile ObstacleField Parked;
        /// <summary>The posts the game itself puts in the street once (the walk signals'), or null; replaced whole like <see cref="Parked"/>.</summary>
        public volatile ObstacleField Posts;

        public StreetSolids(ObstacleField street) => this.street = street;

        public bool Blocked(double ax, double ay, double az, double bx, double by, double bz) =>
            street.Blocked(ax, ay, az, bx, by, bz) || Parked is ObstacleField parked && parked.Blocked(ax, ay, az, bx, by, bz) ||
            Posts is ObstacleField posts && posts.Blocked(ax, ay, az, bx, by, bz);

        public double Clearance(double x, double z, double y0, double y1, double reach, out double gx, out double gz)
        {
            double clear = street.Clearance(x, z, y0, y1, reach, out gx, out gz);
            clear = Nearer(Parked, x, z, y0, y1, reach, clear, ref gx, ref gz);
            return Nearer(Posts, x, z, y0, y1, reach, clear, ref gx, ref gz);
        }

        private static double Nearer(ObstacleField field, double x, double z, double y0, double y1, double reach, double clear, ref double gx, ref double gz)
        {
            if (field == null) return clear;
            double other = field.Clearance(x, z, y0, y1, reach, out double px, out double pz);
            if (other >= clear) return clear;
            gx = px;
            gz = pz;
            return other;
        }
    }

    /// <summary>
    /// Axis-aligned rectangles on a uniform grid: the tiles' carriageways (kerb to kerb) or their raised pavement slabs. Answers
    /// "is this point on a road" for the crowd's own checks and the soak.
    /// </summary>
    public sealed class RectField
    {
        private readonly double cell;
        private readonly List<Rect2> rects = new List<Rect2>();
        private readonly Dictionary<long, List<int>> grid = new Dictionary<long, List<int>>();

        public RectField(double cellSize = 16) { cell = cellSize; }

        public int Count => rects.Count;

        public void Add(double x0, double z0, double x1, double z1)
        {
            var r = new Rect2(Math.Min(x0, x1), Math.Min(z0, z1), Math.Max(x0, x1), Math.Max(z0, z1));
            if (r.Width <= 0 || r.Depth <= 0) return;
            int index = rects.Count;
            rects.Add(r);
            for (int cx = CellOf(r.MinX); cx <= CellOf(r.MaxX); cx++)
            {
                for (int cz = CellOf(r.MinZ); cz <= CellOf(r.MaxZ); cz++)
                {
                    long key = Key(cx, cz);
                    if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(2);
                    list.Add(index);
                }
            }
        }

        /// <summary>Whether (x, z) lies inside a rectangle shrunk by <paramref name="margin"/> on every side.</summary>
        public bool Contains(double x, double z, double margin = 0)
        {
            if (!grid.TryGetValue(Key(CellOf(x), CellOf(z)), out var list)) return false;
            foreach (int i in list)
            {
                var r = rects[i];
                if (x > r.MinX + margin && x < r.MaxX - margin && z > r.MinZ + margin && z < r.MaxZ - margin) return true;
            }
            return false;
        }

        private int CellOf(double v) => (int)Math.Floor(v / cell);
        private static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
    }

    /// <summary>One walk edge of the export (graph.json walk.edges) as read, before the walk graph is built from it.</summary>
    public sealed class WalkEdgeRecord
    {
        public string Kind, A, B, Id, Link, Junction;
        public double? Width;
        public bool Controlled, MidBlock;
        /// <summary>Set when this reader turned a sidewalk or corner line that runs over a carriageway into a crossing.</summary>
        public bool Reclassified;
    }

    /// <summary>
    /// The street as the crowd needs it, read engine-free from the pinned city export: the walk graph (graph.json walk), the
    /// districts (layout.json), the solids a walker's knee ray meets (tile props, signal poles, tree trunks and the solid tile boxes
    /// near a walk line: bus shelters, kiosks, bollards, facades), the carriageways and pavements, and the junctions' signals.
    /// The game and the dotnet soak build it the same way, so the soak checks the field the game walks on.
    /// </summary>
    public sealed class CrowdCity
    {
        /// <summary>The knee ray's height above the pavement (pedestrians.js blocked).</summary>
        public const double KneeHeight = 0.65;

        public WalkGraph Graph { get; private set; }
        public DistrictMap Districts { get; private set; }
        public ObstacleField Solids { get; private set; }
        /// <summary>The solids the walkers keep off: the street's and the vehicles standing in it.</summary>
        public StreetSolids Street => street ??= new StreetSolids(Solids);
        private StreetSolids street;
        /// <summary>Street carriageways kerb to kerb (tile roads, alleys left out).</summary>
        public RectField Roads { get; private set; }
        /// <summary>Alley carriageways (tile roads of no street): driven, but a sidewalk crosses their mouths at grade.</summary>
        public RectField Alleys { get; private set; }
        /// <summary>Raised block and edge slabs (tile slabs, medians left out).</summary>
        public RectField Pavement { get; private set; }
        public CrossingSignals Signals { get; private set; }
        public IReadOnlyList<WalkEdgeRecord> Edges { get; private set; }
        public double Curb { get; private set; }
        /// <summary>How many solids of each kind the field holds.</summary>
        public readonly SortedDictionary<string, int> SolidCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        public int Reclassified { get; private set; }

        /// <summary>A point a walker may stand on without being in traffic: on pavement, or off every carriageway.</summary>
        public bool OnRoad(double x, double z, double margin = 0.05) => Roads.Contains(x, z, margin) && !Pavement.Contains(x, z, -margin);

        /// <summary>
        /// The junction whose crossing <paramref name="a"/> is on, out on the carriageway, for the traffic (StreetJunctions.Walker), or
        /// null. Not while it is still on its way onto the strip (its entry, from a spot or a queue at the corner): held up there by the
        /// people round it, such walkers stood up to 270 s on the kerb line, never on the strip, and held all four approaches of a busy
        /// HIGH junction for 150 s. Nor once it is over (its crossing done, the link still the crossing's): standing at a spot by the
        /// corner a few centimetres onto the road, such walkers held j:152.24:379.579 for 150 s. They stay obstacles to the cars like
        /// anybody on the road.
        /// </summary>
        public string CrossingOf(CrowdActor a) => !a.Dead && a.OnCrossing && !a.HasEntry && a.Edge != null && a.Edge.IsCrossing && OnRoad(a.X, a.Z) ? a.Edge.Crossing : null;

        /// <summary>How far (x, z) is from the middle of the nearest walk line (m, 9 at most), or -1 on or within 0.3 m of a carriageway: the
        /// room for a post on the pavement.</summary>
        public double PostRoom(double x, double z)
        {
            if (OnRoad(x, z, -0.3)) return -1;
            double best = 9;
            foreach (var l in Graph.Edges)
            {
                if (l.Reverse || x < Math.Min(l.From.X, l.To.X) - best || x > Math.Max(l.From.X, l.To.X) + best ||
                    z < Math.Min(l.From.Z, l.To.Z) - best || z > Math.Max(l.From.Z, l.To.Z) + best) continue;
                double dx = l.To.X - l.From.X, dz = l.To.Z - l.From.Z, a = Math.Max(0, Math.Min(1, ((x - l.From.X) * dx + (z - l.From.Z) * dz) / Math.Max(1e-9, dx * dx + dz * dz)));
                double ex = x - l.From.X - a * dx, ez = z - l.From.Z - a * dz;
                best = Math.Min(best, Math.Sqrt(ex * ex + ez * ez));
            }
            return best;
        }

        /// <summary>The crossings over a signalled junction's arms, each once, with their junction: where the walk signals stand.</summary>
        public IEnumerable<(WalkLink Link, LaneIntersection Junction)> SignalledCrossings(LaneGraph lanes)
        {
            var signalled = new Dictionary<string, LaneIntersection>(StringComparer.Ordinal);
            foreach (var j in lanes.Intersections) if (j.Mode == "signal") signalled[j.Id] = j;
            foreach (var link in Graph.Edges)
                if (link.IsCrossing && !link.Reverse && signalled.TryGetValue(link.Crossing, out var j)) yield return (link, j);
        }

        /// <summary>Whether a person standing at (x, y, z) has their knee inside a solid (expanded by <paramref name="clearance"/>).</summary>
        public bool InSolid(double x, double y, double z, double clearance = 0) => Solids.Inside(x, y + KneeHeight, z, -clearance, out _);

        /// <summary>The crowd's street straight from the export (the soak; the editor bakes the same two texts for the build).</summary>
        /// <summary>
        /// The crowd of a tier on this street, as the game and the soak run it: the tier's people, radii and rate, the district
        /// densities, the actuated walk signals at the crossings, the solids to steer round, spawns kept out of solids and off
        /// the carriageways, and a teleport (a jump of over <see cref="ReseedJump"/> between two ticks) seeding the tier round the
        /// new spot.
        /// </summary>
        /// <summary>
        /// Metres the player moves between two crowd ticks that count as a teleport (a respawn, a fast travel, a smoke's jump to the
        /// plaza). Driving never comes near: 60 m/s over a frame capped at a third of a second is 20 m.
        /// </summary>
        public const double ReseedJump = 50;

        public CrowdSim CreateSim(CrowdTier tier, double originX, double originZ, double seed = 1704, bool bodies = true)
        {
            var options = new CrowdOptions
            {
                Seed = seed, Ambient = tier.Total, OriginX = originX, OriginZ = originZ, Districts = Districts, Crossings = Signals,
                Obstacles = Street, RefillPerTick = tier.Refill, StaggerMoves = true, SmoothGlide = true, ReseedJump = ReseedJump,
                SpawnClear = (x, y, z) => !InSolid(x, y, z, 0.3) && !OnRoad(x, z, -0.2) && !(Street.Parked is ObstacleField parked && parked.Inside(x, y + KneeHeight, z, -0.3, out _)) &&
                    !(Street.Posts is ObstacleField posts && posts.Inside(x, y + KneeHeight, z, -0.3, out _)),
                Bodies = bodies ? Bodies() : null,
            };
            var sim = new CrowdSim(Graph, options);
            sim.SetQuality(tier.Quality());
            return sim;
        }

        /// <summary>The capsule radius the crowd's bodies keep (and the audits check: two of them apart, one from a solid).</summary>
        public const double BodyRadius = 0.25;

        /// <summary>How long (s) a walker on a crossing gets no further (by <see cref="Headway"/> metres) before it turns back, and one that is more than half way over.</summary>
        public const double TurnBackAfter = 2.5, TurnBackLate = 5, Headway = 0.4;

        private struct Pace { public WalkLink Edge; public double Left, Since; }
        private readonly Dictionary<CrowdActor, Pace> crossers = new Dictionary<CrowdActor, Pace>();
        private double turnedAt;
        private readonly List<CrowdActor> over = new List<CrowdActor>();
        // the crossing link each walker was first seen on, whether its head showed WALK then (the walker set out on the walk), whether
        // it has set foot on the carriageway since (one that has is never sent back), when its WALK ended (NaN while it shows), and
        // whether it goes on however late (it was sent back for a late start last time)
        private readonly Dictionary<CrowdActor, Start> starts = new Dictionary<CrowdActor, Start>();
        private struct Start { public WalkLink Edge; public bool OnWalk, Touched, Pass; public double WalkEnded, BestLeft, BestAt; }
        // walkers sent back for a late start, and when: the next walk they set out on (within LatePass) they go on however late
        private readonly Dictionary<CrowdActor, double> lateHeld = new Dictionary<CrowdActor, double>();
        private double prunedAt;

        /// <summary>
        /// The clearance (s) after a crossing's WALK (<see cref="CrossingSignals.Walkers"/>, flashing DON'T WALK): a walker who set
        /// out on the walk and can still reach the carriageway this long after the walk ended, less <see cref="LateMargin"/>, at
        /// <see cref="LatePace"/> of its pace, goes on (<see cref="TurnBackJams"/>).
        /// </summary>
        public static readonly double ClearSeconds = CrossingSignals.Walkers.Clear ?? 10;
        public const double LateMargin = 2, LatePace = 0.7;
        /// <summary>A walker sent back for a late start goes on however late on the next walk it sets out on within this (s): never twice in a row.</summary>
        public const double LatePass = 150;

        /// <summary>
        /// Walkers sent back to the kerb so far because the walk ended before they reached the carriageway
        /// (<see cref="TurnBackJams"/>).
        /// </summary>
        public int LateStartsHeld { get; private set; }

        /// <summary>
        /// A walker on its way onto a crossing's strip (still on the kerb) that the people around it have kept from moving this long (s)
        /// backs out to the corner and tries again (<see cref="TurnBackJams"/>). Without it one such walker stood 300 s wedged at a far
        /// HIGH junction, through every walk.
        /// </summary>
        public const double KerbWedged = 45;

        /// <summary>Walkers backed out of a wedge at a kerb so far (<see cref="KerbWedged"/>).</summary>
        public int KerbWedgesFreed { get; private set; }

        /// <summary>Raised with each walker backed out of a wedge at a kerb (<see cref="KerbWedgesFreed"/>), on the crowd's thread.</summary>
        public event System.Action<CrowdActor> KerbWedgeFreed;

        /// <summary>
        /// Two streams that meet head on fill a crossing's strip and would stand there for good, and the traffic with them (the kit's
        /// walkers turn back on a pavement, never on a crossing; on the arterials a dozen come from each side). A walker who gets no
        /// further on the carriageway turns round and walks off with the stream it met: those who have just stepped out first. After
        /// <see cref="CrowdSim.Tick"/>, on its thread; returns how many.
        /// Also, a walker who set out on WALK at a signalled crossing but is still on the kerb (queued behind the people at the corner,
        /// or on its way onto the strip) when the head stops showing WALK does not step out late: it goes back to the corner and waits
        /// for the next walk, as people do at a flashing figure. Late starters were one walker in five at a busy HIGH junction (some
        /// reached the road over 100 s after their walk) and kept turning cars standing in the junction box for them long after the walk
        /// ended, which held the next stage's protected left at its line until its arrow ran out (a 60 s wait). Counted in
        /// <see cref="LateStartsHeld"/>, not in the return. One wedged on the kerb among the people at the corner for
        /// <see cref="KerbWedged"/> backs out the same way, whatever the lamp shows (<see cref="KerbWedgesFreed"/>). Walkers running
        /// from danger, held by a script, simulated out of sight, fighting or reporting are left alone, and so is one that has been out
        /// on the carriageway.
        /// </summary>
        public int TurnBackJams(CrowdSim sim)
        {
            int turned = 0;
            double now = sim.Now;
            if (now - turnedAt > 0.5) { crossers.Clear(); starts.Clear(); } // the crowd stood still meanwhile
            turnedAt = now;
            over.Clear();
            foreach (var kv in crossers) if (kv.Key.Edge != kv.Value.Edge || !kv.Key.OnCrossing) over.Add(kv.Key);
            foreach (var a in over) crossers.Remove(a);
            over.Clear();
            foreach (var kv in starts) if (kv.Key.Edge != kv.Value.Edge || !kv.Key.OnCrossing || kv.Key.Dead) over.Add(kv.Key);
            foreach (var a in over) starts.Remove(a);
            if (lateHeld.Count > 0 && now - prunedAt > 30)
            {
                prunedAt = now;
                over.Clear();
                foreach (var kv in lateHeld) if (now - kv.Value > LatePass || kv.Key.Dead) over.Add(kv.Key);
                foreach (var a in over) lateHeld.Remove(a);
            }
            foreach (var a in sim.Visible)
            {
                if (HoldLateStart(a, now)) continue;
                if (a.Dead || !a.OnCrossing || a.HasEntry || a.HasSpot || a.Edge == null || !a.Edge.IsCrossing) continue;
                double left = WalkGraph.Flat(a.X, a.Z, a.Goal.X, a.Goal.Z);
                if (!crossers.TryGetValue(a, out var pace) || left < pace.Left - Headway) { crossers[a] = new Pace { Edge = a.Edge, Left = left, Since = now }; continue; }
                if (now - pace.Since < (left < a.Edge.Length / 2 ? TurnBackLate : TurnBackAfter) || !OnRoad(a.X, a.Z)) continue;
                crossers.Remove(a);
                a.Edge = a.Edge.Twin;
                a.Goal = a.Edge.To;
                a.Route.Clear();
                a.Escape.Clear();
                a.IdleUntil = 0;
                a.BodyBlocked = 0;
                turned++;
            }
            return turned;
        }

        // A walker who set out on WALK and is still on the near kerb when the walk is over goes back to the corner (TurnBackJams),
        // unless it can still reach the carriageway before the clearance ends (most of those sent back had stepped out at the walk's
        // very end, or stood in the file onto the strip, and then waited a whole cycle at the back of the corner's crowd again), and
        // never twice in a row: one sent back goes on however late on its next walk (one at a busy HIGH corner was sent back three
        // walks running and stood 271 s). Only an ordinary walker: one running from danger, held by a script (reserved, at a fixture),
        // simulated out of sight, or in a fight or reporting a crime keeps its own way (and its escape route), and one that has once
        // stepped onto the road goes on.
        private bool HoldLateStart(CrowdActor a, double now)
        {
            if (a.Dead || !a.OnCrossing || a.HasSpot || a.Edge == null || !a.Edge.IsCrossing || Signals == null) return false;
            if (a.FleeUntil > now || a.Reserved || a.Fixture != null || a.HiddenSimulated || a.FightUntil > now || a.ReportUntil > now) return false;
            var edge = a.Edge;
            double dx = edge.To.X - edge.From.X, dz = edge.To.Z - edge.From.Z;
            bool onRoad = OnRoad(a.X, a.Z);
            if (!starts.TryGetValue(a, out var start))
            {
                // first seen on this link: it set out on the walk, or some other way (a jaywalk, a crossing without a signal, turned back)
                bool onWalk = Signals.LampOf(edge.Crossing, dx, dz) == WalkLamp.Walk;
                bool pass = onWalk && lateHeld.TryGetValue(a, out double heldAt) && now - heldAt <= LatePass;
                if (pass) lateHeld.Remove(a);
                starts[a] = new Start { Edge = edge, OnWalk = onWalk, Touched = onRoad && !a.HasEntry, Pass = pass, WalkEnded = double.NaN,
                    BestLeft = WalkGraph.Flat(a.X, a.Z, edge.To.X, edge.To.Z), BestAt = now };
                return false;
            }
            // out on the strip over the carriageway (not just brushing the road outline on its way onto the strip at the kerb)
            if (onRoad && !a.HasEntry && !start.Touched) { start.Touched = true; starts[a] = start; }
            WalkLamp? lamp = null;
            if (start.OnWalk && !start.Touched)
            {
                lamp = Signals.LampOf(edge.Crossing, dx, dz);
                if (lamp != WalkLamp.Walk && double.IsNaN(start.WalkEnded)) { start.WalkEnded = now; starts[a] = start; }
            }
            double left = WalkGraph.Flat(a.X, a.Z, edge.To.X, edge.To.Z);
            if (start.Touched || onRoad || left < edge.Length / 2) return false;
            if (left < start.BestLeft - Headway) { start.BestLeft = left; start.BestAt = now; starts[a] = start; }
            // wedged among the people at the corner on its way onto the strip, whatever the lamp shows: it backs out and tries again
            // (held up by bodies, or no nearer the road for as long: one stood 80 s at a HIGH corner, its BodyBlocked restarting)
            bool wedged = a.HasEntry && a.BodyBlocked > KerbWedged || now - start.BestAt > KerbWedged;
            if (!wedged)
            {
                if (!start.OnWalk || start.Pass) return false;
                if (lamp == null || lamp == WalkLamp.Walk) return false;
                // on the clearance it goes on if it reaches the carriageway in time
                if (lamp == WalkLamp.Clear && RoadAhead(a, edge) / Math.Max(0.3, a.Pace * LatePace) < ClearSeconds - (now - start.WalkEnded) - LateMargin) return false;
            }
            starts.Remove(a);
            crossers.Remove(a);
            if (wedged) lateHeld.Remove(a); else lateHeld[a] = now;
            a.HasEntry = false;
            a.Edge = edge.Twin;
            a.Goal = a.Edge.To;
            a.Route.Clear();
            a.IdleUntil = 0;
            a.BodyBlocked = 0;
            if (wedged) { KerbWedgesFreed++; KerbWedgeFreed?.Invoke(a); }
            else LateStartsHeld++;
            return true;
        }

        /// <summary>The distance (m) from a walker on a crossing link to the carriageway along it (toward its end), in 0.25 m steps.</summary>
        private double RoadAhead(CrowdActor a, WalkLink edge)
        {
            double dx = edge.To.X - a.X, dz = edge.To.Z - a.Z, d = Math.Sqrt(dx * dx + dz * dz);
            if (d < 1e-6) return double.PositiveInfinity;
            dx /= d; dz /= d;
            for (double s = 0; s <= d; s += 0.25)
                if (OnRoad(a.X + dx * s, a.Z + dz * s)) return s;
            return double.PositiveInfinity;
        }

        /// <summary>
        /// Walkers with bodies on this street: they stand only off the carriageway (0.3 m from it) and clear of solids, never cut
        /// over it off their walk strip (to a spot, onto a line: they keep 5 cm short of the kerb), and stand
        /// at the height of what is under them (the pavement up to the kerb, the road past it), not at the browser walk line's,
        /// which drops to the road 0.48 m into a crossing, well before the kerb.
        /// </summary>
        public BodyOptions Bodies() => new BodyOptions
        {
            Radius = BodyRadius,
            CrossKeepRight = 0.6, Portal = 0.6, // two files that pass without touching, through an opening as wide at the kerb
            PassShort = 1.5, // the joints at a corner (0.2 to 1 m lines) are gates a body wide: held up 2 s on the way onto one, a walker passes it (a corner jam held walkers 3 minutes)
            Standable = (x, y, z) => !OnRoad(x, z, -0.3),
            Walkable = (x, y, z) => !OnRoad(x, z, -0.05),
            GroundAt = GroundAt,
        };

        /// <summary>
        /// The ground under (x, z): the kerb's height on pavement, the road's on a carriageway, with a 0.2 m ramp over the kerb
        /// line so a walker steps up and down it instead of popping (<paramref name="line"/>: the walk line's height, kept off the
        /// street's rectangles).
        /// </summary>
        public double GroundAt(double x, double line, double z)
        {
            int on = 0;
            for (int k = -2; k <= 2; k++) if (OnRoad(x, z, k * 0.05)) on++;
            if (on == 0) return Math.Max(line, Curb);
            return Curb * (1 - on / 5.0);
        }

        public static CrowdCity Load(CityExport export, bool reclassify = true)
        {
            string graph = File.ReadAllText(Path.Combine(export.Root, "graph.json"));
            return FromTexts(graph, StreetJson(export, graph), reclassify);
        }

        /// <summary>
        /// The street from graph.json's text and the street text <see cref="StreetJson"/> wrote: what a player build carries
        /// (Resources CrowdGraph and CrowdStreet, baked by the editor's CrowdStreetBuilder), parsed the same way the soak parses it.
        /// </summary>
        public static CrowdCity FromTexts(string graphText, string streetText, bool reclassify = true)
        {
            var graphJson = Jn.Obj(MiniJson.Parse(graphText), "graph.json");
            var street = Jn.Obj(MiniJson.Parse(streetText), "crowd street");
            if (Jn.Str(street, "schema") != StreetSchema) throw new InvalidDataException($"crowd street schema is not {StreetSchema}");
            var city = new CrowdCity { Curb = Jn.Num(street, "curb"), Roads = new RectField(), Alleys = new RectField(), Pavement = new RectField(), Solids = new ObstacleField() };
            foreach (var r in Jn.Arr(street, "roads")) { var a = Jn.Nums(r); city.Roads.Add(a[0], a[1], a[2], a[3]); }
            foreach (var r in Jn.Arr(street, "alleys")) { var a = Jn.Nums(r); city.Alleys.Add(a[0], a[1], a[2], a[3]); }
            foreach (var r in Jn.Arr(street, "pavement")) { var a = Jn.Nums(r); city.Pavement.Add(a[0], a[1], a[2], a[3]); }
            var tags = new List<string>();
            foreach (var t in Jn.Arr(street, "tags")) tags.Add((string)t);
            foreach (var c in Jn.Arr(street, "circles")) { var a = Jn.Nums(c); city.Solids.AddCircle(a[0], a[1], a[2], a[3], a[4], tags[(int)a[5]]); city.Count(tags[(int)a[5]]); }
            foreach (var b in Jn.Arr(street, "boxes")) { var a = Jn.Nums(b); city.Solids.AddBox(a[0], a[1], a[2], a[3], a[4], a[5], a[6], tags[(int)a[7]]); city.Count(tags[(int)a[7]]); }

            var (nodes, edges) = ReadWalk(graphJson);
            var nodeAt = new Dictionary<string, (double x, double z)>(StringComparer.Ordinal);
            foreach (var n in nodes) nodeAt[n.Id] = (n.X, n.Z);
            // A sidewalk or corner line that runs over a carriageway (a turnaround's corner, a street mouth at the city's rim) is a
            // crossing in all but name: walkers on it are in the road. It crosses as an unmarked crossing of its junction.
            if (reclassify)
            {
                foreach (var e in edges)
                {
                    if (e.Kind == "crossing") continue;
                    var (ax, az) = nodeAt[e.A];
                    var (bx, bz) = nodeAt[e.B];
                    double length = Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
                    int steps = Math.Max(1, (int)Math.Ceiling(length / 0.25));
                    for (int i = 0; i <= steps; i++)
                    {
                        double t = (double)i / steps;
                        if (!city.OnRoad(ax + (bx - ax) * t, az + (bz - az) * t, 0.05)) continue;
                        e.Reclassified = true;
                        e.Kind = "crossing";
                        e.Id = e.Junction ?? "street:" + (e.Link ?? e.A + "/" + e.B);
                        city.Reclassified++;
                        break;
                    }
                }
            }
            city.Edges = edges;
            city.Graph = BuildGraph(nodes, edges, city.Curb);
            city.Districts = new DistrictMap();
            foreach (var d in Jn.Arr(street, "districts"))
            {
                var o = Jn.Obj(d, "district");
                var polygon = new List<(double x, double z)>();
                foreach (var p in Jn.Arr(o, "polygon")) { var a = Jn.Nums(p); polygon.Add((a[0], a[1])); }
                city.Districts.Add(Jn.Str(o, "id"), polygon);
            }
            city.Signals = new CrossingSignals(graphJson);
            return city;
        }

        public const string StreetSchema = "opencity-unity.crowd-street.v1";

        private static (List<WalkNodeData> nodes, List<WalkEdgeRecord> edges) ReadWalk(Dictionary<string, object> graphJson)
        {
            var walk = Jn.Obj(graphJson, "walk");
            var nodes = new List<WalkNodeData>();
            foreach (var n in Jn.Arr(walk, "nodes"))
            {
                var o = Jn.Obj(n, "walk node");
                nodes.Add(new WalkNodeData(Jn.Str(o, "id"), Jn.Num(o, "x"), Jn.Num(o, "z")));
            }
            var edges = new List<WalkEdgeRecord>();
            foreach (var e in Jn.Arr(walk, "edges"))
            {
                var o = Jn.Obj(e, "walk edge");
                edges.Add(new WalkEdgeRecord
                {
                    Kind = Jn.Str(o, "kind"), A = Jn.Str(o, "a"), B = Jn.Str(o, "b"), Id = Jn.OptStr(o, "id"), Link = Jn.OptStr(o, "link"),
                    Junction = Jn.OptStr(o, "junction"), Width = Jn.Opt(o, "width") is double w ? w : (double?)null,
                    Controlled = Jn.Opt(o, "controlled") is bool c && c, MidBlock = Jn.Opt(o, "midBlock") is bool m && m,
                });
            }
            return (nodes, edges);
        }

        private static WalkGraph BuildGraph(List<WalkNodeData> nodes, List<WalkEdgeRecord> edges, double curb)
        {
            var data = new List<WalkEdgeData>(edges.Count);
            foreach (var e in edges) data.Add(new WalkEdgeData(e.A, e.B, e.Kind, e.Id, e.Width));
            return WalkGraph.Build(nodes, data, curb);
        }

        /// <summary>Raise it when the solids of the street text change with the same export (2: the catalogue's bodies, a bus stop's pole and bench).</summary>
        public const int StreetVersion = 2;

        /// <summary>What a baked street text starts with when it is this code's work on this export.</summary>
        public static string StreetStamp(CityExport export) => $"\"exportSha256\":\"{export.Lock.ExportSha256}\",\"streetVersion\":{StreetVersion}";

        /// <summary>
        /// The street text of the export: curb, districts, the tiles' carriageways, alleys and pavement slabs, and the solids a
        /// walker can reach (within 2 m of a walk line's strip) as circles and boxes with their height ranges.
        /// </summary>
        public static string StreetJson(CityExport export, string graphText)
        {
            var (nodes, edges) = ReadWalk(Jn.Obj(MiniJson.Parse(graphText), "graph.json"));
            var graph = BuildGraph(nodes, edges, export.Layout.Curb);
            var tiles = new List<CityTile>();
            foreach (var reference in export.Layout.Tiles) tiles.Add(export.LoadTile(reference.Key));
            var inv = CultureInfo.InvariantCulture;
            string N(double v) => Math.Round(v, 4).ToString("R", inv);
            var sb = new StringBuilder();
            sb.Append("{\"schema\":\"").Append(StreetSchema).Append("\",").Append(StreetStamp(export)).Append(",\"curb\":").Append(N(export.Layout.Curb));
            sb.Append(",\"districts\":[");
            for (int i = 0; i < export.Layout.Districts.Count; i++)
            {
                var d = export.Layout.Districts[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":\"").Append(d.Id).Append("\",\"polygon\":[");
                for (int k = 0; k < d.Polygon.Length; k++) sb.Append(k > 0 ? "," : "").Append('[').Append(N(d.Polygon[k][0])).Append(',').Append(N(d.Polygon[k][1])).Append(']');
                sb.Append("]}");
            }
            sb.Append(']');
            void Rects(string name, IEnumerable<(double, double, double, double)> rects)
            {
                sb.Append(",\"").Append(name).Append("\":[");
                bool first = true;
                foreach (var (x0, z0, x1, z1) in rects)
                {
                    sb.Append(first ? "" : ",").Append('[').Append(N(x0)).Append(',').Append(N(z0)).Append(',').Append(N(x1)).Append(',').Append(N(z1)).Append(']');
                    first = false;
                }
                sb.Append(']');
            }
            var roads = new List<(double, double, double, double)>();
            var alleys = new List<(double, double, double, double)>();
            var pavement = new List<(double, double, double, double)>();
            foreach (var tile in tiles)
            {
                // An alley's mouth is a driveway the sidewalk runs straight across (no slab, no crossing); the alley is not a street.
                foreach (var r in tile.Roads) (r.Street < 0 ? alleys : roads).Add((r.X0, r.Z0, r.X1, r.Z1));
                foreach (var s in tile.Slabs) if (s.Kind != SlabRow.Median) pavement.Add((s.X0, s.Z0, s.X1, s.Z1));
            }
            Rects("roads", roads);
            Rects("alleys", alleys);
            Rects("pavement", pavement);
            var solids = new SolidList();
            AddSolids(tiles, graph, export.Layout.Curb, solids);
            sb.Append(",\"tags\":[").Append(string.Join(",", solids.Tags.ConvertAll(t => "\"" + t + "\""))).Append(']');
            sb.Append(",\"circles\":[");
            for (int i = 0; i < solids.Circles.Count; i++)
            {
                var c = solids.Circles[i];
                sb.Append(i > 0 ? "," : "").Append('[').Append(N(c[0])).Append(',').Append(N(c[1])).Append(',').Append(N(c[2])).Append(',').Append(N(c[3])).Append(',').Append(N(c[4])).Append(',').Append(N(c[5])).Append(']');
            }
            sb.Append("],\"boxes\":[");
            for (int i = 0; i < solids.Boxes.Count; i++)
            {
                var b = solids.Boxes[i];
                sb.Append(i > 0 ? "," : "").Append('[');
                for (int k = 0; k < b.Length; k++) sb.Append(k > 0 ? "," : "").Append(N(b[k]));
                sb.Append(']');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private sealed class SolidList
        {
            public readonly List<string> Tags = new List<string>();
            public readonly List<double[]> Circles = new List<double[]>();
            public readonly List<double[]> Boxes = new List<double[]>();
            private int Tag(string tag) { int i = Tags.IndexOf(tag); if (i < 0) { Tags.Add(tag); i = Tags.Count - 1; } return i; }
            public void Circle(double x, double z, double r, double minY, double maxY, string tag) => Circles.Add(new[] { x, z, r, minY, maxY, Tag(tag) });
            public void Box(double x, double z, double w, double d, double yaw, double minY, double maxY, string tag) => Boxes.Add(new[] { x, z, w, d, yaw, minY, maxY, Tag(tag) });
        }

        // Street furniture as the browser's physics city has it (props/kit.js shapes, the smashables' bodies): pole radius, body
        // radius or footprint, height above the pavement.
        private const double LampRadius = 0.11, LampHeight = 5.5, SignalRadius = 0.14, SignalHeight = 5.6;
        private const double BinRadius = 0.3, BinHeight = 0.93, HydrantRadius = 0.23, HydrantHeight = 0.8;
        private const double BenchWidth = 1.8, BenchDepth = 0.6, BenchHeight = 0.85, TreeRadius = 0.2, TreeHeight = 3;

        private void Count(string kind) => SolidCounts[kind] = SolidCounts.TryGetValue(kind, out int n) ? n + 1 : 1;

        /// <summary>
        /// The solid parts of a bus stop's shelter (GameSystems extensions/transit/shelter.js BUS_SHELTER, as the export has them):
        /// the hidden back wall (0.08 x 2.42 x 4.2 m) and downstream end wall (1.45 x 2.42 x 0.08 m) behind the glass, and the lit
        /// panel's housing (1.32 x 1.92 x 0.14 m) at the upstream end.
        /// </summary>
        public static bool IsShelterPart(BoxRow b)
        {
            static bool Is(double v, double want) => Math.Abs(v - want) < 0.01;
            if (!b.IsSolid) return false;
            if (Is(b.Height, 2.42)) return Is(b.Width, 0.08) && Is(b.Depth, 4.2) || Is(b.Width, 1.45) && Is(b.Depth, 0.08);
            return Is(b.Height, 1.92) && Is(b.Width, 1.32) && Is(b.Depth, 0.14);
        }

        /// <summary>
        /// Each shelter's footprint: its back wall (0.08 x 4.2 m) widened over the end wall beside it (1.45 x 0.08 m) to one box.
        /// <paramref name="walls"/> gets the indices of the walls the boxes stand for. A back wall with no end wall within 3 m
        /// stays a wall.
        /// </summary>
        public static List<(double X, double Z, double Width, double Depth, double Yaw, double MinY, double MaxY)> ShelterFootprints(BoxRow[] boxes, out HashSet<int> walls)
        {
            var result = new List<(double, double, double, double, double, double, double)>();
            walls = new HashSet<int>();
            static bool Is(double v, double want) => Math.Abs(v - want) < 0.01;
            var ends = new List<int>();
            for (int i = 0; i < boxes.Length; i++)
            {
                var b = boxes[i];
                if (b.IsSolid && Is(b.Height, 2.42) && Is(b.Width, 1.45) && Is(b.Depth, 0.08)) ends.Add(i);
            }
            for (int i = 0; i < boxes.Length; i++)
            {
                var back = boxes[i];
                if (!back.IsSolid || !Is(back.Height, 2.42) || !Is(back.Width, 0.08) || !Is(back.Depth, 4.2)) continue;
                int end = -1;
                double best = 9;
                foreach (int j in ends)
                {
                    var e = boxes[j];
                    double d2 = (e.X - back.X) * (e.X - back.X) + (e.Z - back.Z) * (e.Z - back.Z);
                    if (d2 < best && !walls.Contains(j)) { best = d2; end = j; }
                }
                if (end < 0) continue;
                var en = boxes[end];
                // local x (the back wall's thin axis) is (cos, -sin) in the JS frame, local z (its length) (sin, cos)
                double c = Math.Cos(back.Yaw), sn = Math.Sin(back.Yaw);
                double t = (en.X - back.X) * c - (en.Z - back.Z) * sn;
                double lo = Math.Min(-back.Width / 2, t - en.Width / 2), hi = Math.Max(back.Width / 2, t + en.Width / 2);
                // the end wall stands at the back wall's end, half its thickness past it
                double u = (en.X - back.X) * sn + (en.Z - back.Z) * c;
                double near = Math.Min(-back.Depth / 2, u - en.Depth / 2), far = Math.Max(back.Depth / 2, u + en.Depth / 2);
                double mid = (lo + hi) / 2, along = (near + far) / 2;
                result.Add((back.X + mid * c + along * sn, back.Z - mid * sn + along * c, hi - lo, far - near, back.Yaw, back.Y - back.Height / 2, back.Y + back.Height / 2));
                walls.Add(i);
                walls.Add(end);
            }
            return result;
        }

        private static void AddSolids(List<CityTile> tiles, WalkGraph graph, double curb, SolidList solids)
        {
            // Walk strips widened by 2 m, on a 2 m raster: a tile box is a walker's obstacle only where a walker can reach it.
            const double Raster = 2;
            var reach = new HashSet<long>();
            long Cell(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
            foreach (var edge in graph.Edges)
            {
                double half = edge.Width + 2;
                double minX = Math.Min(edge.From.X, edge.To.X) - half, maxX = Math.Max(edge.From.X, edge.To.X) + half;
                double minZ = Math.Min(edge.From.Z, edge.To.Z) - half, maxZ = Math.Max(edge.From.Z, edge.To.Z) + half;
                double ux = (edge.To.X - edge.From.X) / edge.Length, uz = (edge.To.Z - edge.From.Z) / edge.Length;
                for (int cx = (int)Math.Floor(minX / Raster); cx <= (int)Math.Floor(maxX / Raster); cx++)
                {
                    for (int cz = (int)Math.Floor(minZ / Raster); cz <= (int)Math.Floor(maxZ / Raster); cz++)
                    {
                        double px = (cx + 0.5) * Raster - edge.From.X, pz = (cz + 0.5) * Raster - edge.From.Z;
                        double along = Math.Max(0, Math.Min(edge.Length, px * ux + pz * uz));
                        double dx = px - along * ux, dz = pz - along * uz;
                        if (dx * dx + dz * dz <= (half + Raster) * (half + Raster)) reach.Add(Cell(cx, cz));
                    }
                }
            }
            bool Near(double x, double z, double radius)
            {
                for (int cx = (int)Math.Floor((x - radius) / Raster); cx <= (int)Math.Floor((x + radius) / Raster); cx++)
                    for (int cz = (int)Math.Floor((z - radius) / Raster); cz <= (int)Math.Floor((z + radius) / Raster); cz++)
                        if (reach.Contains(Cell(cx, cz))) return true;
                return false;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tile in tiles)
            {
                foreach (var p in tile.Props)
                {
                    if (p.Id != null && !seen.Add(p.Id)) continue;
                    if (!WorldObjects.Of(p.Kind, $"prop {p.Id} of tile {tile.Key}").Crowd) continue; // an unknown kind stops the build of the street, by name
                    switch (p.Kind)
                    {
                        case "lamp": solids.Circle(p.X, p.Z, LampRadius, p.Y, p.Y + LampHeight, "lamp"); break;
                        case "bin": solids.Circle(p.X, p.Z, BinRadius, p.Y, p.Y + BinHeight, "bin"); break;
                        case "hydrant": solids.Circle(p.X, p.Z, HydrantRadius, p.Y, p.Y + HydrantHeight, "hydrant"); break;
                        case "bench": solids.Box(p.X, p.Z, BenchWidth, BenchDepth, p.Yaw, p.Y, p.Y + BenchHeight, "bench"); break;
                        default: throw new InvalidDataException($"prop {p.Id} of tile {tile.Key}: the crowd has no solid for a {p.Kind} (WorldObjects says it has one)");
                    }
                }
                foreach (var p in tile.SignalPoles)
                {
                    if (p.Id != null && !seen.Add(p.Id)) continue;
                    solids.Circle(p.X, p.Z, SignalRadius, 0, SignalHeight, "signal");
                }
                if (tile.Trees != null)
                {
                    foreach (var t in tile.Trees)
                    {
                        if (!Near(t.X, t.Z, 1)) continue;
                        solids.Circle(t.X, t.Z, TreeRadius * Math.Max(0.8, Math.Min(1.4, t.S)), 0, TreeHeight, "tree");
                    }
                }
                if (tile.Boxes == null) continue;
                // A bus shelter is one solid: the box round its back and end walls (the player meets those as hidden colliders
                // behind the glass). Walkers go round it; steering between thin walls made them slide.
                var shelters = ShelterFootprints(tile.Boxes, out var walls);
                foreach (var (x, z, width, depth, yaw, minY, maxY) in shelters)
                {
                    if (maxY < curb + 0.2 || minY > curb + 1.8) continue;
                    if (!Near(x, z, Math.Sqrt(width * width + depth * depth) / 2)) continue;
                    solids.Box(x, z, width, depth, yaw, minY, maxY, "shelter");
                }
                for (int i = 0; i < tile.Boxes.Length; i++)
                {
                    // solid in the export, or a drawn kind the catalogue gives a body (a bus stop's pole)
                    if (!WorldObjects.TileBody(tile.Boxes[i], curb, out var b) || !WorldObjects.OfBox(tile.Boxes[i]).Crowd) continue;
                    // Other hidden solids (building shells, interiors) stay out; the graph already routes walkers round buildings.
                    if (walls.Contains(i) || b.IsHidden && !IsShelterPart(b)) continue;
                    double minY = b.Y - b.Height / 2, maxY = b.Y + b.Height / 2;
                    if (maxY < curb + 0.2 || minY > curb + 1.8) continue; // nothing at a walker's knee
                    double radius = Math.Sqrt(b.Width * b.Width + b.Depth * b.Depth) / 2;
                    if (!Near(b.X, b.Z, radius)) continue;
                    // A pitched box (a ramp, a stair flight) is walked on, not into; its footprint stays a solid only above knee height.
                    if (Math.Abs(b.Pitch) > 0.02) continue;
                    solids.Box(b.X, b.Z, b.Width, b.Depth, b.Yaw, minY, maxY, IsShelterPart(b) ? "shelter" : "box");
                }
            }
        }
    }
}
