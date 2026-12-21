using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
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

        /// <summary>The look draws the city from its own rows (the look stub), not from the export's boxes: what those put in reach has a
        /// body in the export too, or a row that says why not. Doors: a shut one gets its body from TileDoors.</summary>
        [Test]
        public void TheLookDrawsNothingInReachWithoutABody()
        {
            using var gz = new GZipStream(File.OpenRead(Path.Combine(Project.Root, "Assets", "OpenCity", "Look", "Resources", "OpenCityLook", "Stub", "ledger-heights.stub.bytes")), CompressionMode.Decompress);
            var stub = JsonDocument.Parse(gz).RootElement;
            var drawn = new List<BoxRow>();
            void Add(JsonElement owner, string set)
            {
                if (!owner.TryGetProperty(set, out var data) || data.ValueKind != JsonValueKind.Array) return;
                var fields = stub.GetProperty("fields").GetProperty(set).EnumerateArray().Select(f => f.GetString()).ToList();
                var values = data.EnumerateArray().Select(v => v.GetDouble()).ToArray();
                double At(int row, string field, double or = 0) { int f = fields.IndexOf(field); return f < 0 ? or : values[row * fields.Count + f]; }
                for (int r = 0; r < values.Length / fields.Count; r++)
                    drawn.Add(new BoxRow { X = At(r, "x"), Y = At(r, "y"), Z = At(r, "z"), Width = At(r, "width"), Height = At(r, "height"), Depth = At(r, "depth", 0.02), Yaw = At(r, "yaw"), Pitch = At(r, "pitch") });
            }
            foreach (var site in stub.GetProperty("sites").EnumerateArray()) foreach (string set in new[] { "boxes", "glass", "details" }) Add(site, set);
            Add(stub, "structures");
            Add(stub, "panes");
            // the export's bodies of every imported tile, unseen, with the look's boxes in those tiles drawn round them; as one tile,
            // for a building may stand across a tile's edge
            double curb = Project.Export.Layout.Curb;
            var tiles = Tiles().ToList();
            var all = new CityTile { Key = "look", Boxes = tiles.SelectMany(t => t.Boxes).Where(b => WorldObjects.TileBody(b, curb, out _))
                .Select(b => { WorldObjects.TileBody(b, curb, out var body); body.Flags = BoxRow.Solid | BoxRow.Hidden; return body; })
                .Concat(drawn.Where(d => tiles.Any(t => d.X >= t.Bounds.MinX && d.X < t.Bounds.MaxX && d.Z >= t.Bounds.MinZ && d.Z < t.Bounds.MaxZ))).ToArray() };
            var faults = WorldObjectAudit.Boxes(all, curb, out int reach);
            TestContext.WriteLine($"{drawn.Count} boxes in the look, {reach} in reach");
            Assert.That(reach, Is.GreaterThan(1000));
            Assert.IsEmpty(faults, $"{faults.Count} faults:\n" + string.Join("\n", faults.Take(200)));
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
