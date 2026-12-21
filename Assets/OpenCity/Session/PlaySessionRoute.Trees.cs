using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Smashables;
using OpenCity.Crowd;
using OpenCity.Look;
using OpenCity.MissionCars;
using OpenCity.TwoWheel.Ride;
using OpenCity.Vehicles;
using UnityEngine;
using UnityEngine.InputSystem;

namespace OpenCity.Session
{
    public static partial class PlaySessionRoute
    {
        sealed partial class Play
        {
            // ---- lane tree-colliders: street tree trunks are solid, ridden bikes knock props, a fallen prop is no ghost ----

            /// <summary>The coupe the tree legs and the fallen-prop leg share (left parked where the last one ended).</summary>
            PlayerCar treeCar;
            readonly List<(Vector3 foot, float radius)> trunkBuf = new List<(Vector3 foot, float radius)>();

            /// <summary>A run at a trunk: where the car starts (on the road, 14 m back), the way (level, unit) and the trunk's foot.</summary>
            sealed class TreeRun
            {
                public Vector3 Foot, Start, Dir;
                public float Radius;
            }

            /// <summary>
            /// Lane tree-colliders (--skip=trees leaves it out), in the vehicles group: the player's coupe, through the W key only, into a
            /// street tree's trunk from the carriageway, 14 m back at about 30 degrees to the kerb's normal on a clear run. The trunk is
            /// solid: the car stops before the trunk's centre with an ordinary crash (impacts up, health down). Failed only when the
            /// car's nose ended past the trunk's centre on its line (it went through); no clear run in reach, or a car that was
            /// slow to get going, is said. Shot 90-tree-hit.
            /// </summary>
            IEnumerator TreesLeg()
            {
                meter.Begin("trees");
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                var smash = s.Smash;
                var looked = System.Diagnostics.Stopwatch.StartNew();
                var runs = FindTreeRuns(smash, treeCar, 4, out string why);
                Say(FormattableString.Invariant($"trees: {TileTrunks.Total} trunks in {TileTrunks.Loaded.Count} loaded tiles (built in {TileTrunks.BuildMs:0.0} ms); {runs.Count} clear run(s) in {looked.Elapsed.TotalMilliseconds:0} ms; left out: {why}"));
                // the runs are engine-space points: a teleport to one far off can move the floating origin a 768 m cell, and every
                // run not yet tried must move with it (a stale start once put the player in the void, 763 m from the street)
                Vector3 mark = OriginMark();
                void Rebase()
                {
                    Vector3 d = mark - OriginMark();
                    if (d == Vector3.zero) return;
                    mark -= d;
                    foreach (var x in runs) { x.Start += d; x.Foot += d; }
                    Say(FormattableString.Invariant($"trees: the origin moved ({d.x:0}, {d.z:0}) m; the runs moved with it"));
                }
                foreach (var r in runs)
                {
                    if (Failed) yield break;
                    Rebase();
                    var rot = Quaternion.LookRotation(r.Dir, Vector3.up);
                    TreeClearTraffic(r.Start + r.Dir * 7f);
                    yield return StandBy(r.Start, r.Dir);
                    if (Failed) yield break;
                    Rebase();
                    // the whole run, from the car's tail to 0.7 m before the trunk
                    Vector3 tail = r.Start - r.Dir * 2.9f, stopAt = r.Foot - r.Dir * 0.7f;
                    stopAt.y = r.Start.y;
                    string taken = SpotTaken((tail + stopAt) * 0.5f, r.Dir, 1.25f, Flat(tail, stopAt) * 0.5f, treeCar);
                    if (taken != null) { Say($"trees: {taken} on the run's start once the street was drawn round it; trying the next"); continue; }
                    int knocks = treeCar != null ? treeCar.Rig.Crashes.Impacts : 0;
                    yield return SeatCar(r.Start, rot, "90-tree-car");
                    if (Failed) yield break;
                    var fresh = new bool[1];
                    yield return FreshCar("trees", knocks, fresh);
                    if (!fresh[0]) continue;
                    Rebase();
                    var car = treeCar;
                    bool clear = false;
                    for (float until = Time.time + 6f; !(clear = !TreeWalkers(r.Start, r.Dir, 16f, true)) && Time.time < until;) { TreeClearTraffic(r.Start + r.Dir * 7f); yield return null; }
                    if (!clear) { Say("trees: walkers in the run; trying the next"); continue; }
                    // the origin may have moved while the car was placed: the trunk is found again 14 m ahead of it
                    if (!TileTrunks.Nearest(car.Model.position + r.Dir * 14f, 3f, out Vector3 foot, out float radius)) { Say("trees: the trunk is not 14 m ahead of the car any more; trying the next"); continue; }
                    Vector3 dir = foot - car.Model.position;
                    dir.y = 0f;
                    dir.Normalize();
                    int impacts = car.Rig.Crashes.Impacts;
                    double health = car.Rig.Damage.Health;
                    float peak = 0f, speed = 0f;
                    bool fast = false;
                    rig.Keys(Key.W);
                    for (float until = Time.time + 6f; Time.time < until && !Failed;)
                    {
                        var v = car.Rig.Body.linearVelocity;
                        speed = new Vector2(v.x, v.z).magnitude;
                        peak = Mathf.Max(peak, speed);
                        if (speed > 5f) fast = true;
                        if (fast && speed < 0.5f) break;
                        TreeClearTraffic(car.Model.position + dir * 7f);
                        yield return null;
                    }
                    rig.Keys();
                    Vector3 nose = car.Model.position + car.Model.forward * (car.Data.DimensionsM.z * 0.5f);
                    Vector3 rel = nose - foot;
                    rel.y = 0f;
                    float along = Vector3.Dot(rel, dir), lateral = Vector3.Cross(dir, rel).magnitude;
                    yield return Stop(car);
                    Say(FormattableString.Invariant($"trees: the {car.Data.Id} hit the trunk (r {radius:0.00} m) at up to {peak:0.0} m/s, stopped at {speed:0.0} m/s; nose {along:0.00} m past the trunk's centre ({lateral:0.00} m off its line); impacts {impacts} -> {car.Rig.Crashes.Impacts}, health {health:0.000} -> {car.Rig.Damage.Health:0.000}"));
                    if (!fast) Say("trees: the car never got past 5 m/s on the run (a slow start, or something held it)");
                    else if (along > 0.4f && lateral < 0.6f) Fail(FormattableString.Invariant($"the car went through a tree trunk: its nose is {along:0.00} m past the trunk's centre, {lateral:0.00} m off its line (peak {peak:0.0} m/s, impacts {impacts} -> {car.Rig.Crashes.Impacts})"));
                    Vector3 across = Vector3.Cross(Vector3.up, dir);
                    Vector3 eye = nose + across * 6f + dir * 2.5f + Vector3.up * 1.8f;
                    yield return WorldShot("90-tree-hit", eye, (nose + foot) * 0.5f + Vector3.up * 0.9f, 50f);
                    break;
                }
                if (treeCar != null && s.CarEntry.State == CarEntry.Phase.Seated) { yield return Stop(treeCar); yield return GetOut(); }
            }

