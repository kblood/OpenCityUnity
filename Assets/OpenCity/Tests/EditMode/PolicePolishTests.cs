using System.Linq;
using GameSystems.Crowd;
using NUnit.Framework;
using OpenCity.Session;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>2026-12-18 playtest polish (lane police-polish-2): the scanner's line after a break-free, the officers' uniform, the
    /// sight marks kept off the HUD's top-right column.</summary>
    public class PolicePolishTests
    {
        [Test]
        public void BreakingFreeIsASuspectFleeingNotShotsFired()
        {
            for (int stars = 1; stars <= 5; stars++)
            {
                string line = PoliceHost.ScannerLine(stars, "resistingArrest");
                StringAssert.StartsWith("Dispatch:", line);
                StringAssert.Contains("fleeing", line);
                StringAssert.DoesNotContain("shot", line.ToLowerInvariant(), $"{stars} star(s)");
                StringAssert.DoesNotContain("shots fired", PoliceHost.ScannerLine(stars, null).ToLowerInvariant(), "no crime known: no shots claimed");
            }
            StringAssert.Contains("shots fired", PoliceHost.ScannerLine(3, "gunshot"));
        }

        [Test]
        public void OfficersWearAShirtOrAShortJacketNeverALongCoat()
        {
            for (int n = 1; n <= 40; n++)
            {
                int cast = OfficerUniform.CastFor(n);
                CollectionAssert.Contains(OfficerUniform.Casts, cast);
                var outfit = Looks.PedestrianCast[cast].Outfit;
                foreach (var no in new[] { "trenchcoat", "dress", "hoodie", "shorts", "skirt" }) CollectionAssert.DoesNotContain(outfit, no, $"officer {n}, cast {cast}");
                Assert.IsTrue(outfit.Contains("jeans"), "trousers");
            }
            Assert.AreEqual(OfficerUniform.Casts.Length, Enumerable.Range(1, 40).Select(OfficerUniform.CastFor).Distinct().Count(), "every uniform cast in use");
        }

        [Test]
        public void TheUniformIsPoliceBlue()
        {
            foreach (int cast in OfficerUniform.Casts)
            {
                var look = Looks.LookFor("officer-1", 0, Looks.PedestrianCast[cast], 1234, "police");
                OfficerUniform.Dress(look);
                foreach (var g in look.Outfit)
                {
                    string want = g == "jacket" ? OfficerUniform.Jacket : g == "jeans" ? OfficerUniform.Trousers : g == "shoes" || g == "boots" ? OfficerUniform.Shoes : OfficerUniform.Shirt;
                    Assert.AreEqual(want, look.Colors[g].primary, $"cast {cast}: {g}");
                }
                Assert.IsNotNull(look.Hat, "a police look has its cap");
            }
            // the patch texture: pale lettering and a silver shield on navy
            var tex = OfficerUniform.Lettering();
            Assert.AreEqual(128, tex.width);
            var px = tex.GetPixels32();
            Assert.Greater(px.Count(p => p.r > 200 && p.g > 200 && p.b < 200), 150, "the POLICE lettering");
            Assert.Greater(px.Count(p => p.r > 190 && p.g > 190 && p.b > 200), 100, "the shield");
        }

        [Test]
        public void SightMarksKeepOutOfTheTopRightColumn()
        {
            var panel = new Rect(1500f, 20f, 400f, 260f);
            float size = 30f, half = size * 0.5f + PoliceSearchHud.PanelMargin;
            // outside: where it is
            Assert.AreEqual(new Vector2(900f, 500f), PoliceSearchHud.KeepOut(new Vector2(900f, 500f), size, panel));
            Assert.AreEqual(new Vector2(1700f, 150f), PoliceSearchHud.KeepOut(new Vector2(1700f, 150f), size, Rect.zero), "no panel");
            // under the cash, near the column's left edge: out to its left
            Vector2 left = PoliceSearchHud.KeepOut(new Vector2(1520f, 120f), size, panel);
            Assert.AreEqual(panel.xMin - half, left.x, 1e-3f);
            Assert.AreEqual(120f, left.y, 1e-3f);
            // near its bottom: below it
            Vector2 below = PoliceSearchHud.KeepOut(new Vector2(1750f, 270f), size, panel);
            Assert.AreEqual(panel.yMax + half, below.y, 1e-3f);
            // and wherever it goes, the eye no longer touches the column
            for (float x = 1480f; x < 1920f; x += 37f)
                for (float y = 0f; y < 300f; y += 23f)
                {
                    Vector2 at = PoliceSearchHud.KeepOut(new Vector2(x, y), size, panel);
                    var eye = new Rect(at.x - size * 0.5f, at.y - size * 0.5f, size, size);
                    Assert.IsFalse(eye.Overlaps(panel), $"({x}, {y}) -> {at}");
                }
        }
    }
}
