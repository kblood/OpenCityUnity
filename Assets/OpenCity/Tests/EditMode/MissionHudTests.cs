using System.Linq;
using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.Missions;
using UnityEngine;
using UnityEngine.UIElements;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane mission-objectives, the HUD: a follow objective rings its target in yellow on the minimap and the pause map (stay inside),
    /// an escape objective rings the rival in red (get outside); the minimap zooms out so a far ring fits, the legend names both rings
    /// and both blips, and the world pointer over the person or car shows, colours and hides.
    /// </summary>
    public class MissionHudTests
    {
        static HudModel Ring(double x, double z, double radius, bool enemy) => new HudModel
        {
            MapX = 300, MapZ = 270, MissionRing = true, MissionRingX = x, MissionRingZ = z, MissionRingRadius = radius, MissionRingEnemy = enemy,
        };

        [Test]
        public void TheMinimapDrawsTheMissionRingInItsColour()
        {
            var mini = new Minimap();
            mini.Apply(Ring(320, 260, 25, false));
            Assert.IsTrue(mini.RingShown);
            Assert.Greater(mini.RingRadiusPx, 0f);
            Assert.AreEqual(25 * (Minimap.Diameter / 2.0 - Minimap.RimWidth) / mini.ShownRadius, mini.RingRadiusPx, 1e-3, "the ring's radius at the map's scale");
            Assert.AreEqual(MapStyle.Colour(BlipKind.MissionTarget), mini.RingColour, "a target's ring is the target's yellow");

            mini.Apply(Ring(320, 260, 25, true));
            Assert.AreEqual(MapStyle.Colour(BlipKind.MissionEnemy), mini.RingColour, "the rival's reach is the enemy's red");
            Assert.AreNotEqual(MapStyle.RingColour(false), MapStyle.RingColour(true));
            Assert.AreEqual(MapStyle.Colour(BlipKind.MissionTarget), MapStyle.RingColour(false));
            Assert.AreEqual(MapStyle.Colour(BlipKind.MissionEnemy), MapStyle.RingColour(true));

            var off = Ring(320, 260, 25, true);
            off.MissionRing = false;
            mini.Apply(off);
            Assert.IsFalse(mini.RingShown, "the ring goes with the objective");
            Assert.AreEqual(0f, mini.RingRadiusPx);
        }

        [Test]
        public void NoRingWithoutOneOrWithoutARadius()
        {
            var unset = Ring(320, 260, 30, false);
            unset.MissionRing = false;
            var flat = Ring(320, 260, 0, false);
            Assert.IsFalse(MapStyle.RingShown(null));
            Assert.IsFalse(MapStyle.RingShown(unset));
            Assert.IsFalse(MapStyle.RingShown(flat));
            Assert.IsTrue(MapStyle.RingShown(Ring(320, 260, 30, false)));
            foreach (var m in new[] { unset, flat })
            {
                var mini = new Minimap();
                mini.Apply(m);
                Assert.IsFalse(mini.RingShown);
                Assert.AreEqual(0f, mini.RingRadiusPx);
                Assert.AreEqual(Minimap.RadiusFor(0), mini.ShownRadius, 1e-6, "no ring: the map keeps its own zoom");
            }
        }

        [Test]
        public void TheMinimapZoomsOutSoAFarRingFits()
        {
            // a 30 m ring 150 m south of the player: the map shows 150 + 30 * 0.35 m round him, far more than its 52 m
            var mini = new Minimap();
            mini.Apply(Ring(300, 420, 30, false));
            Assert.AreEqual(160.5, mini.ShownRadius, 1e-6);
            Assert.AreEqual(30 * (Minimap.Diameter / 2.0 - Minimap.RimWidth) / 160.5, mini.RingRadiusPx, 1e-3, "the ring drawn at the wider scale");

            Assert.AreEqual(160.5, Minimap.ViewRadius(0, 0, 0, 30, 150), 1e-9);
            Assert.AreEqual(Minimap.MaxWantedRadius, Minimap.ViewRadius(0, 0, 0, 50, 1000), 1e-9, "capped like the wanted area");
            Assert.AreEqual(160.5, Minimap.ViewRadius(0, 60, 20, 30, 150), 1e-9, "the larger of the two fits: the ring's");
            Assert.AreEqual(185.0, Minimap.ViewRadius(0, 100, 150, 30, 20), 1e-9, "the larger of the two fits: the wanted area's");
            Assert.AreEqual(Minimap.ViewRadius(0, 60, 20), Minimap.ViewRadius(0, 60, 20, 0, 0), 1e-9, "the wanted area alone is unchanged");
            Assert.AreEqual(Minimap.RadiusFor(20), Minimap.ViewRadius(20, 0, 0, 10, 5), 1e-9, "a small near ring keeps the speed's zoom");
        }

        [Test]
        public void TheLegendNamesTheMissionBlipsAndRings()
        {
            var view = new PauseMapView();
            var rows = view.Query<Label>().ToList().Select(l => l.text).ToList();
            CollectionAssert.Contains(rows, MapStyle.Name(BlipKind.MissionTarget));
            CollectionAssert.Contains(rows, MapStyle.Name(BlipKind.MissionEnemy));
            CollectionAssert.Contains(rows, MapStyle.FollowRingName);
            CollectionAssert.Contains(rows, MapStyle.EscapeRingName);
            // the wanted area's rows are still there
            CollectionAssert.Contains(rows, PauseMapView.WantedAreaName);
            CollectionAssert.Contains(rows, PauseMapView.SearchAreaName);
            Assert.IsTrue(MapStyle.Round(BlipKind.MissionTarget), "a target is a person or a car: a round blip");
            Assert.IsTrue(MapStyle.Round(BlipKind.MissionEnemy));
            Assert.IsFalse(MapStyle.Round(BlipKind.MissionObjective));
        }

        [Test]
        public void ThePointerOverTheTargetShowsColoursAndHides()
        {
            var go = new GameObject("MissionHudTests markers");
            try
            {
                var markers = go.AddComponent<MissionMarkers>();
                markers.Build(new JsPoint[0]);
                Assert.IsFalse(markers.TargetShown, "no pointer until there is a target");

                markers.ApplyTarget(new JsPoint(10, 0, 5), false, MissionMarkers.PersonHeight);
                Assert.IsTrue(markers.TargetShown);
                Assert.IsFalse(markers.TargetEnemy);
                var at = markers.TargetAt;
                Assert.AreEqual(-10f, at.x, 1e-4, "Unity x is -x");
                Assert.AreEqual(5f, at.z, 1e-4);
                Assert.AreEqual(MissionMarkers.PersonHeight, at.y, MissionMarkers.BobMetres + 1e-4, "over the head, bobbing");
                Assert.GreaterOrEqual(markers.TargetScale, 1f);

                markers.ApplyTarget(new JsPoint(10, 0, 5), true, MissionMarkers.CarHeight);
                Assert.IsTrue(markers.TargetEnemy);
                Assert.AreEqual(MissionMarkers.CarHeight, markers.TargetAt.y, MissionMarkers.BobMetres + 1e-4);

                markers.ApplyTarget(null, true, MissionMarkers.CarHeight);
                Assert.IsFalse(markers.TargetShown);
                markers.Apply(false, null); // the rings' own call is unchanged
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }
    }
}
