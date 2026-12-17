using System;
using System.Collections.Generic;
using System.Globalization;
using GameSystems.Missions;
using OpenCity.CityData;
using UnityEngine;

namespace OpenCity.Missions
{
    /// <summary>A point in the JS frame (x east, z south, metres); Unity x is -x.</summary>
    public readonly struct JsPoint
    {
        public readonly double X, Y, Z;
        public JsPoint(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static double Distance(JsPoint a, JsPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
        public WorldPoint ToWorldPoint() => new WorldPoint(X, Y, Z);
    }

    /// <summary>A walkable route between two mission anchors: JS-frame (x, z) points.</summary>
    public sealed class WalkRoute
    {
        public string From, To;
        public double Length;
        public double[][] Points;
    }

    /// <summary>
    /// The mission data the client plays, read from Resources/OpenCityMissions: the U8-core export of OpenCity's missions
    /// (missions.json, opencity.missions-export.v1, read by GameSystems com.gamesystems.missions), where each anchor stands in the
    /// real city (mission-places.json, OpenCity tools/mission-places.mjs: the browser's own missionPlaces on the real world),
    /// the on-foot routes between them for the smoke (mission-routes.json, tools/mission-routes.mjs) and the minimap base raster.
    /// </summary>
    public sealed class MissionContent
    {
        public const string Folder = "OpenCityMissions/";
        /// <summary>
        /// A timed leg with a route (the corner courier's drop) gets at least this: <see cref="LimitSlack"/> s plus the route at
        /// <see cref="LimitPace"/> m/s (a jog that waits at red lights and steps round people), rounded up to 10 s. The export's
        /// 160 s for the courier's 413 m was tighter than the street allows (smoke bots with traffic took 218-250 s); it becomes 340 s.
        /// </summary>
        public const double LimitPace = 1.5, LimitSlack = 60;
        public MissionCatalog Catalog { get; private set; }
        public IReadOnlyDictionary<string, JsPoint> Places => places;
        public IReadOnlyList<WalkRoute> Routes => routes;
        public JsPoint Safehouse { get; private set; }
        public string PlacesSeed { get; private set; }
        public double MinimapMinX, MinimapMinZ, MinimapPpm;
        public byte[] MinimapPng { get; private set; }
        /// <summary>The districts the HUD label names (districts.json).</summary>
        public MissionDistricts Districts { get; private set; } = new MissionDistricts();
        readonly Dictionary<string, JsPoint> places = new Dictionary<string, JsPoint>(StringComparer.Ordinal);
        readonly List<WalkRoute> routes = new List<WalkRoute>();

        public static MissionContent Load()
        {
            string Text(string name) => (Resources.Load<TextAsset>(Folder + name) ?? throw new InvalidOperationException($"Resources/{Folder}{name} is missing")).text;
            var c = Parse(Text("missions"), Text("mission-places"), Text("mission-routes"), Text("minimap-base"));
            c.Districts = MissionDistricts.Parse(Text("districts"));
            c.MinimapPng = (Resources.Load<TextAsset>(Folder + "minimap-base.png") ?? throw new InvalidOperationException("minimap-base.png.bytes is missing")).bytes;
            return c;
        }

        public static MissionContent Parse(string missionsJson, string placesJson, string routesJson, string minimapJson)
        {
            var c = new MissionContent { Catalog = MissionCatalog.Parse(missionsJson) };
            var p = (Dictionary<string, object>)MiniJson.Parse(placesJson);
            if ((string)p["schema"] != "opencity.mission-places.v1") throw new FormatException("mission-places: wrong schema");
            c.PlacesSeed = Convert.ToString(p["seed"], CultureInfo.InvariantCulture);
            foreach (Dictionary<string, object> a in (List<object>)p["anchors"]) c.places[(string)a["name"]] = Point((List<object>)a["position"]);
            c.Safehouse = Point((List<object>)p["safehouse"]);
            foreach (var name in c.Catalog.Anchors.Keys)
                if (!c.places.ContainsKey(name)) throw new FormatException($"mission anchor {name} has no place in the real city");
            var r = (Dictionary<string, object>)MiniJson.Parse(routesJson);
            foreach (Dictionary<string, object> e in (List<object>)r["routes"])
            {
                var pts = new List<double[]>();
                foreach (List<object> q in (List<object>)e["points"]) pts.Add(new[] { Convert.ToDouble(q[0], CultureInfo.InvariantCulture), Convert.ToDouble(q[1], CultureInfo.InvariantCulture) });
                c.routes.Add(new WalkRoute { From = (string)e["from"], To = (string)e["to"], Length = Convert.ToDouble(e["length"], CultureInfo.InvariantCulture), Points = pts.ToArray() });
            }
            c.FitTimeLimits();
            var m = (Dictionary<string, object>)MiniJson.Parse(minimapJson);
            var rect = (List<object>)m["rect"];
            c.MinimapMinX = Convert.ToDouble(rect[0], CultureInfo.InvariantCulture);
            c.MinimapMinZ = Convert.ToDouble(rect[1], CultureInfo.InvariantCulture);
            c.MinimapPpm = Convert.ToDouble(m["ppm"], CultureInfo.InvariantCulture);
            return c;
        }

        /// <summary>Raises each timed objective's limit to what its route needs (<see cref="LimitPace"/>); never lowers one.</summary>
        void FitTimeLimits()
        {
            foreach (var mission in Catalog.Missions)
                for (int i = 1; i < mission.Objectives.Count; i++)
                {
                    var o = mission.Objectives[i];
                    string from = mission.Objectives[i - 1].Anchor;
                    if (!(o.Limit is double given) || given <= 0 || o.Anchor == null || from == null) continue;
                    var route = Route(from, o.Anchor);
                    if (route == null) continue;
                    double fit = Math.Ceiling((LimitSlack + route.Length / LimitPace) / 10) * 10;
                    if (fit > given) o.Limit = fit;
                }
        }

        static JsPoint Point(List<object> v) => new JsPoint(Convert.ToDouble(v[0], CultureInfo.InvariantCulture), Convert.ToDouble(v[1], CultureInfo.InvariantCulture), Convert.ToDouble(v[2], CultureInfo.InvariantCulture));

        public JsPoint Place(string anchor) => places.TryGetValue(anchor, out var p) ? p : throw new KeyNotFoundException($"no place for mission anchor {anchor}");

        public WalkRoute Route(string from, string to) => routes.Find(r => r.From == from && r.To == to);

        /// <summary>The minimap base as a texture (mipmapped, trilinear: the map is drawn at about half size).</summary>
        public Texture2D MinimapTexture()
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, true) { name = "MinimapBase", filterMode = FilterMode.Trilinear, anisoLevel = 4, wrapMode = TextureWrapMode.Clamp };
            if (!tex.LoadImage(MinimapPng, false)) throw new FormatException("minimap-base.png.bytes is not a PNG");
            return tex;
        }
    }
}
