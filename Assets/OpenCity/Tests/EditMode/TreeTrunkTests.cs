using System;
using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.Look;
using OpenCity.Session;
using OpenCity.Tiers;
using OpenCity.TwoWheel.Ride;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>
    /// Street tree trunks as colliders (TileTrunks): one capsule per stub tree, the radius rule, the trees' clip across tiles,
    /// the capsule's reach below and above the pavement, and the clearance of the places the play session and its smoke use
    /// (browser/JS frame throughout: x east, z south; Unity's x is the mirror of it).
    /// </summary>
    public class TreeTrunkTests
    {
        static LookStub stub;
        static LookStub Stub => stub ??= LookStub.LoadDefault();

        readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in made) if (go != null) UnityEngine.Object.DestroyImmediate(go);
            made.Clear();
        }

        static Rows Trees => new Rows(Stub.trees, Stub.fields.trees);

        /// <summary>A 192 m tile round the first tree.</summary>
        static (float x0, float z0, float x1, float z1) TileRect()
        {
            var trees = Trees;
            Assert.Greater(trees.Count, 0, "the look stub has no street trees");
            float x = trees[0, trees.Field("x")], z = trees[0, trees.Field("z")];
            return (x - 96f, z - 96f, x + 96f, z + 96f);
        }

        TileTrunks BuildTile(out Transform root, out Transform holder, (float x0, float z0, float x1, float z1) rect)
        {
            var rootGo = new GameObject("test tile root");
            var holderGo = new GameObject("holder");
            holderGo.transform.SetParent(rootGo.transform, false);
            made.Add(rootGo);
            root = rootGo.transform;
            holder = holderGo.transform;
            return TileTrunks.Build(root, holder, Stub.ClipTrees(rect.x0, rect.z0, rect.x1, rect.z1), Stub.fields.trees, Stub.curb);
        }

        [Test]
        public void TheRadiusRuleIsTheDrawnBarkClamped()
        {
            Assert.AreEqual(0.15f, TileTrunks.Radius(0.5f, 0.85f), 1e-5f, "thin trees still get the lower bound");
            Assert.AreEqual(0.3f, TileTrunks.Radius(6f, 1.15f), 1e-5f, "big trees stop at the upper bound");
            Assert.AreEqual(0.09f * 2f * 1f, TileTrunks.Radius(2f, 1f), 1e-5f);
            var trees = Trees;
            int ts = trees.Field("scale"), tw = trees.Field("wide");
            for (int i = 0; i < trees.Count; i++)
            {
                float r = TileTrunks.Radius(trees[i, ts], trees[i, tw]);
                Assert.That(r, Is.InRange(0.15f, 0.3f), $"tree {i} radius");
            }
        }

        [Test]
        public void TheTreeClipPartitionsEveryTreeOnce()
        {
            var trees = Trees;
            int tx = trees.Field("x"), tz = trees.Field("z");
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i < trees.Count; i++)
            {
                minX = Mathf.Min(minX, trees[i, tx]); maxX = Mathf.Max(maxX, trees[i, tx]);
                minZ = Mathf.Min(minZ, trees[i, tz]); maxZ = Mathf.Max(maxZ, trees[i, tz]);
            }
            const float Size = 192f;
            float startX = Mathf.Floor(minX / Size) * Size, startZ = Mathf.Floor(minZ / Size) * Size;
            int total = 0;
            for (float x = startX; x <= maxX; x += Size)
                for (float z = startZ; z <= maxZ; z += Size)
                {
                    var rows = Stub.ClipTrees(x, z, x + Size, z + Size);
                    Assert.AreEqual(0, rows.Length % Stub.fields.trees.Length);
                    total += rows.Length / Stub.fields.trees.Length;
                    // the same rows the full clip keeps
                    CollectionAssert.AreEqual(Stub.Clip(x, z, x + Size, z + Size).trees, rows, $"tile at {x}, {z}");
                }
            Assert.AreEqual(trees.Count, total, "a tree fell in no tile or in two");
        }

        [Test]
        public void TheFurnitureClipStillLeavesTheTreesOut()
        {
            var (x0, z0, x1, z1) = TileRect();
            Assert.AreEqual(0, Stub.ClipFurniture(x0, z0, x1, z1).trees.Length);
        }

        [Test]
        public void EveryTreeOfATileGetsOneCapsuleOnTheStreetSolidLayer()
        {
            var rect = TileRect();
            int expected = Stub.ClipTrees(rect.x0, rect.z0, rect.x1, rect.z1).Length / Stub.fields.trees.Length;
            Assert.Greater(expected, 0);
            int built = TileTrunks.Built;
            var set = BuildTile(out var root, out _, rect);
            Assert.NotNull(set);
            Assert.AreEqual(built + 1, TileTrunks.Built);
            Assert.AreEqual(expected, set.Count);
            Assert.AreEqual(PhysicsLayers.StreetSolid, set.gameObject.layer);
            Assert.IsTrue(set.gameObject.isStatic);
            Assert.AreEqual("Colliders", set.transform.parent.name);
            Assert.AreSame(root, set.transform.parent.parent);
            Assert.IsNull(set.GetComponent<Rigidbody>());
            var capsules = set.GetComponents<CapsuleCollider>();
            Assert.AreEqual(expected, capsules.Length);
            Assert.Contains(set, (System.Collections.ICollection)TileTrunks.Loaded);
        }

        [Test]
        public void TheCapsuleReachesBelowThePavementAndUpToTheTrunkHeight()
        {
            var set = BuildTile(out _, out _, TileRect());
            float curb = Stub.curb;
            var capsules = set.GetComponents<CapsuleCollider>();
            Assert.Greater(capsules.Length, 0);
            foreach (var c in capsules)
            {
                Assert.AreEqual(1, c.direction, "vertical");
                Assert.IsFalse(c.isTrigger);
                float bottom = set.transform.TransformPoint(c.center).y - c.height * 0.5f;
                float top = set.transform.TransformPoint(c.center).y + c.height * 0.5f;
                Assert.AreEqual(curb + 3.2f, top, 1e-3f, "top at the trunk height");
                Assert.AreEqual(curb - (c.radius + 0.3f), bottom, 1e-3f, "bottom a radius and 0.3 m below the pavement");
            }
        }

        [Test]
        public void NearestFindsATrunkAtItsWorldFoot()
        {
            var rect = TileRect();
            var set = BuildTile(out _, out _, rect);
            var trees = Trees;
            float x = trees[0, trees.Field("x")], z = trees[0, trees.Field("z")];
            var at = new Vector3(-x, Stub.curb, z); // the holder stands at the origin, x mirrored
            Assert.IsTrue(TileTrunks.Nearest(at, 0.05f, out var foot, out float radius));
            Assert.AreEqual(at.x, foot.x, 1e-3f);
            Assert.AreEqual(at.z, foot.z, 1e-3f);
            Assert.AreEqual(Stub.curb, foot.y, 1e-3f);
            Assert.That(radius, Is.InRange(0.15f, 0.3f));
            var near = new List<(Vector3 foot, float radius)>();
            Assert.GreaterOrEqual(TileTrunks.Near(at, 0.05f, near), 1);
            Assert.GreaterOrEqual(TileTrunks.Total, set.Count);
            Assert.IsFalse(TileTrunks.Nearest(at + new Vector3(5000f, 0f, 0f), 0.05f, out _, out _));
        }

        [Test]
        public void ATileWithNoTreesBuildsNothing()
        {
            var root = new GameObject("empty tile");
            made.Add(root);
            Assert.IsNull(TileTrunks.Build(root.transform, root.transform, new float[0], Stub.fields.trees, Stub.curb));
        }

        // ---- clearance of the places the session and the smoke use ----

        /// <summary>Gap between the nearest trunk (stub frame) and a rectangle half <paramref name="halfWidth"/> by <paramref name="halfLength"/>
        /// at (x, z) heading <paramref name="yaw"/> (0 = +z); negative when a trunk's circle reaches into it.</summary>
        static float Clearance(double x, double z, float halfWidth, float halfLength, double yaw, out (float x, float z) tree)
        {
            var trees = Trees;
            int tx = trees.Field("x"), tz = trees.Field("z"), ts = trees.Field("scale"), tw = trees.Field("wide");
            float best = float.MaxValue;
            tree = default;
            double sin = Math.Sin(yaw), cos = Math.Cos(yaw);
            for (int i = 0; i < trees.Count; i++)
            {
                double dx = trees[i, tx] - x, dz = trees[i, tz] - z;
                double along = dx * sin + dz * cos, side = dx * cos - dz * sin;
                double ex = Math.Max(Math.Abs(side) - halfWidth, 0), ez = Math.Max(Math.Abs(along) - halfLength, 0);
                float gap = (float)Math.Sqrt(ex * ex + ez * ez) - TileTrunks.Radius(trees[i, ts], trees[i, tw]);
                if (gap < best) { best = gap; tree = (trees[i, tx], trees[i, tz]); }
            }
            return best;
        }

        /// <summary>Gap between the nearest trunk and a walker of <paramref name="walkerRadius"/> moving a to b.</summary>
        static float WalkClearance((double x, double z) a, (double x, double z) b, float walkerRadius, out (float x, float z) tree)
        {
            var trees = Trees;
            int tx = trees.Field("x"), tz = trees.Field("z"), ts = trees.Field("scale"), tw = trees.Field("wide");
            float best = float.MaxValue;
            tree = default;
            double vx = b.x - a.x, vz = b.z - a.z, len2 = vx * vx + vz * vz;
            for (int i = 0; i < trees.Count; i++)
            {
                double px = trees[i, tx], pz = trees[i, tz];
                double u = len2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((px - a.x) * vx + (pz - a.z) * vz) / len2));
                double d = Math.Sqrt((px - (a.x + u * vx)) * (px - (a.x + u * vx)) + (pz - (a.z + u * vz)) * (pz - (a.z + u * vz)));
                float gap = (float)d - TileTrunks.Radius(trees[i, ts], trees[i, tw]) - walkerRadius;
                if (gap < best) { best = gap; tree = ((float)px, (float)pz); }
            }
            return best;
        }

        [Test]
        public void ThePlayerStartsAndTheCarSpotsAreClearOfTrunks()
        {
            foreach (var p in PlaySession.Starts)
                Assert.Greater(Clearance(p.X, p.Z, 0.45f, 0.45f, p.Yaw, out var t), 0f, $"player start {p.Id} is inside the trunk at {t}");
            // a car is about 2 m wide and 4.8 m long
            foreach (var p in PlaySession.CarSpots)
                Assert.Greater(Clearance(p.X, p.Z, 1.0f, 2.4f, p.Yaw, out var t), 0f, $"car spot {p.Id} reaches the trunk at {t}");
        }

        [Test]
        public void TheBikeSpotsAreClearOfTrunks()
        {
            foreach (var s in BikeCity.Spots)
                Assert.Greater(Clearance(s.X, s.Z, 0.4f, 1.0f, s.Yaw, out var t), 0f, $"{s.Bike} spot ({s.X}, {s.Z}) reaches the trunk at {t}");
        }

        [Test]
        public void TheSmokeRoutesPointsAreClearOfTrunks()
        {
            // PlaySessionRoute: the far sidewalk teleport and the crossing's way points (a person is 0.34 m wide each side)
            (double x, double z)[] points = { (309.6, 296), (309.6, 278.2), (303.2, 277.6), (295.4, 277), (295.9, 271) };
            foreach (var p in points)
                Assert.Greater(Clearance(p.x, p.z, 0.45f, 0.45f, 0, out var t), 0f, $"route point ({p.x}, {p.z}) is inside the trunk at {t}");
        }

        [Test]
        public void TheCrossingsWalkingLegsMissTheTrunks()
        {
            (double x, double z)[] legs = { (295.598, 277.679), (309.6, 278.2), (303.2, 277.6), (295.4, 277), (295.9, 271) };
            for (int i = 0; i + 1 < legs.Length; i++)
                Assert.Greater(WalkClearance(legs[i], legs[i + 1], 0.34f, out var t), 0f, $"the walk from {legs[i]} to {legs[i + 1]} hits the trunk at {t}");
        }
    }
}
