using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenCity.CityData;

namespace OpenCity.CityData.Tests
{
    /// <summary>The catalogue of world objects (WorldObjects) against the export, without Unity.</summary>
    public class WorldObjectTests
    {
        /// <summary>The tiles the game imports: Ledger Heights and one ring round it.</summary>
        static IEnumerable<CityTile> Tiles() => Project.Export.Layout.Tiles.Where(t => t.I >= -1 && t.I <= 4 && t.J >= -1 && t.J <= 3).Select(t => Project.Export.LoadTile(t.Key));

        [Test]
        public void EveryRowHasABodyOrAReason()
        {
            foreach (var k in WorldObjects.All)
            {
                if (k.Solid) Assert.AreNotEqual(BodyMaker.None, k.Maker, k.Name);
                else { Assert.AreEqual(BodyMaker.None, k.Maker, k.Name); Assert.IsNotEmpty(k.Why ?? "", $"{k.Name} has no body and no reason"); }
                if (k.Solid && !(k.Car && k.Walker)) Assert.IsNotEmpty(k.Why ?? "", $"{k.Name}: something passes it and the row does not say why");
            }
            Assert.IsEmpty(WorldObjects.All.SelectMany(k => k.PlacedBy).GroupBy(f => f).Where(g => g.Count() > 1).Select(g => g.Key), "a file in two rows");
        }

        [Test]
        public void EverythingDrawnInReachIsCataloguedOrCovered()
        {
            var faults = new List<string>();
            var kinds = new Dictionary<string, int>();
            int reach = 0;
            foreach (var t in Tiles())
            {
                faults.AddRange(WorldObjectAudit.Boxes(t, Project.Export.Layout.Curb, out int n, kinds));
                reach += n;
                foreach (var p in t.Props) WorldObjects.Of(p.Kind, $"tile {t.Key} ({p.X:0.0}, {p.Z:0.0})");
            }
            TestContext.WriteLine($"{reach} drawn boxes in reach; " + string.Join(", ", kinds.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
            Assert.IsEmpty(faults, $"{faults.Count} faults:\n" + string.Join("\n", faults.Take(40)));
        }

        [Test]
        public void AnUnknownKindIsAnErrorThatNamesIt()
        {
            Assert.That(Assert.Throws<KeyNotFoundException>(() => WorldObjects.Of("phone box", "tile 1_1")).Message, Does.Contain("phone box").And.Contain("tile 1_1"));
            Assert.That(Assert.Throws<KeyNotFoundException>(() => WorldObjects.OfStubProp(4)).Message, Does.Contain("4"));
            Assert.AreEqual("lamp", WorldObjects.OfStubProp(0).Name, "a lamp's prop row is not an unknown kind");
        }

        /// <summary>The check sees the fault it is for: a new shape in the road, and a wall that lost its solid flag.</summary>
        [Test]
        public void ANewShapeOrALostSolidGoesRed()
        {
            double curb = Project.Export.Layout.Curb;
            var tile = Project.Export.LoadTile("1_1");
            Assert.IsEmpty(WorldObjectAudit.Boxes(tile, curb, out _));
            var clean = tile.Boxes;
            tile.Boxes = clean.Append(new BoxRow { X = 190, Y = 1, Z = 200, Width = 0.9, Height = 2, Depth = 0.9 }).ToArray();
            string fault = WorldObjectAudit.Boxes(tile, curb, out _).Single();
            Assert.That(fault, Does.Contain("0.90 x 2.00 x 0.90").And.Contain("1_1").And.Contain("190.0"));

            int wall = Array.FindIndex(clean, b => b.IsSolid && !b.IsHidden && b.Width > 2 && b.Height > 0.8 && b.Y - b.Height / 2 < 1 && b.Y + b.Height / 2 > 1.4);
            tile.Boxes = clean.ToArray();
            tile.Boxes[wall].Flags &= ~BoxRow.Solid;
            Assert.IsNotEmpty(WorldObjectAudit.Boxes(tile, curb, out _), "a wall without its solid flag");
        }
    }
}
