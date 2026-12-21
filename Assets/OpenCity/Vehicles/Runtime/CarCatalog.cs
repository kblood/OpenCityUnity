using System;
using System.Collections.Generic;
using GameSystems.Vehicles;
using OpenCity.CityData;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// The drivable cars from GameSystems export/vehicles: Mote, Vireo and Halden (lane U5), then the Linden saloon, the Skarv GT
    /// and the Tolvan box truck (BACKLOG 24; appended, so Slice[0..2] and their indices stay as they were). Their data
    /// (Resources/CarData/ID.json, written by tools/fetch-vehicles.mjs --update) carries the resolved dynamics tuning
    /// (dynamicsTuning(vehicle.json.dynamics), the same numbers the browser build drives with); the models are the GLBs
    /// (Imported/Vehicles/Resources/CarModels/ID.glb, fetched by sha256, imported by the editor's GlbImporter).
    /// </summary>
    public static class CarCatalog
    {
        public static readonly string[] Slice = { "mote_hatch", "vireo_coupe", "halden_suv", "linden_saloon", "skarv_gt", "tolvan_box" };

        public sealed class CarData
        {
            public string Id, Name, Commit;
            public DynamicsTuning Tuning;
            /// <summary>Model bounds (m): width, height, length.</summary>
            public Vector3 DimensionsM;
            public double WheelRadiusM, WheelbaseM, EngineGain = 1;
        }

        static readonly Dictionary<string, CarData> cache = new Dictionary<string, CarData>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => cache.Clear();

        /// <summary>The car's data, or throws when the build has none for <paramref name="id"/>.</summary>
        public static CarData Load(string id)
        {
            if (cache.TryGetValue(id, out var data)) return data;
            var text = Resources.Load<TextAsset>("CarData/" + id) ?? throw new ArgumentException($"no Resources/CarData/{id}.json (cars: {string.Join(", ", Slice)})");
            data = Parse(text.text);
            cache[id] = data;
            return data;
        }

        public static CarData Parse(string json)
        {
            var root = Jn.Obj(MiniJson.Parse(json), "car data");
            var dims = Jn.Nums(Jn.Get(root, "dimensionsM"), "dimensionsM");
            return new CarData
            {
                Id = Jn.Str(root, "id"),
                Name = Jn.Str(root, "name"),
                Commit = Jn.OptStr(Jn.Obj(root, "source"), "commit"),
                Tuning = TuningJson.Tuning(Jn.Obj(root, "dynamics")),
                DimensionsM = new Vector3((float)dims[0], (float)dims[1], (float)dims[2]),
                WheelRadiusM = Jn.Num(root, "wheelRadiusM"),
                WheelbaseM = Jn.Num(root, "wheelbaseM"),
                EngineGain = Jn.Num(root, "engineGain", 1),
            };
        }

        /// <summary>The imported model (the GLB's root GameObject), or null when the build lacks it.</summary>
        public static GameObject Model(string id) => Resources.Load<GameObject>("CarModels/" + id);
    }
}