            /// <summary>
            /// Lane tree-colliders, in the vehicles group (--skip=trees-traffic): the player on a tree-lined pavement beside a road with
            /// traffic for 15 s; every frame each traffic car near is a 2.0 x 4.8 m box on its pose and any trunk centre inside it is a
            /// violation (traffic cars are kinematic proxies on lanes, the trunks stand behind the kerb). Counted and said, never failed.
            /// Shot 91-trees-traffic.
            /// </summary>
            IEnumerator TreesTrafficLeg()
            {
                meter.Begin("trees-traffic");
                if (s.Runner == null || s.Runner.Traffic == null) { Say("trees-traffic: no traffic in the session"); yield break; }
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                // a moving civilian car with a trunk near its path, and the pavement beside that trunk
                bool found = false;
                Vector3 along = Vector3.forward, roadSide = Vector3.zero;
                for (float until = Time.time + 30f; !found && Time.time < until && !Failed;)
                {
                    Vector3 me = s.Motor.transform.position;
                    foreach (var c in s.Runner.Traffic.Cars)
                    {
                        if (c.Role != "civilian" || c.Stationary || c.Speed < 2) continue;
                        s.Runner.EnginePose(c, out Vector3 cp, out _);
                        if (Flat(cp, me) > 160f) continue;
                        trunkBuf.Clear();
                        TileTrunks.Near(cp, 7f, trunkBuf);
                        if (trunkBuf.Count == 0) continue;
                        var t = trunkBuf[0];
                        Vector3 outDir = RoadSide(t.foot);
                        if (outDir == Vector3.zero) continue;
                        along = Vector3.Cross(Vector3.up, outDir);
                        roadSide = outDir;
                        Vector3 stand = t.foot - outDir * 1f + along * 2.5f;
                        if (!Physics.Raycast(stand + Vector3.up * 6f, Vector3.down, out var hit, 12f, 1, QueryTriggerInteraction.Ignore)) continue;
                        s.Motor.Teleport(new Vector3(stand.x, hit.point.y + 0.05f, stand.z), Mathf.Atan2(along.x, along.z) * Mathf.Rad2Deg);
                        found = true;
                        break;
                    }
                    if (!found) yield return rig.Seconds(0.5f);
                }
                if (!found) { Say("trees-traffic: no moving traffic car near a tree within 30 s"); yield break; }
                yield return rig.Seconds(0.5f);
                int checkedFrames = 0, violations = 0;
                float closest = 999f;
                var seen = new HashSet<string>();
                string first = null;
                bool shot = false;
                Vector3 shotLook = Vector3.zero;
                for (float until = Time.time + 15f; Time.time < until && !Failed;)
                {
                    Vector3 me = s.Motor.transform.position;
                    bool wantShot = false;
                    foreach (var c in s.Runner.Traffic.Cars)
                    {
                        s.Runner.EnginePose(c, out Vector3 cp, out Quaternion cr);
                        float gap = Flat(cp, me);
                        if (gap > 60f) continue;
                        checkedFrames++;
                        closest = Mathf.Min(closest, gap);
                        trunkBuf.Clear();
                        TileTrunks.Near(cp, 7f, trunkBuf);
                        foreach (var t in trunkBuf)
                        {
                            Vector3 local = Quaternion.Inverse(cr) * (t.foot - cp);
                            if (Mathf.Abs(local.x) < 1.0f + t.radius && Mathf.Abs(local.z) < 2.4f + t.radius)
                            {
                                violations++;
                                if (seen.Add(c.Id + "@" + Mathf.RoundToInt(t.foot.x) + "," + Mathf.RoundToInt(t.foot.z)) && first == null)
                                    first = FormattableString.Invariant($"{c.Id} at ({cp.x:0.0}, {cp.z:0.0}), trunk {local.x:0.00} m across and {local.z:0.00} m along it");
                            }
                        }
                        if (!shot && !c.Stationary && gap > 6f && gap < 22f)
                        {
                            Vector3 to = cp - me;
                            to.y = 0f;
                            shotLook = along * Mathf.Sign(Vector3.Dot(along, to));
                            wantShot = true;
                        }
                    }
                    if (wantShot)
                    {
                        shot = true;
                        // up and behind the player on the pavement, along the kerb: the trunk line on one side, the car passing it on the other
                        yield return WorldShot("91-trees-traffic", me - shotLook * 5f - roadSide * 1.5f + Vector3.up * 3.6f, me + shotLook * 14f + roadSide * 3f + Vector3.up * 0.8f, 60f);
                        continue;
                    }
                    yield return null;
                }
                Say(FormattableString.Invariant($"trees-traffic: {checkedFrames} car-frames within 60 m, closest {closest:0.0} m, {violations} frame(s) with a trunk centre inside a car's box ({seen.Count} car/trunk pair(s)){(first != null ? "; first: " + first : "")}{(shot ? "" : "; no car passed close enough for the shot")}"));
            }

