using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenCity.Hud;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane polish-3: the wanted area shows only while the player is wanted, in the colours the pause map's legend shows (red in
    /// pursuit, grey and blue searching); a reported crime blinks for a few seconds (BACKLOG 59); world prompts hide under a page.
    /// </summary>
    public class MapPolishTests
    {
        static HudModel Area(int stars, bool pursuit) => new HudModel
        {
            MapX = 300, MapZ = 270, WantedStars = stars, WantedArea = true, WantedAreaPursuit = pursuit,
            WantedAreaX = 320, WantedAreaZ = 260, WantedAreaRadius = 60,
        };

        [Test]
        public void TheWantedAreaShowsOnlyWhileWanted()
        {
            Assert.IsFalse(MapStyle.AreaShown(Area(0, false)), "no circle at 0 stars");
            Assert.IsTrue(MapStyle.AreaShown(Area(1, false)));
            Assert.IsTrue(MapStyle.AreaShown(Area(3, true)));
            var none = Area(2, true);
            none.WantedAreaRadius = 0;
            Assert.IsFalse(MapStyle.AreaShown(none));

            var mini = new Minimap();
            mini.Apply(Area(0, false));
            Assert.AreEqual(0f, mini.AreaRadiusPx, "the minimap draws no circle at 0 stars either");
            mini.Apply(Area(2, true));
            Assert.Greater(mini.AreaRadiusPx, 0f);
            Assert.AreEqual(MapStyle.WantedArea, mini.AreaColour, "red in pursuit, as the legend");
        }

        [Test]
        public void TheAreaColoursAreTheLegends()
        {
            foreach (float t in new[] { 0f, 0.2f, 0.4f, 3.7f })
                Assert.AreEqual(MapStyle.WantedArea, MapStyle.AreaColour(true, t));
            Assert.AreEqual(MapStyle.SearchGrey, MapStyle.AreaColour(false, 0f));
            Assert.AreEqual(MapStyle.SearchBlue, MapStyle.AreaColour(false, 0.75f / MapStyle.SearchFlashHz));
            Assert.AreEqual(MapStyle.SearchFlashHz, Minimap.AreaFlashHz);

            // the pause map's legend names both looks of the area and the crime blip
            var view = new PauseMapView();
            var rows = view.Query<Label>().ToList().Select(l => l.text).ToList();
            CollectionAssert.Contains(rows, PauseMapView.WantedAreaName);
            CollectionAssert.Contains(rows, PauseMapView.SearchAreaName);
            CollectionAssert.Contains(rows, MapStyle.Name(BlipKind.Crime));
            Assert.AreEqual("Crime reported", MapStyle.Name(BlipKind.Crime));
            Assert.IsTrue(MapStyle.Diamond(BlipKind.Crime));
            Assert.IsFalse(MapStyle.Round(BlipKind.Crime));
        }

        [Test]
        public void AReportedCrimeBlinksThenGoes()
        {
            var crimes = new CrimeBlips();
            var into = new List<MapBlip>();
            crimes.Add(410, 220, 10f);
            // lit for the first 60 % of each half second
            crimes.Fill(into, 10f, 100.1f);
            Assert.AreEqual(1, into.Count);
            Assert.AreEqual(BlipKind.Crime, into[0].Kind);
            Assert.AreEqual(410, into[0].X);
            Assert.AreEqual(220, into[0].Z);
            into.Clear();
            crimes.Fill(into, 10.2f, 100.4f);
            Assert.AreEqual(0, into.Count, "dark between blinks");
            Assert.AreEqual(1, crimes.Count, "still there");
            crimes.Fill(into, 10f + CrimeBlips.Seconds - 0.05f, 200f);
            Assert.AreEqual(1, into.Count, "blinks to the end");
            into.Clear();
            crimes.Fill(into, 10f + CrimeBlips.Seconds, 200f);
            Assert.AreEqual(0, into.Count);
            Assert.AreEqual(0, crimes.Count, "gone after its seconds");

            Assert.IsTrue(CrimeBlips.Lit(0f, 0f));
            Assert.IsFalse(CrimeBlips.Lit(-0.1f, 0f));
            Assert.IsFalse(CrimeBlips.Lit(CrimeBlips.Seconds, 0f));
        }

        [Test]
        public void CrimeBlipsKeepASmallList()
        {
            var crimes = new CrimeBlips();
            // a burst at one place is one blip, started again
            crimes.Add(0, 0, 1f);
            crimes.Add(5, 5, 2f);
            Assert.AreEqual(1, crimes.Count);
            crimes.Expire(1f + CrimeBlips.Seconds + 0.5f);
            Assert.AreEqual(1, crimes.Count, "the second report started it again");
            crimes.Clear();
            for (int i = 0; i < CrimeBlips.Capacity + 2; i++) crimes.Add(i * 100, 0, i);
            Assert.AreEqual(CrimeBlips.Capacity, crimes.Count);
            var into = new List<MapBlip>();
            crimes.Fill(into, CrimeBlips.Capacity + 1, 0f);
            Assert.AreEqual(CrimeBlips.Capacity, into.Count);
            Assert.IsFalse(into.Any(b => b.X < 200), "the oldest gave way");
        }

        [Test]
        public void WorldPromptsHideUnderAPage()
        {
            var m = new HudModel { VehiclePrompt = "F  Enter" };
            Assert.AreEqual("F  Enter", m.ShownPrompt);
            m.PageOpen = true;
            Assert.AreEqual("", m.ShownPrompt);
            m.PageOpen = false;
            m.VehiclePrompt = null;
            Assert.AreEqual("", m.ShownPrompt);
        }
    }
}
