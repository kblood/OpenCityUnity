using System;
using System.Collections.Generic;
using OpenCity.CityData;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Where a busted player is let go: on the pavement in front of the police station, facing the street. Read at runtime from
    /// Resources/OpenCityPolice/stations.json (tools/police-stations.mjs writes it from the city export): the export's
    /// "police-station" anchor and the station blocks. The anchor is the economy's spot in the Wren Service Row (the browser's
    /// locations.station), 3 m inside a shop front across the street from the real station; so the respawn is the entrance of the
    /// station building on the block nearest the anchor, laid out as the browser's stationBoxes (src/game/city/real-world.js) lays
    /// it out: a 52 x 24 m body set 4 m back from the block's street face, its door in the middle of the front, the front on the north
    /// or south face by the block's side of the city. The spot is <see cref="Out"/> m out from the door, the heading away from the
    /// building. Without the file (or a station within <see cref="MaxFromAnchor"/> m) it is the anchor itself.
    /// </summary>
    public readonly struct PoliceStation
    {
        public const string Resource = "OpenCityPolice/stations";
        /// <summary>The station body's width and depth, and its setback from the block face (stationBoxes).</summary>
        public const double BodyWidth = 52, BodyDepth = 24, Setback = 4, DoorOut = 4.6;
        /// <summary>From the door spot this much further out (m): the middle of the pavement.</summary>
        public const double Out = 1.0;
        public const double MaxFromAnchor = 120;

        /// <summary>The respawn spot (JS frame) and its heading (JS yaw, radians), the block it belongs to ("" for the anchor).</summary>
        public readonly double X, Y, Z, Yaw;
        public readonly string Block;
        /// <summary>The station body's rectangle (JS frame), empty for the anchor.</summary>
        public readonly Rect2 Body;

        public PoliceStation(double x, double y, double z, double yaw, string block, Rect2 body) { X = x; Y = y; Z = z; Yaw = yaw; Block = block; Body = body; }

        public Vector3 Js => new Vector3((float)X, (float)Y, (float)Z);

        static PoliceStation? loaded;

        /// <summary>The station of the shipped resource (cached); the old hard-coded anchor when the resource is missing.</summary>
        public static PoliceStation Current
        {
            get
            {
                if (loaded.HasValue) return loaded.Value;
                var text = Resources.Load<TextAsset>(Resource);
                PoliceStation s;
                if (text == null)
                {
                    Debug.LogWarning($"[police] no Resources/{Resource}.json (node tools/police-stations.mjs): the respawn is the export's anchor");
                    s = new PoliceStation(234.719, 0.16, 119.391, 0, "", default);
                }
                else s = Parse(text.text);
                loaded = s;
                return s;
            }
        }

        /// <summary>The respawn from stations.json's text.</summary>
        public static PoliceStation Parse(string json)
        {
            var root = Jn.Obj(MiniJson.Parse(json), "stations.json");
            if (Jn.Str(root, "schema") != "opencity-unity.police-stations.v1") throw new FormatException("stations.json: wrong schema");
            var anchor = Jn.Obj(root, "anchor");
            var p = Jn.Nums(Jn.Get(anchor, "position"), "anchor.position");
            double yaw = Jn.Num(anchor, "yaw", 0);
            var faces = new List<(string id, Rect2 face)>();
            foreach (var o in Jn.Arr(root, "stations"))
            {
                var st = Jn.Obj(o, "station");
                faces.Add((Jn.Str(st, "block"), Rect2.FromArray(Jn.Get(st, "face"), "station.face")));
            }
            return From(p[0], p[1], p[2], yaw, faces);
        }

        /// <summary>The respawn for an anchor and the station blocks' faces: the entrance of the nearest station, or the anchor.</summary>
        public static PoliceStation From(double ax, double ay, double az, double ayaw, IEnumerable<(string id, Rect2 face)> faces)
        {
            string best = null;
            Rect2 face = default;
            double nearest = MaxFromAnchor;
            foreach (var (id, f) in faces)
            {
                double dx = Math.Max(0, Math.Max(f.MinX - ax, ax - f.MaxX)), dz = Math.Max(0, Math.Max(f.MinZ - az, az - f.MaxZ));
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (d < nearest) { nearest = d; best = id; face = f; }
            }
            if (best == null) return new PoliceStation(ax, ay, az, ayaw, "", default);
            // stationBoxes: the front on the north face (-z, "N" in the browser's naming) for blocks with their centre at z > 0, else south
            char side = face.CentreZ > 0 ? 'N' : 'S';
            bool vertical = side == 'W' || side == 'E';
            double sign = side == 'S' || side == 'E' ? 1 : -1;
            double along = vertical ? face.Depth : face.Width, deep = vertical ? face.Width : face.Depth;
            double w = Math.Min(BodyWidth, along - 12), d2 = Math.Min(BodyDepth, deep - 40);
            double frontLine = vertical ? (sign > 0 ? face.MaxX : face.MinX) : (sign > 0 ? face.MaxZ : face.MinZ);
            double centreAlong = vertical ? face.CentreZ : face.CentreX;
            double bodyCentre = frontLine - sign * (Setback + d2 / 2);
            double v = d2 / 2 + DoorOut + Out;
            double at = bodyCentre + sign * v;
            double x = vertical ? at : centreAlong, z = vertical ? centreAlong : at;
            // facing out of the front: +sign along the axis (JS yaw: forward = (sin yaw, cos yaw))
            double yaw = vertical ? (sign > 0 ? Math.PI / 2 : -Math.PI / 2) : (sign > 0 ? 0 : Math.PI);
            var body = vertical
                ? new Rect2(bodyCentre - d2 / 2, centreAlong - w / 2, bodyCentre + d2 / 2, centreAlong + w / 2)
                : new Rect2(centreAlong - w / 2, bodyCentre - d2 / 2, centreAlong + w / 2, bodyCentre + d2 / 2);
            return new PoliceStation(x, ay, z, yaw, best, body);
        }

        public override string ToString() => FormattableString.Invariant($"{(string.IsNullOrEmpty(Block) ? "anchor" : Block)} JS ({X:0.0}, {Z:0.0}) yaw {Yaw:0.00}");
    }
}
