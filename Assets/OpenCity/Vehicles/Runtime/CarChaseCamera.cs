using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// The browser build's drive camera (OpenCity src/game/camera.js createCameraRig in drive mode, createVehicleOrbit): a boom
    /// behind the car's model root, pitched 0.19 rad, 6.7 m long at rest and 9.9 m at 26 m/s (the chase speed eases in at
    /// 1 - e^(-5 dt)), the field of view 59 degrees widening by 13 with it; the pivot 1.28 m over the root (higher for tall
    /// vehicles), the look target 1.55 m ahead of the pivot and 0.08 m up. The boom is swept from the pivot against the city's
    /// colliders and stops 2.5 cm short of a hit (eased back out at 1 - e^(-13 dt), snapped in at once). Mouse or right stick
    /// orbits (0.0025 rad a pixel, pitch -0.15 .. 0.65) and recentres after 3 s stopped or 1.5 s at speed (rate 4 .. 7);
    /// C or the right stick press looks back. All of it in the browser's frame terms: yaw about the car's heading.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public sealed class CarChaseCamera : MonoBehaviour
    {
        public PlayerCar car;
        public float baseFov = 59f;

        // VEHICLE_ORBIT
        const float Sensitivity = 0.0025f, NeutralPitch = 0.19f, MinPitch = -0.15f, MaxPitch = 0.65f;
        const float StoppedDelay = 3f, FastDelay = 1.5f, FastSpeed = 12f, StoppedRate = 4f, FastRate = 7f, LookBackReturnRate = 10f, Epsilon = 0.002f;

        Camera cam;
        float chaseSpeed, distance, safe;
        bool reset = true;
        // orbit state (createVehicleOrbit)
        float yaw, pitch = NeutralPitch, viewYaw, viewPitch = NeutralPitch, lastLook = float.NegativeInfinity, backSince = float.NaN, previousUpdate = float.NaN;
        bool recentering, returning;

        public bool Obstructed { get; private set; }
        public float Fov => cam != null ? cam.fieldOfView : baseFov;

        void Awake() => cam = GetComponent<Camera>();

        public void Snap()
        {
            reset = true;
            yaw = 0f; pitch = NeutralPitch; viewYaw = 0f; viewPitch = NeutralPitch;
            lastLook = float.NegativeInfinity; backSince = float.NaN; previousUpdate = float.NaN;
            recentering = returning = false;
        }

        static float Wrap(float a) => Mathf.Repeat(a + Mathf.PI, 2f * Mathf.PI) - Mathf.PI;

        void Orbit(float now, float speed, Vector2 look, bool back)
        {
            float previous = float.IsNaN(previousUpdate) ? now : previousUpdate;
            previousUpdate = now;
            if (back)
            {
                if (float.IsNaN(backSince)) backSince = now;
                viewYaw = Mathf.PI; viewPitch = NeutralPitch;
                return;
            }
            if (!float.IsNaN(backSince)) { lastLook += now - backSince; backSince = float.NaN; returning = true; }
            if (look.x != 0f || look.y != 0f)
            {
                yaw = Wrap(yaw - look.x * Sensitivity);
                pitch = Mathf.Clamp(pitch + look.y * Sensitivity, MinPitch, MaxPitch);
                lastLook = now;
                recentering = false;
            }
            if (yaw != 0f || pitch != NeutralPitch)
            {
                float ratio = Mathf.Min(1f, Mathf.Abs(speed) / FastSpeed);
                float deadline = lastLook + Mathf.Lerp(StoppedDelay, FastDelay, ratio);
                if (recentering || now >= deadline)
                {
                    float start = recentering ? previous : Mathf.Max(previous, deadline);
                    float dt = Mathf.Min(0.1f, now - start);
                    float decay = Mathf.Exp(-Mathf.Lerp(StoppedRate, FastRate, ratio) * dt);
                    yaw *= decay;
                    pitch = NeutralPitch + (pitch - NeutralPitch) * decay;
                    if (Mathf.Abs(yaw) <= Epsilon) yaw = 0f;
                    if (Mathf.Abs(pitch - NeutralPitch) <= Epsilon) pitch = NeutralPitch;
                    recentering = yaw != 0f || pitch != NeutralPitch;
                }
            }
            if (returning)
            {
                float dt = Mathf.Min(0.1f, now - previous);
                float yawError = Wrap(yaw - viewYaw), pitchError = pitch - viewPitch;
                float blend = 1f - Mathf.Exp(-LookBackReturnRate * dt);
                returning = Mathf.Abs(yawError) > Epsilon || Mathf.Abs(pitchError) > Epsilon;
                if (returning) { viewYaw = Wrap(viewYaw + yawError * blend); viewPitch += pitchError * blend; return; }
            }
            viewYaw = yaw; viewPitch = pitch;
        }

        void LateUpdate()
        {
            if (car == null || car.Model == null) return;
            if (cam == null) cam = GetComponent<Camera>();
            float dt = Time.deltaTime;
            float speed = (float)car.Rig.SignedSpeed;
            var intent = car.Intent;
            // the browser's mouse y pitches the boom up when the pointer moves down (movementY > 0 down; Unity's delta y is up)
            Orbit(Time.time, speed, new Vector2(intent.Look.x, -intent.Look.y), intent.LookBack);

            chaseSpeed = Mathf.Lerp(chaseSpeed, Mathf.Min(1f, Mathf.Abs(speed) / 26f), 1f - Mathf.Exp(-5f * dt));
            cam.fieldOfView = baseFov + OpenCity.Player.ViewSettings.FovOffset + 13f * chaseSpeed;
            Vector3 dims = car.Data.DimensionsM;
            float framingBoom = dims.z > 5.5f ? dims.z / 4.1f : 1f, lift = dims.y > 2.2f ? (dims.y - 1.6f) * 1.15f : 0f;
            float boom = (6.7f + 3.2f * chaseSpeed) * framingBoom;

            Transform root = car.Model;
            Vector3 forward = root.forward;
            // the browser's yaw is -Unity's; its orbit yaw adds to the car's heading in its own frame, so it subtracts here
            float carYaw = Mathf.Atan2(forward.x, forward.z);
            float y = carYaw - viewYaw, p = viewPitch;
            float x = Mathf.Sin(y), z = Mathf.Cos(y), back = Mathf.Cos(p) * boom;
            Vector3 pivot = root.position + new Vector3(0f, 1.28f + lift, 0f);
            Vector3 offset = new Vector3(-x * back, Mathf.Sin(p) * boom + 0.38f, -z * back);
            float full = offset.magnitude;
            Vector3 dir = offset / full;
            safe = full;
            if (Physics.Raycast(pivot, dir, out RaycastHit hit, full, Physics.DefaultRaycastLayers & ~(1 << PlayerCar.Layer) & ~Tiers.PhysicsLayers.StreetSolidMask, QueryTriggerInteraction.Ignore))
                safe = Mathf.Max(0.12f, hit.distance - 0.025f);
            Obstructed = safe < full - 0.08f;
            if (reset || distance > safe) distance = safe;
            else distance = Mathf.Lerp(distance, safe, 1f - Mathf.Exp(-13f * dt));
            reset = false;
            Vector3 target = new Vector3(pivot.x + x * 1.55f, pivot.y + 0.08f, pivot.z + z * 1.55f);
            transform.position = pivot + dir * distance;
            transform.rotation = Quaternion.LookRotation(target - transform.position, Vector3.up);
        }
    }
}
