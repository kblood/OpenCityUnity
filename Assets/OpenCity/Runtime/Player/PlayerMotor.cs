using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// The on-foot player: a CharacterController moved by camera-relative input with the browser build's tuning
    /// (OpenCity src/game/player.js, player-speeds.js): walk 1.95 m/s, sprint 4.55 m/s (Shift), grip 36 m/s^2 on the ground and
    /// 13 in the air, jump 5.2 m/s with 0.085 s coyote time and a 0.13 s jump buffer, capsule radius 0.34 m and height 1.76 m,
    /// the body yaw easing toward the velocity (1 - exp(-19 dt)) above 0.13 m/s. Added here: a jog (3 m/s, Caps Lock), a
    /// turn in place before moving off when the asked direction is more than 60 degrees from the facing, and ground snapping
    /// down slopes and stairs. Drives the Animator: Speed (m/s), LocoRate (playback rate that keeps planted feet still, from
    /// <see cref="GaitTable"/>), Grounded.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlayerMotor : MonoBehaviour
    {
        public const float Radius = 0.34f, Height = 1.76f;
        public const float GripGround = 36f, GripAir = 13f;
        public const float JumpSpeed = 5.2f, Coyote = 0.085f, JumpBuffer = 0.13f;
        public const float FaceMinSpeed = 0.13f, FaceRate = 19f;
        public const float IdleBelow = 0.15f;      // OpenCity player.js gait: idle under 0.15 m/s
        public const float LookGain = 0.0025f;     // rad per mouse pixel (player.js LOOK_GAIN)
        public const float PitchMin = -0.07f, PitchMax = 0.95f, PitchStart = 0.17f;
        public const float TurnInPlaceAbove = 60f, TurnInPlaceDone = 12f, TurnInPlaceRate = 260f; // degrees, deg/s
        const float SnapDown = 0.45f, AirborneGrace = 0.12f;

        public GaitTable gaits = new GaitTable();
        [Tooltip("Camera yaw in degrees (0 = +Z); the camera reads it.")]
        public float cameraYaw;
        public float cameraPitch = PitchStart;
        /// <summary>When false the motor ignores devices (a cutscene, a test that sets <see cref="Intent"/> itself).</summary>
        public bool readDevices = true;

        public PlayerIntent Intent;
        public Vector3 Velocity { get; private set; }
        public float Yaw { get; private set; }
        public bool Grounded { get; private set; }
        public bool TurningInPlace { get; private set; }
        public float PlanarSpeed => new Vector2(Velocity.x, Velocity.z).magnitude;
        public float LocoRate { get; private set; } = 1f;
        public Animator Animator { get; private set; }
        public CharacterController Controller { get; private set; }
        public readonly PlayerInputReader Input = new PlayerInputReader();

        float sinceGrounded, jumpBuffered = -1f, turnTarget;
        bool jumped;
        static readonly int SpeedId = Animator.StringToHash("Speed"), RateId = Animator.StringToHash("LocoRate"), GroundedId = Animator.StringToHash("Grounded");

        void Awake()
        {
            Controller = GetComponent<CharacterController>();
            Controller.radius = Radius;
            Controller.height = Height;
            Controller.center = new Vector3(0f, Height / 2f, 0f);
            Controller.stepOffset = 0.35f;
            Controller.slopeLimit = 50f;
            Controller.skinWidth = 0.02f;
            Controller.minMoveDistance = 0f;
            Animator = GetComponentInChildren<Animator>();
            Yaw = transform.eulerAngles.y;
            cameraYaw = Yaw;
            Grounded = true;
        }

        /// <summary>Puts the player at a pose (the camera behind it), with no velocity.</summary>
        public void Teleport(Vector3 position, float yawDegrees)
        {
            Controller.enabled = false;
            transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yawDegrees, 0f));
            Controller.enabled = true;
            Yaw = cameraYaw = yawDegrees;
            Velocity = Vector3.zero;
            TurningInPlace = false;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (readDevices) Intent = Input.Read(dt);
            cameraYaw = Mathf.Repeat(cameraYaw + Intent.Look.x * LookGain * Mathf.Rad2Deg, 360f);
            cameraPitch = Mathf.Clamp(cameraPitch - Intent.Look.y * LookGain, PitchMin, PitchMax);

            // Desired planar velocity, camera-relative.
            Quaternion heading = Quaternion.Euler(0f, cameraYaw, 0f);
            Vector3 wish = heading * new Vector3(Intent.Move.x, 0f, Intent.Move.y);
            float wishLen = Mathf.Min(1f, wish.magnitude);
            Vector3 desired = wishLen > 1e-3f ? wish / wish.magnitude * Intent.Speed : Vector3.zero;

            // Turn in place: standing still and asked to go well away from the facing, turn first, then move off.
            Vector3 planar = new Vector3(Velocity.x, 0f, Velocity.z);
            if (Grounded && desired.sqrMagnitude > 0f)
            {
                float wantYaw = Mathf.Atan2(desired.x, desired.z) * Mathf.Rad2Deg;
                float off = Mathf.Abs(Mathf.DeltaAngle(Yaw, wantYaw));
                if (!TurningInPlace && planar.magnitude < 0.3f && off > TurnInPlaceAbove) TurningInPlace = true;
                if (TurningInPlace)
                {
                    turnTarget = wantYaw;
                    if (off <= TurnInPlaceDone) TurningInPlace = false;
                }
            }
            else TurningInPlace = false;
            if (TurningInPlace) desired = Vector3.zero;

            float grip = Grounded ? GripGround : GripAir;
            planar = Vector3.MoveTowards(planar, desired, grip * dt);
            float vy = Velocity.y;

            // Jump: buffered press, coyote time after leaving the ground.
            if (Intent.JumpPressed) jumpBuffered = JumpBuffer;
            else jumpBuffered -= dt;
            if (jumpBuffered > 0f && sinceGrounded <= Coyote && !jumped)
            {
                vy = JumpSpeed;
                jumped = true;
                jumpBuffered = -1f;
                Grounded = false;
                sinceGrounded = Coyote + 1f;
            }
            vy += Physics.gravity.y * dt;
            if (Grounded && vy < 0f) vy = -2f; // keep the capsule pressed to the ground

            Vector3 before = transform.position;
            Controller.Move(new Vector3(planar.x, vy, planar.z) * dt);
            bool hitGround = Controller.isGrounded;
            if (!hitGround && Grounded && !jumped && vy <= 0f) hitGround = Snap();
            if (hitGround)
            {
                if (vy < 0f) vy = 0f;
                sinceGrounded = 0f;
                jumped = false;
            }
            else sinceGrounded += dt;
            Grounded = hitGround || (sinceGrounded < AirborneGrace && !jumped);
            Vector3 moved = (transform.position - before) / dt;
            Velocity = new Vector3(moved.x, hitGround ? 0f : vy, moved.z);

            // Facing.
            float speed = PlanarSpeed;
            if (TurningInPlace)
            {
                float d = Mathf.DeltaAngle(Yaw, turnTarget);
                Yaw += Mathf.Sign(d) * Mathf.Min(Mathf.Abs(d), TurnInPlaceRate * dt);
            }
            else if (speed > FaceMinSpeed)
            {
                float want = Mathf.Atan2(Velocity.x, Velocity.z) * Mathf.Rad2Deg;
                Yaw += Mathf.DeltaAngle(Yaw, want) * (1f - Mathf.Exp(-FaceRate * dt));
            }
            transform.rotation = Quaternion.Euler(0f, Yaw, 0f);

            LocoRate = gaits.Rate(speed);
            if (Animator != null)
            {
                Animator.SetFloat(SpeedId, speed);
                Animator.SetFloat(RateId, LocoRate);
                Animator.SetBool(GroundedId, Grounded);
            }
        }

        /// <summary>Keeps the capsule on the ground walking down a slope or a stair: sweeps it down up to SnapDown.</summary>
        bool Snap()
        {
            var c = Controller;
            Vector3 p = transform.position;
            Vector3 bottom = p + Vector3.up * (c.radius + c.skinWidth);
            if (!Physics.SphereCast(bottom, c.radius, Vector3.down, out var hit, SnapDown, ~(1 << gameObject.layer), QueryTriggerInteraction.Ignore)) return false;
            if (hit.normal.y < Mathf.Cos(c.slopeLimit * Mathf.Deg2Rad)) return false;
            c.Move(Vector3.down * (hit.distance + c.skinWidth));
            return c.isGrounded || hit.distance < 0.05f;
        }
    }
}
