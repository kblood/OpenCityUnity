// CarJack: the player steals a traffic car on foot (the browser's carjack, src/game/city/life.js setAmbientEntry and
// src/game/vehicles/index.js, without its paired mocap).
//  - Candidate: a traffic car going at most MaxSpeed (5 m/s, 18 km/h, BACKLOG 46; the browser's CARJACK_SPEED was 2.2 m/s) whose
//    driver's or front passenger's door entry point (player-vehicles.json `cars`, the same three models as the parked cars) is
//    within the car's entryRange + ReachExtra of the feet, with a clear line to it. It takes F through EntryClaims like CarEntry and
//    BikeEntry; prompt "F  Steal car". From the passenger's door the driver gets out of his own at once and the player climbs across.
//    An empty car (a police car whose crew was killed) is taken without a driver.
//  - At F: the car leaves the traffic (IStreet.Take) and a player car of its model and paint takes its place, rolling at its speed,
//    held parked; a crowd body sits in the driver's seat (the seated take); CarEntry.EnterTaken walks the player to the driver's
//    door and plays the enter take, which holds with the door open while this pulls the driver out: the driver's exit take,
//    faster and dragged out from the car, then a stumble away (the pose eases back to the body's own idle while it is pushed
//    on and leans), then the street makes it a pedestrian who runs (IStreet.Joins). The take then carries on into the seat.
//  - The stolen car is an ordinary player car from then on: registered with CarEntry, so it stays parked where the player leaves it.
//  - Lane car-dive (BACKLOG 46): a car going faster than that but under CarjackOdds.HoldMaxMps (25 km/h) is jacked on the move: "Hold F
//    Jack car" within ChaseReach of its door. Holding F (pad X) the player runs alongside to the door (the motor driven from here,
//    faster than his sprint, up to ChaseRun); at NoticeMetres the driver notices (GameSystems CarjackOdds, the same answer for the same
//    car): most stop (IReacts.Brake) and are pulled out as above, some floor it and get away (IReacts.Flee; Attempted, a menacing the
//    street may see), and some, here or at a standstill, hold on to the wheel: a struggle at the open door (DriverState.Resisting,
//    Resisted: the host hurts the player a little) before they are pulled out. Letting go of F, the car getting away (ChaseLoseM) or
//    ChaseSeconds gone ends the run with the player's controls back.
//  - Lane car-dive, the crew-down follow-up from polish-4: the candidate is the door the player faces as well as the nearest one
//    (EntryClaims.Score towards each door), so of two emptied police cars the one he walks up to gets the prompt; a new candidate is
//    logged ("[carjack] prompt -> id").

