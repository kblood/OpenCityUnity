using System;
using System.Collections.Generic;
using GameSystems.TwoWheel;
using GameSystems.Vehicles;
using GameSystems.Vehicles.Unity;
using UnityEngine;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>
    /// One rideable two-wheeler: the shared spec (Resources/TwoWheelData/ID.json, "opencity-unity.two-wheel.v1") as the
    /// GameSystems core reads it, plus the model-frame numbers the host needs (Unity model frame: +x right, +y up, +z forward,
    /// metres, origin on the ground midway between the tyre contacts).
    /// </summary>
    public sealed class BikeData
    {
        public string Id { get; }
        public string Name { get; }
        public string Json { get; }
        public TwoWheelSpec Spec { get; }
        public bool IsBicycle => Spec.IsBicycle;
        /// <summary>Width, height, length of the model (m).</summary>
        public Vector3 DimensionsM { get; }
        public Vector3 FrontAxle { get; }
        public Vector3 RearAxle { get; }
        public float FrontRadiusM => (float)Spec.FrontRadiusM;
        public float RearRadiusM => (float)Spec.RearRadiusM;
        public float FrontTyreWidthM => (float)Spec.FrontTyreWidthM;
        public float RearTyreWidthM => (float)Spec.RearTyreWidthM;
        public float MaxLeanRad => (float)Spec.MaxLeanRad;
        /// <summary>Where the rider stands to get on (model frame, on the ground).</summary>
        public Vector3 Entry { get; }

        /// <summary>
        /// The crown of the model's tyre section as a radius (m): tools/blender/two-wheel/mesh.py tyre() lathes a rounded
        /// profile 0.58 x width high (sport, Basalt) or 0.72 x width (touring, Tallow). Leaning that profile about the ground line
        /// sinks it like a circle of 0.64 x width (sport, fitted at Basalt's 0.85 rad) or 0.51 x width (touring, at Tallow's
        /// 0.6 rad); TwoWheelRig.ModelPose lifts each axle by crown x (1 - cos lean).
        /// </summary>
        public float FrontCrownM => FrontTyreWidthM * CrownRatio;
        public float RearCrownM => RearTyreWidthM * CrownRatio;
        float CrownRatio => IsBicycle ? 0.51f : 0.64f;

        public BikeData(string id, string json)
        {
            Id = id;
            Json = json;
            Spec = TwoWheelSpec.Parse(json);
            Name = Spec.Name;
            Vec3 d = Spec.DimensionsM;
            DimensionsM = new Vector3((float)d.X, (float)d.Y, (float)d.Z);
            FrontAxle = JsMirror.ToUnity(Spec.FrontAxle);
            RearAxle = JsMirror.ToUnity(Spec.RearAxle);
            Entry = JsMirror.ToUnity(Spec.RiderEntry);
        }

        /// <summary>A named hard point of the spec ("seat", "gripL", "lampHead", ...) in the model frame.</summary>
        public bool TryHardPoint(string key, out Vector3 point)
        {
            if (Spec.HardPoints.TryGetValue(key, out Vec3 p)) { point = JsMirror.ToUnity(p); return true; }
            point = default;
            return false;
        }

        public Vector3 HardPoint(string key, Vector3 fallback) => TryHardPoint(key, out Vector3 p) ? p : fallback;
    }

    /// <summary>The rideable two-wheelers in the build (Resources/TwoWheelData and Resources/TwoWheelModels).</summary>
    public static class BikeCatalog
    {
        public const string Bicycle = "tallow_city", Motorcycle = "basalt_roadster";
        public static readonly string[] Ids = { Bicycle, Motorcycle };
        public const string DataFolder = "TwoWheelData/", ModelFolder = "TwoWheelModels/";
        static readonly Dictionary<string, BikeData> cache = new Dictionary<string, BikeData>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => cache.Clear();

        public static BikeData Load(string id)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("no bike id");
            if (cache.TryGetValue(id, out BikeData data)) return data;
            var text = Resources.Load<TextAsset>(DataFolder + id);
            if (text == null) throw new ArgumentException($"no Resources/{DataFolder}{id}.json in the build");
            data = new BikeData(id, text.text);
            cache[id] = data;
            return data;
        }

        public static GameObject Model(string id) => Resources.Load<GameObject>(ModelFolder + id);
    }
}
