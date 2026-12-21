using UnityEngine;

namespace OpenCity.Player
{
    /// <summary>
    /// The on-foot player: a CharacterController moved by camera-relative input with the browser build's tuning
    /// (OpenCity src/game/player.js, player-speeds.js): walk 1.95 m/s, sprint 4.55 m/s (Shift), grip 36 m/s^2 on the ground and
    /// 13 in the air, jump 5.2 m/s with 0.085 s coyote time and a 0.13 s jump buffer, capsule radius 0.34 m and height 1.76 m,
    /// the body yaw easing toward the velocity (1 - exp(-19 dt)) above 0.13 m/s. Added here: a jog (3 m/s, Caps Lock), a
    /// turn in place before moving off when the asked direction is more than 60 degrees from the facing, and ground snapping
    /// down slopes and stairs, and a stair gait: when <see cref="Stairs"/> finds a flight on the way (two or more risers in a
    /// row), the player slows over the last metre before it to the speed at which the gait's cadence takes one tread per
    /// step (two when sprinting), and FootIK puts each foot on a tread. Drives the Animator: Speed (m/s of the flat gait
    /// the animation shows; on stairs the gait asked for, not the slower ground speed), LocoRate (playback rate that keeps
    /// planted feet still, from <see cref="GaitTable"/>; on stairs the rate that steps tread by tread), Grounded.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlayerMotor : MonoBehaviour, ILocomotionBody
    {
        public const float Radius = 0.34f, Height = 1.76f;
        public const float GripGround = 36f, GripAir = 13f;
        public const float JumpSpeed = 5.2f, Coyote = 0.085f, JumpBuffer = 0.13f;
        public const float FaceMinSpeed = 0.13f, FaceRate = 19f;
        public const float IdleBelow = 0.15f;      // OpenCity player.js gait: idle under 0.15 m/s
        public const float LookGain = 0.0025f;     // rad per mouse pixel (player.js LOOK_GAIN)
        public const float PitchMin = -0.07f, PitchMax = 0.95f, PitchStart = 0.17f;
        public const float TurnInPlaceAbove = 60f, TurnInPlaceDone = 12f, TurnInPlaceRate = 260f; // degrees, deg/s
        /// <summary>A turn asked for with <see cref="PlayerIntent.Face"/>: done this near (degrees), and how fast (deg/s, easing
        /// out over the last degrees).</summary>
        public const float FaceDone = 1.5f, FaceTurnRate = 200f, FaceTurnEase = 7f;
        const float SnapDown = 0.45f, AirborneGrace = 0.12f;

        public GaitTable gaits = new GaitTable();
        [Tooltip("Slow down on stairs so each step takes one tread (two sprinting); FootIK places the feet on the treads.")]
        public bool stairGait = true;
        [Tooltip("Playback rate of the gait on stairs; the speed follows from it and the tread depth.")]
        public float stairRate = 0.82f;
        [Tooltip("The stair gait is full this far before the first riser (m) and fades in over stairRamp before that.")]
        public float stairApproach = 0.35f, stairRamp = 0.8f;
        [Tooltip("The stair gait holds until the body is this far past the last riser (m), then fades over 0.3 m.")]
        public float stairExit = 0.45f;
        [Tooltip("Walking across a flight more than this far off its direction (degrees) is no stair gait.")]
        public float stairMaxAngle = 50f;
        [Tooltip("Walking down a flight, step-to (each foot one tread, the trailing foot landing beside the leading one, half the speed) instead of foot over foot (each foot two treads, one tread per step). People step-to when cautious; off by default, kept to compare the two.")]
        public bool stairDownStepTo;
        [Tooltip("Up a slope the walk slows by this much per unit of grade (rise over run along the way), down one by slopeDownSlow: the blend tree then takes the shorter, slower step of the slower gait, as people do on a slope. 15 degrees up (grade 0.27) is about 21% slower, 25 degrees down (grade 0.47) about 47% (about walk_slow, the shortest step the gaits have). Down the stub's 25 degree ramp at 0.3 per grade the steps were 0.75 m, the feet 0.35 m apart in height, so the hips dropped 25 cm at every footfall and the rear leg folded to half its length.")]
        public float slopeUpSlow = 0.8f, slopeDownSlow = 1.0f;
        [Tooltip("On a slope the steps are also shortened, by this much per unit of grade up (slopeDownStride down), and the walk plays faster to match, so the feet keep pace with the ground (FootIK puts each foot that much nearer the body along the way): people take short quick steps on a steep slope. 15 degrees up is 0.85 of the step, 25 degrees down 0.7. Down the stub's 25 degree ramp the slowest gait's 0.61 m step put the feet 0.28 m apart in height, and the rear knee folded past a right angle at every footfall.")]
        public float slopeUpStride = 0.55f, slopeDownStride = 0.65f;
        [Tooltip("Grades past this count as this (a ramp steeper than the slope limit is a wall).")]
        public float slopeMaxGrade = 0.7f;
        [Tooltip("Camera yaw in degrees (0 = +Z); the camera reads it.")]
        public float cameraYaw;
        public float cameraPitch = PitchStart;
        /// <summary>When false the motor ignores devices (a cutscene, a test that sets <see cref="Intent"/> itself).</summary>
        public bool readDevices = true;
        /// <summary>Lane aim-weapons: aiming. The body turns to the camera's yaw (it strafes instead of turning to the way it walks),
        /// never turns in place first, and walks no faster than <see cref="aimSpeedCap"/>.</summary>
        public bool aimFacing;
        /// <summary>The fastest ground speed while aiming (m/s).</summary>
        public float aimSpeedCap = PlayerInputReader.JogSpeed;
        /// <summary>The lowest camera pitch (radians; negative looks up). The weapons lower it while aiming, toward
        /// <see cref="AimPitchMin"/>.</summary>
        [System.NonSerialized] public float pitchMin = PitchMin;
        public const float AimPitchMin = -0.55f;

        public PlayerIntent Intent;

        /// <summary>Bodies the player's capsule may not walk into that are no colliders (the crowd's walkers, lane U7b).</summary>
        public interface IBlockers
        {
            /// <summary>Cuts the flat <paramref name="step"/> from <paramref name="from"/> (engine frame) so the capsule slides
            /// round the bodies instead of into them.</summary>
            void Clip(Vector3 from, ref Vector3 step);
        }

        /// <summary>The crowd director while a crowd is up (null: nothing but colliders blocks the player).</summary>
        public static IBlockers Blockers;

        public Vector3 Velocity { get; private set; }
        public float Yaw { get; private set; }
        public bool Grounded { get; private set; }
        public bool TurningInPlace { get; private set; }
        public float PlanarSpeed => new Vector2(Velocity.x, Velocity.z).magnitude;
        /// <summary>
        /// The planar velocity asked for this frame, no longer than the one the capsule made: steady where the controller's
        /// step-up makes one frame's move jump (a stair riser), zero against a wall. The animation and FootIK's step
        /// planning read this.
        /// </summary>
        public Vector3 WalkVelocity { get; private set; }
        public float LocoRate { get; private set; } = 1f;
        /// <summary>The Animator's Speed: the flat gait the animation shows (on stairs faster than the ground speed).</summary>
        public float AnimSpeed { get; private set; }
        /// <summary>Steps in the ground on the way (probed along the heading).</summary>
        public readonly StairSense Stairs = new StairSense();
        StairSense ILocomotionBody.Stairs => Stairs;
        GaitTable ILocomotionBody.Gaits => gaits;
        /// <summary>0 away from stairs, 1 on a flight (the stair gait), in between on the approach and the way off.</summary>
        public float StairWeight { get; private set; }
        /// <summary>Treads per step of the stair gait (1, or 2 sprinting).</summary>
        public int StairTreadsPerStep { get; private set; } = 1;
        /// <summary>Walking down a flight step-to (<see cref="stairDownStepTo"/>): each foot moves one tread, so a step takes
        /// half a tread of ground.</summary>
        public bool StairStepTo { get; private set; }
        float StairTreadsPerFootfall => StairStepTo ? 0.5f : StairTreadsPerStep;
        /// <summary>Ground speed over blend speed on stairs (1 off them).</summary>
        public float StairScale { get; private set; } = 1f;
        /// <summary>Speed factor on a slope (1 on the level): the walk asked for times this is the gait walked.</summary>
        public float SlopeScale { get; private set; } = 1f;
        float strideAsked = 1f; // PlayerIntent.Stride, eased
        /// <summary>Step length over the gait's: on a slope, or as short as PlayerIntent.Stride asks (1 on the level and on
        /// flights); LocoRate is over it.</summary>
        public float StrideScale { get; private set; } = 1f;
        /// <summary>Grade of the ground under the capsule along the way (rise over run, positive uphill), eased.</summary>
        public float Grade { get; private set; }
        public Animator Animator { get; private set; }
        public CharacterController Controller { get; private set; }
        public readonly PlayerInputReader Input = new PlayerInputReader();

        /// <summary>He came down on something after being in the air, at this many m/s (lane street-reactions; a hop off a kerb is none:
        /// from <see cref="LandedFrom"/>).</summary>
        public event System.Action<float> Landed;
        public const float LandedFrom = 4f;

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
            // A character: street decals (road markings) leave it alone (RenderLayers).
            OpenCity.Tiers.RenderLayers.Add(gameObject, OpenCity.Tiers.RenderLayers.Characters);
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
            Velocity = WalkVelocity = Vector3.zero;
            TurningInPlace = false;
        }

