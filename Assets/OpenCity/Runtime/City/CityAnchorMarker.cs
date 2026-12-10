using UnityEngine;

namespace OpenCity.City
{
    /// <summary>A named spot from the export's anchors (spawns, doors, shop counters): position and heading, tile-local.</summary>
    public sealed class CityAnchorMarker : MonoBehaviour
    {
        public string anchorName, kind;
        /// <summary>The export's yaw in radians (JS frame), kept for round-trip checks.</summary>
        public double jsYaw;
        public double jsX, jsY, jsZ;
    }
}
