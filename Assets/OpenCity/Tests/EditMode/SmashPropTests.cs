using GameSystems.Smashables;
using NUnit.Framework;
using OpenCity.Look;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane smash-props (BACKLOG 85): the street furniture's rules as the game uses them (GameSystems smashables), and the tile's
    /// furniture mesh built again without the props a car knocked down.
    /// </summary>
    public class SmashPropTests
    {
        static LookStub stub;
        static LookStub Stub => stub ??= LookStub.LoadDefault();

        /// <summary>A 192 m tile round the stub's first lamp (it has lamps, and props round it).</summary>
        static (float x0, float z0, float x1, float z1) TileRect()
        {
            var lamps = new Rows(Stub.lamps, Stub.fields.lamps);
            Assert.Greater(lamps.Count, 0, "the look stub has no street lamps");
            float x = lamps[0, lamps.Field("x")], z = lamps[0, lamps.Field("z")];
            return (x - 96f, z - 96f, x + 96f, z + 96f);
        }

        [Test]
        public void TheFurnitureClipKeepsTheDressedRows()
        {
            var (x0, z0, x1, z1) = TileRect();
            var full = Stub.Clip(x0, z0, x1, z1);
            var furniture = Stub.ClipFurniture(x0, z0, x1, z1);
            CollectionAssert.AreEqual(full.lamps, furniture.lamps, "the lamp rows differ from the dressed tile's");
            CollectionAssert.AreEqual(full.props, furniture.props, "the prop rows differ");
            CollectionAssert.AreEqual(full.poles, furniture.poles, "the signal pole rows differ");
            Assert.AreEqual(full.curb, furniture.curb);
        }

        [Test]
        public void TheFurnitureIsBuiltAgainWithoutTheKnockedDownProps()
        {
            var (x0, z0, x1, z1) = TileRect();
            var sub = Stub.ClipFurniture(x0, z0, x1, z1);
            var props = new Rows(sub.props, sub.fields.props);
            int kind = props.Field("kind"), bin = -1;
            for (int i = 0; i < props.Count && bin < 0; i++) if ((int)props[i, kind] == 2) bin = i;

            var metal = new KitMesh();
            var pools = new KitMesh();
            StreetKit.StreetFurniture(sub, metal, pools);
            var noLamp = new KitMesh();
            var noLampPools = new KitMesh();
            StreetKit.StreetFurniture(sub, noLamp, noLampPools, i => i == 0);
            Assert.Less(noLamp.VertexCount, metal.VertexCount, "a knocked-down lamp still in the furniture mesh");
            Assert.Less(noLampPools.VertexCount, pools.VertexCount, "a knocked-down lamp's pools still lit");
            if (bin >= 0)
            {
                var noBin = new KitMesh();
                StreetKit.StreetFurniture(sub, noBin, new KitMesh(), null, i => i == bin);
                Assert.Less(noBin.VertexCount, metal.VertexCount, "a knocked-down bin still in the furniture mesh");
            }
        }

        [Test]
        public void SpeedsBreakLampsHydrantsAndBinsButNeverPoles()
        {
            Assert.IsFalse(SmashRules.Breaks(SmashKind.Lamp, 4.0), "a lamp broke at walking pace");
            Assert.IsTrue(SmashRules.Breaks(SmashKind.Lamp, 9.0));
            Assert.IsTrue(SmashRules.Breaks(SmashKind.Hydrant, 6.0));
            Assert.IsTrue(SmashRules.Breaks(SmashKind.Bin, 2.0));
            Assert.IsFalse(SmashRules.Breaks(SmashKind.SignalPole, 40.0), "a signal pole broke");
            Assert.IsFalse(SmashRules.Breaks(SmashKind.Bollard, 40.0), "a bollard broke");
            Assert.Greater(SmashRules.Cost(SmashKind.Lamp, 15).Damage, SmashRules.Cost(SmashKind.Bin, 15).Damage, "a lamp costs the car no more than a bin");
        }

        [Test]
        public void MinimalHasTheSmallestDebrisAndWaterBudgets()
        {
            var tiers = new[] { "MINIMAL", "LOW", "MEDIUM", "HIGH" };
            for (int i = 1; i < tiers.Length; i++)
            {
                var lo = SmashTier.Of(tiers[i - 1]);
                var hi = SmashTier.Of(tiers[i]);
                Assert.LessOrEqual(lo.LiveDebris, hi.LiveDebris, tiers[i - 1]);
                Assert.LessOrEqual(lo.Pieces, hi.Pieces, tiers[i - 1]);
                Assert.LessOrEqual(lo.Jets, hi.Jets, tiers[i - 1]);
                Assert.LessOrEqual(lo.JetParticles, hi.JetParticles, tiers[i - 1]);
            }
            Assert.Greater(SmashTier.Of("MINIMAL").Jets, 0, "no hydrant water on MINIMAL");
            Assert.IsFalse(SmashReset.Due(30, 10, 20), "a prop came back in the player's face");
            Assert.IsTrue(SmashReset.Due(30, 10, 120), "a prop far away and long unseen never came back");
        }
    }
}
