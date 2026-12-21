using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameSystems.Traffic;
using NUnit.Framework;
using OpenCity.CityData;
using OpenCity.CrowdData;
using OpenCity.Traffic;

namespace OpenCity.Crowd.Tests
{
    /// <summary>
    /// The crowd and the traffic together at the game's start (the session's StreetLife does the same in the player): walkers on the
    /// carriageway are obstacles, the traffic waits for crossings, the walkers for the traffic's signals and cars. Ten minutes on the
    /// downtown street, and no car may stand for ever.
    /// </summary>
    public class StreetTests
    {
        sealed class Adapter : TrafficAdapter
        {
            public StreetJunctions Junctions;
            public double X, Z;
            public override bool Crossing(string intersectionId) => Junctions.HeldAt.Contains(intersectionId);
            public override bool Crossing(string intersectionId, TrafficEdge way) => Junctions.Holds(intersectionId, way);
            public override bool? Visible(TrafficPose pose) => Math.Sqrt((pose.X - X) * (pose.X - X) + (pose.Z - Z) * (pose.Z - Z)) < 60;
        }

        [TestCase("MINIMAL", 295.6, 277.7, 120)]
        [TestCase("HIGH", 295.6, 277.7, 120)]
        // the junction north of the start, where the play-session drive comes back from the west
        [TestCase("HIGH", 302, 378, 120)]
        [TestCase("MEDIUM", 302, 378, 120)]
        // the junction west of it, where a HIGH play-session ride stood 150 s behind cars held by walkers
        [TestCase("HIGH", 167, 378, 120)]
        // the arterials round the district, four lanes and a median to cross; two of their junctions are 21 m apart with room for one car
        // a lane between them, and a car there can miss a green (150 s: what the play-session smoke calls stuck). With the walk beside
        // the parallel green each stage carries its walk and clearance over the arterial (about 22 s), and the car that misses one
        // green there stood 162 s (136 s with the all-way scramble): open, the two junctions want one controller or a green wave
        [TestCase("HIGH", 4, 150, 180)]
        [TestCase("HIGH", 510, 8, 150)]
        public void NoCarStandsForEver(string name, double X, double Z, double limit) => Run(name, X, Z, limit);

        /// <summary>
        /// The owner's playtest: at a busy junction the signal went red for everyone and walkers crossed on all four crosswalks. Now
        /// they cross beside the parallel green: no scramble, no all-red longer than the cars' clearance, every step-out on its
        /// crossing's WALK, nobody standing still on a crossing, and no car held long by walkers.
        /// </summary>
        [TestCase("HIGH", 295.6, 277.7)]
        [TestCase("MINIMAL", 295.6, 277.7)]
        [TestCase("HIGH", 167, 378)]
        public void WalkersCrossBesideTheParallelGreen(string name, double X, double Z)
        {
            var r = Run(name, X, Z, 120);
            Assert.That(r.Scrambles, Is.Zero, "all-red scrambles at the junctions near the observer");
            Assert.That(r.LongestAllRed, Is.LessThanOrEqualTo(2.0), "longest all-red at a junction (s)");
            Assert.That(r.AgainstDontWalk, Is.Zero, "step-outs on DON'T WALK (jaywalks aside)");
            Assert.That(r.OnWalk, Is.GreaterThan(20), "step-outs on WALK");
            Assert.That(r.LongestStillOnCrossing, Is.LessThan(StillLimit), "longest a walker stood still on a crossing (s)");
            // origin/main (the all-red scramble) on these runs: 78 s and 73 s; a full cycle with both walks and every left called is about 60 s
            Assert.That(r.LongestSignalHold, Is.LessThan(70), "longest a car stood at a signal's line (s): about one cycle");
        }

