// CarEntry.Ride: Shift+F takes a passenger seat, the rear ones included, and a tipped car is left on its upward side (lane
// doors-passengers, BACKLOG 45; the browser's index.js toggle(ride) and nearby(from, ride), interaction.js toggle and escapeAnchors).
//  - Shift+F (the ride binding, BACKLOG 76; pad LB + X, or the pad's enter button X held 0.35 s, a tap is F) on foot: the nearest free seat that is not the driver's (GameSystems CarSeats.ByDistance, ride), its entry
//    point within the car's entryRange of the feet with a clear line to it, of a car CarEntry would let the player into (stopped,
//    upright, unlocked, not a wreck). Where no such seat is in reach Shift+F is a plain F (Shift is also sprint). Plain F never takes a
//    passenger seat. Prompt "Shift+F  Passenger seat" / "Shift+F  Back seat", after "F  Enter" when both are offered.
//  - The takes: the browser has a passenger set; Unity bakes the driver's two doors only (enter_d/exit_d at the driver's door,
//    enter_p/exit_p at the passenger's, which climb over the console). A seat borrows the take of the front seat on its own side:
//    the passenger side's enter_p ends before its climb (enter_p's length less the climb, the time exit_p's unlatch comes after
//    exit_d's) and its exit_p starts after it. A rear seat moves that take by the offset of its door's handle until foot_in and by
//    its seat's offset from seat_contact on (CarSeats.Shift; the other way round leaving: stand to foot_out); its own door turns.
//    Seated, the take holds its last seated frame (no idle take of a passenger's); a driver's-side take's hands, which go to the wheel,
//    fade to the passenger side's resting arms (enter_p at its seated frame) after the door latches, and back as the exit starts.
//    No hand holds the wheel from a passenger seat.
//  - In a passenger seat the car stays parked, its engine as it was, no input; F (pad West) gets out through the seat's own door
//    (exitTarget as the driver's), else, as the browser's toggle, across to the nearest other seat whose door is clear (the body
//    slides there in a longer cross-fade into that seat's exit take); none clear: "Both exits are blocked."
//  - Tipped (up.y below 0.75) and stopped: no take plays. The four sides of the car's box (CarSeats.Escapes) in order of how much
//    they face up, never one it lies on; the first whose landing (beside it, past the footprint; towards the roof for a side facing
//    the sky) has floor under it (normal.y >= 0.65) and room to stand is the way out. That side's door opens (CarPanels), the
//    player stands there facing away from the car, the on-foot camera takes over. None clear: "There's no clear place to exit."

using System;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Vehicles;
using OpenCity.Player;
using OpenCity.Tiers;
using UnityEngine;

namespace OpenCity.Vehicles
{
    public sealed partial class CarEntry
    {
        /// <summary>"Shift+F  Passenger seat" / "Shift+F  Back seat" with the player's own ride binding.</summary>
        public static string PassengerPrompt => KeyBindings.Prompt(Act.Ride, "Passenger seat");
        public static string BackSeatPrompt => KeyBindings.Prompt(Act.Ride, "Back seat");
        public const string NoEscapeMessage = "There’s no clear place to exit.";
        public const string Rear = "rear";
        /// <summary>m: a seat this much farther from its door than the front seat is from its own is <see cref="RidePlan.Far"/>.</summary>
        public const float FarFromDoor = 0.45f;
        /// <summary>s: the cross-fade that slides a passenger across to another seat's door when the own one is blocked.</summary>
        public const float BlendSlide = 0.7f;

        /// <summary>Whether someone else sits in a seat (car, seat id); null: nobody does (parked cars carry no one).</summary>
        public static Func<PlayerCar, string, bool> SeatTaken;

        /// <summary>The player sits in (or is getting into or out of) a passenger seat.</summary>
        public bool Riding => ride != null;
        /// <summary>The way out of the last tipped exit: 0 left, 1 right, 2 front, 3 rear (Unity car frame: left is -X), -1 none yet.</summary>
        public int EscapeSide { get; private set; } = -1;
        /// <summary>Times the player climbed out of a tipped car.</summary>
        public int Escapes { get; private set; }

