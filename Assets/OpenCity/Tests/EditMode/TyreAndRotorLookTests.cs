using System.Collections.Generic;
using GameSystems.Vehicles;
using NUnit.Framework;
using OpenCity.Session;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>
    /// Polish: a deflated tyre's drawing (<see cref="CarTyres.Look"/>: the wheel low on the solver's smaller radius, the rim round, the
    /// tyre wider and pressed into the road, the rubber squeezed out at the contact) and the police helicopter's main rotor, four blades
    /// from the hub (<see cref="HeliRotor"/>; four bars through the hub read as eight).
    /// </summary>
    public class TyreAndRotorLookTests
    {
        const double Suv = 0.37, Hatch = 0.315;

        [Test]
        public void AWholeTyreIsDrawnAsItIs()
        {
            var look = CarTyres.Look(1, Suv);
            Assert.IsFalse(look.Deflated);
            Assert.AreEqual(0f, look.HubDropM);
            Assert.AreEqual(1f, look.Bulge);
            Assert.AreEqual(1f, look.Squash);
            Assert.AreEqual(0f, look.PatchHeightM);
        }

        [Test]
        public void AFlatSitsLowBulgesAndMeetsTheRoadFlat()
        {
            var kit = new TireDamageTuning();
            double s = kit.Flat.RadiusScale;
            var flat = CarTyres.Look(s, Suv);
            Assert.IsTrue(flat.Deflated);
            // the wheel's centre (with its round rim) 6-9 cm lower: most of the sidewall
            Assert.That(flat.HubDropM, Is.InRange(0.06f, 0.09f), "SUV");
            Assert.That(CarTyres.Look(s, Hatch).HubDropM, Is.InRange(0.06f, 0.09f), "hatch");
            // wider along the axle, a little flatter, but nearly round about the hub: its bottom goes into the road by centimetres
            Assert.That(flat.Bulge, Is.InRange(1.08f, 1.2f));
            Assert.That(flat.Squash, Is.InRange(0.95f, 0.999f));
            Assert.Greater(flat.Squash * Suv - s * Suv, 0.05, "the road cuts the tyre flat (squashed to its radius it only looked smaller)");
            // the rubber squeezed out at the road: wider than the tyre, a few centimetres tall, about as long as the flat
            Assert.Greater(flat.PatchWidth, flat.Bulge);
            Assert.That(flat.PatchHeightM, Is.InRange(0.03f, 0.06f));
            Assert.That(flat.PatchHalfLengthM, Is.InRange(0.12f, 0.3f));
        }

        [Test]
        public void ItGoesDownStepByStepToTheRim()
        {
            var kit = new TireDamageTuning();
            var flat = CarTyres.Look(kit.Flat.RadiusScale, Suv);
            var rim = CarTyres.Look(kit.Rim.RadiusScale, Suv);
            // on the rim: the wheel's centre nearly a sidewall lower (the rim at the road), the tyre wider still
            Assert.Greater(rim.HubDropM, 0.12f);
            Assert.GreaterOrEqual(rim.Bulge, flat.Bulge);
            Assert.Greater(rim.PatchHalfLengthM, flat.PatchHalfLengthM);
            Assert.LessOrEqual(rim.PatchWidth, 1.35f, "never past the body's side");
            // a punctured tyre half way down looks half way down
            var half = TireModel.Profile(kit, new TireState { Condition = TireCondition.Punctured, Damage = 0.3, DeflateSeconds = kit.DeflateSeconds / 2 });
            var punctured = CarTyres.Look(half.RadiusScale, Suv);
            Assert.That(punctured.HubDropM, Is.InRange(flat.HubDropM * 0.4f, flat.HubDropM * 0.6f));
            var last = CarTyres.Look(1, Suv);
            for (double scale = 0.99; scale >= kit.Rim.RadiusScale; scale -= 0.01)
            {
                var look = CarTyres.Look(scale, Suv);
                Assert.GreaterOrEqual(look.HubDropM, last.HubDropM);
                Assert.GreaterOrEqual(look.Bulge, last.Bulge);
                Assert.LessOrEqual(look.Squash, last.Squash);
                Assert.Greater(look.Squash, (float)scale, "never squashed down to its radius (that squashed the rim with it)");
                last = look;
            }
        }

        [Test]
        public void TheMainRotorHasFourBladesFromTheHub()
        {
            Assert.AreEqual(4, HeliRotor.Blades);
            var bearings = new List<float>();
            for (int i = 0; i < HeliRotor.Blades; i++)
            {
                HeliRotor.Blade(i, out Vector3 at, out Quaternion turn, out Vector3 size);
                Vector3 along = turn * Vector3.forward;
                Vector3 root = at - along * (size.z / 2f), tip = at + along * (size.z / 2f);
                // out from the hub, not through it
                Assert.AreEqual(HeliRotor.HubRadius, new Vector2(root.x, root.z).magnitude, 1e-3f, "blade " + i);
                Assert.AreEqual(4.8f, new Vector2(tip.x, tip.z).magnitude, 1e-3f, "9.6 m across, as before");
                Assert.AreEqual(0f, tip.y, 1e-3f, "in the rotor's plane");
                bearings.Add(Mathf.Atan2(tip.x, tip.z) * Mathf.Rad2Deg);
            }
            for (int i = 0; i < bearings.Count; i++)
                Assert.AreEqual(90f, Mathf.Abs(Mathf.DeltaAngle(bearings[i], bearings[(i + 1) % bearings.Count])), 1e-3f, "at right angles");
        }
    }
}
