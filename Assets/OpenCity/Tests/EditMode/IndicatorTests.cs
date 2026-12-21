using System.Linq;
using GameSystems.Traffic;
using NUnit.Framework;
using OpenCity.Traffic;
using OpenCity.Vehicles;
using CarCatalog = OpenCity.Traffic.CarCatalog;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>
    /// BACKLOG 82, turn indicators and hazard lights. The traffic cars' indicator lenses as TrafficMeshes marks them for OCCar (alpha 0
    /// an indicator vertex, green 255 one on the car's left), the user-value bits a signal packs into, and the pad's shoulder chord.
    /// The blink rules themselves are GameSystems' (TurnSignals, IndicatorState; tested in its dotnet suites).
    /// </summary>
    public sealed class IndicatorTests
    {
        static Mesh Built(int model, int lod)
        {
            var asset = Resources.Load<TextAsset>(TrafficMeshes.CarFolder + TrafficMeshes.FileName(model, lod));
            Assert.That(asset, Is.Not.Null, TrafficMeshes.FileName(model, lod) + " is not in Resources");
            return TrafficMeshes.Build(CarMeshData.Parse(asset.bytes), TrafficMeshes.FileName(model, lod), true, model, lod);
        }

        [Test]
        public void EveryTrafficCarHasItsFourIndicatorsMarked([Values(0, 1, 2, 3, 4, 5)] int model, [Values(0, 1)] int lod)
        {
            var mesh = Built(model, lod);
            var v = mesh.vertices;
            var c = mesh.colors32;
            int[,] count = new int[2, 2]; // [front 0 / rear 1, car's left 0 / right 1]
            for (int i = 0; i < v.Length; i++)
            {
                int part = (int)System.Math.Round(c[i].r / 25.0);
                bool lamp = part == 3 || part == 4;
                if (!lamp) { Assert.AreEqual(255, c[i].a, "only a lamp lens can be an indicator"); Assert.AreEqual(0, c[i].g); continue; }
                // Unity's -x is the car's left (the file's +x): green marks it, so OCCar picks bit 10 there
                Assert.AreEqual(v[i].x < 0f ? 255 : 0, c[i].g, "a lamp vertex's green is its side");
                if (c[i].a == 0) count[part == 3 ? 0 : 1, v[i].x < 0f ? 0 : 1]++;
            }
            TestContext.WriteLine($"{CarCatalog.Models[model]} lod {lod}: front {count[0, 0]}/{count[0, 1]}, rear {count[1, 0]}/{count[1, 1]} indicator vertices (left/right)");
            if (lod == 0)
                for (int end = 0; end < 2; end++)
                    for (int side = 0; side < 2; side++)
                        Assert.That(count[end, side], Is.GreaterThan(0), $"{(end == 0 ? "front" : "rear")} {(side == 0 ? "left" : "right")} indicator");
            else
                Assert.That(count[0, 0] + count[1, 0] > 0 && count[0, 1] + count[1, 1] > 0, "the far mesh blinks on both sides");
        }

        [Test]
        public void TheHaldenIndicatorsAreTallEnoughToRead()
        {
            // lane smash-props: the SUV's amber patch was a 1 cm sliver; each lens now has a patch at least 6 cm tall and 10 cm wide
            var mesh = Built(2, 0);
            var v = mesh.vertices;
            var c = mesh.colors32;
            for (int part = 3; part <= 4; part++)
            {
                float yMin = float.MaxValue, yMax = float.MinValue, xMin = float.MaxValue, xMax = float.MinValue;
                for (int i = 0; i < v.Length; i++)
                {
                    if ((int)System.Math.Round(c[i].r / 25.0) != part || c[i].a != 0 || v[i].x > 0f) continue;
                    yMin = System.Math.Min(yMin, v[i].y); yMax = System.Math.Max(yMax, v[i].y);
                    xMin = System.Math.Min(xMin, -v[i].x); xMax = System.Math.Max(xMax, -v[i].x);
                }
                string lens = part == 3 ? "front" : "rear";
                TestContext.WriteLine($"halden {lens} indicator: {xMax - xMin:F3} m wide, {yMax - yMin:F3} m tall");
                Assert.That(yMax - yMin, Is.GreaterThanOrEqualTo(0.06f), lens + " indicator height");
                Assert.That(xMax - xMin, Is.GreaterThanOrEqualTo(0.10f), lens + " indicator width");
                Assert.That(yMin, Is.GreaterThan(0.8f), lens + ": the fog lamps stay white");
            }
        }

        [Test]
        public void WithoutAModelNothingIsMarked()
        {
            var asset = Resources.Load<TextAsset>(TrafficMeshes.CarFolder + TrafficMeshes.FileName(0, 0));
            var mesh = TrafficMeshes.Build(CarMeshData.Parse(asset.bytes), "unmarked", true);
            Assert.IsTrue(mesh.colors32.All(c => c.a == 255));
        }

        [Test]
        public void ASignalPacksIntoItsBits()
        {
            Assert.AreEqual(0u, CarCatalog.PackSignal(TurnSignal.None));
            Assert.AreEqual(CarCatalog.IndicatorLeft, CarCatalog.PackSignal(TurnSignal.Left));
            Assert.AreEqual(CarCatalog.IndicatorRight, CarCatalog.PackSignal(TurnSignal.Right));
            Assert.AreEqual(CarCatalog.IndicatorLeft | CarCatalog.IndicatorRight, CarCatalog.PackSignal(TurnSignal.Hazard));
            Assert.AreEqual(1024u, CarCatalog.IndicatorLeft, "bit 10, as OpenCityCar.hlsl reads it");
            Assert.AreEqual(2048u, CarCatalog.IndicatorRight, "bit 11");
            Assert.IsFalse(CarCatalog.IsIndicator(0, 2, 0.7f, 0.67f, 2.0f, 0.03f), "the body is never an indicator");
            Assert.IsFalse(CarCatalog.IsIndicator(-1, 3, 0.7f, 0.67f, 2.0f, 0.03f), "no model, nothing marked");
            Assert.IsTrue(CarCatalog.IsIndicator(0, 3, 0.7f, 0.67f, 2.0f, 0.03f));
            Assert.IsTrue(CarCatalog.IsIndicator(0, 3, -0.7f, 0.67f, 2.0f, 0.03f), "mirrored on the other side");
            Assert.IsFalse(CarCatalog.IsIndicator(0, 4, 0.7f, 0.67f, 2.0f, 0.03f), "a tail lamp is looked for at the rear");
        }

        static (bool L, bool R, bool H) Step(ref DrivingInput.Shoulders s, bool l, bool r)
        {
            s.Step(l, r, out bool il, out bool ir, out bool h);
            return (il, ir, h);
        }

        [Test]
        public void TheShouldersAreTheStalkAndTogetherTheHazards()
        {
            var s = new DrivingInput.Shoulders();
            Assert.AreEqual((false, false, false), Step(ref s, true, false), "LB down: nothing yet");
            Assert.AreEqual((true, false, false), Step(ref s, false, false), "LB let go: left indicator");
            Step(ref s, false, true);
            Assert.AreEqual((false, true, false), Step(ref s, false, false), "RB let go: right indicator");

            Step(ref s, true, false);
            Assert.AreEqual((false, false, true), Step(ref s, true, true), "RB joins LB: hazards at once");
            Assert.AreEqual((false, false, false), Step(ref s, true, true), "held: once only");
            Assert.AreEqual((false, false, false), Step(ref s, false, true), "letting one go after the chord sets no side");
            Assert.AreEqual((false, false, false), Step(ref s, false, false));
            Assert.AreEqual((false, false, true), Step(ref s, true, true), "both down in one frame: hazards");
            Step(ref s, false, false);
            Step(ref s, true, false);
            Assert.AreEqual((true, false, false), Step(ref s, false, false), "the chord is over: LB is the stalk again");
        }
    }
}
