using UnityEngine;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>On the camera, after both camera rigs (PlayerCamera 0, BikeChaseCamera 1000): BikeEntry's blend between them.</summary>
    [DefaultExecutionOrder(1100)]
    public sealed class BikeEntryCamera : MonoBehaviour
    {
        public BikeEntry entry;

        void LateUpdate()
        {
            if (entry != null) entry.BlendCamera();
        }
    }
}
