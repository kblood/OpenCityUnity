// CarEntry.Dive: out of a moving car (lane car-dive, BACKLOG 46).
//  - The exit key (F, pad X) above BailOut.MinSpeedMps (15 km/h) in the driver's seat: the player dives out of the door of his side
//    (the driver's), or the other front door when his is blocked (a wall, a car alongside), never when both are. Below 15 km/h the
//    exit still says "Stop the vehicle to exit.". A tipped car keeps its own escape (CarEntry.Ride.cs); a passenger seat never dives.
//  - The door swings open (CarPanels; it shuts again by itself once the car is fast, as an opened panel does), the player leaves the
//    seat as a ragdoll from the pose he sat in (PlayerDeathPose.Dive): 85 % of the car's speed, pushed 2.2-3 m/s out of the door
//    and 1.1 m/s up, rolling about the car's length towards the door's side. The car's boxes are left out of his limbs' contacts
//    until each limb is clear of them. The on-foot camera follows his hips.
//  - Dived is raised with the car and the speed: the host hurts him (BailOut.Hurt: about 22 at 50 km/h, 50 at 100 km/h, never a kill
//    from full health; no blood, no gore).
//  - The car: nobody at the wheel (PlayerCar.Driverless), engine off, it rolls on and coasts to a stop (a light drag), crashing into
//    whatever it meets; then it stands parked. It stays his car: F gets back in once it stands.
//  - He lies until still and at least BailOut.LieSeconds, then gets up where he lies (PlayerDeathPose.GetUp) and has his controls
//    back. Nothing else takes F meanwhile (EntryClaims stays engaged). A host's StayDown (the player died of it, or was downed while
//    lying) keeps him lying for the DOWN screen and the hospital, which stands him up.

