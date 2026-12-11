using UnityEngine;

namespace OpenCity.City
{
    /// <summary>
    /// The root of one imported 192 m tile scene. Its Unity world position (doubles: the tile centre, JS x mirrored) is kept
    /// here; the transform holds it minus the floating origin. Everything under it is tile-local.
    /// </summary>
    public sealed class TileRoot : MonoBehaviour
    {
        public string key;
        public int i, j;
        public string cell;
        public double worldX, worldZ;
        /// <summary>Context tile: the ring round the imported district (streets and, since importer v4, its buildings too).</summary>
        public bool context;
        public int boxes, solids;

        /// <summary>
        /// Puts the root where it belongs for the current origin. A tile saved where it belongs (origin 0) is left untouched:
        /// moving the root marks every renderer under it changed for the GPU Resident Drawer in the frame it activates.
        /// </summary>
        public void Place(double originX, double originZ)
        {
            var p = new Vector3((float)(worldX - originX), 0f, (float)(worldZ - originZ));
            if (transform.position != p) transform.position = p;
        }
    }
}