            /// <summary>
            /// Lane tree-colliders, in the vehicles group (--skip=bike-smash): a bicycle ridden, through the W key only, at a street bin on
            /// a clear run (the smash leg's runs) knocks it over like a car does (<c>RiderSmashed</c>). Said, not failed: no run in
            /// reach, a bin it did not break, a bike that crashed. The bike is parked on the pavement after. Shot 92-bike-bin.
            /// </summary>
            IEnumerator BikeSmashLeg()
            {
                meter.Begin("bike-smash");
                var smash = s.Smash;
                if (smash == null) { Say("bike-smash: no street smash in the session"); yield break; }
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                if (s.BikeEntry.State != BikeEntry.Phase.OnFoot) { Say("bike-smash: the player is on a bike already"); yield break; }
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                var found = FindRuns(smash, SmashKind.Bin, null, out string why);
                Say($"bike-smash: {found.Count} bin run(s); left out: {why}");
                SmashRun run = null;
                foreach (var r in found.Take(5))
                {
                    if (r.Prop.State != StreetSmash.PropState.Intact) continue;
                    ClearTraffic(smash, r);
                    bool clear = false;
                    for (float until = Time.time + 5f; !(clear = !WalkerIn(smash, r, true)) && Time.time < until;) { ClearTraffic(smash, r); yield return null; }
                    if (!clear) continue;
                    yield return StandBy(r.StartFrom(smash), r.Dir);
                    if (Failed) yield break;
                    string blocked = RunBlocked(smash, r, null);
                    if (blocked == null)
                    {
                        // the bike's own path, start to bin, against the cars' footprints (a parked car's corner is not its centre)
                        Vector3 rideFrom = r.StartFrom(smash), rideTo = smash.WorldOf(r.Prop);
                        float rideHalf = Flat(rideFrom, rideTo) * 0.5f;
                        blocked = SpotTaken((rideFrom + rideTo) * 0.5f, rideTo - rideFrom, 0.8f, Mathf.Max(0.5f, rideHalf - 0.8f), null);
                    }
                    if (blocked == null) { run = r; break; }
                    Say($"bike-smash: {blocked} in the bin run; trying the next");
                }
                if (run == null) { Say("bike-smash: no bin run that is clear of walkers and cars"); yield break; }
                var prop = run.Prop;
                var rot = Quaternion.LookRotation(run.Dir, Vector3.up);
                // the run's start is taken from the bin each time: an origin shift moves the bin, not a cached point
                Vector3 start = run.StartFrom(smash);
                if (Physics.Raycast(start + Vector3.up * 3f, Vector3.down, out var road, 8f, 1, QueryTriggerInteraction.Ignore)) start.y = road.point.y;
                var spawned = PlayerBike.Spawn(BikeCatalog.Bicycle, start, rot);
                var bike = spawned;
                yield return rig.Seconds(0.5f);
                s.Motor.Teleport(run.StartFrom(smash) - bike.transform.right * 1.2f - bike.transform.forward * 0.5f + Vector3.up * 0.05f, rot.eulerAngles.y);
                yield return rig.Seconds(0.5f);
                yield return rig.GetOn();
                if (Failed) yield break;
                bike = s.BikeEntry.Bike ?? bike;
                if (bike != spawned) Say($"bike-smash: F took another bike ({bike.Data.Id} at {Flat(bike.transform.position, start):0.0} m), not the bicycle put down for the leg");
                bike.Measure = false;
                float placed = Flat(bike.transform.position, start);
                if (placed > 0.5f) bike.Place(start, rot, 0);
                yield return rig.Seconds(0.5f);
                Say(FormattableString.Invariant($"bike-smash: on the {bike.Data.Id}: {s.BikeEntry.State}, ridden {bike.Ridden}, input {bike.AcceptInput}, on the stand {bike.OnStand:0.00}, seam busy {bike.Seam != null && bike.Seam.Busy}, held {s.Held}; {placed:0.0} m from the start before it was placed, the bin {Vector3.Dot(smash.WorldOf(prop) - bike.transform.position, run.Dir):0.0} m ahead"));
                int riderSmashed = smash.RiderSmashed;
                float peak = 0f, hitAt = -1f, pedal = 0f;
                Vector3 rodeFrom = bike.transform.position;
                string ended = "8 s";
                rig.Keys(Key.W);
                for (float until = Time.time + 8f; Time.time < until && !Failed;)
                {
                    peak = Mathf.Max(peak, (float)bike.Output.SpeedMps);
                    pedal = Mathf.Max(pedal, bike.Intent.Throttle);
                    if (prop.State == StreetSmash.PropState.Broken) { hitAt = Time.time; ended = "the bin broke"; break; }
                    if (bike.Crashed) { ended = "crashed"; break; }
                    if (Vector3.Dot(bike.transform.position - smash.WorldOf(prop), run.Dir) > 2f) { ended = "past the bin"; break; }
                    ClearTraffic(smash, run);
                    yield return null;
                }
                Say(FormattableString.Invariant($"bike-smash: the ride ended ({ended}): moved {Flat(bike.transform.position, rodeFrom):0.0} m, pedal effort up to {pedal:0.00}, {s.BikeEntry.State}, input {bike.AcceptInput}, held {s.Held}"));
                float atHit = (float)bike.Output.SpeedMps;
                rig.Keys();
                yield return rig.Seconds(0.3f);
                Vector3 across = Vector3.Cross(Vector3.up, run.Dir);
                if (Vector3.Dot(across, run.Road) < 0f) across = -across;
                Vector3 foot = smash.WorldOf(prop);
                // above the parked cars' roofs, from the road side
                yield return WorldShot("92-bike-bin", foot + across * 5f + run.Dir * 2f + Vector3.up * 3.4f, foot + Vector3.up * 0.4f, 55f);
                Say(FormattableString.Invariant($"bike-smash: the bicycle {(hitAt >= 0f ? "broke" : "did not break")} the bin, at {atHit:0.0} m/s (up to {peak:0.0}); RiderSmashed {riderSmashed} -> {smash.RiderSmashed}; crashed {bike.Crashed}{(bike.Crashed ? " (" + bike.CrashCause + ")" : "")}"));
                // stop, then F gets off (a crashed rider gets up by himself)
                for (float until = Time.time + 6f; s.BikeEntry.State == BikeEntry.Phase.Riding && !bike.Crashed && Time.time < until;)
                {
                    rig.Keys(Key.S);
                    if (Mathf.Abs((float)bike.Output.SignedSpeedMps) < 0.2f) break;
                    yield return null;
                }
                rig.Keys();
                yield return rig.Seconds(0.3f);
                for (float until = Time.time + 14f; s.BikeEntry.State != BikeEntry.Phase.OnFoot && Time.time < until;)
                {
                    // still riding: stand the bike still and press F again (a crashed rider gets up by himself)
                    if (s.BikeEntry.State == BikeEntry.Phase.Riding && !bike.Crashed)
                    {
                        for (float stop = Time.time + 3f; Mathf.Abs((float)bike.Output.SignedSpeedMps) > 0.2f && Time.time < stop;) { rig.Keys(Key.S); yield return null; }
                        rig.Keys();
                        yield return rig.Tap(Key.F);
                        yield return rig.Seconds(1.5f);
                        continue;
                    }
                    yield return null;
                }
                if (s.BikeEntry.State != BikeEntry.Phase.OnFoot) { Say($"bike-smash: the player is still {s.BikeEntry.State} 14 s after the ride; the bike is left where it is"); yield break; }
                yield return rig.Seconds(0.6f);
                // the bike out of the road: on the kerb side of the bin
                Vector3 side = Vector3.Cross(Vector3.up, run.Road);
                Vector3 park = smash.WorldOf(prop) - run.Road * 1.2f + side * 2f;
                if (Physics.Raycast(park + Vector3.up * 4f, Vector3.down, out var hit, 8f, 1, QueryTriggerInteraction.Ignore)) park.y = hit.point.y;
                bike.Park(park, Quaternion.LookRotation(side, Vector3.up));
                yield return rig.Seconds(0.3f);
            }