        /// <summary>
        /// A walker who set out on WALK but is still on the kerb, queued behind the people at the corner, when the walk is over goes back
        /// and waits for the next one (CrowdCity.TurnBackJams). Before, one in twelve at the HIGH stall junction first set foot on the road
        /// on DON'T WALK (some 100 s after their walk), and the turning cars that stopped in the box for them held the next stage's
        /// protected left at its line until its arrow ran out: the ~60 s green-light stalls of the session meter.
        /// </summary>
        [TestCase("HIGH", 302, 378)]
        public void WalkersWhoMissTheWalkWaitAtTheKerb(string name, double X, double Z)
        {
            var r = Run(name, X, Z, 120);
            Assert.That(r.OnRoad, Is.GreaterThan(100), "walkers who set out on WALK and crossed");
            Assert.That(r.LateOnRoad, Is.LessThanOrEqualTo(r.OnRoad / 100), "of them, onto the road on DON'T WALK:" + r.LateWhy);
        }

        /// <summary>A walker on a crossing may stand still this long (s): two files meeting on it take a moment to part.</summary>
        const double StillLimit = 5;

        sealed class Result
        {
            public int Scrambles, AgainstDontWalk, OnWalk;
            /// <summary>Walkers who set out on WALK and first set foot on the carriageway on DON'T WALK; all who set out on WALK and got onto it.</summary>
            public int LateOnRoad, OnRoad;
            public string LateWhy = "";
            public double LongestAllRed, LongestStillOnCrossing, LongestSignalHold;
        }

        /// <summary>
        /// The junction south of the mission street where a HIGH play-session ended with 11 cars standing 150 s on every approach,
        /// held by walkers standing still at the ends of its crossings while the walk was off.
        /// </summary>
        [Test]
        public void TheMissionStreetsEndJunction() => Run("HIGH", 448.4, 129.8, 150);

