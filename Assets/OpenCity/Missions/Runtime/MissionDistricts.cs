using System;
using System.Collections.Generic;
using System.Globalization;
using OpenCity.CityData;

namespace OpenCity.Missions
{
    /// <summary>
    /// The district a JS-frame point is in, for the HUD label: the browser's realDistrictAt (OpenCity src/game/city/districts.js),
    /// the district whose bounding box is nearest (0 inside it), the first of equals winning, "downtown" when there are none.
    /// The table is districts.json (tools/mission-districts.mjs: the export's layout districts plus the browser's display names).
    /// </summary>
    public sealed class MissionDistricts
    {
        public readonly struct Entry
        {
            public readonly string Id, Name;
            public readonly double MinX, MinZ, MaxX, MaxZ;
            public Entry(string id, string name, double minX, double minZ, double maxX, double maxZ) { Id = id; Name = name; MinX = minX; MinZ = minZ; MaxX = maxX; MaxZ = maxZ; }
        }

        readonly List<Entry> entries = new List<Entry>();
        public IReadOnlyList<Entry> Entries => entries;

        public static MissionDistricts Parse(string json)
        {
            var root = (Dictionary<string, object>)MiniJson.Parse(json);
            if ((string)root["schema"] != "opencity-unity.districts.v1") throw new FormatException("districts: wrong schema");
            var d = new MissionDistricts();
            foreach (Dictionary<string, object> e in (List<object>)root["districts"])
            {
                var b = (List<object>)e["bounds"];
                double N(int i) => Convert.ToDouble(b[i], CultureInfo.InvariantCulture);
                d.entries.Add(new Entry((string)e["id"], (string)e["name"], N(0), N(1), N(2), N(3)));
            }
            return d;
        }

        /// <summary>The entry nearest the point; null when the table is empty.</summary>
        public Entry? At(double x, double z)
        {
            Entry? best = null;
            double gap = double.PositiveInfinity;
            foreach (var e in entries)
            {
                double dx = Math.Max(Math.Max(e.MinX - x, 0), x - e.MaxX), dz = Math.Max(Math.Max(e.MinZ - z, 0), z - e.MaxZ);
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (d < gap) { best = e; gap = d; }
            }
            return best;
        }

        /// <summary>The display name at the point ("Ledger Heights" in downtown); "Ledger Heights" for an empty table, as the browser's default is downtown.</summary>
        public string NameAt(double x, double z) => At(x, z)?.Name ?? "Ledger Heights";
    }
}