            /// <summary>
            /// Lane tree-colliders, in the vehicles group (--skip=fallen-prop): a street lamp knocked over by hand (Knock, towards the
            /// road) and the player's coupe, W only at 6 to 9 m/s, driven from 12 m back across the pole where it lies
            /// (square to it, else at 45 degrees: a pole along the run is met at no closing speed), from a start clear of every car's footprint.
            /// The piece is bumped (<c>Bumps</c> up, it moves, the car loses a little health). Failed only for the old ghost: the car's
            /// body overlapping the piece by more than 0.3 m with no bump counted and the piece not moved. Shot 94-fallen-lamp-bump.
            /// </summary>
            IEnumerator FallenPropLeg()
            {
                meter.Begin("fallen-prop");
                var smash = s.Smash;
                if (smash == null) { Say("fallen-prop: no street smash in the session"); yield break; }
                if (s.BikeEntry.State != BikeEntry.Phase.OnFoot) { Say($"fallen-prop: the player is {s.BikeEntry.State} on a bike; left out"); yield break; }
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                var found = FindRuns(smash, SmashKind.Lamp, treeCar, out string why);
                Say($"fallen-prop: {found.Count} lamp run(s); left out: {why}");
                int tried = 0;
                foreach (var r in found)
                {
                    if (Failed || tried >= 3) break;
                    if (r.Prop.State != StreetSmash.PropState.Intact) continue;
                    tried++;
                    var prop = r.Prop;
                    TreeClearTraffic(smash.WorldOf(prop));
                    smash.Knock(prop, r.Road, 7);
                    yield return rig.Seconds(2.5f);
                    TreeClearTraffic(smash.WorldOf(prop));
                    var piece = smash.PieceOf(prop);
                    if (piece == null) { Say("fallen-prop: the knocked lamp left no piece; trying the next"); continue; }
                    Vector3 centre = PieceCentre(piece);
                    // it must lie on the road: not on a parked car's roof, not lost under the road
                    float groundY = Physics.Raycast(centre + Vector3.up * 3f, Vector3.down, out var under, 8f, 1, QueryTriggerInteraction.Ignore) ? under.point.y : float.NaN;
                    if (float.IsNaN(groundY) || centre.y < groundY - 0.05f || centre.y > groundY + 0.6f)
                    {
                        Say(FormattableString.Invariant($"fallen-prop: the knocked lamp does not lie on the road: its middle at y {centre.y:0.00}, the ground under it at {groundY:0.00}; trying the next"));
                        continue;
                    }
                    Vector3 kerb = Vector3.Cross(Vector3.up, r.Road);
                    // across the pole where it lies (a pole the car drove along would close on it at no speed): square to it, then at
                    // 45 degrees, from 12 m back on level road to 4 m past it
                    Vector3 pole = PieceAxis(piece);
                    if (pole == Vector3.zero) pole = r.Road;
                    Vector3 square = Vector3.Cross(Vector3.up, pole);
                    Vector3 dir = Vector3.zero, from = Vector3.zero;
                    string last = "no ground";
                    foreach (Vector3 way in new[] { square, -square, (square + pole).normalized, (square - pole).normalized, (-square + pole).normalized, (-square - pole).normalized })
                    {
                        Vector3 d = way;
                        Vector3 p = centre - d * 12f, past = centre + d * 4f;
                        if (!Physics.Raycast(p + Vector3.up * 8f, Vector3.down, out var hit, 16f, 1, QueryTriggerInteraction.Ignore)) { last = "no ground 12 m back"; continue; }
                        if (Mathf.Abs(hit.point.y - groundY) > 0.12f) { last = "the ground 12 m back is not level with the pole"; continue; }
                        if (!Physics.Raycast(past + Vector3.up * 8f, Vector3.down, out var beyond, 16f, 1, QueryTriggerInteraction.Ignore) || Mathf.Abs(beyond.point.y - groundY) > 0.12f) { last = "no level road past the pole"; continue; }
                        Vector3 a = new Vector3(p.x, hit.point.y, p.z);
                        string held = CorridorBlocked(a, new Vector3(past.x, hit.point.y, past.z), hit.point.y, treeCar, smash, prop)
                                      ?? SpotTaken(a, d, 1.25f, 2.9f, treeCar);
                        if (held != null) { last = held; continue; }
                        dir = d;
                        from = new Vector3(p.x, hit.point.y + 0.1f, p.z);
                        break;
                    }
                    if (dir == Vector3.zero) { Say($"fallen-prop: no clear run across the fallen lamp ({last}); trying the next"); continue; }
                    Say(FormattableString.Invariant($"fallen-prop: the pole lies {Vector3.Angle(pole, kerb):0} deg off the kerb; the run crosses it at {Vector3.Angle(dir, pole):0} deg"));
                    TreeClearTraffic(centre);
                    Vector3 mark = OriginMark();
                    yield return StandBy(from, dir);
                    if (Failed) yield break;
                    // the stand-by teleport may have moved the floating origin: the points worked out before it move with it
                    Vector3 shiftBy = mark - OriginMark();
                    from += shiftBy; centre += shiftBy;
                    Vector3 runTail = from - dir * 2.9f, runEnd = centre + dir * 4f;
                    runEnd.y = from.y;
                    string nowTaken = SpotTaken((runTail + runEnd) * 0.5f, dir, 1.25f, Flat(runTail, runEnd) * 0.5f, treeCar);
                    if (nowTaken != null) { Say($"fallen-prop: {nowTaken} on the run's start once the street was drawn round it; trying the next"); continue; }
                    var rot = Quaternion.LookRotation(dir, Vector3.up);
                    int knocks = treeCar != null ? treeCar.Rig.Crashes.Impacts : 0;
                    yield return SeatCar(from, rot, "94-fallen-car");
                    if (Failed) yield break;
                    var fresh = new bool[1];
                    yield return FreshCar("fallen-prop", knocks, fresh);
                    if (!fresh[0]) continue;
                    var car = treeCar;
                    bool clear = false;
                    for (float until = Time.time + 5f; !(clear = !TreeWalkers(from, dir, 20f, true)) && Time.time < until;) { TreeClearTraffic(centre); yield return null; }
                    if (!clear) { Say("fallen-prop: walkers in the run; trying the next"); continue; }
                    centre = PieceCentre(piece);
                    var carBodies = new HashSet<Collider>(car.Model.GetComponentsInChildren<Collider>().Concat(car.GetComponentsInChildren<Collider>()).Where(SolidShape));
                    var poles = piece.GetComponentsInChildren<Collider>().Where(SolidShape).ToList();
                    int bumps = smash.Bumps;
                    double health = car.Rig.Damage.Health;
                    Vector3 before = centre;
                    float peak = 0f, deepest = 0f;
                    rig.Keys(Key.W);
                    for (float until = Time.time + 5f; Time.time < until && !Failed;)
                    {
                        var v = car.Rig.Body.linearVelocity;
                        float speed = new Vector2(v.x, v.z).magnitude;
                        peak = Mathf.Max(peak, speed);
                        rig.Set(Key.W, speed < 8.5f);
                        foreach (var cc in carBodies)
                            foreach (var pc in poles)
                            {
                                if (cc == null || pc == null) continue;
                                if (Physics.ComputePenetration(cc, cc.transform.position, cc.transform.rotation, pc, pc.transform.position, pc.transform.rotation, out _, out float depth))
                                    deepest = Mathf.Max(deepest, depth);
                            }
                        if (Vector3.Dot(car.Model.position - PieceCentre(piece), dir) > 5f) break;
                        TreeClearTraffic(PieceCentre(piece));
                        yield return null;
                    }
                    Vector3 after = PieceCentre(piece);
                    float moved = Flat(before, after);
                    Say(FormattableString.Invariant($"fallen-prop: the {car.Data.Id} drove across the fallen lamp at up to {peak:0.0} m/s; Bumps {bumps} -> {smash.Bumps}; the piece moved {moved:0.00} m ({before.x:0.0},{before.z:0.0} -> {after.x:0.0},{after.z:0.0}); deepest overlap {deepest:0.00} m; health {health:0.000} -> {car.Rig.Damage.Health:0.000}"));
                    if (deepest > 0.3f && smash.Bumps == bumps && moved < 0.05f)
                        Fail(FormattableString.Invariant($"the car drove through a fallen lamp (overlap {deepest:0.00} m, no bump counted, the piece did not move; peak {peak:0.0} m/s)"));
                    rig.Keys();
                    Vector3 nearC = car.Model.position, lies = new Vector3(after.x, groundY, after.z);
                    nearC.y = groundY;
                    yield return WorldShot("94-fallen-lamp-bump", lies - dir * 7f + Vector3.up * 4f, (lies * 2f + nearC) / 3f + Vector3.up * 0.4f, 55f);
                    rig.Keys();
                    break;
                }
                if (treeCar != null && s.CarEntry.State == CarEntry.Phase.Seated) { yield return Stop(treeCar); yield return GetOut(); }
            }