        /// <summary>
        /// A seat's borrowed takes: the seat, the front seat on its side whose takes it plays, the clip times it is seated at and
        /// leaves from, and the offsets (Unity car frame) of its door and of its seat from that front seat's.
        /// </summary>
        sealed class RidePlan
        {
            public CarEntrySeat Seat, Base;
            public VehicleClip Enter, Exit, Arms;
            public float EnterEnd, ExitStart, ArmsT;
            public Vector3 DoorShift, SeatShift;
            public float InFrom, InTo, OutFrom, OutTo, ArmsIn0, ArmsIn1, ArmsOut1;
            public bool DriverSide;
            /// <summary>The seat is far from its door (a coupe's back seat behind the front door): the hand lets go of the door as
            /// the body moves to the seat, instead of reaching out of the arm's length for it.</summary>
            public bool Far;
            public CarEntryDoor Door;
        }

        // ride: the plan playing (the seat sat in, then the one left from); seatPlan: the one the player got in by
        RidePlan ride, seatPlan;
        bool queuedRide;
        readonly List<SeatSpot> spots = new List<SeatSpot>();
        readonly List<int> order = new List<int>();

        /// <summary>A Shift+F tap from code (a HUD button, a test): acted on in the next Update like the keys.</summary>
        public void PressRide() => queuedRide = true;

        /// <summary>The prompt for a ride seat: the back seat or the passenger seat.</summary>
        public static string RidePrompt(CarEntrySeat seat) => seat != null && seat.role == Rear ? BackSeatPrompt : PassengerPrompt;

        /// <summary>The nearest free passenger seat in reach (see the note at the top of this file) and how far its entry point is.</summary>
        public bool RideCandidate(out PlayerCar best, out CarEntryCar bestData, out CarEntrySeat bestSeat, out float bestDistance)
        {
            best = null; bestData = null; bestSeat = null;
            bestDistance = float.MaxValue;
            Vector3 feetAt = transform.position;
            for (int i = Cars.Count - 1; i >= 0; i--)
            {
                var car = Cars[i];
                if (car == null) continue;
                if (!car.isActiveAndEnabled || car.Model == null || car.Rig == null || car.Data == null || car.Wrecked || car.Locked) continue;
                var data = CarEntryData.Car(car.Data.Id);
                if (data?.seats == null) continue;
                if (Flat(car.Model.position - feetAt).magnitude > data.entryRange + CoarseExtra) continue;
                if (!Stopped(car) || car.Model.up.y < UprightY) continue;
                spots.Clear();
                foreach (var seat in data.seats)
                {
                    bool usable = seat.entry != null && seat.HasAnchors && seat.id != Driver;
                    spots.Add(new SeatSpot
                    {
                        Id = seat.id, Driver = seat.id == Driver, Usable = usable,
                        Entry = usable ? V(car.Model.TransformPoint(CarFrame.Point(seat.entry))) : default,
                        Taken = SeatTaken != null && SeatTaken(car, seat.id),
                    });
                }
                CarSeats.ByDistance(spots, V(feetAt), data.entryRange, true, order);
                foreach (int k in order)
                {
                    var seat = data.seats[k];
                    Vector3 entry = car.Model.TransformPoint(CarFrame.Point(seat.entry));
                    float d = Vector3.Distance(feetAt, entry);
                    if (d >= bestDistance) break;
                    if (Blocked(feetAt + Vector3.up * SightLift, entry + Vector3.up * SightLift, Physics.DefaultRaycastLayers, null, false)) continue;
                    if (PlanRide(car, data, seat) == null) continue;
                    best = car; bestData = data; bestSeat = seat; bestDistance = d;
                    break;
                }
            }
            return best != null;
        }

        static Vec3 V(Vector3 v) => new Vec3(v.x, v.y, v.z);
        static Vector3 U(Vec3 v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);

