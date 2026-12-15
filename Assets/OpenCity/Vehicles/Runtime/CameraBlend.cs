using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Lane U5e: smooth camera hand-overs between the on-foot follow camera (PlayerCamera) and the drive camera (CarChaseCamera).
    /// The browser cuts at these moments (r1 section 6); Unity eases instead: <see cref="Begin"/> captures the pose and field of
    /// view the camera has now, and for <see cref="Seconds"/> after it each LateUpdate (order 1100, after both rigs wrote theirs)
    /// replaces the pose the active rig wrote with smoothstep(from, rig pose) in position, rotation and field of view. The rig
    /// keeps running underneath, so the blend ends exactly on its live pose. Both cameras look at the car or the player beside it,
    /// so the camera goes round the car (<see cref="Begin"/>'s pivot) and not through it, and a way half round takes longer than
    /// a straight one: walking up from ahead, the follow camera is in front of the car and the chase camera behind it, and the
    /// straight line in 0.8 s went through the car at 25 m/s. PlayerCamera does not write the field of view
    /// every frame (only in Start), so a hand-over to it passes the target field of view (PlayerCamera.Fov).
    /// </summary>
    [DefaultExecutionOrder(1100)]
    [RequireComponent(typeof(Camera))]
    public sealed class CameraBlend : MonoBehaviour
    {
        /// <summary>The time of a straight hand-over, and what is added for one half round the car.</summary>
        public const float DefaultSeconds = 0.8f, HalfRoundSeconds = 1.2f;

        public float Seconds = DefaultSeconds;

        Camera cam;
        Vector3 fromPosition;
        Quaternion fromRotation;
        float fromFov, started = -1f;
        float? targetFov;
        Quaternion lastRotation;
        bool hasLast, timed;
        Transform pivot;
        float seconds, way;

        /// <summary>True while a hand-over eases.</summary>
        public bool Active => started >= 0f;
        /// <summary>The largest per-frame turn of the camera (degrees) seen during hand-overs since <see cref="ResetMeasures"/>.</summary>
        public float MaxStepDeg { get; private set; }
        /// <summary>Game seconds the last finished hand-over took (-1 before the first).</summary>
        public float LastBlendSeconds { get; private set; } = -1f;
        public int Blends { get; private set; }

        void Awake() => cam = GetComponent<Camera>();

        /// <summary>Starts a hand-over from the camera's current pose. <paramref name="fov"/>: the field of view to end on when
        /// the new rig does not write one each frame (PlayerCamera), else null (the rig's own value is the target).
        /// <paramref name="around"/>: what the camera goes round (null: a straight line).</summary>
        public void Begin(float? fov = null, Transform around = null)
        {
            pivot = around;
            timed = false;
            if (cam == null) cam = GetComponent<Camera>();
            fromPosition = transform.position;
            fromRotation = transform.rotation;
            fromFov = cam.fieldOfView;
            targetFov = fov;
            started = Time.time;
            Blends++;
        }

        /// <summary>Drops the hand-over where it stands: another one (a bike's) takes the camera on from the pose it shows now.</summary>
        public void Stop()
        {
            started = -1f;
            hasLast = false;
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
            float round = Round(transform.position);
            if (timed) round += 360f * Mathf.Round((way - round) / 360f); // the same way round to the end
            way = round;
            if (!timed)
            {
                timed = true;
                seconds = Seconds > 0f ? Seconds + HalfRoundSeconds * Mathf.Abs(round) / 180f : 0f;
            }
            if (elapsed >= seconds)
            {
                cam.fieldOfView = fov;
                LastBlendSeconds = elapsed;
                started = -1f;
                Measure();
                hasLast = false;
                return;
            }
            float x = Mathf.Clamp01(elapsed / seconds);
            float s = x * x * (3f - 2f * x);
            if (pivot == null) transform.SetPositionAndRotation(Vector3.Lerp(fromPosition, transform.position, s), Quaternion.Slerp(fromRotation, transform.rotation, s));
            else
            {
                Vector3 c = pivot.position, a = fromPosition - c, b = transform.position - c;
                float radius = Mathf.Lerp(Flat(a), Flat(b), s), height = Mathf.Lerp(a.y, b.y, s);
                var at = c + Quaternion.Euler(0f, Azimuth(a) + round * s, 0f) * new Vector3(0f, 0f, radius) + Vector3.up * height;
                Vector3 ea = fromRotation.eulerAngles, eb = transform.eulerAngles;
                float turn = Mathf.DeltaAngle(ea.y, eb.y);
                if (Mathf.Abs(round) > 90f && Mathf.Abs(turn) > 90f && turn * round < 0f) turn += 360f * Mathf.Sign(round); // turn the way it goes
                transform.SetPositionAndRotation(at, Quaternion.Euler(Mathf.LerpAngle(ea.x, eb.x, s), ea.y + turn * s, Mathf.LerpAngle(ea.z, eb.z, s)));
            }
            cam.fieldOfView = Mathf.Lerp(fromFov, fov, s);
            Measure();
        }

        static float Azimuth(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        /// <summary>The way round the pivot still to go to a camera at <paramref name="to"/> (degrees, the shorter way).</summary>
        float Round(Vector3 to) => pivot == null ? 0f : Mathf.DeltaAngle(Azimuth(fromPosition - pivot.position), Azimuth(to - pivot.position));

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
