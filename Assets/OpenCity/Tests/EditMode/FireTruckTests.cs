using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using OpenCity.Traffic;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>BACKLOG 106: the fire truck in the catalogue, its kit's mesh and its red (the engine half: FireResponseTests).</summary>
    public sealed class FireTruckTests
    {
        [Test]
        public void TheFireRolesAreRedTolvans()
        {
            foreach (string role in new[] { CarCatalog.FireRole, CarCatalog.FireHomeRole })
            {
                Assert.IsTrue(CarCatalog.IsFire(role));
                Assert.IsFalse(CarCatalog.IsPolice(role), "not the police's: the player may take it");
                Assert.AreEqual("tolvan_box", CarCatalog.Models[CarCatalog.ModelOf("traffic-7", role)]);
                Assert.AreEqual("tolvan_box", CarCatalog.Models[CarCatalog.ModelOf(new GameSystems.Traffic.TrafficCar { Id = "traffic-7", Role = role })]);
                Assert.AreEqual(CarCatalog.FireHex, CarCatalog.HexOf(0.9, role));
            }
            Assert.IsTrue(CarCatalog.Flashing(CarCatalog.FireRole));
            Assert.IsFalse(CarCatalog.Flashing(CarCatalog.FireHomeRole), "dark on the way home");
            Assert.IsFalse(CarCatalog.IsFire("civilian") || CarCatalog.IsFire("police") || CarCatalog.IsFire(null));
            Assert.AreEqual(CarCatalog.PaintHex[7], CarCatalog.HexOf(0.99, "civilian"));
        }

        [Test]
        public void TheFireRedBitIsItsOwnAndTheShaderHasTheSameRed()
        {
            uint used = CarCatalog.Pack(7, 15, true) | CarCatalog.LightsBit | CarCatalog.LampsOff | CarCatalog.IndicatorLeft | CarCatalog.IndicatorRight;
            Assert.AreEqual(0u, used & CarCatalog.FireRed);
            string hlsl = File.ReadAllText(Directory.GetFiles(Path.Combine(Application.dataPath, "OpenCity"), "OpenCityCar.hlsl", SearchOption.AllDirectories).Single());
            Assert.IsTrue(ColorUtility.TryParseHtmlString(CarCatalog.FireHex, out Color c));
            Color32 red = c;
            StringAssert.Contains($"OC_FIRE_RED = float3({red.r}.0, {red.g}.0, {red.b}.0)", hlsl);
            StringAssert.Contains("(data >> 12)", hlsl);
        }

        [Test]
        public void TheKitSitsOnTheTolvanAndIsCheap()
        {
            var near = TrafficMeshes.FireKit(0);
            var far = TrafficMeshes.FireKit(1);
            var body = TrafficMeshes.Car(CarCatalog.FireModel, 0);
            Assert.IsNotNull(body, "the Tolvan's mesh");
            TestContext.WriteLine($"near {near.triangles().Length / 3} triangles, bounds {near.bounds}; far {far.triangles().Length / 3}, bounds {far.bounds}; body {body.bounds}");
            Assert.Less(near.triangles().Length / 3, 1500);
            Assert.Less(far.triangles().Length / 3, 500);
            Assert.That((near.bounds.size - far.bounds.size).magnitude, Is.LessThan(0.1f), "the same outline from afar");
            // on the body: a hand's breadth out at the sides, the ladder within half a metre over the roof, nothing past its ends
            Assert.Less(near.bounds.max.x, 1.35f);
            Assert.Greater(near.bounds.max.y, body.bounds.max.y + 0.15f);
            Assert.Less(near.bounds.max.y, body.bounds.max.y + 0.5f);
            Assert.Greater(near.bounds.min.z, body.bounds.min.z - 0.3f);
            Assert.Less(near.bounds.max.z, body.bounds.max.z);
            Assert.Greater(near.bounds.min.y, 1f, "clear of the wheels");
        }

        /// <summary>No police blue on it: its lenses are red, on both halves of the beat.</summary>
        [Test]
        public void ItsBarIsRedOnly()
        {
            foreach (int lod in new[] { 0, 1 })
            {
                var lenses = Colours(TrafficMeshes.FireKit(lod)).Where(c => c.b == 255).ToArray();
                Assert.IsNotEmpty(lenses);
                Assert.IsTrue(lenses.All(c => c.r == 125), "part 5");
                Assert.IsTrue(lenses.Any(c => c.g == 255) && lenses.Any(c => c.g == 0), "the two halves flash in turn");
            }
        }

        static Color32[] Colours(Mesh m)
        {
            using (var data = UnityEditor.MeshUtility.AcquireReadOnlyMeshData(m))
            using (var native = new Unity.Collections.NativeArray<Color32>(m.vertexCount, Unity.Collections.Allocator.Temp))
            {
                data[0].GetColors(native);
                return native.ToArray();
            }
        }
    }

    static class FireKitMesh
    {
        /// <summary>The indices of a mesh with no CPU copy (its count is all these tests use).</summary>
        public static int[] triangles(this Mesh m) => new int[m.GetIndexCount(0)];
    }
}
