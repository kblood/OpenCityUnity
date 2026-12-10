using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.City
{
    /// <summary>
    /// What the city importer built (Assets/OpenCity/Generated/Resources/CityManifest.asset): one entry per tile scene, grouped
    /// in 768 m cells, plus the export it came from. The streamer loads tiles from it.
    /// </summary>
    public sealed class CityManifest : ScriptableObject
    {
        public const string ResourceName = "CityManifest";

        [Serializable]
        public sealed class Tile
        {
            public string key, cell, scenePath, sceneName;
            public int i, j;
            public bool context;
            /// <summary>Unity world position of the tile root (the tile centre, JS x mirrored).</summary>
            public double worldX, worldZ;
            /// <summary>JS-frame bounds.</summary>
            public double minX, minZ, maxX, maxZ;
        }

        public string exportSha256;
        public string generatorCommit;
        public int importerVersion;
        public double tileSize = 192, cellSize = 768;
        public string district;
        /// <summary>The imported district in the JS frame.</summary>
        public double districtMinX, districtMinZ, districtMaxX, districtMaxZ;
        public double spawnX, spawnY, spawnZ, spawnYaw;
        public List<Tile> tiles = new List<Tile>();

        public static CityManifest Load() => Resources.Load<CityManifest>(ResourceName);

        public Tile Find(string key) => tiles.Find(t => t.key == key);

        /// <summary>Distance in metres on the ground from a JS-frame point to a tile's bounds (0 inside).</summary>
        public static double Distance(Tile t, double jsX, double jsZ)
        {
            double dx = Math.Max(0, Math.Max(t.minX - jsX, jsX - t.maxX));
            double dz = Math.Max(0, Math.Max(t.minZ - jsZ, jsZ - t.maxZ));
            return Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