            // ---- helpers of the tree legs ----

            /// <summary>The floating origin's place now, as an engine-space offset: a point kept across a teleport moves by the
            /// mark taken before it minus the mark after it.</summary>
            static Vector3 OriginMark()
            {
                var o = global::OpenCity.City.FloatingOrigin.Active;
                return o == null ? Vector3.zero : new Vector3((float)o.OriginX, 0f, (float)o.OriginZ);
            }

            /// <summary>Spawns the shared coupe (first time) or moves it, parked, to <paramref name="at"/> facing <paramref name="rot"/> and has the player sit in it.</summary>
            IEnumerator SeatCar(Vector3 at, Quaternion rot, string shot)
            {
                if (treeCar == null)
                {
                    treeCar = PlayerCar.Spawn("vireo_coupe", at, rot);
                    CarVehicleLeg.Park(treeCar);
                    CarEntry.Register(treeCar);
                    s.Cars.Add(treeCar);
                    yield return rig.Seconds(0.8f);
                }
                else
                {
                    treeCar.Place(at, rot);
                    yield return rig.Seconds(0.6f);
                    treeCar.Place(at, rot);
                    yield return rig.Seconds(0.3f);
                }
                if (s.CarEntry.State == CarEntry.Phase.Seated && s.CarEntry.Car == treeCar) yield break;
                if (s.CarEntry.State == CarEntry.Phase.Seated) { yield return GetOut(); if (Failed) yield break; }
                Vector3 door = treeCar.Model.position - treeCar.Model.right * 1.6f;
                s.Motor.Teleport(door + Vector3.up * 0.05f, treeCar.Model.eulerAngles.y);
                yield return rig.Seconds(0.4f);
                yield return GetIn(treeCar, shot);
            }

