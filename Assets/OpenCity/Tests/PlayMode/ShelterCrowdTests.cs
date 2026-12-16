using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameSystems.Crowd;
using NUnit.Framework;
using OpenCity.CityData;
using OpenCity.CrowdData;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>
    /// Bus shelters stand on the walk lines and their back and end walls are hidden colliders: the crowd walked straight through
    /// them (owner, 2026-12-15). Real BoxColliders where the city builds them, the crowd walking past for a minute: no walker's
    /// capsule ever overlaps one.
    /// </summary>
    public class ShelterCrowdTests
    {
        readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void Clear()
        {
            foreach (var go in made) UnityEngine.Object.DestroyImmediate(go);
            made.Clear();
        }

        [TestCase("HIGH")]
        [TestCase("MINIMAL")]
        public void NoPedestrianCapsuleOverlapsAShelter(string tier)
        {
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Assets", "OpenCity", "Imported", "CityExport~"));
            if (!Directory.Exists(dir)) Assert.Ignore("no city export (run tools/fetch-opencity.mjs)");
            var export = CityExport.Open(dir, verify: false);
            var city = CrowdCity.Load(export);
            var parts = new List<BoxRow>();
            var seen = new HashSet<(long, long, long)>();
            foreach (var reference in export.Layout.Tiles)
            {
                var tile = export.LoadTile(reference.Key);
                if (tile.Boxes == null) continue;
                foreach (var b in tile.Boxes)
                    if (CrowdCity.IsShelterPart(b) && seen.Add(((long)Math.Round(b.X * 100), (long)Math.Round(b.Z * 100), (long)Math.Round(b.Width * 100)))) parts.Add(b);
            }
            Assert.That(parts.Count, Is.GreaterThan(30), "no bus shelters in the export");
            int layer = 0;
            foreach (var b in parts)
            {
                // the same frame CityMeshBuilder builds the city's colliders in: x mirrored, three.js yaw to Unity degrees
                CityPlacement.BoxEuler(b.Yaw, b.Pitch, out float pitch, out float yaw);
                var go = new GameObject("shelter part");
                go.transform.SetPositionAndRotation(new Vector3((float)-b.X, (float)b.Y, (float)b.Z), Quaternion.Euler(pitch, yaw, 0));
                go.AddComponent<BoxCollider>().size = new Vector3((float)b.Width, (float)b.Height, (float)b.Depth);
                go.layer = layer;
                made.Add(go);
            }
            Physics.SyncTransforms();

            // the busiest back wall on a walk line
            var wall = parts.Where(p => p.Width < 0.1 && city.Graph.Edges.Any(e => Distance(e, p.X, p.Z) < e.Width + 1))
                .OrderByDescending(p => city.Graph.Edges.Count(e => Distance(e, p.X, p.Z) < 12)).First();
            var crowd = city.CreateSim(CrowdTier.For(tier), wall.X, wall.Z);
            var hits = new Collider[4];
            var close = new HashSet<CrowdActor>();
            int overlaps = 0;
            string first = null;
            float r = (float)CrowdCity.BodyRadius - 0.02f;
            for (int frame = 0; frame < 30 * 60; frame++)
            {
                crowd.Tick(frame / 30.0, wall.X, city.Curb, wall.Z, true);
                city.TurnBackJams(crowd);
                foreach (var a in crowd.Visible)
                {
                    if (a.Dead) continue;
                    var feet = new Vector3((float)-a.X, (float)a.Y, (float)a.Z);
                    if ((a.X - wall.X) * (a.X - wall.X) + (a.Z - wall.Z) * (a.Z - wall.Z) < 3.0 * 3.0) close.Add(a);
                    int n = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * (0.1f + r), feet + Vector3.up * (1.75f - r), r, hits, 1 << layer, QueryTriggerInteraction.Ignore);
                    if (n == 0) continue;
                    overlaps++;
                    first ??= $"walker {a.Index} at ({a.X:F2}, {a.Z:F2}) inside {hits[0].name} at t {frame / 30.0:F1} s";
                }
            }
            Debug.Log($"[shelter crowd] {tier}: {parts.Count} shelter colliders, {close.Count} walkers by the shelter at ({wall.X:F1}, {wall.Z:F1}), overlaps {overlaps}");
            Assert.That(close.Count, Is.GreaterThan(2), "nobody walked by the shelter: the run proves nothing");
            Assert.That(overlaps, Is.Zero, first);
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
