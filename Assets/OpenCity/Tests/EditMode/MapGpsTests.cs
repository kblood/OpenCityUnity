using System;
using System.IO;
using System.Linq;
using GameSystems.Traffic;
using NUnit.Framework;
using OpenCity.Hud;
using OpenCity.Session;
using OpenCity.Traffic;
using UnityEngine;

namespace OpenCity.Tests
{
    /// <summary>
    /// Lane map-gps (BACKLOG 59-61): the shipped city map (tools/city-map.mjs) and its raster, the minimap's GPS line and its places
    /// shown only in its circle, and the session's GPS on the city's lane graph (a waypoint routed, left, rerouted and reached).
    /// </summary>
    public class MapGpsTests
    {
        [Test]
        public void TheCityMapShipsWithRoadsDistrictsAndShops()
        {
            var map = CityMapData.Load();
            Assert.IsNotNull(map, "Resources/OpenCityMap/city-map.json (node tools/city-map.mjs)");
            Assert.Greater(map.Rect.MaxX - map.Rect.MinX, 500);
            Assert.GreaterOrEqual(map.Roads.Count, 20);
            Assert.GreaterOrEqual(map.Districts.Count, 3);
            Assert.GreaterOrEqual(map.Shops.Count, 5);
            Assert.IsTrue(map.Districts.All(d => !string.IsNullOrEmpty(d.Name) && d.Polygon.Length >= 3));
            // the downtown start (JS 300, 270) is in a district
            Assert.IsNotNull(map.DistrictAt(300, 270));
        }

        [Test]
        public void TheRasterDrawsRoadsOverBlocksAndDimsWhatIsOutOfReach()
        {
            var map = CityMapData.Load();
            const double ppm = 0.5;
            var px = CityMapRaster.Pixels(map, ppm, null, out int w, out int h);
            Assert.AreEqual(w * h, px.Length);
            Color32 At(Color32[] p, double x, double z) => p[(int)((z - map.Rect.MinZ) * ppm) * w + (int)((x - map.Rect.MinX) * ppm)];
            var road = map.Roads.OrderByDescending(r => (r.Rect.MaxX - r.Rect.MinX) * (r.Rect.MaxZ - r.Rect.MinZ)).First();
            var onRoad = At(px, road.Rect.CenterX, road.Rect.CenterZ);
            Assert.AreEqual(CityMapRaster.Road(road.Class), onRoad, $"road {road.Id} ({road.Class}) at its centre");
            Assert.AreNotEqual(CityMapRaster.Sea, onRoad);

            // only the road's own box reachable: the road keeps its colour, a district block elsewhere is dimmed
            var keep = new CityMapData.Box { MinX = road.Rect.CenterX - 4, MaxX = road.Rect.CenterX + 4, MinZ = road.Rect.CenterZ - 4, MaxZ = road.Rect.CenterZ + 4 };
            var dim = CityMapRaster.Pixels(map, ppm, new[] { keep }, out _, out _);
            Assert.AreEqual(onRoad, At(dim, road.Rect.CenterX, road.Rect.CenterZ));
            int dimmed = 0, total = 0;
            for (int i = 0; i < px.Length; i += 97)
            {
                if (px[i].Equals(CityMapRaster.Sea)) continue;
                total++;
                if (dim[i].r < px[i].r || dim[i].g < px[i].g) dimmed++;
            }
            Assert.Greater(total, 100);
            Assert.Greater(dimmed, total * 0.9, "the land out of reach is dimmed");
        }

        [Test]
        public void TheMinimapDrawsTheRouteAndPlacesOnlyInsideItsCircle()
        {
            var mini = new Minimap();
            var m = new HudModel { MapX = 300, MapZ = 270, Heading = 0, MapSpeed = 0 };
            for (int i = 0; i <= 40; i++) m.Route.Add(new MapPoint(300, 270 + i * 10)); // 400 m south
            m.Blips.Add(new MapBlip { X = 310, Z = 280, Kind = BlipKind.Shop, Local = true });
            m.Blips.Add(new MapBlip { X = 900, Z = 900, Kind = BlipKind.Hospital, Local = true });
            m.Blips.Add(new MapBlip { X = 900, Z = 900, Kind = BlipKind.MissionStart });
            m.Blips.Add(new MapBlip { X = 300, Z = 670, Kind = BlipKind.Waypoint });
            mini.Apply(m);
            Assert.GreaterOrEqual(mini.RouteDrawn.Count, 2, "the GPS line is drawn");
            Assert.Less(mini.RouteDrawn.Count, m.Route.Count, "the line is cut where it leaves the map");
            Assert.AreEqual(MapStyle.WaypointRoute, mini.RouteColour);
            Assert.AreEqual(3, mini.ShownBlips, "the far hospital is left out; the mission ring and the waypoint stay on the rim");

            m.RouteToObjective = true;
            m.Route.Clear();
            mini.Apply(m);
            Assert.AreEqual(0, mini.RouteDrawn.Count);
            Assert.AreEqual(MapStyle.ObjectiveRoute, mini.RouteColour);
        }