using System;
using System.Collections.Generic;
using GameSystems.Traffic;
using OpenCity.Player;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Vehicles
{
    /// <summary>Steals a slow traffic car (see the note at the top of this file). Sits on the player root next to <see cref="CarEntry"/>.</summary>
    [DefaultExecutionOrder(-49)]
    [DisallowMultipleComponent]
    public sealed class CarJack : MonoBehaviour, CarEntry.IPullOut
    {
        /// <summary>
        /// A traffic car is taken at up to this speed (m/s, 18 km/h, BACKLOG 46): it brakes to a stop with its driver in it while the player
        /// goes to the door. Lane playtest-fix: up to then only 2.2 m/s (the browser's CARJACK_SPEED), and the owner could take nothing
        /// that moved, nor anything from the pavement side (the driver's door only), nor a car that stood at a red light but pulled away as
        /// he came; the play-session's own carjack had hidden it by halting the car it walked to.
        /// </summary>
        public const float MaxSpeed = 5f, NearRadius = 10f;
        /// <summary>Added to the car's entryRange for a traffic car's door (m): it may be moving, and a car stopped in the next lane is
        /// as far as the kerb lets him come.</summary>
        public const float ReachExtra = 1f;
        /// <summary>"F  Steal car" with the player's own key.</summary>
        public static string StealPrompt => KeyBindings.Prompt(Act.Enter, "Steal car");
        /// <summary>Lane car-dive: a car faster than <see cref="MaxSpeed"/> is jacked on the move up to this speed (m/s, 25 km/h), F held.</summary>
        public static readonly float HoldMaxSpeed = (float)CarjackOdds.HoldMaxMps;
        /// <summary>"Hold F  Jack car" with the player's own key.</summary>
        public static string HoldPrompt
        {
            get
            {
                if (holdPrompt == null || holdVersion != KeyBindings.Version || !ReferenceEquals(holdSet, KeyBindings.Set))
                {
                    holdVersion = KeyBindings.Version;
                    holdSet = KeyBindings.Set;
                    holdPrompt = "Hold " + KeyBindings.Prompt(Act.Enter, "Jack car");
                }
                return holdPrompt;
            }
        }
        static string holdPrompt;
        static int holdVersion;
        static object holdSet;
        /// <summary>A moving car's door is offered from this far (m), and the run ends when it gets this far away (m), or after this long (s).</summary>
        public const float ChaseReach = 6f, ChaseLoseM = 12f, ChaseSeconds = 6f;
        /// <summary>The run alongside goes at up to this speed (m/s; a sprint burst, faster than the on-foot sprint), and the walk to the
        /// braking car's door after it at up to this one.</summary>
        public const float ChaseRun = 8f, ChaseApproach = 3.2f;
        /// <summary>F may be let go this long (s) without ending the run (a key bounce, the pad's X re-pressed).</summary>
        public const float ChaseGrace = 0.25f;
        /// <summary>A driver who complies stops for this long (s) as the player reaches the door.</summary>
        public const float BrakeSeconds = 5f;
        /// <summary>The driver's exit take runs this much faster: he is pulled.</summary>
        public const float PullSpeed = 1.7f;
        /// <summary>Once his feet are out he is dragged this far out from the car and towards its back (m), so he ends clear of the player.</summary>
        public const float DragOut = 0.85f, DragBack = 0.25f;
        /// <summary>The stumble: this long (s), this far on (m), this much lean (degrees).</summary>
        public const float StumbleSeconds = 0.9f, StumbleM = 0.9f, StumbleDeg = 16f;
        /// <summary>Added to the door distance it claims F with: a parked car's door at about the same distance wins (a traffic car
        /// queued beside a parked one).</summary>
        public const float ParkedFirst = 0.5f;

        /// <summary>A traffic car as the street hands it over: id, model (Mote, Vireo or Halden), paint (hex), place (engine frame, road
        /// height) and speed (m/s).</summary>
        public struct TrafficCar
        {
            public string Id, Model, Paint;
            public Vector3 Position;
            public Quaternion Rotation;
            public float Speed;
            /// <summary>Nobody at the wheel (a police car whose crew was killed): taken without a pull-out.</summary>
            public bool Empty;
        }

        /// <summary>What the carjack needs from the street: the traffic and the crowd.</summary>
        public interface IStreet
        {
            /// <summary>The traffic cars within <paramref name="radius"/> m of <paramref name="at"/>.</summary>
            void Near(Vector3 at, float radius, List<TrafficCar> into);
            /// <summary>Takes the car out of the traffic for good; false when it is gone.</summary>
            bool Take(string id, out TrafficCar car);
            /// <summary>A humanoid body to play the driver (an Animator below it; none of its own behaviours running), and who it is
            /// for <see cref="Joins"/>; null: the car is empty.</summary>
            GameObject Driver(out object who);
            /// <summary>The driver, on his feet at <paramref name="feet"/> facing <paramref name="yaw"/> (degrees), becomes a pedestrian
            /// who runs from <paramref name="from"/>. The street owns <paramref name="body"/> from here.</summary>
            void Joins(GameObject body, object who, Vector3 feet, float yaw, Vector3 from);
        }

        public enum DriverState { None, Seated, Pulled, Stumbling, Resisting }

        /// <summary>Lane car-dive: what the street may do for a moving car's driver (StreetJack implements it; without it a jacked car
        /// keeps its pace and a fleeing driver simply gets away).</summary>
        public interface IReacts
        {
            /// <summary>The driver brakes to a stop for <paramref name="seconds"/>.</summary>
            void Brake(string id, float seconds);
            /// <summary>The driver floors it away from the player.</summary>
            void Flee(TrafficCar car);
        }

        public IStreet Street;
        /// <summary>Read F from the devices (off: only <see cref="Press"/>).</summary>
        public bool readKeys = true;
        public string Prompt { get; private set; }
        /// <summary>The last car stolen, cars stolen, drivers handed to the street.</summary>
        public PlayerCar Stolen { get; private set; }
        /// <summary>The traffic id of the last car taken (the one F picked, which need not be the one the player aimed at).</summary>
        public string StolenId { get; private set; }
        /// <summary>The seat whose door the last carjack went through (<see cref="CarEntry.Driver"/>, or the front passenger's from the pavement side).</summary>
        public string StolenThrough { get; private set; }
        /// <summary>The seat whose door the candidate's nearest door is (set with <see cref="Candidate(out TrafficCar, out float)"/>).</summary>
        public string CandidateSeat { get; private set; }
        /// <summary>The traffic id of the car whose door that is (null when none is in reach).</summary>
        public string CandidateId { get; private set; }
        public int Steals { get; private set; }
        public int DriversOut { get; private set; }
        /// <summary>Where the last driver joined the street.</summary>
        public Vector3 LastDriverAt { get; private set; }
        public DriverState Driver => body == null ? DriverState.None : state;
        /// <summary>The driver's body while it plays (null otherwise).</summary>
        public Transform DriverBody => body != null ? body.transform : null;
        public event Action<PlayerCar> CarStolen;
        /// <summary>A car was taken (after <see cref="CarStolen"/>, once its driver, if it had one, is in the seat): the car and whether a driver was pulled out of it
        /// (the crime the wanted level hears of).</summary>
        public event Action<PlayerCar, bool> Jacked;
        /// <summary>Lane car-dive: a driver saw the player coming at his door and floored it (the car, where the player was).</summary>
        public event Action<TrafficCar, Vector3> Attempted;
        /// <summary>Lane car-dive: a driver held on and fought at the door before he was pulled out.</summary>
        public event Action<PlayerCar> Resisted;

        /// <summary>Tests and the smoke: every driver answers this way (null: CarjackOdds by the car's id).</summary>
        public CarjackResponse? Force;
        /// <summary>F held from code (the smoke and tests; with readKeys the key and the pad's X count too).</summary>
        public bool HoldByCode;
        /// <summary>Running alongside a moving car to its door (F held).</summary>
        public bool Chasing { get; private set; }
        public string ChaseId => Chasing ? chaseId : null;
        /// <summary>Runs begun, the drivers who fled, the drivers who fought, how the last driver answered and why the last run ended.</summary>
        public int Chases { get; private set; }
        public int Flees { get; private set; }
        public int Resists { get; private set; }
        public CarjackResponse? LastResponse { get; private set; }
        public string LastChaseEnd { get; private set; } = "";
        /// <summary>The fastest the last jacked car went while the player ran for it, and its speed when he took it (m/s).</summary>
        public float LastChaseTopSpeed { get; private set; }
        public float LastTakenSpeed { get; private set; }

        CarEntry entry;
        PlayerMotor motor;
        bool queuedPress;
        readonly List<TrafficCar> near = new List<TrafficCar>();

        GameObject body;
        object who;
        Animator bodyAnim;
        VehiclePose bodyPose;
        VehicleClip seatClip, outClip;
        PlayerCar car;
        DriverState state;
        float t, footOut, release;
        Vector3 outward, stumbleFrom, stumbleDir;
        float stumbleYaw, startYaw;
        // the driver's own door while he gets out by himself (taken from the passenger's side, or the entry called off): CarEntry
        // turns only the door of the player's take, so this turns his along exit_d's door curve and shuts it as he stumbles off
        Transform ownDoor;
        Quaternion ownDoorClosed;
        float ownDoorOpen, ownDoorF;
        bool ownDoorDriven;
        static readonly int SpeedId = Animator.StringToHash("Speed");

        // the run alongside a moving car
        string chaseId, chaseSeat, lastCandidate;
        float chaseAt, chaseUnheld, chaseTop;
        bool chaseNoticed, chaseReadWas;
        CarjackResponse chaseResponse;
        // the answer of the car being stolen now (Resist: a struggle at the door first)
        bool resistPending;

        void Awake()
        {
            entry = GetComponent<CarEntry>();
            motor = GetComponent<PlayerMotor>();
        }

        void OnDestroy()
        {
            if (Chasing) EndChase("gone");
            EntryClaims.Release(this);
            if (body != null) Destroy(body);
        }

        /// <summary>An F tap from code: acted on in the next Update like the key.</summary>
        public void Press() => queuedPress = true;

        void Update()
        {
            bool press = queuedPress;
            queuedPress = false;
            Prompt = null;
            CandidateId = null;
            if (Chasing) { StepChase(Time.deltaTime); return; }
            if (entry == null || Street == null || entry.State != CarEntry.Phase.OnFoot || entry.Diving) { NoteCandidate(null); return; }
            if (EntryClaims.Engaged != null) return;
            if (motor != null && motor.isActiveAndEnabled && !motor.Grounded) return;
            if (!Candidate(out var target, out float metres, out string seat)) { NoteCandidate(null); return; }
            CandidateSeat = seat;
            CandidateId = target.Id;
            NoteCandidate(target.Id);
            EntryClaims.Offer(this, EntryClaims.Score(metres, transform.position, transform.forward, target.Position, ParkedFirst));
            if (!EntryClaims.Wins(this)) return;
            bool moving = CarjackOdds.NeedsHold(target.Speed);
            Prompt = moving ? HoldPrompt : StealPrompt;
            if (!press && !(readKeys && FootPressed()) && !(moving && HoldByCode)) return;
            if (moving) BeginChase(target, seat);
            else Steal(target, seat);
        }

        void NoteCandidate(string id)
        {
            if (id == lastCandidate) return;
            lastCandidate = id;
            if (id != null) Debug.Log($"[carjack] prompt -> {id}");
        }

        // get-in held on foot (F or the pad's X as bound), not while LT + X reloads
        static bool FootHeld() => KeyBindings.Held(Act.Enter, Ctx.Foot) && !KeyBindings.Held(Act.Reload, Ctx.Foot);

        // F or Shift+F, pad X or LB + X; LT held: X reloads (LT + X yields)
        static bool FootPressed() => KeyBindings.EnterOnFoot();

        /// <summary>The nearest traffic car slow enough whose driver's door is in reach, and how far that door is from the feet (m).</summary>
        public bool Candidate(out TrafficCar best, out float bestMetres) => Candidate(out best, out bestMetres, out _);

        /// <summary>The nearest traffic car slow enough (<see cref="MaxSpeed"/>) with a front door in reach (the car's entryRange plus
        /// <see cref="ReachExtra"/>, a clear line to it): the driver's door, or the front passenger's from the pavement side (lane
        /// playtest-fix). How far that door is from the feet (m), and whose door it is.</summary>
        public bool Candidate(out TrafficCar best, out float bestMetres, out string bestSeat)
        {
            best = default;
            bestMetres = float.MaxValue;
            bestSeat = null;
            if (Street == null) return false;
            Vector3 feet = transform.position;
            Vector3 forward = transform.forward;
            near.Clear();
            Street.Near(feet, NearRadius, near);
            bool found = false;
            float bestScore = float.MaxValue;
            foreach (var c in near)
            {
                if (c.Speed > HoldMaxSpeed || string.IsNullOrEmpty(c.Model)) continue;
                var data = CarEntryData.Car(c.Model);
                if (data == null) continue;
                // a moving car (F held, lane car-dive) is offered from further: the player runs to its door
                float reach = CarjackOdds.NeedsHold(c.Speed) ? ChaseReach : data.entryRange + ReachExtra;
                foreach (string id in Doors)
                {
                    var seat = data.Seat(id);
                    if (seat?.entry == null || !seat.HasAnchors) continue;
                    Vector3 door = c.Position + c.Rotation * CarFrame.Point(seat.entry);
                    float d = Vector3.Distance(feet, door);
                    if (d > reach) continue;
                    // the door he faces as well as the nearest (lane car-dive, the crew-down follow-up: of two emptied police cars the
                    // prompt went to the one behind him when its door was a little nearer)
                    float score = EntryClaims.Score(d, feet, forward, door);
                    if (score >= bestScore) continue;
                    if (Blocked(feet + Vector3.up * CarEntry.SightLift, door + Vector3.up * CarEntry.SightLift)) continue;
                    best = c;
                    bestMetres = d;
                    bestScore = score;
                    bestSeat = id;
                    found = true;
                }
            }
            return found;
        }

        static readonly string[] Doors = { CarEntry.Driver, CarEntry.Passenger };

        static readonly RaycastHit[] Hits = new RaycastHit[16];

        /// <summary>Anything of the city (not a traffic car, not the player) between a and b, or a car of the player's kind (a parked
        /// car: lane playtest-fix, the passenger's door of a car in the near lane is in reach across a parked car from the pavement,
        /// and the walk to it would only run into that car).</summary>
        bool Blocked(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float length = d.magnitude;
            if (length < 1e-4f) return false;
            int n = Physics.RaycastNonAlloc(a, d / length, Hits, length, Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!Hits[i].collider.transform.IsChildOf(transform)) return true;
            n = Physics.RaycastNonAlloc(a, d / length, Hits, length, PhysicsLayers.VehicleMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (!Hits[i].collider.transform.IsChildOf(transform) && Hits[i].collider.GetComponentInParent<PlayerCar>() != null) return true;
            return false;
        }

        /// <summary>Takes <paramref name="target"/> out of the traffic and the player into it through the driver's door (the F press).</summary>
        public bool Steal(TrafficCar target) => Steal(target, CarEntry.Driver);

        /// <summary>Takes <paramref name="target"/> out of the traffic and the player into it through the door of <paramref name="seatId"/>:
        /// at the driver's door he pulls the driver out; at the front passenger's the driver bails out of his own door as the player
        /// comes, and the player climbs across once he is out.</summary>
        public bool Steal(TrafficCar target, string seatId)
        {
            if (entry == null || Street == null || entry.State != CarEntry.Phase.OnFoot || entry.Diving) return false;
            if (!Street.Take(target.Id, out var taken)) return false;
            // how the driver answers (lane car-dive): a standing car's never flees; one who fights does so at his own door only
            var answer = Force ?? CarjackOdds.For(target.Id, taken.Speed, false);
            if (answer == CarjackResponse.Flee) answer = CarjackResponse.Comply;
            LastResponse = answer;
            LastTakenSpeed = taken.Speed;
            var spawned = PlayerCar.Spawn(taken.Model, taken.Position + Vector3.up * 0.1f, taken.Rotation, null, string.IsNullOrEmpty(taken.Paint) ? PlayerCar.DefaultPaint : taken.Paint);
            spawned.AcceptInput = false;
            spawned.Parked = true;
            spawned.Running = true;
            if (spawned.Rig?.Body != null && taken.Speed > 0.05f) spawned.Rig.Body.linearVelocity = taken.Rotation * Vector3.forward * taken.Speed;
            CarEntry.Register(spawned);
            Stolen = spawned;
            StolenId = target.Id;
            StolenThrough = seatId == CarEntry.Passenger ? CarEntry.Passenger : CarEntry.Driver;
            Steals++;
            EntryClaims.Release(this);
            CarStolen?.Invoke(spawned);
            if (!target.Empty && !taken.Empty) SeatDriver(spawned);
            resistPending = body != null && answer == CarjackResponse.Resist && seatId != CarEntry.Passenger;
            // from the other side he does not wait to be pulled: he gets out of his own door at once, opening it himself
            if (body != null && StolenThrough != CarEntry.Driver) { state = DriverState.Pulled; t = 0f; ownDoorDriven = true; }
            Jacked?.Invoke(spawned, body != null);
            Debug.Log(FormattableString.Invariant($"[carjack] {target.Id} ({taken.Model}) at {taken.Speed:0.0} m/s through the {StolenThrough} door{(body != null ? "" : ", empty")}"));
            if (entry.EnterTaken(spawned, this, StolenThrough)) return true;
            // the player cannot get in (no takes for it): the car stands there, its driver runs
            if (body != null) { StartStumble(); }
            return true;
        }

        // ---------------------------------------------------------------- the driver

        void SeatDriver(PlayerCar c)
        {
            car = c;
            body = Street.Driver(out who);
            if (body == null) return;
            seatClip = VehicleClips.Get(VehicleClips.Take(c.Data.Id, "idle"));
            outClip = VehicleClips.Get(VehicleClips.Take(c.Data.Id, "exit_d"));
            bodyAnim = body.GetComponentInChildren<Animator>();
            bodyPose = bodyAnim != null && bodyAnim.isHuman ? new VehiclePose(bodyAnim, body.transform) : null;
            if (seatClip == null || outClip == null || bodyPose == null || !bodyPose.Has(seatClip) || !bodyPose.Has(outClip))
            {
                Debug.LogWarning($"CarJack: no driver takes for {c.Data.Id} ({bodyPose?.Problem ?? "no humanoid"}); the car is empty");
                Destroy(body);
                body = null;
                return;
            }
            bodyAnim.applyRootMotion = false;
            bodyAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            body.transform.SetParent(c.Model, false);
            var seat = CarEntryData.Car(c.Data.Id)?.Seat(CarEntry.Driver);
            float side = seat?.entry != null ? Mathf.Sign(CarFrame.Point(seat.entry).x) : -1f;
            outward = new Vector3(side, 0f, 0f);
            footOut = outClip.EventTime("foot_out", outClip.duration * 0.4f);
            float stand = outClip.EventTime("stand", outClip.duration * 0.6f);
            release = Mathf.Lerp(stand, outClip.duration, 0.5f);
            state = DriverState.Seated;
            t = 0f;
            ownDoorDriven = false;
            BindOwnDoor(c);
            Pose(seatClip, 0f, Vector3.zero);
        }

        void BindOwnDoor(PlayerCar c)
        {
            ownDoor = null;
            ownDoorF = 0f;
            var data = CarEntryData.Car(c.Data.Id);
            var info = data?.Door(outClip.doorId) ?? data?.DoorByNode(outClip.doorNode);
            string node = !string.IsNullOrEmpty(outClip.doorNode) ? outClip.doorNode : info?.node;
            if (string.IsNullOrEmpty(node)) return;
            ownDoor = CarEntry.FindDeep(c.Model, node);
            if (ownDoor == null) return;
            var prefab = CarCatalog.Model(c.Data.Id);
            var closed = prefab != null ? CarEntry.FindDeep(prefab.transform, node) : null;
            ownDoorClosed = closed != null ? closed.localRotation : ownDoor.localRotation;
            ownDoorOpen = info != null ? info.openAngle : outClip.openAngle;
        }

        void OwnDoorTo(float f)
        {
            if (!ownDoorDriven || ownDoor == null || !ownDoor.gameObject.activeInHierarchy) return;
            ownDoorF = Mathf.Clamp01(f);
            ownDoor.localRotation = CarFrame.Door(ownDoorClosed, ownDoorOpen, ownDoorF);
        }

        /// <summary>CarEntry's pull-out: the door is open; true while the driver is still in the way.</summary>
        bool CarEntry.IPullOut.Pulling(float dt)
        {
            if (body == null) return false;
            if (state == DriverState.Seated)
            {
                t = 0f;
                if (resistPending)
                {
                    // lane car-dive: he holds on to the wheel and fights at the door first
                    resistPending = false;
                    state = DriverState.Resisting;
                    Resists++;
                    Debug.Log($"[carjack] the driver of {StolenId} fights back");
                    Resisted?.Invoke(car);
                }
                else state = DriverState.Pulled;
            }
            if (state == DriverState.Resisting) return true;
            return state == DriverState.Pulled && t < release;
        }

        void LateUpdate()
        {
            if (body == null) return;
            if ((car == null || car.Model == null) && state != DriverState.Stumbling) StartStumble();
            float dt = Time.deltaTime;
            switch (state)
            {
                case DriverState.Seated:
                    t += dt;
                    // the entry was called off before the door: he stays put until the player is gone, then gets out by himself
                    if (entry.State == CarEntry.Phase.OnFoot) { state = DriverState.Pulled; t = 0f; ownDoorDriven = true; }
                    Pose(seatClip, seatClip.loop && seatClip.duration > 0f ? t % seatClip.duration : Mathf.Min(t, seatClip.duration), Vector3.zero);
                    break;
                case DriverState.Pulled:
                    t += dt * PullSpeed;
                    float k = Smooth(footOut, outClip.duration, t);
                    Pose(outClip, Mathf.Min(t, outClip.duration), (outward * DragOut + Vector3.back * DragBack) * k);
                    if (ownDoorDriven) OwnDoorTo(outClip.Float(outClip.door, Mathf.Min(t, outClip.duration)));
                    if (t >= outClip.duration) StartStumble();
                    break;
                case DriverState.Stumbling:
                    Stumble(dt);
                    break;
                case DriverState.Resisting:
                    t += dt;
                    // the entry was called off: he stays, then gets out by himself as at Seated
                    if (entry.State == CarEntry.Phase.OnFoot) { state = DriverState.Pulled; t = 0f; ownDoorDriven = true; break; }
                    // tugged at and pulling back: the first moments of his exit, to and fro, leaning out and back in
                    float tug = 0.5f + 0.5f * Mathf.Sin(t * ResistRate * 2f * Mathf.PI);
                    Pose(outClip, Mathf.Min(footOut, outClip.duration) * ResistReach * tug, outward * (ResistLean * tug));
                    if (t >= (float)CarjackOdds.ResistSeconds) { state = DriverState.Pulled; t = 0f; }
                    break;
            }
        }

        /// <summary>The struggle: tugs a second, how far into his exit take a tug gets him (share of the time to his foot out), and how
        /// far out he leans (m).</summary>
        public const float ResistRate = 2.2f, ResistReach = 0.55f, ResistLean = 0.12f;

        // ---------------------------------------------------------------- the run alongside (lane car-dive)

        void BeginChase(TrafficCar target, string seat)
        {
            if (!EntryClaims.Engage(this)) return;
            Chasing = true;
            chaseId = target.Id;
            chaseSeat = seat;
            chaseAt = Time.time;
            chaseUnheld = 0f;
            chaseTop = target.Speed;
            chaseNoticed = false;
            chaseResponse = Force ?? CarjackOdds.For(target.Id, target.Speed, true);
            LastResponse = null;
            LastChaseEnd = "";
            Chases++;
            if (motor != null) { chaseReadWas = motor.readDevices; motor.readDevices = false; }
            Debug.Log(FormattableString.Invariant($"[carjack] running for {target.Id} at {target.Speed * 3.6f:0} km/h ({seat} door)"));
            StepChase(0f);
        }

        void StepChase(float dt)
        {
            bool held = HoldByCode || (readKeys && FootHeld());
            chaseUnheld = held ? 0f : chaseUnheld + dt;
            if (entry == null || Street == null || entry.State != CarEntry.Phase.OnFoot || entry.Diving) { EndChase("interrupted"); return; }
            if (chaseUnheld > ChaseGrace) { EndChase("let go"); return; }
            // F up for a moment (within the grace): he slows, and takes no door until it is down again
            if (!held) { if (motor != null) motor.Intent = default; Prompt = HoldPrompt; return; }
            if (Time.time - chaseAt > ChaseSeconds) { EndChase("too slow"); return; }
            Vector3 feet = transform.position;
            near.Clear();
            Street.Near(feet, ChaseLoseM + 3f, near);
            int i = near.FindIndex(c => c.Id == chaseId);
            if (i < 0) { EndChase("gone"); return; }
            var car = near[i];
            var data = CarEntryData.Car(car.Model);
            var seat = data?.Seat(chaseSeat);
            if (seat?.entry == null) { EndChase("gone"); return; }
            chaseTop = Mathf.Max(chaseTop, car.Speed);
            Vector3 door = car.Position + car.Rotation * CarFrame.Point(seat.entry);
            Vector3 to = door - feet;
            to.y = 0f;
            float d = to.magnitude;
            if (d > ChaseLoseM) { EndChase("outrun"); return; }
            Prompt = HoldPrompt;
            if (!chaseNoticed && d <= (float)CarjackOdds.NoticeMetres)
            {
                chaseNoticed = true;
                LastResponse = chaseResponse;
                var reacts = Street as IReacts;
                Debug.Log(FormattableString.Invariant($"[carjack] the driver of {car.Id} sees him coming at {car.Speed * 3.6f:0} km/h: {chaseResponse}"));
                if (chaseResponse == CarjackResponse.Flee)
                {
                    reacts?.Flee(car);
                    Flees++;
                    Attempted?.Invoke(car, feet);
                    EndChase("fled");
                    return;
                }
                reacts?.Brake(car.Id, BrakeSeconds);
            }
            // at the door (and slow enough to take): the car is his, the driver is pulled out as from a standing car
            if (d <= data.entryRange + ReachExtra && car.Speed <= HoldMaxSpeed)
            {
                var answer = chaseResponse;
                EndChase("");
                LastChaseTopSpeed = chaseTop;
                var was = Force;
                Force = answer == CarjackResponse.Flee ? CarjackResponse.Comply : answer;
                if (entry != null) entry.NextApproachSpeed = ChaseApproach;
                bool took = Steal(car, chaseSeat);
                Force = was;
                if (entry != null) entry.NextApproachSpeed = 0f; // used by the entry it began (or none): never a later one's
                LastChaseEnd = took ? "taken" : "missed";
                return;
            }
            if (motor == null) return;
            // run for a point a little ahead of the door, along the car's way, faster than the car the further behind
            Vector3 ahead = car.Rotation * Vector3.forward * (car.Speed * Mathf.Clamp(d / 8f, 0.05f, 0.4f));
            Vector3 way = door + ahead - feet;
            way.y = 0f;
            if (way.sqrMagnitude < 1e-4f) way = to;
            float speed = Mathf.Clamp(car.Speed + 1.2f + 0.8f * d, PlayerInputReader.JogSpeed, ChaseRun);
            Vector3 local = Quaternion.Euler(0f, -motor.cameraYaw, 0f) * way.normalized; // PlayerIntent.Move is camera-relative
            motor.Intent = new PlayerIntent { Move = new Vector2(local.x, local.z), Speed = speed, Sprint = true };
        }

        void EndChase(string why)
        {
            if (!Chasing) return;
            Chasing = false;
            if (motor != null)
            {
                motor.Intent = default;
                motor.readDevices = chaseReadWas;
            }
            EntryClaims.Release(this);
            if (why.Length > 0)
            {
                LastChaseEnd = why;
                Debug.Log($"[carjack] the run for {chaseId} ends: {why}");
            }
        }

        void Pose(VehicleClip clip, float at, Vector3 offset)
        {
            clip.Root(at, out Vector3 js, out float yaw);
            body.transform.localPosition = CarFrame.Point(js) + offset;
            body.transform.localRotation = Quaternion.Euler(0f, CarFrame.Yaw(yaw), 0f);
            bodyPose.Apply(clip, at, null, 0f, 1f, 1f);
        }

        void StartStumble()
        {
            if (body == null) return;
            state = DriverState.Stumbling;
            t = 0f;
            var tf = body.transform;
            tf.SetParent(null, true);
            Vector3 p = tf.position;
            Vector3 dir = car != null && car.Model != null ? car.Model.TransformDirection((outward + Vector3.back * 0.5f).normalized) : tf.forward;
            dir.y = 0f;
            stumbleDir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward;
            stumbleFrom = p;
            startYaw = tf.eulerAngles.y;
            stumbleYaw = Mathf.Atan2(stumbleDir.x, stumbleDir.z) * Mathf.Rad2Deg;
            if (bodyAnim != null && HasFloat(bodyAnim, SpeedId)) bodyAnim.SetFloat(SpeedId, 1.6f);
        }

        void Stumble(float dt)
        {
            t += dt;
            float k = Mathf.Clamp01(t / StumbleSeconds);
            float ease = 1f - (1f - k) * (1f - k);
            var tf = body.transform;
            float yaw = startYaw + Mathf.DeltaAngle(startYaw, stumbleYaw) * Smooth(0f, 0.6f, k);
            float lean = StumbleDeg * Mathf.Sin(Mathf.PI * Mathf.Min(1f, k * 1.25f));
            Vector3 at = stumbleFrom + stumbleDir * (StumbleM * ease);
            at.y = Ground(at, stumbleFrom.y);
            tf.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(lean, 0f, 0f));
            // the pulled-out pose gives way to the body's own
            float w = 1f - Smooth(0f, 0.55f, k);
            if (w > 0f) bodyPose.Apply(outClip, outClip.duration, null, 0f, 1f, w);
            else bodyPose.Release();
            // the door he got out of swings shut behind him
            if (ownDoorDriven) OwnDoorTo(Mathf.Min(ownDoorF, 1f - Smooth(0f, 1f, k)));
            if (k < 1f) return;
            if (ownDoorDriven) { OwnDoorTo(0f); ownDoorDriven = false; }
            tf.rotation = Quaternion.Euler(0f, yaw, 0f);
            var from = car != null && car.Model != null ? car.Model.position : at - stumbleDir;
            var handed = body;
            body = null;
            state = DriverState.None;
            DriversOut++;
            LastDriverAt = at;
            Street.Joins(handed, who, at, yaw, from);
        }

        static float Ground(Vector3 at, float fallback)
        {
            int mask = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask;
            return Physics.Raycast(at + Vector3.up * 1f, Vector3.down, out RaycastHit hit, 2.5f, mask, QueryTriggerInteraction.Ignore) ? hit.point.y : fallback;
        }

        static bool HasFloat(Animator a, int id)
        {
            if (a.runtimeAnimatorController == null) return false;
            foreach (var p in a.parameters) if (p.nameHash == id && p.type == AnimatorControllerParameterType.Float) return true;
            return false;
        }

        static float Smooth(float a, float b, float x)
        {
            float k = Mathf.Clamp01((x - a) / Mathf.Max(1e-4f, b - a));
            return k * k * (3f - 2f * k);
        }
    }
}
