using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// The browser build's on-foot follow camera (OpenCity src/game/camera.js createFollowCamera): a 4.65 m boom from a pivot
    /// 1.28 m above the feet, over the right shoulder (0.82 m) and 0.38 m higher, pitched by the player's camera pitch, looking at
    /// a point 0.65 m ahead of the pivot, 0.47 m to the right and 0.08 m up; field of view 59 degrees. A sphere cast (radius
    /// 0.26 m) shortens the boom in front of walls, and it eases back out at 1 - exp(-13 dt). The pivot height follows the
    /// player with a little smoothing so a stair step does not jolt the view.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class PlayerCamera : MonoBehaviour
    {
        public const float Boom = 4.65f, PivotHeight = 1.28f, Shoulder = 0.82f, Lift = 0.38f;
        public const float Ahead = 0.65f, Lean = 0.47f, LookUp = 0.08f, Fov = 59f, CastRadius = 0.26f;

        public PlayerMotor target;
        public LayerMask obstacles = ~(1 << 2);
        public float pivotYRate = 14f;
        /// <summary>Lane U5e: follow this transform instead of the target's feet (the hips while climbing out of a car), as feet
        /// <see cref="followPointHeight"/> below it; null follows the target.</summary>
        public Transform followPoint;
        public float followPointHeight;

        float distance = -1f, pivotY;
        bool hasPivot;

        void Start() => GetComponent<Camera>().fieldOfView = Fov;

        public void Snap() { hasPivot = false; distance = -1f; }

        void LateUpdate()
        {
            if (target == null) return;
            float dt = Time.deltaTime;
            Vector3 feet = followPoint != null ? followPoint.position - Vector3.up * followPointHeight : target.transform.position;
            pivotY = hasPivot ? Mathf.Lerp(pivotY, feet.y, 1f - Mathf.Exp(-pivotYRate * dt)) : feet.y;
            hasPivot = true;
            Vector3 pivot = new Vector3(feet.x, pivotY + PivotHeight, feet.z);
            float yaw = target.cameraYaw * Mathf.Deg2Rad, pitch = target.cameraPitch;
            Vector3 fwd = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            float back = Mathf.Cos(pitch) * Boom;
            Vector3 offset = -fwd * back + right * Shoulder + Vector3.up * (Mathf.Sin(pitch) * Boom + Lift);
            float full = offset.magnitude;
            Vector3 dir = offset / full;
            float safe = full;
            if (Physics.SphereCast(pivot, CastRadius, dir, out var hit, full, obstacles, QueryTriggerInteraction.Ignore))
                safe = Mathf.Max(0.12f, hit.distance - 0.025f);
            distance = distance < 0f || distance > safe ? safe : Mathf.Lerp(distance, safe, 1f - Mathf.Exp(-13f * dt));
            transform.position = pivot + dir * distance;
            Vector3 look = pivot + right * Lean + fwd * Ahead + Vector3.up * LookUp;
            transform.rotation = Quaternion.LookRotation(look - transform.position, Vector3.up);
        }
    }
}