        /// <summary>No velocity of his own (his body is taken over: knocked down).</summary>
        public void Still() => Velocity = WalkVelocity = Vector3.zero;

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (readDevices) Intent = Input.Read(dt);
            cameraYaw = Mathf.Repeat(cameraYaw + Intent.Look.x * LookGain * Mathf.Rad2Deg, 360f);
            cameraPitch = Mathf.Clamp(cameraPitch - Intent.Look.y * LookGain, Mathf.Min(pitchMin, PitchMax), PitchMax);

            // Desired planar velocity, camera-relative.
            Quaternion heading = Quaternion.Euler(0f, cameraYaw, 0f);
            Vector3 wish = heading * new Vector3(Intent.Move.x, 0f, Intent.Move.y);
            float wishLen = Mathf.Min(1f, wish.magnitude);
            Vector3 desired = wishLen > 1e-3f ? wish / wish.magnitude * (aimFacing ? Mathf.Min(Intent.Speed, aimSpeedCap) : Intent.Speed) : Vector3.zero;

            // Stairs ahead (or under): slow to the stair gait's speed, one tread per step.
            Vector3 way = desired.sqrMagnitude > 1e-4f ? desired : new Vector3(Velocity.x, 0f, Velocity.z);
            if (way.sqrMagnitude < 0.01f) way = transform.forward;
            if (stairGait)
            {
                Stairs.Update(transform.position, way, dt);
                StairWeight = StairWeightOn(transform.position, way);
            }
            else StairWeight = 0f;
            if (StairWeight > 0f && Intent.Speed > 0f)
            {
                StairTreadsPerStep = Intent.Speed > PlayerInputReader.JogSpeed + 0.5f ? 2 : 1;
                StairStepTo = stairDownStepTo && StairTreadsPerStep == 1 && Stairs.Rise * Vector3.Dot(way.normalized, Stairs.Dir) < 0f;
                float stairSpeed = 2f * StairTreadsPerFootfall * StairRunAlong(way) * stairRate / gaits.Duration(Intent.Speed);
                StairScale = Mathf.Lerp(1f, Mathf.Min(1f, stairSpeed / Intent.Speed), StairWeight);
            }
            else if (StairWeight <= 0f) { StairScale = 1f; StairStepTo = false; }
            desired *= StairScale;

