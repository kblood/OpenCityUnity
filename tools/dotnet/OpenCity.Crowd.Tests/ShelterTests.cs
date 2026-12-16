using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameSystems.Crowd;
using NUnit.Framework;
using OpenCity.CityData;
using OpenCity.CrowdData;

namespace OpenCity.Crowd.Tests
{
    /// <summary>
    /// Bus shelters (their walls behind the glass are hidden colliders) are solids the walkers keep off: nobody's capsule enters
    /// one while the crowd walks past it (the owner saw them walk straight through, 2026-12-15).
    /// </summary>
    public class ShelterTests
    {
        static List<BoxRow> Shelters(CityExport export)
        {
            var parts = new List<BoxRow>();
            var seen = new HashSet<(long, long, long)>();
            foreach (var reference in export.Layout.Tiles)
            {
                var tile = export.LoadTile(reference.Key);
                if (tile.Boxes == null) continue;
                foreach (var b in tile.Boxes)
                    if (CrowdCity.IsShelterPart(b) && seen.Add(((long)Math.Round(b.X * 100), (long)Math.Round(b.Z * 100), (long)Math.Round(b.Width * 100)))) parts.Add(b);
            }
            return parts;
        }

        [Test]
        public void EveryShelterIsASolidOfTheCrowd()
        {
            var city = Project.City;
            var export = CityExport.Open(Path.Combine(Project.Root, "Assets", "OpenCity", "Imported", "CityExport~"), verify: false);
            var parts = Shelters(export);
            TestContext.Progress.WriteLine($"shelter parts in the export {parts.Count}, crowd solids tagged shelter {(city.SolidCounts.TryGetValue("shelter", out int n) ? n : 0)}");
            Assert.That(parts.Count, Is.GreaterThan(30));
            Assert.That(city.SolidCounts["shelter"], Is.GreaterThan(0));
            foreach (var b in parts.Where(p => p.Width < 0.1)) // the back walls
            {
                bool near = city.Graph.Edges.Any(e => Distance(e, b.X, b.Z) < e.Width + 2);
                if (!near) continue;
                Assert.That(city.InSolid(b.X, b.Y - b.Height / 2, b.Z), Is.True, $"the shelter wall at ({b.X:F1}, {b.Z:F1}) is no solid of the crowd");
            }
        }

        /// <summary>The walkers round the busiest shelters for two minutes each: no capsule overlaps a shelter part by more than 2 cm.</summary>
        [TestCase("HIGH")]
        [TestCase("MINIMAL")]
        public void NoWalkerWalksThroughAShelter(string tierName)
        {
            var city = Project.City;
            var export = CityExport.Open(Path.Combine(Project.Root, "Assets", "OpenCity", "Imported", "CityExport~"), verify: false);
            var parts = Shelters(export);
            var field = new ObstacleField();
            foreach (var b in parts) field.AddBox(b.X, b.Z, b.Width, b.Depth, b.Yaw, b.Y - b.Height / 2, b.Y + b.Height / 2, "shelter");
            // the back walls nearest a walk line: one per shelter, the three with the most walk graph round them
            var walls = parts.Where(p => p.Width < 0.1)
                .Select(b => (b, near: city.Graph.Edges.Count(e => Distance(e, b.X, b.Z) < 12)))
                .Where(t => city.Graph.Edges.Any(e => Distance(e, t.b.X, t.b.Z) < e.Width + 1)).OrderByDescending(t => t.near).Take(3).ToList();
            Assert.That(walls.Count, Is.GreaterThan(0), "no shelter on a walk line");
            int passed = 0, overlaps = 0;
            double worst = double.PositiveInfinity;
            var report = new List<string>();
            foreach (var (wall, _) in walls)
            {
                var crowd = city.CreateSim(CrowdTier.For(tierName), wall.X, wall.Z);
                var close = new HashSet<CrowdActor>();
                for (int frame = 0; frame < 30 * 120; frame++)
                {
                    crowd.Tick(frame / 30.0, wall.X, city.Curb, wall.Z, true);
                    city.TurnBackJams(crowd);
                    foreach (var a in crowd.Visible)
                    {
                        if (a.Dead) continue;
                        double c = field.Clearance(a.X, a.Z, a.Y + 0.1, a.Y + 1.75, 2, out _, out _);
                        if (c < 1.5) close.Add(a);
                        worst = Math.Min(worst, c);
                        if (c < CrowdCity.BodyRadius - 0.02)
                        {
                            overlaps++;
                            if (report.Count < 8) report.Add($"walker {a.Index} at ({a.X:F2}, {a.Z:F2}) {c:F2} m from the shelter at ({wall.X:F1}, {wall.Z:F1}), t {frame / 30.0:F1} s");
                        }
                    }
                }
                passed += close.Count;
            }
            TestContext.Progress.WriteLine($"{tierName}: {walls.Count} shelters, {passed} walkers within 1.5 m, least clearance {worst:F3} m, overlaps {overlaps}");
            Assert.That(passed, Is.GreaterThan(5), "nobody walked past the shelters: the run proves nothing");
            Assert.That(overlaps, Is.Zero, string.Join("\n", report));
        }

        static double Distance(WalkLink e, double x, double z)
        {
            double ux = e.To.X - e.From.X, uz = e.To.Z - e.From.Z, l2 = ux * ux + uz * uz;
            double t = l2 > 0 ? Math.Max(0, Math.Min(1, ((x - e.From.X) * ux + (z - e.From.Z) * uz) / l2)) : 0;
            double dx = e.From.X + ux * t - x, dz = e.From.Z + uz * t - z;
            return Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