        [Test]
        public void TheSessionGpsRoutesLeavesReroutesAndArrives()
        {
            string path = Path.Combine(Application.dataPath, "OpenCity/Imported/CityExport~/graph.json");
            if (!File.Exists(path)) Assert.Ignore("no city export (node tools/fetch-opencity.mjs)");
            var roads = new TrafficGraph(CityLaneGraph.Parse(File.ReadAllText(path)));
            var gps = new SessionGps(roads);
            // the play session's start street, a waypoint some blocks away
            var lane = roads.Lanes.OrderBy(e => Math.Abs(TrafficGraph.ProjectArc(e, 307, 280).Distance)).First();
            var start = TrafficGraph.SampleArc(lane, Math.Min(10, lane.Length / 2));
            var far = roads.Lanes.Where(e => e.Length > 40).OrderBy(e => Math.Abs(Dist(TrafficGraph.SampleArc(e, e.Length / 2), start) - 400)).First();
            var goal = TrafficGraph.SampleArc(far, far.Length / 2);
            gps.SetWaypoint(goal.X, goal.Z);
            float now = 0f;
            gps.Tick(start.X, start.Z, start.Yaw, null, now);
            Assert.IsTrue(gps.HasRoute, "no route from the start street to " + far.Id);
            Assert.AreEqual(1, gps.Plans);
            Assert.IsFalse(gps.ToObjective);
            Assert.That(gps.Describe(), Does.StartWith("Waypoint · "));
            var model = new HudModel();
            gps.Fill(model);
            Assert.Greater(model.Route.Count, 1);
            Assert.IsTrue(model.Waypoint);
            Assert.AreEqual(1, model.Blips.Count(b => b.Kind == BlipKind.Waypoint));

            // along the line: no new plan; 60 m off it: one reroute (not twice in the same second)
            var path0 = gps.Tracker.Path;
            int k = 0;
            while (k < path0.Points.Count - 1 && path0.Along[k] < 100) k++;
            var mid = path0.Points[k];
            gps.Tick(mid.X, mid.Z, null, null, now += 0.5f);
            Assert.AreEqual(1, gps.Plans);
            gps.Tick(mid.X + 60, mid.Z + 60, null, null, now += 1.5f);
            Assert.AreEqual(1, gps.Reroutes);
            Assert.IsTrue(gps.HasRoute);
            gps.Tick(mid.X + 61, mid.Z + 61, null, null, now += 0.2f);
            Assert.AreEqual(1, gps.Reroutes);

            // at the waypoint: arrived, the waypoint cleared, no line
            bool reached = false;
            gps.WaypointReached += () => reached = true;
            var end = gps.Tracker.Path.Points[gps.Tracker.Path.Points.Count - 1];
            gps.Tick(end.X, end.Z, null, null, now += 1f);
            Assert.IsTrue(reached);
            Assert.IsFalse(gps.HasWaypoint);
            Assert.IsFalse(gps.HasRoute);

            // no waypoint: the mission's objective, in its colour
            gps.Tick(start.X, start.Z, null, (goal.X, goal.Z), now += 1f);
            Assert.IsTrue(gps.HasRoute);
            Assert.IsTrue(gps.ToObjective);
            model = new HudModel();
            gps.Fill(model);
            Assert.IsTrue(model.RouteToObjective);
            Assert.IsFalse(model.Waypoint);
            // and none: no line
            gps.Tick(start.X, start.Z, null, null, now += 1f);
            Assert.IsFalse(gps.HasRoute);
        }

        static double Dist(TrafficPose a, TrafficPose b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
    }
}
