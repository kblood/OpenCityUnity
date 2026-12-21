using System.Collections.Generic;
using OpenCity.City;
using OpenCity.Player;
using UnityEngine;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>
    /// The bikes standing in the city and the player's way onto them. Any composition with the U7a player in the loaded city calls
    /// <see cref="Install"/> once: it parks the bikes of <see cref="Spots"/> and puts a <see cref="BikeEntry"/> on the player.
    /// </summary>
    public static class BikeCity
    {
        /// <summary>Where a bike stands, JS frame (the browser's and the export's: Unity x = -JS x), heading radians (0 = +z).</summary>
        public readonly struct Spot
        {
            public readonly string Bike;
            public readonly double X, Z, Yaw;
            public Spot(string bike, double x, double z, double yaw) { Bike = bike; X = x; Z = z; Yaw = yaw; }
        }

        /// <summary>Downtown, on the sidewalk by the player's spawn (295.6, 277.7), along the kerb, and a second pair by the plaza.</summary>
        public static readonly Spot[] Spots =
        {
            new Spot(BikeCatalog.Bicycle, 297.3, 272.6, 0.0),
            new Spot(BikeCatalog.Motorcycle, 297.3, 268.2, 0.0),
            new Spot(BikeCatalog.Motorcycle, 76.5, 92.5, 0.5),
            new Spot(BikeCatalog.Bicycle, 79.0, 92.5, 0.5),
        };

        static int Mask => PlayerBike.GroundMask & ~(1 << 2) & ~Tiers.PhysicsLayers.StreetSolidMask;

        /// <summary>Parks the bikes (the tiles round them must be loaded). A spot with no ground or with something in it is left
        /// empty and logged.</summary>
        public static List<PlayerBike> Park(FloatingOrigin origin, IEnumerable<Spot> spots = null, string tier = null)
        {
            var bikes = new List<PlayerBike>();
            foreach (var spot in spots ?? Spots)
            {
                Vector3 p = origin.ToEngine(-spot.X, 0, spot.Z);
                if (!Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out RaycastHit hit, 80f, Mask, QueryTriggerInteraction.Ignore))
                {
                    Debug.LogWarning($"[two-wheel] no ground at the {spot.Bike} spot ({spot.X}, {spot.Z})");
                    continue;
                }
                Quaternion yaw = Quaternion.Euler(0f, (float)(-spot.Yaw * Mathf.Rad2Deg), 0f);
                var data = BikeCatalog.Load(spot.Bike);
                Vector3 half = new Vector3(data.DimensionsM.x, data.DimensionsM.y - 0.3f, data.DimensionsM.z) * 0.5f;
                var inWay = Physics.OverlapBox(hit.point + Vector3.up * (half.y + 0.3f), half, yaw, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                if (inWay.Length > 0)
                {
                    Debug.LogWarning($"[two-wheel] the {spot.Bike} spot ({spot.X}, {spot.Z}) is taken by {inWay[0].name}");
                    continue;
                }
                bikes.Add(PlayerBike.Spawn(spot.Bike, hit.point, yaw, tier));
            }
            return bikes;
        }

        public static BikeEntry Install(PlayerMotor player, Camera cam, FloatingOrigin origin, string tier = null)
        {
            Park(origin, null, tier);
            return AddEntry(player, cam);
        }

        public static BikeEntry AddEntry(PlayerMotor player, Camera cam)
        {
            if (!player.TryGetComponent(out BikeEntry entry)) entry = player.gameObject.AddComponent<BikeEntry>();
            entry.cam = cam;
            return entry;
        }
    }
}
