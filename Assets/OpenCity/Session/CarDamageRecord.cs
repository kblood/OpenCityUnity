using System;
using System.Collections.Generic;
using GameSystems.Vehicles;
using OpenCity.Vehicles;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// A car's damage as a save keeps it (BACKLOG 28): the engine's health and damage, the four zones' crush and the four tyres'
    /// state, as plain named numbers ("health", "engine", "zone.front", "tyre.0"...). Putting them back sets the engine and the zones
    /// (the panels follow them), dents each crushed zone a little from outside and bursts or punctures the tyres; the exact crush of
    /// the mesh is not kept. The engine is put back below its fire point, so a stored car never comes back burning.
    /// </summary>
    public static class CarDamageRecord
    {
        public const string Health = "health", Engine = "engine", ZonePrefix = "zone.", TyrePrefix = "tyre.";
        /// <summary>A restored engine stays this far under <see cref="CarBurn.FireAt"/>.</summary>
        public const double FireMargin = 0.04;

        static readonly string[] Zones = { "front", "rear", "left", "right" };

        /// <summary>What there is to keep of <paramref name="car"/>'s damage (nothing for a whole car).</summary>
        public static Dictionary<string, double> Capture(PlayerCar car)
        {
            var d = new Dictionary<string, double>(StringComparer.Ordinal);
            if (car == null || car.Rig == null) return d;
            var state = car.Rig.Damage;
            if (state != null)
            {
                if (state.Health < 0.999) d[Health] = Round(state.Health);
                if (state.Engine > 0.001) d[Engine] = Round(state.Engine);
                for (int i = 0; i < Zones.Length && i < state.Zones.Length; i++)
                    if (state.Zones[i] > 0.001) d[ZonePrefix + Zones[i]] = Round(state.Zones[i]);
            }
            if (car.Tyres != null)
                for (int w = 0; w < 4; w++)
                {
                    var c = car.Tyres.Condition(w);
                    if (c != TireCondition.Intact) d[TyrePrefix + w] = (int)c;
                }
            return d;
        }

        /// <summary>Puts <paramref name="damage"/> back on a car just made (whole).</summary>
        public static void Apply(PlayerCar car, IEnumerable<KeyValuePair<string, double>> damage)
        {
            if (car == null || car.Rig == null || damage == null) return;
            var state = car.Rig.Damage;
            foreach (var kv in damage)
            {
                double v = kv.Value;
                if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                if (kv.Key == Health && state != null) state.Health = Math.Max(0.05, Math.Min(1, v));
                else if (kv.Key == Engine && state != null) state.Engine = Math.Max(0, Math.Min(CarBurn.FireAt - FireMargin, v));
                else if (kv.Key.StartsWith(ZonePrefix, StringComparison.Ordinal) && state != null)
                {
                    int i = Array.IndexOf(Zones, kv.Key.Substring(ZonePrefix.Length));
                    if (i >= 0 && i < state.Zones.Length) state.Zones[i] = Math.Max(0, Math.Min(1, v));
                }
                else if (kv.Key.StartsWith(TyrePrefix, StringComparison.Ordinal) && car.Tyres != null
                    && int.TryParse(kv.Key.Substring(TyrePrefix.Length), out int wheel) && wheel >= 0 && wheel < 4)
                {
                    var c = (TireCondition)(int)Math.Round(v);
                    if (c == TireCondition.Punctured) car.Tyres.Hit(wheel, new TireHit { Amount = 0.45, Burst = false, Cause = "saved" });
                    else if (c != TireCondition.Intact) car.Tyres.Hit(wheel, new TireHit { Amount = 1, Burst = true, Cause = "saved" });
                }
            }
            Dent(car);
        }

        /// <summary>A dent or two from outside on each crushed zone, so a stored wreck of a car still looks hit.</summary>
        static void Dent(PlayerCar car)
        {
            var state = car.Rig.Damage;
            if (car.Dents == null || state == null || car.Model == null || car.Data == null) return;
            Vector3 size = car.Data.DimensionsM; // width, height, length
            for (int i = 0; i < Zones.Length && i < state.Zones.Length; i++)
            {
                double z = state.Zones[i];
                if (z < 0.05) continue;
                Vector3 local = i switch
                {
                    0 => new Vector3(0f, size.y * 0.45f, size.z * 0.5f),
                    1 => new Vector3(0f, size.y * 0.45f, -size.z * 0.5f),
                    2 => new Vector3(-size.x * 0.5f, size.y * 0.45f, 0f),
                    _ => new Vector3(size.x * 0.5f, size.y * 0.45f, 0f),
                };
                car.Dents.Queue(new DentHit { LocalPoint = car.Rig.LocalModelPoint(car.Model.TransformPoint(local)), Damage = Math.Min(0.09, 0.025 + z * 0.08) });
            }
        }

        static double Round(double v) => Math.Round(v, 4);
    }
}