        /// <summary>The takes <paramref name="seat"/> borrows, or null when the car has none for it.</summary>
        RidePlan PlanRide(PlayerCar car, CarEntryCar data, CarEntrySeat seat, bool driverToo = false)
        {
            if (seat == null || (seat.id == Driver && !driverToo) || !seat.HasAnchors) return null;
            bool driverSide = seat.side < 0;
            var baseSeat = data.Seat(driverSide ? Driver : Passenger);
            if (baseSeat == null || !baseSeat.HasAnchors) return null;
            string id = car.Data.Id;
            VehicleClip enterD = VehicleClips.Get(VehicleClips.Take(id, "enter_d")), enterP = VehicleClips.Get(VehicleClips.Take(id, "enter_p"));
            VehicleClip exitD = VehicleClips.Get(VehicleClips.Take(id, "exit_d")), exitP = VehicleClips.Get(VehicleClips.Take(id, "exit_p"));
            if (enterD == null || enterP == null || exitD == null || exitP == null) return null;
            if (!HasPose(enterD) || !HasPose(enterP) || !HasPose(exitD) || !HasPose(exitP)) return null;
            // the passenger side's takes climb over the console: as long as exit_p's unlatch comes after exit_d's
            float climb = Mathf.Max(0f, exitP.EventTime("door_unlatch", 2.1f) - exitD.EventTime("door_unlatch", 0.6f));
            var plan = new RidePlan
            {
                Seat = seat, Base = baseSeat, DriverSide = driverSide,
                Enter = driverSide ? enterD : enterP,
                Exit = driverSide ? exitD : exitP,
                Arms = enterP,
                ArmsT = Mathf.Max(0f, enterP.duration - climb),
                Door = data.Door(seat.door),
            };
            plan.EnterEnd = driverSide ? plan.Enter.duration : Mathf.Max(0f, plan.Enter.duration - climb);
            plan.ExitStart = driverSide ? 0f : Mathf.Min(climb, plan.Exit.duration);
            plan.DoorShift = Offset(seat.anchors.handle, baseSeat.anchors.handle);
            plan.SeatShift = Offset(seat.anchors.seat, baseSeat.anchors.seat);
            plan.Far = (plan.SeatShift - plan.DoorShift).magnitude > FarFromDoor;
            plan.InFrom = plan.Enter.EventTime("foot_in", 2.4f);
            plan.InTo = Mathf.Max(plan.InFrom + 0.1f, plan.Enter.EventTime("seat_contact", 3.3f));
            plan.OutFrom = plan.Exit.EventTime("stand", plan.Exit.duration * 0.6f);
            plan.OutTo = Mathf.Min(plan.OutFrom - 0.1f, plan.Exit.EventTime("foot_out", plan.Exit.duration * 0.4f));
            // the driver's side takes put the hands on the wheel once the door latches: the arms rest instead
            plan.ArmsIn0 = driverSide ? plan.Enter.EventTime("door_latch", plan.EnterEnd - 0.6f) : float.MaxValue;
            plan.ArmsIn1 = driverSide ? Mathf.Max(plan.ArmsIn0 + 0.1f, plan.EnterEnd) : float.MaxValue;
            plan.ArmsOut1 = driverSide ? plan.Exit.EventTime("door_unlatch", 0.6f) : 0f;
            return plan;
        }

        static Vector3 Offset(float[] a, float[] b) =>
            a != null && b != null && a.Length >= 3 && b.Length >= 3 ? CarFrame.Point(a) - CarFrame.Point(b) : Vector3.zero;

        /// <summary>The borrowed take's offset at clip time <paramref name="t"/> (Unity car frame); zero when not riding.</summary>
        Vector3 RideShift(VehicleClip clip, float t)
        {
            if (ride == null) return Vector3.zero;
            var inPlan = seatPlan ?? ride;
            if (clip == enterClip && clip == inPlan.Enter) return U(CarSeats.Shift(V(inPlan.DoorShift), V(inPlan.SeatShift), t, inPlan.InFrom, inPlan.InTo));
            if (clip == ride.Exit && clip == exitClip) return U(CarSeats.Shift(V(ride.DoorShift), V(ride.SeatShift), t, ride.OutFrom, ride.OutTo));
            return Vector3.zero;
        }

        /// <summary>How far a borrowed take's body has moved from the door to the seat (0 at the door, 1 seated).</summary>
        float RideK(VehicleClip clip, float t)
        {
            if (ride == null) return 0f;
            if (clip == ride.Enter) return Smooth(ride.InFrom, ride.InTo, t);
            if (clip == ride.Exit) return Smooth(ride.OutFrom, ride.OutTo, t);
            return 1f;
        }

