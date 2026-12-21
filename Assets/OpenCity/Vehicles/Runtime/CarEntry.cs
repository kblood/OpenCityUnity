// CarEntry: getting into and out of a parked car on foot (lane U5e).
//
// Design note: the browser rules this ports (OpenCity src/game/vehicles/index.js, car-entry.js, car-actions.js and
// GameSystems approach.js, as read in the lane's r1 report), and where Unity differs.
//  - Input: F (or gamepad West) tapped, the player's enter binding (BACKLOG 76, KeyBindings); on foot Act.Enter in Ctx.Foot, seated
//    PlayerCar.Intent.Enter (DrivingInput maps the binding in Ctx.Car). F is ignored while walking to the door or playing a clip (no queue, no cancel).
//    Which vehicle gets the press is EntryClaims' (cars and bikes): on foot this offers its door every frame and takes F (and shows
//    the prompt) only while that is the nearest offer; from the F press until the player stands again it is engaged, so F in or at
//    a car never reaches a bike, and while a bike has the player there is no candidate here.
//  - Candidate (browser `nearby`): the nearest driver or front-passenger seats.json `entry` point within entryRange 2.45 m (3D,
//    from the feet), of a car whose centre is within 2.45 + 2.55 m (xz), stopped (|v| <= 0.5 m/s, |w| <= 0.6 rad/s) and upright
//    (up.y >= 0.75), with a clear line from feet + 0.66 m to entry + 0.66 m against city and vehicle colliders, the car's own
//    body NOT ignored (a far-side door does not qualify). Plain F at the passenger door claims the driver seat. The
//    browser slides the seated body through the console; here enter_p ends with a climb over it into the driver's seat and
//    exit_p starts with the way back (tools/character/vehicle-clearance/across.py). Prompt "F  Enter".
//  - At the F press: engine on (Running), the car held PARKED (throttle 0, brake 1, steer 0, gear 1, handbrake) until seated,
//    its input off. Seated: Parked off, input on. Exit F: Parked on, input off, engine off (core.stop).
//  - Walk to the door (approach.js, walk 1.55 m/s, slower over the last metre: min(walk, 1.25 d + 0.18), done within
//    4 cm, or after 8 s, from where it is; skipped when already within 0.05 m). Target: the seat's `approach`
//    anchor at the player's height, facing car yaw + approachYaw. FootIK stays on (segment "walk-to-door").
//    Unlike the browser the walk keeps clear of the car's side and mirror (WayPoint, player-vehicles.json `cars`), comes in on the
//    door from outside, holds its arms still for the last steps (StillArms; they swung into the panel), and turns to the car on
//    the spot before the take starts (StepFacing): starting the take side-on swung the reaching hand through the panel.
//    Deviations: Unity walks the real capsule through PlayerMotor.Intent (readDevices off), so it collides with the world (not
//    with the target car: Physics.IgnoreCollision until 0.65 s after the hand-back); the browser's steerer has no collision.
//    The browser's heading blend (0.4 facing + 0.6 toward target, k^2 inside 0.9 m) is replaced by the carrot of
//    WayPoint and the turn at the end, and its arrive radius 0.14 m with decel by a stop inside 0.025 m
//    (the motor stops within a frame, so the end error is smaller than the browser's).
//  - Clips: in place, the root driven by code from the sidecar root track (player-vehicles.json, CarFrame conversion), the
//    player root parented to the car model; one code clock t += dt*speed from the cross-fade frame; events fire for
//    t0 < e <= t (runner.update). Our own pose player (VehiclePose) writes the browser's baked bone rotations over the Animator,
//    which keeps idling underneath: Mecanim's Humanoid retarget of the same takes put the seated hips 5 cm, the knees 7 cm and
//    the feet up to 17 cm from the bake, so nothing in the car would be where the hands, seat and door are. Blends x tier
//    blendScale (HIGH/MEDIUM 1, LOW 0.6, MINIMAL 0.35): walk -> enter 0.2, enter -> idle 0.35, idle -> exit 0.3,
//    exit -> Idle 0.25. Between two vehicle takes the root is lerp(rootA, rootB, w) (yaw the short way), w linear as Mecanim's.
//  - Start error (warp.js with `from: actor.root`): enter only, actual root minus the take's startRoot in the car frame; x, z
//    and yaw ease out by smoothstep over 0.35 clip-s (spec 6.1; the browser's handle marker eases xz there and keeps the yaw
//    offset); y is held and eased out from 1.85 to 3.05 clip-s as the browser's seat marker does (the spec lists xz only; this
//    avoids a height pop when the car frame's ground differs from the player's).
//  - Door drive: the door follows the take's door curve as a target, moving at most 1/openSeconds per second (the core's
//    openRate), rotation closedBase * AngleAxis(-openAngle * f, up) (CarFrame.Door), f = max(entry f, damage-open f); a
//    detached (inactive) door is not written; when the take is done and the door shut, the node gets the damage binding's
//    own rotation back. Door-mounted hand targets turn about the hinge by openAngle * (actual f - baked f) (anchors.js).
//  - Exit gate: "Stop the vehicle to exit." unless stopped; then the own (driver) door, then the front passenger's, each
//    through a faithful port of `exitTarget` (floor ray exit + 0.65 .. exit - 1.6 on city colliders, normal.y >= 0.65; three
//    lanes -0.34/0/+0.34 x heights 0.2/0.87/1.53 from 0.65 m inside the entry to 0.34 m past the exit, and a column per lane
//    from floor + 0.06 to floor + 1.81, city and vehicle colliders, own body ignored, backfaces count). Neither clear:
//    "Both exits are blocked." and stay seated. Unity raycasts do not report a ray that starts inside a convex collider (Jolt
//    does), so each lateral ray also runs backwards and tests a small sphere at its start.
//  - Hand-back (car-entry.js onDone): the clip's last root x, z at the floor point's y when within 0.75 m of it, else the floor
//    point; facing the actor's yaw; PlayerMotor.Teleport (cameraYaw = yaw, as player.js teleport), FootIK reset, cross-fade
//    to Idle. EXIT_TIME 0.65 s protection: the capsule ignores the car's colliders for 0.65 s after the hand-back.
//  - Camera: the browser cuts (to the chase camera at the entry F press, to the on-foot camera at the exit F press, again at
//    the hand-back). Unity hands over at the same moments through CameraBlend (0.8 s smoothstep of pose and field of view,
//    up to 2 s when the camera has to go round the car).
//    During the exit clip PlayerCamera follows the hips (PlayerCamera.followPoint). Deviation: the on-foot camera yaw at the
//    exit F press is the car's heading (the browser keeps the stale pre-entry cameraYaw), so the blend from the chase camera
//    stays short; mouse look is not applied during the exit clip (the motor is off).
//  - Hand IK: our own two-bone solver (OpenCity.Player LimbIK; the project has no Animation Rigging), on every tier (two arms cost
//    microseconds; HandIkMs in the log). The baked wrist tracks are the targets, handLW/handRW the weights; the hand keeps its
//    animated rotation. Order in a frame: FloatingOrigin shifts in FixedUpdate, so before everything here; Update poses the car
//    (PlayerCar -200), then the player root on it (-50); the Animator writes the bones (FootIK's OnAnimatorIK pass is off
//    during the takes); this LateUpdate (-50) writes the take's pose, turns the door, then solves the hands onto the door and wheel as
//    they stand this frame; the overlap probe and the cameras (0 and later) read the final pose. The wheel is part of the body
//    mesh and does not turn (in the browser neither), so the grips stay put.
//  - FloatingOrigin: one Shifted handler shifts every registered car's rig, the feet and snaps both cameras.
//  - Carjack (CarJack): EnterTaken walks to the driver's door of a car whatever its speed and plays the enter take with a pull-out
//    hook (IPullOut): once the take has the door open (95 % of its swing) it holds there while the hook pulls the driver out.
//  - Shift+F passenger and rear seats, tipped-car escape exits: CarEntry.Ride.cs (lane doors-passengers). A door the player
//    opened by hand (CarPanels, E) is taken over by the take's drive where it stands and handed back shut.
//  - Not ported: interrupt before seat_contact.

