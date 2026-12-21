using System;
using GameSystems.HitReact;
using GameSystems.PlayerState;
using GameSystems.Reactions;
using GameSystems.Traffic;
using OpenCity.Player;
using OpenCity.TwoWheel;
using UnityEngine;

namespace OpenCity.Session
{
    /// <summary>
    /// Lane street-reactions: what knocks the player about on foot. A traffic car that reaches him (<see cref="Met"/>, StreetLife's contact)
    /// makes him stumble when it is slow and throws him down when it is not; a hard landing does the same (<see cref="PlayerMotor.Landed"/>).
    /// The harm goes by the speed (<see cref="BodyKnock"/>, <see cref="HardFall"/>). Thrown down he tumbles, lies and gets up by
    /// <see cref="BikeRider.KnockDown"/>, with the controls held (he can look round); a car cannot hit him again until he has been
    /// up for <see cref="UpGrace"/> s. Traffic brakes for him as it always did: he is only hit when it cannot stop, or it noses into him.
    /// </summary>
    [DefaultExecutionOrder(480)] // the stumble leans the body after the Animator and FootIK, before the guns and the cuffs
    public sealed class PlayerKnock : MonoBehaviour
    {
        /// <summary>Seconds without another hit after a stumble, and after he is up again.</summary>
        public const float StumbleGrace = 1f, UpGrace = 1.5f;
        /// <summary>The stumble: the body's lean spring (Hz, damping, most rad), its kick (rad/s) and the shove's fade (s).</summary>
        public const float LeanHz = 1.7f, LeanDamping = 0.45f, LeanMost = 0.42f, LeanKick = 7f, ShoveFade = 0.16f;

        public PlayerMotor Motor;
        public Vitals Vitals;
        public ImpactFeedback Feel;
        /// <summary>He can be hit now: on foot, alive, not in an officer's hands nor in a shop.</summary>
        public Func<bool> CanFall = () => true;
        /// <summary>The controls are held already, hold or free them, and may be given back when he is up (null: not used).</summary>
        public Func<bool> Held;
        public Action<bool> Hold;
        public Func<bool> MayFree = () => true;

        /// <summary>A car hit him: its id, where it was (engine) and how hard.</summary>
        public event Action<string, Vector3, KnockLevel> HitByCar;

        public BikeRider Rider { get; private set; }
        /// <summary>Knocked down: tumbling, lying or getting up.</summary>
        public bool Down => Rider != null && Rider.Knocked;
        public int Stumbles { get; private set; }
        public int Falls { get; private set; }
        public Knock Last { get; private set; }
        public float LastLanding { get; private set; }
        /// <summary>How far the stumble leans him now (degrees).</summary>
        public float LeanDeg => (float)lean.Length * Mathf.Rad2Deg;

        readonly Spring3 lean = new Spring3();
        Vector3 shove;
        float safeUntil = float.NegativeInfinity, yaw;
        bool wasDown, mine, reads;
        PlayerMotor heard;

        void Start() => Listen();

        void Listen()
        {
            if (heard == Motor) return;
            if (heard != null) heard.Landed -= OnLanded;
            heard = Motor;
            if (heard != null) heard.Landed += OnLanded;
        }

        void OnDestroy()
        {
            if (heard != null) heard.Landed -= OnLanded;
            if (Rider != null) Rider.PhaseChanged -= OnPhase;
        }

        bool Free => Motor != null && !Down && Time.time >= safeUntil && (CanFall == null || CanFall());

        /// <summary>A traffic car's box reached him; (nx, nz) points from the car to him (browser frame).</summary>
        public void Met(TrafficCar car, double nx, double nz)
        {
            if (car == null || !Free) return;
            double vx = Math.Sin(car.Pose.Yaw) * car.Speed, vz = Math.Cos(car.Pose.Yaw) * car.Speed;
            Vector3 me = Motor.Velocity, at = Motor.transform.position;
            Vector3 from = at - new Vector3((float)-nx, 0f, (float)nz) * 2f; // the side it came from
            Hit(car.Id, vx, vz, -me.x, me.z, nx, nz, from);
        }

        /// <summary>The same by numbers (browser frame, m/s): the level it came to.</summary>
        public KnockLevel Hit(string id, double carX, double carZ, double meX, double meZ, double nx, double nz, Vector3 from)
        {
            if (!Free) return KnockLevel.None;
            var k = BodyKnock.Meet(carX, carZ, meX, meZ, nx, nz);
            if (k.Level == KnockLevel.None) return k.Level;
            Last = k;
            var push = new Vector3((float)-k.PushX, (float)k.Up, (float)k.PushZ);
            Feel?.Hit(ImpactCause.Car, k.Damage, from);
            var level = Go(k.Level, push);
            Debug.Log(FormattableString.Invariant($"[knock] {id} met the player at {k.Closing:0.0} m/s: {level}, {k.Damage:0} damage"));
            HitByCar?.Invoke(id, from, level);
            Vitals?.Damage(k.Damage, "traffic"); // last: zero health takes the body over
            return level;
        }