            /// <summary>The unit direction from <paramref name="foot"/> towards the road (the mean of the ring points 3 m round it that stand 0.06 to 0.6 m below it), or zero.</summary>
            static Vector3 RoadSide(Vector3 foot)
            {
                Vector3 sum = Vector3.zero;
                for (int k = 0; k < 16; k++)
                {
                    float a = k * 22.5f * Mathf.Deg2Rad;
                    Vector3 v = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                    if (!Physics.Raycast(foot + v * 3f + Vector3.up * 6f, Vector3.down, out var hit, 12f, 1, QueryTriggerInteraction.Ignore)) continue;
                    float drop = foot.y - hit.point.y;
                    if (drop > 0.06f && drop < 0.6f) sum += v;
                }
                return sum.sqrMagnitude < 0.01f ? Vector3.zero : sum.normalized;
            }

            /// <summary>
            /// Up to <paramref name="want"/> trunks within 90 m of the player, nearest first, each with a clear run at it: the car starts
            /// 14 m back on the road (0.06 to 0.6 m below the trunk's pavement), at 30, then 0, 45 degrees either side of the road
            /// side's normal; nothing solid (no building, prop, parked car, traffic) in the corridor up to 0.7 m before the trunk.
            /// </summary>
            List<TreeRun> FindTreeRuns(StreetSmash smash, PlayerCar own, int want, out string why)
            {
                var found = new List<TreeRun>();
                var near = new List<(Vector3 foot, float radius)>();
                Vector3 me = s.Motor.transform.position;
                TileTrunks.Near(me, 90f, near);
                near.Sort((a, b) => Flat(a.foot, me).CompareTo(Flat(b.foot, me)));
                int tried = 0, noRoad = 0, ground = 0, kerb = 0, held = 0;
                foreach (var t in near)
                {
                    if (found.Count >= want || tried >= 40) break;
                    tried++;
                    Vector3 outDir = RoadSide(t.foot);
                    if (outDir == Vector3.zero) { noRoad++; continue; }
                    foreach (float deg in new[] { 30f, -30f, 0f, 45f, -45f })
                    {
                        Vector3 back = Quaternion.AngleAxis(deg, Vector3.up) * outDir;
                        Vector3 start = t.foot + back * 14f;
                        if (!Physics.Raycast(start + Vector3.up * 6f, Vector3.down, out var hit, 12f, 1, QueryTriggerInteraction.Ignore)) { ground++; continue; }
                        float drop = t.foot.y - hit.point.y;
                        if (drop < 0.06f || drop > 0.6f) { kerb++; continue; }
                        Vector3 stop = t.foot + back * 0.7f;
                        string reason = CorridorBlocked(new Vector3(start.x, hit.point.y, start.z), new Vector3(stop.x, hit.point.y, stop.z), hit.point.y, own, smash, null);
                        if (reason == null) reason = SpotTaken(new Vector3(start.x, hit.point.y, start.z), -back, 1.25f, 2.9f, own);
                        if (reason != null) { held++; continue; }
                        found.Add(new TreeRun { Foot = t.foot, Radius = t.radius, Dir = -back, Start = new Vector3(start.x, hit.point.y + 0.1f, start.z) });
                        break;
                    }
                }
                why = $"{tried} tried; no road side {noRoad}, no ground {ground}, not on the road {kerb}, blocked {held}";
                return found;
            }

