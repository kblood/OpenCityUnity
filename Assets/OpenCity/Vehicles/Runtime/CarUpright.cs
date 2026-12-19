using OpenCity.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Pushing a tipped car back on its wheels (BACKLOG 43). On foot, next to a registered car (<see cref="CarEntry.Cars"/>)
    /// that lies on its side or roof (up.y under <see cref="CarEntry.UprightY"/>, the same test that refuses its doors) and
    /// has come to rest, the prompt is "G  Push upright" (gamepad: Y). G rolls it over in <see cref="Seconds"/>: the car turns
    /// to its own heading, level, on an arc that lifts it clear of the kerb and the player, and is set down on the ground
    /// beneath it, at rest. The car is placed every frame (<see cref="PlayerCar.Place"/>), so the physics only takes it back
    /// once it stands. Sits on the player next to <see cref="CarEntry"/> (it only acts while that is on foot).
    /// </summary>
    public sealed class CarUpright : MonoBehaviour
    {
        public const string PushPrompt = "G  Push upright", NoRoomPrompt = "No room to push it upright";
        /// <summary>How far from the car's footprint the player reaches (m), and the most a car may still move to be pushed.</summary>
        public const float Reach = 1.7f, RestSpeed = 1.2f, RestSpin = 1.2f;
        /// <summary>The roll-over's length (s) and the top of its arc over the straight path (m).</summary>
        public const float Seconds = 1.3f, Lift = 0.55f;
        /// <summary>The car is set down this far over the ground (the spawn's height): it settles onto its wheels.</summary>
        public const float SetDown = 0.1f;

        /// <summary>The prompt while a tipped car is in reach (null otherwise).</summary>
        public string Prompt { get; private set; }
        /// <summary>The car being pushed, or null.</summary>
        public PlayerCar Pushing { get; private set; }
        /// <summary>Cars put back on their wheels so far.</summary>
        public int Righted { get; private set; }
        /// <summary>Read G and the pad's Y (off: only <see cref="Press"/>).</summary>
        public bool readKeys = true;

        CarEntry entry;
        PlayerMotor motor;
        Vector3 fromPos, toPos, lastAt;
        Quaternion fromRot, toRot;
        float t;
        bool queued;
        static readonly RaycastHit[] Hits = new RaycastHit[16];
        static readonly Collider[] Overlaps = new Collider[16];

        void Awake()
        {
            entry = GetComponent<CarEntry>();
            motor = GetComponent<PlayerMotor>();
        }

        /// <summary>A press from a test or a route, as G.</summary>
        public void Press() => queued = true;

        void Update()
        {
            bool press = queued;
            queued = false;
            if (Pushing != null) { Step(Time.deltaTime); Prompt = null; return; }
            Prompt = null;
            if (entry != null && entry.State != CarEntry.Phase.OnFoot) return;
            if (EntryClaims.Engaged != null) return; // on a bike, or on the way into a car
            if (motor != null && motor.isActiveAndEnabled && !motor.Grounded) return;
            var car = Nearest();
            if (car == null) return;
            Plan(car);
            if (!Room(car)) { Prompt = NoRoomPrompt; return; }
            Prompt = PushPrompt;
            if (press || (readKeys && Pressed())) Begin(car);
        }

        void OnDisable() => Finish();

        void Finish()
        {
            if (Pushing != null) EntryClaims.Release(this);
            Pushing = null;
        }

        static bool Pressed()
        {
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            return (kb != null && kb.gKey.wasPressedThisFrame) || (pad != null && pad.buttonNorth.wasPressedThisFrame);
        }

        /// <summary>Is the car tipped: on its side, its roof or its nose?</summary>
        public static bool Tipped(PlayerCar car) => car != null && car.Model != null && car.Model.up.y < CarEntry.UprightY;

        /// <summary>The nearest tipped, resting car in reach, or null.</summary>
        public PlayerCar Nearest()
        {
            PlayerCar best = null;
            float bestD = float.MaxValue;
            Vector3 feet = transform.position;
            foreach (var car in CarEntry.Cars)
            {
                if (car == null || !car.isActiveAndEnabled || car.Rig == null || car.Data == null || !Tipped(car)) continue;
                var body = car.Rig.Body;
                if (body != null && (body.linearVelocity.magnitude > RestSpeed || body.angularVelocity.magnitude > RestSpin)) continue;
                float d = Gap(car, feet);
                if (d <= Reach && d < bestD) { best = car; bestD = d; }
            }
            return best;
        }

        /// <summary>How far the feet are from the car's footprint on the ground (m, 0 inside it), whichever way it lies.</summary>
        public static float Gap(PlayerCar car, Vector3 feet)
        {
            Vector3 size = car.Data.DimensionsM;
            Vector3 centre = car.Model.TransformPoint(0f, size.y * 0.5f, 0f);
            Vector3 local = car.Model.InverseTransformDirection(feet - centre);
            Vector3 outside = new Vector3(Mathf.Max(0f, Mathf.Abs(local.x) - size.x * 0.5f), Mathf.Max(0f, Mathf.Abs(local.y) - size.y * 0.5f),
                Mathf.Max(0f, Mathf.Abs(local.z) - size.z * 0.5f));
            Vector3 world = car.Model.TransformDirection(outside);
            world.y = 0f; // a car on its side is as tall as it is wide: count the ground distance only
            return world.magnitude;
        }

        /// <summary>Where and how the car will stand: its own heading, level, on the ground under its centre.</summary>
        void Plan(PlayerCar car)
        {
            fromPos = car.Model.position;
            fromRot = car.Model.rotation;
            Vector3 heading = Vector3.ProjectOnPlane(car.Model.forward, Vector3.up);
            // on its nose the roof faces the way it will drive off (pitching back over its wheels), on its tail the other way
            if (heading.sqrMagnitude < 0.04f) heading = Vector3.ProjectOnPlane(car.Model.up * -Mathf.Sign(car.Model.forward.y), Vector3.up);
            if (heading.sqrMagnitude < 1e-6f) heading = Vector3.forward;
            toRot = Quaternion.LookRotation(heading.normalized, Vector3.up);
            Vector3 size = car.Data.DimensionsM;
            Vector3 centre = car.Model.TransformPoint(0f, size.y * 0.5f, 0f);
            toPos = new Vector3(centre.x, Ground(car, centre) + SetDown, centre.z);
        }

        /// <summary>Is there room for the car on its wheels (no wall, post or other car where it will stand; the player and the ground do not count)?</summary>
        bool Room(PlayerCar car)
        {
            Vector3 size = car.Data.DimensionsM;
            Vector3 half = new Vector3(size.x * 0.5f - 0.1f, size.y * 0.5f - 0.2f, size.z * 0.5f - 0.1f);
            Vector3 centre = toPos + toRot * new Vector3(0f, size.y * 0.5f + 0.15f, 0f);
            int n = Physics.OverlapBoxNonAlloc(centre, half, Overlaps, toRot, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = Overlaps[i];
                if (c == null) continue;
                var tr = c.transform;
                if (tr.IsChildOf(car.Model) || tr.IsChildOf(car.transform) || tr.IsChildOf(transform)) continue;
                if (car.Rig.Body != null && c.attachedRigidbody == car.Rig.Body) continue;
                return false;
            }
            return true;
        }

        void Begin(PlayerCar car)
        {
            if (!EntryClaims.Engage(this)) return; // F cannot start a door mid-roll
            Pushing = car;
            t = 0f;
            Plan(car);
            lastAt = fromPos;
            Debug.Log(System.FormattableString.Invariant(
                $"[upright] {car.Data.Id}: up.y {car.Model.up.y:0.00}, from {fromPos.x:0.0},{fromPos.y:0.00},{fromPos.z:0.0} to {toPos.x:0.0},{toPos.y:0.00},{toPos.z:0.0}"));
        }

        void Step(float dt)
        {
            var car = Pushing;
            if (car == null || car.Model == null) { Finish(); return; }
            // the car is placed every frame, so a jump is the floating origin moving the world: move the path with it
            Vector3 shift = car.Model.position - lastAt;
            if (shift.sqrMagnitude > 25f) { fromPos += shift; toPos += shift; }
            t = Mathf.Min(1f, t + dt / Seconds);
            float s = t * t * (3f - 2f * t);
            Vector3 at = Vector3.Lerp(fromPos, toPos, s) + Vector3.up * (Lift * Mathf.Sin(Mathf.PI * s));
            car.Place(at, Quaternion.Slerp(fromRot, toRot, s));
            lastAt = at;
            if (t < 1f) return;
            Finish();
            Righted++;
        }

        /// <summary>The ground's height under a point (the highest hit below it that is not this car or the player), else the point's own height minus half the car.</summary>
        float Ground(PlayerCar car, Vector3 centre)
        {
            int n = Physics.RaycastNonAlloc(centre + Vector3.up * 3f, Vector3.down, Hits, 12f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (h.collider == null) continue;
                if (h.transform.IsChildOf(car.Model) || h.transform.IsChildOf(car.transform) || h.transform.IsChildOf(transform)) continue;
                if (car.Rig.Body != null && h.rigidbody == car.Rig.Body) continue;
                if (h.rigidbody != null && !h.rigidbody.isKinematic) continue; // another loose body (a car, a prop) is not ground
                if (h.point.y > centre.y + 0.3f) continue; // a roof, an awning or a branch over the car is not where it stands
                if (h.point.y > best) best = h.point.y;
            }
            return float.IsNegativeInfinity(best) ? centre.y - (car.Data.DimensionsM).x * 0.5f : best;
        }
    }
}
