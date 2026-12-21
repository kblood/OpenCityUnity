using GameSystems.Weapons;
using OpenCity.City;
using OpenCity.CityData;
using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// The browser build's on-foot follow camera (OpenCity src/game/camera.js createFollowCamera): a 4.65 m boom from a pivot
    /// 1.28 m above the feet, over the right shoulder (0.82 m) and 0.38 m higher, pitched by the player's camera pitch, looking at
    /// a point 0.65 m ahead of the pivot, 0.47 m to the right and 0.08 m up; field of view 59 degrees. A sphere cast (radius
    /// 0.26 m) shortens the boom in front of walls, and it eases back out at 1 - exp(-13 dt). The pivot height follows the
    /// player with a little smoothing so a stair step does not jolt the view.
    /// Lane aim-weapons: <see cref="aimWeight"/> (0 hip, 1 aimed; the weapons ease it, GameSystems.Weapons.AimState) blends the
    /// framing into the browser's aim camera (boom 2.45 m from a pivot 1.49 m up, no lift, field of view 46) with
    /// GameSystems.Weapons.ShoulderView, and the look from the point ahead of the pivot to straight along the camera's yaw and
    /// pitch, so the screen centre is the aim line. <see cref="aimSide"/> (+1 right, -1 left) mirrors the shoulder. The field of
    /// view is only written while the weight is above 0 and once when it returns to 0, so a hand-over (CameraBlend) keeps its own.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class PlayerCamera : MonoBehaviour
    {
        public const float Boom = 4.65f, PivotHeight = 1.28f, Shoulder = 0.82f, Lift = 0.38f;
        public const float Ahead = 0.65f, Lean = 0.47f, LookUp = 0.08f, CastRadius = 0.26f, SightRadius = 0.1f;
        /// <summary>The hip field of view (degrees): the player's setting, 59 by default (<see cref="ViewSettings"/>).</summary>
        public static float Fov => ViewSettings.Fov;

        public PlayerMotor target;
        public LayerMask obstacles = ~(1 << 2) & ~Tiers.PhysicsLayers.StreetSolidMask; // trunks block bodies, not the camera
        public float pivotYRate = 14f;
        /// <summary>Lane U5e: follow this transform instead of the target's feet (the hips while climbing out of a car), as feet
        /// <see cref="followPointHeight"/> below it; null follows the target.</summary>
        public Transform followPoint;
        public float followPointHeight;
        /// <summary>How far into the aim framing (0..1, eased by the caller).</summary>
        [Range(0f, 1f)] public float aimWeight;
        /// <summary>The shoulder: +1 right, -1 left, between while swapping.</summary>
        [Range(-1f, 1f)] public float aimSide = 1f;
        /// <summary>The aimed field of view (degrees).</summary>
        public float aimFov = (float)ShoulderView.Aim.Fov;

        float distance = -1f, pivotY;
        bool hasPivot, fovOwned;
        int viewVersion;
        Camera cam;

        /// <summary>The boom length the camera has now (m, after walls), for tests and the HUD.</summary>
        public float Distance => distance;

        void Start()
        {
            cam = GetComponent<Camera>();
            cam.fieldOfView = Fov;
            viewVersion = ViewSettings.Version;
        }

        public void Snap() { hasPivot = false; distance = -1f; }

        void LateUpdate()
        {
            if (target == null) return;
            float dt = Time.deltaTime;
            Vector3 feet = followPoint != null ? followPoint.position - Vector3.up * followPointHeight : target.transform.position;
            pivotY = hasPivot ? Mathf.Lerp(pivotY, feet.y, 1f - Mathf.Exp(-pivotYRate * dt)) : feet.y;
            hasPivot = true;
            float w = Mathf.Clamp01(aimWeight);
            var view = ShoulderView.Lerp(ShoulderView.Hip, ShoulderView.Aim, w);
            float side = Mathf.Clamp(aimSide, -1f, 1f);
            Vector3 pivot = new Vector3(feet.x, pivotY + (float)view.PivotHeight, feet.z);
            float yaw = target.cameraYaw * Mathf.Deg2Rad, pitch = target.cameraPitch;
            Vector3 fwd = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            float boom = (float)view.Boom;
            float back = Mathf.Cos(pitch) * boom;
            Vector3 offset = -fwd * back + right * ((float)view.Shoulder * side) + Vector3.up * (Mathf.Sin(pitch) * boom + (float)view.Lift);
            float full = offset.magnitude;
            Vector3 dir = offset / full;
            float safe = full;
            if (Physics.SphereCast(pivot, CastRadius, dir, out var hit, full, obstacles, QueryTriggerInteraction.Ignore))
                safe = Mathf.Max(0.12f, hit.distance - 0.025f);
            Vector3 look = pivot + right * ((float)view.Lean * side) + fwd * (float)view.Ahead + Vector3.up * LookUp;
            safe = UnderCanopy(pivot, dir, look, safe);
            distance = distance < 0f || distance > safe ? safe : Mathf.Lerp(distance, safe, 1f - Mathf.Exp(-13f * dt));
            transform.position = pivot + dir * distance;
            Vector3 hipLook = look - transform.position;
            Vector3 along = new Vector3(fwd.x * Mathf.Cos(pitch), -Mathf.Sin(pitch), fwd.z * Mathf.Cos(pitch));
            Vector3 lookDir = w > 0f && hipLook.sqrMagnitude > 1e-8f ? Vector3.Slerp(hipLook.normalized, along, (float)view.LookAlong) : hipLook;
            transform.rotation = Quaternion.LookRotation(lookDir, Vector3.up);
            if (viewVersion != ViewSettings.Version && w <= 0f && !fovOwned)
            {
                // the settings page changed the field of view (the game is paused, nothing is blending)
                viewVersion = ViewSettings.Version;
                if (cam == null) cam = GetComponent<Camera>();
                cam.fieldOfView = Fov;
            }
            if (w > 0f || fovOwned)
            {
                if (cam == null) cam = GetComponent<Camera>();
                cam.fieldOfView = Mathf.Lerp(Fov, aimFov, w);
                fovOwned = w > 0f;
            }
        }

        static readonly RaycastHit[] canopyHits = new RaycastHit[8];

        /// <summary>The nearest bus shelter roof (a <see cref="SurfaceKind.Canopy"/> collider, on the Ignore Raycast layer that
        /// <see cref="obstacles"/> leaves out) a sphere meets going from one point to another.</summary>
        static bool CanopyCast(Vector3 from, float radius, Vector3 to, out float at)
        {
            Vector3 d = to - from;
            float length = d.magnitude;
            at = length;
            if (length < 1e-3f) return false;
            int n = Physics.SphereCastNonAlloc(from, radius, d / length, canopyHits, length, 1 << 2, QueryTriggerInteraction.Ignore);
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                var c = canopyHits[i].collider;
                if (c == null || canopyHits[i].distance >= at || !c.TryGetComponent(out SurfaceTag tag) || tag.kind != SurfaceKind.Canopy) continue;
                at = canopyHits[i].distance;
                any = true;
            }
            return any;
        }

        /// <summary>
        /// Lane smoke-flakes: the boom stops under a bus shelter roof, and when the roof (thin, beside the player) still stands between
        /// the camera and the point it looks at (the camera pitched down past the roof's end) the camera comes in along the boom until
        /// it sees past it, not closer than 1.2 m. Only shelter roofs do this: posts, door jambs and walkers are left to the boom cast.
        /// </summary>
        static float UnderCanopy(Vector3 pivot, Vector3 dir, Vector3 look, float safe)
        {
            if (CanopyCast(pivot, CastRadius, pivot + dir * safe, out float hit)) safe = Mathf.Max(0.12f, hit - 0.025f);
            if (!CanopyCast(look, SightRadius, pivot + dir * safe, out _)) return safe;
            float floor = Mathf.Min(safe, 1.2f);
            for (float d = safe - 0.3f; d > floor; d -= 0.3f)
                if (!CanopyCast(look, SightRadius, pivot + dir * d, out _)) return d;
            return floor;
        }
    }
}