            /// <summary>What stands in the corridor from <paramref name="from"/> (and 2 m behind it) to <paramref name="to"/> now, or null: a solid
            /// (not the road, not the player's car), a parked car, a street prop but <paramref name="except"/>, a traffic car.</summary>
            string CorridorBlocked(Vector3 from, Vector3 to, float y, PlayerCar own, StreetSmash smash, StreetSmash.Prop except)
            {
                Vector3 d = to - from;
                d.y = 0f;
                float len = d.magnitude;
                if (len < 1f) return "no room";
                d /= len;
                Vector3 back = from - d * 2f;
                Vector3 mid = (back + to) * 0.5f;
                int mask = Physics.DefaultRaycastLayers & ~(1 << 2) & ~(1 << OpenCity.Tiers.PhysicsLayers.Vehicle);
                if (Blocked(new Vector3(mid.x, y + 1.1f, mid.z), new Vector3(1.3f, 0.65f, len * 0.5f + 1f), Quaternion.LookRotation(d, Vector3.up), mask, own)) return "something solid";
                bool In(Vector3 at, float before, float after, float width)
                {
                    Vector3 rel = at - from;
                    float t = Vector3.Dot(rel, d);
                    rel.y = 0f;
                    return t > -before && t < len + after && Vector3.Cross(d, rel).magnitude < width;
                }
                if (smash != null && smash.Props.Any(o => o != except && In(o.World, 3f, 2f, 1.8f))) return "a street prop";
                if (s.Parked != null)
                {
                    foreach (var v in s.Parked.Views) if (In(v.at, 3f, 3f, 2.4f)) return "a parked car";
                    foreach (var c in s.Parked.RealCars) if (c != null && c != own && c.Model != null && In(c.Model.position, 3f, 3f, 2.4f)) return "a parked car";
                }
                foreach (var c in s.Cars) if (c != null && c != own && c.Model != null && In(c.Model.position, 3f, 3f, 2.4f)) return "a parked car";
                if (s.Runner != null && s.Runner.Traffic != null && s.Runner.Traffic.Cars.Any(c =>
                    { s.Runner.EnginePose(c, out Vector3 cp, out _); return Flat(cp, (from + to) * 0.5f) < len * 0.5f + 10f; })) return "traffic";
                return null;
            }

