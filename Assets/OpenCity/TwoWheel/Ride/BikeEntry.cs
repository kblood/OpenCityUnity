using System;
using OpenCity.City;
using OpenCity.Player;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.TwoWheel.Ride
{
    /// <summary>
    /// Getting on and off the bikes with F (gamepad West), on the player's root beside the PlayerMotor. On foot it finds the nearest
    /// bike within <see cref="Reach"/> and offers it to <see cref="EntryClaims"/> (the nearest vehicle of any kind wins the press).
    /// F walks the player round the bike to the spec's entry point with the motor's own gait, turns it to the bike's heading, and
    /// swings it on; a bike lying on its side is picked up first. Riding, F below 1.5 m/s gets off. Pressing a move key anew while walking to
    /// the bike calls it off. A crash throws the player, who gets up and is on foot again.
    ///
    /// It also hands the camera between PlayerCamera and BikeChaseCamera (blended) and passes the floating origin's shifts to the bikes and
    /// the rider. The player's root moves with the bike, so whatever follows the player (origin, streamer, crowd) needs no change.
    /// Cars: <see cref="CarEntry"/> is the other side of <see cref="EntryClaims"/>.
    /// </summary>
    [DefaultExecutionOrder(-180)] // after the bikes' Update (-190, this frame's BikeIntent), before the motor's
    public sealed class BikeEntry : MonoBehaviour
    {
        public enum Phase { OnFoot, Walking, Aligning, Mounting, Riding, Dismounting, Thrown }

        /// <summary>From the player to the line between the bike's axles (m).</summary>
        public const float Reach = 2f;
        const float WalkTimeout = 8f, AlignTimeout = 1.4f, CornerX = 0.85f, CornerZ = 0.5f, BoxX = 0.5f, BoxZ = 0.3f;

        public Camera cam;
        public bool readKeys = true;

        public Phase State { get; private set; }
        public PlayerBike Bike { get; private set; }
        public PlayerMotor Motor { get; private set; }
        public BikeChaseCamera RideCamera { get; private set; }
        public PlayerCamera FootCamera { get; private set; }
        public BikeRider Rider => (Bike?.Seam as BikeRiderAdapter)?.Rider;
        /// <summary>Why the last press did nothing (null when it worked).</summary>
        public string Problem { get; private set; }
        /// <summary>The bike under the player, null when it gets off or is thrown.</summary>
        public event Action<PlayerBike> RiddenChanged;

        bool press, released, moverOwn;
        float stateTime, bestDistance, progressTime;
        FloatingOrigin origin;
        BikeRider hooked;
        // camera blend
        Vector3 fromPosition, anchor;
        Quaternion fromRotation, fromAim;
        float fromFov, fromYaw, fromPitch, fromRadius, blend = 1f, blendSeconds = 0.8f;
        bool fromMoves, fromFresh;
        const float OrbitHeight = 1.1f;

        void Awake() => Motor = GetComponent<PlayerMotor>();

        void Start()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null) return;
            FootCamera = cam.GetComponent<PlayerCamera>();
            if (!cam.TryGetComponent(out BikeChaseCamera ride)) ride = cam.gameObject.AddComponent<BikeChaseCamera>();
            RideCamera = ride;
            RideCamera.enabled = false;
            if (!cam.TryGetComponent(out BikeEntryCamera after)) after = cam.gameObject.AddComponent<BikeEntryCamera>();
            after.entry = this;
        }

        void OnDisable()
        {
            EntryClaims.Release(this);
            if (noSteps && Motor != null) Motor.Controller.stepOffset = stepOwn;
            noSteps = false;
            if (origin != null) origin.Shifted -= OnShift;
            origin = null;
        }

        /// <summary>As pressing F.</summary>
        public void Press() => press = true;

        /// <summary>F or pad X this frame. <paramref name="onFoot"/>: X with LT held is the reload, not the bike (PadRules); on the bike
        /// LT is the brake and X still gets off.</summary>
        bool Pressed(bool onFoot)
        {
            if (!readKeys) return false;
            var kb = Keyboard.current;
            var pad = Gamepad.current;
            return (kb != null && kb.fKey.wasPressedThisFrame) || (onFoot ? PadRules.FootX(pad) : pad != null && pad.buttonWest.wasPressedThisFrame);
        }

        bool noSteps; // standing over the fallen bike: its bars and wheels are no stairs
        float stepOwn;

        void Go(Phase next)
        {
            State = next;
            stateTime = 0f;
        }

        void Update()
        {
            if (origin == null && FloatingOrigin.Active != null)
            {
                origin = FloatingOrigin.Active;
                origin.Shifted += OnShift;
            }
            float dt = Time.deltaTime;
            stateTime += dt;
            bool beside = false;
            foreach (var bike in PlayerBike.All) beside |= bike.GuardFallen(Motor.Controller);
            if (beside != noSteps)
            {
                noSteps = beside;
                if (beside) { stepOwn = Motor.Controller.stepOffset; Motor.Controller.stepOffset = 0.02f; }
                else Motor.Controller.stepOffset = stepOwn;
            }
            bool f = press || Pressed(State == Phase.OnFoot);
            press = false;
            switch (State)
            {
                case Phase.OnFoot: OnFoot(f); break;
                case Phase.Walking: Walk(dt, f); break;
                case Phase.Aligning: Align(dt); break;
                case Phase.Mounting:
                    if (Bike == null) { BackOnFoot(); break; }
                    if (!Bike.Seam.Busy) Go(Phase.Riding);
                    break;
                case Phase.Riding:
                    if (Bike == null || !Bike.Ridden) { BackOnFoot(); break; }
                    if (Bike.Crashed) { Thrown(); break; }
                    if (f) GetOff();
                    break;
                case Phase.Dismounting:
                    if (Bike == null || !Bike.Ridden)
                    {
                        float yaw = Bike != null ? Bike.transform.eulerAngles.y : Motor.Yaw;
                        Motor.cameraYaw = yaw;
                        ToFootCamera(0.8f, false);
                        BackOnFoot();
                    }
                    break;
                case Phase.Thrown:
                    if (Bike == null || !Bike.Seam.Busy) BackOnFoot();
                    break;
            }
        }

        // ------------------------------------------------------------------------------------------------- on foot

        void OnFoot(bool f)
        {
            if (EntryClaims.Engaged != null && EntryClaims.Engaged != (object)this) return;
            if (!Motor.enabled || !Motor.Grounded) return;
            var best = Nearest(out float metres);
            if (best != null) EntryClaims.Offer(this, EntryClaims.Score(metres, transform.position, transform.forward, best.transform.position, EntryClaims.BikeYield));
            if (!f) return;
            if (best == null) return;
            if (!EntryClaims.Wins(this) || !EntryClaims.Engage(this)) { Problem = "another vehicle is nearer"; return; }
            Problem = null;
            Bike = best;
            moverOwn = Motor.readDevices;
            Motor.readDevices = false;
            released = false;
            bestDistance = float.PositiveInfinity;
            progressTime = 0f;
            Go(Phase.Walking);
        }

        /// <summary>The nearest bike the player could get on, and how far it is (the nearer of its entry point and its body).</summary>
        public PlayerBike Nearest(out float metres)
        {
            metres = float.PositiveInfinity;
            PlayerBike best = null;
            Vector3 p = transform.position;
            foreach (var bike in PlayerBike.All)
            {
                if (bike.Ridden || bike.Lifting || Mathf.Abs(bike.transform.position.y - p.y) > 1.3f) continue;
                float body = BodyDistance(bike, p);
                if (body > Reach) continue;
                float d = Mathf.Min(body, Flat(bike.EntryWorld() - p).magnitude);
                if (d >= metres) continue;
                Vector3 chest = p + Vector3.up * 1.1f, to = bike.transform.position + Vector3.up * 0.6f;
                if (Physics.Linecast(chest, to, PlayerBike.GroundMask, QueryTriggerInteraction.Ignore)) continue; // a wall between
                metres = d;
                best = bike;
            }
            return best;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        static Quaternion YawOf(PlayerBike bike)
        {
            Vector3 f = Flat(bike.transform.forward);
            return f.sqrMagnitude < 1e-6f ? Quaternion.identity : Quaternion.LookRotation(f.normalized, Vector3.up);
        }

        static float BodyDistance(PlayerBike bike, Vector3 p)
        {
            Vector3 l = Quaternion.Inverse(YawOf(bike)) * (p - bike.transform.position);
            float z = Mathf.Clamp(l.z, bike.Data.RearAxle.z, bike.Data.FrontAxle.z);
            return new Vector2(l.x, l.z - z).magnitude;
        }

        // ------------------------------------------------------------------------------------------------- to the bike

        void Walk(float dt, bool f)
        {
            if (Bike == null || Bike.Ridden) { BackOnFoot(); return; }
            var own = Motor.Input.Read(dt); // the look stays the player's; a fresh move key calls it off
            if (own.Move.sqrMagnitude < 0.04f) released = true;
            if ((released && own.Move.sqrMagnitude > 0.25f) || (f && stateTime > 0.3f)) { BackOnFoot(); return; }

            // within reach, or up against it (a fallen bike lies a metre to its side)
            if (Bike.Fallen && (BodyDistance(Bike, transform.position) < 1.15f || progressTime > 0.3f || stateTime > 1.5f))
            {
                Bike.Lift(transform.position);
                bestDistance = float.PositiveInfinity; // it may stand a step aside now: the way starts anew
                progressTime = 0f;
            }

            Vector3 entry = Bike.EntryWorld(), to = Flat(Waypoint(entry, out float way) - transform.position);
            float left = Flat(entry - transform.position).magnitude;
            progressTime += dt;
            if (way < bestDistance - 0.1f) { bestDistance = way; progressTime = 0f; } // round the bike the straight distance may grow
            bool stuck = progressTime > 2.2f || stateTime > WalkTimeout;
            if (left < 0.16f || (stuck && left < 1.2f))
            {
                if (Bike.Fallen) Bike.Lift(transform.position);
                Motor.Intent = new PlayerIntent { Look = own.Look };
                Go(Phase.Aligning);
                return;
            }
            if (stuck)
            {
                Problem = "could not reach the bike";
                Debug.Log($"[two-wheel] {Bike.Data.Id}: {Problem} ({left:0.0} m short, {way:0.0} m to walk; at {Quaternion.Inverse(YawOf(Bike)) * (transform.position - Bike.transform.position)} from it, to {Quaternion.Inverse(YawOf(Bike)) * (Waypoint(entry, out _) - Bike.transform.position)})");
                BackOnFoot();
                return;
            }
            float speed = Mathf.Min(PlayerInputReader.WalkSpeed, 0.45f + left * 2f);
            Steer(to, speed, own.Look);
        }

        void Steer(Vector3 world, float speed, Vector2 look)
        {
            Vector3 local = Quaternion.Inverse(Quaternion.Euler(0f, Motor.cameraYaw, 0f)) * world.normalized;
            Motor.Intent = new PlayerIntent { Move = new Vector2(local.x, local.z), Speed = speed, Look = look };
        }

        static readonly Collider[] Near = new Collider[16];
        static readonly RaycastHit[] Between = new RaycastHit[16];

        /// <summary>Something other than the bike (a wall, a car beside it) stands at <paramref name="corner"/> or on the line to it.</summary>
        bool Shut(Vector3 middle, Vector3 corner)
        {
            const int Solid = Physics.DefaultRaycastLayers;
            int n = Physics.OverlapSphereNonAlloc(corner, PlayerMotor.Radius, Near, Solid, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!Near[i].transform.IsChildOf(Bike.transform)) return true;
            Vector3 d = corner - middle;
            n = Physics.RaycastNonAlloc(middle, d.normalized, Between, d.magnitude, Solid, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!Between[i].transform.IsChildOf(Bike.transform)) return true;
            return false;
        }

        /// <summary>The next point of the shortest way to the entry point round the bike (its corners), both in engine space.</summary>
        Vector3 Waypoint(Vector3 entry, out float way)
        {
            way = Flat(entry - transform.position).magnitude;
            Quaternion yaw = YawOf(Bike), inverse = Quaternion.Inverse(yaw);
            Vector3 o = Bike.transform.position;
            Vector3 p3 = inverse * (transform.position - o), e3 = inverse * (entry - o);
            Vector2 p = new Vector2(p3.x, p3.z), e = new Vector2(e3.x, e3.z);
            float half = Bike.Data.DimensionsM.z * 0.5f;
            Vector2 box = new Vector2(BoxX, half + BoxZ);
            if (Mathf.Abs(p.x) < box.x && Mathf.Abs(p.y) < box.y) return o + yaw * new Vector3(p.x < 0f ? -CornerX : CornerX, 0f, p.y); // up against it: aside first
            if (!Crosses(p, e, box)) return entry;
            Span<Vector2> corners = stackalloc Vector2[4];
            for (int i = 0; i < 4; i++) corners[i] = new Vector2((i & 1) == 0 ? -CornerX : CornerX, (i & 2) == 0 ? -half - CornerZ : half + CornerZ);
            // a corner in or behind a wall is no way round
            Span<bool> shut = stackalloc bool[4];
            Vector3 middle = o + Vector3.up * 0.9f;
            for (int i = 0; i < 4; i++)
                shut[i] = Shut(middle, middle + yaw * new Vector3(corners[i].x, 0f, corners[i].y));
            float least = float.PositiveInfinity;
            Vector2 next = e;
            for (int i = 0; i < 4; i++)
            {
                if (shut[i] || Crosses(p, corners[i], box)) continue;
                float first = (corners[i] - p).magnitude;
                if (!Crosses(corners[i], e, box))
                {
                    float d = first + (e - corners[i]).magnitude;
                    if (d < least) { least = d; next = first < 0.2f ? e : corners[i]; }
                }
                for (int k = 0; k < 4; k++)
                {
                    if (k == i || shut[k] || Crosses(corners[i], corners[k], box) || Crosses(corners[k], e, box)) continue;
                    float d = first + (corners[k] - corners[i]).magnitude + (e - corners[k]).magnitude;
                    if (d < least) { least = d; next = first < 0.2f ? corners[k] : corners[i]; }
                }
            }
            if (least < float.PositiveInfinity) way = least;
            return o + yaw * new Vector3(next.x, 0f, next.y);
        }

        /// <summary>Whether the segment a-b enters the box |x| &lt; half.x, |y| &lt; half.y (2D slabs).</summary>
        static bool Crosses(Vector2 a, Vector2 b, Vector2 half)
        {
            Vector2 d = b - a;
            float t0 = 0f, t1 = 1f;
            for (int axis = 0; axis < 2; axis++)
            {
                if (Mathf.Abs(d[axis]) < 1e-6f) { if (Mathf.Abs(a[axis]) >= half[axis]) return false; continue; }
                float u = (-half[axis] - a[axis]) / d[axis], v = (half[axis] - a[axis]) / d[axis];
                if (u > v) (u, v) = (v, u);
                t0 = Mathf.Max(t0, u);
                t1 = Mathf.Min(t1, v);
                if (t0 >= t1) return false;
            }
            return true;
        }

        void Align(float dt)
        {
            if (Bike == null || Bike.Ridden) { BackOnFoot(); return; }
            Vector3 forward = YawOf(Bike) * Vector3.forward;
            float off = Mathf.Abs(Mathf.DeltaAngle(Motor.Yaw, Bike.transform.eulerAngles.y));
            Vector2 look = Motor.Input.Read(dt).Look;
            if (off > 6f && stateTime < AlignTimeout)
            {
                Steer(forward, 0.3f, look); // the motor turns in place past 60 degrees, else on a short step
                return;
            }
            Motor.Intent = new PlayerIntent { Look = look };
            if (Bike.Lifting || Motor.PlanarSpeed > 0.05f) return;
            if (!Bike.Mount(gameObject))
            {
                Problem = Bike.Problem;
                BackOnFoot();
                return;
            }
            Hook();
            if (RideCamera != null)
            {
                StartBlend(1f, false);
                if (FootCamera == null) FootCamera = cam.GetComponent<PlayerCamera>();
                if (FootCamera != null) FootCamera.enabled = false;
                RideCamera.bike = Bike;
                RideCamera.enabled = true;
                RideCamera.Snap();
            }
            Go(Phase.Mounting);
            RiddenChanged?.Invoke(Bike);
        }

        /// <summary>Puts the player straight onto <paramref name="bike"/> (a spawn on a bike, the proving-ground route).</summary>
        public bool MountNow(PlayerBike bike)
        {
            if (State != Phase.OnFoot || !EntryClaims.Engage(this)) return false;
            if (!bike.Mount(gameObject, true)) { Problem = bike.Problem; EntryClaims.Release(this); return false; }
            Bike = bike;
            moverOwn = Motor.readDevices;
            Motor.readDevices = false;
            Hook();
            if (RideCamera == null) Start();
            if (RideCamera != null)
            {
                if (FootCamera != null) FootCamera.enabled = false;
                RideCamera.bike = bike;
                RideCamera.enabled = true;
                RideCamera.Snap();
            }
            Go(Phase.Riding);
            RiddenChanged?.Invoke(bike);
            return true;
        }

        // ------------------------------------------------------------------------------------------------- off the bike

        void GetOff()
        {
            Problem = null;
            if (!RoomToStand()) { Problem = "no room beside the bike"; return; }
            if (!Bike.Dismount()) { Problem = Bike.Problem; return; }
            Go(Phase.Dismounting);
        }

        bool RoomToStand()
        {
            Vector3 at = Bike.EntryWorld();
            float r = PlayerMotor.Radius * 0.9f;
            foreach (var c in Physics.OverlapCapsule(at + Vector3.up * (r + 0.1f), at + Vector3.up * (PlayerMotor.Height - r), r,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (!c.transform.IsChildOf(Bike.transform) && !c.transform.IsChildOf(transform)) return false;
            return true;
        }

        void Thrown()
        {
            Motor.cameraYaw = Bike.transform.eulerAngles.y;
            ToFootCamera(0.7f, true);
            Go(Phase.Thrown);
            RiddenChanged?.Invoke(null);
        }

        void BackOnFoot()
        {
            bool rode = State == Phase.Dismounting || State == Phase.Riding || State == Phase.Mounting;
            Motor.Intent = default;
            Motor.readDevices = moverOwn;
            EntryClaims.Release(this);
            if (RideCamera != null && RideCamera.enabled) ToFootCamera(0.8f, false);
            Go(Phase.OnFoot);
            if (rode) RiddenChanged?.Invoke(null);
        }

        // ------------------------------------------------------------------------------------------------- down on the bike

        /// <summary>How fast (m/s) a dead rider slips off to the side away from the one the bike goes over to.</summary>
        public const float DeadSlip = 0.6f;

        /// <summary>
        /// Lane polish-3: the player went down on the bike (riding, getting on or off, or thrown by a crash): his body leaves it limp
        /// (<see cref="OpenCity.Combat.PlayerDeathPose.Throw"/>) with the bike's speed, a small toss up and forward and a pitch forward
        /// that grow with the speed, slipping off the side away from the one the bike goes over to; thrown already, it goes on as it
        /// was going. The bike, riderless, goes over and rolls or slides on by itself and is left where it ends up
        /// (<see cref="PlayerBike.Abandon"/>); the on-foot camera follows his hips. Walking to a bike he only stops, and the caller lets
        /// him fall on foot. True when he was thrown (false: nothing done, or only the walk stopped).
        /// </summary>
        public bool ThrowDead(OpenCity.Combat.PlayerDeathPose pose)
        {
            if (pose == null || pose.Down) return false;
            if (State == Phase.Walking || State == Phase.Aligning) { BackOnFoot(); return false; }
            if (State == Phase.OnFoot) return false;
            var bike = Bike;
            var rider = Rider;
            // the rider's take poses him on the bike: without one (the placeholder seat) there is no seated body to throw
            if (rider == null || rider.Current == BikeRider.Phase.OnFoot) return false;
            Vector3 heading = Flat(bike != null ? bike.transform.forward : transform.forward);
            heading = heading.sqrMagnitude > 1e-6f ? heading.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, heading), velocity, spin = Vector3.zero;
            if (rider.Current == BikeRider.Phase.Crashing) velocity = rider.CrashVelocity;
            else if (rider.Current is BikeRider.Phase.Lying or BikeRider.Phase.GettingUp or BikeRider.Phase.HandingBack) velocity = Vector3.zero;
            else
            {
                Vector3 carried = bike != null && bike.Body != null ? bike.Body.linearVelocity : Vector3.zero;
                float speed = Flat(carried).magnitude, fast = Mathf.Clamp01(speed / 15f);
                // the bike goes over to its lean (positive: to the left), as in a crash
                float side = bike != null && bike.Output.LeanRad < 0 ? -1f : 1f;
                velocity = carried + Vector3.up * Mathf.Lerp(0.3f, 1.2f, fast) + heading * Mathf.Lerp(0f, 0.6f, fast) + right * (side * DeadSlip);
                spin = right * Mathf.Min(speed * 0.25f, 3f);
            }
            var follow = FootCamera != null ? FootCamera : cam != null ? cam.GetComponent<PlayerCamera>() : null;
            if (!pose.Throw(velocity, spin, bike != null ? bike.Colliders : null, follow)) return false;
            rider.LetGo();
            if (bike != null) bike.Abandon();
            Motor.cameraYaw = Quaternion.LookRotation(heading, Vector3.up).eulerAngles.y;
            if (RideCamera != null && RideCamera.enabled) ToFootCamera(0.7f, true);
            BackOnFoot();
            return true;
        }

        // ------------------------------------------------------------------------------------------------- rider and origin

        void Hook()
        {
            var rider = Rider;
            if (rider == hooked) return;
            if (hooked != null) hooked.PhaseChanged -= OnRiderPhase;
            hooked = rider;
            if (hooked != null) hooked.PhaseChanged += OnRiderPhase;
        }

        // Standing up from a crash puts the root where the feet are and turns it: the view keeps its heading and eases over.
        void OnRiderPhase(BikeRider rider, BikeRider.Phase was, BikeRider.Phase now)
        {
            if (now != BikeRider.Phase.HandingBack || State != Phase.Thrown) return;
            Motor.cameraYaw = heldYaw;
            StartBlend(0.6f, false);
        }

        float heldYaw;

        void OnShift(Vector3 delta)
        {
            foreach (var bike in PlayerBike.All) bike.Shift(delta);
            if (TryGetComponent(out BikeRider rider)) rider.Shift(delta);
            fromPosition += delta;
            anchor += delta;
        }

        // ------------------------------------------------------------------------------------------------- camera

        void ToFootCamera(float seconds, bool moving)
        {
            if (RideCamera == null) return;
            StartBlend(seconds, moving);
            RideCamera.enabled = false;
            if (FootCamera == null) FootCamera = cam.GetComponent<PlayerCamera>();
            if (FootCamera == null) return;
            FootCamera.enabled = true;
            FootCamera.Snap();
        }

        /// <summary>Eases the camera from where it is now to whatever its rig asks; <paramref name="moving"/> carries the start along
        /// with the player (thrown at speed) instead of leaving it behind.</summary>
        void StartBlend(float seconds, bool moving)
        {
            if (cam == null) return;
            if (cam.TryGetComponent(out CameraBlend cars)) cars.Stop(); // a hand-over from a car still easing: this one goes on from where it is
            fromPosition = cam.transform.position - (moving ? anchor : Vector3.zero);
            fromRotation = cam.transform.rotation;
            fromFov = cam.fieldOfView;
            fromMoves = moving;
            fromFresh = true;
            blend = 0f;
            blendSeconds = Mathf.Max(0.01f, seconds);
        }

        static void Polar(Vector3 offset, out float yaw, out float pitch, out float radius, out Quaternion look)
        {
            radius = Mathf.Max(0.05f, offset.magnitude);
            yaw = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(offset.y / radius, -1f, 1f)) * Mathf.Rad2Deg, -85f, 85f);
            look = Quaternion.Euler(pitch, yaw + 180f, 0f);
        }

        /// <summary>Called by <see cref="BikeEntryCamera"/> after both camera rigs. The camera swings round the player from where it was
        /// to where its rig wants it (a straight line between two opposite views would pass through the player and show neither),
        /// pulled in where a wall is in the way.</summary>
        internal void BlendCamera()
        {
            anchor = transform.position;
            if (State == Phase.Riding || State == Phase.Mounting || (State == Phase.Thrown && Motor.enabled == false)) heldYaw = Motor.cameraYaw;
            if (EntryClaims.Engaged != null && EntryClaims.Engaged != (object)this) blend = 1f; // another vehicle has the camera
            if (cam == null || blend >= 1f) return;
            blend = Mathf.Min(1f, blend + Time.deltaTime / blendSeconds);
            float e = blend * blend * (3f - 2f * blend);
            var t = cam.transform;
            Vector3 pivot = anchor + Vector3.up * OrbitHeight;
            if (fromFresh)
            {
                fromFresh = false;
                Polar((fromMoves ? fromPosition + anchor : fromPosition) - pivot, out fromYaw, out fromPitch, out fromRadius, out Quaternion fromLook);
                fromAim = Quaternion.Inverse(fromLook) * fromRotation;
            }
            Polar(t.position - pivot, out float yaw, out float pitch, out float radius, out Quaternion look);
            Quaternion aim = Quaternion.Slerp(fromAim, Quaternion.Inverse(look) * t.rotation, e);
            yaw = fromYaw + Mathf.DeltaAngle(fromYaw, yaw) * e;
            pitch = Mathf.Lerp(fromPitch, pitch, e);
            radius = Mathf.Lerp(fromRadius, radius, e);
            look = Quaternion.Euler(pitch, yaw + 180f, 0f);
            Vector3 back = look * Vector3.back;
            if (Physics.SphereCast(pivot, BikeChaseCamera.CastRadius, back, out RaycastHit wall, radius, BikeChaseCamera.Mask, QueryTriggerInteraction.Ignore))
                radius = Mathf.Lerp(Mathf.Max(BikeChaseCamera.MinBoom, wall.distance - 0.025f), radius, Mathf.InverseLerp(0.8f, 1f, e)); // the rig's own boom ends it
            t.SetPositionAndRotation(pivot + back * radius, look * aim);
            float fov = RideCamera != null && RideCamera.enabled ? RideCamera.RigFov : PlayerCamera.Fov;
            cam.fieldOfView = Mathf.Lerp(fromFov, fov, e);
        }
    }
}

