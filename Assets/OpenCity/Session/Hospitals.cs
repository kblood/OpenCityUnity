using System;
using System.Collections.Generic;
using GameSystems.PlayerState;
using OpenCity.CityData;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// The city's hospitals (BACKLOG 14): a downed player comes to on the pavement at the nearest one. Read at runtime from
    /// Resources/OpenCityHospitals/hospitals.json (tools/hospitals.mjs writes it from the city export: the browser's four, the first
    /// sidewalk spawn in each quarter of the city; hospital-1 is the export's anchor). Without the file: hospital-1 as the export has it.
    /// </summary>
    public static class Hospitals
    {
        public const string Resource = "OpenCityHospitals/hospitals";
        public const string Schema = "opencity-unity.hospitals.v1";
        /// <summary>The export's hospital-1 anchor (JS frame), the fallback.</summary>
        public static readonly HospitalSpot Anchor = new HospitalSpot("hospital-1", 25, 0.16, 13.65, Math.PI / 2);

        static List<HospitalSpot> loaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => loaded = null;

        /// <summary>The shipped hospitals (cached).</summary>
        public static IReadOnlyList<HospitalSpot> All
        {
            get
            {
                if (loaded != null) return loaded;
                var text = Resources.Load<TextAsset>(Resource);
                if (text == null)
                {
                    Debug.LogWarning($"[hospital] no Resources/{Resource}.json (node tools/hospitals.mjs): hospital-1 only");
                    loaded = new List<HospitalSpot> { Anchor };
                }
                else loaded = Parse(text.text);
                return loaded;
            }
        }

        /// <summary>The hospitals of hospitals.json's text.</summary>
        public static List<HospitalSpot> Parse(string json)
        {
            var root = Jn.Obj(MiniJson.Parse(json), "hospitals.json");
            if (Jn.Str(root, "schema") != Schema) throw new FormatException("hospitals.json: wrong schema");
            var list = new List<HospitalSpot>();
            foreach (var o in Jn.Arr(root, "hospitals"))
            {
                var h = Jn.Obj(o, "hospital");
                var p = Jn.Nums(Jn.Get(h, "position"), "hospital.position");
                list.Add(new HospitalSpot(Jn.Str(h, "id"), p[0], p[1], p[2], Jn.Num(h, "yaw", 0)));
            }
            if (list.Count == 0) list.Add(Anchor);
            return list;
        }

        /// <summary>The hospital nearest JS point (<paramref name="x"/>, <paramref name="z"/>).</summary>
        public static HospitalSpot Nearest(double x, double z) => HospitalRules.Nearest(All, x, z, out var h) ? h : Anchor;
    }
}
