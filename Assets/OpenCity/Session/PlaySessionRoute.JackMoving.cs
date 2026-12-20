using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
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
            /// Lane playtest-fix: the owner could not steal a car. The carjack leg takes one that stands; this one takes a car on the move,
            /// as a player does from the pavement, two ways in turn: a civilian car going 1.2-4.5 m/s on a straight stretch, the player
            /// at the kerb a few metres ahead of its front passenger's door, facing it; or a car standing in its lane (at a light or in a
            /// queue), the player by its front passenger's door until it pulls away. The car is never held. The frame "F  Steal car"
            /// shows the F key goes down (the real keyboard); the car he took must have been moving then. The driver bails out of his
            /// own door and the player climbs to the wheel. Up to six cars are tried; one that turned off or sped up is let go.
            /// Shots: the car rolling up, the steal as the doors open, the player at the wheel.
            /// </summary>
            bool shotMovingPrompt;

            IEnumerator JackMoving()
            {
                meter.Begin("jack-moving");
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                s.Crime.Level.Clear();
                var tried = new HashSet<string>();
                int steals = s.Jack.Steals;
                bool onTheMove = false;
                for (int attempt = 0; attempt < 6 && !onTheMove; attempt++)
                {
                    Vector3 me = s.Motor.transform.position;
                    double Gap(GameSystems.Traffic.TrafficCar c)
                    {
                        s.Runner.EnginePose(c, out Vector3 p, out _);
                        return new Vector2(p.x - me.x, p.z - me.z).magnitude;
                    }
                    // room on its lane for the walk-up: no turn for the next metres
                    bool Straight(GameSystems.Traffic.TrafficCar c)
                    {
                        var lane = c.Edge != null && !c.Edge.StartsWith("turn:", StringComparison.Ordinal) ? s.Roads.ById.Get(c.Edge) : null;
                        return lane != null && lane.Length - c.S > c.Speed * 3.5 + 12;
                    }
                    // odd tries: a car standing in its lane, to be taken as it pulls away (on the low tiers the cars coming by have
                    // mostly sped up past 18 km/h by the time they reach the player)
                    bool pullAway = attempt % 2 == 1;
                    bool Pick(GameSystems.Traffic.TrafficCar c) => c.Role == "civilian" && !c.Stationary && !c.Abandoning && c.Criminal == null && !tried.Contains(c.Id) &&
                        Gap(c) < 200 && (pullAway ? c.Speed < 0.2 && c.Edge != null && !c.Edge.StartsWith("turn:", StringComparison.Ordinal) : c.Speed > 1.2 && c.Speed < 4.5 && Straight(c));
                    GameSystems.Traffic.TrafficCar aim = null;
                    for (float until = Time.time + 40f; aim == null && Time.time < until;)
                    {
                        me = s.Motor.transform.position;
                        aim = s.Runner.Traffic.Cars.Where(Pick).OrderBy(Gap).FirstOrDefault();
                        if (aim == null) yield return rig.Seconds(0.25f);
                    }
                    if (aim == null) { Say(pullAway ? "jack-moving: no civilian car standing in its lane within 200 m for 40 s" : "jack-moving: no civilian car going 1.2-4.5 m/s on a straight within 200 m for 40 s"); continue; }
                    tried.Add(aim.Id);
                    string model = OpenCity.Traffic.CarCatalog.Models[OpenCity.Traffic.CarCatalog.ModelOf(aim.Id, aim.Role)];
                    var seat = CarEntryData.Car(model)?.Seat(CarEntry.Passenger);
                    if (seat?.entry == null) { Say($"jack-moving: {aim.Id} ({model}) has no passenger door entry, next"); continue; }
                    s.Runner.EnginePose(aim, out Vector3 at, out Quaternion rot);
                    Vector3 fwd = rot * Vector3.forward;
                    fwd.y = 0f;
                    fwd.Normalize();
                    Vector3 door = at + rot * CarFrame.Point(seat.entry), outward = door - at;
                    outward = Vector3.Project(outward, rot * Vector3.right);
                    outward.y = 0f;
                    outward.Normalize();
                    // where the passenger's door will be in about 1.5 s (beside it for a car standing), a step out onto the kerb side
                    float lead = pullAway ? 0.3f : Mathf.Max(4f, (float)aim.Speed * 1.5f);
                    Vector3 stand = door + fwd * lead + outward * 0.8f;
                    var js = OpenCity.Wanted.CrimeReporter.Js(stand);
                    Vector3 ground = s.City.Ground(js.X, js.Z);
                    Vector3 face = at - stand;
                    face.y = 0f;
                    s.Motor.Teleport(ground + Vector3.up * 0.05f, Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg);
                    rig.Keys();
                    Say(pullAway
                        ? $"jack-moving: {aim.Id} ({model}) stands in its lane; the player waits by its passenger's door for it to pull away"
                        : FormattableString.Invariant($"jack-moving: {aim.Id} ({model}) going {aim.Speed:0.0} m/s; the player waits at the kerb {lead:0.0} m ahead of its passenger's door"));
                    yield return rig.Seconds(0.2f);
                    if (attempt == 0) yield return Shot("24-jackmove-coming");
                    bool Offered() => s.Leg.Hud().Prompt.StartsWith(CarJack.StealPrompt, StringComparison.Ordinal);
                    double Speed() => s.Runner.Traffic.Get(s.Jack.CandidateId ?? aim.Id)?.Speed ?? -1;
                    double speedAtF = -1;
                    if (pullAway)
                    {
                        // the prompt is up while it stands; F only once it rolls (the light changed, the queue moved)
                        for (float until = Time.time + 45f; Time.time < until && !(Offered() && Speed() >= 0.8);)
                        {
                            var c = s.Runner.Traffic.Get(aim.Id);
                            if (c == null || (c.Speed >= 0.8 && !Offered())) break;
                            yield return null;
                        }
                    }
                    else
                        for (float until = Time.time + 6f; Time.time < until && !Offered();)
                        {
                            if (s.Runner.Traffic.Get(aim.Id) == null) break;
                            yield return null;
                        }
                    if (pullAway && Offered() && Speed() < 0.8) { Say($"jack-moving: {aim.Id} did not pull away in 45 s, next"); continue; }
                    if (!Offered())
                    {
                        var still = s.Runner.Traffic.Get(aim.Id);
                        Say(FormattableString.Invariant($"jack-moving: no steal prompt as {aim.Id} came by ({(still != null ? $"{still.Speed:0.0} m/s, {Gap(still):0.0} m off" : "gone")}, prompt '{s.Leg.Hud().Prompt}'), next"));
                        continue;
                    }
                    // the prompt as the car rolls by (one frame for the shot), then F
                    if (Speed() >= 0.5 && !shotMovingPrompt) { shotMovingPrompt = true; yield return Shot("24b-jackmove-prompt"); }
                    if (!Offered()) { Say("jack-moving: the prompt went during the shot, next"); continue; }
                    speedAtF = Speed();
                    yield return rig.Tap(Key.F);
                    if (s.Jack.Steals == steals) { Say($"jack-moving: F at the prompt took nothing (prompt '{s.Leg.Hud().Prompt}'), next"); continue; }
                    Say(FormattableString.Invariant($"jack-moving: F took {s.Jack.StolenId} at {speedAtF:0.0} m/s ({speedAtF * 3.6:0} km/h) through the {s.Jack.StolenThrough} door{(s.Jack.StolenId != aim.Id ? $" (aimed at {aim.Id})" : "")}"));
                    if (speedAtF < 0.5) Say("jack-moving: that car had stopped for the player, not a moving steal; next");
                    yield return rig.Seconds(0.35f);
                    yield return Shot(speedAtF >= 0.5 ? "25-jackmove-taken" : "25-jackmove-taken-stopped");
                    var car = s.Jack.Stolen;
                    for (float until = Time.time + 20f; s.CarEntry.State != CarEntry.Phase.Seated && Time.time < until;) yield return null;
                    if (s.CarEntry.State != CarEntry.Phase.Seated || s.CarEntry.Car != car) { Fail($"jack-moving: the player did not get to the wheel of the car he took on the move ({s.CarEntry.State}, {s.CarEntry.Message})"); yield break; }
                    if (s.CarEntry.ClaimSeat == null || s.CarEntry.ClaimSeat.id != CarEntry.Driver) Fail($"jack-moving: seated in {s.CarEntry.ClaimSeat?.id}, not at the wheel");
                    Say(FormattableString.Invariant($"jack-moving: at the wheel of {car.Data.Id}, {s.Jack.DriversOut} driver(s) out in all, the car at {car.Rig.Body.linearVelocity.magnitude:0.0} m/s"));
                    yield return rig.Seconds(0.4f);
                    yield return Shot(speedAtF >= 0.5 ? "26-jackmove-seated" : "26-jackmove-seated-stopped");
                    yield return GetOut();
                    if (Failed) yield break;
                    steals = s.Jack.Steals;
                    onTheMove = speedAtF >= 0.5; // a car that had stopped for him: try for a moving one again
                }
                if (!onTheMove) Say("jack-moving: no car was taken on the move in six tries");
                Say("jack-moving: on foot again: " + Arming());
                s.Crime.Level.Clear();
            }
        }
    }
}