            /// <summary>The player, on foot, 8 m behind <paramref name="at"/> (against <paramref name="dir"/>) for 0.8 s: the parked cars are drawn,
            /// and given colliders, only round the player, so a run picked from afar is looked at again from there.</summary>
            IEnumerator StandBy(Vector3 at, Vector3 dir)
            {
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                dir.y = 0f;
                Vector3 p = at - dir.normalized * 8f;
                if (Physics.Raycast(p + Vector3.up * 8f, Vector3.down, out var hit, 16f, 1, QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
                else p = at;
                s.Motor.Teleport(p + Vector3.up * 0.05f, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg);
                yield return rig.Seconds(0.8f);
            }

            /// <summary>
            /// What overlaps the level box at <paramref name="at"/> facing <paramref name="dir"/> (half width <paramref name="halfW"/>, half
            /// length <paramref name="halfL"/>), or null: a drawn parked car (its own footprint and heading, not only its centre: one parked
            /// nose to tail with the box's end was missed), a real parked car or a session car but <paramref name="own"/>, a traffic car,
            /// any car body the physics has there. The spot a car is put down on, or a bike's path.
            /// </summary>
            string SpotTaken(Vector3 at, Vector3 dir, float halfW, float halfL, PlayerCar own)
            {
                dir.y = 0f;
                if (dir.sqrMagnitude < 1e-6f) return null;
                dir.Normalize();
                if (s.Parked != null)
                {
                    foreach (var v in s.Parked.Views)
                        if (BoxesMeet(at, dir, halfW, halfL, v.at, CitySetup.UnityYaw(v.yaw) * Vector3.forward, 1.05f, 2.6f)) return "a parked car";
                    foreach (var c in s.Parked.RealCars)
                        if (c != null && c != own && c.Model != null && BoxesMeet(at, dir, halfW, halfL, c.Model.position, c.Model.forward, HalfOf(c).x, HalfOf(c).z)) return "a parked car";
                }
                foreach (var c in s.Cars)
                    if (c != null && c != own && c.Model != null && BoxesMeet(at, dir, halfW, halfL, c.Model.position, c.Model.forward, HalfOf(c).x, HalfOf(c).z)) return "a session car";
                if (s.Runner != null && s.Runner.Traffic != null)
                    foreach (var c in s.Runner.Traffic.Cars)
                    {
                        s.Runner.EnginePose(c, out Vector3 cp, out Quaternion cr);
                        if (BoxesMeet(at, dir, halfW, halfL, cp, cr * Vector3.forward, 1.05f, 2.6f)) return "traffic";
                    }
                if (Blocked(at + Vector3.up * 1.0f, new Vector3(halfW, 0.6f, halfL), Quaternion.LookRotation(dir, Vector3.up), 1 << OpenCity.Tiers.PhysicsLayers.Vehicle, own)) return "a car body";
                return null;
            }

            static Vector3 HalfOf(PlayerCar c) => c.Data != null ? c.Data.DimensionsM * 0.5f : new Vector3(0.95f, 0.75f, 2.4f);

            /// <summary>Whether two level rectangles (centre, forward, half width, half length) overlap: separating axes.</summary>
            static bool BoxesMeet(Vector3 ca, Vector3 fa, float wa, float la, Vector3 cb, Vector3 fb, float wb, float lb)
            {
                fa.y = 0f; fb.y = 0f;
                if (fa.sqrMagnitude < 1e-6f || fb.sqrMagnitude < 1e-6f) return Flat(ca, cb) < Mathf.Max(wa, la) + Mathf.Max(wb, lb);
                fa.Normalize(); fb.Normalize();
                Vector3 ra = new Vector3(fa.z, 0f, -fa.x), rb = new Vector3(fb.z, 0f, -fb.x), d = cb - ca;
                d.y = 0f;
                for (int k = 0; k < 4; k++)
                {
                    Vector3 axis = k == 0 ? fa : k == 1 ? ra : k == 2 ? fb : rb;
                    float pa = la * Mathf.Abs(Vector3.Dot(fa, axis)) + wa * Mathf.Abs(Vector3.Dot(ra, axis));
                    float pb = lb * Mathf.Abs(Vector3.Dot(fb, axis)) + wb * Mathf.Abs(Vector3.Dot(rb, axis));
                    if (Mathf.Abs(Vector3.Dot(d, axis)) > pa + pb) return false;
                }
                return true;
            }

            /// <summary>After <see cref="SeatCar"/>: a coupe the placing knocked (a dent, a fire) is put right, so the leg measures only its
            /// own hit; false (said) when it is a wreck, which is let go (the next run spawns a fresh one).</summary>
            IEnumerator FreshCar(string leg, int impactsBefore, bool[] ok)
            {
                ok[0] = true;
                var car = treeCar;
                if (car == null) { ok[0] = false; yield break; }
                if (car.Wrecked)
                {
                    Say($"{leg}: the coupe is a wreck after it was put down; a fresh one for the next run");
                    if (s.CarEntry.State == CarEntry.Phase.Seated) { yield return GetOut(); }
                    treeCar = null;
                    ok[0] = false;
                    yield break;
                }
                if (car.Rig.Crashes.Impacts != impactsBefore || ShopHost.Damaged(car))
                {
                    double was = car.Rig.Damage.Health;
                    ShopHost.Fix(car);
                    s.Wrecks?.Repaired(car);
                    string how = car.Rig.Crashes.Impacts != impactsBefore ? $"was knocked as it was put down (impacts {impactsBefore} -> {car.Rig.Crashes.Impacts})" : "carried the last run's damage";
                    Say(FormattableString.Invariant($"{leg}: the coupe {how}, health {was:0.000}; repaired to {car.Rig.Damage.Health:0.000}"));
                }
            }

            /// <summary>The level unit axis a lying piece is longest along (its biggest capsule's or box's long side), or zero.</summary>
            static Vector3 PieceAxis(Transform piece)
            {
                Vector3 best = Vector3.zero;
                float bestLen = 0f;
                foreach (var c in piece.GetComponentsInChildren<Collider>())
                {
                    if (!c.enabled || c.isTrigger) continue;
                    var t = c.transform;
                    Vector3 axis;
                    if (c is CapsuleCollider cap) axis = t.TransformVector((cap.direction == 0 ? Vector3.right : cap.direction == 1 ? Vector3.up : Vector3.forward) * cap.height);
                    else if (c is BoxCollider box)
                    {
                        Vector3 x = t.TransformVector(new Vector3(box.size.x, 0f, 0f)), y = t.TransformVector(new Vector3(0f, box.size.y, 0f)), z = t.TransformVector(new Vector3(0f, 0f, box.size.z));
                        axis = x.sqrMagnitude >= y.sqrMagnitude && x.sqrMagnitude >= z.sqrMagnitude ? x : y.sqrMagnitude >= z.sqrMagnitude ? y : z;
                    }
                    else continue;
                    axis.y = 0f;
                    float len = axis.magnitude;
                    if (len > bestLen) { bestLen = len; best = axis / len; }
                }
                return best;
            }

            /// <summary>Civilian traffic within 35 m of <paramref name="mid"/> taken off the street, so none drives into the player's car
            /// (the wreck leg: none stops in the line of fire).</summary>
            void TreeClearTraffic(Vector3 mid, string why = "smoke-trees")
            {
                if (s.Runner == null || s.Runner.Traffic == null) return;
                var traffic = s.Runner.Traffic;
                List<string> gone = null;
                foreach (var c in traffic.Cars)
                {
                    if (c.Role != "civilian") continue;
                    s.Runner.EnginePose(c, out Vector3 cp, out _);
                    if (Flat(cp, mid) < 35f) (gone ??= new List<string>()).Add(c.Id);
                }
                if (gone != null) foreach (var id in gone) traffic.Remove(id, why);
            }

            /// <summary>A walker within 2.5 m of the run from <paramref name="from"/> along <paramref name="d"/> for <paramref name="len"/> m; with
            /// <paramref name="shoo"/> each steps off it sideways.</summary>
            bool TreeWalkers(Vector3 from, Vector3 d, float len, bool shoo)
            {
                if (s.Crowd == null) return false;
                walkers.Clear();
                bool found = false;
                s.Crowd.WalkersNear(from + d * (len * 0.5f), len * 0.5f + 10f, walkers);
                foreach (var w in walkers)
                {
                    Vector3 rel = s.Crowd.EngineOf(w) - from;
                    float t = Vector3.Dot(rel, d);
                    rel.y = 0f;
                    if (t > -3f && t < len + 4f && Vector3.Cross(d, rel).magnitude < 2.5f)
                    {
                        if (!shoo) return true;
                        found = true;
                        s.Crowd.Dodge(w.Slot, w.Generation, from + d * t);
                    }
                }
                return found;
            }

            /// <summary>The middle of a loose piece: its solid colliders' bounds, else its position.</summary>
            static Vector3 PieceCentre(Transform piece)
            {
                bool any = false;
                Bounds b = default;
                foreach (var c in piece.GetComponentsInChildren<Collider>())
                {
                    if (!c.enabled || c.isTrigger) continue;
                    if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
                }
                return any ? b.center : piece.position;
            }

            /// <summary>A collider shape <see cref="Physics.ComputePenetration"/> takes.</summary>
            static bool SolidShape(Collider c) =>
                c != null && c.enabled && !c.isTrigger && (c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider m && m.convex));
        }
    }
}
