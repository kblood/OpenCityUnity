using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenCity.Traffic;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>The traffic cars as Unity draws them: the imported Resources file through TrafficMeshes.Build, read back from the mesh.</summary>
    public sealed class TrafficCarTests
    {
        static Mesh Built(string model, string lod)
        {
            var asset = Resources.Load<TextAsset>(TrafficMeshes.CarFolder + model + "." + lod);
            Assert.That(asset, Is.Not.Null, $"{model}.{lod} is not in Resources");
            return TrafficMeshes.Build(CarMeshData.Parse(asset.bytes), model + "." + lod, true);
        }

        static CarCoverage Full(string model) => CarCoverage.Read(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "tools", "traffic", "reference", model + ".coverage.bin"));

        /// <summary>The mesh back in the files' frame: x negated again, and Unity's clockwise front turned counter-clockwise.</summary>
        static (double LostPct, double LargestCm2, double ThroughCm2) Worst(Mesh mesh, string model, bool flip = true)
        {
            var position = mesh.vertices.SelectMany(v => new[] { -v.x, v.y, v.z }).ToArray();
            var index = mesh.triangles;
            if (flip) for (int i = 0; i + 2 < index.Length; i += 3) (index[i + 1], index[i + 2]) = (index[i + 2], index[i + 1]);
            var part = mesh.colors32.Select(c => (byte)Math.Round(c.r / 25.0)).ToArray();
            return CarCoverage.Worst(Full(model).Judge(position, index, part));
        }

        [Test]
        public void TheImportedCarShowsEveryPanel([Values("mote_hatch", "vireo_coupe", "halden_suv", "linden_saloon", "skarv_gt", "tolvan_box")] string model,
            [Values("near", "far")] string lod)
        {
            var mesh = Built(model, lod);
            var worst = Worst(mesh, model);
            TestContext.WriteLine($"{model}.{lod}: {mesh.triangles.Length / 3} triangles, {mesh.vertexCount} vertices, {worst.LostPct:0.00} % lost, largest piece {worst.LargestCm2:0} cm2, see-through {worst.ThroughCm2:0} cm2");
            Assert.That(worst.LostPct, Is.LessThan(1.0));
            // tools/traffic/car-parts.json's limits; the truck's own (its side is 2.4 times a car's)
            bool truck = model == "tolvan_box";
            Assert.That(worst.LargestCm2, Is.LessThan(lod == "near" ? (truck ? 300.0 : 60.0) : (truck ? 200.0 : 100.0)));
            Assert.That(worst.ThroughCm2, Is.LessThan(120.0));
            foreach (var n in mesh.normals) Assert.That(n.magnitude, Is.EqualTo(1f).Within(0.02f));
            UnityEngine.Object.DestroyImmediate(mesh);
        }

        [Test]
        public void ACarDrawnInsideOutFails()
        {
            var mesh = Built("halden_suv", "near");
            Assert.That(Worst(mesh, "halden_suv", false).LostPct, Is.GreaterThan(30.0));
            UnityEngine.Object.DestroyImmediate(mesh);
        }

        [Test]
        public void LampCentresLieOnTheirLamps()
        {
            var board = TrafficMeshes.SignalBoard();
            var bounds = board.bounds;
            foreach (GameSystems.Traffic.SignalLamp lamp in Enum.GetValues(typeof(GameSystems.Traffic.SignalLamp)))
            {
                var c = TrafficMeshes.LampCentre(lamp);
                Assert.That(c.z, Is.EqualTo(bounds.max.z).Within(1e-4f), $"{lamp} is not on the front");
                Assert.That(Mathf.Abs(c.x), Is.LessThan(0.1f));
                Assert.That(c.y, Is.InRange(bounds.min.y, bounds.max.y));
            }
        }

        [TestCase("red", 243, 68, 56, true), TestCase("red", 255, 195, 157, false), TestCase("red", 40, 2, 2, false)]
        [TestCase("green", 79, 203, 117, true), TestCase("green", 233, 251, 238, false)]
        [TestCase("amber", 246, 175, 50, true), TestCase("amber", 253, 245, 200, false), TestCase("amber", 243, 68, 56, false)]
        [TestCase("brake", 251, 55, 30, true), TestCase("brake", 255, 171, 123, false), TestCase("brake", 153, 11, 11, false)]
        [TestCase("left", 198, 218, 93, true), TestCase("left", 79, 203, 117, false)]
        public void TheLampRulesTellAColourFromAPaleOne(string lamp, int r, int g, int b, bool right)
        {
            string wrong = CarLookRoute.LampRules.First(x => x.Lamp == lamp).Check(new Color32((byte)r, (byte)g, (byte)b, 255));
            Assert.That(wrong == null, Is.EqualTo(right), wrong ?? "passed");
        }
    }
}