using System;
using System.Collections.Generic;
using GameSystems.Bindings;
using OpenCity.City;
using OpenCity.Player;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>
    /// Lane U5e: the player gets into and out of a parked car (see the design note at the top of this file). Sits on the player
    /// root next to PlayerMotor; runs after PlayerCar (-200) and before PlayerMotor (0). Enterable cars are those in
    /// <see cref="Cars"/> (the spawner registers them).
    /// </summary>
    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    public sealed partial class CarEntry : MonoBehaviour
    {
        public enum Phase { OnFoot, Approach, Entering, Seated, Exiting }

        // r1: browser numbers
        public const float EntryRange = 2.45f, CoarseExtra = 2.55f, StopSpeed = 0.5f, StopSpin = 0.6f, UprightY = 0.75f, SightLift = 0.66f;
        public const float WalkSpeed = 1.55f, SlowPerM = 1.25f, SlowFloor = 0.18f, ArriveRadius = 0.04f, StopShort = 0.035f, DoneRadius = 0.2f, DoneSpeed = 0.05f;
        public const float WalkTimeout = 8f, ApproachSkip = 0.05f;
        /// <summary>The walk is called off when it makes no headway for this long (s), or times out, farther than this from the
        /// door (m): something (a bike, another car) is in the way. Nearer, the take starts from there.</summary>
        public const float NoHeadwayAfter = 2f, GiveUpBeyond = 0.5f;
        /// <summary>The way to the door: out from the door by up to ApproachOut while still ApproachOutFrom along the car (so the
        /// last steps go towards the car), never nearer to the car's side than WalkClear until WalkClearUntil before the door;
        /// the walker looks LookAhead down that line.</summary>
        public const float ApproachOut = 0.75f, ApproachOutFrom = 0.6f, WalkClear = 0.45f, WalkClearUntil = 0.35f, LookAhead = 0.22f;
        /// <summary>From ShortStepsFrom to ShortStepsAt before the door (m) the steps shorten to this much of the walk's: a whole
        /// one swings the shin into the sill.</summary>
        public const float ShortStepsFrom = 1.1f, ShortStepsAt = 0.6f, ShortSteps = 0.45f;
        /// <summary>There the feet lift this much for a step on the spot (m): with the walker's own 7 cm a knee reaches the sill.</summary>
        public const float LowStep = 0.03f;
        /// <summary>The turn to the car before the take: within FacingDone degrees, at most FacingTimeout seconds.</summary>
        public const float FacingDone = 1.8f, FacingTimeout = 2.5f;
        /// <summary>Within this of the door (m) the arms come to rest, at this rate (per second).</summary>
        public const float StillArmsWithin = 0.65f, StillArmsRate = 3f;
        /// <summary>Near the door and stopped for this long (s): something is in the way, go on from here.</summary>
        public const float StuckAfter = 0.4f;
        public const float BlendIn = 0.2f, BlendSeat = 0.35f, BlendOut = 0.3f, BlendStand = 0.25f;
        /// <summary>Into the climb over the console (a passenger-side exit). It begins on the idle's own first frame, and half an
        /// idle, half a climb lifts the head into the roof.</summary>
        public const float BlendClimb = 0.12f;
        public const float StartEase = 0.35f, SeatEaseFrom = 1.85f, SeatEaseTo = 3.05f, MaxLift = 0.05f;
        public const float ExitRadius = 0.34f, ExitInside = 0.65f, LandingRadius = 0.2f, NearFloor = 0.75f, ExitProtection = 0.65f;
        public static readonly float[] ExitHeights = { 0.2f, 0.87f, 1.53f };
        public const float FloorUp = 0.65f, FloorDown = 1.6f, FloorNormalY = 0.65f, ColumnFrom = 0.06f, ColumnTo = 1.81f;
        public const string ApproachSegment = "walk-to-door";
        public const string StopMessage = "Stop the vehicle to exit.", BlockedMessage = "Both exits are blocked.", InTheWayMessage = "Something is in the way.";
        /// <summary>"F  Enter" with the player's own key.</summary>
        public static string EnterPrompt => KeyBindings.Prompt(Act.Enter, "Enter");
        public const string HandBackSegment = "leave-car";
        public const string StandState = "Idle";
        public const string Driver = "driver", Passenger = "front-passenger";
        /// <summary>Hips over the feet when standing (m), when it cannot be measured.</summary>
        public const float StandingHips = 0.94f;

        /// <summary>
        /// A carjack's pull-out (<see cref="CarJack"/>): the enter take holds where the door is open while <see cref="Pulling"/>
        /// says the seat is not free yet.
        /// </summary>
        public interface IPullOut
        {
            /// <summary>Called each frame the take holds at the open door (dt seconds); false once the seat is free.</summary>
            bool Pulling(float dt);
        }

        /// <summary>The door is open at this much of its swing when the take holds for a pull-out.</summary>
        public const float PullDoorOpen = 0.95f;

        /// <summary>The take holds at the open door while a carjack pulls the driver out.</summary>
        public bool Pulling { get; private set; }
        IPullOut pull;
        float pullAt = -1f;

        /// <summary>The cars the player can get into (the spawner adds them; destroyed ones are dropped).</summary>
        public static readonly List<PlayerCar> Cars = new List<PlayerCar>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Cars.Clear();

        public static void Register(PlayerCar car)
        {
            if (car != null && !Cars.Contains(car)) Cars.Add(car);
        }

        public static void Unregister(PlayerCar car) => Cars.Remove(car);

        [Tooltip("On-foot camera (default: on the main camera)")] public PlayerCamera follow;
        [Tooltip("Drive camera (default: on the main camera, added when missing)")] public CarChaseCamera chase;
        [Tooltip("Hand-over blend (default: on the main camera, added when missing)")] public CameraBlend blend;
        public FloatingOrigin origin;
        [Tooltip("Move the feet with the floating origin (off when the scene's own route already does)")] public bool shiftFeet = true;
        /// <summary>The quality tier (MINIMAL, LOW, MEDIUM, HIGH); null or empty: the current one.</summary>
        public string tier;
        /// <summary>Read F from the devices (off: only <see cref="Press"/>).</summary>
        public bool readKeys = true;
        /// <summary>Measure the body's overlap with the car each clip frame (CarOverlapProbe; the smoke and tests turn it on).</summary>
        public bool measureOverlap;

        public Phase State { get; private set; }
        public PlayerCar Car { get; private set; }
        /// <summary>The last refusal, and when it came (game seconds).</summary>
        public string Message { get => message; private set { message = value; MessageAt = Time.time; } }
        public float MessageAt { get; private set; }
        string message;
        public string Prompt { get; private set; }
        /// <summary>The car whose prompt <see cref="Prompt"/> is (null with none): which car F would get into (lane car-dive).</summary>
        public PlayerCar Offered { get; private set; }
        public CarEntryLog Log { get; } = new CarEntryLog();
        public event Action<string, float> ClipEvent;
        public event Action<Phase> PhaseChanged;

        /// <summary>The vehicle take playing (null on foot or walking), its clip time and kind (enter, idle, exit).</summary>
        public string ClipTake => cur?.name;
        public float ClipT => curT;
        public string ClipKind => cur?.kind;
        /// <summary>The entry seat (where the player gets in) and the claimed seat (driver).</summary>
        public CarEntrySeat EntrySeat => entrySeat;
        public CarEntrySeat ClaimSeat => claimSeat;
        /// <summary>The seat whose door the exit uses, and the floor point the exit check found (world).</summary>
        public CarEntrySeat ExitSeat => exitSeat;
        public Vector3 ExitFloor => Car != null && Car.Model != null ? Car.Model.TransformPoint(exitFloorLocal) : exitFloorLocal;
        /// <summary>The open fraction the drive gives the door (0 when no door is driven).</summary>
        public float DoorFraction => door != null ? Mathf.Max(door.F, door.DamageF) : 0f;
        /// <summary>The arms were found, so the hands are held on the handle and the wheel.</summary>
        public bool HasHandIk => armL != null && armR != null;
        public string Tier => string.IsNullOrEmpty(tier) ? QualityTiers.Current : tier;

        PlayerMotor motor;
        FootIK feet;
        float footLift;
        Animator anim;
        Transform hips;
        LimbIK armL, armR;
        VehiclePose pose;
        Transform palmL, palmR;
        float standingHips = StandingHips;

        CarEntryCar carData;
        CarEntrySeat entrySeat, claimSeat, exitSeat;
        VehicleClip enterClip, idleClip, exitClip;
        VehicleClip cur, prev;
        float curT, prevT, curEventT, fadeT, fadeDur;
        int clipFrame = -1;
        bool inClips;
        // the last take's pose fading out over the standing player
        VehicleClip outClip;
        float outT, outFrom, outDur;
        CarEntryLog.ClipLog curLog, prevLog;
        // the enter take's start error (car-local, Unity axes) and yaw (degrees)
        VehicleClip warpClip;
        Vector3 warpPos;
        float warpYaw, warpLift;

        Vector3 approachLocal;
        float approachYawLocal, approachTime, facingTime = -1f, facingFrom, stillArms, stuckFor, noHeadway;
        VehicleCarShape shape;
        bool savedReadDevices = true;
        string savedSegment = "";
        Vector3 exitFloorLocal;
        float exitLift, exitFootOut, exitStand;
        bool queuedPress;
        float seatMeasureAt = -1f;

        // the capsule ignores these car colliders until the time (approach, then the 0.65 s after the hand-back)
        readonly List<Collider> ignored = new List<Collider>();
        float ignoreUntil = -1f;

        enum BlendWatch { None, Enter, Exit, HandBack }
        BlendWatch watch;

        sealed class DoorDrive
        {
            public string Node;
            public Transform T;
            public Quaternion ClosedBase, DamageRot, LastWrite;
            public float OpenAngle, OpenSeconds = 1f, F, DamageF;
            /// <summary>Opened by hand before the take: the drive keeps it at least this open until clip time HeldUntil.</summary>
            public float Held, HeldUntil = -1f;
            public Vector3 Hinge;          // car-local, Unity axes
            public bool Driven;
        }
        DoorDrive door;

        readonly Dictionary<PlayerCar, CarOverlapProbe> probes = new Dictionary<PlayerCar, CarOverlapProbe>();
        static readonly RaycastHit[] Hits = new RaycastHit[32];
        static readonly Collider[] Overlaps = new Collider[16];
        static readonly int SpeedId = Animator.StringToHash("Speed"), GroundedId = Animator.StringToHash("Grounded");

        void Awake()
        {
            motor = GetComponent<PlayerMotor>();
            feet = GetComponentInChildren<FootIK>();
            if (feet != null) footLift = feet.stepHeight;
            anim = motor != null && motor.Animator != null ? motor.Animator : GetComponentInChildren<Animator>();
            if (anim == null || !anim.isHuman) return;
            hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            armL = LimbIK.LeftArm(anim);
            armR = LimbIK.RightArm(anim);
            palmL = anim.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
            palmR = anim.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            pose = new VehiclePose(anim, transform);
            if (!pose.Ready) Debug.LogWarning($"CarEntry: no vehicle poses: {pose.Problem}");
            if (!HasHandIk) Debug.LogWarning($"CarEntry: {anim.name} has no humanoid arms; vehicle takes play without hand IK");
        }

        void Start()
        {
            var cam = Camera.main;
            if (follow == null && cam != null) follow = cam.GetComponent<PlayerCamera>();
            GameObject rig = follow != null ? follow.gameObject : cam != null ? cam.gameObject : null;
            if (chase == null && rig != null)
            {
                chase = rig.GetComponent<CarChaseCamera>();
                if (chase == null)
                {
                    chase = rig.AddComponent<CarChaseCamera>();
                    chase.enabled = false;
                }
            }
            if (blend == null && rig != null)
            {
                blend = rig.GetComponent<CameraBlend>();
                if (blend == null) blend = rig.AddComponent<CameraBlend>();
            }
            if (origin == null) origin = FloatingOrigin.Active != null ? FloatingOrigin.Active : FindAnyObjectByType<FloatingOrigin>();
            if (origin != null) origin.Shifted += OnShifted;
        }

        void OnDestroy()
        {
            EntryClaims.Release(this);
            if (origin != null) origin.Shifted -= OnShifted;
            RestoreCollisions();
            foreach (var p in probes.Values) p.Dispose();
            probes.Clear();
        }

        /// <summary>An F tap from code (a HUD button, a test): acted on in the next Update like the key.</summary>
        public void Press() => queuedPress = true;

        /// <summary>
        /// Into the driver's seat of <paramref name="car"/> through its driver's door, whatever its speed (a carjack): the walk
        /// there, then the enter take, which holds with the door open while <paramref name="pullOut"/> pulls the driver out.
        /// False when the player cannot start (not on foot, held by another vehicle, no takes for the car).
        /// </summary>
        public bool EnterTaken(PlayerCar car, IPullOut pullOut) => EnterTaken(car, pullOut, Driver);

        /// <summary>The next entry's walk to the door goes at up to this speed (m/s; 0: <see cref="WalkSpeed"/>): a carjack that ran
        /// alongside a moving car keeps running to the door as the car brakes (lane car-dive).</summary>
        public float NextApproachSpeed;
        float approachMax = WalkSpeed;

        /// <summary>As <see cref="EnterTaken(PlayerCar, IPullOut)"/> through the door of <paramref name="seatId"/>: the front
        /// passenger's (lane playtest-fix, the kerb side) climbs over into the driver's seat once the driver is out of his own door.</summary>
        public bool EnterTaken(PlayerCar car, IPullOut pullOut, string seatId)
        {
            if (State != Phase.OnFoot || car == null || car.Data == null || car.Model == null) return false;
            var data = CarEntryData.Car(car.Data.Id);
            var seat = data?.Seat(seatId) ?? data?.Seat(Driver);
            if (seat != null && seat.id != Driver && (seat.entry == null || !seat.HasAnchors)) seat = data.Seat(Driver);
            if (seat == null || seat.entry == null || !seat.HasAnchors) return false;
            pull = pullOut;
            BeginEntry(car, data, seat);
            if (State != Phase.OnFoot) return true;
            pull = null;
            return false;
        }

        // ---------------------------------------------------------------- frame

        void Update()
        {
            float dt = Time.deltaTime;
            bool press = queuedPress, pressRide = queuedRide;
            queuedPress = queuedRide = false;
            if (ignoreUntil >= 0f && Time.time >= ignoreUntil && State == Phase.OnFoot) RestoreCollisions();
            if (State != Phase.OnFoot && (Car == null || Car.Model == null)) { Cancel(); return; }

            switch (State)
            {
                case Phase.OnFoot:
                {
                    Prompt = null; Offered = null;
                    if (Diving) { StepDive(); break; } // out of a moving car: lying, then up (CarEntry.Dive.cs)
                    float heldFrom = padHeldFrom;
                    padHeldFrom = -1f; // set again below only while the hold still has a seat to go to
                    if (EntryClaims.Engaged != null && EntryClaims.Engaged != (object)this) break; // on a bike, or on the way to one
                    if (motor != null && motor.isActiveAndEnabled && !motor.Grounded) break; // in mid-air no door is in reach (as at the bikes)
                    bool plain = Candidate(out var car, out var data, out var seat, out float metres);
                    bool rides = RideCandidate(out var rideCar, out var rideData, out var rideSeat, out float rideMetres);
                    if (!plain && !rides) break;
                    // lane polish-4: the nearer of the two, scored with the way the player faces (EntryClaims.Score)
                    bool byDoor = plain && (!rides || metres <= rideMetres);
                    var offered = byDoor ? car : rideCar;
                    EntryClaims.Offer(this, EntryClaims.Score(byDoor ? metres : rideMetres, transform.position, transform.forward, offered.Model.position));
                    if (!EntryClaims.Wins(this)) break;
                    Prompt = plain && rides ? EnterPrompt + "   " + RidePrompt(rideSeat) : plain ? EnterPrompt : RidePrompt(rideSeat);
                    Offered = offered;
                    // the ride chord (Shift+F, pad LB + X) takes a passenger seat where one is in reach; otherwise it is a plain enter
                    bool rideKey = readKeys && (KeyBindings.PressedOn(BindingSide.Keys, Act.Ride, Ctx.Foot) || KeyBindings.PressedOn(BindingSide.Pad, Act.Ride, Ctx.Foot));
                    bool f = press || (readKeys && (KeyBindings.PressedOn(BindingSide.Keys, Act.Enter, Ctx.Foot) || rideKey));
                    bool x = readKeys && KeyBindings.PressedOn(BindingSide.Pad, Act.Enter, Ctx.Foot); // LT held: X is the reload (LT + X yields)
                    if (rides && (pressRide || rideKey)) BeginRide(rideCar, rideData, rideSeat);
                    else if (plain && f) BeginEntry(car, data, seat);
                    else if (rides && (x || heldFrom >= 0f))
                    {
                        // pad: X held takes the passenger seat, an X tap the driver's door. Where a ride seat is offered the tap
                        // is decided on release (at most HoldX later); elsewhere X acts at once. LT (or LB) pressed meanwhile: neither.
                        float from = x ? Time.time : heldFrom;
                        int hold = readKeys ? PadEnterHold() : -1;
                        if (hold < 0) { }
                        else if (hold == 0) { if (plain) BeginEntry(car, data, seat); }
                        else if (Time.time - from >= HoldX) BeginRide(rideCar, rideData, rideSeat);
                        else padHeldFrom = from;
                    }
                    else if (plain && x) BeginEntry(car, data, seat);
                    break;
                }
                case Phase.Approach:
                    Prompt = null; Offered = null;
                    StepApproach(dt);
                    break;
                default:
                    Prompt = null; Offered = null;
                    StepClips(dt);
                    if (State == Phase.Seated && (press || (readKeys && (ride != null ? KeyBindings.Pressed(Act.Enter, Ctx.Car) : Car.AcceptInput && Car.Intent.Enter)))) TryExit();
                    break;
            }
            if (dt > 0f) DoorUpdate(dt);
            WatchBlend();
        }

        void LateUpdate()
        {
            if (!inClips || cur == null)
            {
                FadeOut();
                StillArms();
                DoorWrite();
                if (measureOverlap && State == Phase.Approach && Car != null && Car.Model != null) ProbeOf(Car).Sample(Log.Walk, approachTime);
                return;
            }
            // from the pose the player stood in into the take, or from the take before it
            if (prev != null) pose.Apply(cur, curT, prev, prevT, FadeWeight, 1f);
            else pose.Apply(cur, curT, null, 0f, 1f, FadeWeight, true);
            float arms = ArmsOverride();
            if (arms > 0f) pose.ApplyArms(ride.Arms, ride.ArmsT, arms);
            DoorWrite();
            HandsUpdate();
            if (State == Phase.Seated && seatMeasureAt >= 0f && Time.time >= seatMeasureAt && Log.Enter != null)
            {
                seatMeasureAt = -1f;
                if (hips != null && claimSeat?.anchors?.seat != null)
                    Log.Enter.SeatErrM = Vector3.Distance(hips.position, Car.Model.TransformPoint(CarFrame.Point(claimSeat.anchors.seat)));
            }
            if (measureOverlap) Probe();
        }

        /// <summary>On the last steps to the door, and in the turn there, the arms hang as the take starts with them and the feet
        /// stay low.</summary>
        void StillArms()
        {
            if (feet != null) feet.stepHeight = footLift;
            if (State != Phase.Approach || Car == null) { stillArms = 0f; return; }
            bool near = facingTime >= 0f || Flat(ApproachTarget(out _) - transform.position).magnitude < StillArmsWithin;
            stillArms = Mathf.MoveTowards(stillArms, near ? 1f : 0f, StillArmsRate * Time.deltaTime);
            if (near) feet.stepHeight = Mathf.Min(footLift, LowStep);
            pose.ApplyArms(enterClip, 0f, Smooth(0f, 1f, stillArms));
        }

        /// <summary>The exit's last pose gives way to the Animator's standing one.</summary>
        void FadeOut()
        {
            if (outClip == null) return;
            float w = outDur > 0f ? 1f - Mathf.Clamp01((Time.time - outFrom) / outDur) : 0f;
            if (w > 0f) { pose.Apply(outClip, outT, null, 0f, 1f, w); return; }
            EndFadeOut();
        }

        void EndFadeOut()
        {
            if (outClip == null) return;
            outClip = null;
            pose.Release();
            if (feet == null || feet.Segment != HandBackSegment) return;
            feet.FlushStances();
            feet.Segment = savedSegment;
        }

        /// <summary>The pad's enter button (X) for the hold: 0 let go, 1 held, -1 no pad, nothing bound, or held under a chord's
        /// modifier (LT + X reloads, LB + X is the ride chord).</summary>
        static int PadEnterHold()
        {
            var chord = KeyBindings.Set.Get(Act.Enter, BindingSide.Pad);
            var control = chord.IsNone ? null : KeyBindings.Control(BindingSide.Pad, chord.Control);
            if (control == null) return -1;
            if (!control.isPressed) return 0;
            return KeyBindings.HeldOn(BindingSide.Pad, Act.Enter, Ctx.Foot) ? 1 : -1;
        }

        /// <summary>The pad's enter button (X) held this long at a door with a passenger seat in reach takes that seat (the ride
        /// binding, Shift+F, on the keyboard).</summary>
        public const float HoldX = 0.35f;
        // when pad X went down at a door that offers a ride seat (-1: no hold pending)
        float padHeldFrom = -1f;

        void SetPhase(Phase p)
        {
            if (State == p) return;
            State = p;
            PhaseChanged?.Invoke(p);
        }

        // ---------------------------------------------------------------- candidate (browser `nearby`)

        /// <summary>The nearest enterable door: the car, its data and the seat whose entry point is in range.</summary>
        public bool Candidate(out PlayerCar best, out CarEntryCar bestData, out CarEntrySeat bestSeat) => Candidate(out best, out bestData, out bestSeat, out _);

        /// <summary>As above, with how far that door's entry point is from the feet (m).</summary>
        public bool Candidate(out PlayerCar best, out CarEntryCar bestData, out CarEntrySeat bestSeat, out float bestDistance)
        {
            best = null; bestData = null; bestSeat = null;
            bestDistance = float.MaxValue;
            Vector3 feetAt = transform.position;
            for (int i = Cars.Count - 1; i >= 0; i--)
            {
                var car = Cars[i];
                if (car == null) { Cars.RemoveAt(i); continue; }
                if (!car.isActiveAndEnabled || car.Model == null || car.Rig == null || car.Data == null) continue;
                if (car.Wrecked) continue; // a burnt-out wreck has no seat to get into (lane car-damage)
                var data = CarEntryData.Car(car.Data.Id);
                if (data?.seats == null) continue;
                if (Flat(car.Model.position - feetAt).magnitude > data.entryRange + CoarseExtra) continue;
                if (!Stopped(car) || car.Model.up.y < UprightY) continue;
                if (car.Locked) continue; // a locked parked car: CarBreakIn's, through its window
                foreach (var seat in data.seats)
                {
                    if ((seat.id != Driver && seat.id != Passenger) || seat.entry == null || !seat.HasAnchors) continue;
                    Vector3 entry = car.Model.TransformPoint(CarFrame.Point(seat.entry));
                    float d = Vector3.Distance(feetAt, entry);
                    if (d > data.entryRange || d >= bestDistance) continue;
                    if (Blocked(feetAt + Vector3.up * SightLift, entry + Vector3.up * SightLift, Physics.DefaultRaycastLayers, null, false)) continue;
                    best = car; bestData = data; bestSeat = seat; bestDistance = d;
                }
            }
            return best != null;
        }

        public static bool Stopped(PlayerCar car)
        {
            var body = car.Rig != null ? car.Rig.Body : null;
            if (body == null) return true;
            return body.linearVelocity.magnitude <= StopSpeed && body.angularVelocity.magnitude <= StopSpin;
        }

        // ---------------------------------------------------------------- entry

        void BeginEntry(PlayerCar car, CarEntryCar data, CarEntrySeat seat, RidePlan plan = null)
        {
            if (motor == null || anim == null || feet == null) { Message = "The player cannot get in (no motor, animator or feet)."; return; }
            var claim = plan != null ? seat : data.Seat(Driver) ?? seat; // plain F claims the driver seat, Shift+F the seat itself
            var enter = plan != null ? plan.Enter : VehicleClips.Get(VehicleClips.Take(car.Data.Id, seat.id == Driver ? "enter_d" : "enter_p"));
            var idle = VehicleClips.Get(VehicleClips.Take(car.Data.Id, "idle"));
            if (enter == null || idle == null || !HasPose(enter) || !HasPose(idle))
            {
                Message = "No vehicle animation for this car.";
                Debug.LogWarning($"CarEntry: {car.Data.Id}: take {(enter == null ? "enter" : idle == null ? "idle" : "pose")} missing (Resources/player-vehicles.json, player-vehicles-pose.bytes)");
                return;
            }
            if (!EntryClaims.Engage(this)) return;
            approachMax = NextApproachSpeed > 0f ? NextApproachSpeed : WalkSpeed;
            NextApproachSpeed = 0f;
            Message = null;
            EndFadeOut();
            RestoreCollisions();
            Car = car;
            carData = data;
            ride = seatPlan = plan;
            entrySeat = seat;
            claimSeat = claim;
            exitSeat = null;
            enterClip = enter;
            idleClip = idle;
            Log.Begin(car.Data.Id);
            Log.EnterSeat = seat.id;
            Log.ClaimSeat = claim.id;
            Log.EnterDoor = enter.doorId ?? "";
            if (blend != null) blend.ResetMeasures();

            if (plan == null) car.Running = true; // a passenger does not start the engine
            car.Parked = true;
            car.Driverless = false; // a car he dived from and gets back into while it still creeps (lane car-dive)
            car.AcceptInput = false;
            IgnoreCar(car);

            // the chase camera at the F press, as the browser (smoothly here)
            if (follow != null) follow.enabled = false;
            if (chase != null)
            {
                chase.car = car;
                chase.enabled = true;
                chase.Snap();
            }
            BeginBlend(null, BlendWatch.Enter);

            // walk to the door
            float h = hips != null ? hips.position.y - transform.position.y : 0f;
            if (h > 0.6f && h < 1.2f) standingHips = h;
            approachLocal = CarFrame.Point(seat.anchors.approach);
            approachYawLocal = CarFrame.Yaw(seat.anchors.approachYaw);
            approachTime = 0f;
            facingTime = -1f;
            stillArms = stuckFor = noHeadway = 0f;
            shape = VehicleClips.Set?.Car(car.Data.Id);
            savedReadDevices = motor.readDevices;
            motor.readDevices = false;
            motor.Intent = default;
            savedSegment = feet.Segment;
            feet.FlushStances();
            feet.Segment = ApproachSegment;
            SetPhase(Phase.Approach);
            if (Flat(ApproachTarget(out _) - transform.position).magnitude < ApproachSkip)
            {
                Log.ApproachSkipped = true;
                StepFacing(0f);
            }
        }

        Vector3 ApproachTarget(out Vector3 facing)
        {
            Vector3 a = Car.Model.TransformPoint(approachLocal);
            a.y = transform.position.y;
            float yaw = Car.Model.eulerAngles.y + approachYawLocal;
            facing = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            return a;
        }

        void StepApproach(float dt)
        {
            approachTime += dt;
            if (facingTime >= 0f) { StepFacing(dt); return; }
            Vector3 a = ApproachTarget(out Vector3 f);
            Vector3 p = transform.position;
            Vector3 toA = Flat(a - p);
            float dist = toA.magnitude;
            bool timedOut = approachTime > WalkTimeout;
            stuckFor = dist < DoneRadius && motor.PlanarSpeed < DoneSpeed ? stuckFor + dt : 0f;
            noHeadway = motor.PlanarSpeed < DoneSpeed ? noHeadway + dt : 0f;
            if (dist > GiveUpBeyond && (timedOut || noHeadway > NoHeadwayAfter))
            {
                Cancel();
                Refuse(InTheWayMessage);
                return;
            }
            if (dist < ArriveRadius || stuckFor > StuckAfter || timedOut)
            {
                motor.Intent = default;
                if (timedOut) EndApproach(true); else StepFacing(0f);
                return;
            }
            Vector3 way = Flat(WayPoint(a, f, p) - p);
            if (way.sqrMagnitude < 1e-6f) way = toA;
            float speed = dist < ArriveRadius ? 0f : Mathf.Min(approachMax, SlowPerM * dist + SlowFloor);
            // a long frame does not carry him past the point, knees into the sill: he stops just short of it at any frame rate
            speed = Mathf.Min(speed, Mathf.Max(0f, dist - StopShort) / Mathf.Max(dt, 1e-4f));
            Vector3 local = Quaternion.Euler(0f, -motor.cameraYaw, 0f) * way.normalized; // PlayerIntent.Move is camera-relative
            motor.Intent = new PlayerIntent { Move = speed > 0f ? new Vector2(local.x, local.z) : Vector2.zero, Speed = speed,
                Stride = Mathf.Lerp(ShortSteps, 1f, Mathf.InverseLerp(ShortStepsAt, ShortStepsFrom, dist)) };
        }

        /// <summary>The point to walk to now, <see cref="LookAhead"/> down the line from <paramref name="p"/> to the door's
        /// approach point <paramref name="a"/> (facing <paramref name="f"/>): along the car with room for the arms and round its
        /// mirror, then in towards the door, so that the walk ends nearly facing the car.</summary>
        Vector3 WayPoint(Vector3 a, Vector3 f, Vector3 p)
        {
            Vector3 toA = Flat(a - p), along = toA - f * Vector3.Dot(toA, f);
            float left = along.magnitude, ahead = Mathf.Max(0f, left - LookAhead);
            float out_ = ApproachOut * Mathf.Sqrt(Mathf.Min(1f, ahead / ApproachOutFrom));
            if (left < 1e-3f) return a;
            Vector3 at = a - along * (ahead / left);
            if (shape != null && ahead > 0f)
            {
                // the room the car's side needs there, as a distance out from the approach point
                Vector3 here = Car.Model.InverseTransformPoint(p), there = Car.Model.InverseTransformPoint(at);
                float z0 = Mathf.Min(here.z, there.z), z1 = Mathf.Max(here.z, there.z);
                float need = shape.Side((z0 + z1) * 0.5f, (z1 - z0) * 0.5f + 0.2f) + WalkClear - Mathf.Abs(approachLocal.x);
                out_ = Mathf.Max(out_, need * Mathf.Clamp01(left / WalkClearUntil - 1f));
            }
            return at - f * out_;
        }

        /// <summary>At the door: turn to the car on the spot (the motor's own turn, the feet stepping), then the take.</summary>
        void StepFacing(float dt)
        {
            ApproachTarget(out Vector3 f);
            float yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, off = Mathf.Abs(Mathf.DeltaAngle(motor.Yaw, yaw));
            if (facingTime < 0f) { facingTime = 0f; facingFrom = off; }
            facingTime += dt;
            if (off > FacingDone && facingTime < FacingTimeout) { motor.Intent = new PlayerIntent { Face = yaw }; return; }
            Log.ApproachTurnDeg = facingFrom;
            Log.ApproachTurnSeconds = facingTime;
            EndApproach(false);
        }

        void EndApproach(bool timedOut)
        {
            Vector3 a = ApproachTarget(out Vector3 f);
            Log.ApproachSeconds = approachTime;
            Log.ApproachEndErrM = Flat(a - transform.position).magnitude;
            Log.ApproachEndYawErrDeg = Mathf.DeltaAngle(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, motor.Yaw);
            Log.ApproachTimedOut = timedOut;
            motor.Intent = default;
            feet.FlushStances();
            StartClip(enterClip, BlendIn, true);
            SetPhase(Phase.Entering);
        }

        // ---------------------------------------------------------------- clips

        bool HasPose(VehicleClip clip) => pose != null && pose.Has(clip);

        float BlendScale
        {
            get
            {
                switch (Tier)
                {
                    case "LOW": return 0.6f;
                    case "MINIMAL": return 0.35f;
                    default: return 1f;
                }
            }
        }

        /// <summary>How far the take has faded in, from the take before it or (entering) from the pose the player stood in.</summary>
        float FadeWeight => fadeDur <= 0f ? 1f : Mathf.Clamp01(fadeT / fadeDur);

        void StartClip(VehicleClip clip, float blendSeconds, bool warp, float startT = 0f)
        {
            if (!inClips)
            {
                pose.Hold();
                feet.FlushStances();
                feet.ik = false;
                motor.Intent = default;
                motor.enabled = false;
                motor.Controller.enabled = false;
                anim.SetFloat(SpeedId, 0f);
                anim.SetBool(GroundedId, true);
                transform.SetParent(Car.Model, true);
                inClips = true;
            }
            prev = cur;
            prevT = curT;
            prevLog = curLog;
            cur = clip;
            curT = startT;
            curEventT = startT > 0f ? startT : -1f;
            fadeT = 0f;
            fadeDur = blendSeconds * BlendScale;
            clipFrame = Time.frameCount;
            curLog = null;
            if (clip.kind != "idle")
            {
                curLog = new CarEntryLog.ClipLog { Take = clip.name, Kind = clip.kind, Seat = clip.seat, Door = clip.doorId ?? "", RealStart = Time.time };
                if (clip.kind == "enter") Log.Enter = curLog; else Log.Exit = curLog;
            }
            if (warp)
            {
                warpClip = clip;
                Vector3 start;
                float startYaw;
                if (clip.startRoot != null && clip.startRoot.Length >= 4)
                {
                    start = CarFrame.Point(clip.startRoot);
                    startYaw = CarFrame.Yaw(clip.startRoot[3]);
                }
                else
                {
                    clip.Root(0f, out Vector3 js, out float yr);
                    start = CarFrame.Point(js);
                    startYaw = CarFrame.Yaw(yr);
                }
                start += RideShift(clip, 0f); // a seat's borrowed take starts at its own door
                warpPos = transform.localPosition - start;
                warpYaw = Mathf.DeltaAngle(startYaw, transform.localEulerAngles.y);
                // the walking capsule floats its skin (2 cm) over the ground: that part goes at once, only a kerb waits for the seat
                int ground = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask;
                warpLift = Physics.Raycast(transform.position + Vector3.up * 0.3f, Vector3.down, out RaycastHit under, 0.3f + MaxLift, ground, QueryTriggerInteraction.Ignore)
                    ? Mathf.Clamp(transform.position.y - under.point.y, 0f, MaxLift) : 0f;
                if (curLog != null)
                {
                    curLog.StartErr = warpPos;
                    curLog.StartErrYawDeg = warpYaw;
                }
            }
            BindDoor(clip);
            if (clip == enterClip && pull != null) pullAt = OpenAt(clip);
            PoseRoot();
        }

        /// <summary>When the take's door first stands open <see cref="PullDoorOpen"/> of its swing (a third of the take without a door).</summary>
        static float OpenAt(VehicleClip clip)
        {
            if (clip.door == null || clip.door.Length == 0) return clip.duration * 0.3f;
            const int n = 120;
            float most = 0f;
            for (int i = 0; i <= n; i++) most = Mathf.Max(most, clip.Float(clip.door, clip.duration * i / n));
            if (most <= 0.01f) return clip.duration * 0.3f;
            for (int i = 0; i <= n; i++)
                if (clip.Float(clip.door, clip.duration * i / n) >= most * PullDoorOpen) return clip.duration * i / n;
            return clip.duration * 0.3f;
        }

        void StepClips(float dt)
        {
            if (cur == null) return;
            if (Time.frameCount != clipFrame)
            {
                curT += dt * cur.speed;
                fadeT += dt;
                if (prev != null) prevT += dt * prev.speed;
                if (!cur.loop) curT = Mathf.Min(curT, cur.duration + 1f);
                // a passenger's enter take holds its seated frame (the passenger side's goes on with a climb to the driver's seat)
                if (ride != null && cur == enterClip) curT = Mathf.Min(curT, ride.EnterEnd);
                if (seatPlan != null && prev == enterClip) prevT = Mathf.Min(prevT, seatPlan.EnterEnd);
            }
            if (pull != null && cur == enterClip && pullAt >= 0f && curT >= pullAt)
            {
                // the door is open: hold there while the driver is pulled out
                curT = pullAt;
                Pulling = true;
                if (!pull.Pulling(dt)) EndPull();
            }
            FireEvents();
            if (prev != null && FadeWeight >= 1f) { prev = null; prevLog = null; }
            PoseRoot();
            if (ride != null && cur == enterClip)
            {
                if (curT >= ride.EnterEnd && State == Phase.Entering) RideSeated();
                return;
            }
            if (cur.loop || curT < cur.duration) return;
            if (cur == enterClip) EnterDone();
            else if (cur == exitClip) HandBack();
        }

        void FireEvents()
        {
            if (cur.events == null) { curEventT = curT; return; }
            foreach (var e in cur.events)
            {
                if (e.t > curEventT && e.t <= curT)
                {
                    curLog?.Events.Add(new CarEntryLog.ClipEventLog { Name = e.name, T = e.t, Real = curLog != null ? Time.time - curLog.RealStart : 0f });
                    ClipEvent?.Invoke(e.name, e.t);
                }
            }
            curEventT = curT;
        }

        void RootOf(VehicleClip clip, float t, out Vector3 local, out float yaw)
        {
            clip.Root(t, out Vector3 js, out float yawRad);
            local = CarFrame.Point(js);
            yaw = CarFrame.Yaw(yawRad);
            local += RideShift(clip, t);
            if (clip == exitClip) local.y += exitLift * Smooth(exitFootOut, exitStand, t); // up a kerb or down from one as he stands up
            if (clip != warpClip) return;
            float k = 1f - Smooth(0f, StartEase, t), ky = 1f - Smooth(SeatEaseFrom, SeatEaseTo, t);
            local.x += warpPos.x * k;
            local.z += warpPos.z * k;
            local.y += warpLift * k + (warpPos.y - warpLift) * ky;
            yaw += warpYaw * k;
        }

        void PoseRoot()
        {
            RootOf(cur, curT, out Vector3 p, out float y);
            float w = FadeWeight;
            if (prev != null && w < 1f)
            {
                RootOf(prev, prevT, out Vector3 pp, out float py);
                p = Vector3.Lerp(pp, p, w);
                y = py + Mathf.DeltaAngle(py, y) * w;
            }
            transform.localPosition = p;
            transform.localRotation = Quaternion.Euler(0f, y, 0f);
        }

        void EnterDone()
        {
            if (curLog != null)
            {
                curLog.RealSeconds = Time.time - curLog.RealStart;
                curLog.Done = true;
            }
            StartClip(idleClip, BlendSeat, false);
            SetPhase(Phase.Seated);
            seatMeasureAt = Time.time + fadeDur + 0.05f;
            Car.Parked = false;
            Car.AcceptInput = true;
            Car.Running = true;
        }

        // ---------------------------------------------------------------- exit

        void TryExit()
        {
            Message = null;
            if (TryDive()) return;
            if (!Stopped(Car)) { Refuse(StopMessage); return; }
            if (Car.Model.up.y < UprightY) { TippedExit(); return; }
            if (ride != null) { TryRideExit(); return; }
            var order = new List<CarEntrySeat>();
            if (claimSeat != null) order.Add(claimSeat);
            foreach (var id in new[] { Driver, Passenger })
            {
                var s = carData.Seat(id);
                if (s != null && !order.Contains(s)) order.Add(s);
            }
            CarEntrySeat chosen = null;
            Vector3 floor = default;
            foreach (var s in order)
            {
                if (ExitTarget(Car, s, out floor, out _) && LandingFree(Car, ExitClipOf(s), floor.y)) { chosen = s; break; }
            }
            if (chosen == null)
            {
                // a dead engine cannot back him out of there: climb out any free side instead of being shut in for good
                if (!Car.Running) { TippedExit(); return; }
                Refuse(BlockedMessage);
                return;
            }
            var clip = ExitClipOf(chosen);
            if (clip == null || !HasPose(clip)) { Refuse("No vehicle animation for this car."); return; }

            exitSeat = chosen;
            exitClip = clip;
            exitFloorLocal = Car.Model.InverseTransformPoint(floor);
            clip.Root(clip.duration, out Vector3 endJs, out _);
            exitLift = exitFloorLocal.y - CarFrame.Point(endJs).y;
            exitFootOut = clip.EventTime("foot_out", clip.duration * 0.4f);
            exitStand = clip.EventTime("stand", clip.duration * 0.6f);
            Log.ExitSeat = chosen.id;
            Log.ExitDoor = clip.doorId ?? "";
            Car.AcceptInput = false;
            Car.Parked = true;
            Car.Running = false;

            // the on-foot camera at the F press, following the hips (smoothly here)
            if (chase != null) chase.enabled = false;
            if (follow != null)
            {
                follow.target = motor;
                follow.followPoint = hips;
                follow.followPointHeight = standingHips;
                motor.cameraYaw = Car.Model.eulerAngles.y;
                motor.cameraPitch = PlayerMotor.PitchStart;
                follow.enabled = true;
                follow.Snap();
            }
            BeginBlend(PlayerCamera.Fov, BlendWatch.Exit);
            StartClip(clip, string.IsNullOrEmpty(clip.startSeat) ? BlendOut : BlendClimb, false);
            SetPhase(Phase.Exiting);
        }

        VehicleClip ExitClipOf(CarEntrySeat seat) => VehicleClips.Get(VehicleClips.Take(Car.Data.Id, seat.id == Driver ? "exit_d" : "exit_p"));

        /// <summary>Room to stand where the exit clip ends: up to 0.7 m along the car from the seat's exit point, which
        /// <see cref="ExitTarget"/> (the browser's check) sweeps.</summary>
        bool LandingFree(PlayerCar car, VehicleClip clip, float ground, Vector3 shift = default)
        {
            if (clip == null) return true;
            clip.Root(clip.duration, out Vector3 js, out _);
            Vector3 p = car.Model.TransformPoint(CarFrame.Point(js) + shift);
            int n = Physics.OverlapCapsuleNonAlloc(new Vector3(p.x, ground + 0.3f, p.z), new Vector3(p.x, ground + 1.6f, p.z), LandingRadius, Overlaps,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!Own(Overlaps[i], car)) return false;
            return true;
        }

        void Refuse(string message)
        {
            Message = message;
            Log.Messages.Add(message);
        }

        /// <summary>
        /// The browser's exitTarget for <paramref name="seat"/> of <paramref name="car"/>: the floor point under the seat's exit
        /// point and the outward facing, or false when the floor is missing or steep or anything solid is in the way.
        /// </summary>
        public bool ExitTarget(PlayerCar car, CarEntrySeat seat, out Vector3 floorPoint, out Vector3 facing)
        {
            floorPoint = default;
            facing = Vector3.forward;
            if (seat?.exit == null || seat.entry == null || car == null || car.Model == null) return false;
            Vector3 exit = car.Model.TransformPoint(CarFrame.Point(seat.exit));
            Vector3 entry = car.Model.TransformPoint(CarFrame.Point(seat.entry));
            int city = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask;
            int solids = Physics.DefaultRaycastLayers;
            if (!Physics.Raycast(exit + Vector3.up * FloorUp, Vector3.down, out RaycastHit floor, FloorUp + FloorDown, city, QueryTriggerInteraction.Ignore)) return false;
            if (floor.normal.y < FloorNormalY) return false;
            Vector3 d = Flat(exit - entry);
            if (d.sqrMagnitude < 1e-8f) return false;
            d.Normalize();
            float ground = floor.point.y;
            Vector3 side = new Vector3(-d.z, 0f, d.x);
            foreach (float offset in new[] { -ExitRadius, 0f, ExitRadius })
            {
                Vector3 shift = side * offset;
                Vector3 end = exit + shift;
                foreach (float height in ExitHeights)
                {
                    float y = ground + height;
                    Vector3 from = entry + shift - d * ExitInside, to = end + d * ExitRadius;
                    from.y = y;
                    to.y = y;
                    if (Blocked(from, to, solids, car, true)) return false;
                }
                if (Blocked(new Vector3(end.x, ground + ColumnFrom, end.z), new Vector3(end.x, ground + ColumnTo, end.z), solids, car, true)) return false;
            }
            floorPoint = floor.point;
            facing = d;
            return true;
        }

        /// <summary>Anything but the player and <paramref name="ignore"/> between a and b. <paramref name="solid"/>: as Jolt
        /// (backfaces count, a ray starting inside a convex collider hits it): also backwards and a small sphere at a.</summary>
        bool Blocked(Vector3 a, Vector3 b, int mask, PlayerCar ignore, bool solid)
        {
            Vector3 d = b - a;
            float length = d.magnitude;
            if (length < 1e-5f) return false;
            d /= length;
            bool backfaces = Physics.queriesHitBackfaces;
            if (solid) Physics.queriesHitBackfaces = true;
            try
            {
                int n = Physics.RaycastNonAlloc(a, d, Hits, length, mask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++) if (!Own(Hits[i].collider, ignore)) return true;
                if (!solid) return false;
                n = Physics.RaycastNonAlloc(b, -d, Hits, length, mask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++) if (!Own(Hits[i].collider, ignore)) return true;
                n = Physics.OverlapSphereNonAlloc(a, 0.01f, Overlaps, mask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++) if (!Own(Overlaps[i], ignore)) return true;
                return false;
            }
            finally { Physics.queriesHitBackfaces = backfaces; }
        }

        bool Own(Collider c, PlayerCar car)
        {
            if (c == null) return true;
            if (c.transform.IsChildOf(transform)) return true;
            if (car == null) return false;
            if (car.Rig != null && c.attachedRigidbody != null && c.attachedRigidbody == car.Rig.Body) return true;
            return c.transform.IsChildOf(car.transform) || (car.Model != null && c.transform.IsChildOf(car.Model));
        }

        void HandBack()
        {
            if (curLog != null)
            {
                curLog.RealSeconds = Time.time - curLog.RealStart;
                curLog.Done = true;
            }
            Vector3 end = transform.position;
            float yaw = transform.eulerAngles.y;
            Vector3 floor = Car.Model.TransformPoint(exitFloorLocal);
            Vector3 land = Flat(end - floor).magnitude < NearFloor ? new Vector3(end.x, floor.y, end.z) : floor;
            if (curLog != null) curLog.HandBackErrM = Vector3.Distance(end, land);
            var car = Car;
            Stand(land, yaw);
            IgnoreCar(car);
            ignoreUntil = Time.time + ExitProtection;
            if (follow != null)
            {
                follow.followPoint = null;
                follow.Snap();
            }
            BeginBlend(PlayerCamera.Fov, BlendWatch.HandBack);
        }

        /// <summary>Puts the player back on its feet at <paramref name="at"/> (the end of every vehicle take, or a cancel).</summary>
        void Stand(Vector3 at, float yaw)
        {
            transform.SetParent(null, true);
            inClips = false;
            outClip = cur;
            outT = curT;
            outFrom = Time.time;
            outDur = BlendStand * BlendScale;
            cur = prev = null;
            curLog = prevLog = null;
            warpClip = null;
            curT = prevT = 0f;
            seatMeasureAt = -1f;
            armL?.Reset();
            armR?.Reset();
            if (motor != null)
            {
                motor.enabled = true;
                motor.Teleport(at, yaw);
                // the keys back whenever the game does not hold them: a hold that began or ended while he was in the car (a menu, a
                // screen, a tip) left the saved flag off once, and the player stood by the car with no controls (lane playtest-fix)
                motor.readDevices = savedReadDevices || readKeys;
                motor.Intent = default;
            }
            if (feet != null)
            {
                feet.ik = true;
                feet.ResetFeet();
                feet.Segment = outClip != null ? HandBackSegment : savedSegment;
            }
            Physics.SyncTransforms();
            if (anim != null) anim.Play(StandState, 0, 0f); // under the take's pose, which fades out (FadeOut)
            Car = null;
            ride = seatPlan = null;
            EntryClaims.Release(this);
            SetPhase(Phase.OnFoot);
        }

        void EndPull()
        {
            pull = null;
            pullAt = -1f;
            Pulling = false;
        }

        /// <summary>Stops whatever the entry is doing and stands the player where its root is (the car went away, or a caller
        /// needs the player back): the browser's abortEntry without the message.</summary>
        public void Cancel()
        {
            EndPull();
            if (State == Phase.OnFoot) return;
            if (Car != null)
            {
                // the car the player leaves stays parked with the engine off
                Car.Parked = true;
                Car.AcceptInput = false;
                if (ride == null) Car.Running = false;
            }
            if (State == Phase.Approach)
            {
                motor.Intent = default;
                motor.readDevices = savedReadDevices || readKeys;
                feet.FlushStances();
                feet.Segment = savedSegment;
                Car = null;
                ride = seatPlan = null;
                EntryClaims.Release(this);
                SetPhase(Phase.OnFoot);
            }
            else
            {
                Vector3 at = transform.position;
                if (Physics.Raycast(at + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 3f, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore))
                    at.y = hit.point.y;
                Stand(at, transform.eulerAngles.y);
            }
            ReleaseDoor();
            RestoreCollisions();
            if (chase != null) chase.enabled = false;
            if (follow != null)
            {
                follow.followPoint = null;
                follow.enabled = true;
                follow.Snap();
                BeginBlend(PlayerCamera.Fov, BlendWatch.None); // the follow camera does not write the field of view itself
            }
        }

        // ---------------------------------------------------------------- door

        /// <summary>The door node a take drives: a borrowed take turns its seat's own door.</summary>
        string DoorNodeOf(VehicleClip clip) => clip != null && ride?.Door != null && (clip == ride.Enter || clip == ride.Exit) ? ride.Door.node : clip?.doorNode;

        void BindDoor(VehicleClip clip)
        {
            bool own = ride?.Door != null && (clip == ride.Enter || clip == ride.Exit);
            if (!own && string.IsNullOrEmpty(clip.doorNode) && string.IsNullOrEmpty(clip.doorId)) return;
            var info = own ? ride.Door : carData?.Door(clip.doorId) ?? carData?.DoorByNode(clip.doorNode);
            string node = own ? info.node : !string.IsNullOrEmpty(clip.doorNode) ? clip.doorNode : info?.node;
            if (string.IsNullOrEmpty(node)) return;
            if (door != null && door.Node == node && door.T != null) return;
            ReleaseDoor();
            var t = FindDeep(Car.Model, node);
            if (t == null) { Debug.LogWarning($"CarEntry: {Car.Data.Id} has no door node {node}"); return; }
            // a door opened by hand (E): the drive takes it over where it stands and holds it there until the take opens it as far
            float held = CarPanels.Find(Car)?.Claim(node) ?? 0f;
            var prefab = CarCatalog.Model(Car.Data.Id);
            var closed = prefab != null ? FindDeep(prefab.transform, node) : null;
            float open = info != null ? info.openAngle : clip.openAngle;
            door = new DoorDrive
            {
                Node = node,
                T = t,
                ClosedBase = closed != null ? closed.localRotation : t.localRotation,
                OpenAngle = open,
                OpenSeconds = info != null && info.openSeconds > 0f ? info.openSeconds : 1f,
                Hinge = info?.pivot != null && info.pivot.Length >= 3 ? CarFrame.Point(info.pivot) : Vector3.zero,
                DamageRot = t.localRotation,
                LastWrite = t.localRotation,
                F = held,
                Held = held,
                HeldUntil = held > 0f ? OpenAt(clip) : -1f,
            };
            door.DamageF = CarFrame.DoorFraction(door.ClosedBase, t.localRotation, open);
        }

        void DoorUpdate(float dt)
        {
            if (door == null) return;
            if (door.T == null) { door = null; return; }
            Quaternion now = door.T.localRotation;
            if (Quaternion.Angle(now, door.LastWrite) > 0.01f)
            {
                // the damage binding turned the door (a crash opened or reset it): keep that as the damage pose
                door.DamageRot = now;
                door.DamageF = CarFrame.DoorFraction(door.ClosedBase, now, door.OpenAngle);
                door.LastWrite = now;
            }
            float target = DoorTarget(out bool driven, out var log);
            if (door.Held > 0f)
            {
                if (!driven || target >= door.Held || curT >= door.HeldUntil) door.Held = 0f;
                else target = door.Held;
            }
            door.Driven = driven;
            door.F = Mathf.MoveTowards(door.F, target, dt / Mathf.Max(0.05f, door.OpenSeconds));
            if (log != null) log.DoorMaxDeg = Mathf.Max(log.DoorMaxDeg, Mathf.Max(door.F, door.DamageF) * Mathf.Abs(door.OpenAngle) * Mathf.Rad2Deg);
        }

        float DoorTarget(out bool driven, out CarEntryLog.ClipLog log)
        {
            driven = false;
            log = null;
            if (cur != null && DoorNodeOf(cur) == door.Node)
            {
                driven = true;
                log = curLog;
                return cur.Float(cur.door, curT);
            }
            if (prev != null && DoorNodeOf(prev) == door.Node && FadeWeight < 1f)
            {
                driven = true;
                log = prevLog;
                return prev.Float(prev.door, prevT);
            }
            return 0f;
        }

        void DoorWrite()
        {
            if (door == null) return;
            if (door.T == null) { door = null; return; }
            if (door.T.gameObject.activeInHierarchy)
            {
                Quaternion q = CarFrame.Door(door.ClosedBase, door.OpenAngle, Mathf.Max(door.F, door.DamageF));
                door.T.localRotation = q;
                door.LastWrite = q;
            }
            if (!door.Driven && door.F <= 0f) ReleaseDoor();
        }

        void ReleaseDoor()
        {
            if (door == null) return;
            if (door.T != null && door.T.gameObject.activeInHierarchy) door.T.localRotation = door.DamageRot;
            if (Car != null) CarPanels.Find(Car)?.Unclaim(door.Node);
            door = null;
        }

        // ---------------------------------------------------------------- hands

        /// <summary>LateUpdate, after the door is turned: both hands onto their targets, from the take's pose.</summary>
        void HandsUpdate()
        {
            if (!HasHandIk || Car == null || Car.Model == null) return;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            SolveHand(armL, true, out float wl, out bool doorL);
            SolveHand(armR, false, out float wr, out bool doorR);
            Log.AddHandIk((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            MeasureHand(armL, palmL, true, wl, doorL);
            MeasureHand(armR, palmR, false, wr, doorR);
        }

        void SolveHand(LimbIK arm, bool left, out float weight, out bool onDoor)
        {
            float w = FadeWeight;
            Hand(cur, curT, left, out Vector3 target, out weight, out onDoor);
            if (prev != null && w < 1f)
            {
                Hand(prev, prevT, left, out Vector3 from, out float fromWeight, out _);
                // a take that does not hold anything has no say in where the hand goes, only in how much
                float sum = fromWeight * (1f - w) + weight * w;
                target = sum > 1e-5f ? Vector3.Lerp(from, target, weight * w / sum) : target;
                weight = sum;
            }
            else weight *= w; // fading in from the Animator
            arm.Solve(target, weight);
        }

        /// <summary>A hand that should be holding on (weight 1, no cross-fade): how far the wrist is from its target, and the
        /// palm from the real thing (the car's handle, inner handle or wheel rim as they stand).</summary>
        void MeasureHand(LimbIK arm, Transform palm, bool left, float weight, bool onDoor)
        {
            if (weight < 0.999f || FadeWeight < 1f) return;
            string contact = Contact(onDoor);
            float gap = -1f;
            if (palm != null)
            {
                Vector3 p = Car.Model.InverseTransformPoint(palm.position);
                var seat = (cur.IsEnter ? entrySeat : cur.IsExit ? exitSeat : claimSeat)?.anchors;
                if (contact == HandWheel) gap = RimDistance(p, claimSeat?.anchors?.wheel);
                else if (contact == HandHandle) gap = DoorPointDistance(p, seat?.handle);
                else if (contact == HandInner) gap = DoorPointDistance(p, seat?.innerHandle);
            }
            Log.AddHand(cur.kind, left ? "L" : "R", contact, curT, arm.ErrorM, arm.OutOfReach, gap);
            if (measureOverlap && door != null && shape != null && cur.holds != null) MeasureTips(left, contact);
        }

        /// <summary>While the take's fingers are on the handle or the lever: the fingertips' skin from its box, on the door as it stands.</summary>
        void MeasureTips(bool left, string contact)
        {
            foreach (var h in cur.holds)
            {
                if (h.hand != (left ? "L" : "R") || h.what != contact || curT < h.from || curT > h.to) continue;
                float[] c = contact == HandHandle ? shape.handle : contact == HandInner ? shape.lever : null;
                float[] e = contact == HandHandle ? shape.handleHalf : shape.leverHalf;
                if (c == null || c.Length < 3 || e == null || e.Length < 3) continue;
                Vector3 centre = CarFrame.Point(c), half = new Vector3(e[0], e[1], e[2]);
                if (door.Hinge.x < 0f) centre.x = -centre.x; // the passenger's door
                if (ProbeOf(Car).Fingertips(left, ToClosedDoor, centre, half, out float mean, out float nearest))
                    Log.AddTips(cur.kind, h.hand, contact, curT, mean, nearest);
            }
        }

        /// <summary>A world point in the car's frame, turned back with the door to where it would be on the shut one.</summary>
        Vector3 ToClosedDoor(Vector3 world)
        {
            float degrees = door.OpenAngle * Mathf.Max(door.F, door.DamageF) * Mathf.Rad2Deg;
            return door.Hinge + Quaternion.AngleAxis(degrees, Vector3.up) * (Car.Model.InverseTransformPoint(world) - door.Hinge);
        }

        public const string HandHandle = "handle", HandInner = "inner-handle", HandWheel = "wheel", HandFrame = "door-frame", HandPush = "door-push";

        /// <summary>What a full-weight hand contact holds: the takes go handle, roof edge, inner handle, wheel (enter) and wheel,
        /// inner handle, roof edge, push the door (exit).</summary>
        string Contact(bool onDoor)
        {
            if (cur.IsIdle) return HandWheel;
            float seat = cur.EventTime("seat_contact", 3.05f), stand = cur.EventTime("stand", 2.5f), foot = cur.EventTime("foot_out", 1.6f);
            if (cur.IsEnter) return onDoor ? (curT < seat ? HandHandle : HandInner) : (curT < seat ? HandFrame : HandWheel);
            return onDoor ? (curT < stand ? HandInner : HandPush) : (curT < foot - 0.1f ? HandWheel : HandFrame);
        }

        float DoorPointDistance(Vector3 p, float[] js)
        {
            if (js == null || js.Length < 3 || door == null) return -1f;
            float degrees = -door.OpenAngle * Mathf.Max(door.F, door.DamageF) * Mathf.Rad2Deg;
            return Vector3.Distance(p, door.Hinge + Quaternion.AngleAxis(degrees, Vector3.up) * (CarFrame.Point(js) - door.Hinge));
        }

        /// <summary>From a car-local point to the steering wheel's rim (anchors.js wheelGrip: the circle leans back by tilt).</summary>
        static float RimDistance(Vector3 p, CarEntryWheel wheel)
        {
            if (wheel?.center == null || wheel.center.Length < 3 || wheel.radius <= 0f) return -1f;
            Vector3 c = CarFrame.Point(wheel.center), n = new Vector3(0f, Mathf.Sin(wheel.tilt), Mathf.Cos(wheel.tilt));
            Vector3 flat = Vector3.ProjectOnPlane(p - c, n);
            return flat.sqrMagnitude < 1e-8f ? wheel.radius : Vector3.Distance(p, c + flat.normalized * wheel.radius);
        }

        void Hand(VehicleClip clip, float t, bool left, out Vector3 world, out float weight, out bool onDoor)
        {
            onDoor = false;
            float[] track = left ? clip.handL : clip.handR;
            if (track == null || track.Length < 3)
            {
                world = transform.position;
                weight = 0f;
                return;
            }
            Vector3 local = CarFrame.Point(clip.Vec3(track, t));
            weight = Mathf.Clamp01(clip.Float(left ? clip.handLW : clip.handRW, t));
            bool doorHand = clip.Step(left ? clip.handLDoor : clip.handRDoor, t) > 0.5f;
            if (ride != null)
            {
                // a borrowed take: the hand on the door moves with the door, the other with the body; none holds the wheel
                local += doorHand ? ride.DoorShift : RideShift(clip, t);
                if (!doorHand && RideWheel(clip, t)) weight = 0f;
                if (doorHand && ride.Far) weight *= 1f - RideK(clip, t);
            }
            if (door != null && DoorNodeOf(clip) == door.Node && doorHand)
            {
                onDoor = true;
                // on the door: follow the door's actual opening, not the baked one (anchors.js door-mounted anchors)
                float baked = clip.Float(clip.door, t), actual = Mathf.Max(door.F, door.DamageF);
                float degrees = -door.OpenAngle * (actual - baked) * Mathf.Rad2Deg;
                local = door.Hinge + Quaternion.AngleAxis(degrees, Vector3.up) * (local - door.Hinge);
            }
            world = Car.Model.TransformPoint(local);
        }

        // ---------------------------------------------------------------- measures

        void Probe()
        {
            CarEntryLog.ClipLog log;
            float t;
            if (cur.kind != "idle") { log = curLog; t = curT; }
            else if (prev != null && prev.kind != "idle" && FadeWeight < 1f) { log = prevLog; t = prevT; }
            else return;
            if (log == null) return;
            var probe = ProbeOf(Car);
            Log.ProbeFit = probe.Fit;
            probe.Sample(log.Overlap, Mathf.Min(t, log.Kind == "enter" ? enterClip.duration : exitClip != null ? exitClip.duration : t));
        }

        CarOverlapProbe ProbeOf(PlayerCar car)
        {
            if (!probes.TryGetValue(car, out var probe))
            {
                var dead = new List<PlayerCar>();
                foreach (var k in probes.Keys) if (k == null) dead.Add(k);
                foreach (var k in dead) { probes[k].Dispose(); probes.Remove(k); }
                probe = new CarOverlapProbe(transform, car.Model);
                probes[car] = probe;
            }
            return probe;
        }

        void BeginBlend(float? fov, BlendWatch what)
        {
            if (blend == null) return;
            blend.Begin(fov, Car != null ? Car.Model : null);
            watch = what;
        }

        void WatchBlend()
        {
            if (blend == null) return;
            Log.CameraMaxStepDeg = Mathf.Max(Log.CameraMaxStepDeg, blend.MaxStepDeg);
            if (watch == BlendWatch.None || blend.Active) return;
            switch (watch)
            {
                case BlendWatch.Enter: Log.EnterBlendS = blend.LastBlendSeconds; break;
                case BlendWatch.Exit: Log.ExitBlendS = blend.LastBlendSeconds; break;
                case BlendWatch.HandBack: Log.HandBackBlendS = blend.LastBlendSeconds; break;
            }
            watch = BlendWatch.None;
        }

        // ---------------------------------------------------------------- collisions, origin, helpers

        void IgnoreCar(PlayerCar car)
        {
            var controller = motor != null ? motor.Controller : null;
            if (controller == null || car == null || car.Rig == null || car.Rig.Colliders == null) return;
            foreach (var box in car.Rig.Colliders)
            {
                if (box == null) continue;
                Physics.IgnoreCollision(controller, box, true);
                if (!ignored.Contains(box)) ignored.Add(box);
            }
        }

        void RestoreCollisions()
        {
            var controller = motor != null ? motor.Controller : null;
            if (controller != null)
                foreach (var c in ignored) if (c != null) Physics.IgnoreCollision(controller, c, false);
            ignored.Clear();
            ignoreUntil = -1f;
        }

        void OnShifted(Vector3 delta)
        {
            for (int i = Cars.Count - 1; i >= 0; i--)
            {
                if (Cars[i] == null) { Cars.RemoveAt(i); continue; }
                Cars[i].Shift(delta);
            }
            if (feet != null && shiftFeet) feet.Shift(delta);
            if (follow != null) follow.Snap();
            if (chase != null) chase.Snap();
            if (blend != null) blend.Shift(delta);
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        static float Smooth(float a, float b, float t)
        {
            float x = Mathf.Clamp01((t - a) / (b - a));
            return x * x * (3f - 2f * x);
        }

        public static Transform FindDeep(Transform root, string name)
        {
            if (root == null) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var found = FindDeep(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
