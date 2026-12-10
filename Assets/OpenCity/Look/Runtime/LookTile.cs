using UnityEngine;

namespace OpenCity.Look
{
    /// <summary>Marks an imported tile root that <see cref="CityLook"/> has dressed (or left as imported: a context tile).</summary>
    [DisallowMultipleComponent]
    public sealed class LookTile : MonoBehaviour
    {
        public bool dressed;
        public bool context;
    }
}