        void OnLanded(float speed)
        {
            LastLanding = speed;
            var level = HardFall.Level(speed);
            if (level == KnockLevel.None || Motor == null || Down || CanFall != null && !CanFall()) return;
            double damage = HardFall.Damage(speed);
            Vector3 flat = Vector3.ProjectOnPlane(Motor.Velocity, Vector3.up);
            Feel?.Hit(ImpactCause.Fall, Math.Max(damage, 1));
            level = Go(level, flat * 0.7f + Motor.transform.forward * 0.6f);
            Debug.Log(FormattableString.Invariant($"[knock] landed at {speed:0.0} m/s: {level}, {damage:0} damage"));
            if (damage > 0) Vitals?.Damage(damage, "fall");
        }

        KnockLevel Go(KnockLevel level, Vector3 push)
        {
            if (level == KnockLevel.Fall)
            {
                if (Rider == null)
                {
                    Rider = Motor.TryGetComponent(out BikeRider r) ? r : Motor.gameObject.AddComponent<BikeRider>();
                    Rider.PhaseChanged += OnPhase;
                }
                yaw = Motor.cameraYaw;
                reads = Motor.readDevices;
                if (Rider.KnockDown(push))
                {
                    Falls++;
                    wasDown = true;
                    lean.Clear();
                    shove = Vector3.zero;
                    Take();
                    return level;
                }
                Debug.LogWarning("[knock] no fall: " + Rider.Problem);
            }
            Stumbles++;
            safeUntil = Time.time + StumbleGrace;
            Vector3 flat = Vector3.ProjectOnPlane(push, Vector3.up);
            Vector3 dir = flat.sqrMagnitude > 1e-4f ? flat.normalized : Motor.transform.forward;
            shove = Vector3.ClampMagnitude(flat, 3f);
            lean.Kick(dir.x * LeanKick, 0, dir.z * LeanKick);
            return KnockLevel.Stumble;
        }

        // the hand-over turns him the way he got up; the camera keeps the way the player looks
        void OnPhase(BikeRider rider, BikeRider.Phase was, BikeRider.Phase now)
        {
            if (rider.Knocked && now == BikeRider.Phase.HandingBack) Motor.cameraYaw = yaw;
        }

        void Take()
        {
            if (Hold == null || Held == null || Held()) return;
            Hold(true);
            mine = true;
        }

        void Update()
        {
            Listen();
            if (Time.timeScale <= 0f || Motor == null) return;
            if (Down)
            {
                Take(); // the pause menu gave the controls back
                if (reads)
                {
                    // he lies there and still looks round
                    Vector2 look = Motor.Input.Read(Time.deltaTime).Look;
                    yaw = Mathf.Repeat(yaw + look.x * PlayerMotor.LookGain * Mathf.Rad2Deg, 360f);
                    Motor.cameraYaw = yaw;
                    Motor.cameraPitch = Mathf.Clamp(Motor.cameraPitch - look.y * PlayerMotor.LookGain, PlayerMotor.PitchMin, PlayerMotor.PitchMax);
                }
                return;
            }
            if (wasDown)
            {
                wasDown = false;
                safeUntil = Time.time + UpGrace;
                if (mine && (MayFree == null || MayFree())) Hold(false);
                mine = false;
            }
            if (shove.sqrMagnitude > 0.01f)
            {
                if (Motor.enabled && Motor.Controller.enabled) Motor.Controller.Move(shove * Time.deltaTime);
                shove *= Mathf.Exp(-Time.deltaTime / ShoveFade);
            }
            else shove = Vector3.zero;
        }

        /// <summary>Zero health while he is down: limp from the pose and the speed he has. False when he is not down (he falls on foot).</summary>
        public bool Die(OpenCity.Combat.PlayerDeathPose pose, PlayerCamera follow)
        {
            if (!Down || pose == null) return false;
            if (!pose.Throw(Rider.CrashVelocity, Vector3.zero, null, follow)) return false;
            Rider.LetGo();
            return true;
        }

        void LateUpdate()
        {
            if (lean.Resting()) { lean.Clear(); return; }
            lean.Step(Time.deltaTime, LeanHz, LeanDamping, LeanMost);
            var anim = Motor != null && Motor.enabled ? Motor.Animator : null;
            if (anim == null || !anim.enabled || !anim.isHuman) return;
            var way = new Vector3((float)lean.X, 0f, (float)lean.Z);
            float angle = way.magnitude * Mathf.Rad2Deg;
            if (angle < 0.05f) return;
            Vector3 axis = Vector3.Cross(Vector3.up, way).normalized;
            Turn(anim, HumanBodyBones.Spine, axis, angle * 0.55f);
            Turn(anim, HumanBodyBones.Chest, axis, angle * 0.45f);
            Turn(anim, HumanBodyBones.Head, axis, angle * -0.5f); // the eyes stay up
        }

        static void Turn(Animator anim, HumanBodyBones bone, Vector3 axis, float degrees)
        {
            var t = anim.GetBoneTransform(bone);
            if (t != null) t.rotation = Quaternion.AngleAxis(degrees, axis) * t.rotation;
        }
    }
}
