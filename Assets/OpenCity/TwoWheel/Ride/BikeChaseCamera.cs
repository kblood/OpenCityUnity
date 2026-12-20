using UnityEngine;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>
    /// The ride camera: the car's chase camera (CarChaseCamera, the browser's drive rig) made lower and closer for a bike and
    /// scaled by the bike's length (Tallow 1.8 m: 0.9x, Basalt 2.1 m: 1x). The boom hangs off a pivot at the rider's head
    /// (seat height + 0.55 m), 4.2 m long at rest and 5.4 m at 22 m/s (the chase speed eases in at 1 - e^(-5 dt)), pitched
    /// 0.17 rad; the field of view 58 degrees widening by 12 with speed; the look target 1.3 m ahead of the pivot (plus 0.12 s of
    /// travel) and 0.35 m below it, which keeps the rear tyre in the frame. The camera's yaw follows the bike's heading with a lag (1 - e^(-4.5 dt)) and rolls with 20 % of the bike's lean.
    /// Mouse or right stick orbits and the camera recentres after 3 s stopped or 1.5 s at speed, as the car's; C or the right
    /// stick press looks back. The boom is a sphere cast (0.2 m) from the pivot against everything but the vehicles and the
    /// player's layer, stopping 2.5 cm short (eased back out, snapped in); it never comes closer than 0.6 m to the pivot, which
    /// keeps it behind and above the rider's head.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public sealed class BikeChaseCamera : MonoBehaviour
    {
        public PlayerBike bike;
        public float baseFov = 58f;
        public const float RollShare = 0.2f, BoomRest = 4.2f, BoomFast = 1.2f, AimDrop = 0.35f, FastMps = 22f, YawRate = 4.5f, CastRadius = 0.2f, MinBoom = 0.6f;
        const float Sensitivity = 0.0025f, NeutralPitch = 0.17f, MinPitch = -0.12f, MaxPitch = 0.65f;
        const float StoppedDelay = 3f, FastDelay = 1.5f, FastSpeed = 12f, StoppedRate = 4f, FastRate = 7f, Epsilon = 0.002f;

        Camera cam;
        float chaseSpeed, distance, followYaw, roll;
        bool reset = true;
        float yaw, pitch = NeutralPitch, lastLook = float.NegativeInfinity, previousUpdate = float.NaN;
        bool recentering;

        public bool Obstructed { get; private set; }
        public float Fov => cam != null ? cam.fieldOfView : baseFov;
        /// <summary>The field of view the rig asks for (BikeEntry blends the camera's own toward it).</summary>
        public float RigFov => baseFov + OpenCity.Player.ViewSettings.FovOffset + 12f * chaseSpeed;
        public float Distance => distance;
        public float RollDegrees => roll;
        public static int Mask => Physics.DefaultRaycastLayers & ~(1 << PlayerBike.Layer) & ~(1 << 2) & ~Tiers.PhysicsLayers.StreetSolidMask;

        void Awake() => cam = GetComponent<Camera>();

        public void Snap()
        {
            reset = true;
            yaw = 0f; pitch = NeutralPitch;
            lastLook = float.NegativeInfinity; previousUpdate = float.NaN;
            recentering = false;
        }

        static float Wrap(float a) => Mathf.Repeat(a + Mathf.PI, 2f * Mathf.PI) - Mathf.PI;

        void Orbit(float now, float speed, Vector2 look)
        {
            float previous = float.IsNaN(previousUpdate) ? now : previousUpdate;
            previousUpdate = now;
            if (look.x != 0f || look.y != 0f)
            {
                yaw = Wrap(yaw - look.x * Sensitivity);
                pitch = Mathf.Clamp(pitch + look.y * Sensitivity, MinPitch, MaxPitch);
                lastLook = now;
                recentering = false;
            }
            if (yaw == 0f && pitch == NeutralPitch) return;
            float ratio = Mathf.Min(1f, Mathf.Abs(speed) / FastSpeed);
            float deadline = lastLook + Mathf.Lerp(StoppedDelay, FastDelay, ratio);
            if (!recentering && now < deadline) return;
            float start = recentering ? previous : Mathf.Max(previous, deadline);
            float dt = Mathf.Min(0.1f, now - start);
            float decay = Mathf.Exp(-Mathf.Lerp(StoppedRate, FastRate, ratio) * dt);
            yaw *= decay;
            pitch = NeutralPitch + (pitch - NeutralPitch) * decay;
            if (Mathf.Abs(yaw) <= Epsilon) yaw = 0f;
            if (Mathf.Abs(pitch - NeutralPitch) <= Epsilon) pitch = NeutralPitch;
            recentering = yaw != 0f || pitch != NeutralPitch;
        }

        void LateUpdate()
        {
            if (bike == null || bike.Model == null) return;
            if (cam == null) cam = GetComponent<Camera>();
            float dt = Time.deltaTime;
            var o = bike.Output;
            float speed = (float)o.SignedSpeedMps;
            var intent = bike.Intent;
            Orbit(Time.time, speed, new Vector2(intent.Look.x, -intent.Look.y));

            chaseSpeed = Mathf.Lerp(chaseSpeed, Mathf.Min(1f, Mathf.Abs(speed) / FastMps), 1f - Mathf.Exp(-5f * dt));
            cam.fieldOfView = RigFov;
            float scale = Mathf.Clamp(bike.Data.DimensionsM.z / 2.1f, 0.9f, 1.1f);
            float boom = (BoomRest + BoomFast * chaseSpeed) * scale;

            // heading of the upright body (the model also rolls and pitches)
            Transform body = bike.transform;
            Vector3 forward = Vector3.ProjectOnPlane(bike.Crashed ? bike.Model.forward : body.forward, Vector3.up);
            if (forward.sqrMagnitude < 1e-6f) forward = body.forward;
            float bikeYaw = Mathf.Atan2(forward.x, forward.z);
            if (reset) followYaw = bikeYaw;
            else followYaw += Wrap(bikeYaw - followYaw) * (1f - Mathf.Exp(-YawRate * dt));
            float lean = bike.Crashed ? 0f : (float)o.LeanRad;
            roll = reset ? lean * RollShare * Mathf.Rad2Deg : Mathf.Lerp(roll, lean * RollShare * Mathf.Rad2Deg, 1f - Mathf.Exp(-8f * dt));

            float y = followYaw - (intent.LookBack ? Mathf.PI : yaw), p = intent.LookBack ? NeutralPitch : pitch;
            float x = Mathf.Sin(y), z = Mathf.Cos(y), back = Mathf.Cos(p) * boom;
            Vector3 seat = bike.Data.HardPoint("seat", new Vector3(0f, 0.85f, -0.15f));
            Vector3 root = body.position;
            Vector3 pivot = root + new Vector3(0f, seat.y + 0.55f, 0f);
            Vector3 offset = new Vector3(-x * back, Mathf.Sin(p) * boom + 0.25f, -z * back);
            float full = offset.magnitude;
            Vector3 dir = offset / full;
            float safe = full;
            if (Physics.SphereCast(pivot, CastRadius, dir, out RaycastHit hit, full, Mask, QueryTriggerInteraction.Ignore))
                safe = Mathf.Max(MinBoom, hit.distance - 0.025f);
            Obstructed = safe < full - 0.08f;
            if (reset || distance > safe) distance = safe;
            else distance = Mathf.Lerp(distance, safe, 1f - Mathf.Exp(-13f * dt));
            reset = false;
            float ahead = 1.3f + 0.12f * Mathf.Max(0f, speed);
            Vector3 target = new Vector3(pivot.x + x * ahead, pivot.y - AimDrop, pivot.z + z * ahead);
            transform.position = pivot + dir * distance;
            Vector3 look = target - transform.position;
            Vector3 up = Quaternion.AngleAxis(roll, look.normalized) * Vector3.up;
            transform.rotation = Quaternion.LookRotation(look, up);
        }
    }
}