            // Slopes: slower, so the gait is the shorter step of a slower walk (not the flat stride lunging up a ramp).
            float grade = StairWeight > 0f ? 0f : GradeAlong(way);
            Grade = Mathf.MoveTowards(Grade, grade, dt * 1.5f);
            float slopeWant = Grade >= 0f ? 1f - slopeUpSlow * Mathf.Min(Grade, slopeMaxGrade) : 1f - slopeDownSlow * Mathf.Min(-Grade, slopeMaxGrade);
            SlopeScale = Mathf.Clamp(slopeWant, 0.3f, 1f);
            StrideScale = Mathf.Clamp(1f - (Grade >= 0f ? slopeUpStride : slopeDownStride) * Mathf.Min(Mathf.Abs(Grade), slopeMaxGrade), 0.5f, 1f);
            strideAsked = Mathf.MoveTowards(strideAsked, Intent.Stride > 0f ? Mathf.Clamp(Intent.Stride, 0.4f, 1f) : 1f, dt * 2f);
            StrideScale = Mathf.Min(StrideScale, strideAsked);
            desired *= SlopeScale;

            // Turn in place: standing still and asked to go well away from the facing, turn first, then move off.
            Vector3 planar = new Vector3(Velocity.x, 0f, Velocity.z);
            if (aimFacing) TurningInPlace = false;
            else if (Grounded && desired.sqrMagnitude > 0f)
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
            else if (Grounded && Intent.Face.HasValue)
            {
                turnTarget = Intent.Face.Value;
                TurningInPlace = planar.magnitude < 0.3f && Mathf.Abs(Mathf.DeltaAngle(Yaw, turnTarget)) > FaceDone;
            }
            // Let go mid-turn: finish the turn to the heading last asked for, as the browser's player does (a tap of S turns
            // it round). Without this a short tap left the player facing sideways.
            else if (Grounded && TurningInPlace) TurningInPlace = Mathf.Abs(Mathf.DeltaAngle(Yaw, turnTarget)) > 0.5f;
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
            Vector3 move = new Vector3(planar.x, vy, planar.z) * dt;
            if (Blockers != null)
            {
                Vector3 flat = new Vector3(move.x, 0f, move.z);
                Blockers.Clip(before, ref flat);
                move.x = flat.x;
                move.z = flat.z;
            }
            Controller.Move(move);
            bool hitGround = Controller.isGrounded;
            if (!hitGround && Grounded && !jumped && vy <= 0f) hitGround = Snap();
            float landed = 0f;
            if (hitGround)
            {
                if (vy < -LandedFrom && !Grounded) landed = -vy;
                if (vy < 0f) vy = 0f;
                sinceGrounded = 0f;
                jumped = false;
            }
            else sinceGrounded += dt;
            Grounded = hitGround || (sinceGrounded < AirborneGrace && !jumped);
            Vector3 moved = (transform.position - before) / dt;
            // pushed out of something (a bike, a car) the capsule may jump a few cm: no momentum of the player's own
            float went = new Vector2(moved.x, moved.z).magnitude, asked = planar.magnitude;
            if (went > asked) { float k = asked / went; moved.x *= k; moved.z *= k; }
            Velocity = new Vector3(moved.x, hitGround ? 0f : vy, moved.z);
            WalkVelocity = planar.sqrMagnitude > 1e-8f ? planar.normalized * Mathf.Min(planar.magnitude, PlanarSpeed) : Vector3.zero;

