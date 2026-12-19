using System;
using System.Collections.Generic;
using OpenCity.CityData;
using UnityEngine;

namespace OpenCity.Hud
{
    /// <summary>
    /// The pause map's city (BACKLOG 60): Resources/OpenCityMap/city-map.json, written by tools/city-map.mjs from the pinned city export:
    /// the map's rect, land and water, the districts (polygon and display name), the road surfaces with their street class, the alleys
    /// and the shop doors. JS frame (x east, z south), metres.
    /// </summary>
    public sealed class CityMapData
    {
        public const string Resource = "OpenCityMap/city-map";
        public const string Schema = "opencity-unity.city-map.v1";

        public struct Box { public double MinX, MinZ, MaxX, MaxZ; public double CenterX => (MinX + MaxX) / 2; public double CenterZ => (MinZ + MaxZ) / 2; }
        public sealed class District { public string Id, Name; public double[][] Polygon; }
        public struct Road { public string Id, Class; public Box Rect; }
        public struct Shop { public string Id, Name; public double X, Z; }

        public Box Rect;
        public readonly List<double[][]> Land = new List<double[][]>(), Water = new List<double[][]>();
        public readonly List<District> Districts = new List<District>();
        public readonly List<Road> Roads = new List<Road>();
        public readonly List<Box> Alleys = new List<Box>();
        public readonly List<Shop> Shops = new List<Shop>();

        static CityMapData loaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => loaded = null;

        /// <summary>The shipped table (cached); null when the build lacks it.</summary>
        public static CityMapData Load()
        {
            if (loaded != null) return loaded;
            var text = Resources.Load<TextAsset>(Resource);
            if (text == null) { Debug.LogWarning($"[map] no Resources/{Resource}.json (node tools/city-map.mjs)"); return null; }
            return loaded = Parse(text.text);
        }

        public static CityMapData Parse(string json)
        {
            var root = Jn.Obj(MiniJson.Parse(json), "city-map.json");
            if (Jn.Str(root, "schema") != Schema) throw new FormatException("city-map.json: wrong schema");
            var map = new CityMapData { Rect = ToBox(Jn.Arr(root, "rect")) };
            foreach (var p in Jn.Arr(root, "land")) map.Land.Add(Polygon(p));
            foreach (var p in Jn.Arr(root, "water")) map.Water.Add(Polygon(p));
            foreach (var d in Jn.Arr(root, "districts"))
            {
                var o = Jn.Obj(d, "district");
                map.Districts.Add(new District { Id = Jn.Str(o, "id"), Name = Jn.Str(o, "name"), Polygon = Polygon(Jn.Get(o, "polygon")) });
            }
            foreach (var r in Jn.Arr(root, "roads"))
            {
                var o = Jn.Obj(r, "road");
                map.Roads.Add(new Road { Id = Jn.Str(o, "id"), Class = Jn.Str(o, "class"), Rect = ToBox(Jn.Arr(o, "rect")) });
            }
            foreach (var a in Jn.Arr(root, "alleys")) map.Alleys.Add(ToBox(Jn.Arr(a, "alley")));
            foreach (var s in Jn.Arr(root, "shops"))
            {
                var o = Jn.Obj(s, "shop");
                map.Shops.Add(new Shop { Id = Jn.Str(o, "id"), Name = Jn.Str(o, "name"), X = Jn.Num(o, "x"), Z = Jn.Num(o, "z") });
            }
            return map;
        }

        static Box ToBox(List<object> r)
        {
            if (r.Count != 4) throw new FormatException("city-map.json: a rect is [minX, minZ, maxX, maxZ]");
            return new Box { MinX = (double)r[0], MinZ = (double)r[1], MaxX = (double)r[2], MaxZ = (double)r[3] };
        }

        static double[][] Polygon(object o)
        {
            var list = Jn.Arr(o, "polygon");
            var poly = new double[list.Count][];
            for (int i = 0; i < list.Count; i++) { var q = Jn.Arr(list[i], "point"); poly[i] = new[] { (double)q[0], (double)q[1] }; }
            return poly;
        }

        /// <summary>The district polygon a point is in (first match), or null.</summary>
        public District DistrictAt(double x, double z)
        {
            foreach (var d in Districts) if (Inside(d.Polygon, x, z)) return d;
            return null;
        }

