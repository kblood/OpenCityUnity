using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameSystems.Smashables;
using OpenCity.Crowd;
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
            /// Lane smash-props (BACKLOG 85; --skip=smash leaves it out), in the vehicles group: the player's car, through the keys (W, then
            /// Space), into a street bin, a hydrant and a lamp of the city near by, each from the traffic lane, 10 m back and 5 m out, on a clear run angled in at the
            /// kerb (walkers waited for, else the next prop): the bin tumbles and spills (80), the hydrant breaks off and sprays (81), the lamp snaps and falls with its light out
            /// (82). Said, not failed: a prop with no clear run in reach, one the car did not break. The rules are GameSystems
            /// smashables' (tested there); PlayMode tests break a lamp and stop a car at a bollard.
            /// </summary>
            IEnumerator SmashLeg()
            {
                meter.Begin("smash");
                var smash = s.Smash;
                if (smash == null) { Fail("no street smash in the session"); yield break; }
                if (s.CarEntry.State != CarEntry.Phase.OnFoot) { yield return GetOut(); if (Failed) yield break; }
                if (s.Police != null) { s.Police.StandDown(); s.Police.enabled = false; }
                Say($"smash: {smash.PropCount} props in the loaded tiles ({smash.Tier.Name}: {smash.Tier.LiveDebris} moving, {smash.Tier.Pieces} pieces, {smash.Tier.Jets} jets)");

                PlayerCar car = null;
                var runs = new[] { (SmashKind.Bin, "80-smash-bin", 0.3f), (SmashKind.Hydrant, "81-smash-hydrant", 1.4f), (SmashKind.Lamp, "82-smash-lamp", 0.55f) };
                int broke = 0;
                foreach (var (kind, shot, delay) in runs)
                {
                    if (Failed) yield break;
                    var looked = System.Diagnostics.Stopwatch.StartNew();
                    var found = FindRuns(smash, kind, car, out string why);
                    Say(FormattableString.Invariant($"smash: {found.Count} {SmashKinds.Name(kind)} run(s) in {looked.Elapsed.TotalMilliseconds:0} ms; left out: {why}"));
                    if (found.Count == 0) continue;
                    SmashRun run = null;
                    StreetSmash.Prop prop = null;
                    Vector3 dir = Vector3.forward;
                    double health = 1;
                    float hitAt = -1f, speed = 0f;
                    int misses = 0;
                    foreach (var r in found)
                    {
                        if (r.Prop.State != StreetSmash.PropState.Intact) continue;
                        if (misses >= 2) break;
                        var rot = Quaternion.LookRotation(r.Dir, Vector3.up);
                        ClearTraffic(smash, r);
                        if (car == null)
                        {
                            car = PlayerCar.Spawn("vireo_coupe", r.StartFrom(smash), rot);
                            CarVehicleLeg.Park(car);
                            CarEntry.Register(car);
                            s.Cars.Add(car);
                            yield return rig.Seconds(0.8f);
                            Vector3 door = car.Model.position - car.Model.right * 1.6f;
                            s.Motor.Teleport(door + Vector3.up * 0.05f, car.Model.eulerAngles.y);
                            yield return rig.Seconds(0.4f);
                            yield return GetIn(car, "80-smash-car");
                            if (Failed) yield break;
                        }
                        else
                        {
                            car.Place(r.StartFrom(smash), rot);
                            yield return rig.Seconds(0.6f);
                            // the move may have shifted the origin: the car is placed again where the prop is now
                            car.Place(r.StartFrom(smash), rot);
                            yield return rig.Seconds(0.3f);
                        }
                        // nobody walks into the run: wait a little for it to clear, else the next prop
                        bool clear = false;
                        for (float until = Time.time + 6f; !(clear = !WalkerIn(smash, r, true)) && Time.time < until;) { ClearTraffic(smash, r); yield return null; }
                        if (!clear)
                        {
                            Say(FormattableString.Invariant($"smash: walkers in the {SmashKinds.Name(kind)}'s run at {r.Prop.World.x:0.0},{r.Prop.World.z:0.0}; trying the next"));
                            continue;
                        }
                        // the parked cars round the prop stream in once the player is there: the run is checked again
                        string held = RunBlocked(smash, r, car);
                        if (held != null)
                        {
                            Say(FormattableString.Invariant($"smash: {held} in the {SmashKinds.Name(kind)}'s run at {r.Prop.World.x:0.0},{r.Prop.World.z:0.0} now; trying the next"));
                            continue;
                        }
                        prop = r.Prop;
                        dir = r.Dir;
                        health = car.Rig.Damage.Health;
                        rig.Keys(Key.W);
                        hitAt = -1f;
                        float driven = 0f;
                        for (float until = Time.time + 6f; Time.time < until && !Failed;)
                        {
                            speed = new Vector2(car.Rig.Body.linearVelocity.x, car.Rig.Body.linearVelocity.z).magnitude;
                            driven += speed * Time.deltaTime;
                            if (prop.State == StreetSmash.PropState.Broken) { hitAt = Time.time; break; }
                            ClearTraffic(smash, r);
                            // past it (it missed, or something turned the car): stop driving on into the street
                            if (Vector3.Dot(car.Model.position - smash.WorldOf(prop), dir) > 1f || driven > r.Length + 4f) break;
                            yield return null;
                        }
                        if (hitAt >= 0f) { run = r; break; }
                        // a miss: what held the car, then the next prop
                        misses++;
                        rig.Keys();
                        Vector3 nose = car.Model.position + car.Model.forward * (car.Data.DimensionsM.z * 0.5f - 0.3f) + Vector3.up * 0.5f;
                        string ahead = Physics.Raycast(nose, car.Model.forward, out var block, 3f, ~0, QueryTriggerInteraction.Ignore)
                            ? FormattableString.Invariant($"{block.collider.name} (layer {block.collider.gameObject.layer}) {block.distance:0.00} m ahead") : "nothing within 3 m ahead";
                        Vector3 stood = smash.WorldOf(prop);
                        Say(FormattableString.Invariant($"smash: the car ({speed:0.0} m/s, {driven:0.0} m driven, {Flat(car.Model.position, stood):0.0} m from it, running {car.Running}, input {car.AcceptInput}, parked {car.Parked}, {ahead}) did not break the {SmashKinds.Name(kind)} at {prop.World.x:0.0},{prop.World.z:0.0}; trying the next"));
                        yield return WorldShot($"89-smash-miss-{SmashKinds.Name(kind)}", car.Model.position - car.Model.forward * 7f + car.Model.right * 3f + Vector3.up * 3f, car.Model.position + car.Model.forward * 2f, 55f);
                        yield return Stop(car);
                    }
                    if (run == null) { Say($"smash: no {SmashKinds.Name(kind)} broken ({misses} miss(es); the rest had walkers or cars in the run)"); continue; }
                    broke++;
                    rig.Keys();
                    // the shot: from the road, across the car's path, at the prop as it goes
                    Vector3 across = Vector3.Cross(Vector3.up, dir);
                    if (Vector3.Dot(across, run.Road) < 0f) across = -across;
                    float height = kind == SmashKind.Lamp ? 2.6f : 1.4f;
                    for (float until = hitAt + delay; Time.time < until;)
                    {
                        if (Time.time > hitAt + 0.25f) rig.Keys(Key.Space, Key.S);
                        yield return null;
                    }
                    // where the prop stood now (after any origin shift in the wait)
                    Vector3 foot = smash.WorldOf(prop);
                    Vector3 eye = foot + across * (kind == SmashKind.Lamp ? 11f : 7f) + dir * 3.5f + Vector3.up * (kind == SmashKind.Lamp ? 2.4f : 1.9f);
                    Vector3 at = foot + dir * (kind == SmashKind.Lamp ? 2.2f : 1.2f) + Vector3.up * height;
                    yield return WorldShot(shot, eye, at, kind == SmashKind.Lamp ? 58f : 52f);
                    yield return Stop(car);
                    var piece = smash.PieceOf(prop);
                    string light = prop.Light != null ? (prop.Light.gameObject.activeSelf ? "on" : "out") : "-";
                    Say(FormattableString.Invariant(
                        $"smash: {SmashKinds.Name(kind)} broken at {speed:0.0} m/s; piece {(piece != null ? $"{Vector3.Angle(piece.up, Vector3.up):0} deg over" : "-")}, light {light}, jet {(smash.JetOf(prop) != null ? smash.JetOf(prop).particleCount.ToString() : "-")} particles, car health {health:0.000} -> {car.Rig.Damage.Health:0.000}, {smash.LiveDebris} moving"));
                }
                Say(FormattableString.Invariant($"smash: {broke} of {runs.Length} props broken, {smash.Smashed} in all, {smash.JetsStarted} jets, {smash.SpillBursts} spills; StreetSmash worst frame {smash.WorstMs:0.00} ms, mean {(smash.Frames > 0 ? smash.TotalMs / smash.Frames : 0):0.000} ms over {smash.Frames} frames"));
                if (car != null && s.CarEntry.State == CarEntry.Phase.Seated) { yield return Stop(car); yield return GetOut(); }
            }

            /// <summary>Brakes (Space, S) until <paramref name="car"/> stands (at most 4 s), then lets go of the keys.</summary>
            IEnumerator Stop(PlayerCar car)
            {
                // lane flakes-2: S only while it rolls forward; a car bounced back off a trunk with S held reversed ~4 m away
                for (float until = Time.time + 4f; Time.time < until;)
                {
                    var v = car.Rig.Body.linearVelocity;
                    if (new Vector2(v.x, v.z).magnitude < 0.3f) break;
                    if (car.Rig.SignedSpeed > 0.3) rig.Keys(Key.Space, Key.S); else rig.Keys(Key.Space);
                    yield return null;
                }
                yield return rig.Seconds(0.2f);
                rig.Keys();
            }

            const float RunReach = 260f, RunOut = 5f, RunBack = 10f;

            /// <summary>A run at a prop: where the car starts, the way it goes, the road side (out from the kerb) and the length to the prop.</summary>
            sealed class SmashRun
            {
                public StreetSmash.Prop Prop;
                /// <summary>The start from the prop's foot (an origin shift moves the prop, not this), the way, the road side.</summary>
                public Vector3 Offset, Dir, Road;
                public float Length;
                public Vector3 StartFrom(StreetSmash smash) => smash.WorldOf(Prop) + Offset;
            }

            /// <summary>
            /// Up to six intact <paramref name="kind"/>s within <see cref="RunReach"/> m of the player, nearest first, each with a clear run
            /// at it from the traffic lane: the car starts 10 m back along the kerb and 5 m out over the road (the way the nearest lamp's
            /// arm points; a prop with no lamp near is left out), on the road below the kerb, and comes in at about 27 degrees, so it needs
            /// only a gap in the parked cars beside the prop. Nothing in the corridor up to 6 m past the prop: no building, tree or real
            /// car (the physics), no parked car (drawn ones have no collider), no other prop (a signal pole would stop the car short),
            /// and no traffic near. <paramref name="why"/> counts what left the others out. Walkers are waited for at the start.
            /// </summary>
            List<SmashRun> FindRuns(StreetSmash smash, SmashKind kind, PlayerCar own, out string why)
            {
                var found = new List<SmashRun>();
                Vector3 me = s.Motor.transform.position;
                var all = smash.Props.ToList();
                var lamps = all.Where(p => p.Kind == SmashKind.Lamp).ToList();
                var parked = new List<Vector3>();
                if (s.Parked != null)
                {
                    foreach (var v in s.Parked.Views) parked.Add(v.at);
                    foreach (var c in s.Parked.RealCars) if (c != null && c != own && c.Model != null) parked.Add(c.Model.position);
                }
                foreach (var c in s.Cars) if (c != null && c != own && c.Model != null) parked.Add(c.Model.position);
                int mask = Physics.DefaultRaycastLayers & ~(1 << 2);
                int noLamp = 0, ground = 0, kerb = 0, solid = 0, props = 0, cars = 0, traffic = 0, tried = 0;
                foreach (var p in all.Where(p => p.Kind == kind && p.State == StreetSmash.PropState.Intact)
                             .Where(p => Flat(p.World, me) < RunReach).OrderBy(p => Flat(p.World, me)))
                {
                    if (found.Count >= 6 || tried >= 60) break;
                    tried++;
                    Vector3 side;
                    if (p.Kind == SmashKind.Lamp) side = p.Facing;
                    else
                    {
                        var lamp = lamps.OrderBy(l => Flat(l.World, p.World)).FirstOrDefault();
                        if (lamp == null || Flat(lamp.World, p.World) > 30f) { noLamp++; continue; }
                        side = lamp.Facing;
                    }
                    foreach (float k in new[] { 1f, -1f })
                    {
                        Vector3 along = Vector3.Cross(Vector3.up, side) * k;
                        Vector3 from = p.World + side * RunOut - along * RunBack;
                        Vector3 d = p.World - from;
                        d.y = 0f;
                        float len = d.magnitude;
                        d /= len;
                        if (!Physics.Raycast(from + Vector3.up * 6f, Vector3.down, out var hit, 12f, 1, QueryTriggerInteraction.Ignore)) { ground++; continue; }
                        // on the road, below the kerb the prop stands on
                        float drop = p.World.y - hit.point.y;
                        if (drop < 0.06f || drop > 0.6f) { kerb++; continue; }
                        Vector3 end = p.World + d * 6f;
                        Vector3 mid = (from + end) * 0.5f;
                        float span = Flat(from, end);
                        var turn = Quaternion.LookRotation(d, Vector3.up);
                        if (Blocked(new Vector3(mid.x, hit.point.y + 1.1f, mid.z), new Vector3(1.3f, 0.65f, span * 0.5f + 2.4f), turn, mask, own)) { solid++; continue; }
                        bool In(Vector3 at, float before, float after, float width)
                        {
                            Vector3 rel = at - from;
                            float t = Vector3.Dot(rel, d);
                            rel.y = 0f;
                            float off = Vector3.Cross(d, rel).magnitude;
                            return t > -before && t < len + after && off < width;
                        }
                        if (all.Any(o => o != p && In(o.World, 3f, 2f, 1.6f))) { props++; continue; }
                        if (parked.Any(c => In(c, 4f, 4f, 2.4f))) { cars++; continue; }
                        if (s.Runner != null && s.Runner.Traffic != null && s.Runner.Traffic.Cars.Any(c =>
                            { s.Runner.EnginePose(c, out Vector3 cp, out _); return Flat(cp, mid) < span * 0.5f + 10f; })) { traffic++; continue; }
                        found.Add(new SmashRun { Prop = p, Offset = new Vector3(from.x, hit.point.y + 0.1f, from.z) - p.World, Dir = d, Road = side, Length = len });
                        break;
                    }
                }
                why = $"{tried} tried; no lamp near {noLamp}, no ground {ground}, not on the road {kerb}, solid in the way {solid}, a prop in the way {props}, a parked car {cars}, traffic {traffic}";
                return found;
            }

            /// <summary>What stands in <paramref name="r"/>'s corridor now (the checks of <see cref="FindRuns"/>), or null.</summary>
            string RunBlocked(StreetSmash smash, SmashRun r, PlayerCar own)
            {
                Vector3 from = r.StartFrom(smash), d = r.Dir, end = smash.WorldOf(r.Prop) + d * 6f;
                Vector3 mid = (from + end) * 0.5f;
                float span = Flat(from, end);
                if (Blocked(new Vector3(mid.x, from.y + 1.0f, mid.z), new Vector3(1.3f, 0.65f, span * 0.5f + 2.4f), Quaternion.LookRotation(d, Vector3.up),
                        Physics.DefaultRaycastLayers & ~(1 << 2), own)) return "something solid";
                bool In(Vector3 at)
                {
                    Vector3 rel = at - from;
                    float t = Vector3.Dot(rel, d);
                    rel.y = 0f;
                    return t > -4f && t < r.Length + 4f && Vector3.Cross(d, rel).magnitude < 2.4f;
                }
                if (s.Parked != null)
                {
                    foreach (var v in s.Parked.Views) if (In(v.at)) return "a parked car";
                    foreach (var c in s.Parked.RealCars) if (c != null && c != own && c.Model != null && In(c.Model.position)) return "a parked car";
                }
                foreach (var c in s.Cars) if (c != null && c != own && c.Model != null && In(c.Model.position)) return "a parked car";
                return null;
            }

            readonly Collider[] overlap = new Collider[32];

            /// <summary>Something solid in the box but the player's own car (it is moved to the run's start anyway).</summary>
            bool Blocked(Vector3 centre, Vector3 half, Quaternion turn, int mask, PlayerCar own)
            {
                int n = Physics.OverlapBoxNonAlloc(centre, half, overlap, turn, mask, QueryTriggerInteraction.Ignore);
                Transform mine = own != null && own.Model != null ? own.Model : null;
                for (int i = 0; i < n; i++)
                {
                    var c = overlap[i];
                    if (c == null) continue;
                    if (mine != null && (c.transform.IsChildOf(mine) || (own.Rig != null && c.attachedRigidbody == own.Rig.Body))) continue;
                    return true;
                }
                return false;
            }

            /// <summary>Traffic near <paramref name="r"/> taken off the street (as the shops leg does), so none drives into the
            /// player's car while it waits in the lane or runs at the kerb.</summary>
            void ClearTraffic(StreetSmash smash, SmashRun r)
            {
                if (s.Runner == null || s.Runner.Traffic == null) return;
                Vector3 mid = smash.WorldOf(r.Prop) + r.Offset * 0.5f;
                var traffic = s.Runner.Traffic;
                List<string> gone = null;
                foreach (var c in traffic.Cars)
                {
                    if (c.Role != "civilian") continue;
                    s.Runner.EnginePose(c, out Vector3 cp, out _);
                    if (Flat(cp, mid) < 35f) (gone ??= new List<string>()).Add(c.Id);
                }
                if (gone != null) foreach (var id in gone) traffic.Remove(id, "smoke-smash");
            }

            readonly List<CrowdDirector.Walker> walkers = new List<CrowdDirector.Walker>();

            /// <summary>A walker in <paramref name="r"/>'s run, from its start to 6 m past the prop (where a car that broke it rolls on), 2.5 m either side;
            /// with <paramref name="shoo"/> each one found steps off the run sideways, as walkers do from a car coming at them (<see cref="CrowdDirector.Dodge"/>).</summary>
            bool WalkerIn(StreetSmash smash, SmashRun r, bool shoo = false)
            {
                if (s.Crowd == null) return false;
                walkers.Clear();
                Vector3 from = r.StartFrom(smash), d = r.Dir;
                bool found = false;
                s.Crowd.WalkersNear(from + d * (r.Length * 0.5f + 3f), r.Length * 0.5f + 10f, walkers);
                foreach (var w in walkers)
                {
                    Vector3 rel = s.Crowd.EngineOf(w) - from;
                    float t = Vector3.Dot(rel, d);
                    rel.y = 0f;
                    if (t > -3f && t < r.Length + 6f && Vector3.Cross(d, rel).magnitude < 2.5f)
                    {
                        if (!shoo) return true;
                        found = true;
                        s.Crowd.Dodge(w.Slot, w.Generation, from + d * t); // from the point on the run beside it: off to the side
                    }
                }
                return found;
            }
        }
    }
}
