using OpenCity.CityData;
using UnityEngine;

namespace OpenCity.City
{
    /// <summary>What a city collider is (road, sidewalk, median, building, ground): raycasts read it for measurements, footsteps, tyres.</summary>
    public sealed class SurfaceTag : MonoBehaviour
    {
        public SurfaceKind kind;

        public static SurfaceKind Of(Collider c) => c != null && c.TryGetComponent(out SurfaceTag tag) ? tag.kind : SurfaceKind.Ground;
    }
}
