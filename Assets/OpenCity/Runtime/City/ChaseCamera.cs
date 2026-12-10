using UnityEngine;

namespace OpenCity.City
{
    /// <summary>A plain chase camera: behind and above the target, looking a little ahead of it.</summary>
    public sealed class ChaseCamera : MonoBehaviour
    {
        public Transform target;
        public Vector3 offset = new Vector3(0f, 2.6f, -6.5f);

        void LateUpdate()
        {
            if (target == null) return;
            transform.position = target.position + target.rotation * offset;
            transform.LookAt(target.position + target.forward * 6f + Vector3.up * 1.4f);
        }
    }
}
