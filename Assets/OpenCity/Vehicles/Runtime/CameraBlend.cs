using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Lane U5e: smooth camera hand-overs between the on-foot follow camera (PlayerCamera) and the drive camera (CarChaseCamera).
    /// The browser cuts at these moments (r1 section 6); Unity eases instead: <see cref="Begin"/> captures the pose and field of
    /// view the camera has now, and for <see cref="Seconds"/> after it each LateUpdate (order 1100, after both rigs wrote theirs)
    /// replaces the pose the active rig wrote with smoothstep(from, rig pose) in position, rotation and field of view. The rig
    /// keeps running underneath, so the blend ends exactly on its live pose. PlayerCamera does not write the field of view
    /// every frame (only in Start), so a hand-over to it passes the target field of view (PlayerCamera.Fov).
    /// </summary>
    [DefaultExecutionOrder(1100)]
    [RequireComponent(typeof(Camera))]
    public sealed class CameraBlend : MonoBehaviour
    {
        public const float DefaultSeconds = 0.8f;

        public float Seconds = DefaultSeconds;

        Camera cam;
        Vector3 fromPosition;
        Quaternion fromRotation;
        float fromFov, started = -1f;
        float? targetFov;
        Quaternion lastRotation;
        bool hasLast;

        /// <summary>True while a hand-over eases.</summary>
        public bool Active => started >= 0f;
        /// <summary>The largest per-frame turn of the camera (degrees) seen during hand-overs since <see cref="ResetMeasures"/>.</summary>
        public float MaxStepDeg { get; private set; }
        /// <summary>Game seconds the last finished hand-over took (-1 before the first).</summary>
        public float LastBlendSeconds { get; private set; } = -1f;
        public int Blends { get; private set; }

        void Awake() => cam = GetComponent<Camera>();

        /// <summary>Starts a hand-over from the camera's current pose. <paramref name="fov"/>: the field of view to end on when
        /// the new rig does not write one each frame (PlayerCamera), else null (the rig's own value is the target).</summary>
        public void Begin(float? fov = null)
        {
            if (cam == null) cam = GetComponent<Camera>();
            fromPosition = transform.position;
            fromRotation = transform.rotation;
            fromFov = cam.fieldOfView;
            targetFov = fov;
            started = Time.time;
            Blends++;
        }

        public void ResetMeasures()
        {
            MaxStepDeg = 0f;
            LastBlendSeconds = -1f;
        }

        /// <summary>The floating origin moved the world by <paramref name="delta"/>.</summary>
        public void Shift(Vector3 delta) => fromPosition += delta;

        void LateUpdate()
        {
            if (started < 0f)
            {
                hasLast = false;
                return;
            }
            float elapsed = Time.time - started;
            float fov = targetFov ?? cam.fieldOfView;
            if (elapsed >= Seconds || Seconds <= 0f)
            {
                cam.fieldOfView = fov;
                LastBlendSeconds = elapsed;
                started = -1f;
                Measure();
                hasLast = false;
                return;
            }
            float x = Mathf.Clamp01(elapsed / Seconds);
            float s = x * x * (3f - 2f * x);
            transform.SetPositionAndRotation(Vector3.Lerp(fromPosition, transform.position, s), Quaternion.Slerp(fromRotation, transform.rotation, s));
            cam.fieldOfView = Mathf.Lerp(fromFov, fov, s);
            Measure();
        }

        void Measure()
        {
            Quaternion now = transform.rotation;
            if (!hasLast) lastRotation = fromRotation;
            MaxStepDeg = Mathf.Max(MaxStepDeg, Quaternion.Angle(lastRotation, now));
            lastRotation = now;
            hasLast = true;
        }
    }
}
