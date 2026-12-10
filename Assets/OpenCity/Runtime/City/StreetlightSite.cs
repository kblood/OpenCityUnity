using UnityEngine;

namespace OpenCity.City
{
    /// <summary>A street light position: pole base at the transform, bulb at <see cref="bulbLocal"/> (tile-local).</summary>
    public sealed class StreetlightSite : MonoBehaviour
    {
        public string lampId;
        public Vector3 bulbLocal;
    }
}
