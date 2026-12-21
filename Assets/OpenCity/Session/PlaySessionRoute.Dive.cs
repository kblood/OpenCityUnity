using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameSystems.PlayerState;
using OpenCity.Combat;
using OpenCity.Look;
using OpenCity.MissionCars;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            /// <summary>
            /// Lane car-dive (BACKLOG 46), about 40 s: the leg's own hatch on the kerb row; the player gets in, pulls out onto the
            /// southbound lane and drives it up to about 35 km/h, lets go of W and taps F: he dives out of the driver's door and rolls
            /// along the road (a shot mid-roll), the car rolls on with nobody at the wheel and coasts to a stop (a shot of it rolling away
            /// past him), and he gets up where he lies (a shot), hurt by the fall. The car is towed after. Fails when F at speed does not
            /// dive, the car never stops, or he never gets up.
            /// </summary>
            IEnumerator DiveLeg()
            {
                meter.Begin("dive");
                yield return OwnStart("dive");
                if (Failed) yield break;
                KeepAliveAll();
                var lane = s.Roads.ById.Get(South);
                PlayerCar car = null;
                double pull = 0;
                foreach (double z in WreckSpotsZ.OrderBy(z => z))
                {
                    Vector3 at = s.City.Ground(WreckKerbX, z);
                    Quaternion yaw = CitySetup.UnityYaw(0);
                    pull = ArcS(South, WreckKerbX, z);
                    if (lane == null || lane.Length - pull < 75) continue;
                    if (Physics.CheckBox(at + Vector3.up * 1.1f, new Vector3(1.3f, 0.8f, 3f), yaw, Physics.DefaultRaycastLayers & ~(1 << 2), QueryTriggerInteraction.Ignore)) continue;
                    car = PlayerCar.Spawn("mote_hatch", at + Vector3.up * 0.1f, yaw);
                    CarVehicleLeg.Park(car);
                    CarEntry.Register(car);
                    s.Cars.Add(car);
                    Say(FormattableString.Invariant($"dive: its own mote_hatch on the kerb at JS ({WreckKerbX}, {z}), {lane.Length - pull:0} m of the southbound lane ahead"));
                    break;
                }
                if (car == null) { Fail("dive: no free kerb spot with room ahead for the dive leg's car"); yield break; }
                yield return rig.Seconds(1.2f);
                // the player at its driver's door
                {
                    Vector3 stand = car.Model.position + car.Model.right * (car.Data.DimensionsM.x * 0.5f + 1.6f) - car.Model.forward * 0.6f;
                    Vector2 sj = s.City.Js(stand);
                    Vector3 look = car.Model.position - stand;
                    s.Motor.Teleport(s.City.Ground(sj.x, sj.y) + Vector3.up * 0.05f, Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg);
                    yield return rig.Seconds(0.5f);
                }
                yield return GetIn(car, "90-dive");
                if (Failed) { Towed(car); yield break; }
                double health = s.Vitals.Health + s.Vitals.Armour;
                Vector2 pos = s.City.Js(car.Model.position);
                yield return LookBack(South, pull);
                var pilot = PilotFor(s, car).Point(pos.x, pos.y).Point(pos.x + 0.3, pos.y + 4).Point(pos.x + 2.2, pos.y + 12);
                if (!pilot.Lanes(South, pull + 18, South, lane.Length - 4)) { Fail("dive: no lane ahead"); Towed(car); yield break; }
                pilot.CruiseMps = 10f;
                // up to speed along the lane (the pilot's keys, as the drive), then hands off: F at about 35 km/h
                const float want = 9.5f;
                float top = 0f;
                int before = car.Rig.Crashes.Impacts;
                for (float until = Time.time + 25f; !Failed && Time.time < until && !pilot.Done;)
                {
                    yield return null;
                    Vector2 p = s.City.Js(car.Model.position);
                    float speed = (float)car.Rig.SignedSpeed;
                    top = Mathf.Max(top, speed);
                    pilot.Look(p, CitySetup.JsYaw(car.Model), speed);
                    if (speed >= want && pilot.At > 25f) break;
                    rig.Set(Key.A, pilot.Error > 0.065f);
                    rig.Set(Key.D, pilot.Error < -0.065f);
                    bool halt = pilot.WantMps < 0.4f && speed < 0.6f;
                    rig.Set(Key.W, !halt && speed < Mathf.Max(want + 1f, pilot.WantMps));
                    rig.Set(Key.S, false);
                    rig.Set(Key.Space, halt);
                }
                rig.Keys();
                float v = car.Rig.Body.linearVelocity.magnitude;
                if (v < CarEntry.DiveSpeed + 1f)
                {
                    Say(FormattableString.Invariant($"dive: the car got up to only {top * 3.6f:0} km/h ({pilot.Why}, {pilot.Left:0} m of lane left); no dive"));
                    Fail(FormattableString.Invariant($"dive: could not get the car up to speed (top {top * 3.6f:0} km/h)"));
                    yield return GetOut();
                    Towed(car);
                    yield break;
                }
                Vector3 from = car.Model.position;
                int dives = s.CarEntry.DiveCount;
                yield return rig.Tap(EnterKey());
                if (s.CarEntry.DiveCount == dives)
                {
                    Fail(FormattableString.Invariant($"dive: F at {v * 3.6f:0} km/h did not dive ({s.CarEntry.State}, '{s.CarEntry.Message}')"));
                    rig.Keys(Key.Space);
                    yield return rig.Seconds(3f);
                    rig.Keys();
                    yield return GetOut();
                    Towed(car);
                    yield break;
                }
                float divedAt = Time.time;
                Say(FormattableString.Invariant($"dive: F at {s.CarEntry.LastDiveSpeed * 3.6f:0} km/h: out of the {(s.CarEntry.LastDiveSide > 0 ? "driver's" : "passenger's")} door ({s.CarEntry.LastDiveDoor}), the car driverless {car.Driverless}"));
                var pose = PlayerDeathPose.For(s.Motor);
                if (pose.Mode != PlayerDeathPose.Kind.Ragdoll) Say("dive: no ragdoll (" + pose.Problem + ")");
                // mid-roll, through the game's own camera on his hips
                yield return rig.Seconds(0.3f);
                yield return Shot("91-dive-roll");
                // the car rolling on past him, from behind and beside where he left it
                Vector3 side = car.Model.right * s.CarEntry.LastDiveSide;
                Vector3 hips = pose.Ragdoll != null && pose.Ragdoll.Hips != null ? pose.Ragdoll.Hips.worldCenterOfMass : s.Motor.transform.position;
                yield return rig.Seconds(0.5f);
                if (car != null && car.Model != null)
                {
                    Vector3 fwd = Vector3.ProjectOnPlane(car.Model.forward, Vector3.up).normalized;
                    yield return WorldShot("92-dive-coast", hips - fwd * 7f + side * 3.5f + Vector3.up * 2.6f, Vector3.Lerp(hips, car.Model.position, 0.6f) + Vector3.up * 0.6f, 60f);
                }
                // up again
                for (float until = Time.time + 12f; s.CarEntry.Diving && Time.time < until;) yield return null;
                if (s.CarEntry.Diving) { Fail(FormattableString.Invariant($"dive: still down {Time.time - divedAt:0} s after the dive (pose {pose.Mode}, resting {pose.Resting})")); Towed(car); yield break; }
                double hurt = health - (s.Vitals.Health + s.Vitals.Armour);
                yield return rig.Seconds(0.4f);
                yield return Shot("93-dive-up");
                Vector3 rest = s.CarEntry.LastDiveRest;
                Say(FormattableString.Invariant($"dive: up after {s.CarEntry.LastDiveSeconds:0.0} s, {Vector3.Distance(from, rest):0.0} m from where he left the car; hurt {hurt:0.#} (BailOut {BailOut.Hurt(s.CarEntry.LastDiveSpeed):0.#}), health {s.Vitals.Health:0}"));
                if (hurt <= 0) Fail("dive: the fall did not hurt");
                if (!s.Motor.enabled) Fail("dive: up, but the motor is off");
                // the car: rolled on and stopped by itself, parked
                for (float until = Time.time + 20f; car != null && car.Driverless && Time.time < until;) yield return null;
                if (car == null || car.Model == null) { Say("dive: the car is gone"); yield break; }
                float rolled = Vector3.Distance(from, car.Model.position);
                Say(FormattableString.Invariant($"dive: the car rolled {rolled:0.0} m with nobody at the wheel, {(car.Driverless ? "still rolling" : "stopped and parked")}, {car.Rig.Crashes.Impacts - before} crash(es) on the way"));
                if (car.Driverless) Fail(FormattableString.Invariant($"dive: the driverless car still rolls at {car.Rig.SignedSpeed:0.0} m/s 20 s on"));
                else if (!car.Parked) Fail("dive: the car stopped but is not parked");
                if (rolled < 8f) Fail(FormattableString.Invariant($"dive: the car stopped {rolled:0.0} m on, it should coast"));
                Towed(car);
                yield return rig.Seconds(0.3f);
            }

            /// <summary>The leg's own car taken away (it may stand in a lane).</summary>
            void Towed(PlayerCar car)
            {
                if (car == null) return;
                if (s.CarEntry.Car == car) return;
                CarEntry.Unregister(car);
                s.Cars.Remove(car);
                if (car.Model != null && !car.Model.IsChildOf(car.transform)) UnityEngine.Object.Destroy(car.Model.gameObject);
                UnityEngine.Object.Destroy(car.gameObject);
            }

            /// <summary>
            /// Lane car-dive (BACKLOG 46): a traffic car stopped in its lane (halted, as at a light) and let go passes 18-25 km/h a few metres on; the
            /// player waits ahead of its driver's door, and at "Hold F  Jack car" holds the real F key: he runs alongside to its door, the
            /// driver brakes (the drivers all give in here: CarJack.Force), and the car is his. Shots: the run alongside, the pull-out (or
            /// the driver bailing out of his own door), the player at the wheel. Up to eight cars are tried; a car that sped up past
            /// 25 km/h or turned off is let go. Logs the speeds and the crime reported.
            /// </summary>
            IEnumerator JackRunLeg()
            {
                meter.Begin("jackrun");
                yield return OwnStart("jackrun", PlaySession.Starts[0]);
                if (Failed) yield break;
                var tried = new HashSet<string>();
                var forced = s.Jack.Force;
                s.Jack.Force = GameSystems.Traffic.CarjackResponse.Comply;
                int steals = s.Jack.Steals, chases = s.Jack.Chases;
                bool taken = false;
                string halted = null;
                try
                {
                    for (int attempt = 0; attempt < 8 && !taken && !Failed; attempt++)
                    {
                        Vector3 me = s.Motor.transform.position;
                        double Gap(GameSystems.Traffic.TrafficCar c)
                        {
                            s.Runner.EnginePose(c, out Vector3 p, out _);
                            return new Vector2(p.x - me.x, p.z - me.z).magnitude;
                        }
                        bool Straight(GameSystems.Traffic.TrafficCar c)
                        {
                            var l = c.Edge != null && !c.Edge.StartsWith("turn:", StringComparison.Ordinal) ? s.Roads.ById.Get(c.Edge) : null;
                            return l != null && l.Length - c.S > 55;
                        }
                        // nobody ahead of it in its lane for 45 m: it pulls away freely once let go
                        bool Clear(GameSystems.Traffic.TrafficCar c) => !s.Runner.Traffic.Cars.Any(o => o != c && o.Edge == c.Edge && o.S > c.S && o.S - c.S < 45);
                        bool Pick(GameSystems.Traffic.TrafficCar c) => c.Role == "civilian" && !c.Stationary && !c.Abandoning && c.Criminal == null && !tried.Contains(c.Id) &&
                            Gap(c) < 160 && Straight(c) && Clear(c);
                        GameSystems.Traffic.TrafficCar aim = null;
                        for (float until = Time.time + 40f; aim == null && Time.time < until;)
                        {
                            me = s.Motor.transform.position;
                            aim = s.Runner.Traffic.Cars.Where(Pick).OrderBy(Gap).FirstOrDefault();
                            if (aim == null) yield return rig.Seconds(0.25f);
                        }
                        if (aim == null) { Say("jackrun: no civilian car with a clear 55 m of its lane ahead within 160 m for 40 s"); continue; }
                        tried.Add(aim.Id);
                        // stopped where it is (as at a light) while the player takes his place, then let go: it pulls away past him at
                        // 18-25 km/h (waiting for a car to pull away by itself took up to six tries, ps hi-pv)
                        s.Runner.Traffic.Halt(aim.Id, 30);
                        halted = aim.Id;
                        for (float until = Time.time + 8f; Time.time < until && s.Runner.Traffic.Get(aim.Id) is { } h && h.Speed > 0.15;) yield return null;
                        if (s.Runner.Traffic.Get(aim.Id) is not { } stood || stood.Speed > 0.15 || !Straight(stood) || !Clear(stood))
                        {
                            Say($"jackrun: {aim.Id} did not stand clear in its lane when halted, next");
                            s.Runner.Traffic.Halt(aim.Id, 0);
                            halted = null;
                            continue;
                        }
                        string model = OpenCity.Traffic.CarCatalog.Models[OpenCity.Traffic.CarCatalog.ModelOf(aim.Id, aim.Role)];
                        var seat = CarEntryData.Car(model)?.Seat(CarEntry.Driver);
                        if (seat?.entry == null) continue;
                        s.Runner.EnginePose(aim, out Vector3 at, out Quaternion rot);
                        Vector3 fwd = rot * Vector3.forward;
                        fwd.y = 0f;
                        fwd.Normalize();
                        Vector3 door = at + rot * CarFrame.Point(seat.entry), outward = Vector3.Project(door - at, rot * Vector3.right);
                        outward.y = 0f;
                        outward.Normalize();
                        // pulling away at about 2.2 m/s², it passes 18 km/h some 6 m on and 25 km/h some 11 m on: the player 9 m ahead of
                        // its driver's door, a step out on that side, facing the lane
                        Vector3 stand = door + fwd * 9f + outward * 1.3f;
                        var js = OpenCity.Wanted.CrimeReporter.Js(stand);
                        s.Motor.Teleport(s.City.Ground(js.X, js.Z) + Vector3.up * 0.05f, Mathf.Atan2(-outward.x, -outward.z) * Mathf.Rad2Deg);
                        me = s.Motor.transform.position;
                        rig.Keys();
                        yield return rig.Seconds(0.8f);
                        Say($"jackrun: {aim.Id} ({model}) stands in its lane; the player waits ahead of its driver's door; it is let go");
                        s.Runner.Traffic.Halt(aim.Id, 0);
                        halted = null;
                        bool Hold() => s.Jack.Prompt == CarJack.HoldPrompt && s.Jack.CandidateId == aim.Id;
                        for (float until = Time.time + 15f; Time.time < until && !Hold();)
                        {
                            var c = s.Runner.Traffic.Get(aim.Id);
                            if (c == null || c.Speed > CarJack.HoldMaxSpeed || Gap(c) > 25) break;
                            yield return null;
                        }
                        if (!Hold())
                        {
                            var c = s.Runner.Traffic.Get(aim.Id);
                            Say(FormattableString.Invariant($"jackrun: no 'Hold F' prompt as {aim.Id} pulled away ({(c != null ? $"{c.Speed * 3.6:0} km/h, {Gap(c):0.0} m off" : "gone")}, prompt '{s.Jack.Prompt}' on {s.Jack.CandidateId ?? "-"}), next"));
                            continue;
                        }
                        double speedAtF = s.Runner.Traffic.Get(aim.Id)?.Speed ?? -1;
                        int runs = s.Jack.Chases;
                        rig.Set(EnterKey(), true);
                        bool shotRun = false;
                        float chaseAt = -1f; // the run moves the player by code (no motor speed): the shot comes 0.35 s into it
                        for (float until = Time.time + CarJack.ChaseSeconds + 1f; Time.time < until && s.Jack.Steals == steals;)
                        {
                            yield return null;
                            if (s.Jack.Chases == runs && Time.time > until - CarJack.ChaseSeconds) break; // F did not start a run
                            if (!s.Jack.Chasing && s.Jack.Chases > runs) break;
                            if (s.Jack.Chasing && chaseAt < 0f) chaseAt = Time.time;
                            if (!shotRun && s.Jack.Chasing && Time.time > chaseAt + 0.35f) { shotRun = true; yield return Shot("94-jackrun-run"); }
                        }
                        rig.Set(EnterKey(), false);
                        if (s.Jack.Steals == steals)
                        {
                            Say(FormattableString.Invariant($"jackrun: holding F at {speedAtF * 3.6:0} km/h took nothing ({(s.Jack.Chases > runs ? "the run ended: " + s.Jack.LastChaseEnd : "no run began")}), next"));
                            continue;
                        }
                        steals = s.Jack.Steals;
                        Say(FormattableString.Invariant($"jackrun: ran for {s.Jack.StolenId} from {speedAtF * 3.6:0} km/h (up to {s.Jack.LastChaseTopSpeed * 3.6:0}), the driver {s.Jack.LastResponse}, took it at {s.Jack.LastTakenSpeed * 3.6:0} km/h through the {s.Jack.StolenThrough} door"));
                        var car = s.Jack.Stolen;
                        // the pull-out (the driver's door) or the driver getting out of his own (the passenger's)
                        for (float until = Time.time + 12f; s.Jack.Driver != CarJack.DriverState.Pulled && s.Jack.Driver != CarJack.DriverState.Stumbling && s.CarEntry.State != CarEntry.Phase.Seated && Time.time < until;) yield return null;
                        yield return rig.Seconds(0.8f); // long enough for the driver to be half out of the seat
                        yield return Shot("95-jackrun-pull");
                        for (float until = Time.time + 20f; s.CarEntry.State != CarEntry.Phase.Seated && Time.time < until;) yield return null;
                        if (s.CarEntry.State != CarEntry.Phase.Seated || s.CarEntry.Car != car) { Fail($"jackrun: the player did not get to the wheel of the car he ran down ({s.CarEntry.State}, {s.CarEntry.Message})"); yield break; }
                        yield return rig.Seconds(0.5f);
                        yield return Shot("96-jackrun-seated");
                        Say($"jackrun: at the wheel; {s.Jack.DriversOut} driver(s) out in all; crime reported {s.Crime?.LastCrime ?? "-"}, {s.Crime?.Stars ?? 0} star(s)");
                        taken = true;
                        yield return GetOut();
                        Towed(car); // not left in the lane at the next leg's start
                    }
                }
                finally
                {
                    s.Jack.Force = forced;
                    rig.Set(EnterKey(), false);
                    if (halted != null) s.Runner.Traffic.Halt(halted, 0);
                }
                if (!taken) Say("jackrun: no car was taken on the move with F held in eight tries");
                Say(FormattableString.Invariant($"jackrun: {s.Jack.Chases - chases} run(s), {s.Jack.Flees} fled, {s.Jack.Resists} fought in all"));
                s.Crime?.Level.Clear();
            }
        }
    }
}