            // Facing.
            float speed = PlanarSpeed;
            if (aimFacing) Yaw += Mathf.DeltaAngle(Yaw, cameraYaw) * (1f - Mathf.Exp(-FaceRate * dt));
            else if (TurningInPlace)
            {
                float d = Mathf.DeltaAngle(Yaw, turnTarget);
                float rate = Intent.Face.HasValue ? Mathf.Clamp(Mathf.Abs(d) * FaceTurnEase, 25f, FaceTurnRate) : TurnInPlaceRate;
                Yaw += Mathf.Sign(d) * Mathf.Min(Mathf.Abs(d), rate * dt);
            }
            else if (speed > FaceMinSpeed)
            {
                float want = Mathf.Atan2(Velocity.x, Velocity.z) * Mathf.Rad2Deg;
                Yaw += Mathf.DeltaAngle(Yaw, want) * (1f - Mathf.Exp(-FaceRate * dt));
            }
            transform.rotation = Quaternion.Euler(0f, Yaw, 0f);

            float walk = WalkVelocity.magnitude;
            // A wall, a car or a bike stops the capsule within a frame: the gait eases off as fast as the feet grip, it does not
            // switch from walking to standing (the hips jumped up to 4.5 cm). Walking free it changes no faster than that anyway.
            float gait = walk / StairScale;
            AnimSpeed = StairWeight > 0f ? gait : Mathf.MoveTowards(AnimSpeed, gait, GripGround * dt);
            LocoRate = gaits.Rate(AnimSpeed) / StrideScale; // shorter steps on a slope, played faster to keep pace
            if (StairWeight > 0f && StairScale < 1f && AnimSpeed > IdleBelow)
            {
                // The rate at which each step (half a cycle) takes StairTreadsPerStep treads at this ground speed.
                float stairRateNow = gaits.Duration(AnimSpeed) * walk / (2f * StairTreadsPerFootfall * StairRunAlong(transform.forward));

                LocoRate = Mathf.Clamp(Mathf.Lerp(LocoRate, stairRateNow, StairWeight), gaits.minRate, gaits.maxRate);
            }
            if (Animator != null)
            {
                Animator.SetFloat(SpeedId, AnimSpeed);
                Animator.SetFloat(RateId, LocoRate);
                Animator.SetBool(GroundedId, Grounded);
            }
            if (landed > 0f) Landed?.Invoke(landed); // last: a listener may take the body over (a hard fall)
        }

        /// <summary>How much of the stair gait applies at <paramref name="root"/> going along <paramref name="way"/>.</summary>
        float StairWeightOn(Vector3 root, Vector3 way)
        {
            if (!Stairs.HasFlight) return 0f;
            way.y = 0f;
            way.Normalize();
            float along = Vector3.Dot(way, Stairs.Dir);
            float s = Stairs.S(root), first = Stairs.EdgeS(0), last = Stairs.EdgeS(Stairs.Flight.Count - 1);
            bool on = s >= first && s <= last;
            if (Mathf.Abs(along) < Mathf.Cos(stairMaxAngle * Mathf.Deg2Rad)) return on ? 1f : 0f;
            float ahead = along > 0f ? first - s : s - last; // > 0: not on it yet
            float past = along > 0f ? s - last : first - s;  // > 0: off it
            float w = 1f;
            if (ahead > 0f) w = 1f - Mathf.Clamp01((ahead / Mathf.Abs(along) - stairApproach) / stairRamp);
            if (past > 0f) w = Mathf.Min(w, 1f - Mathf.Clamp01((past - stairExit) / 0.3f));
            return w;
        }

        /// <summary>Grade (rise over run) of the ground under the capsule along <paramref name="way"/>; 0 without ground, on a
        /// step edge or a face steeper than the slope limit.</summary>
        float GradeAlong(Vector3 way)
        {
            way.y = 0f;
            if (way.sqrMagnitude < 1e-6f) return 0f;
            way.Normalize();
            var origin = transform.position + Vector3.up * 0.5f;
            if (!Physics.Raycast(origin, Vector3.down, out var hit, 1.2f, ~(1 << 2 | 1 << 8 | OpenCity.Tiers.PhysicsLayers.StreetSolidMask), QueryTriggerInteraction.Ignore)) return 0f; // not Ignore Raycast (the player) nor a vehicle
            var n = hit.normal;
            if (n.y < Mathf.Cos(Controller.slopeLimit * Mathf.Deg2Rad)) return 0f;
            return -(n.x * way.x + n.z * way.z) / n.y;
        }

        /// <summary>Tread depth along <paramref name="way"/> (deeper walking at an angle to the flight).</summary>
        float StairRunAlong(Vector3 way)
        {
            way.y = 0f;
            float c = Mathf.Abs(Vector3.Dot(way.normalized, Stairs.Dir));
            float run = Stairs.HasFlight ? Stairs.Run : 0.28f;
            return Mathf.Clamp(run, 0.18f, 0.6f) / Mathf.Max(0.6f, c);
        }

        /// <summary>Keeps the capsule on the ground walking down a slope or a stair: sweeps it down up to SnapDown.</summary>
        bool Snap()
        {
            var c = Controller;
            Vector3 p = transform.position;
            Vector3 bottom = p + Vector3.up * (c.radius + c.skinWidth);
            if (!Physics.SphereCast(bottom, c.radius, Vector3.down, out var hit, SnapDown, ~(1 << gameObject.layer | OpenCity.Tiers.PhysicsLayers.StreetSolidMask), QueryTriggerInteraction.Ignore)) return false;
            if (hit.normal.y < Mathf.Cos(c.slopeLimit * Mathf.Deg2Rad)) return false;
            c.Move(Vector3.down * (hit.distance + c.skinWidth));
            return c.isGrounded || hit.distance < 0.05f;
        }
    }
}