        /// <summary>The take's free hand would be on the wheel: entering from seat_contact on, leaving until foot_out.</summary>
        bool RideWheel(VehicleClip clip, float t)
        {
            if (clip.IsEnter) return t >= clip.EventTime("seat_contact", 3.3f);
            if (clip.IsExit) return t < clip.EventTime("foot_out", 1.6f) - 0.1f;
            return true;
        }

        /// <summary>How much the resting arms replace the take's (a driver's side take's hands on the wheel).</summary>
        float ArmsOverride()
        {
            if (ride == null || !ride.DriverSide || cur == null) return 0f;
            if (cur == enterClip) return Smooth(ride.ArmsIn0, ride.ArmsIn1, curT);
            if (cur == exitClip) return 1f - Smooth(0f, Mathf.Max(0.05f, ride.ArmsOut1), curT);
            return 0f;
        }

        /// <summary>Shift+F: into <paramref name="seat"/> as a passenger.</summary>
        void BeginRide(PlayerCar car, CarEntryCar data, CarEntrySeat seat)
        {
            var plan = PlanRide(car, data, seat);
            if (plan == null) { Message = "No vehicle animation for this seat."; return; }
            BeginEntry(car, data, seat, plan);
        }

        /// <summary>A ride's enter take reached the seat: seated, the car left as it was (parked, no input).</summary>
        void RideSeated()
        {
            if (curLog != null)
            {
                curLog.RealSeconds = Time.time - curLog.RealStart;
                curLog.Done = true;
            }
            SetPhase(Phase.Seated);
            seatMeasureAt = Time.time + 0.05f;
        }

        /// <summary>F in a passenger seat: out through the seat's own door, else (interaction.js toggle) across to the nearest other
        /// seat whose door is clear, sliding there in the cross-fade into its exit take.</summary>
        void TryRideExit()
        {
            var own = seatPlan ?? ride;
            var order = new List<CarEntrySeat> { own.Seat };
            Vector3 at = CarFrame.Point(own.Seat.anchors.seat);
            if (carData.seats != null)
                order.AddRange(carData.seats.Where(s => s != own.Seat && s.HasAnchors && s.entry != null && s.exit != null && (SeatTaken == null || !SeatTaken(Car, s.id)))
                    .OrderBy(s => (CarFrame.Point(s.anchors.seat) - at).sqrMagnitude));
            RidePlan chosen = null;
            Vector3 floor = default;
            foreach (var s in order)
            {
                var plan = s == own.Seat ? own : PlanRide(Car, carData, s, true);
                if (plan == null) continue;
                if (ExitTarget(Car, s, out floor, out _) && LandingFree(Car, plan.Exit, floor.y, plan.DoorShift)) { chosen = plan; break; }
            }
            if (chosen == null) { Refuse(BlockedMessage); return; }
            ride = chosen;
            var seat = ride.Seat;
            exitSeat = seat;
            exitClip = ride.Exit;
            var clip = exitClip;
            clip.Root(clip.duration, out Vector3 endJs, out _);
            // the borrowed take ends beside its own door, which need not be the seat's exit point (the Halden's back doors): the
            // floor there, at the height the exit check found
            Vector3 end = CarFrame.Point(endJs) + RideShiftAtEnd();
            exitFloorLocal = new Vector3(end.x, Car.Model.InverseTransformPoint(floor).y, end.z);
            exitLift = exitFloorLocal.y - (CarFrame.Point(endJs) + RideShiftAtEnd()).y;
            exitFootOut = clip.EventTime("foot_out", clip.duration * 0.4f);
            exitStand = clip.EventTime("stand", clip.duration * 0.6f);
            Log.ExitSeat = seat.id;
            Log.ExitDoor = ride.Door?.id ?? clip.doorId ?? "";
            Car.AcceptInput = false;
            Car.Parked = true;
            ToFootCamera();
            BeginBlend(PlayerCamera.Fov, BlendWatch.Exit);
            StartClip(clip, ride == own ? BlendOut : BlendSlide, false, ride.ExitStart);
            SetPhase(Phase.Exiting);
        }

