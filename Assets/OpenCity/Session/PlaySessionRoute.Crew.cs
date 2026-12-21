using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Police;
using OpenCity.Vehicles;
using OpenCity.Wanted;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            /// <summary>
            /// Lane playtest-fix: the owner shot every officer who got out of a police car, and one car put out eight, one after the other.
            /// Two stars where the player stands; every officer who gets out is shot dead 0.8 s later (a round through the police's own
            /// hit path, as the gun's), for up to 150 s (the cars come from where they patrol) or until a car has stood empty for 15 s. No car puts out more officers than its crew
            /// (1-2), none at all once its crew fell, and the cars that come stay within the stars' demand plus the reinforcements and the
            /// patrols. Then the wanted level is cleared and the player walks to the empty car (W and the mouse) and takes it with F.
            /// Shots: the empty car with its crew lying by it, the steal prompt at its door, the player at its wheel.
            /// </summary>
            IEnumerator CrewDown()
            {
                meter.Begin("crew-down");
                var p = s.Police;
                if (p == null || p.Force == null) { Say("crew: no police in the session, skipped"); yield break; }
                // lane smoke-flakes: from a known spot, not wherever the shops leg left the player (the market): the far pavement
                // of the spawn's street, away from the spawn's bikes (a police car pulled up by the motorcycle there and its
                // 'F  Ride' took the F from the car's door)
                yield return OwnStart("crew", InnerWalkX, 286.0);
                if (Failed) yield break;
                p.StandDown();
                p.enabled = true;
                var q = GameSystems.Wanted.WantedQuality.Of(p.Tier);
                var outOf = new Dictionary<string, int>();
                var crews = new Dictionary<string, int>();
                var seen = new Dictionary<PoliceHost.Officer, float>();
                var responded = new HashSet<string>();
                var emptied = new HashSet<string>();
                int kills = 0, afterEmpty = 0, most = 0, maxStars = 0;
                PoliceUnit empty = null;
                float emptyAt = -1f;
                s.Crime.Level.Witnessed(GameSystems.Wanted.Crimes.Menacing, CrimeReporter.Js(s.Motor.transform.position), Time.time, atLeastStars: 2, officer: "smoke-officer");
                for (float until = Time.time + 150f; Time.time < until;)
                {
                    KeepAliveAll();
                    maxStars = Math.Max(maxStars, s.Crime.Stars);
                    foreach (var u in p.Force.Units)
                    {
                        if (u.Responding) responded.Add(u.Id);
                        if (u.Abandoned && emptied.Add(u.Id) && empty == null) { empty = u; emptyAt = Time.time; }
                    }
                    foreach (var o in p.Officers.ToList())
                    {
                        if (o.Dead) continue;
                        if (!seen.ContainsKey(o))
                        {
                            seen[o] = Time.time;
                            if (o.Unit != null)
                            {
                                outOf[o.Unit.Id] = (outOf.TryGetValue(o.Unit.Id, out int n) ? n : 0) + 1;
                                crews[o.Unit.Id] = o.Unit.Crew;
                                if (emptied.Contains(o.Unit.Id)) afterEmpty++;
                            }
                        }
                        if (Time.time - seen[o] < 0.8f) continue;
                        Vector3 dir = o.At - s.Motor.transform.position;
                        dir.y = 0f;
                        var hit = new OpenCity.Combat.PersonHit { Owner = p, Id = o.Id, Point = o.At + Vector3.up * 1.3f, Feet = o.At, Region = GameSystems.HitReact.Region.Chest };
                        p.Hurt(hit, 500, dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward, 2f, GameSystems.HitReact.HitCause.Shot, true);
                        if (o.Dead) kills++;
                    }
                    most = Math.Max(most, p.Officers.Count);
                    if (empty != null && Time.time - emptyAt > 15f) break;
                    yield return null;
                }
                int demand = GameSystems.Wanted.WantedQuality.PlayerDemand(maxStars, q.Units), cap = demand + PoliceRules.Reinforcements(maxStars, demand) + Math.Max(1, q.Units / 2);
                Say($"crew: {kills} officers shot dead; officers out of {outOf.Count} cars ({string.Join(", ", outOf.Select(kv => $"{kv.Key} {kv.Value} out of a crew of {crews[kv.Key]}"))}); {p.Emptied} cars left empty; {responded.Count} cars responded (cap {cap}); at most {most} officers out; stars up to {maxStars}; {afterEmpty} out of an emptied car");
                if (kills == 0) { Fail("crew: no officer got out to be shot in 150 s"); yield break; }
                foreach (var kv in outOf)
                    if (kv.Value > crews[kv.Key]) Fail($"crew: {kv.Key} put out {kv.Value} officers, its crew is {crews[kv.Key]}");
                if (afterEmpty > 0) Fail($"crew: {afterEmpty} officer(s) got out of a car whose crew had all fallen");
                if (responded.Count > cap) Fail($"crew: {responded.Count} police cars came, more than {cap}");
                if (empty == null) { Fail("crew: no police car was left empty"); yield break; }

                // the wanted level gone: the other cars drive off; the empty one stays where its crew fell. The police sit out the steal
                // (switched off, as for the wreck; not StandDown, which takes every police car out of the traffic, the empty one too): a
                // car whose officer got out just before the count ended still has him alive, and seeing the steal he rightly arrested
                // the player before he reached the wheel (ps-high9)
                s.Crime.Level.Clear();
                p.enabled = false;
                yield return rig.Seconds(1f);
                var car = p.Force.Car(empty);
                if (car == null) { Say($"crew: {empty.Id} was taken away before the shot, the steal skipped"); p.StandDown(); p.enabled = true; yield break; }
                if (car.Speed > 0.3) Fail(FormattableString.Invariant($"crew: the empty {empty.Id} drives off at {car.Speed:0.0} m/s"));
                s.Runner.EnginePose(car, out Vector3 at, out Quaternion rot);
                Vector3 side = rot * Vector3.right, fwd = rot * Vector3.forward;
                if (Vector3.Dot(s.Motor.transform.position - at, side) < 0f) side = -side;
                var bodies = p.Fallen.Where(o => o != null && Vector3.Distance(o.At, at) < 25f).ToList();
                Vector3 look = bodies.Count > 0 ? Vector3.Lerp(at, bodies.Aggregate(Vector3.zero, (a, o) => a + o.At) / bodies.Count, 0.4f) : at;
                Say(FormattableString.Invariant($"crew: {empty.Id} (crew {empty.Crew}, fallen {empty.Fallen}) stands empty at JS ({car.Pose.X:0.0}, {car.Pose.Z:0.0}), {bodies.Count} officer(s) lying within 25 m"));
                yield return WorldShot("60-crew-empty-car", at + side * 8f - fwd * 5f + Vector3.up * 3.2f, look + Vector3.up * 0.5f, 55f);

                // to its nearer front door on W and the mouse, F the frame the steal prompt shows
                int steals = s.Jack.Steals;
                string model = OpenCity.Traffic.CarCatalog.Models[OpenCity.Traffic.CarCatalog.ModelOf(car)];
                var data = CarEntryData.Car(model);
                Vector3 DoorOf(string id)
                {
                    var seat = data?.Seat(id);
                    return seat?.entry != null ? at + rot * CarFrame.Point(seat.entry) : at;
                }
                Vector3 driver = DoorOf(CarEntry.Driver), passenger = DoorOf(CarEntry.Passenger);
                Vector3 door = Vector3.Distance(driver, s.Motor.transform.position) <= Vector3.Distance(passenger, s.Motor.transform.position) ? driver : passenger;
                if (Vector3.Distance(door, s.Motor.transform.position) > 30f)
                {
                    // he stood far off: put him by the car first (the walk is the leg's, not the trip there)
                    Vector3 near = door + (door - at).normalized * 6f;
                    var js = CrimeReporter.Js(near);
                    s.Motor.Teleport(s.City.Ground(js.X, js.Z) + Vector3.up * 0.05f, Mathf.Atan2(at.x - near.x, at.z - near.z) * Mathf.Rad2Deg);
                    yield return rig.Seconds(0.5f);
                }
                // the prompt for this car (another emptied police car, or one queued behind it, may be in reach on the way)
                // lane car-dive (the crew-down follow-up from polish-4): the prompt goes to the door the player faces as well as the nearest;
                // another emptied police car he walks up to and faces is as good a steal, and the chosen car is logged
                bool Emptied(string id) => id != null && (id == empty.Id || p.Force.Unit(id) is { Abandoned: true });
                bool Offered() => s.Leg.Hud().Prompt.StartsWith(CarJack.StealPrompt, StringComparison.Ordinal) && Emptied(s.Jack.CandidateId);
                yield return rig.WalkTo(() => door, 0.7f, 25f, Offered);
                if (!Offered()) yield return rig.Seconds(0.3f);
                if (!Offered()) { Fail($"crew: no steal prompt at the empty police car's door (prompt '{s.Leg.Hud().Prompt}' on {s.Jack.CandidateId ?? "-"}, {Vector3.Distance(door, s.Motor.transform.position):0.0} m off)"); p.StandDown(); p.enabled = true; yield break; }
                string chosen = s.Jack.CandidateId;
                Say(FormattableString.Invariant($"crew: the steal prompt on {chosen} ({s.Jack.CandidateSeat} door){(chosen != empty.Id ? $", another emptied police car the player faces (walked to {empty.Id})" : "")}, the door {Vector3.Distance(door, s.Motor.transform.position):0.0} m off"));
                yield return Shot("61-crew-steal-prompt");
                yield return rig.Tap(EnterKey());
                if (s.Jack.Steals != steals + 1 || s.Jack.StolenId != chosen) { Fail($"crew: F at the prompt on {chosen} took {s.Jack.StolenId ?? "nothing"} ({s.Jack.Steals - steals} steal(s), the prompt now on {s.Jack.CandidateId ?? "-"})"); p.StandDown(); p.enabled = true; yield break; }
                for (float until = Time.time + 20f; s.CarEntry.State != CarEntry.Phase.Seated && Time.time < until;) yield return null;
                // police come up round the car (a responding officer stood at its door, ps hi-pv2): the walk to the door found no way and
                // gave up; the car is his now, so F again from its other front door, then from the first
                for (int retry = 0; retry < 2 && s.CarEntry.State == CarEntry.Phase.OnFoot && s.CarEntry.Message == CarEntry.InTheWayMessage && s.Jack.Stolen != null && s.Jack.Stolen.Model != null; retry++)
                {
                    var took = s.Jack.Stolen;
                    var tookData = CarEntryData.Car(took.Data.Id);
                    string first = s.Jack.StolenThrough, seatId = retry == 0 ? (first == CarEntry.Driver ? CarEntry.Passenger : CarEntry.Driver) : first;
                    var seat = tookData?.Seat(seatId);
                    if (seat?.entry == null) break;
                    Vector3 DoorNow() => took.Model != null ? took.Model.TransformPoint(CarFrame.Point(seat.entry)) : s.Motor.transform.position;
                    Vector3 OutsideNow() { Vector3 o = DoorNow() - (took.Model != null ? took.Model.position : DoorNow()); o.y = 0f; return DoorNow() + o.normalized * 0.9f; }
                    Say($"crew: '{CarEntry.InTheWayMessage}' on the way to {took.Data.Id}'s {first} door; F again at its {seatId} door");
                    yield return rig.WalkTo(OutsideNow, 0.6f, 20f);
                    // F only with this car's own prompt up: a traffic car queued beside it may have the steal prompt (MINIMAL police:
                    // F there stole a coupe instead, and the leg found no light bar); a step on to its door, facing it, first. Asked of
                    // the entry itself, not the HUD line: for 3.8 s after the refusal that shows "Something is in the way." instead
                    bool OwnPrompt() => s.CarEntry.Offered == took && s.Jack.Prompt == null;
                    if (!OwnPrompt()) yield return rig.WalkTo(DoorNow, 0.3f, 2.5f, OwnPrompt);
                    if (!OwnPrompt()) { Say($"crew: no prompt for {took.Data.Id}'s {seatId} door (entry offers {(s.CarEntry.Offered != null ? s.CarEntry.Offered.Data.Id : "-")}, steal on {s.Jack.CandidateId ?? "-"}), F not pressed there"); continue; }
                    yield return rig.Tap(EnterKey());
                    for (float until = Time.time + 20f; s.CarEntry.State != CarEntry.Phase.Seated && !(s.CarEntry.State == CarEntry.Phase.OnFoot && s.CarEntry.Message == CarEntry.InTheWayMessage && Time.time > until - 19f) && Time.time < until;) yield return null;
                }
                if (s.CarEntry.State != CarEntry.Phase.Seated) { Fail($"crew: the player did not get to the wheel of the empty police car ({s.CarEntry.State}, {s.CarEntry.Message})"); p.StandDown(); p.enabled = true; yield break; }
                if (s.Jack.StolenId != chosen || s.CarEntry.Car == null || s.CarEntry.Car != s.Jack.Stolen) { Fail($"crew: the player ended up in {(s.CarEntry.Car != null ? s.CarEntry.Car.Data.Id : "nothing")} (stolen {s.Jack.StolenId ?? "-"}), not the police car {chosen} he took"); p.StandDown(); p.enabled = true; yield break; }
                var bar = s.Jack.Stolen != null && s.Jack.Stolen.Model != null ? s.Jack.Stolen.Model.Find("LightBar") : null;
                // its foot over the roof (the car data's height): 0 when it stands on it; the first fit floated 0.8 m over it
                // measured in the car's own frame (its mesh corners), so a car tilted on a kerb or against another car reads true
                // (the world bounds of a tilted bar read 0.25 m low: HIGH police smoke, car nosed into a parked SUV)
                float over = float.NaN;
                if (bar != null && bar.TryGetComponent<MeshFilter>(out var barMesh) && barMesh.sharedMesh != null)
                {
                    Bounds lb = barMesh.sharedMesh.bounds;
                    float foot = float.PositiveInfinity;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        Vector3 c = lb.center + Vector3.Scale(lb.extents, new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                        foot = Mathf.Min(foot, s.Jack.Stolen.Model.InverseTransformPoint(bar.TransformPoint(c)).y);
                    }
                    over = foot - s.Jack.Stolen.Data.DimensionsM.y;
                }
                else if (bar != null && bar.TryGetComponent<Renderer>(out var barLook))
                    over = s.Jack.Stolen.Model.InverseTransformPoint(new Vector3(barLook.bounds.center.x, barLook.bounds.min.y, barLook.bounds.center.z)).y - s.Jack.Stolen.Data.DimensionsM.y;
                Say($"crew: took the empty {chosen} through the {s.Jack.StolenThrough} door, {s.Jack.DriversOut} driver(s) pulled out in all; light bar on it {(bar != null ? FormattableString.Invariant($"{over:0.00} m over the roof") : "none")}");
                if (bar == null) { Fail("crew: the stolen police car has no light bar"); p.StandDown(); p.enabled = true; yield break; }
                if (!(Mathf.Abs(over) < 0.15f)) { Fail(FormattableString.Invariant($"crew: the stolen police car's light bar stands {over:0.00} m over its roof")); p.StandDown(); p.enabled = true; yield break; }
                yield return rig.Seconds(0.4f);
                yield return Shot("62-crew-stolen");
                var stolen = s.CarEntry.Car;
                yield return GetOut();
                // lane car-dive: the police car he took stood in the lane by the vehicles group's start; the hands-up driver's car pulled
                // up beside it and the player could not reach that driver's door (ps hi-pv)
                Towed(stolen);
                p.StandDown();
                p.enabled = true;
                Say("crew: on foot again: " + Arming());
            }
        }
    }
}
