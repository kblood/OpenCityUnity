using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameSystems.Signage;
using NUnit.Framework;
using OpenCity.Session;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane world-signs: the lettered boards from the data (Resources/OpenCitySigns/signs.json, tools/signs.mjs) are the export's
    /// police station bands and entrance boards (not the fascias, which the city letters itself); the lettering goes on the street face (away from the building, toward
    /// its door), fits the board and is drawn by the baked font.
    /// </summary>
    public class WorldSignsTests
    {
        static List<SignEntry> Signs() => WorldSigns.Data();

        [Test]
        public void EveryStationIsInTheDataAndNoFascia()
        {
            var signs = Signs();
            var texts = signs.Select(s => s.Text).ToList();
            foreach (var name in new[] { "Wren Police Station", "Midrise Police Station", "Suburb Police Station" })
                Assert.That(texts, Does.Contain(name), name);
            // the storefront fascias carry the city's own lettering (LookKit, the browser's sign atlas): not lettered again
            Assert.That(signs.Count(s => s.Kind == "fascia"), Is.EqualTo(0));
            Assert.That(signs.Select(s => s.Kind).Distinct().OrderBy(k => k), Is.EqualTo(new[] { "station-band", "station-entrance" }));
            Assert.That(signs.Count(s => s.Kind == "station-band"), Is.EqualTo(signs.Count(s => s.Kind == "station-entrance")));
            Assert.That(signs.Where(s => s.Kind == "station-entrance").Select(s => s.Text).Distinct(), Is.EqualTo(new[] { "POLICE" }));
            Assert.That(signs.Select(s => s.Id).Distinct().Count(), Is.EqualTo(signs.Count));
        }

        [Test]
        public void TheDataMatchesThePinnedExport()
        {
            string lockPath = Path.Combine(Application.dataPath, "OpenCity/Imported/CityExport~/city.lock.json");
            if (!File.Exists(lockPath)) Assert.Ignore("no city export (node tools/fetch-opencity.mjs)");
            var json = Resources.Load<TextAsset>(WorldSigns.Folder + "signs").text;
            var root = (Dictionary<string, object>)SignJson.Parse(json);
            var exportLock = (Dictionary<string, object>)SignJson.Parse(File.ReadAllText(lockPath));
            Assert.That(root["exportSha256"], Is.EqualTo(exportLock["exportSha256"]), "signs.json is from the pinned export (node tools/signs.mjs)");
        }

        [Test]
        public void LetteringFacesTheStreetAwayFromTheBuilding()
        {
            foreach (var s in Signs())
            {
                var f = s.Face();
                double outX = f.X - s.Board.X, outZ = f.Z - s.Board.Z;
                double toInside = (s.InsideX - s.Board.X) * outX + (s.InsideZ - s.Board.Z) * outZ;
                Assert.That(toInside, Is.LessThan(0), $"{s.Id}: the lettered face is away from the building");
                Assert.That(Math.Abs(f.NormalX * f.RightX + f.NormalZ * f.RightZ), Is.LessThan(1e-9), $"{s.Id}: right lies along the face");
                Assert.That(f.Width, Is.EqualTo(s.Board.Width).Within(1e-9));
            }
            // the downtown station faces -z (north), across the street from the service row
            Assert.That(Signs().First(s => s.Text == "Wren Police Station").Face().NormalZ, Is.EqualTo(-1).Within(1e-3));
        }

        [Test]
        public void TheFontHasEveryCharacterAndTheNamesFit()
        {
            var font = WorldSigns.Font;
            Assert.That(font, Is.Not.Null, "Resources/OpenCitySigns: SignFont, SignAtlas and the two inks");
            Assert.That(font.CapHeight, Is.InRange(0.6, 0.8));
            foreach (var s in Signs())
            {
                foreach (char c in s.Text.ToUpperInvariant() + s.Text)
                    Assert.That(font.Glyphs.ContainsKey(c), Is.True, $"{s.Id}: '{c}' is in the atlas");
                var f = s.Face();
                var text = SignLayout.Fit(font, s.Text, f.Width, f.Height, new SignStyle { Upper = s.Kind != "fascia" });
                Assert.That(text.Width, Is.LessThan(f.Width), s.Id);
                Assert.That(text.Height, Is.LessThan(f.Height), s.Id);
                Assert.That(text.Cap, Is.GreaterThan(0.3), $"{s.Id}: readable from the street ({text.Cap:0.00} m capitals)");
            }
        }

        [Test]
        public void NamesAreFictional()
        {
            // no real brands or forces on the boards (a short guard list; the names come from the browser's fictional city)
            var real = new[] { "LAPD", "NYPD", "SHERIFF", "WALMART", "7-ELEVEN", "SHELL", "MCDONALD", "BURGER KING", "TOYOTA", "FORD" };
            foreach (var s in Signs())
                foreach (var r in real)
                    Assert.That(s.Text.ToUpperInvariant(), Does.Not.Contain(r), s.Id);
        }
    }
}