        Vector3 RideShiftAtEnd() => ride != null ? ride.DoorShift : Vector3.zero;

        /// <summary>The on-foot camera at the exit press, following the hips (smoothly), facing the car's heading.</summary>
        void ToFootCamera()
        {
            if (chase != null) chase.enabled = false;
            if (follow == null) return;
            follow.target = motor;
            follow.followPoint = hips;
            follow.followPointHeight = standingHips;
            motor.cameraYaw = Car.Model.eulerAngles.y;
            motor.cameraPitch = PlayerMotor.PitchStart;
            follow.enabled = true;
            follow.Snap();
        }

        /// <summary>Out of a tipped, stopped car on its upward side (see the note at the top of this file).</summary>
        void TippedExit()
        {
            var car = Car;
            Transform m = car.Model;
            float[] dims = carData?.dimensionsM;
            Vector3 size = dims != null && dims.Length == 3 ? new Vector3(dims[0], dims[1], dims[2]) : new Vector3(1.8f, 1.5f, 4.2f);
            Vector3 half = size * 0.5f;
            Vector3 centre = m.TransformPoint(new Vector3(0f, half.y, 0f));
            // Unity car frame: the driver's side is +X (CarFrame), so the box's left side (-X) is the passenger's
            var ways = CarSeats.Escapes(V(centre), V(m.right), V(m.up), V(m.forward), V(half), CarSeats.BoxSides);
            int city = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask;
            foreach (var way in ways)
            {
                Vector3 land = U(way.Landing);
                if (!Physics.Raycast(new Vector3(land.x, centre.y + half.y + 1.5f, land.z), Vector3.down, out RaycastHit floor, half.y * 2f + 4f, city, QueryTriggerInteraction.Ignore)) continue;
                if (floor.normal.y < FloorNormalY) continue;
                Vector3 p = floor.point;
                int n = Physics.OverlapCapsuleNonAlloc(p + Vector3.up * 0.3f, p + Vector3.up * 1.6f, LandingRadius, Overlaps, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                bool free = true;
                for (int i = 0; i < n && free; i++) if (!Own(Overlaps[i], car)) free = false;
                if (!free) continue;
                Vector3 away = Flat(p - centre);
                float yaw = away.sqrMagnitude > 1e-6f ? Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg : m.eulerAngles.y;
                EscapeVia(car, way.Side, p, yaw);
                return;
            }
            Refuse(NoEscapeMessage);
        }

        void EscapeVia(PlayerCar car, int side, Vector3 at, float yaw)
        {
            EscapeSide = side;
            Escapes++;
            Log.ExitSeat = "escape-" + (side == 0 ? "left" : side == 1 ? "right" : side == 2 ? "front" : "rear");
            Log.ExitDoor = "";
            // the door on that side swings open (the one of the seat the player sat in, else the front one there)
            if (side <= 1 && carData?.seats != null)
            {
                // Unity +X is the driver's side (JS side -1)
                int jsSide = side == 1 ? -1 : 1;
                string door = claimSeat != null && claimSeat.side == jsSide ? claimSeat.door : null;
                if (door == null) foreach (var s in carData.seats) if (s.side == jsSide && s.door != null) { door = s.door; break; }
                var panels = door != null ? CarPanels.Of(car) : null;
                if (panels != null) { panels.ForceOpen(door); Log.ExitDoor = door; }
            }
            ReleaseDoor();
            car.AcceptInput = false;
            car.Parked = true;
            if (ride == null) car.Running = false;
            if (chase != null) chase.enabled = false;
            Stand(at, yaw);
            IgnoreCar(car);
            ignoreUntil = Time.time + ExitProtection;
            if (follow != null)
            {
                follow.target = motor;
                follow.followPoint = null;
                motor.cameraYaw = yaw;
                motor.cameraPitch = PlayerMotor.PitchStart;
                follow.enabled = true;
                follow.Snap();
            }
            BeginBlend(PlayerCamera.Fov, BlendWatch.HandBack);
        }
    }
}
