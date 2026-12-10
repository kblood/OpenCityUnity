using UnityEngine;

namespace OpenCity.City
{
    /// <summary>Metadata of a building site (lot, archetype, storeys) for gameplay and measurement; geometry is in the tile mesh.</summary>
    public sealed class BuildingSite : MonoBehaviour
    {
        public string siteId, archetype, siteName, district;
        public float height;
        public float baseY;
        public float[] storeys;
        /// <summary>The lot rectangle in the JS frame (minX, minZ, maxX, maxZ).</summary>
        public double minX, minZ, maxX, maxZ;
    }
}
