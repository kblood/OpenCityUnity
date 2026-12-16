using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using GameSystems.Crowd;
using GameSystems.Traffic;
using NUnit.Framework;
using OpenCity.CityData;
using OpenCity.CrowdData;

namespace OpenCity.Crowd.Tests
{
    static class Project
    {
        static string root;

        public static string Root
        {
            get
            {
                if (root != null) return root;
                for (var d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); d != null; d = d.Parent)
                    if (File.Exists(Path.Combine(d.FullName, "opencity.lock.json"))) return root = d.FullName;
                throw new DirectoryNotFoundException("no opencity.lock.json above the test directory");
            }
        }

        static CrowdCity city;
        public static CrowdCity City => city ??= CrowdCity.Load(CityExport.Open(Path.Combine(Root, "Assets", "OpenCity", "Imported", "CityExport~"), verify: false));
    }

    /// <summary>The crowd's street read from the pinned export (U7b).</summary>
    public class CrowdCityTests
    {
        [Test]
        public void ReadsTheWalkGraphSolidsRoadsAndSignals()
        {
            var city = Project.City;
            TestContext.Progress.WriteLine($"walk graph: {city.Graph.Nodes.Count} nodes, {city.Graph.Edges.Count} edges ({city.Graph.Walks.Count} walk lines), " +
                $"{city.Reclassified} sidewalk/corner lines over a carriageway made crossings; roads {city.Roads.Count}, pavement {city.Pavement.Count}; " +
                $"solids {city.Solids.Count} ({string.Join(", ", city.SolidCounts.Select(kv => $"{kv.Key} {kv.Value}"))}); " +
                $"signalled junctions {city.Signals.Signalled.Count}; districts {city.Districts.Count}");
            Assert.That(city.Graph.Nodes.Count, Is.EqualTo(744));
            Assert.That(city.Graph.Edges.Count, Is.GreaterThan(1000));
            Assert.That(city.Districts.Count, Is.EqualTo(4));
            Assert.That(city.Signals.Signalled.Count, Is.EqualTo(43), "every signal junction of the export runs an actuated controller");
            Assert.That(city.SolidCounts["lamp"], Is.GreaterThan(800));
            Assert.That(city.SolidCounts["box"], Is.GreaterThan(0), "bus shelters, kiosks and facades by the walk lines");
            Assert.That(city.Reclassified, Is.LessThan(40), "only the rim's turnarounds and street mouths");
            Assert.That(city.Districts.At(295.6, 277.7), Is.EqualTo("downtown"));
        }

        [Test]
        public void EveryWalkLineOutsideACrossingKeepsOffTheCarriageways()
        {
            var city = Project.City;
            int samples = 0;
            var bad = new List<string>();
            foreach (var edge in city.Graph.Edges)
            {
                if (edge.IsCrossing) continue;
                for (double s = 0; s <= edge.Length; s += 0.25)
                {
                    double t = s / edge.Length;
                    double x = edge.From.X + (edge.To.X - edge.From.X) * t, z = edge.From.Z + (edge.To.Z - edge.From.Z) * t;
                    samples++;
                    if (city.OnRoad(x, z) && bad.Count < 10) bad.Add($"{edge} ({edge.Kind}) at ({x:F2}, {z:F2})");
                }
            }
            Assert.That(bad, Is.Empty, string.Join("\n", bad));
            Assert.That(samples, Is.GreaterThan(10000));
        }

        /// <summary>The game session's junctions: the traffic's walk signals, cars in the junction, cars about to enter, and the gap
        /// given to cars that waited.</summary>
        [Test]
        public void BesideTrafficTheJunctionsAreTheTrafficsOwn()
        {
            var city = CrowdCity.Load(CityExport.Open(Path.Combine(Project.Root, "Assets", "OpenCity", "Imported", "CityExport~"), verify: false));
            var signals = city.Signals;
            string id = signals.Signalled.First();
            var states = new JunctionStates();
            states.Walk[id] = (WalkLamp.DontWalk, WalkLamp.DontWalk);
            signals.Shared = states;
            Assert.That(signals.CanCross(id, 3, 0.5, false), Is.False, "don't walk");
            Assert.That(signals.PedestrianCalls.TryDequeue(out string called) && called == id + "|x", Is.True, "the walker presses the traffic's button for its own crossing");
            Assert.That(signals.CanCross(id, 3, 0.5, true), Is.True, "a jaywalker at an empty junction");
            states = new JunctionStates();
            states.Walk[id] = (WalkLamp.Walk, WalkLamp.DontWalk);
            signals.Shared = states;
            Assert.That(signals.CanCross(id, -3, 0.5, false), Is.True, "walk along x");
            Assert.That(signals.CanCross(id, 0.2, -4, false), Is.False, "don't walk along z");
            Assert.That(signals.PedestrianCalls.TryDequeue(out called) && called == id + "|z", Is.True, "pressed for z");
            Assert.That(signals.CanCross(id, false), Is.False, "a walker of no known way: only an all-way walk");
            states.Busy.Add(id);
            Assert.That(signals.CanCross(id, 3, 0, false), Is.True, "a car in the junction beside the walk: the turners yield");
            states.Committed.Add(id);
            Assert.That(signals.CanCross(id, 3, 0, true), Is.False, "a jaywalker before a car about to enter");
            states.Walk[id] = (WalkLamp.Clear, WalkLamp.DontWalk);
            int calls = signals.Calls;
            Assert.That(signals.CanCross(id, 3, 0, false), Is.False, "the clearance: too late to start");
            Assert.That(signals.Calls, Is.EqualTo(calls), "and no press for it");
            states = new JunctionStates();
            states.Yield.Add("unsignalled");
            signals.Shared = states;
            Assert.That(signals.CanCross("unsignalled", false), Is.False, "the cars' turn");
            Assert.That(signals.CanCross("another", false), Is.True);
        }

        [Test]
        public void AStandingVehicleIsASolidUntilItIsGone()
        {
            var lamp = new ObstacleField();
            lamp.AddCircle(0, 0, 0.1, 0, 5);
            var street = new StreetSolids(lamp);
            Assert.That(street.Blocked(-3, 0.5, 5, 3, 0.5, 5), Is.False);
            var parked = new ObstacleField();
            parked.AddBox(0, 5, 2, 4.5, 0, 0, 1.5);
            street.Parked = parked;
            Assert.That(street.Blocked(-3, 0.5, 5, 3, 0.5, 5), Is.True, "through the car");
            Assert.That(street.Blocked(-3, 0.5, 0, 3, 0.5, 0), Is.True, "the lamp still stands");
            Assert.That(street.Clearance(1.5, 5, 0, 1.7, 3, out _, out _), Is.EqualTo(0.5).Within(0.01), "from the car's side");
            street.Parked = null;
            Assert.That(street.Blocked(-3, 0.5, 5, 3, 0.5, 5), Is.False, "driven off");
        }

        [Test]
        public void ASignalHoldsWalkersUntilTheirCallBringsTheWalkInterval()
        {
            var city = CrowdCity.Load(CityExport.Open(Path.Combine(Project.Root, "Assets", "OpenCity", "Imported", "CityExport~"), verify: false));
            var signals = city.Signals;
            // The signalled junction nearest the downtown street.
            string id = signals.Signalled.OrderBy(j => { var n = signals.Network.Intersections.Get(j); return Math.Abs(n.X - 295.6) + Math.Abs(n.Z - 277.7); }).First();
            foreach (var (dx, dz) in new[] { (1.0, 0.0), (0.0, 1.0) })
            {
            double refusedFor = 0, walkAt = -1, walkLength = 0;
            bool refused = false;
            var start = signals.Phase(id);
            for (double now = 0; now < 120; now += 0.1)
            {
                signals.Update(now, 295.6, 277.7, 390);
                bool open = signals.CanCross(id, dx, dz, false);
                var phase = signals.Phase(id).Value;
                Assert.That(phase.Pedestrian, Is.False, "no all-way scramble");
                if (open) Assert.That(phase.Green, Is.EqualTo(dx > 0 ? "x" : "z"), "walking beside the parallel green");
                if (!open) { refused = true; if (walkAt < 0) refusedFor += 0.1; }
                else if (refused && walkAt < 0) walkAt = now;
                if (walkAt >= 0 && open) walkLength += 0.1;
                if (walkAt >= 0 && !open) break;
            }
            TestContext.Progress.WriteLine($"{id} along ({dx}, {dz}): refused {refusedFor:F1} s, then walk from {walkAt:F1} s for {walkLength:F1} s ({signals.Calls} calls)");
            Assert.That(walkAt, Is.GreaterThan(0), "the call brings a walk");
            Assert.That(refusedFor, Is.LessThan(60));
            Assert.That(walkLength, Is.GreaterThan(3));
            }
        }
    }

    /// <summary>
    /// Ten minutes of each tier's crowd on the pinned city along the plaza and the downtown street, stopping and driving between
    /// them (U7b acceptance): nobody in a carriageway outside a crossing, nobody inside a solid, every walker on their walk
    /// strip (or in a standable spot), no two bodies overlapping (walker and walker, walker and player, walker and solid, by
    /// the capsule), the 3.1 counts drawn, the crowd's CPU (signals plus the crowd tick) inside 3 ms on HIGH.
    /// </summary>
    public class CrowdSoakTests
    {
        // (time s, x, z): on foot round the plaza, drive to the downtown street, walk it, drive to midrise, drive back.
        private static readonly double[][] Route =
        {
            new[] { 0.0, 72.97, 90.79 }, new[] { 50.0, 140, 90.79 }, new[] { 120.0, 140, 90.79 }, new[] { 150.0, 295.6, 120 },
            new[] { 180.0, 295.6, 277.7 }, new[] { 240.0, 295.6, 360 }, new[] { 330.0, 295.6, 360 }, new[] { 420.0, -300, 310 },
            new[] { 480.0, -300, 310 }, new[] { 600.0, 72.97, 90.79 },
        };

        /// <summary>The route's stretches on foot (the rest is driven, and the crowd leaves the car to the traffic).</summary>
        private static bool OnFoot(double now) => now < 120 || now > 180 && now < 330;

        /// <summary>The capsule the audits check: a shoulder half-width, 3 cm inside the body the crowd keeps.</summary>
        public const double AuditRadius = CrowdCity.BodyRadius - 0.03;

        private static (double x, double z) Observer(double now)
        {
            for (int i = 1; i < Route.Length; i++)
            {
                if (now > Route[i][0]) continue;
                double t = (now - Route[i - 1][0]) / (Route[i][0] - Route[i - 1][0]);
                return (Route[i - 1][1] + (Route[i][1] - Route[i - 1][1]) * t, Route[i - 1][2] + (Route[i][2] - Route[i - 1][2]) * t);
            }
            return (Route[^1][1], Route[^1][2]);
        }

        /// <summary>The crowd the game builds for a tier (Runtime/Crowd/CrowdDirector does the same).</summary>
        public static CrowdSim Build(CrowdCity city, CrowdTier tier, double ox, double oz) => city.CreateSim(tier, ox, oz);

        /// <summary>
        /// The player-crowd smoke's jump from the downtown street to the plaza (PlayerRoute.Crowd.cs): within half a second the
        /// tier is drawn round the plaza, everyone off the carriageways and out of solids, and it holds for ten seconds.
        /// </summary>
        [TestCase("MINIMAL")]
        [TestCase("HIGH")]
        public void ATeleportToThePlazaDrawsTheTierWithinHalfASecond(string name)
        {
            var city = Project.City;
            var tier = CrowdTier.For(name);
            const double DowntownX = 295.598, DowntownZ = 277.679, PlazaX = 72.97, PlazaZ = 90.791;
            var sim = Build(city, tier, DowntownX, DowntownZ);
            const int Fps = 60;
            int frame = 0, fewest = int.MaxValue, road = 0, inside = 0, at = 0;
            double nextSignals = 0;
            void Tick(double ox, double oz)
            {
                double now = frame++ / (double)Fps;
                if (now >= nextSignals) { city.Signals.Update(now, ox, oz, tier.DrawRadius + 60); nextSignals = now + 0.1; }
                sim.Tick(now, ox, city.Curb, oz, true);
            }
            while (frame < Fps * 20) Tick(DowntownX, DowntownZ);
            int downtown = sim.Visible.Count;
            for (int i = 0; i < Fps / 2; i++) Tick(PlazaX, PlazaZ);
            at = sim.Visible.Count;
            for (int i = 0; i < Fps * 10; i++)
            {
                Tick(PlazaX, PlazaZ);
                fewest = Math.Min(fewest, sim.Visible.Count);
                if (i % 15 != 0) continue;
                foreach (var a in sim.Visible)
                {
                    if (city.OnRoad(a.X, a.Z) && !(a.Edge != null && a.Edge.IsCrossing)) road++;
                    if (city.InSolid(a.X, a.Y, a.Z, 0)) inside++;
                }
            }
            TestContext.Progress.WriteLine($"{tier.Name}: {downtown} drawn downtown; at the plaza {at} of {sim.PeopleCap} half a second after the jump, " +
                $"fewest {fewest} over the next 10 s; {sim.Stats.Reseeds} reseeds; road {road}, solid {inside}");
            Assert.That(sim.Stats.Reseeds, Is.EqualTo(1));
            Assert.That(at, Is.GreaterThanOrEqualTo(sim.PeopleCap * 0.95));
            Assert.That(fewest, Is.GreaterThanOrEqualTo(sim.PeopleCap * 0.9));
            Assert.That(road + inside, Is.Zero);
        }

        [TestCase("MINIMAL")]
        [TestCase("LOW")]
        [TestCase("MEDIUM")]
        [TestCase("HIGH")]
        public void TenMinutesOnTheStreetStayOffTheRoadOutOfSolidsAndInBudget(string name)
        {
            var city = CrowdCity.Load(CityExport.Open(Path.Combine(Project.Root, "Assets", "OpenCity", "Imported", "CityExport~"), verify: false));
            var tier = CrowdTier.For(name);
            var sim = Build(city, tier, Route[0][1], Route[0][2]);
            var times = new List<double>();
            int checks = 0, road = 0, inside = 0, strip = 0, spots = 0;
            var failures = new List<string>();
            var bodyFailures = new List<string>();
            var bodies = new BodyAudit();
            var audited = new List<CrowdActor>();
            var settled = new Dictionary<string, (int min, double sum, int n, int cap)>
            {
                ["plaza"] = (int.MaxValue, 0, 0, 0), ["downtown"] = (int.MaxValue, 0, 0, 0), ["midrise"] = (int.MaxValue, 0, 0, 0),
            };
            var clock = new Stopwatch();
            const int Fps = 60, Seconds = 600;
            double nextSignals = 0, px = Route[0][1], pz = Route[0][2];
            for (int frame = 0; frame <= Fps * Seconds; frame++)
            {
                double now = frame / (double)Fps;
                var (ox, oz) = Observer(now);
                clock.Restart();
                if (now >= nextSignals) { city.Signals.Update(now, ox, oz, tier.DrawRadius + 60); nextSignals = now + 0.1; }
                // The player walks the route as a body: it slides round walkers (PlayerMotor does the same in the game) and is
                // put back on the route when it falls behind or gets in a car.
                bool onFoot = OnFoot(now);
                if (!onFoot || WalkGraph.Flat(px, pz, ox, oz) > 3) { px = ox; pz = oz; }
                else
                {
                    double dx = ox - px, dz = oz - pz;
                    sim.Body.ClipPlayer(px, pz, ref dx, ref dz);
                    px += dx; pz += dz;
                }
                sim.SetPlayer(onFoot, px, pz);
                sim.Tick(now, ox, city.Curb, oz, true);
                clock.Stop();
                if (frame > Fps * 2) times.Add(clock.Elapsed.TotalMilliseconds);
                string window = now > 90 && now < 120 ? "plaza" : now > 300 && now < 330 ? "downtown" : now > 450 && now < 480 ? "midrise" : null;
                if (window != null)
                {
                    var w = settled[window];
                    settled[window] = (Math.Min(w.min, sim.Visible.Count), w.sum + sim.Visible.Count, w.n + 1, sim.PeopleCap);
                }
                if (frame % 15 != 0) continue;
                audited.Clear();
                foreach (var a in sim.Simulated) if (!a.Reserved) audited.Add(a);
                bodies.Add(Bodies.Audit(audited, sim.Neighbours, city.Solids, AuditRadius, 0.5, onFoot, px, pz, sim.Body.Options.PlayerRadius,
                    bodyFailures, 12));
                foreach (var a in sim.Ambient)
                {
                    if (a.Expired) continue;
                    checks++;
                    var e = a.Edge;
                    if (city.OnRoad(a.X, a.Z) && !(e != null && e.IsCrossing))
                    {
                        road++;
                        if (failures.Count < 12) failures.Add($"{now:F2}s {a} in a carriageway on {e} ({e?.Kind})");
                    }
                    if (city.InSolid(a.X, a.Y, a.Z, 0))
                    {
                        inside++;
                        city.Solids.Inside(a.X, a.Y + CrowdCity.KneeHeight, a.Z, 0, out string tag);
                        if (failures.Count < 12) failures.Add($"{now:F2}s {a} inside a {tag}");
                    }
                    if (a.HasSpot)
                    {
                        // In a spot: off the road (above), and the spot on standable ground.
                        spots++;
                        if (!sim.Body.Options.Standable(a.SpotX, a.Y, a.SpotZ) && failures.Count < 12)
                            failures.Add($"{now:F2}s {a} in a spot (kind {a.SpotKind}) that is not standable");
                        continue;
                    }
                    if (a.HasEntry || e == null) continue;
                    // The body strip: the browser's, with a portal of 0.35 m at each end that reaches as far past the corner.
                    double portal = sim.Body.Options.Portal;
                    double ux = (e.To.X - e.From.X) / e.Length, uz = (e.To.Z - e.From.Z) / e.Length;
                    double x = a.X - e.From.X, z = a.Z - e.From.Z;
                    double along = x * ux + z * uz, lateral = Math.Abs(z * ux - x * uz);
                    if (lateral > Math.Max(e.Width, portal) + 1e-6 || along < -portal - 1e-6 || along > e.Length + portal + 1e-6)
                    {
                        strip++;
                        if (failures.Count < 12) failures.Add($"{now:F2}s {a} off {e} (along {along:F3} of {e.Length:F2}, lateral {lateral:F3} > {e.Width:F2})");
                    }
                }
            }
            times.Sort();
            double mean = times.Average(), p99 = times[(int)(times.Count * 0.99)], max = times[^1];
            string counts = string.Join("; ", settled.Select(kv => $"{kv.Key} min {kv.Value.min} mean {kv.Value.sum / Math.Max(1, kv.Value.n):F0} of {kv.Value.cap}"));
            TestContext.Progress.WriteLine($"{tier.Name} {tier.Near}/{tier.Mid}/{tier.Far} = {tier.Total}: visible {counts}; crowd CPU mean {mean:F3} ms, p99 {p99:F3} ms, " +
                $"max {max:F2} ms; {checks} walker checks: road {road}, solid {inside}, strip {strip}; {sim.Stats.Recycled} recycled, {sim.Stats.Crossings} crossings, " +
                $"{sim.Stats.Jaywalks} jaywalks, {city.Signals.Calls} signal calls, {sim.Stats.StallEvents} stalls, {sim.Stats.TurnBacks} turned back; " +
                $"{spots} in spots; bodies: {bodies}" + string.Concat(bodyFailures.Select(f => "\n  " + f)));
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
            Assert.That(checks, Is.GreaterThan(tier.Total * 1000));
            Assert.That(bodies.WalkerOverlaps + bodies.PlayerOverlaps + bodies.SolidOverlaps, Is.Zero, bodies + "\n" + string.Join("\n", bodyFailures));
            // The 3.1 counts at the plaza and on the downtown street (district density 1); midrise draws its district's share (0.85).
            Assert.That(settled["plaza"].cap, Is.EqualTo(tier.Total));
            Assert.That(settled["downtown"].cap, Is.EqualTo(tier.Total));
            // People come and go (a destination reached, a walker past the draw radius refilled at 2 Hz): the drawn count holds
            // the cap on average and never drops a tenth below it.
            foreach (var kv in settled)
            {
                Assert.That(kv.Value.sum / kv.Value.n, Is.GreaterThanOrEqualTo(kv.Value.cap * 0.95), $"{kv.Key}: mean visible walkers");
                Assert.That(kv.Value.min, Is.GreaterThanOrEqualTo((int)(kv.Value.cap * 0.9)), $"{kv.Key}: fewest visible walkers");
            }
            if (tier.Name == "HIGH") Assert.That(mean, Is.LessThan(3), "crowd CPU on HIGH");
        }
    }
}