        public static bool Inside(double[][] poly, double x, double z)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                double xi = poly[i][0], zi = poly[i][1], xj = poly[j][0], zj = poly[j][1];
                if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi) inside = !inside;
            }
            return inside;
        }
    }

    /// <summary>
    /// Draws <see cref="CityMapData"/> into a north-up texture (+x right, +z down, like the minimap's base): water, land, each district's
    /// blocks in its own tint, the road surfaces by class (the minimap base's colours), the alleys; outside the part of the city the
    /// player can reach (<paramref name="reachable"/>, the imported tiles) the land is dimmed. Mipmapped and trilinear, as the map is
    /// drawn from far out to close in.
    /// </summary>
    public static class CityMapRaster
    {
        public static readonly Color32 Sea = new Color32(0x12, 0x2b, 0x38, 255), Land = new Color32(0x1d, 0x2a, 0x2f, 255);
        public static readonly Color32 Alley = new Color32(0x4b, 0x63, 0x6c, 255);

        public static Color32 Block(string district) => district switch
        {
            "downtown" => new Color32(0x2c, 0x3d, 0x45, 255),
            "midrise" => new Color32(0x2b, 0x3b, 0x3d, 255),
            "corridor" => new Color32(0x34, 0x37, 0x3b, 255),
            "suburb" => new Color32(0x2a, 0x3a, 0x33, 255),
            _ => new Color32(0x2a, 0x38, 0x3e, 255),
        };

        /// <summary>The minimap base's road colours (minimap-base.json roadColours).</summary>
        public static Color32 Road(string cls) => cls switch
        {
            "arterial" => new Color32(0x6f, 0x87, 0x91, 255),
            "downtown" => new Color32(0x5f, 0x78, 0x82, 255),
            "collector" => new Color32(0x56, 0x6f, 0x79, 255),
            _ => new Color32(0x4b, 0x63, 0x6c, 255),
        };

        /// <summary>The pixels (row 0 = the map's min z, the top) of a raster at <paramref name="ppm"/> px per metre.</summary>
        public static Color32[] Pixels(CityMapData map, double ppm, IEnumerable<CityMapData.Box> reachable, out int width, out int height)
        {
            var r = map.Rect;
            width = Math.Max(1, (int)Math.Ceiling((r.MaxX - r.MinX) * ppm));
            height = Math.Max(1, (int)Math.Ceiling((r.MaxZ - r.MinZ) * ppm));
            int w = width, h = height;
            var px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = Sea;
            foreach (var land in map.Land) FillPolygon(px, w, h, map, ppm, land, Land);
            foreach (var d in map.Districts) FillPolygon(px, w, h, map, ppm, d.Polygon, Block(d.Id));
            foreach (var water in map.Water) FillPolygon(px, w, h, map, ppm, water, Sea);
            foreach (var a in map.Alleys) FillBox(px, w, h, map, ppm, a, Alley);
            foreach (var road in map.Roads) if (road.Class != "arterial") FillBox(px, w, h, map, ppm, road.Rect, Road(road.Class));
            foreach (var road in map.Roads) if (road.Class == "arterial") FillBox(px, w, h, map, ppm, road.Rect, Road(road.Class));
            if (reachable != null)
            {
                var inside = new bool[w * h];
                foreach (var box in reachable) Mark(inside, w, h, map, ppm, box);
                for (int i = 0; i < px.Length; i++)
                    if (!inside[i] && !Same(px[i], Sea)) px[i] = new Color32((byte)(px[i].r * 0.55f), (byte)(px[i].g * 0.55f), (byte)(px[i].b * 0.55f), 255);
            }
            return px;
        }

        /// <summary>The raster as a texture (rows flipped so the map's top is the texture's top, as UI Toolkit draws it).</summary>
        public static Texture2D Build(CityMapData map, double ppm, IEnumerable<CityMapData.Box> reachable = null)
        {
            var px = Pixels(map, ppm, reachable, out int w, out int h);
            var flipped = new Color32[px.Length];
            for (int y = 0; y < h; y++) Array.Copy(px, y * w, flipped, (h - 1 - y) * w, w);
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "CityMap", filterMode = FilterMode.Trilinear, anisoLevel = 2, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(flipped);
            tex.Apply(true, true);
            return tex;
        }

        static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b;

        static void Span(CityMapData map, double ppm, CityMapData.Box b, int w, int h, out int x0, out int x1, out int y0, out int y1)
        {
            x0 = Math.Max(0, (int)Math.Round((b.MinX - map.Rect.MinX) * ppm));
            x1 = Math.Min(w, (int)Math.Round((b.MaxX - map.Rect.MinX) * ppm));
            y0 = Math.Max(0, (int)Math.Round((b.MinZ - map.Rect.MinZ) * ppm));
            y1 = Math.Min(h, (int)Math.Round((b.MaxZ - map.Rect.MinZ) * ppm));
        }

        static void FillBox(Color32[] px, int w, int h, CityMapData map, double ppm, CityMapData.Box b, Color32 c)
        {
            Span(map, ppm, b, w, h, out int x0, out int x1, out int y0, out int y1);
            for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) px[y * w + x] = c;
        }

        static void Mark(bool[] m, int w, int h, CityMapData map, double ppm, CityMapData.Box b)
        {
            Span(map, ppm, b, w, h, out int x0, out int x1, out int y0, out int y1);
            for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) m[y * w + x] = true;
        }

        /// <summary>Even-odd scanline fill at pixel centres.</summary>
        static void FillPolygon(Color32[] px, int w, int h, CityMapData map, double ppm, double[][] poly, Color32 c)
        {
            if (poly == null || poly.Length < 3) return;
            var xs = new List<double>();
            for (int y = 0; y < h; y++)
            {
                double z = map.Rect.MinZ + (y + 0.5) / ppm;
                xs.Clear();
                for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                {
                    double zi = poly[i][1], zj = poly[j][1];
                    if ((zi > z) == (zj > z)) continue;
                    xs.Add(poly[i][0] + (z - zi) * (poly[j][0] - poly[i][0]) / (zj - zi));
                }
                xs.Sort();
                for (int k = 0; k + 1 < xs.Count; k += 2)
                {
                    int a = Math.Max(0, (int)Math.Ceiling((xs[k] - map.Rect.MinX) * ppm - 0.5));
                    int b = Math.Min(w - 1, (int)Math.Floor((xs[k + 1] - map.Rect.MinX) * ppm - 0.5));
                    for (int x = a; x <= b; x++) px[y * w + x] = c;
                }
            }
        }
    }
}