using System;
using GameSystems.PlayerState;
using OpenCity.Combat;
using OpenCity.Player;
using OpenCity.Tiers;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.Vehicles
{
    public sealed partial class CarEntry
    {
        /// <summary>The exit key dives out above this speed (m/s; 15 km/h, <see cref="BailOut.MinSpeedMps"/>).</summary>
        public static readonly float DiveSpeed = (float)BailOut.MinSpeedMps;
        /// <summary>He gets up at the latest this long after the dive (s), even if a limb still twitches.</summary>
        public const float DiveGetUpBy = 6f;
        /// <summary>The landing beside the car he dives towards must be free this far out from its side (m), at these heights.</summary>
        public const float DiveClearOut = 0.75f, DiveClearRadius = 0.3f;

        /// <summary>Diving: out of the car, lying, or getting up (on foot, no controls).</summary>
        public bool Diving { get; private set; }
        public int DiveCount { get; private set; }
        /// <summary>The last dive: the car, its speed (m/s), the side (+1 the driver's door, -1 the passenger's), the door opened.</summary>
        public PlayerCar LastDiveCar { get; private set; }
        public float LastDiveSpeed { get; private set; }
        public int LastDiveSide { get; private set; }
        public string LastDiveDoor { get; private set; }
        /// <summary>Where his feet came to rest when he got up from the last dive, and how long (s) from the dive.</summary>
        public Vector3 LastDiveRest { get; private set; }
        public float LastDiveSeconds { get; private set; }
        /// <summary>He dived out of a car at a speed (m/s): the host hurts him.</summary>
        public event Action<PlayerCar, float> Dived;
        /// <summary>The host: true keeps him lying (he died of it, or went down while lying); the hospital stands him up.</summary>
        public Func<bool> StayDown;

        PlayerDeathPose divePose;
        float diveAt, diveLie;

        /// <summary>The exit key in a moving car: a dive when fast enough, in the driver's seat, upright (true: handled, a dive or
        /// a refusal); false: the ordinary exit's rules apply.</summary>
        bool TryDive()
        {
            if (Car == null || Car.Rig == null || Car.Rig.Body == null || ride != null) return false;
            if (claimSeat == null || claimSeat.id != Driver) return false;
            float speed = Car.Rig.Body.linearVelocity.magnitude;
            if (!BailOut.Dives(speed)) return false;
            if (Car.Model.up.y < UprightY) return false;
            bool own = DiveClear(Car, +1), other = DiveClear(Car, -1);
            int side = BailOut.Side(own, other);
            if (side == 0) { Refuse(BlockedMessage); return true; }
            Dive(speed, side);
            return true;
        }

        /// <summary>Room beside <paramref name="car"/> on side <paramref name="side"/> (+1 the driver's, Unity +X) at the seat to land in.</summary>
        bool DiveClear(PlayerCar car, int side)
        {
            float[] dims = carData?.dimensionsM;
            float half = dims != null && dims.Length == 3 ? dims[0] * 0.5f : 0.9f;
            Vector3 seat = claimSeat?.anchors?.seat != null ? CarFrame.Point(claimSeat.anchors.seat) : Vector3.zero;
            Vector3 local = new Vector3(side * (half + DiveClearOut), 0f, seat.z);
            Vector3 p = car.Model.TransformPoint(local);
            float floor = car.Model.position.y;
            int n = Physics.OverlapCapsuleNonAlloc(new Vector3(p.x, floor + 0.35f, p.z), new Vector3(p.x, floor + 1.3f, p.z), DiveClearRadius, Overlaps,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!Own(Overlaps[i], car)) return false;
            return true;
        }

        void Dive(float speed, int side)
        {
            var car = Car;
            Transform m = car.Model;
            Vector3 carVelocity = car.Rig.Body.linearVelocity;
            double signed = car.Rig.SignedSpeed;
            // the door of that side (the seat's own, else the front one there) swings open
            int jsSide = side > 0 ? -1 : 1; // Unity +X is the driver's side (JS side -1)
            string doorId = claimSeat != null && claimSeat.side == jsSide ? claimSeat.door : null;
            if (doorId == null && carData?.seats != null) foreach (var s in carData.seats) if (s.side == jsSide && s.door != null) { doorId = s.door; break; }
            EndPull();
            ReleaseDoor();
            CarPanels.Of(car)?.ForceOpen(doorId ?? "");
            // nobody drives it now: it rolls on and coasts to a stop
            car.AcceptInput = false;
            car.Parked = false;
            car.Running = false;
            car.Driverless = true;
            // off the take, the pose he sat in kept for the ragdoll
            transform.SetParent(null, true);
            inClips = false;
            cur = prev = null;
            outClip = null;
            curLog = prevLog = null;
            warpClip = null;
            curT = prevT = 0f;
            seatMeasureAt = -1f;
            armL?.Reset();
            armR?.Reset();
            if (feet != null) feet.Segment = savedSegment;
            if (motor != null)
            {
                motor.Intent = default;
                // his keys are his again once he stands (the motor is off until then)
                motor.readDevices = savedReadDevices || readKeys;
            }
            if (chase != null) chase.enabled = false;
            if (follow != null)
            {
                follow.target = motor;
                follow.followPoint = null;
                motor.cameraYaw = m.eulerAngles.y;
                motor.cameraPitch = PlayerMotor.PitchStart;
                follow.enabled = true;
                follow.Snap();
            }
            // the launch: most of the car's speed, out of the door and up, rolling about the car's length towards that side
            var (outMps, upMps, _) = BailOut.Launch(signed);
            Vector3 right = m.right * side;
            Vector3 velocity = carVelocity * (float)BailOut.CarryShare + right * (float)outMps + Vector3.up * (float)upMps;
            // a positive turn about forward lifts the right side; rolling out to +X tips the top towards +X: the negative turn
            Vector3 spin = m.forward * (-side * (float)BailOut.Spin(speed));
            divePose = PlayerDeathPose.For(motor);
            bool limp = divePose != null && divePose.Dive(velocity, spin, car.Rig.Colliders, follow);
            LastDiveCar = car;
            LastDiveSpeed = speed;
            LastDiveSide = side;
            LastDiveDoor = doorId ?? "";
            Log.ExitSeat = "dive-" + (side > 0 ? "driver" : "passenger");
            Log.ExitDoor = doorId ?? "";
            DiveCount++;
            diveAt = Time.time;
            diveLie = (float)BailOut.LieSeconds(speed);
            Car = null;
            ride = seatPlan = null;
            Diving = true;
            SetPhase(Phase.OnFoot);
            BeginBlend(PlayerCamera.Fov, BlendWatch.HandBack);
            Debug.Log(FormattableString.Invariant($"[car-entry] dived out of {car.Data.Id} at {speed * 3.6f:0} km/h through the {(side > 0 ? "driver's" : "passenger's")} door ({doorId}){(limp ? "" : ", no ragdoll: " + divePose?.Problem)}"));
            Dived?.Invoke(car, speed);
            if (!limp)
            {
                // no ragdoll for this rig: he lands on his feet beside the door instead
                Vector3 beside = m.position + right * ((carData?.dimensionsM is { Length: 3 } d ? d[0] * 0.5f : 0.9f) + DiveClearOut);
                float y = DiveGround(beside);
                Stand(RiseClear(new Vector3(beside.x, float.IsNaN(y) ? m.position.y : y, beside.z), beside + right, transform), m.eulerAngles.y);
                EndDive(motor != null ? motor.transform.position : transform.position);
            }
        }

        /// <summary>While diving (Update): he lies until still and long enough, then gets up; a host's StayDown keeps him lying.</summary>
        void StepDive()
        {
            Prompt = null; Offered = null;
            if (divePose == null || divePose.Mode == PlayerDeathPose.Kind.None) { EndDive(motor != null ? motor.transform.position : transform.position); return; }
            if (divePose.Mode != PlayerDeathPose.Kind.Ragdoll || !divePose.Dived) return;
            if (StayDown != null && StayDown()) return;
            float since = Time.time - diveAt;
            if (since < diveLie || !divePose.Resting && since < DiveGetUpBy) return;
            divePose.GetUp(DiveGround, (feet, hips) => RiseClear(feet, hips, transform));
        }

        /// <summary>The player's standing capsule, for <see cref="RiseClear"/>. Its foot is tested from <see cref="RiseStep"/> up, so
        /// the ground, a kerb or a step under his feet does not count as in the way.</summary>
        public const float RiseRadius = 0.35f, RiseHeight = 1.7f, RiseStep = 0.35f;

        /// <summary>
        /// Where he can stand up near <paramref name="at"/> (on the ground there): <paramref name="at"/> itself when nothing solid
        /// (a car, a street solid, a wall or building) stands in his capsule, else the nearest free spot within 3 m on about the same
        /// ground, on the side of <paramref name="toward"/> (his hips) first within each ring. A roll that ends against a parked car
        /// must not stand him up inside it (the character controller would pop him onto its roof), nor on its far side.
        /// <paramref name="ignore"/>: his own hierarchy (his capsule, if it is on), left out of the test.
        /// </summary>
        public static Vector3 RiseClear(Vector3 at, Vector3 toward, Transform ignore = null)
        {
            if (RiseFree(at, ignore)) return at;
            var ring = new List<Vector3>(40);
            Vector3 side = toward - at;
            side.y = 0f;
            for (float r = 0.5f; r <= 3.01f; r += 0.5f)
            {
                ring.Clear();
                int steps = Mathf.Max(8, Mathf.RoundToInt(r * 12f));
                for (int i = 0; i < steps; i++)
                {
                    float a = i * Mathf.PI * 2f / steps;
                    ring.Add(at + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
                }
                if (side.sqrMagnitude > 1e-4f) ring.Sort((u, v) => new Vector2(u.x - toward.x, u.z - toward.z).sqrMagnitude.CompareTo(new Vector2(v.x - toward.x, v.z - toward.z).sqrMagnitude));
                foreach (Vector3 c in ring)
                {
                    float y = DiveGround(c);
                    if (float.IsNaN(y) || Mathf.Abs(y - at.y) > 0.6f) continue;
                    Vector3 p = new Vector3(c.x, y, c.z);
                    if (RiseFree(p, ignore)) return p;
                }
            }
            return at;
        }

        static readonly Collider[] RiseHits = new Collider[16];

        static bool RiseFree(Vector3 feet, Transform ignore)
        {
            // every solid the walking capsule meets: the default layers (buildings, walls, the street), cars and street solids;
            // Ignore Raycast (2: ragdolls, canopies) is not among them
            int mask = Physics.DefaultRaycastLayers | PhysicsLayers.VehicleMask | PhysicsLayers.StreetSolidMask;
            int n = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * (RiseStep + RiseRadius), feet + Vector3.up * (RiseHeight - RiseRadius), RiseRadius,
                RiseHits, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (ignore == null || !RiseHits[i].transform.IsChildOf(ignore)) return false;
            return true;
        }

        static float DiveGround(Vector3 at)
        {
            int city = Physics.DefaultRaycastLayers & ~PhysicsLayers.VehicleMask & ~(1 << 2);
            return Physics.Raycast(at + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 3f, city, QueryTriggerInteraction.Ignore) ? hit.point.y : float.NaN;
        }

        void EndDive(Vector3 at)
        {
            if (!Diving) return;
            Diving = false;
            LastDiveRest = at;
            LastDiveSeconds = Time.time - diveAt;
            // the keys back unless the game holds them now (the DOWN screen, cuffs, a menu): its hold hands them back when it ends
            if (motor != null && readKeys) motor.readDevices = savedReadDevices || readKeys;
            RestoreCollisions();
            pose?.Release();
            if (feet != null)
            {
                feet.ik = true;
                feet.FlushStances();
                feet.Segment = savedSegment;
            }
            EntryClaims.Release(this);
            Debug.Log(FormattableString.Invariant($"[car-entry] up again {LastDiveSeconds:0.0} s after the dive"));
        }
    }
}