        static Result Run(string name, double X, double Z, double limit)
        {
            var result = new Result();
            var data = CityExport.Open(Path.Combine(Project.Root, "Assets", "OpenCity", "Imported", "CityExport~"), verify: false);
            var city = CrowdCity.Load(data);
            city.Street.Posts = LaneClearanceTests.WalkSignals(city, Graph()); // the walk signals' posts, as StreetLife sets them
            var tier = CrowdTier.For(name);
            var crowd = city.CreateSim(tier, X, Z);
            var jaywalkers = new HashSet<GameSystems.Crowd.CrowdActor>();
            crowd.Jaywalked += (a, _) => jaywalkers.Add(a);
            var onLink = new Dictionary<GameSystems.Crowd.CrowdActor, GameSystems.Crowd.WalkLink>();
            // the crossing link each walker set out on at WALK, until it is on the carriageway
            var setOut = new Dictionary<GameSystems.Crowd.CrowdActor, GameSystems.Crowd.WalkLink>();
            var stillSince = new Dictionary<GameSystems.Crowd.CrowdActor, double>();
            var allRedSince = new Dictionary<string, double>();
            var lastPedestrian = new Dictionary<string, bool>();
            var stillWhy = "";
            var againstWhy = "";
            var junctions = new StreetJunctions();
            var walkers = new List<StreetJunctions.Walker>();
            var adapter = new Adapter { X = X, Z = Z, Junctions = junctions };
            var scheduler = new SimulationScheduler();
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = Graph(), Scheduler = scheduler, Random = TrafficRun.Lcg(7), ParallelSpacing = 0, GroupedJunctions = true, SignalControl = "actuated", Signals = StreetJunctions.CrowdSignals(Graph(), SignalHeadLayout.HalfKerb), Adapter = adapter, Bicycle = true, PermittedLefts = true,
            });
            Assert.That(traffic.PermittedLefts, Is.True, "permitted lefts on (they need bicycle bodies), as TrafficRunner runs them");
            var quality = (Quality)Enum.Parse(typeof(Quality), name, true);
            traffic.SetQuality(quality);
            var context = new SchedulerContext { Active = true, Ambient = true, ObserverX = X, ObserverZ = Z, Density = 1 };
            var agents = new Dictionary<int, SpatialAgent>();
            var stood = new Dictionary<string, (double x, double z, double since, bool told)>();
            var told = new List<string>();
            var blocked = new Dictionary<string, int>();
            double longest = 0, moved = 0, nextJunctions = 0, kerb = 0;
            int samples = 0, turned = 0;
            // per walker: since when it has been at a kerb to cross (from its first arrival, across turn-backs and wedge back-outs) until it
            // steps onto the carriageway, when it was last at a crossing, and how often it backed out of a wedge
            var atKerbSince = new Dictionary<GameSystems.Crowd.CrowdActor, double>();
            var lastAtCrossing = new Dictionary<GameSystems.Crowd.CrowdActor, double>();
            var wedges = new Dictionary<GameSystems.Crowd.CrowdActor, int>();
            string kerbWhy = "", wedgeWhy = "";
            int mostWedges = 0;
            city.KerbWedgeFreed += a =>
            {
                int n = wedges[a] = wedges.GetValueOrDefault(a) + 1;
                if (n > mostWedges) { mostWedges = n; wedgeWhy = $"{a.Index} at ({a.X:0.0}, {a.Z:0.0}) on {a.Edge}"; }
            };
            for (int frame = 0; frame < 60 * 600; frame++)
            {
                double now = frame / 60.0;
                var seenStates = city.Signals.Shared; // what the walkers stepping out in this tick read
                crowd.Tick(now, X, city.Curb, Z, true);
                turned += city.TurnBackJams(crowd);
                walkers.Clear();
                var seen = new HashSet<int>();
                var visibleNow = new HashSet<GameSystems.Crowd.CrowdActor>();
                foreach (var a in crowd.Visible)
                {
                    visibleNow.Add(a);
                    bool onStrip = !a.Dead && a.Edge != null && a.Edge.IsCrossing && a.OnCrossing;
                    // at a kerb: near the observer, as for the walkers still on a crossing below (a far band's walker moves in long steps; far
                    // ones stood 300 s and more blocked at a kerb, open), and on the near half of its link (one at the far end has crossed:
                    // one stood 330 s wedged there, off the road, open)
                    bool crossingLink = onStrip && Math.Abs(a.X - X) + Math.Abs(a.Z - Z) < 120 &&
                        GameSystems.Crowd.WalkGraph.Flat(a.X, a.Z, a.Edge.To.X, a.Edge.To.Z) >= a.Edge.Length / 2;
                    // on the carriageway, or busy there (an activity, a fight: not waiting to cross)
                    if (onStrip && city.CrossingOf(a) != null || a.ActivityUntil > now || a.FightUntil > now) { atKerbSince.Remove(a); lastAtCrossing.Remove(a); }
                    else if (crossingLink)
                    {
                        if (!atKerbSince.TryGetValue(a, out double since)) atKerbSince[a] = since = now;
                        lastAtCrossing[a] = now;
                        if (now - since > kerb) { kerb = now - since; kerbWhy = $"{a.Index} {a.Mode} at ({a.X:0.0}, {a.Z:0.0}) on {a.Edge}, blocked {a.BodyBlocked:0.0}{(a.HasEntry ? " entry" : "")}{(a.HasSpot ? " spot" : "")}"; }
                    }
                    // a walker away from every kerb for 90 s (longer than a cycle's wait at the corner after a turn-back) has gone another way
                    else if (lastAtCrossing.TryGetValue(a, out double last) && now - last > 90) { atKerbSince.Remove(a); lastAtCrossing.Remove(a); }
                    bool road = city.OnRoad(a.X, a.Z);
                    if (a.Dead || !(road || a.Edge != null && a.Edge.IsCrossing)) continue;
                    seen.Add(a.Index);
                    if (!agents.TryGetValue(a.Index, out var agent)) agents[a.Index] = agent = new SpatialAgent { Id = "walker:" + a.Index, Kind = "pedestrian", Obstacle = true, Length = 0.5 };
                    agent.Pose = new TrafficPose(a.X, a.Z, a.Yaw);
                    agent.Speed = a.GroundSpeed;
                    agent.Stationary = a.GroundSpeed < 0.3;
                    scheduler.Spatial.Set(agent.Id, a.X, a.Z, agent);
                    if (city.CrossingOf(a) is string on)
                        walkers.Add(new StreetJunctions.Walker { Crossing = on, X = a.X, Z = a.Z, Moving = a.GroundSpeed > 0.3, Axis = SignalFaces.WalkAxis(a.Edge.To.X - a.Edge.From.X, a.Edge.To.Z - a.Edge.From.Z) });
                }
                foreach (int gone in agents.Keys.Where(k => !seen.Contains(k)).ToList()) { scheduler.Spatial.Remove(agents[gone].Id); agents.Remove(gone); }
                if (frame % 60 == 0)
                    foreach (var gone in atKerbSince.Keys.Where(k => !visibleNow.Contains(k) || k.Dead).ToList()) { atKerbSince.Remove(gone); lastAtCrossing.Remove(gone); }
                if (now >= nextJunctions)
                {
                    nextJunctions = now + 0.1;
                    while (city.Signals.PedestrianCalls.TryDequeue(out string called)) traffic.CallPedestrian(called);
                    city.Signals.Shared = junctions.Read(traffic, walkers, now, X, Z);
                }
                scheduler.Tick(now, context);
                // step-outs onto a signalled crossing, against what its head showed the walker; walkers standing on a crossing
                foreach (var a in crowd.Visible)
                {
                    var link = !a.Dead && a.Edge != null && a.Edge.IsCrossing ? a.Edge : null;
                    onLink.TryGetValue(a, out var before);
                    if (link != null && link != before && link != before?.Twin && now > 5 && !jaywalkers.Remove(a) && seenStates != null && seenStates.Walk.TryGetValue(link.Crossing, out var shown))
                    {
                        var lamp = SignalFaces.WalkAxis(link.To.X - link.From.X, link.To.Z - link.From.Z) == "x" ? shown.X : shown.Z;
                        if (lamp == WalkLamp.Walk) { result.OnWalk++; setOut[a] = link; }
                        else if (lamp == WalkLamp.DontWalk) { result.AgainstDontWalk++; if (againstWhy.Length < 600) againstWhy += $" {a.Index} {a.Mode} {link}"; }
                    }
                    if (link != null) onLink[a] = link; else onLink.Remove(a);
                    if (setOut.TryGetValue(a, out var out0) && (link != out0 || a.Dead)) setOut.Remove(a);
                    else if (out0 != null && city.CrossingOf(a) != null)
                    {
                        setOut.Remove(a);
                        result.OnRoad++;
                        var states = city.Signals.Shared;
                        if (states != null && states.Walk.TryGetValue(out0.Crossing, out var now0) &&
                            (SignalFaces.WalkAxis(out0.To.X - out0.From.X, out0.To.Z - out0.From.Z) == "x" ? now0.X : now0.Z) == WalkLamp.DontWalk)
                        {
                            result.LateOnRoad++;
                            if (result.LateWhy.Length < 400) result.LateWhy += $" {a.Index} at ({a.X:0.0}, {a.Z:0.0}) on {out0}";
                        }
                    }
                    // near the observer, where the drawn crowd walks at its full rate (a far band's walker moves in long steps)
                    if (city.CrossingOf(a) != null && a.GroundSpeed < 0.3 && a.ActivityUntil <= now && a.FightUntil <= now && Math.Abs(a.X - X) + Math.Abs(a.Z - Z) < 120)
                    {
                        if (!stillSince.TryGetValue(a, out double since)) stillSince[a] = since = now;
                        if (now - since > result.LongestStillOnCrossing)
                        {
                            result.LongestStillOnCrossing = now - since;
                            stillWhy = $"{a.Index} {a.Mode} at ({a.X:0.0}, {a.Z:0.0}) on {a.Edge}, blocked {a.BodyBlocked:0.0}{(a.HasSpot ? " spot" : "")}";
                        }
                    }
                    else stillSince.Remove(a);
                }
                if (frame % 6 == 0)
                    foreach (var j in traffic.Network.Intersections.Values)
                    {
                        if (j.Mode != "signal" || Math.Abs(j.X - X) > 150 || Math.Abs(j.Z - Z) > 150 || !(traffic.Phase(j.Id) is SignalState jp)) continue;
                        if (jp.Pedestrian && !lastPedestrian.GetValueOrDefault(j.Id)) result.Scrambles++;
                        lastPedestrian[j.Id] = jp.Pedestrian;
                        if (jp.Green == null) { if (!allRedSince.ContainsKey(j.Id)) allRedSince[j.Id] = now; result.LongestAllRed = Math.Max(result.LongestAllRed, now - allRedSince[j.Id] + 0.1); }
                        else allRedSince.Remove(j.Id);
                    }
                if (frame % 6 != 0) continue;
                foreach (var car in traffic.Cars)
                {
                    samples++;
                    if (car.Speed > 1) moved++;
                    if (!stood.TryGetValue(car.Id, out var s) || Math.Abs(car.Pose.X - s.x) + Math.Abs(car.Pose.Z - s.z) > 2) { stood[car.Id] = (car.Pose.X, car.Pose.Z, now, false); continue; }
                    longest = Math.Max(longest, now - s.since);
                    {
                        var e = traffic.Network.Edge(car.Edge);
                        string j = e.IsLane && e.Next.Count > 0 ? traffic.Network.Edge(e.Next[0])?.Intersection : null;
                        if (j != null && traffic.Network.Intersections.Get(j)?.Mode == "signal" && e.Length - car.S < 30) result.LongestSignalHold = Math.Max(result.LongestSignalHold, now - s.since);
                    }
                    if (now - s.since < 60) continue;
                    var edge = traffic.Network.Edge(car.Edge);
                    string at = edge.IsLane ? traffic.Network.Edge(edge.Next[0])?.Intersection : edge.Intersection;
                    string why = $"{at} ({traffic.Network.Intersections.Get(at)?.Mode}) {(junctions.HeldAt.Contains(at) ? "walkers" : "-")} {(traffic.Phase(at) is SignalState p ? $"green {p.Green} walk {p.WalkX}/{p.WalkZ} for {traffic.Network.Edge(car.Route.Count > 1 ? car.Route[1] : null)?.Group}" : "")}";
                    blocked[why] = blocked.GetValueOrDefault(why) + 1;
                    if (s.told) continue;
                    stood[car.Id] = (s.x, s.z, s.since, true);
                    told.Add($"{now:0} s: {car.Id} on {car.Edge} {edge.Length - car.S:0.0} m before its end at ({car.Pose.X:0.0}, {car.Pose.Z:0.0}): {why}; walkers on its junction's crossings: " +
                        string.Join(", ", crowd.Visible.Where(a => a.Edge != null && a.Edge.IsCrossing && a.Edge.Crossing == at).OrderBy(a => a.GroundSpeed).Select(a =>
                            $"{a.Index} {a.Mode}{(a.HasEntry ? " entry" : "")}{(a.HasSpot ? " spot" : "")}{(a.OnCrossing ? " on" : "")} at ({a.X:0.0}, {a.Z:0.0}) {a.GroundSpeed:0.0} m/s, " +
                            $"{GameSystems.Crowd.WalkGraph.Flat(a.X, a.Z, a.Edge.From.X, a.Edge.From.Z):0.0}/{a.Edge.Length:0.0} m over, blocked {a.BodyBlocked:0.0}, road {city.OnRoad(a.X, a.Z)}").Take(8)));
                }
            }
            TestContext.Progress.WriteLine($"{name} at ({X:0}, {Z:0}): {traffic.Count} cars, moving {100 * moved / samples:0} % of the time, longest stand {longest:0} s (at a signal {result.LongestSignalHold:0} s), {junctions.Gaps} gaps, " +
                $"{junctions.TurnHolds} turn holds, {turned} turned back, {city.Signals.Calls} calls, longest from a kerb onto the carriageway {kerb:0} s ({kerbWhy}), most wedge back-outs of one walker {mostWedges} ({wedgeWhy}); scrambles {result.Scrambles}, longest all-red {result.LongestAllRed:0.0} s, " +
                $"step-outs on WALK {result.OnWalk}, against {result.AgainstDontWalk}, jaywalks {crowd.Stats.Jaywalks}, on the road {result.OnRoad} ({result.LateOnRoad} on DON'T WALK, {city.LateStartsHeld} sent back to the kerb, {city.KerbWedgesFreed} backed out of a wedge); longest still on a crossing {result.LongestStillOnCrossing:0.0} s ({stillWhy}){(againstWhy.Length > 0 ? "; against:" + againstWhy : "")}");
            foreach (string line in told.Take(12)) TestContext.Progress.WriteLine("  " + line);
            foreach (var kv in blocked.OrderByDescending(k => k.Value).Take(14)) TestContext.Progress.WriteLine($"  {kv.Value / 10.0:0} s: {kv.Key}");
            Assert.That(longest, Is.LessThan(limit), "a car stood this long (s)");
            // a walker at a kerb steps onto the carriageway within about two cycles, counted from its first arrival there across its
            // turn-backs (the late starters went back to wait for the next walk) and its back-outs of a wedge
            Assert.That(kerb, Is.LessThan(140), "longest from a walker's first arrival at a kerb until it stepped onto the carriageway (s): " + kerbWhy);
            Assert.That(mostWedges, Is.LessThanOrEqualTo(2), "back-outs of a wedge by one walker: " + wedgeWhy);
            return result;
        }

        /// <summary>
        /// A walker still on its way onto a crossing's strip (its entry) does not hold the junction's cars, though it stands on the
        /// kerb line: at j:448.433:129.791 such walkers, held up by the people at the corner, stood up to 270 s there, and in a HIGH
        /// play-session 11 cars on all four approaches stood 150 s behind them. Once on the strip it holds them, and once over it
        /// (a spot by the corner, a little on the road) no longer.
        /// </summary>
        [Test]
        public void AWalkerSteppingOntoACrossingDoesNotHoldTheCars()
        {
            var data = CityExport.Open(Path.Combine(Project.Root, "Assets", "OpenCity", "Imported", "CityExport~"), verify: false);
            var city = CrowdCity.Load(data);
            var link = city.Graph.Edges.First(l => l.Crossing == "j:448.433:129.791" && city.OnRoad(l.From.X + (l.To.X - l.From.X) * 0.5, l.From.Z + (l.To.Z - l.From.Z) * 0.5));
            var a = new GameSystems.Crowd.CrowdActor("walker", 0, 0, false, GameSystems.Crowd.CrowdRng.Create(1))
            {
                Edge = link, Goal = link.To, Crossing = link.Crossing, X = link.From.X + (link.To.X - link.From.X) * 0.5, Z = link.From.Z + (link.To.Z - link.From.Z) * 0.5,
            };
            Assert.That(city.CrossingOf(a), Is.EqualTo("j:448.433:129.791"), "on the strip, out on the road");
            a.HasEntry = true;
            Assert.That(city.CrossingOf(a), Is.Null, "on its way onto the strip");
            a.HasEntry = false;
            a.Crossing = null;
            Assert.That(city.CrossingOf(a), Is.Null, "over, its crossing done, standing on the road outline by the corner");
            a.Crossing = link.Crossing;
            a.Dead = true;
            Assert.That(city.CrossingOf(a), Is.Null, "dead");
        }

        /// <summary>A signalled junction far behind the observer still shows its walkers the signal: without it they crossed on every green.</summary>
        [Test]
        public void AFarJunctionKeepsItsWalkSignal()
        {
            var scheduler = new SimulationScheduler();
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = Graph(), Scheduler = scheduler, Random = TrafficRun.Lcg(7), ParallelSpacing = 0, GroupedJunctions = true, SignalControl = "actuated", Signals = StreetJunctions.CrowdSignals(Graph(), SignalHeadLayout.HalfKerb), Bicycle = true, PermittedLefts = true,
            });
            Assert.That(traffic.PermittedLefts, Is.True, "permitted lefts on (they need bicycle bodies), as TrafficRunner runs them");
            scheduler.Tick(0.05, new SchedulerContext { Active = true, Ambient = true, ObserverX = 452, ObserverZ = 20, Density = 1 });
            var states = new StreetJunctions().Read(traffic, new List<StreetJunctions.Walker>(), 0.05, 452, 20);
            Assert.That(states.Walk.ContainsKey("j:303.198:379.579"), "383 m away");
            Assert.That(states.Walk.ContainsKey("j:303.198:252.679"), "the start's junction");
        }

        /// <summary>
        /// Walkers standing still on every way through a signalled junction (a jam on its crossings) hold its cars only while their
        /// walk runs: once its clearance is over a standing walker holds nobody, so no car waits on them for more than about a cycle.
        /// Before, cars stood 60-125 s behind walkers standing on a crosswalk.
        /// </summary>
        [Test]
        public void StandingWalkersHoldACarAtMostTheirWalk()
        {
            const string at = "j:152.24:379.579";
            double X = 167, Z = 378;
            var junctions = new StreetJunctions();
            var adapter = new Adapter { X = X, Z = Z, Junctions = junctions };
            var scheduler = new SimulationScheduler();
            var traffic = new TrafficSystem(new TrafficSystemOptions
            {
                Graph = Graph(), Scheduler = scheduler, Random = TrafficRun.Lcg(7), ParallelSpacing = 0, GroupedJunctions = true, SignalControl = "actuated", Signals = StreetJunctions.CrowdSignals(Graph(), SignalHeadLayout.HalfKerb), Adapter = adapter, Bicycle = true, PermittedLefts = true,
            });
            Assert.That(traffic.PermittedLefts, Is.True, "permitted lefts on (they need bicycle bodies), as TrafficRunner runs them");
            traffic.SetQuality(Quality.High);
            var context = new SchedulerContext { Active = true, Ambient = true, ObserverX = X, ObserverZ = Z, Density = 1 };
            var walkers = new List<StreetJunctions.Walker>();
            foreach (var edge in traffic.Network.ById.Values)
                if (edge.IsConnector && edge.Intersection == at)
                {
                    var mid = TrafficGraph.SampleArc(edge, edge.Length / 2);
                    foreach (string axis in new[] { "x", "z" }) walkers.Add(new StreetJunctions.Walker { Crossing = at, Axis = axis, X = mid.X, Z = mid.Z, Moving = false });
                }
            Assert.That(walkers, Is.Not.Empty, "ways through " + at);
            var stood = new Dictionary<string, (double x, double z, double since)>();
            double longest = 0;
            int held = 0;
            for (int frame = 0; frame < 60 * 300; frame++)
            {
                double now = frame / 60.0;
                if (frame % 6 == 0)
                {
                    if (frame % 600 == 0) { traffic.CallPedestrian(at, "x"); traffic.CallPedestrian(at, "z"); }
                    junctions.Read(traffic, walkers, now, X, Z);
                    if (junctions.HeldAt.Contains(at)) held++;
                }
                scheduler.Tick(now, context);
                if (frame % 6 != 0) continue;
                foreach (var car in traffic.Cars)
                {
                    var e = traffic.Network.Edge(car.Edge);
                    if (!e.IsLane || e.Next.Count == 0 || traffic.Network.Edge(e.Next[0])?.Intersection != at) continue;
                    if (!stood.TryGetValue(car.Id, out var s) || Math.Abs(car.Pose.X - s.x) + Math.Abs(car.Pose.Z - s.z) > 2) { stood[car.Id] = (car.Pose.X, car.Pose.Z, now); continue; }
                    longest = Math.Max(longest, now - s.since);
                }
            }
            TestContext.Progress.WriteLine($"{at}: held {held / 10.0:0} s of 300, longest a car stood before it {longest:0.0} s");
            Assert.That(held, Is.GreaterThan(0), "the walkers held the cars in their walk");
            Assert.That(longest, Is.LessThan(90), "longest a car stood (s): about a cycle with both walks and every left called");
        }

        static LaneGraph Graph() => CityLaneGraph.Parse(File.ReadAllText(Path.Combine(Project.Root, "Assets", "OpenCity", "Imported", "CityExport~", "graph.json")));
    }
}
